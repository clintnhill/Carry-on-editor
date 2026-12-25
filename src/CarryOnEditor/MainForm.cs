// Carry-on Editor: the main window.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using WpfBox = System.Windows.Controls.TextBox;

namespace CarryOnEditor
{
    public class MainForm : Form
    {
        Settings settings;
        readonly CamoBanner banner = new CamoBanner();
        readonly ListView list = new ListView();
        readonly TextBox titleBox = new TextBox();
        readonly Label statusLine = new Label();
        readonly LinkLabel showNoteLink = new LinkLabel();
        readonly Panel notePanel = new Panel();
        readonly Label noteText = new Label();
        readonly LinkLabel originalLink = new LinkLabel();
        readonly LinkLabel hideLink = new LinkLabel();
        readonly Panel warnPanel = new Panel();
        readonly Label warnText = new Label();
        readonly ElementHost host = new ElementHost();
        readonly WpfBox editor = new WpfBox();
        readonly FlowLayoutPanel actions = new FlowLayoutPanel();
        Button sendBtn, publishBtn, takeBackBtn, wordBtn;
        readonly StatusStrip bar = new StatusStrip();
        readonly ToolStripStatusLabel barMsg = new ToolStripStatusLabel(), barWords = new ToolStripStatusLabel(), barOnline = new ToolStripStatusLabel();
        readonly Timer tick = new Timer { Interval = 15000 };
        readonly Timer saveSoon = new Timer { Interval = 1500 };
        readonly Panel main = new Panel();

        string currentId;
        bool loading, dirty, showingOriginal, workerBusy;
        int ticks;
        Dictionary<string, string> lastStatus = new Dictionary<string, string>();
        readonly string[] filesToAdd;

        public MainForm(Settings s, string[] files)
        {
            settings = s; filesToAdd = files ?? new string[0];
            Text = App.Name; Font = Look.Big; BackColor = Color.White; AutoScaleMode = AutoScaleMode.Dpi;
            Size = new Size(1440, 960); MinimumSize = new Size(1100, 760); StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            AllowDrop = true;
            Build();
            UpdateBanner();
            DragEnter += (o, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (o, e) => AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));
            Shown += (o, e) => OnFirstShow();
            FormClosing += (o, e) => SaveCurrent();
            FormClosed += (o, e) => { try { Updater.InstallPending(Settings.Load()); } catch { } };
        }

        void UpdateBanner()
        {
            banner.Title = string.IsNullOrWhiteSpace(settings.FirstName) ? App.Name : settings.FirstName + "'s " + App.Name;
            Text = banner.Title;
            banner.Invalidate();
        }

        // -------------------------------------------------------------- layout

        void Build()
        {
            // Sidebar
            var side = new Panel { Dock = DockStyle.Left, Width = 470, BackColor = Look.Side, Padding = new Padding(22, 22, 22, 18) };
            var newBtn = Look.MakeButton("+  New article", "primary", 426); newBtn.Dock = DockStyle.Top; newBtn.Height = 64;
            newBtn.Click += (o, e) => NewArticle();
            var heading = new Label { Text = "YOUR ARTICLES", Dock = DockStyle.Top, Height = 58, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Look.Muted, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(0, 0, 0, 8) };
            list.Dock = DockStyle.Fill; list.View = View.Details; list.HeaderStyle = ColumnHeaderStyle.None; list.FullRowSelect = true; list.MultiSelect = false;
            list.BorderStyle = BorderStyle.None; list.BackColor = Look.Side; list.Font = new Font("Segoe UI", 16f); list.SmallImageList = Icons.Make(); list.ShowItemToolTips = true; list.HideSelection = false;
            list.Columns.Add("Article", 400);
            list.SelectedIndexChanged += (o, e) => { if (list.SelectedItems.Count == 1) Open((string)list.SelectedItems[0].Tag); };
            list.Resize += (o, e) => { if (list.Columns.Count > 0) list.Columns[0].Width = list.ClientSize.Width - 4; };
            var sideButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 140, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Padding = new Padding(0, 10, 0, 0) };
            var addBtn = Look.MakeButton("Add a Word file", "", 200); addBtn.Click += (o, e) => PickFiles();
            var delBtn = Look.MakeButton("Delete", "", 120); delBtn.Click += (o, e) => DeleteCurrent();
            var setBtn = Look.MakeButton("Settings", "", 140); setBtn.Click += (o, e) => OpenSettings();
            sideButtons.Controls.AddRange(new Control[] { addBtn, delBtn, setBtn });
            foreach (Control c in sideButtons.Controls) c.Margin = new Padding(0, 0, 12, 10);
            side.Controls.Add(list); side.Controls.Add(heading); side.Controls.Add(newBtn); side.Controls.Add(sideButtons);

            // Main area
            main.Dock = DockStyle.Fill; main.Padding = new Padding(34, 22, 34, 16); main.BackColor = Color.White;
            titleBox.Dock = DockStyle.Top; titleBox.Font = new Font("Georgia", 26f, FontStyle.Bold); titleBox.BorderStyle = BorderStyle.None; titleBox.ForeColor = Look.Text;
            titleBox.Leave += (o, e) => SaveTitle();
            titleBox.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveTitle(); host.Focus(); editor.Focus(); } };
            var rule = new Panel { Dock = DockStyle.Top, Height = 2, BackColor = Look.Line };
            var statusRow = new Panel { Dock = DockStyle.Top, Height = 52 };
            statusLine.Dock = DockStyle.Fill; statusLine.ForeColor = Look.Muted; statusLine.Font = new Font("Segoe UI", 15f); statusLine.TextAlign = ContentAlignment.MiddleLeft;
            showNoteLink.Text = "Show what the editor changed"; showNoteLink.Dock = DockStyle.Right; showNoteLink.AutoSize = true; showNoteLink.Font = new Font("Segoe UI", 15f); showNoteLink.Padding = new Padding(0, 14, 0, 0); showNoteLink.Visible = false;
            showNoteLink.LinkClicked += (o, e) => { settings.ShowChangeNote = true; settings.Save(); Show(Current()); };
            statusRow.Controls.Add(statusLine); statusRow.Controls.Add(showNoteLink);

            notePanel.Dock = DockStyle.Top; notePanel.BackColor = Look.Note; notePanel.Padding = new Padding(22, 14, 22, 16); notePanel.Visible = false;
            var noteHead = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Look.Note };
            var noteTitle = new Label { Text = "What the editor changed", Dock = DockStyle.Left, AutoSize = true, Font = new Font("Segoe UI Semibold", 20f), ForeColor = Look.Text };
            hideLink.Text = "Hide"; hideLink.Dock = DockStyle.Right; hideLink.AutoSize = true; hideLink.Font = new Font("Segoe UI", 15f); hideLink.Padding = new Padding(18, 6, 0, 0);
            hideLink.LinkClicked += (o, e) => { settings.ShowChangeNote = false; settings.Save(); Show(Current()); };
            originalLink.Text = "See my original"; originalLink.Dock = DockStyle.Right; originalLink.AutoSize = true; originalLink.Font = new Font("Segoe UI", 15f); originalLink.Padding = new Padding(0, 6, 0, 0);
            originalLink.LinkClicked += (o, e) => ToggleOriginal();
            noteHead.Controls.Add(noteTitle); noteHead.Controls.Add(originalLink); noteHead.Controls.Add(hideLink);
            noteText.Dock = DockStyle.Top; noteText.AutoSize = false; noteText.Font = new Font("Segoe UI", 17f); noteText.ForeColor = Look.Text;
            notePanel.Controls.Add(noteText); notePanel.Controls.Add(noteHead);

            warnPanel.Dock = DockStyle.Top; warnPanel.BackColor = Look.Warn; warnPanel.Padding = new Padding(22, 12, 22, 12); warnPanel.Visible = false;
            warnText.Dock = DockStyle.Fill; warnText.Font = new Font("Segoe UI Semibold", 16f); warnText.ForeColor = Color.FromArgb(127, 29, 29);
            warnPanel.Controls.Add(warnText);
            var gap1 = new Panel { Dock = DockStyle.Top, Height = 12 };
            var gap2 = new Panel { Dock = DockStyle.Top, Height = 12 };

            editor.AcceptsReturn = true; editor.AcceptsTab = true; editor.TextWrapping = System.Windows.TextWrapping.Wrap;
            editor.VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto;
            editor.FontFamily = new System.Windows.Media.FontFamily("Georgia"); editor.FontSize = 26; editor.Padding = new System.Windows.Thickness(16, 12, 16, 12);
            editor.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(209, 213, 219));
            try { editor.SpellCheck.IsEnabled = true; } catch { }
            editor.TextChanged += (o, e) => OnTyped();
            editor.PreviewKeyDown += EditorKeyDown;
            host.Dock = DockStyle.Fill; host.Child = editor;

            actions.Dock = DockStyle.Bottom; actions.Height = 84; actions.Padding = new Padding(0, 20, 0, 0); actions.WrapContents = false;
            sendBtn = Look.MakeButton("Send to editor", "primary"); sendBtn.Click += (o, e) => SendToEditor();
            publishBtn = Look.MakeButton("Publish", "publish"); publishBtn.Click += (o, e) => PublishCurrent();
            takeBackBtn = Look.MakeButton("Take it back"); takeBackBtn.Click += (o, e) => TakeBack();
            wordBtn = Look.MakeButton("Save as Word file"); wordBtn.Click += (o, e) => SaveAsWord();
            actions.Controls.AddRange(new Control[] { sendBtn, publishBtn, takeBackBtn, wordBtn });

            main.Controls.Add(host); main.Controls.Add(gap2); main.Controls.Add(warnPanel); main.Controls.Add(gap1); main.Controls.Add(notePanel);
            main.Controls.Add(statusRow); main.Controls.Add(rule); main.Controls.Add(titleBox); main.Controls.Add(actions);

            bar.Font = new Font("Segoe UI", 14f); bar.SizingGrip = false;
            barMsg.Spring = true; barMsg.TextAlign = ContentAlignment.MiddleLeft;
            bar.Items.AddRange(new ToolStripItem[] { barMsg, barWords, barOnline });

            Controls.Add(main); Controls.Add(side); Controls.Add(bar); Controls.Add(banner);
            main.BringToFront();
            main.Resize += (o, e) => SizeNote();

            tick.Tick += (o, e) => OnTick();
            saveSoon.Tick += (o, e) => { saveSoon.Stop(); SaveCurrent(); };
        }

        void SizeNote()
        {
            if (!notePanel.Visible) return;
            int w = Math.Max(200, main.ClientSize.Width - main.Padding.Horizontal - notePanel.Padding.Horizontal);
            var h = TextRenderer.MeasureText(noteText.Text, noteText.Font, new Size(w, 0), TextFormatFlags.WordBreak).Height + 10;
            noteText.Height = Math.Min(h, 260);
            notePanel.Height = noteText.Height + 46 + notePanel.Padding.Vertical;
            if (warnPanel.Visible)
            {
                var wh = TextRenderer.MeasureText(warnText.Text, warnText.Font, new Size(w, 0), TextFormatFlags.WordBreak).Height + 10;
                warnPanel.Height = wh + warnPanel.Padding.Vertical;
            }
        }

        // -------------------------------------------------------------- startup and timer

        void OnFirstShow()
        {
            Reload();
            if (list.Items.Count > 0) list.Items[0].Selected = true; else ShowEmpty();
            AddFiles(filesToAdd);
            if (!settings.IsSetUp)
            {
                Dialogs.Info(this, "Welcome to " + App.Name + ". Let's set it up first: the free Gemini key, your name and your publisher's email. It only takes a minute.");
                OpenSettings();
            }
            barOnline.Text = "Checking the internet...";
            Task.Run(() => { var on = App.Online(); BeginInvoke((Action)(() => SetOnline(on))); Updater.Check(settings); BeginInvoke((Action)ShowUpdateNote); });
            tick.Start();
            KickWorker();
        }

        void SetOnline(bool on) { barOnline.Text = on ? "Online" : "Offline (you can keep writing)"; barOnline.ForeColor = on ? Look.Publish : Color.FromArgb(180, 83, 9); }

        void ShowUpdateNote()
        {
            var s = Settings.Load();
            if (!string.IsNullOrEmpty(s.PendingUpdate)) barMsg.Text = $"A new version ({s.PendingUpdateVersion}) is ready. It installs when you close {App.Name}.";
        }

        void OnTick()
        {
            ticks++;
            SaveCurrent();
            Reload();
            if (ticks % 2 == 0) KickWorker();
            if (ticks % 4 == 0) Task.Run(() => { var on = App.Online(); try { BeginInvoke((Action)(() => SetOnline(on))); } catch { } });
            if (ticks % 240 == 0) Task.Run(() => { Updater.Check(Settings.Load()); try { BeginInvoke((Action)ShowUpdateNote); } catch { } });
        }

        void KickWorker()
        {
            if (workerBusy) return;
            if (!Store.All().Any(a => a.Status == "Queued")) return;
            workerBusy = true;
            Task.Run(() =>
            {
                try { Worker.RunOnce(Settings.Load()); }
                finally { workerBusy = false; try { BeginInvoke((Action)Reload); } catch { } }
            });
        }

        // -------------------------------------------------------------- the list

        void Reload()
        {
            var all = Store.All();
            var now = all.ToDictionary(a => a.Id, a => a.Status + "|" + a.Title + "|" + a.Modified);
            bool same = now.Count == lastStatus.Count && now.All(kv => lastStatus.TryGetValue(kv.Key, out var v) && v == kv.Value);
            if (same && list.Items.Count == all.Count) return;
            foreach (var a in all)
                if (lastStatus.TryGetValue(a.Id, out var before) && before.StartsWith("Queued|") && a.Status == "Edited") barMsg.Text = $"The editor finished \"{a.Title}\".";
            lastStatus = now;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var a in all)
            {
                var key = a.Status == "Draft" && a.Rounds > 0 ? "Changed" : a.Status;
                var item = new ListViewItem(string.IsNullOrWhiteSpace(a.Title) ? "Untitled" : a.Title, key) { Tag = a.Id, ToolTipText = a.StatusText };
                if (a.Status == "Published") item.ForeColor = Look.Muted;
                list.Items.Add(item);
                if (a.Id == currentId) item.Selected = true;
            }
            list.EndUpdate();
            // If the article on screen changed on disk (the editor finished), show the new state.
            var cur = Current();
            if (cur != null && !dirty && lastShownStatus != cur.Status) Show(cur);
        }

        Article Current() => currentId == null ? null : Store.Get(currentId);

        void Open(string id)
        {
            if (id == currentId) return;
            SaveCurrent();
            currentId = id;
            showingOriginal = false;
            Show(Current());
        }

        string lastShownStatus;

        void ShowEmpty()
        {
            currentId = null; loading = true; titleBox.Text = ""; editor.Text = ""; loading = false;
            statusLine.Text = "Click New article to start writing."; notePanel.Visible = false; warnPanel.Visible = false; showNoteLink.Visible = false;
            foreach (Control c in actions.Controls) c.Visible = false;
            editor.IsReadOnly = true; titleBox.ReadOnly = true;
        }

        void Show(Article a)
        {
            if (a == null) { ShowEmpty(); return; }
            loading = true;
            lastShownStatus = a.Status;
            titleBox.ReadOnly = a.Status == "Queued";
            titleBox.Text = a.Title;
            var edited = a.Status == "Edited" || (a.Status == "Published" && a.EditedText.Length > 0);
            editor.Text = showingOriginal ? App.Windows(a.MyOriginal) : App.Windows(a.ShownText);
            editor.IsReadOnly = a.Status == "Queued" || showingOriginal;
            editor.Background = editor.IsReadOnly ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(249, 250, 251)) : System.Windows.Media.Brushes.White;
            loading = false; dirty = false;

            switch (a.Status)
            {
                case "Queued": statusLine.Text = "With the editor. It goes as soon as the laptop is online and comes back by itself."; break;
                case "Edited": statusLine.Text = showingOriginal ? "This is what you wrote. Click Back to the edited version to return." : "Edited. This is the editor's version, and you can still change it. When it's ready, click Publish."; break;
                case "Published": statusLine.Text = "Published " + (App.ParseTime(a.PublishedAt)?.LocalDateTime.ToString("dddd, MMMM d \\a\\t h:mm tt") ?? "") + "."; break;
                case "Problem": statusLine.Text = "The editor couldn't finish: " + a.LastError; break;
                default: statusLine.Text = a.Rounds > 0 ? "You changed it since the editor's last look. Click Send to editor to have it look again." : "Saves by itself as you type, with or without the internet."; break;
            }
            var noteWanted = edited && a.EditSummary.Length > 0;
            notePanel.Visible = noteWanted && settings.ShowChangeNote;
            showNoteLink.Visible = noteWanted && !settings.ShowChangeNote;
            noteText.Text = a.EditSummary;
            originalLink.Text = showingOriginal ? "Back to the edited version" : "See my original";
            warnPanel.Visible = edited && a.NameWarning.Length > 0;
            warnText.Text = "Check these names: " + a.NameWarning + ". The editor's version doesn't have them exactly the way you wrote them.";
            SizeNote();

            sendBtn.Visible = a.Status == "Draft" || a.Status == "Problem";
            Look.Retext(sendBtn, a.Status == "Problem" || a.Rounds > 0 ? "Send to editor again" : "Send to editor");
            publishBtn.Visible = a.Status != "Queued";
            Look.Retext(publishBtn, a.Status == "Published" ? "Publish again" : "Publish");
            takeBackBtn.Visible = a.Status == "Queued";
            wordBtn.Visible = true;
            barWords.Text = App.WordCount(editor.Text) + " words";
        }

        // -------------------------------------------------------------- typing and saving

        void EditorKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // Enter starts a new paragraph with an empty line before it. Shift+Enter is a plain line break.
            if (e.Key != System.Windows.Input.Key.Enter || editor.IsReadOnly) return;
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0) return;
            var before = editor.Text.Substring(0, editor.CaretIndex);
            var insert = before.Length == 0 || before.EndsWith("\n") ? "\r\n" : "\r\n\r\n";
            int at = editor.CaretIndex;
            editor.SelectedText = "";
            editor.Text = editor.Text.Insert(at, insert);
            editor.CaretIndex = at + insert.Length;
            e.Handled = true;
        }

        void OnTyped()
        {
            if (loading || currentId == null) return;
            barWords.Text = App.WordCount(editor.Text) + " words";
            dirty = true; saveSoon.Stop(); saveSoon.Start();
            var a = Current();
            if (a != null && (a.Status == "Edited" || a.Status == "Published") && !showingOriginal)
            {
                // He's changing the editor's version: it becomes his draft again, ready for another look.
                SaveCurrent();
            }
        }

        void SaveTitle()
        {
            if (currentId == null) return;
            var t = titleBox.Text.Trim();
            if (t.Length == 0) return;
            Store.Update(currentId, a => a.Title = t);
            Reload();
        }

        void SaveCurrent()
        {
            if (!dirty || currentId == null || showingOriginal) return;
            dirty = false;
            var text = App.Unix(editor.Text);
            var a = Store.Update(currentId, x =>
            {
                if (x.Status == "Queued") return;
                if (x.Status == "Edited" || (x.Status == "Published" && x.EditedText.Length > 0))
                {
                    if (text == App.Unix(x.EditedText)) return;
                    if (string.IsNullOrEmpty(x.OriginalText)) x.OriginalText = x.Text;
                    x.Status = "Draft"; x.NameWarning = "";
                }
                x.Text = text;
            });
            barMsg.Text = "Saved at " + DateTime.Now.ToString("h:mm tt");
            if (a != null && a.Status != lastShownStatus) { int caret = editor.CaretIndex; Show(a); editor.CaretIndex = Math.Min(caret, editor.Text.Length); Reload(); }
        }

        // -------------------------------------------------------------- the buttons

        void NewArticle()
        {
            SaveCurrent();
            var a = Store.Create("New article", "");
            currentId = a.Id; showingOriginal = false;
            Reload(); Show(a);
            titleBox.Focus(); titleBox.SelectAll();
        }

        void SendToEditor()
        {
            if (!settings.IsSetUp) { Dialogs.Info(this, "First add the free Gemini key in Settings."); OpenSettings(); return; }
            SaveCurrent();
            var a = Current(); if (a == null) return;
            if (App.Unix(a.Text).Trim().Length == 0) { Dialogs.Info(this, "This article is empty. Write something first."); return; }
            Store.Update(a.Id, x => { x.Text = App.Unix(Spacing.Tidy(x.Text)); x.Status = "Queued"; x.QueuedAt = App.NowText(); x.LastError = ""; });
            Reload(); Show(Current());
            barMsg.Text = $"\"{a.Title}\" is with the editor.";
            KickWorker();
        }

        void TakeBack()
        {
            var a = Current(); if (a == null || a.Status != "Queued") return;
            Store.Update(a.Id, x => { if (x.Status == "Queued") x.Status = "Draft"; });
            Reload(); Show(Current());
        }

        void PublishCurrent()
        {
            SaveCurrent();
            var a = Current(); if (a == null) return;
            if (string.IsNullOrWhiteSpace(settings.PublisherEmail)) { Dialogs.Info(this, "Add your publisher's email address in Settings first."); OpenSettings(); return; }
            if (App.Unix(a.PublishText).Trim().Length == 0) { Dialogs.Info(this, "This article is empty."); return; }
            var how = a.Status == "Edited" ? "with the editor's changes" : (a.Rounds > 0 ? "with your latest changes" : "as you wrote it");
            if (!Dialogs.Ask(this, $"Publish \"{a.Title}\" {how}?\r\n\r\nThis emails it to your publisher, {settings.PublisherEmail}, as a Word file.", "Publish", "Not yet")) return;
            try
            {
                Cursor = Cursors.WaitCursor;
                var r = Publisher.Publish(a, settings, ReviewEmail);
                Cursor = Cursors.Default;
                if (!r.Done) { barMsg.Text = r.Message; return; }
                Store.Update(a.Id, x => { x.Status = "Published"; x.PublishedAt = App.NowText(); x.PublishedFile = r.File; if (a.Status != "Edited") x.EditedText = ""; });
                Reload(); Show(Current());
                Dialogs.Info(this, r.Message);
            }
            catch (Exception ex) { Cursor = Cursors.Default; App.Log("Publish failed: " + ex); Dialogs.Info(this, "It didn't publish. " + ex.Message); }
        }

        (bool, string, string) ReviewEmail(string to, string subject, string body, string attachment)
        {
            using (var f = new Form { Text = App.Name + "  -  Email to publisher", Size = new Size(1000, 720), StartPosition = FormStartPosition.CenterParent, Font = Look.Big, AutoScaleMode = AutoScaleMode.Dpi })
            {
                var info = new Label { Text = $"To:  {to}\r\nAttached:  {attachment}", Dock = DockStyle.Top, Height = 80, Padding = new Padding(12) };
                var subj = new TextBox { Text = subject, Dock = DockStyle.Top };
                var bodyBox = new TextBox { Text = body, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 18f) };
                var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 84, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12) };
                var send = Look.MakeButton("Send it", "primary"); send.DialogResult = DialogResult.OK;
                var cancel = Look.MakeButton("Don't send"); cancel.DialogResult = DialogResult.Cancel;
                row.Controls.Add(send); row.Controls.Add(cancel);
                f.Controls.Add(bodyBox); f.Controls.Add(subj); f.Controls.Add(info); f.Controls.Add(row);
                f.AcceptButton = send; f.CancelButton = cancel;
                return (f.ShowDialog(this) == DialogResult.OK, subj.Text, bodyBox.Text);
            }
        }

        void SaveAsWord()
        {
            SaveCurrent();
            var a = Current(); if (a == null) return;
            using (var d = new SaveFileDialog { Filter = "Word document (*.docx)|*.docx", FileName = App.SafeFileName(a.Title) + ".docx" })
            {
                d.InitialDirectory = Directory.Exists(App.DriveDocuments) ? App.DriveDocuments : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { Docx.Write(d.FileName, a.Title, showingOriginal ? a.MyOriginal : a.ShownText); barMsg.Text = "Saved " + Path.GetFileName(d.FileName); }
                catch (Exception ex) { Dialogs.Info(this, "I couldn't save that Word file. " + ex.Message); }
            }
        }

        void PickFiles()
        {
            using (var d = new OpenFileDialog { Filter = "Word or text files (*.docx;*.txt)|*.docx;*.txt", Multiselect = true })
            {
                d.InitialDirectory = Directory.Exists(App.DriveDocuments) ? App.DriveDocuments : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames);
            }
        }

        public void AddFiles(string[] files)
        {
            Article last = null; var problems = new List<string>();
            foreach (var f in files ?? new string[0])
            {
                try
                {
                    var text = Docx.Read(f);
                    if (text.Trim().Length == 0) { problems.Add(Path.GetFileName(f) + " looks empty."); continue; }
                    last = Store.Create(Path.GetFileNameWithoutExtension(f), App.Unix(Spacing.Tidy(text)));
                }
                catch (Exception ex) { problems.Add(Path.GetFileName(f) + ": " + ex.Message); }
            }
            if (last != null) { currentId = last.Id; showingOriginal = false; Reload(); Show(last); }
            if (problems.Count > 0) Dialogs.Info(this, string.Join("\r\n\r\n", problems));
        }

        void DeleteCurrent()
        {
            var a = Current(); if (a == null) return;
            if (!Dialogs.Ask(this, $"Delete \"{a.Title}\"?\r\n\r\nIt goes to the Deleted folder in {Store.DataDir}, in case you need it back.", "Delete", "Keep it")) return;
            Store.Delete(a.Id);
            currentId = null; Reload();
            if (list.Items.Count > 0) list.Items[0].Selected = true; else ShowEmpty();
        }

        void ToggleOriginal()
        {
            SaveCurrent();
            showingOriginal = !showingOriginal;
            Show(Current());
        }

        void OpenSettings()
        {
            SaveCurrent();
            using (var f = new SettingsForm(settings)) f.ShowDialog(this);
            settings = Settings.Load();
            UpdateBanner();
            lastStatus.Clear(); Reload();
            Show(Current());
            KickWorker();
        }
    }
}
