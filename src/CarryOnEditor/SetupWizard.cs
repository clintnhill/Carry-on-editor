// Carry-on Editor: the first-run walkthrough. One question per page, in extra large type.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Windows.Forms;

namespace CarryOnEditor
{
    public class SetupWizard : Form
    {
        readonly Settings s;
        readonly List<Panel> pages = new List<Panel>();
        readonly Label stepLabel = new Label();
        readonly Button back, next;
        int index;

        TextBox key, name, paper, pubName, pubEmail, from, host, port, pass, other;
        RadioButton mailProgram, outlook, account, useDrive, useDocs, useOther;
        Panel accountPanel;
        string voiceText = "", namesText = "";
        Label voiceStatus, namesStatus;

        static readonly Font Question = new Font("Segoe UI Semibold", 24f);
        static readonly Font Body = new Font("Segoe UI", 17f);

        public SetupWizard(Settings settings)
        {
            s = settings;
            Text = "Set up " + App.Name; Font = Body; BackColor = Color.White; if (Look.AppIcon != null) Icon = Look.AppIcon; AutoScaleMode = AutoScaleMode.Dpi;
            Size = new Size(1180, 860); StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.Sizable; MinimizeBox = false; Fit.ToScreen(this);
            var banner = new CamoBanner { Title = "Set up " + App.Name, Subtitle = "A few questions, one at a time." };
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 96, BackColor = Color.FromArgb(249, 250, 251) };
            stepLabel.Location = new Point(28, 34); stepLabel.AutoSize = true; stepLabel.ForeColor = Look.Muted;
            next = Look.MakeButton("Next", "primary", 170); next.Location = new Point(980, 18); next.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            back = Look.MakeButton("Back", "", 150); back.Location = new Point(816, 18); back.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            next.Click += (o, e) => Go(+1); back.Click += (o, e) => Go(-1);
            bar.Controls.AddRange(new Control[] { stepLabel, back, next });
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(48, 30, 48, 20) };
            Controls.Add(body); Controls.Add(bar); Controls.Add(banner);
            body.BringToFront();

            Page(body, "Welcome", p =>
            {
                Say(p, $"This sets up {App.Name}: the free Gemini editor, your name, your publisher and how email goes out. It also loads your voice guide and names list.\r\n\r\nIt takes about five minutes. You can change any of it later with the gear at the top right.", 0);
            });
            Page(body, "Your free Gemini key", p =>
            {
                int y = Say(p, "The editor is Google's free Gemini. Click the link, sign in with a Google account, click Create API key, then Copy. Paste it in the box below (right-click, Paste).", 0);
                var link = new LinkLabel { Text = "Open Google AI Studio to get a key", Location = new Point(0, y), AutoSize = true, Font = Body };
                link.LinkClicked += (o, e) => Open("https://aistudio.google.com/apikey");
                p.Controls.Add(link); y += 56;
                key = Box(p, y, s.Key, true); y += 66;
                var check = Look.MakeButton("Check the key", "", 200); check.Location = new Point(0, y); check.Click += (o, e) => CheckKey();
                p.Controls.Add(check); y += 84;
                Say(p, "No card is needed. On the free plan Google may use what you send to improve its products, so keep private things out of your articles.", y, Look.Muted, Look.Small);
            });
            Page(body, "About you", p =>
            {
                int y = Say(p, "Your name, as it goes at the end of your emails:", 0);
                name = Box(p, y, s.SenderName); y += 80;
                y = Say(p, "Your newspaper, as it reads in a sentence (like: the Chattahoochee Ledger):", y);
                paper = Box(p, y, s.Paper);
            });
            Page(body, "Your publisher", p =>
            {
                int y = Say(p, "Your publisher's first name (the email starts with it):", 0);
                pubName = Box(p, y, s.PublisherName); y += 80;
                y = Say(p, "Your publisher's email address:", y);
                pubEmail = Box(p, y, s.PublisherEmail);
            });
            Page(body, "How email goes out", p =>
            {
                int y = Say(p, "When you click Publish, how should the email go out?", 0);
                mailProgram = Radio(p, ref y, "Open a new email in my mail program, and I press Send", s.EmailMode == "manual");
                outlook = Radio(p, ref y, "Open it in Outlook (classic), and I press Send", s.EmailMode == "outlook");
                account = Radio(p, ref y, "Send it straight from my email account", s.EmailMode == "smtp");
                accountPanel = new Panel { Location = new Point(30, y), Size = new Size(1020, 300) };
                int ay = 0;
                var g = Look.MakeButton("Gmail", "", 140); g.Height = 48; g.Font = Look.Small; g.Location = new Point(0, ay);
                var ms = Look.MakeButton("Outlook / Microsoft 365", "", 280); ms.Height = 48; ms.Font = Look.Small; ms.Location = new Point(152, ay);
                var note = new LinkLabel { Location = new Point(446, ay), Size = new Size(570, 60), Font = Look.Small, ForeColor = Look.Muted, Text = "Pick your email to fill in the server." };
                note.LinkClicked += (o, e) => Open((string)e.Link.LinkData);
                accountPanel.Controls.AddRange(new Control[] { g, ms, note }); ay += 66;
                from = Small(accountPanel, ref ay, "Email address", s.SmtpFrom);
                pass = Small(accountPanel, ref ay, "Password", App.Unprotect(s.SmtpPassword), true);
                host = Small(accountPanel, ref ay, "Mail server", s.SmtpHost);
                port = Small(accountPanel, ref ay, "Port", s.SmtpPort.ToString());
                g.Click += (o, e) =>
                {
                    host.Text = "smtp.gmail.com"; port.Text = "587";
                    note.Text = "Gmail needs an app password, not your regular one. Make one here and paste it in Password.";
                    note.Links.Clear(); note.Links.Add(note.Text.IndexOf("Make one here"), "Make one here".Length, "https://myaccount.google.com/apppasswords");
                };
                ms.Click += (o, e) => { host.Text = "smtp.office365.com"; port.Text = "587"; note.Links.Clear(); note.Text = "For a work or school account. For a personal Outlook.com address, pick one of the choices above instead."; };
                p.Controls.Add(accountPanel);
                EventHandler sync = (o, e) => accountPanel.Visible = account.Checked;
                account.CheckedChanged += sync; sync(null, null);
            });
            Page(body, "Your voice guide and names", p =>
            {
                int y = Say(p, "These teach the editor how you write and how to spell the people and places in your columns. If they're in your Downloads folder, I've already found them.", 0);
                voiceText = App.ReadText(App.VoicePath); if (voiceText.Trim().Length == 0) voiceText = App.ReadText(App.VoiceDefaultPath);
                namesText = App.ReadText(App.NamesPath); if (namesText.Trim().Length == 0) namesText = App.ReadText(App.NamesDefaultPath);
                var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                foreach (var (file, isVoice) in new[] { ("voice.txt", true), ("names.txt", false) })
                {
                    var f = Path.Combine(downloads, file);
                    if (File.Exists(f)) { var t = App.ReadText(f); if (t.Trim().Length > 0) { if (isVoice) voiceText = t; else namesText = t; } }
                }
                voiceStatus = new Label { Location = new Point(0, y + 8), Size = new Size(760, 44) };
                var lv = Look.MakeButton("Load voice guide...", "", 260); lv.Location = new Point(780, y); lv.Click += (o, e) => LoadFile(true);
                p.Controls.Add(voiceStatus); p.Controls.Add(lv); y += 84;
                namesStatus = new Label { Location = new Point(0, y + 8), Size = new Size(760, 44) };
                var ln = Look.MakeButton("Load names list...", "", 260); ln.Location = new Point(780, y); ln.Click += (o, e) => LoadFile(false);
                p.Controls.Add(namesStatus); p.Controls.Add(ln); y += 96;
                Say(p, "You can see and change both in Settings later.", y, Look.Muted, Look.Small);
                ShowLoaded();
            });
            Page(body, "Where to save your articles", p =>
            {
                int y = Say(p, "Pick where your articles are kept.", 0);
                bool drive = Directory.Exists(@"G:\My Drive");
                useDrive = Radio(p, ref y, "Google Drive: " + Store.DriveDefault + (drive ? "" : " (not on this laptop right now)"), (Store.DataDir ?? "").StartsWith(@"G:\", StringComparison.OrdinalIgnoreCase));
                useDrive.Enabled = drive;
                useDocs = Radio(p, ref y, "This laptop: " + Store.DocumentsFallback, !useDrive.Checked && string.Equals(Store.DataDir, Store.DocumentsFallback, StringComparison.OrdinalIgnoreCase));
                useOther = Radio(p, ref y, "Somewhere else:", !useDrive.Checked && !useDocs.Checked);
                other = Box(p, y, useOther.Checked ? Store.DataDir : "", false, 40, 760);
                var browse = Look.MakeButton("Choose...", "", 160); browse.Location = new Point(820, y - 4);
                browse.Click += (o, e) => { using (var d = new FolderBrowserDialog()) if (d.ShowDialog(this) == DialogResult.OK) { other.Text = d.SelectedPath; useOther.Checked = true; } };
                p.Controls.Add(browse);
            });
            Page(body, "All set", p =>
            {
                Say(p, "That's everything. Click Start writing.\r\n\r\nTo write: click New article. When it's ready, click Polish It and the editor cleans it up and keeps your voice. Then click Publish to email it to your publisher.", 0);
            });
            Go(0);
        }

        // ----------------------------------------------------------- building pages

        void Page(Panel body, string question, Action<Panel> fill)
        {
            var p = new Panel { Dock = DockStyle.Fill, Visible = false, AutoScroll = true };
            p.Controls.Add(new Label { Text = question, Font = Question, ForeColor = Look.Text, Location = new Point(0, 0), AutoSize = true });
            var inner = new Panel { Location = new Point(0, 64), Size = new Size(1060, 560) };
            p.Controls.Add(inner);
            fill(inner);
            body.Controls.Add(p);
            pages.Add(p);
        }

        int Say(Panel p, string text, int y, Color? color = null, Font font = null)
        {
            var l = new Label { Text = text, Location = new Point(0, y), MaximumSize = new Size(1040, 0), AutoSize = true, Font = font ?? Body, ForeColor = color ?? Look.Text };
            p.Controls.Add(l);
            return y + l.GetPreferredSize(new Size(1040, 0)).Height + 14;
        }

        TextBox Box(Panel p, int y, string value, bool secret = false, int x = 0, int width = 820)
        {
            var t = new TextBox { Location = new Point(x, y), Width = width, Font = new Font("Segoe UI", 18f), Text = value ?? "", UseSystemPasswordChar = secret };
            p.Controls.Add(t);
            Round.Frame(t, 10);
            return t;
        }

        TextBox Small(Panel p, ref int y, string label, string value, bool secret = false)
        {
            p.Controls.Add(new Label { Text = label, Location = new Point(0, y + 6), AutoSize = true, Font = Look.Small });
            var t = new TextBox { Location = new Point(220, y), Width = 560, Text = value ?? "", UseSystemPasswordChar = secret, Font = Look.Small };
            p.Controls.Add(t);
            Round.Frame(t, 10);
            y += 52;
            return t;
        }

        RadioButton Radio(Panel p, ref int y, string text, bool on)
        {
            var r = new RadioButton { Text = text, Location = new Point(0, y), AutoSize = true, Checked = on, Font = Body };
            p.Controls.Add(r);
            y += 56;
            return r;
        }

        static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

        void LoadFile(bool isVoice)
        {
            using (var d = new OpenFileDialog { Filter = "Text or Word files (*.txt;*.docx)|*.txt;*.docx" })
            {
                var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (Directory.Exists(downloads)) d.InitialDirectory = downloads;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var t = Docx.Read(d.FileName).Trim();
                    if (t.Length == 0) { Dialogs.Info(this, "That file looks empty."); return; }
                    if (isVoice) voiceText = t; else namesText = t;
                    ShowLoaded();
                }
                catch (Exception ex) { Dialogs.Info(this, "I couldn't read that file. " + ex.Message); }
            }
        }

        void ShowLoaded()
        {
            voiceStatus.Text = voiceText.Trim().Length > 0 ? "Voice guide: loaded (" + App.WordCount(voiceText) + " words)" : "Voice guide: not loaded yet";
            voiceStatus.ForeColor = voiceText.Trim().Length > 0 ? Look.Publish : Look.Muted;
            var n = App.Unix(namesText).Split('\n').Count(l => l.Trim().Length > 0);
            namesStatus.Text = n > 0 ? $"Names list: loaded ({n} names)" : "Names list: not loaded yet";
            namesStatus.ForeColor = n > 0 ? Look.Publish : Look.Muted;
        }

        void CheckKey()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create($"https://generativelanguage.googleapis.com/v1beta/models/{s.Model}");
                req.Headers["x-goog-api-key"] = key.Text.Trim(); req.Timeout = 30000;
                using (req.GetResponse()) { }
                Dialogs.Info(this, "Google accepted the key.");
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse) { Dialogs.Info(this, "Google didn't accept that key. Copy it again from AI Studio and paste it here."); }
            catch (Exception ex) { Dialogs.Info(this, "I couldn't reach Google to check it. Are you online? (" + ex.Message + ")"); }
        }

        // ----------------------------------------------------------- moving between pages

        void Go(int step)
        {
            if (step > 0 && !PageOk()) return;
            if (step > 0 && index == pages.Count - 1) { Finish(); return; }
            index = Math.Max(0, Math.Min(pages.Count - 1, index + step));
            for (int i = 0; i < pages.Count; i++) pages[i].Visible = i == index;
            back.Visible = index > 0;
            Look.Retext(next, index == pages.Count - 1 ? "Start writing" : "Next", 170);
            next.Left = next.Parent.ClientSize.Width - next.Width - 28; back.Left = next.Left - back.Width - 14;
            stepLabel.Text = $"Step {index + 1} of {pages.Count}";
        }

        bool PageOk()
        {
            switch (index)
            {
                case 1:
                    if (key.Text.Trim().Length < 20) return Dialogs.Ask(this, "There's no Gemini key yet, so Polish It won't work until you add one in Settings. Go on anyway?", "Go on", "Add the key") ;
                    return true;
                case 3:
                    if (!pubEmail.Text.Contains("@")) return Dialogs.Ask(this, "That doesn't look like an email address, so Publish won't work until you add one in Settings. Go on anyway?", "Go on", "Fix it");
                    return true;
                case 6:
                    if (useOther.Checked && other.Text.Trim().Length == 0) { Dialogs.Info(this, "Choose a folder, or pick one of the other two."); return false; }
                    return true;
                default: return true;
            }
        }

        void Finish()
        {
            s.GeminiKey = App.Protect(key.Text.Trim());
            s.SenderName = name.Text.Trim(); s.Paper = paper.Text.Trim();
            s.PublisherName = pubName.Text.Trim(); s.PublisherEmail = pubEmail.Text.Trim();
            s.EmailMode = account.Checked ? "smtp" : outlook.Checked ? "outlook" : "manual";
            if (account.Checked)
            {
                s.SmtpFrom = from.Text.Trim(); s.SmtpUser = from.Text.Trim(); s.SmtpPassword = App.Protect(pass.Text);
                s.SmtpHost = host.Text.Trim(); s.SmtpPort = int.TryParse(port.Text.Trim(), out var pt) ? pt : 587;
            }
            Directory.CreateDirectory(App.SettingsDir);
            if (voiceText.Trim().Length > 0) App.WriteTextAtomic(App.VoicePath, App.Windows(App.Unix(voiceText).Trim()));
            if (namesText.Trim().Length > 0) App.WriteTextAtomic(App.NamesPath, App.Windows(App.Unix(namesText).Trim()));

            var folder = useDrive.Checked ? Store.DriveDefault : useDocs.Checked ? Store.DocumentsFallback : other.Text.Trim();
            if (!string.Equals(folder.TrimEnd('\\'), (Store.DataDir ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                try { var old = Store.DataDir; Store.Use(folder); if (old != null) Store.BringOverFrom(new[] { old }); s.DataFolder = folder; }
                catch (Exception ex) { Dialogs.Info(this, "I couldn't use that folder, so your articles stay in " + Store.DataDir + ". " + ex.Message); }
            }
            s.SetupDone = true;
            s.Save();
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
