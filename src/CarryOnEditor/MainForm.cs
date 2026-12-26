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
        readonly RoundPanel notePanel = new RoundPanel();
        readonly Label noteText = new Label();
        readonly LinkLabel originalLink = new LinkLabel();
        readonly LinkLabel hideLink = new LinkLabel();
        readonly RoundPanel warnPanel = new RoundPanel();
        readonly Panel warnRows = new Panel();
        readonly Timer warnSoon = new Timer { Interval = 700 };
        string warnKey = "";
        List<Names.Flag> flags = new List<Names.Flag>();
        readonly RoundPanel findBar = new RoundPanel();
        readonly TextBox findBox = new TextBox();
        readonly Label findMsg = new Label();
        readonly ElementHost host = new ElementHost();
        readonly WpfBox editor = new WpfBox();
        readonly FlowLayoutPanel actions = new FlowLayoutPanel();
        Button sendBtn, publishBtn, takeBackBtn, wordBtn, copyBtn;
        readonly StatusStrip bar = new StatusStrip();
        readonly ToolStripStatusLabel barMsg = new ToolStripStatusLabel(), barWords = new ToolStripStatusLabel(), barOnline = new ToolStripStatusLabel(), barSync = new ToolStripStatusLabel();
        readonly Timer tick = new Timer { Interval = 15000 };
        readonly Timer saveSoon = new Timer { Interval = 1500 };
        readonly Panel main = new Panel();
        readonly RoundPanel editorFrame = new RoundPanel();
        readonly IdeaView ideaView = new IdeaView();
        readonly ListView ideaList = new ListView();
        RoundButton tabIdeas, tabArticles;
        Button newBtn, addBtn;
        Label sideHeading;
        readonly LinkLabel planLink = new LinkLabel();
        NotifyIcon tray;
        string mode = "articles";

        string currentId;
        bool loading, dirty, showingOriginal, workerBusy;
        int ticks;
        Dictionary<string, string> lastStatus = new Dictionary<string, string>();
        readonly string[] filesToAdd;

        public MainForm(Settings s, string[] files)
        {
            settings = s; filesToAdd = files ?? new string[0];
            Text = App.Name; Font = Look.Big; BackColor = Color.White; AutoScaleMode = AutoScaleMode.Dpi;
            Size = new Size(1440, 960); MinimumSize = new Size(1100, 760); StartPosition = FormStartPosition.CenterScreen; WindowState = FormWindowState.Maximized;
            try { Icon = Look.AppIcon ?? Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            AllowDrop = true;
            Build();
            UpdateBanner();
            DragEnter += (o, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (o, e) => AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));
            Shown += (o, e) => OnFirstShow();
            FormClosing += (o, e) =>
            {
                SaveCurrent();
                try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { }
                if (!DiskQueue.Flush(8000)) App.Log($"{DiskQueue.Count} saves still on their way to the folder; they finish next time.");
            };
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
            newBtn = Look.MakeButton("+  New article", "primary", 426); newBtn.Dock = DockStyle.Top; newBtn.Height = 64;
            newBtn.Click += (o, e) => { if (mode == "ideas") NewIdea(); else NewArticle(); };
            var heading = sideHeading = new Label { Text = "YOUR ARTICLES", Dock = DockStyle.Top, Height = 58, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Look.Muted, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(0, 0, 0, 8) };
            // Ideas | Articles
            var tabBar = new Panel { Dock = DockStyle.Top, Height = 84, BackColor = Look.Side, Padding = new Padding(0, 0, 0, 16) };
            var tabTrack = new RoundPanel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(229, 231, 235), Radius = 16, Padding = new Padding(4) };
            tabIdeas = new RoundButton { Text = "Ideas", Font = Look.Button, Dock = DockStyle.Left, Width = 209, Radius = 13, Cursor = Cursors.Hand };
            tabArticles = new RoundButton { Text = "Articles", Font = Look.Button, Dock = DockStyle.Fill, Radius = 13, Cursor = Cursors.Hand };
            tabIdeas.Click += (o, e) => SetMode("ideas"); tabArticles.Click += (o, e) => SetMode("articles");
            tabTrack.Controls.Add(tabArticles); tabTrack.Controls.Add(tabIdeas);
            tabTrack.Resize += (o, e) => tabIdeas.Width = (tabTrack.ClientSize.Width - 8) / 2;
            tabBar.Controls.Add(tabTrack);
            ideaList.Dock = DockStyle.Fill; ideaList.View = View.Details; ideaList.HeaderStyle = ColumnHeaderStyle.None; ideaList.FullRowSelect = true; ideaList.MultiSelect = false;
            ideaList.BorderStyle = BorderStyle.None; ideaList.BackColor = Look.Side; ideaList.Font = new Font("Segoe UI", 16f); ideaList.HideSelection = false; ideaList.Visible = false;
            ideaList.SmallImageList = new ImageList { ImageSize = new Size(1, 92) };
            ideaList.Columns.Add("Idea", 400);
            ideaList.OwnerDraw = true;
            ideaList.DrawColumnHeader += (o, e) => e.DrawDefault = true;
            ideaList.DrawItem += (o, e) => { };
            ideaList.DrawSubItem += DrawIdeaRow;
            ideaList.Resize += (o, e) => { if (ideaList.Columns.Count > 0) ideaList.Columns[0].Width = ideaList.ClientSize.Width - 4; };
            ideaList.SelectedIndexChanged += (o, e) => { if (ideaList.SelectedItems.Count == 1) OpenIdea((string)ideaList.SelectedItems[0].Tag); };
            list.Dock = DockStyle.Fill; list.View = View.Details; list.HeaderStyle = ColumnHeaderStyle.None; list.FullRowSelect = true; list.MultiSelect = false;
            list.BorderStyle = BorderStyle.None; list.BackColor = Look.Side; list.Font = new Font("Segoe UI", 16f); list.SmallImageList = Icons.Make(); list.ShowItemToolTips = true; list.HideSelection = false;
            list.Columns.Add("Article", 400);
            list.OwnerDraw = true;
            list.DrawColumnHeader += (o, e) => e.DrawDefault = true;
            list.DrawItem += (o, e) => { };
            list.DrawSubItem += DrawRow;
            list.MouseMove += (o, e) => { var it = list.GetItemAt(e.X, e.Y); if (it != hoverItem) { var old = hoverItem; hoverItem = it; if (old != null) list.Invalidate(old.Bounds); if (it != null) list.Invalidate(it.Bounds); } };
            list.MouseLeave += (o, e) => { if (hoverItem != null) { var old = hoverItem; hoverItem = null; list.Invalidate(old.Bounds); } };
            list.SelectedIndexChanged += (o, e) => { if (list.SelectedItems.Count == 1) Open((string)list.SelectedItems[0].Tag); };
            list.Resize += (o, e) => { if (list.Columns.Count > 0) list.Columns[0].Width = list.ClientSize.Width - 4; };
            var sideButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 140, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Padding = new Padding(0, 10, 0, 0) };
            addBtn = Look.MakeButton("Add a Word file", "", 200); addBtn.Click += (o, e) => PickFiles();
            var delBtn = Look.MakeButton("Delete", "", 120); delBtn.Click += (o, e) => { if (mode == "ideas") DeleteIdea(); else DeleteCurrent(); };
            sideButtons.Controls.AddRange(new Control[] { addBtn, delBtn });
            sideButtons.Height = 84;
            foreach (Control c in sideButtons.Controls) c.Margin = new Padding(0, 0, 12, 10);
            side.Controls.Add(list); side.Controls.Add(ideaList); side.Controls.Add(heading); side.Controls.Add(newBtn); side.Controls.Add(tabBar); side.Controls.Add(sideButtons);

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
            planLink.Text = "See my plan"; planLink.Dock = DockStyle.Right; planLink.AutoSize = true; planLink.Font = new Font("Segoe UI", 15f); planLink.Padding = new Padding(18, 14, 0, 0); planLink.Visible = false;
            planLink.LinkClicked += (o, e) => ShowPlan();
            statusRow.Controls.Add(statusLine); statusRow.Controls.Add(showNoteLink); statusRow.Controls.Add(planLink);

            notePanel.Dock = DockStyle.Top; notePanel.Radius = 16; notePanel.Border = Color.FromArgb(240, 222, 160); notePanel.BackColor = Look.Note; notePanel.Padding = new Padding(22, 14, 22, 16); notePanel.Visible = false;
            var noteHead = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Look.Note };
            var noteTitle = new Label { Text = "What the editor changed", Dock = DockStyle.Left, AutoSize = true, Font = new Font("Segoe UI Semibold", 20f), ForeColor = Look.Text };
            hideLink.Text = "Hide"; hideLink.Dock = DockStyle.Right; hideLink.AutoSize = true; hideLink.Font = new Font("Segoe UI", 15f); hideLink.Padding = new Padding(18, 6, 0, 0);
            hideLink.LinkClicked += (o, e) => { settings.ShowChangeNote = false; settings.Save(); Show(Current()); };
            originalLink.Text = "See my original"; originalLink.Dock = DockStyle.Right; originalLink.AutoSize = true; originalLink.Font = new Font("Segoe UI", 15f); originalLink.Padding = new Padding(0, 6, 0, 0);
            originalLink.LinkClicked += (o, e) => ToggleOriginal();
            noteHead.Controls.Add(noteTitle); noteHead.Controls.Add(originalLink); noteHead.Controls.Add(hideLink);
            noteText.Dock = DockStyle.Top; noteText.AutoSize = false; noteText.Font = new Font("Segoe UI", 17f); noteText.ForeColor = Look.Text;
            notePanel.Controls.Add(noteText); notePanel.Controls.Add(noteHead);

            warnPanel.Dock = DockStyle.Top; warnPanel.Radius = 16; warnPanel.Border = Color.FromArgb(248, 190, 190); warnPanel.BackColor = Look.Warn; warnPanel.Padding = new Padding(22, 12, 22, 12); warnPanel.Visible = false;
            var warnHead = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Look.Warn };
            var warnTitle = new Label { Text = "Check these names", Dock = DockStyle.Left, AutoSize = true, Font = new Font("Segoe UI Semibold", 20f), ForeColor = Color.FromArgb(127, 29, 29), Padding = new Padding(0, 4, 0, 0) };
            var allFine = Look.MakeButton("They all look fine", "", 220); allFine.Font = Look.Small; allFine.Height = 46; allFine.Dock = DockStyle.Right;
            allFine.Click += (o, e) => NamesAllFine();
            warnHead.Controls.Add(warnTitle); warnHead.Controls.Add(allFine);
            warnRows.Dock = DockStyle.Fill; warnRows.AutoScroll = true; warnRows.BackColor = Look.Warn;
            warnPanel.Controls.Add(warnRows); warnPanel.Controls.Add(warnHead);
            warnSoon.Tick += (o, e) => { warnSoon.Stop(); UpdateWarnings(); };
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
            editor.BorderThickness = new System.Windows.Thickness(0);
            editorFrame.Dock = DockStyle.Fill; editorFrame.BackColor = Color.White; editorFrame.Border = Look.Line; editorFrame.Radius = 16; editorFrame.Padding = new Padding(8, 8, 4, 8); editorFrame.Focus = host;
            editorFrame.Controls.Add(host);
            editor.GotKeyboardFocus += (o, e) => editorFrame.Invalidate(); editor.LostKeyboardFocus += (o, e) => editorFrame.Invalidate();
            editor.IsInactiveSelectionHighlightEnabled = true;

            // Find (Ctrl+F)
            findBar.Dock = DockStyle.Top; findBar.Height = 68; findBar.Radius = 14; findBar.Visible = false; findBar.BackColor = Look.Side; findBar.Padding = new Padding(12, 10, 12, 10);
            var findLabel = new Label { Text = "Find:", AutoSize = true, Location = new Point(14, 18) };
            findBox.Location = new Point(90, 16); findBox.Width = 420;
            findBox.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.F3) { e.SuppressKeyPress = true; FindNext(findBox.Text); } else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; HideFind(); } };
            var findNext = Look.MakeButton("Find next", "", 140); findNext.Height = 44; findNext.Font = Look.Small; findNext.Location = new Point(524, 10); findNext.Click += (o, e) => FindNext(findBox.Text);
            var findClose = Look.MakeButton("Close", "", 100); findClose.Height = 44; findClose.Font = Look.Small; findClose.Location = new Point(678, 10); findClose.Click += (o, e) => HideFind();
            findMsg.AutoSize = true; findMsg.Location = new Point(796, 18); findMsg.ForeColor = Look.Muted;
            findBar.Controls.AddRange(new Control[] { findLabel, findBox, findNext, findClose, findMsg });
            Round.Frame(findBox, 10);
            KeyPreview = true;

            actions.Dock = DockStyle.Bottom; actions.Height = 84; actions.Padding = new Padding(0, 20, 0, 0); actions.WrapContents = false;
            sendBtn = Look.MakeButton("Polish It", "primary"); sendBtn.Click += (o, e) => SendToEditor();
            publishBtn = Look.MakeButton("Publish", "publish"); publishBtn.Click += (o, e) => PublishCurrent();
            takeBackBtn = Look.MakeButton("Take it back"); takeBackBtn.Click += (o, e) => TakeBack();
            wordBtn = Look.MakeButton("Save as Word file"); wordBtn.Click += (o, e) => SaveAsWord();
            copyBtn = Look.MakeButton("Copy all", "", 140); copyBtn.Click += (o, e) => CopyAll();
            actions.Controls.AddRange(new Control[] { sendBtn, publishBtn, takeBackBtn, wordBtn, copyBtn });

            main.Controls.Add(editorFrame); main.Controls.Add(findBar); main.Controls.Add(gap2); main.Controls.Add(warnPanel); main.Controls.Add(gap1); main.Controls.Add(notePanel);
            main.Controls.Add(statusRow); main.Controls.Add(rule); main.Controls.Add(titleBox); main.Controls.Add(actions);

            bar.Font = new Font("Segoe UI", 14f); bar.SizingGrip = false;
            barMsg.Spring = true; barMsg.TextAlign = ContentAlignment.MiddleLeft;
            barSync.Padding = new Padding(0, 0, 24, 0);
            bar.Items.AddRange(new ToolStripItem[] { barMsg, barSync, barWords, barOnline });

            ideaView.GetSettings = () => settings;
            ideaView.Changed = i => ReloadIdeas();
            ideaView.Say = t => barMsg.Text = t;
            ideaView.OpenArticle = id => { SetMode("articles"); currentId = null; Reload(); OpenAndSelect(id); };
            Controls.Add(ideaView); Controls.Add(main); Controls.Add(side); Controls.Add(bar); Controls.Add(banner);
            var gear = new RoundButton { Text = "\u2699  Settings", Font = new Font("Segoe UI Symbol", 17f), ForeColor = Color.White, BackColor = Color.FromArgb(20, 36, 24), Border = Color.FromArgb(128, 135, 88), Radius = 16, Size = new Size(200, 60), Cursor = Cursors.Hand, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            gear.Location = new Point(banner.Width - gear.Width - 24, 22);
            gear.Region = new Region(Round.Path(new RectangleF(0, 0, gear.Width, gear.Height), 16));
            gear.Click += (o, e) => OpenSettings();
            banner.Controls.Add(gear);
            banner.Resize += (o, e) => gear.Location = new Point(banner.Width - gear.Width - 24, 22);
            main.BringToFront();
            main.Resize += (o, e) => SizeNote();

            tick.Tick += (o, e) => OnTick();
            saveSoon.Tick += (o, e) => { saveSoon.Stop(); SaveCurrent(); };
        }

        ListViewItem hoverItem;
        Font boldRow;

        // Each article row: a rounded highlight when picked or under the mouse, the status icon, then the title.
        void DrawRow(object sender, DrawListViewSubItemEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(Look.Side)) g.FillRectangle(bg, e.Bounds);
            var r = new RectangleF(e.Bounds.X + 2, e.Bounds.Y + 3, e.Bounds.Width - 6, e.Bounds.Height - 6);
            if (e.Item.Selected || e.Item == hoverItem)
                using (var path = Round.Path(r, 12))
                using (var b = new SolidBrush(e.Item.Selected ? Look.Selected : Color.FromArgb(232, 234, 238))) g.FillPath(b, path);
            if (e.Item.Selected)
                using (var bar = Round.Path(new RectangleF(r.X + 4, r.Y + 10, 5, r.Height - 20), 2.5f))
                using (var b = new SolidBrush(Look.Accent)) g.FillPath(b, bar);
            var img = list.SmallImageList;
            int ix = e.Bounds.X + 12;
            if (img != null && !string.IsNullOrEmpty(e.Item.ImageKey) && img.Images.ContainsKey(e.Item.ImageKey))
                g.DrawImage(img.Images[e.Item.ImageKey], ix, e.Bounds.Y + (e.Bounds.Height - img.ImageSize.Height) / 2);
            else if (img != null && e.Item.ImageIndex >= 0 && e.Item.ImageIndex < img.Images.Count)
                g.DrawImage(img.Images[e.Item.ImageIndex], ix, e.Bounds.Y + (e.Bounds.Height - img.ImageSize.Height) / 2);
            var tr = new Rectangle(ix + 54, e.Bounds.Y, e.Bounds.Right - ix - 62, e.Bounds.Height);
            TextRenderer.DrawText(g, e.Item.Text, e.Item.Selected ? (boldRow ?? (boldRow = new Font(list.Font, FontStyle.Bold))) : list.Font, tr, e.Item.ForeColor == Color.Empty || e.Item.ForeColor == list.ForeColor ? Look.Text : e.Item.ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        void SizeWarnings()
        {
            if (!warnPanel.Visible) return;
            warnPanel.Height = 54 + Math.Min(flags.Count, 3) * RowHeight + warnPanel.Padding.Vertical + 4;
        }

        void SizeNote()
        {
            if (!notePanel.Visible) { SizeWarnings(); return; }
            int w = Math.Max(200, main.ClientSize.Width - main.Padding.Horizontal - notePanel.Padding.Horizontal);
            var h = TextRenderer.MeasureText(noteText.Text, noteText.Font, new Size(w, 0), TextFormatFlags.WordBreak).Height + 10;
            noteText.Height = Math.Min(h, 260);
            notePanel.Height = noteText.Height + 46 + notePanel.Padding.Vertical;
            SizeWarnings();
        }

        // -------------------------------------------------------------- startup and timer

        void OnFirstShow()
        {
            Reload();
            if (list.Items.Count > 0) list.Items[0].Selected = true; else ShowEmpty();
            ReloadIdeas();
            SetMode(filesToAdd.Length > 0 ? "articles" : settings.LastTab == "ideas" ? "ideas" : "articles");
            AddFiles(filesToAdd);
            CheckReminders();
            if (!settings.SetupDone) RunWizard();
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
            if (ticks % 2 == 1 && !refreshing)
            {
                refreshing = true;
                Task.Run(() => { try { Store.Refresh(); IdeaStore.Refresh(); } catch (Exception ex) { App.Log("Refresh: " + ex.Message); } finally { refreshing = false; } });
            }
            ShowSaveState();
            if (ticks % 240 == 0) Task.Run(() => { Updater.Check(Settings.Load()); try { BeginInvoke((Action)ShowUpdateNote); } catch { } });
            if (ticks % 240 == 120) CheckReminders();
        }

        volatile bool refreshing;
        bool toldWaiting;

        // When Google Drive (or the network) is slow, saves wait on this laptop; say so, and say when they've landed.
        void ShowSaveState()
        {
            var waiting = DiskQueue.Waiting;
            if (waiting > TimeSpan.FromSeconds(20))
            {
                barSync.Text = "Saved on this laptop. Copying to your folder when the connection allows.";
                barSync.ForeColor = Color.FromArgb(180, 83, 9);
                toldWaiting = true;
            }
            else if (DiskQueue.Count == 0 && toldWaiting) { barSync.Text = "All saved to your folder."; barSync.ForeColor = Look.Publish; toldWaiting = false; }
            else if (DiskQueue.Count == 0 && barSync.Text.StartsWith("All saved") && ticks % 8 == 0) barSync.Text = "";
        }

        void KickWorker()
        {
            if (workerBusy) return;
            if (!Store.Peek().Any(a => a.Status == "Queued")) return;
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
            var all = Store.Peek();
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
            if (tabIdeas != null) StyleTabs();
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
            titleBox.SelectionStart = 0; titleBox.SelectionLength = 0;
            BeginInvoke((Action)(() => { titleBox.SelectionStart = 0; titleBox.ScrollToCaret(); }));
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
                default: statusLine.Text = a.Rounds > 0 ? "You changed it since the editor's last look. Click Polish It to have the editor look again." : "Saves by itself as you type, with or without the internet."; break;
            }
            planLink.Visible = a.IdeaId.Length > 0 && IdeaStore.Get(a.IdeaId) != null;
            if (DateTime.TryParse(a.PublishBy, out var pubBy) && a.Status != "Published") statusLine.Text += "   " + Idea.DueText(pubBy.Date) + ".";
            var noteWanted = edited && a.EditSummary.Length > 0;
            notePanel.Visible = noteWanted && settings.ShowChangeNote;
            showNoteLink.Visible = noteWanted && !settings.ShowChangeNote;
            noteText.Text = a.EditSummary;
            originalLink.Text = showingOriginal ? "Back to the edited version" : "See my original";
            warnKey = null; UpdateWarnings();
            SizeNote();

            sendBtn.Visible = a.Status != "Queued";
            Look.Retext(sendBtn, "Polish It");
            publishBtn.Visible = a.Status != "Queued";
            Look.Retext(publishBtn, a.Status == "Published" ? "Publish again" : "Publish");
            takeBackBtn.Visible = a.Status == "Queued";
            wordBtn.Visible = true; copyBtn.Visible = true;
            barWords.Text = App.WordCount(editor.Text) + " words";
        }

        // -------------------------------------------------------------- typing and saving

        void EditorKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            var mods = System.Windows.Input.Keyboard.Modifiers;
            if (e.Key == System.Windows.Input.Key.F && (mods & System.Windows.Input.ModifierKeys.Control) != 0) { e.Handled = true; ShowFind(); return; }
            if (e.Key == System.Windows.Input.Key.F3) { e.Handled = true; if (findBox.Text.Length > 0) FindNext(findBox.Text); else ShowFind(); return; }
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
            warnSoon.Stop(); warnSoon.Start();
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
            if (!settings.IsSetUp) { Dialogs.Info(this, "First add the free Gemini key in Settings (the gear at the top right)."); OpenSettings(); return; }
            SaveCurrent();
            var a = Current(); if (a == null) return;
            if (showingOriginal) { showingOriginal = false; Show(a); }
            if (App.Unix(a.ShownText).Trim().Length == 0) { Dialogs.Info(this, "This article is empty. Write something first."); return; }
            Store.Update(a.Id, x =>
            {
                if ((x.Status == "Edited" || x.Status == "Published") && x.EditedText.Length > 0)
                {
                    // Polishing the editor's version again: it becomes the text that goes.
                    if (string.IsNullOrEmpty(x.OriginalText)) x.OriginalText = x.Text;
                    x.Text = x.EditedText;
                }
                x.Text = App.Unix(Spacing.Tidy(x.Text)); x.Status = "Queued"; x.QueuedAt = App.NowText(); x.LastError = ""; x.NameWarning = "";
            });
            Reload(); Show(Current());
            barMsg.Text = $"\"{a.Title}\" is with the editor for polishing.";
            KickWorker();
        }

        void TakeBack()
        {
            var a = Current(); if (a == null || a.Status != "Queued") return;
            Store.Update(a.Id, x => { if (x.Status == "Queued") x.Status = "Draft"; });
            Reload(); Show(Current());
        }

        bool publishing;

        // Runs work on its own thread (Outlook needs STA) so a slow connection never freezes the window.
        static Task<T> OffWindow<T>(Func<T> work)
        {
            var tcs = new TaskCompletionSource<T>();
            var t = new System.Threading.Thread(() => { try { tcs.SetResult(work()); } catch (Exception ex) { tcs.SetException(ex); } }) { IsBackground = true };
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.Start();
            return tcs.Task;
        }

        async void PublishCurrent()
        {
            if (publishing) return;
            SaveCurrent();
            var a = Current(); if (a == null) return;
            if (string.IsNullOrWhiteSpace(settings.PublisherEmail)) { Dialogs.Info(this, "Add your publisher's email address in Settings first."); OpenSettings(); return; }
            if (App.Unix(a.PublishText).Trim().Length == 0) { Dialogs.Info(this, "This article is empty."); return; }
            if (!ChecksBeforePublish(a)) return;
            var how = a.Status == "Edited" ? "with the editor's changes" : (a.Rounds > 0 ? "with your latest changes" : "as you wrote it");
            if (!Dialogs.Ask(this, $"Publish \"{a.Title}\" {how}?\r\n\r\nThis emails it to your publisher, {settings.PublisherEmail}, as a Word file.", "Publish", "Not yet")) return;
            try
            {
                publishing = true; publishBtn.Enabled = false; Cursor = Cursors.AppStarting;
                barMsg.Text = $"Sending \"{a.Title}\" to your publisher...";
                var s = settings;
                Func<string, string, string, string, (bool, string, string)> review = (to, subj, body, att) =>
                    ((bool, string, string))Invoke(new Func<(bool, string, string)>(() => ReviewEmail(to, subj, body, att)));
                var r = await OffWindow(() => Publisher.Publish(a, s, review));
                Cursor = Cursors.Default; publishing = false; publishBtn.Enabled = true;
                if (!r.Done) { barMsg.Text = r.Message; return; }
                Store.Update(a.Id, x => { x.Status = "Published"; x.PublishedAt = App.NowText(); x.PublishedFile = r.File; if (a.Status != "Edited") x.EditedText = ""; });
                Reload(); Show(Current());
                Dialogs.Info(this, r.Message);
            }
            catch (Exception ex) { Cursor = Cursors.Default; publishing = false; publishBtn.Enabled = true; barMsg.Text = ""; App.Log("Publish failed: " + ex); Dialogs.Info(this, "It didn't publish. " + ex.Message); }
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
                Round.Frame(subj, 10); Round.Frame(bodyBox, 12);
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

        void CopyAll()
        {
            var text = editor.Text;
            if (text.Trim().Length == 0) { barMsg.Text = "There's nothing to copy yet."; return; }
            try { Clipboard.SetText(App.Windows(text)); barMsg.Text = "Copied the whole article. Paste it anywhere with Ctrl+V."; }
            catch (Exception ex) { barMsg.Text = "I couldn't copy it: " + ex.Message; }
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
                    var paras = Spacing.Paragraphs(text);
                    var title = Path.GetFileNameWithoutExtension(f).Replace('_', ' ').Trim();
                    if (paras.Length > 1 && Spacing.IsHeading(paras[0]) && !paras[0].Trim().StartsWith("By ", StringComparison.OrdinalIgnoreCase)) title = paras[0].Trim();
                    last = Store.Create(title, App.Unix(Spacing.Tidy(text)));
                }
                catch (Exception ex) { problems.Add(Path.GetFileName(f) + ": " + ex.Message); }
            }
            if (last != null) { currentId = last.Id; showingOriginal = false; Reload(); Show(last); }
            if (problems.Count > 0) Dialogs.Info(this, string.Join("\r\n\r\n", problems));
        }

        // ---------------------------------------------------------------- ideas

        void SetMode(string m)
        {
            SaveCurrent();
            mode = m == "ideas" ? "ideas" : "articles";
            bool ideas = mode == "ideas";
            if (settings.LastTab != mode) { settings.LastTab = mode; try { settings.Save(); } catch { } }
            list.Visible = !ideas; ideaList.Visible = ideas;
            main.Visible = !ideas; ideaView.Visible = ideas;
            (ideas ? (Control)ideaView : main).BringToFront();
            Look.Retext(newBtn, ideas ? "+  New idea" : "+  New article", 426);
            sideHeading.Text = ideas ? "BY PUBLISH DATE" : "YOUR ARTICLES";
            addBtn.Visible = !ideas;
            StyleTabs();
            if (ideas)
            {
                ReloadIdeas();
                var cur = IdeaStore.Get(ideaView.CurrentId);
                if (cur != null) ideaView.Open(cur);
                else
                {
                    if (ideaList.Items.Count > 0) ideaList.Items[0].Selected = true;
                    else ShowNoIdeas();
                }
            }
        }

        void StyleTabs()
        {
            int ideas = IdeaStore.Peek().Count(i => string.IsNullOrEmpty(i.ArticleId)), articles = list.Items.Count;
            tabIdeas.Text = $"Ideas ({ideas})"; tabArticles.Text = $"Articles ({articles})";
            foreach (var (b, on) in new[] { (tabIdeas, mode == "ideas"), (tabArticles, mode != "ideas") })
            {
                b.BackColor = on ? Color.White : Color.FromArgb(229, 231, 235);
                b.ForeColor = on ? Look.Text : Look.Muted;
                b.Invalidate();
            }
        }

        string ideasKey = "";

        void ReloadIdeas()
        {
            var all = IdeaStore.Peek();
            var key = string.Join("|", all.Select(i => i.Id + i.Modified));
            StyleTabs();
            if (key == ideasKey && ideaList.Items.Count == all.Count) { ideaList.Invalidate(); return; }
            if (ideaList.Items.Count == all.Count && all.Select(i => i.Id).SequenceEqual(ideaList.Items.Cast<ListViewItem>().Select(it => (string)it.Tag)))
            {
                ideasKey = key;
                for (int k = 0; k < all.Count; k++) if (ideaList.Items[k].Text != all[k].ShownTitle) ideaList.Items[k].Text = all[k].ShownTitle;
                ideaList.Invalidate();
                return;
            }
            ideasKey = key;
            ideaList.BeginUpdate();
            ideaList.Items.Clear();
            foreach (var i in all)
            {
                var item = new ListViewItem(i.ShownTitle) { Tag = i.Id };
                ideaList.Items.Add(item);
                if (i.Id == ideaView.CurrentId) item.Selected = true;
            }
            ideaList.EndUpdate();
        }

        Font ideaBold, ideaSmall, ideaChip;

        void DrawIdeaRow(object sender, DrawListViewSubItemEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(Look.Side)) g.FillRectangle(bg, e.Bounds);
            var idea = IdeaStore.PeekOne((string)e.Item.Tag);
            if (idea == null) return;
            var r = new RectangleF(e.Bounds.X + 2, e.Bounds.Y + 3, e.Bounds.Width - 6, e.Bounds.Height - 6);
            bool sel = e.Item.Selected;
            if (sel) using (var path = Round.Path(r, 12)) using (var b = new SolidBrush(Look.Selected)) g.FillPath(b, path);
            if (sel) using (var bar = Round.Path(new RectangleF(r.X + 4, r.Y + 12, 5, r.Height - 24), 2.5f)) using (var b = new SolidBrush(Look.Accent)) g.FillPath(b, bar);
            ideaBold = ideaBold ?? new Font("Segoe UI", 16f, FontStyle.Bold); ideaSmall = ideaSmall ?? new Font("Segoe UI", 14f); ideaChip = ideaChip ?? new Font("Segoe UI Semibold", 12f);
            bool done = !string.IsNullOrEmpty(idea.ArticleId);
            var titleColor = done ? Look.Muted : idea.Title.Length > 0 ? Look.Text : Look.Muted;
            TextRenderer.DrawText(g, idea.ShownTitle, sel ? ideaBold : ideaList.Font, new Rectangle(e.Bounds.X + 20, e.Bounds.Y + 8, e.Bounds.Width - 30, 36), titleColor, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            var dueText = idea.Due == null ? "No date yet" : Idea.DueText(idea.Due);
            TextRenderer.DrawText(g, dueText, ideaSmall, new Point(e.Bounds.X + 20, e.Bounds.Y + 52), !done && Idea.Soon(idea.Due) ? Color.FromArgb(180, 83, 9) : Look.Muted);
            var step = done ? "Article" : idea.Step;
            var size = TextRenderer.MeasureText(step, ideaChip);
            var chip = new RectangleF(e.Bounds.Right - size.Width - 34, e.Bounds.Y + 50, size.Width + 22, 30);
            var (fill, ink) = step == "Outline" || step == "Draft" ? (Color.FromArgb(254, 243, 199), Color.FromArgb(146, 64, 14)) : step == "Questions" || step == "Title" ? (Color.FromArgb(224, 231, 255), Color.FromArgb(55, 48, 163)) : step == "Article" ? (Color.FromArgb(220, 252, 231), Color.FromArgb(22, 101, 52)) : (Color.FromArgb(229, 231, 235), Color.FromArgb(55, 65, 81));
            if (sel) fill = Color.White;
            using (var path = Round.Path(chip, 15)) using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            TextRenderer.DrawText(g, step, ideaChip, Rectangle.Round(chip), ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        void OpenIdea(string id)
        {
            var i = IdeaStore.Get(id);
            if (i == null) return;
            if (id == ideaView.CurrentId) return;
            ideaView.Open(i);
        }

        void NewIdea()
        {
            var i = IdeaStore.Create(DateTime.Today.AddDays(7).ToString("yyyy-MM-dd"));
            ideasKey = ""; ReloadIdeas();
            foreach (ListViewItem it in ideaList.Items) it.Selected = (string)it.Tag == i.Id;
            ideaView.Open(i, 0);
        }

        void ShowNoIdeas() => ideaView.ShowNothing();

        void DeleteIdea()
        {
            var i = IdeaStore.Get(ideaView.CurrentId); if (i == null) return;
            if (!Dialogs.Ask(this, $"Delete the idea \"{i.ShownTitle}\"?\r\n\r\nIt goes to the Deleted folder in {Store.DataDir}, in case you need it back." + (string.IsNullOrEmpty(i.ArticleId) ? "" : " The article made from it stays."), "Delete", "Keep it")) return;
            IdeaStore.Delete(i.Id);
            ideasKey = ""; ReloadIdeas();
            if (ideaList.Items.Count > 0) ideaList.Items[0].Selected = true; else { ShowNoIdeas(); }
        }

        void OpenAndSelect(string id)
        {
            foreach (ListViewItem it in list.Items) it.Selected = (string)it.Tag == id;
            if (currentId != id) Open(id);
        }

        void ShowPlan()
        {
            var a = Current(); if (a == null) return;
            var i = IdeaStore.Get(a.IdeaId); if (i == null) { planLink.Visible = false; return; }
            new PlanForm(i, () => ideasKey = "").Show(this);
        }

        // Things to settle before an article that came from an idea goes to the publisher.
        bool ChecksBeforePublish(Article a)
        {
            var gaps = Planner.Gaps(a.PublishText);
            if (gaps.Count > 0 && !Dialogs.Ask(this, $"This article still has {(gaps.Count == 1 ? "a gap" : gaps.Count + " gaps")} in [brackets] to fill in, like {gaps[0]}.\r\n\r\nPublish anyway?", "Publish anyway", "Not yet")) return false;
            var i = IdeaStore.Get(a.IdeaId);
            if (i == null) return true;
            var unchecked_ = i.Facts.Where(f => f.Use && !f.Checked).ToList();
            if (unchecked_.Count > 0 && !Dialogs.Ask(this, $"{(unchecked_.Count == 1 ? "One fact you chose hasn't" : unchecked_.Count + " facts you chose haven't")} been checked yet, like: {unchecked_[0].Text}\r\n\r\nYou can tick them off under See my plan. Publish anyway?", "Publish anyway", "Not yet")) return false;
            if (i.FriendStory && !i.FriendOk)
            {
                if (!Dialogs.Ask(this, "This story is mostly about a friend. Are they OK with it running in the paper?", "Yes, they're OK", "Not yet")) return false;
                i.FriendOk = true; IdeaStore.Save(i);
            }
            return true;
        }

        void CheckReminders()
        {
            Task.Run(() => { try { return Reminders.Due(); } catch (Exception ex) { App.Log("Reminder check failed: " + ex.Message); return new List<string>(); } })
                .ContinueWith(t => { try { BeginInvoke((Action)(() =>
                {
                    if (t.Result.Count == 0) return;
                    if (tray == null) tray = new NotifyIcon { Icon = Look.AppIcon ?? SystemIcons.Information, Text = App.Name };
                    Reminders.Show(t.Result, tray);
                    barMsg.Text = t.Result[0];
                    ideasKey = ""; ReloadIdeas();
                })); } catch { } });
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

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.F)) { ShowFind(); return true; }
            if (keyData == Keys.F3) { if (findBox.Text.Length > 0) FindNext(findBox.Text); else ShowFind(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void ShowFind()
        {
            findBar.Visible = true; findMsg.Text = "";
            if (editor.SelectionLength > 0 && editor.SelectionLength < 60 && !editor.SelectedText.Contains("\n")) findBox.Text = editor.SelectedText;
            findBox.Focus(); findBox.SelectAll();
        }

        void HideFind() { findBar.Visible = false; host.Focus(); editor.Focus(); }

        // Finds the next place the words appear, from just after the cursor, wrapping around to the top.
        bool FindNext(string what, bool quiet = false)
        {
            if (string.IsNullOrWhiteSpace(what)) return false;
            var text = editor.Text;
            int from = Math.Min(text.Length, editor.SelectionStart + editor.SelectionLength);
            int i = text.IndexOf(what, from, StringComparison.CurrentCultureIgnoreCase);
            if (i < 0) i = text.IndexOf(what, 0, StringComparison.CurrentCultureIgnoreCase);
            if (i < 0) { if (!quiet) findMsg.Text = "Not found"; return false; }
            findMsg.Text = "";
            editor.Select(i, what.Length);
            try { editor.ScrollToLine(Math.Max(0, editor.GetLineIndexFromCharacterIndex(i) - 2)); } catch { }
            return true;
        }

        const int RowHeight = 112;

        // The names box: one row for each name the editor's version doesn't have the way he wrote it.
        void UpdateWarnings()
        {
            var a = Current();
            var list = (a == null || a.Status == "Queued" || showingOriginal) ? new List<Names.Flag>() : Names.Check(a, App.Unix(editor.Text));
            var key = string.Join("|", list.Select(f => f.Mine + "=" + f.Theirs));
            bool show = list.Count > 0;
            if (key == warnKey && warnPanel.Visible == show) return;
            warnKey = key; flags = list;
            warnRows.SuspendLayout();
            foreach (Control c in warnRows.Controls.Cast<Control>().ToList()) { warnRows.Controls.Remove(c); c.Dispose(); }
            for (int i = list.Count - 1; i >= 0; i--) warnRows.Controls.Add(MakeNameRow(list[i]));
            warnRows.ResumeLayout();
            warnPanel.Visible = show;
            SizeNote();
        }

        Control MakeNameRow(Names.Flag f)
        {
            var row = new Panel { Dock = DockStyle.Top, Height = RowHeight, BackColor = Look.Warn };
            var said = new LinkLabel { Location = new Point(0, 6), AutoSize = true, Font = new Font("Segoe UI", 17f), ForeColor = Look.Text, LinkColor = Look.Accent, ActiveLinkColor = Look.Accent, LinkBehavior = LinkBehavior.HoverUnderline };
            string text;
            if (f.Theirs.Length > 0)
            {
                text = $"You wrote {f.Mine}. The editor has {f.Theirs}.";
                said.Text = text;
                said.Links.Add(text.IndexOf(f.Theirs, 10 + f.Mine.Length, StringComparison.Ordinal), f.Theirs.Length, f.Theirs);
            }
            else
            {
                text = $"You wrote {f.Mine}. The editor's version doesn't have it.";
                said.Text = text; said.Links.Clear();
            }
            said.LinkClicked += (o, e) => FindName((string)e.Link.LinkData);
            var buttons = new FlowLayoutPanel { Location = new Point(0, 48), Size = new Size(1400, 56), WrapContents = false, BackColor = Look.Warn };
            if (f.Theirs.Length > 0)
            {
                var mine = Look.MakeButton("Use mine", "primary", 150); mine.Font = Look.Small; mine.Height = 46; mine.Click += (o, e) => NameUseMine(f);
                buttons.Controls.Add(mine);
            }
            var right = Look.MakeButton(f.Theirs.Length > 0 ? "Editor's is right" : "That's fine", "", 150); right.Font = Look.Small; right.Height = 46; right.Click += (o, e) => NameIsFine(f);
            var add = Look.MakeButton("Add mine to my names list", "", 150); add.Font = Look.Small; add.Height = 46; add.Click += (o, e) => NameAddToList(f);
            buttons.Controls.Add(right); buttons.Controls.Add(add);
            foreach (Control c in buttons.Controls) c.Margin = new Padding(0, 0, 12, 0);
            row.Controls.Add(said); row.Controls.Add(buttons);
            return row;
        }

        // Saves text into whichever version is showing, without turning an edited article back into a draft.
        void ReplaceShown(string text)
        {
            if (currentId == null) return;
            SaveCurrent();
            Store.Update(currentId, x =>
            {
                if (x.Status == "Queued") return;
                if (x.Status == "Edited" || (x.Status == "Published" && x.EditedText.Length > 0)) x.EditedText = text; else x.Text = text;
            });
            int caret = editor.CaretIndex;
            loading = true; editor.Text = App.Windows(text); loading = false; dirty = false;
            editor.CaretIndex = Math.Min(caret, editor.Text.Length);
            barWords.Text = App.WordCount(editor.Text) + " words";
        }

        void NameUseMine(Names.Flag f)
        {
            if (showingOriginal) ToggleOriginal();
            var before = App.Unix(editor.Text);
            var after = Names.UseMine(before, f.Mine, f.Theirs);
            if (after == before) { Dialogs.Info(this, $"I couldn't find \"{f.Theirs}\" to change. You can fix it by hand in the article."); return; }
            ReplaceShown(after);
            barMsg.Text = $"Changed \"{f.Theirs}\" back to \"{f.Mine}\".";
            warnKey = null; UpdateWarnings();
        }

        void NameIsFine(Names.Flag f)
        {
            if (currentId == null) return;
            Store.Update(currentId, x => { if (x.NamesOk == null) x.NamesOk = new List<string>(); if (!x.NamesOk.Contains(f.Mine)) x.NamesOk.Add(f.Mine); });
            warnKey = null; UpdateWarnings();
        }

        void NameAddToList(Names.Flag f)
        {
            try { Names.AddToList(f.Mine); } catch (Exception ex) { Dialogs.Info(this, "I couldn't save your names list: " + ex.Message); return; }
            if (f.Theirs.Length > 0) { NameUseMine(f); barMsg.Text = $"Added \"{f.Mine}\" to your names list and put it back in the article."; }
            else
            {
                barMsg.Text = $"Added \"{f.Mine}\" to your names list.";
                Dialogs.Info(this, $"\"{f.Mine}\" is on your names list now, so the editor will spell it your way next time. This version left it out, so click See my original if you want to copy it back in.");
            }
        }

        void NamesAllFine()
        {
            if (currentId == null || flags.Count == 0) return;
            var all = flags.Select(f => f.Mine).ToList();
            Store.Update(currentId, x => { if (x.NamesOk == null) x.NamesOk = new List<string>(); foreach (var n in all) if (!x.NamesOk.Contains(n)) x.NamesOk.Add(n); });
            warnKey = null; UpdateWarnings();
        }

        // Jumps to where a name is in the edited text, or to its closest match if the editor changed it.
        void FindName(string name)
        {
            if (showingOriginal) ToggleOriginal();
            editor.Select(0, 0);
            var tries = new List<string> { name, name.Replace("'s", "s"), name.Replace("'s", "") };
            var words = name.Split(' ');
            if (words.Length > 1) tries.Add(words[words.Length - 1].Replace("'s", ""));
            tries.Add(words[0].Replace("'s", ""));
            foreach (var t in tries.Where(x => x.Length > 1).Distinct())
                if (FindNext(t, true)) { host.Focus(); editor.Focus(); barMsg.Text = t == name ? "" : $"Closest match for \"{name}\": \"{editor.SelectedText}\""; return; }
            barMsg.Text = $"\"{name}\" isn't in the editor's version. Click See my original to find it in yours.";
        }

        public void RunWizard()
        {
            SaveCurrent();
            using (var w = new SetupWizard(settings)) w.ShowDialog(this);
            settings = Settings.Load();
            UpdateBanner();
            lastStatus.Clear(); Reload();
            Show(Current());
        }

        void OpenSettings()
        {
            SaveCurrent();
            bool wizard;
            using (var f = new SettingsForm(settings)) { f.ShowDialog(this); wizard = f.WantsWizard; }
            if (wizard) { settings = Settings.Load(); RunWizard(); return; }
            settings = Settings.Load();
            UpdateBanner();
            lastStatus.Clear(); Reload();
            Show(Current());
            KickWorker();
        }
    }
}
