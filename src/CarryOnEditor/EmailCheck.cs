// Step-by-step email check: talks to the mail server by hand so each step shows exactly
// what happened. The password is never shown, logged or copied.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CarryOnEditor
{
    public static class EmailCheck
    {
        public class Step { public string Name; public bool Ok; public string Detail; }

        public static List<Step> Run(Settings s, Action<Step> progress)
        {
            var steps = new List<Step>();
            Step Add(string name, bool ok, string detail)
            {
                var st = new Step { Name = name, Ok = ok, Detail = detail };
                steps.Add(st); try { progress?.Invoke(st); } catch { }
                return st;
            }

            string host = (s.SmtpHost ?? "").Trim();
            int port = s.SmtpPort <= 0 ? 587 : s.SmtpPort;
            string user = string.IsNullOrWhiteSpace(s.SmtpUser) ? s.SmtpFrom : s.SmtpUser.Trim();
            string pass = App.Unprotect(s.SmtpPassword).Replace(" ", "");
            bool gmail = host.IndexOf("gmail", StringComparison.OrdinalIgnoreCase) >= 0;

            // 1. Settings
            var problems = new List<string>();
            if (!(s.SmtpFrom ?? "").Contains("@")) problems.Add("the email address is missing");
            if (host.Length == 0) problems.Add("the mail server is missing");
            if (pass.Length == 0) problems.Add("the password is missing");
            string shape = pass.Length == 16 && System.Text.RegularExpressions.Regex.IsMatch(pass, "^[a-zA-Z]{16}$")
                ? "looks like an app password (16 letters)"
                : "does NOT look like an app password" + (gmail ? " (Gmail app passwords are 16 letters)" : "");
            Add("Settings", problems.Count == 0,
                $"From {s.SmtpFrom}, sign-in name {user}, server {host}, port {port}. Password {(pass.Length == 0 ? "is empty" : shape)}." +
                (problems.Count > 0 ? " Problem: " + string.Join(", ", problems) + "." : "") +
                (port == 465 ? " Port 465 won't work for sending from this app; use 587." : ""));
            if (problems.Count > 0) return steps;

            // 2. Find the server
            IPAddress[] ips;
            try { ips = Dns.GetHostAddresses(host); Add("Find the server", ips.Length > 0, string.Join(", ", Array.ConvertAll(ips, i => i.ToString()))); }
            catch (Exception ex) { Add("Find the server", false, $"No server called {host} could be found. Check the spelling, or the internet is down. ({ex.Message})"); return steps; }

            TcpClient tcp = null; Stream stream = null;
            try
            {
                // 3. Connect
                tcp = new TcpClient();
                var connect = tcp.ConnectAsync(host, port);
                if (!connect.Wait(15000)) { Add("Connect", false, $"No answer from {host} on port {port} after 15 seconds. A firewall or antivirus may be blocking email, or the network blocks this port."); return steps; }
                tcp.ReceiveTimeout = 20000; tcp.SendTimeout = 20000;
                stream = tcp.GetStream();
                Add("Connect", true, $"Connected to {tcp.Client.RemoteEndPoint}.");

                if (port == 465)
                {
                    stream = Secure(stream, host, Add, "Secure connection (port 465)");
                    if (stream == null) return steps;
                }

                // 4. Greeting
                var r = Read(stream);
                Add("Server says hello", r.Code == 220, r.Text);
                if (r.Code != 220) return steps;

                // 5. EHLO
                Send(stream, "EHLO carryon-editor");
                r = Read(stream);
                Add("Introduce", r.Code == 250, r.Text.Replace("\r\n", " | "));
                if (r.Code != 250) return steps;

                if (port != 465)
                {
                    // 6. STARTTLS
                    if (r.Text.IndexOf("STARTTLS", StringComparison.OrdinalIgnoreCase) < 0)
                    { Add("Turn on encryption", false, "The server didn't offer STARTTLS on this port. Something between this laptop and the server (antivirus or the network) may be changing the connection."); return steps; }
                    Send(stream, "STARTTLS");
                    r = Read(stream);
                    if (r.Code != 220) { Add("Turn on encryption", false, r.Text); return steps; }
                    stream = Secure(stream, host, Add, "Turn on encryption");
                    if (stream == null) return steps;

                    Send(stream, "EHLO carryon-editor");
                    r = Read(stream);
                    Add("Introduce again (encrypted)", r.Code == 250, r.Text.Replace("\r\n", " | "));
                    if (r.Code != 250) return steps;
                }

                // 7. Sign in
                if (r.Text.IndexOf("AUTH", StringComparison.OrdinalIgnoreCase) < 0)
                { Add("Sign in", false, "The server didn't offer a way to sign in."); return steps; }
                Send(stream, "AUTH LOGIN");
                r = Read(stream);
                if (r.Code == 334) { Send(stream, B64(user)); r = Read(stream); }
                if (r.Code == 334) { Send(stream, B64(pass)); r = Read(stream); }
                var signIn = Add("Sign in", r.Code == 235, (r.Code == 0 ? "" : r.Code + " ") + r.Text.Replace("\r\n", " "));
                if (r.Code != 235)
                {
                    string why;
                    if (r.Text.Contains("5.7.9") || r.Text.IndexOf("Application-specific password", StringComparison.OrdinalIgnoreCase) >= 0)
                        why = "Gmail wants an app password, not the regular password. Turn on 2-Step Verification on the Google account, then make one at myaccount.google.com/apppasswords and paste its 16 letters into Settings.";
                    else if (r.Text.Contains("5.7.8") || r.Code == 535)
                        why = gmail ? "Gmail didn't accept the address and password. Use a 16-letter app password from myaccount.google.com/apppasswords (regular Gmail passwords don't work here), and check the email address is the Google account."
                                    : "The server didn't accept the address and password.";
                    else if (r.Code == 0)
                        why = "The server hung up during sign-in. Gmail does this after several wrong passwords in a row; wait 15 minutes and try with an app password.";
                    else why = "The server refused the sign-in.";
                    signIn.Detail += "\r\n      What it means: " + why;
                    return steps;
                }
                try { Send(stream, "QUIT"); } catch { }
            }
            catch (Exception ex)
            {
                var inner = ex; while (inner.InnerException != null) inner = inner.InnerException;
                Add("Connection", false, $"The connection was cut off: {inner.Message}. That's usually antivirus email scanning or a network security filter.");
                return steps;
            }
            finally { try { stream?.Dispose(); } catch { } try { tcp?.Close(); } catch { } }

            // 8. Real test email, the same way Publish sends
            try
            {
                Mail.Send(s, s.SmtpFrom, App.Name + " test", "If you can read this, " + App.Name + " can send email from this laptop.", null);
                Add("Send a test email", true, $"Sent a test email to {s.SmtpFrom}. Publishing should work now.");
            }
            catch (Exception ex) { Add("Send a test email", false, "Signing in worked, but sending didn't: " + ex.Message); }
            return steps;
        }

        static Stream Secure(Stream raw, string host, Func<string, bool, string, Step> add, string name)
        {
            string certInfo = "";
            var ssl = new SslStream(raw, false, (o, cert, chain, errors) =>
            {
                if (cert != null) certInfo = "certificate for " + Short(cert.Subject) + " from " + Short(cert.Issuer);
                if (errors != SslPolicyErrors.None) certInfo += " (Windows doesn't trust it: " + errors + ")";
                return errors == SslPolicyErrors.None;
            });
            try
            {
                ssl.AuthenticateAsClient(host, null, SslProtocols.Tls12, false);
                bool intercepted = certInfo.IndexOf("Google", StringComparison.OrdinalIgnoreCase) < 0 && host.IndexOf("gmail", StringComparison.OrdinalIgnoreCase) >= 0;
                add(name, true, $"Encrypted ({ssl.SslProtocol}), {certInfo}." + (intercepted ? " This certificate isn't Google's, so antivirus or the network is reading the email in between. Turn off email scanning in McAfee." : ""));
                return ssl;
            }
            catch (Exception ex)
            {
                var inner = ex; while (inner.InnerException != null) inner = inner.InnerException;
                add(name, false, $"Encryption failed: {inner.Message}. {certInfo}. Antivirus email scanning (McAfee does this) is the usual cause.");
                return null;
            }
        }

        static string Short(string dn)
        {
            foreach (var part in dn.Split(','))
            {
                var p = part.Trim();
                if (p.StartsWith("O=")) return p.Substring(2);
            }
            foreach (var part in dn.Split(','))
            {
                var p = part.Trim();
                if (p.StartsWith("CN=")) return p.Substring(3);
            }
            return dn;
        }

        static string B64(string t) => Convert.ToBase64String(Encoding.UTF8.GetBytes(t ?? ""));

        static void Send(Stream st, string line)
        {
            var b = Encoding.ASCII.GetBytes(line + "\r\n");
            st.Write(b, 0, b.Length); st.Flush();
        }

        struct Reply { public int Code; public string Text; }

        // Reads one SMTP reply (all of its lines). Code 0 means the server closed the connection.
        static Reply Read(Stream st)
        {
            var lines = new List<string>(); var sb = new StringBuilder(); int code = 0;
            while (true)
            {
                int c;
                try { c = st.ReadByte(); } catch (IOException) { c = -1; }
                if (c == -1) return new Reply { Code = 0, Text = lines.Count > 0 ? string.Join("\r\n", lines) : "(the server closed the connection without saying why)" };
                if (c == '\n')
                {
                    var line = sb.ToString().TrimEnd('\r'); sb.Clear();
                    lines.Add(line.Length > 4 ? line.Substring(4) : line);
                    if (line.Length >= 3) int.TryParse(line.Substring(0, 3), out code);
                    if (line.Length < 4 || line[3] == ' ') return new Reply { Code = code, Text = string.Join("\r\n", lines) };
                }
                else sb.Append((char)c);
            }
        }
    }

    public class EmailCheckForm : Form
    {
        readonly TextBox box;
        readonly Button copy, again;
        readonly Settings settings;

        public EmailCheckForm(Settings s)
        {
            settings = s;
            Text = App.Name + ": email check"; Font = Look.Big; BackColor = Color.White; if (Look.AppIcon != null) Icon = Look.AppIcon;
            Size = new Size(1100, 800); StartPosition = FormStartPosition.CenterParent; MinimizeBox = false;
            Fit.ToScreen(this);
            var top = new Label { Text = "Checking each step of sending email. This takes up to a minute.", Dock = DockStyle.Top, Height = 60, Padding = new Padding(20, 16, 20, 0), Font = Look.Big };
            box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = Look.Small, BackColor = Color.White, BorderStyle = BorderStyle.None };
            var wrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 6, 20, 6) }; wrap.Controls.Add(box);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 90, Padding = new Padding(20, 14, 20, 0) };
            copy = Look.MakeButton("Copy details", "primary"); copy.Enabled = false;
            copy.Click += (o, e) => { try { Clipboard.SetText(box.Text); Look.Retext(copy, "Copied"); } catch { } };
            again = Look.MakeButton("Check again"); again.Enabled = false; again.Click += (o, e) => Start();
            var close = Look.MakeButton("Close"); close.Click += (o, e) => Close();
            bar.Controls.Add(copy); bar.Controls.Add(again); bar.Controls.Add(close);
            Controls.Add(wrap); Controls.Add(bar); Controls.Add(top);
            Shown += (o, e) => Start();
        }

        async void Start()
        {
            copy.Enabled = again.Enabled = false; Look.Retext(copy, "Copy details");
            box.Text = $"{App.Name} {App.VersionText} email check, {DateTime.Now:MMM d yyyy h:mm tt}, Windows {Environment.OSVersion.Version}\r\n\r\n";
            List<EmailCheck.Step> steps = null;
            await Task.Run(() => steps = EmailCheck.Run(settings, st => BeginInvoke((Action)(() =>
            {
                box.AppendText((st.Ok ? "OK    " : "FAILED  ") + st.Name + "\r\n      " + st.Detail + "\r\n\r\n");
            }))));
            await Task.Delay(200);
            bool allOk = steps != null && steps.Count > 0 && steps.TrueForAll(x => x.Ok);
            box.AppendText(allOk ? "Everything worked.\r\n" : "It stopped at the step marked FAILED. Click Copy details to send this to whoever is helping you.\r\n");
            App.Log("Email check: " + box.Text.Replace("\r\n", " / "));
            copy.Enabled = again.Enabled = true;
        }
    }
}
