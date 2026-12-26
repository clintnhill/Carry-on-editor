// Carry-on Editor: Settings (setup, the editor's instructions, the voice guide and the names list).
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Net;
using System.Windows.Forms;

namespace CarryOnEditor
{
    public class SettingsForm : Form
    {
        readonly Settings s;
        public bool WantsWizard;
        readonly TabControl tabs = new TabControl();
        TextBox key, name, pubName, pubEmail, folder, help, smtpFrom, smtpHost, smtpPort, smtpUser, smtpPass;
        ComboBox mailMode, model, ideasModel;
        Label modelNote;
        CheckBox bccMe, reviewEmail;
        TextBox instructions, voice, names, paper, subject, emailBody;
        Panel smtpPanel;

        public SettingsForm(Settings settings)
        {
            s = settings;
            Text = App.Name + " settings"; Font = Look.Big; Size = new Size(1220, 900); MinimumSize = new Size(1000, 760);
            StartPosition = FormStartPosition.CenterParent; BackColor = Color.White; AutoScaleMode = AutoScaleMode.Dpi; Fit.ToScreen(this); if (Look.AppIcon != null) Icon = Look.AppIcon;
            tabs.Dock = DockStyle.Fill; tabs.Font = new Font("Segoe UI Semibold", 15f); tabs.Padding = new Point(18, 8);
            tabs.TabPages.Add(SetupTab());
            tabs.TabPages.Add(EmailTab());
            tabs.TabPages.Add(TextTab("Editor instructions", out instructions, Gemini.Instructions(s),
                "This is what the editor is told each time. {Writer}, {Title}, {Names} and {VoiceGuide} are filled in by themselves. Keep the line ===== NOTES FOR THE WRITER ===== so the app can find the editor's note.",
                () => App.DefaultInstructions()));
            tabs.TabPages.Add(TextTab("Voice guide", out voice, File.Exists(App.VoicePath) ? App.ReadText(App.VoicePath) : App.ReadText(App.VoiceDefaultPath),
                "How the writer sounds, so the editor keeps it. It goes into the instructions where {VoiceGuide} is.",
                () => App.ReadText(App.VoiceDefaultPath)));
            tabs.TabPages.Add(TextTab("Names", out names, string.Join("\r\n", Names.List()),
                "The right spelling of people and places, one per line. The editor uses these exactly, and the app warns you if it changes any name.",
                () => App.ReadText(App.NamesDefaultPath)));

            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 92, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 14, 16, 14), BackColor = Color.FromArgb(249, 250, 251) };
            var save = Look.MakeButton("Save", "primary", 160); save.Click += (o, e) => { if (SaveAll()) Close(); };
            var cancel = Look.MakeButton("Cancel", "", 160); cancel.Click += (o, e) => Close();
            row.Controls.Add(save); row.Controls.Add(cancel);
            Controls.Add(tabs); Controls.Add(row);
            CancelButton = cancel;
        }

        static TextBox Field(Control parent, string label, ref int y, string value, bool secret = false, int width = 640)
        {
            parent.Controls.Add(new Label { Text = label, Location = new Point(24, y + 6), AutoSize = true, ForeColor = Look.Text });
            var t = new TextBox { Location = new Point(330, y), Width = width, Text = value ?? "", UseSystemPasswordChar = secret };
            parent.Controls.Add(t);
            Round.Frame(t, 10);
            y += 54;
            return t;
        }

        class Choice
        {
            public Models.Info Info; public bool Recommended;
            public override string ToString() => Models.Label(Info) + (Recommended ? "  (recommended)" : "");
        }

        ComboBox ModelBox(Control parent, string label, ref int y)
        {
            parent.Controls.Add(new Label { Text = label, Location = new Point(24, y + 6), AutoSize = true, ForeColor = Look.Text });
            var c = new ComboBox { Location = new Point(330, y), Width = 820, DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 14 };
            parent.Controls.Add(c);
            y += 58;
            return c;
        }

        static string Chosen(ComboBox c, string current) => c.SelectedItem is Choice ch ? ch.Info.Id : current;

        void FillModels(List<string> ids, string note)
        {
            void Fill(ComboBox c, string current, string recommended)
            {
                var keep = c.Items.Count > 0 ? Chosen(c, current) : current;
                c.BeginUpdate(); c.Items.Clear();
                foreach (var m in Models.Choices(ids, keep))
                    c.Items.Add(new Choice { Info = m, Recommended = m.Id == recommended });
                for (int i = 0; i < c.Items.Count; i++) if (((Choice)c.Items[i]).Info.Id.Equals(keep, StringComparison.OrdinalIgnoreCase)) c.SelectedIndex = i;
                c.EndUpdate();
            }
            Fill(model, s.Model, Models.EditDefault);
            Fill(ideasModel, s.PlannerModel, Models.IdeasDefault);
            modelNote.Text = note + " Smartest are at the top. Smarts and cost are rough guides from Google's own model tiers and price list ("
                + Models.AsOf + "), and $ is cheapest. On a free key, a model with no free plan won't work, so the app uses "
                + Models.Pretty(string.IsNullOrWhiteSpace(s.FallbackModel) ? Models.FallbackDefault : s.FallbackModel) + " instead. Polish It and ideas share each model's free daily allowance.";
        }

        // Asks Google in the background, so the window never waits on the internet.
        void AskGoogleForModels(string apiKey, bool tellMe)
        {
            if (string.IsNullOrWhiteSpace(apiKey)) { if (tellMe) Dialogs.Info(this, "Put in the Gemini key first."); return; }
            if (tellMe) modelNote.Text = "Asking Google which models your key can use...";
            System.Threading.Tasks.Task.Run(() =>
            {
                var found = Models.Fetch(apiKey, out var problem);
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed) return;
                        if (found != null && found.Count > 0)
                        {
                            s.AvailableModels = found;
                            FillModels(found, $"Google says your key can use these {found.Count} models (checked just now).");
                        }
                        else if (tellMe) FillModels(s.AvailableModels != null && s.AvailableModels.Count > 0 ? s.AvailableModels : Models.BuiltIn.ToList(), "I couldn't ask Google just now (" + (found == null ? problem : "it listed none") + "), so this is the list from before.");
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        TabPage SetupTab()
        {
            var page = new TabPage("Setup") { BackColor = Color.White, AutoScroll = true, Font = Look.Big };
            int y = 20;
            key = Field(page, "Gemini key", ref y, s.Key, true, 520);
            var getKey = new LinkLabel { Text = "Get a free key", Location = new Point(870, y - 48), AutoSize = true };
            getKey.LinkClicked += (o, e) => Process.Start(new ProcessStartInfo("https://aistudio.google.com/apikey") { UseShellExecute = true });
            page.Controls.Add(getKey);
            var check = Look.MakeButton("Check the key", "", 180); check.Height = 46; check.Font = Look.Small; check.Location = new Point(330, y - 4);
            check.Click += (o, e) => CheckKey();
            page.Controls.Add(check); y += 56;
            page.Controls.Add(new Label { Text = "Free from Google AI Studio. No card needed. On the free plan Google may use what is sent to improve its products.", Location = new Point(24, y), Size = new Size(1100, 34), ForeColor = Look.Muted, Font = Look.Small }); y += 48;
            name = Field(page, "Your name", ref y, s.SenderName);
            pubName = Field(page, "Publisher's name", ref y, s.PublisherName);
            pubEmail = Field(page, "Publisher's email", ref y, s.PublisherEmail);

            page.Controls.Add(new Label { Text = "How email goes out", Location = new Point(24, y + 6), AutoSize = true });
            mailMode = new ComboBox { Location = new Point(330, y), Width = 640, DropDownStyle = ComboBoxStyle.DropDownList };
            mailMode.Items.AddRange(new object[] { "Open a new email in my mail program", "Open it in Outlook (classic) for me to send", "Send it straight from my email account" });
            mailMode.SelectedIndex = s.EmailMode == "outlook" ? 1 : s.EmailMode == "smtp" ? 2 : 0;
            page.Controls.Add(mailMode); y += 58;

            smtpPanel = new Panel { Location = new Point(0, y), Size = new Size(1120, 530) };
            int sy = 0;
            smtpPanel.Controls.Add(new Label { Text = "  Fill in for", Location = new Point(24, 14), AutoSize = true });
            var gmailBtn = Look.MakeButton("Gmail", "", 140); gmailBtn.Height = 46; gmailBtn.Font = Look.Small; gmailBtn.Location = new Point(330, 6);
            var outlookBtn = Look.MakeButton("Outlook / Microsoft 365", "", 280); outlookBtn.Height = 46; outlookBtn.Font = Look.Small; outlookBtn.Location = new Point(484, 6);
            var providerNote = new LinkLabel { Location = new Point(330, 58), Size = new Size(780, 64), Font = Look.Small, ForeColor = Look.Muted, Text = "Pick one to fill in the mail server and port. You still type your email address and password." };
            smtpPanel.Controls.Add(gmailBtn); smtpPanel.Controls.Add(outlookBtn); smtpPanel.Controls.Add(providerNote);
            sy = 130;
            smtpFrom = Field(smtpPanel, "  Your email address", ref sy, s.SmtpFrom);
            smtpHost = Field(smtpPanel, "  Mail server", ref sy, s.SmtpHost);
            smtpPort = Field(smtpPanel, "  Port", ref sy, s.SmtpPort.ToString(), false, 140);
            smtpUser = Field(smtpPanel, "  User name", ref sy, s.SmtpUser);
            smtpPass = Field(smtpPanel, "  Password (app password)", ref sy, App.Unprotect(s.SmtpPassword), true);
            bccMe = new CheckBox { Text = "Send me a copy", Location = new Point(330, sy), AutoSize = true, Checked = s.SmtpBccMe };
            reviewEmail = new CheckBox { Text = "Let me look the email over first", Location = new Point(560, sy), AutoSize = true, Checked = s.ReviewEmail };
            smtpPanel.Controls.Add(bccMe); smtpPanel.Controls.Add(reviewEmail);
            var test = Look.MakeButton("Check email", "", 220); test.Height = 46; test.Font = Look.Small; test.Location = new Point(330, sy + 44);
            test.Click += (o, e) => TestEmail(test);
            smtpPanel.Controls.Add(test);
            void Fill(string host)
            {
                smtpHost.Text = host; smtpPort.Text = "587";
                if (smtpUser.Text.Trim().Length == 0) smtpUser.Text = smtpFrom.Text.Trim();
            }
            gmailBtn.Click += (o, e) =>
            {
                Fill("smtp.gmail.com");
                providerNote.Text = "Gmail needs an app password, not your regular one (2-Step Verification must be on). Make one here, then paste it in Password.";
                providerNote.Links.Clear(); providerNote.Links.Add(providerNote.Text.IndexOf("Make one here"), "Make one here".Length, "https://myaccount.google.com/apppasswords");
            };
            outlookBtn.Click += (o, e) =>
            {
                Fill("smtp.office365.com");
                providerNote.Links.Clear();
                providerNote.Text = "For a work or school Microsoft 365 account. Microsoft is turning off sending with a password by the end of January 2027. For a personal Outlook.com address, or if this fails, pick \"Open it in Outlook (classic)\" or \"Open a new email in my mail program\" above instead.";
            };
            providerNote.LinkClicked += (o, e) => { try { Process.Start(new ProcessStartInfo((string)e.Link.LinkData) { UseShellExecute = true }); } catch { } };
            page.Controls.Add(smtpPanel);
            mailMode.SelectedIndexChanged += (o, e) => smtpPanel.Visible = mailMode.SelectedIndex == 2;
            smtpPanel.Visible = mailMode.SelectedIndex == 2;
            y += 540;

            folder = Field(page, "Save articles in", ref y, Store.DataDir, false, 520);
            var browse = Look.MakeButton("Change...", "", 140); browse.Height = 46; browse.Font = Look.Small; browse.Location = new Point(870, y - 56);
            browse.Click += (o, e) => { using (var d = new FolderBrowserDialog { SelectedPath = folder.Text }) if (d.ShowDialog(this) == DialogResult.OK) folder.Text = d.SelectedPath; };
            page.Controls.Add(browse);
            var drive = Look.MakeButton("Use Google Drive", "", 220); drive.Height = 46; drive.Font = Look.Small; drive.Location = new Point(330, y - 4);
            drive.Click += (o, e) => folder.Text = Store.DriveDefault;
            page.Controls.Add(drive); y += 60;
            model = ModelBox(page, "Model for Polish It", ref y);
            ideasModel = ModelBox(page, "Model for ideas", ref y);
            var refresh = Look.MakeButton("Check which models I can use", "", 360); refresh.Height = 46; refresh.Font = Look.Small; refresh.Location = new Point(330, y - 4);
            refresh.Click += (o, e) => AskGoogleForModels(key.Text.Trim(), true);
            page.Controls.Add(refresh); y += 54;
            modelNote = new Label { Location = new Point(24, y), Size = new Size(1100, 96), ForeColor = Look.Muted, Font = Look.Small };
            page.Controls.Add(modelNote); y += 104;
            FillModels(s.AvailableModels != null && s.AvailableModels.Count > 0 ? s.AvailableModels : Models.BuiltIn.ToList(),
                s.AvailableModels != null && s.AvailableModels.Count > 0 ? "This is the list of models Google said your key can use." : "This is the built-in list. Click the button above to ask Google which ones your key can use.");
            Shown += (o, e) => { if (s.IsSetUp) AskGoogleForModels(s.Key, false); };
            help = Field(page, "Who to call for help", ref y, s.HelpContact);
            page.Controls.Add(new Label { Text = "Version " + App.VersionText, Location = new Point(24, y + 10), AutoSize = true, ForeColor = Look.Muted, Font = Look.Small });
            var walk = Look.MakeButton("Walk me through setup", "", 280); walk.Height = 46; walk.Font = Look.Small; walk.Location = new Point(584, y);
            walk.Click += (o, e) => { WantsWizard = true; Close(); };
            page.Controls.Add(walk);
            var upd = Look.MakeButton("Check for updates", "", 240); upd.Height = 46; upd.Font = Look.Small; upd.Location = new Point(330, y);
            upd.Click += (o, e) => CheckUpdates(upd);
            page.Controls.Add(upd);
            return page;
        }

        TabPage EmailTab()
        {
            var page = new TabPage("Email") { BackColor = Color.White, Font = Look.Big };
            int y = 20;
            paper = Field(page, "Newspaper", ref y, s.Paper);
            page.Controls.Add(new Label { Text = "As it reads in the email, like: the County Herald", Location = new Point(330, y - 10), AutoSize = true, ForeColor = Look.Muted, Font = Look.Small }); y += 34;
            subject = Field(page, "Subject", ref y, s.EmailSubject);
            page.Controls.Add(new Label { Text = "Message", Location = new Point(24, y + 6), AutoSize = true });
            emailBody = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Location = new Point(330, y), Size = new Size(800, 300), Font = new Font("Segoe UI", 16f), Text = App.Windows(s.EmailBody) };
            page.Controls.Add(emailBody); Round.Frame(emailBody, 12); y += 312;
            page.Controls.Add(new Label { Text = "{PublisherName}, {Paper}, {Title} and {SenderName} are filled in by themselves.", Location = new Point(330, y), AutoSize = true, ForeColor = Look.Muted, Font = Look.Small }); y += 40;
            var reset = Look.MakeButton("Reset to default", "", 220); reset.Location = new Point(330, y);
            reset.Click += (o, e) => emailBody.Text = App.Windows(Settings.DefaultEmailBody);
            page.Controls.Add(reset);
            return page;
        }

        TabPage TextTab(string title, out TextBox box, string value, string help, Func<string> reset)
        {
            var page = new TabPage(title) { BackColor = Color.White, Padding = new Padding(18) };
            var tip = new Label { Text = help, Dock = DockStyle.Top, Height = 74, ForeColor = Look.Muted, Font = Look.Small };
            var t = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 16f), Text = App.Windows(value), WordWrap = true };
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 76, Padding = new Padding(0, 12, 0, 0) };
            var r = Look.MakeButton("Reset to default", "", 220); r.Click += (o, e) => { if (Dialogs.Ask(this, "Put back the original text? Your changes on this page will be lost when you click Save.", "Put it back", "Keep mine")) t.Text = App.Windows(reset()); };
            var load = Look.MakeButton("Load from a file", "", 220);
            load.Click += (o, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "Text or Word files (*.txt;*.docx)|*.txt;*.docx", Title = "Pick the file for " + title })
                {
                    d.InitialDirectory = Directory.Exists(App.DriveDocuments) ? App.DriveDocuments : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                    if (Directory.Exists(downloads)) d.InitialDirectory = downloads;
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    try
                    {
                        var text = Docx.Read(d.FileName).Trim();
                        if (text.Length == 0) { Dialogs.Info(this, "That file looks empty."); return; }
                        t.Text = App.Windows(text);
                        Dialogs.Info(this, $"Loaded {Path.GetFileName(d.FileName)}. Click Save to keep it.");
                    }
                    catch (Exception ex) { Dialogs.Info(this, "I couldn't read that file. " + ex.Message); }
                }
            };
            row.Controls.Add(load);
            row.Controls.Add(r);
            page.Controls.Add(t); page.Controls.Add(tip); page.Controls.Add(row); Round.Frame(t, 12);
            box = t;
            return page;
        }

        async void CheckUpdates(Button b)
        {
            b.Enabled = false; var old = b.Text; b.Text = "Checking...";
            try
            {
                await System.Threading.Tasks.Task.Run(() => Updater.Check(s, true));
                if (string.IsNullOrEmpty(s.PendingUpdate))
                {
                    Dialogs.Info(this, App.Reachable("api.github.com") ? $"You have the newest version ({App.VersionText})." : "I couldn't reach the internet to check. Try again once you're online.");
                    return;
                }
                if (Dialogs.Ask(this, $"Version {s.PendingUpdateVersion} is ready. Install it now? {App.Name} closes, updates and opens again. Your articles and settings stay as they are.", "Install now", "Later"))
                {
                    SaveAll();
                    if (Updater.InstallPending(s, true)) Application.Exit();
                }
                else Dialogs.Info(this, $"OK. It installs by itself the next time you close {App.Name}.");
            }
            finally { b.Enabled = true; b.Text = old; }
        }

        void TestEmail(Button b)
        {
            var t = new Settings
            {
                SmtpFrom = smtpFrom.Text.Trim(), SmtpHost = smtpHost.Text.Trim(), SmtpUser = smtpUser.Text.Trim(),
                SmtpPassword = App.Protect(smtpPass.Text), SmtpPort = int.TryParse(smtpPort.Text.Trim(), out var p) ? p : 587, SenderName = name.Text.Trim(), SmtpBccMe = false
            };
            using (var f = new EmailCheckForm(t)) f.ShowDialog(this);
        }

        void CheckKey()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create($"https://generativelanguage.googleapis.com/v1beta/models/{Chosen(model, s.Model)}");
                req.Headers["x-goog-api-key"] = key.Text.Trim(); req.Timeout = 30000;
                using (req.GetResponse()) { }
                Dialogs.Info(this, "Google accepted the key. You're all set to send articles to the editor.");
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse r)
            {
                Dialogs.Info(this, (int)r.StatusCode == 404 ? "The key works, but that editing model isn't available. Try a newer model name." : "Google didn't accept that key. Copy it again from AI Studio and paste it here.");
            }
            catch (Exception ex) { Dialogs.Info(this, "I couldn't reach Google to check it. Are you online? (" + ex.Message + ")"); }
        }

        bool SaveAll()
        {
            var ins = App.Unix(instructions.Text).Trim();
            if (ins.IndexOf("NOTES FOR THE WRITER", StringComparison.OrdinalIgnoreCase) < 0)
            {
                tabs.SelectedIndex = 2;
                Dialogs.Info(this, "The editor instructions need the line ===== NOTES FOR THE WRITER ===== so the app can tell the article from the editor's note. Put it back, or click Reset to default.");
                return false;
            }
            if (!int.TryParse(smtpPort.Text.Trim(), out var port)) port = 587;

            s.GeminiKey = App.Protect(key.Text.Trim());
            s.SenderName = name.Text.Trim(); s.PublisherName = pubName.Text.Trim(); s.PublisherEmail = pubEmail.Text.Trim();
            s.EmailMode = mailMode.SelectedIndex == 1 ? "outlook" : mailMode.SelectedIndex == 2 ? "smtp" : "manual";
            s.SmtpFrom = smtpFrom.Text.Trim(); s.SmtpHost = smtpHost.Text.Trim(); s.SmtpPort = port; s.SmtpUser = smtpUser.Text.Trim();
            s.SmtpPassword = App.Protect(smtpPass.Text); s.SmtpBccMe = bccMe.Checked; s.ReviewEmail = reviewEmail.Checked;
            s.Model = Chosen(model, s.Model);
            s.PlannerModel = Chosen(ideasModel, s.PlannerModel);
            s.HelpContact = help.Text.Trim();
            s.Paper = paper.Text.Trim(); s.EmailSubject = subject.Text.Trim().Length > 0 ? subject.Text.Trim() : "New article: {Title}";
            s.EmailBody = App.Unix(emailBody.Text).Trim().Length > 0 ? App.Unix(emailBody.Text).Trim() : Settings.DefaultEmailBody;

            Directory.CreateDirectory(App.SettingsDir);
            if (ins == App.Unix(App.DefaultInstructions()).Trim()) { s.InstructionsCustom = false; try { File.Delete(App.InstructionsPath); } catch { } }
            else { s.InstructionsCustom = true; App.WriteTextAtomic(App.InstructionsPath, App.Windows(ins)); }
            App.WriteTextAtomic(App.VoicePath, App.Windows(App.Unix(voice.Text).Trim()));
            App.WriteTextAtomic(App.NamesPath, App.Windows(App.Unix(names.Text).Trim()));

            var newFolder = folder.Text.Trim();
            if (newFolder.Length > 0 && !string.Equals(newFolder.TrimEnd('\\'), (Store.DataDir ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var old = Store.DataDir;
                    Store.Use(newFolder);
                    int n = old == null ? 0 : Store.BringOverFrom(new[] { old });
                    s.DataFolder = newFolder;
                    Dialogs.Info(this, $"Articles are now saved in {newFolder}." + (n > 0 ? $" I copied {n} articles there. The old copies are still in {old}." : ""));
                }
                catch (Exception ex) { Dialogs.Info(this, "I couldn't use that folder. " + ex.Message); return false; }
            }
            s.Save();
            return true;
        }
    }
}
