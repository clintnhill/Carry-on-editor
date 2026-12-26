// Carry-on Editor: the idea page. Story, then the editor's questions (a chat), then a title and message,
// then the outline, an optional rough draft and Turn into an article.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using WpfBox = System.Windows.Controls.TextBox;

namespace CarryOnEditor
{
    public class IdeaView : Panel
    {
        public Func<Settings> GetSettings;
        public Action<Idea> Changed;               // the list should refresh
        public Action<string> OpenArticle;         // switch to this article
        public Action<string> Say;                 // a line in the status bar

        Idea idea;
        int step;
        bool busy, loading, toldFellBack;
        readonly Label title = new Label();
        readonly Panel dateRow = new Panel();
        readonly DateTimePicker date = new DateTimePicker();
        readonly Label due = new Label();
        readonly LinkLabel changeTitle = new LinkLabel();
        readonly StepRow steps = new StepRow();
        readonly Label notice = new Label();
        readonly Panel body = new Panel();
        readonly Timer saveSoon = new Timer { Interval = 1200 };

        static readonly Color Muted = Look.Muted;
        static readonly Color Amber = Color.FromArgb(180, 83, 9);
        static readonly Color MsgFill = Color.FromArgb(236, 253, 245), MsgLine = Color.FromArgb(167, 243, 208), MsgText = Color.FromArgb(6, 95, 70);
        static readonly Color Chip = Color.FromArgb(254, 243, 199), ChipText = Color.FromArgb(146, 64, 14);

        public IdeaView()
        {
            Dock = DockStyle.Fill; BackColor = Color.White; Padding = new Padding(34, 18, 34, 14); Visible = false;
            title.Dock = DockStyle.Top; title.Height = 56; title.Font = new Font("Georgia", 26f, FontStyle.Bold); title.ForeColor = Look.Text; title.AutoEllipsis = true;
            dateRow.Dock = DockStyle.Top; dateRow.Height = 54;
            var pubLabel = new Label { Text = "Publish by", AutoSize = true, Location = new Point(0, 12), Font = Look.Big, ForeColor = Look.Text };
            date.Location = new Point(130, 6); date.Width = 360; date.Font = Look.Big; date.Format = DateTimePickerFormat.Long; date.ShowCheckBox = true; date.MinDate = new DateTime(2020, 1, 1);
            date.ValueChanged += (o, e) => SaveDate();
            due.AutoSize = true; due.Location = new Point(510, 12); due.Font = Look.Big; due.ForeColor = Amber;
            changeTitle.Text = "Change title"; changeTitle.AutoSize = true; changeTitle.Font = Look.Big; changeTitle.Anchor = AnchorStyles.Top | AnchorStyles.Right; changeTitle.LinkColor = Look.Accent;
            changeTitle.LinkClicked += (o, e) => ShowStep(2);
            dateRow.Controls.AddRange(new Control[] { pubLabel, date, due, changeTitle });
            dateRow.Resize += (o, e) => changeTitle.Location = new Point(dateRow.Width - changeTitle.Width - 4, 12);
            steps.Dock = DockStyle.Top; steps.Height = 58;
            steps.Clicked = n => { if (steps.Reachable(n)) ShowStep(n); };
            notice.Dock = DockStyle.Top; notice.Height = 0; notice.Font = Look.Small; notice.ForeColor = Amber; notice.Padding = new Padding(0, 4, 0, 0);
            body.Dock = DockStyle.Fill;
            Controls.Add(body); Controls.Add(notice); Controls.Add(steps); Controls.Add(dateRow); Controls.Add(title);
            saveSoon.Tick += (o, e) => { saveSoon.Stop(); Save(); };
        }

        Settings S => GetSettings?.Invoke() ?? Settings.Load();

        public string CurrentId => idea?.Id;

        Label emptyNote;

        // Nothing to show yet: a short note on how to start.
        public void ShowNothing()
        {
            FlushStory();
            idea = null;
            foreach (Control c in Controls) c.Visible = false;
            if (emptyNote == null)
            {
                emptyNote = new Label { Text = "Click New idea to start a story.\r\n\r\nWrite it down rough, the way you remember it. The editor asks you about it, suggests a title and a message, and helps you build an outline.", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 20f), ForeColor = Look.Muted, Padding = new Padding(40) };
                Controls.Add(emptyNote);
            }
            emptyNote.Visible = true; emptyNote.BringToFront();
        }

        public void Open(Idea i, int startAt = -1)
        {
            FlushStory();
            foreach (Control c in Controls) c.Visible = c != emptyNote;
            idea = i; loading = true;
            if (i.Due != null) { date.Checked = true; date.Value = i.Due.Value; } else { date.Value = DateTime.Today.AddDays(7); date.Checked = false; }
            loading = false;
            int best = i.Outline.Count > 0 ? 3 : (i.TitleOptions.Count > 0 || i.Title.Length > 0) ? 2 : i.Chat.Count > 0 ? 1 : 0;
            ShowStep(startAt >= 0 ? startAt : best);
        }

        void RefreshHeader()
        {
            title.Text = idea.Title.Length > 0 ? idea.Title : idea.ShownTitle;
            title.ForeColor = idea.Title.Length > 0 ? Look.Text : Muted;
            var d = idea.Due;
            due.Text = d == null ? "No date yet" : Idea.DueText(d);
            due.ForeColor = d != null && Idea.Soon(d) ? Amber : Muted;
            changeTitle.Visible = idea.Title.Length > 0;
            changeTitle.Location = new Point(dateRow.Width - changeTitle.Width - 4, 12);
            steps.Set(step, idea);
        }

        void SaveDate()
        {
            if (loading || idea == null) return;
            idea.PublishBy = date.Checked ? date.Value.ToString("yyyy-MM-dd") : "";
            idea.RemindedFor = "";
            Save(); RefreshHeader();
        }

        void Save()
        {
            if (idea == null) return;
            FlushStoryText();
            var disk = IdeaStore.Get(idea.Id);
            if (disk != null && disk.RemindedFor.Length > 0 && idea.PublishBy == disk.PublishBy) idea.RemindedFor = disk.RemindedFor;
            IdeaStore.Save(idea);
            Changed?.Invoke(idea);
        }

        void Notice(string text)
        {
            notice.Text = text ?? "";
            notice.Height = string.IsNullOrEmpty(text) ? 0 : TextRenderer.MeasureText(notice.Text, notice.Font, new Size(Math.Max(300, Width - 80), 0), TextFormatFlags.WordBreak).Height + 12;
        }

        // Runs one request to the editor without freezing the window.
        void Ask(string what, Func<Settings, Planner.Reply> work, Action<Planner.Reply> done)
        {
            if (busy) return;
            busy = true; SetButtons(false);
            Notice(what);
            Cursor = Cursors.AppStarting;
            var s = S;
            Task.Run(() => { try { return work(s); } catch (Exception ex) { App.Log("Planner failed: " + ex); return new Planner.Reply { Problem = "Something went wrong: " + ex.Message }; } })
                .ContinueWith(t => BeginInvoke((Action)(() =>
                {
                    busy = false; Cursor = Cursors.Default; SetButtons(true);
                    var r = t.Result;
                    Notice(r.Ok ? "" : r.Problem);
                    if (r.FellBack && !toldFellBack) { toldFellBack = true; Say?.Invoke("The smarter editor's free allowance for today is used up, so the everyday editor answered this time."); }
                    done(r);
                })));
        }

        void SetButtons(bool on)
        {
            foreach (var b in Descendants(body).OfType<Button>()) b.Enabled = on;
        }

        static IEnumerable<Control> Descendants(Control c)
        {
            foreach (Control k in c.Controls) { yield return k; foreach (var d in Descendants(k)) yield return d; }
        }

        // ------------------------------------------------------------------ steps

        public void ShowStep(int n)
        {
            if (idea == null) return;
            FlushStory();
            step = n;
            Notice("");
            foreach (Control c in body.Controls.Cast<Control>().ToList()) { body.Controls.Remove(c); c.Dispose(); }
            storyBox = null; storyHost = null;
            switch (n)
            {
                case 0: BuildStory(); break;
                case 1: BuildQuestions(); break;
                case 2: BuildTitle(); break;
                default: BuildOutline(); break;
            }
            RefreshHeader();
        }

        static FlowLayoutPanel ButtonRow()
        {
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 84, Padding = new Padding(0, 18, 0, 0), WrapContents = false };
            return row;
        }

        static Label Heading(string text) => new Label { Text = text, Dock = DockStyle.Top, Height = 46, Font = new Font("Segoe UI Semibold", 19f), ForeColor = Look.Text, Padding = new Padding(0, 8, 0, 0) };
        static Label Hint(string text) => new Label { Text = text, Dock = DockStyle.Top, AutoSize = false, Height = 40, Font = Look.Small, ForeColor = Muted };

        // ---- Story

        WpfBox storyBox; ElementHost storyHost;

        void BuildStory()
        {
            var hint = Hint("Tell the story in your own words, the way you remember it. Even a few lines is fine. It saves as you type.");
            var frame = new RoundPanel { Dock = DockStyle.Fill, BackColor = Color.White, Border = Look.Line, Radius = 16, Padding = new Padding(8, 8, 4, 8) };
            storyBox = NewWpfBox(24);
            storyBox.Text = App.Windows(idea.Story);
            storyBox.TextChanged += (o, e) => { if (!loading) { saveSoon.Stop(); saveSoon.Start(); } };
            storyHost = new ElementHost { Dock = DockStyle.Fill, Child = storyBox };
            frame.Focus = storyHost;
            storyBox.GotKeyboardFocus += (o, e) => frame.Invalidate(); storyBox.LostKeyboardFocus += (o, e) => frame.Invalidate();
            frame.Controls.Add(storyHost);
            var row = ButtonRow();
            var next = Look.MakeButton("Ask me questions", "primary");
            next.Click += (o, e) =>
            {
                FlushStory();
                if (App.WordCount(idea.Story) < 3) { Notice("Write a few lines of the story first."); return; }
                ShowStep(1);
            };
            row.Controls.Add(next);
            body.Controls.Add(frame); body.Controls.Add(hint); body.Controls.Add(row);
            BeginInvoke((Action)(() => { try { storyHost.Focus(); storyBox.Focus(); storyBox.CaretIndex = storyBox.Text.Length; } catch { } }));
        }

        static WpfBox NewWpfBox(double size)
        {
            var b = new WpfBox
            {
                AcceptsReturn = true, AcceptsTab = false, TextWrapping = System.Windows.TextWrapping.Wrap,
                VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
                FontFamily = new System.Windows.Media.FontFamily("Georgia"), FontSize = size,
                Padding = new System.Windows.Thickness(14, 10, 14, 10), BorderThickness = new System.Windows.Thickness(0)
            };
            try { b.SpellCheck.IsEnabled = true; } catch { }
            return b;
        }

        void FlushStoryText()
        {
            if (storyBox != null && idea != null) idea.Story = App.Unix(storyBox.Text).Trim();
        }

        void FlushStory()
        {
            if (storyBox == null || idea == null) return;
            var before = idea.Story;
            FlushStoryText();
            saveSoon.Stop();
            if (before != idea.Story) Save();
        }

        // ---- Questions (a chat)

        Panel chat; TextBox answer;

        void BuildQuestions()
        {
            var frame = new RoundPanel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(249, 250, 251), Border = Look.Line, Radius = 16, Padding = new Padding(10) };
            chat = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(249, 250, 251) };
            int drawnWidth = 0;
            chat.SizeChanged += (o, e) => { if (Math.Abs(chat.ClientSize.Width - drawnWidth) > 40) { drawnWidth = chat.ClientSize.Width; DrawChat(); } };
            frame.Controls.Add(chat);
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 214 };
            answer = new TextBox { Multiline = true, Font = new Font("Segoe UI", 18f), Location = new Point(0, 12), Size = new Size(bottom.Width, 90), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, ScrollBars = ScrollBars.Vertical };
            answer.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; SendAnswer(); } };
            bottom.Controls.Add(answer);
            Round.Frame(answer, 14);
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 84, Padding = new Padding(0, 16, 0, 0), WrapContents = false };
            var send = Look.MakeButton("Send answer", "primary"); send.Click += (o, e) => SendAnswer();
            var skip = Look.MakeButton("Skip this one"); skip.Click += (o, e) => SkipQuestion();
            var more = Look.MakeButton("Ask me more"); more.Click += (o, e) => AskMore();
            var done = Look.MakeButton("Make my outline", "publish"); done.Click += (o, e) => { if (!busy) ShowStep(2); };
            row.Controls.AddRange(new Control[] { send, skip, more, done });
            bottom.Controls.Add(row);
            body.Controls.Add(frame); body.Controls.Add(bottom);
            DrawChat();
            NextIfNeeded();
            BeginInvoke((Action)(() => { try { answer.Focus(); } catch { } }));
        }

        void DrawChat()
        {
            if (chat == null) return;
            chat.SuspendLayout();
            foreach (Control c in chat.Controls.Cast<Control>().ToList()) { chat.Controls.Remove(c); c.Dispose(); }
            int y = 6, w = Math.Max(500, chat.ClientSize.Width - 30);
            var storyPill = new RoundPanel { BackColor = MsgFill, Border = MsgLine, Radius = 18, Location = new Point(w / 3, y), Size = new Size(w - w / 3, 52) };
            storyPill.Controls.Add(new Label { Text = $"Your story, {App.WordCount(idea.Story)} words", AutoSize = true, Location = new Point(18, 13), Font = new Font("Segoe UI Semibold", 15f), ForeColor = MsgText, BackColor = MsgFill });
            var open = new LinkLabel { Text = "Open", AutoSize = true, Font = Look.Small, BackColor = MsgFill, LinkColor = Look.Accent, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            open.LinkClicked += (o, e) => ShowStep(0);
            storyPill.Controls.Add(open); open.Location = new Point(storyPill.Width - 80, 14);
            chat.Controls.Add(storyPill); y += 68;
            for (int k = 0; k < idea.Chat.Count; k++)
            {
                var c = idea.Chat[k];
                y = Bubble(c.Question, false, y, w, -1);
                if (c.Skipped) y = Bubble("(skipped)", true, y, w, -1, muted: true);
                else if (!c.Waiting) y = Bubble(c.Answer, true, y, w, k);
            }
            if (!idea.Chat.Any(c => c.Waiting) && (idea.Enough || idea.AnsweredThisRound >= 5) && idea.Chat.Count > 0)
                y = Bubble("I think I have the details I need. Click Make my outline, or Ask me more if there's more to tell.", false, y, w, -1, muted: true);
            chat.Controls.Add(new Panel { Location = new Point(0, y), Size = new Size(10, 10) });
            chat.ResumeLayout();
            chat.AutoScrollPosition = new Point(0, y);
            BeginInvoke((Action)(() => { try { chat.AutoScrollPosition = new Point(0, y + 100); } catch { } }));
        }

        int Bubble(string text, bool mine, int y, int w, int index, bool muted = false)
        {
            var font = new Font("Segoe UI", 17f);
            int maxText = (int)(w * 0.68);
            var size = TextRenderer.MeasureText(text, font, new Size(maxText, 0), TextFormatFlags.WordBreak);
            var fill = mine ? Look.Selected : Color.White;
            var bubble = new RoundPanel { BackColor = fill, Border = mine ? Color.Empty : Look.Line, Radius = 18, Size = new Size(size.Width + 40, size.Height + 26) };
            bubble.Location = new Point(mine ? w - bubble.Width : 4, y);
            bubble.Controls.Add(new Label { Text = text, Font = font, ForeColor = muted ? Muted : Look.Text, BackColor = fill, Location = new Point(20, 13), Size = new Size(size.Width + 4, size.Height), UseMnemonic = false });
            chat.Controls.Add(bubble);
            y += bubble.Height + 6;
            if (mine && index >= 0)
            {
                var change = new LinkLabel { Text = "Change", AutoSize = true, Font = Look.Small, LinkColor = Look.Accent, BackColor = chat.BackColor };
                change.LinkClicked += (o, e) => ChangeAnswer(index);
                chat.Controls.Add(change);
                change.Location = new Point(w - TextRenderer.MeasureText("Change", Look.Small).Width - 4, y);
                y += 30;
            }
            return y + 10;
        }

        void NextIfNeeded()
        {
            if (idea.Chat.Any(c => c.Waiting)) return;
            if (idea.Chat.Count > 0 && (idea.Enough || idea.AnsweredThisRound >= 5)) return;
            if (!App.SeemsOnline) { Notice("The questions start once the laptop is online. Your story is saved."); return; }
            FetchQuestion("");
        }

        void FetchQuestion(string focus)
        {
            Ask("The editor is reading your story...", s => Planner.NextQuestion(s, idea, focus), r =>
            {
                if (!r.Ok) { DrawChat(); return; }
                idea.Chat.Add(new ChatTurn { Question = r.Text });
                if (r.Raw != null && r.Raw.TryGetValue("enough", out var en) && en is bool eb) idea.Enough = eb && idea.Answered >= 3;
                Save(); DrawChat(); if (step == 1) RefreshHeader();
                try { answer?.Focus(); } catch { }
            });
        }

        void SendAnswer()
        {
            if (busy || answer == null) return;
            var waiting = idea.Chat.LastOrDefault(c => c.Waiting);
            var text = answer.Text.Trim();
            if (waiting == null) { if (text.Length > 0) Notice("Click Ask me more for another question."); return; }
            if (text.Length == 0) { Notice("Type your answer first, or click Skip this one."); return; }
            waiting.Answer = text; answer.Text = "";
            Save(); DrawChat();
            NextIfNeeded();
        }

        void SkipQuestion()
        {
            if (busy) return;
            var waiting = idea.Chat.LastOrDefault(c => c.Waiting);
            if (waiting == null) return;
            waiting.Skipped = true; Save(); DrawChat();
            NextIfNeeded();
        }

        void AskMore()
        {
            if (busy) return;
            if (idea.Chat.Any(c => c.Waiting)) { Notice("Answer the question at the bottom first, or skip it."); return; }
            idea.RoundStart = idea.Chat.Count; idea.Enough = false; Save();
            if (!App.SeemsOnline) { Notice("The questions start once the laptop is online."); return; }
            FetchQuestion("");
        }

        void ChangeAnswer(int index)
        {
            if (busy || index < 0 || index >= idea.Chat.Count) return;
            var c = idea.Chat[index];
            var changed = TextPrompt.Ask(FindForm(), "Change your answer", c.Question, c.Answer);
            if (changed == null || changed.Trim() == c.Answer.Trim()) return;
            c.Answer = changed.Trim(); Save(); DrawChat();
            if (!idea.Chat.Any(x => x.Waiting) && App.SeemsOnline)
                FetchQuestion($"He just changed his answer to \"{c.Question}\". If it helps, ask one follow-up about what changed; otherwise ask about a detail he hasn't given yet.");
        }

        // ---- Title and message

        readonly List<RadioButton> titleChoices = new List<RadioButton>(), messageChoices = new List<RadioButton>();
        TextBox ownTitle, ownMessage;
        readonly List<CheckBox> nameChecks = new List<CheckBox>();

        void BuildTitle()
        {
            titleChoices.Clear(); messageChoices.Clear(); nameChecks.Clear();
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var row = ButtonRow();
            var next = Look.MakeButton(idea.Outline.Count > 0 ? "Back to my outline" : "Make my outline", "publish"); next.Click += (o, e) => PickTitleAndGo();
            var again = Look.MakeButton("Suggest again"); again.Click += (o, e) => SuggestTitles();
            var back = Look.MakeButton("Back to questions"); back.Click += (o, e) => ShowStep(1);
            row.Controls.AddRange(new Control[] { next, again, back });
            body.Controls.Add(scroll); body.Controls.Add(row);
            if (idea.TitleOptions.Count == 0)
            {
                if (!App.SeemsOnline) { Notice("The editor suggests a title and a message once the laptop is online."); return; }
                SuggestTitles();
                return;
            }
            int y = 4;
            y = Section(scroll, "Pick a title", y);
            y = Choices(scroll, idea.TitleOptions, idea.Title, titleChoices, ref ownTitle, y);
            y = Section(scroll, "Pick the message", y + 10);
            scroll.Controls.Add(new Label { Text = "What you want readers to take away, like the reminder you close your columns with.", Location = new Point(0, y), AutoSize = true, Font = Look.Small, ForeColor = Muted }); y += 34;
            y = Choices(scroll, idea.MessageOptions, idea.Message, messageChoices, ref ownMessage, y);
            if (idea.NamesFound.Count > 0)
            {
                y = Section(scroll, "Add these to your names list?", y + 10);
                scroll.Controls.Add(new Label { Text = "So the editor spells them the same way every time.", Location = new Point(0, y), AutoSize = true, Font = Look.Small, ForeColor = Muted }); y += 34;
                int x = 0;
                foreach (var n in idea.NamesFound)
                {
                    var cb = new CheckBox { Text = n, Checked = true, AutoSize = true, Font = Look.Big, Location = new Point(x, y) };
                    scroll.Controls.Add(cb); nameChecks.Add(cb);
                    x += cb.PreferredSize.Width + 24;
                    if (x > 820) { x = 0; y += 44; }
                }
                if (x > 0) y += 44;
                var add = Look.MakeButton("Add them", "", 160); add.Font = Look.Small; add.Height = 46; add.Location = new Point(0, y + 4);
                add.Click += (o, e) => AddNames();
                scroll.Controls.Add(add); y += 64;
            }
        }

        static int Section(Panel p, string text, int y)
        {
            p.Controls.Add(new Label { Text = text, Location = new Point(0, y), AutoSize = true, Font = new Font("Segoe UI Semibold", 19f), ForeColor = Look.Text });
            return y + 46;
        }

        static int Choices(Panel p, List<string> options, string current, List<RadioButton> into, ref TextBox own, int y)
        {
            bool matched = false;
            foreach (var opt in options)
            {
                var rb = new RadioButton { Text = opt, Location = new Point(6, y), AutoSize = true, MaximumSize = new Size(980, 0), Font = new Font("Segoe UI", 18f), UseMnemonic = false };
                rb.Checked = current.Length > 0 && opt == current;
                matched |= rb.Checked;
                p.Controls.Add(rb); into.Add(rb);
                y += rb.PreferredSize.Height + 10;
            }
            var mine = new RadioButton { Text = "My own:", Location = new Point(6, y + 4), AutoSize = true, Font = new Font("Segoe UI", 18f) };
            var box = new TextBox { Location = new Point(150, y), Width = 760, Font = new Font("Segoe UI", 18f), Text = current.Length > 0 && !matched ? current : "" };
            mine.Checked = current.Length > 0 && !matched;
            if (current.Length == 0 && into.Count > 0) into[0].Checked = true;
            box.TextChanged += (o, e) => { if (box.Text.Length > 0) mine.Checked = true; };
            p.Controls.Add(mine); p.Controls.Add(box); into.Add(mine);
            Round.Frame(box, 10);
            own = box;
            return y + 62;
        }

        static string Picked(List<RadioButton> choices, TextBox own)
        {
            var rb = choices.FirstOrDefault(r => r.Checked);
            if (rb == null) return "";
            return rb.Text == "My own:" ? (own?.Text ?? "").Trim() : rb.Text.Trim();
        }

        void SuggestTitles()
        {
            Ask("The editor is thinking of titles and messages...", s => Planner.TitleAndMessage(s, idea), r =>
            {
                if (r.Ok) { Save(); ShowStep(2); }
            });
        }

        void AddNames()
        {
            var picked = nameChecks.Where(c => c.Checked).Select(c => c.Text).ToList();
            try { foreach (var n in picked) Names.AddToList(n); } catch (Exception ex) { Notice("I couldn't save your names list: " + ex.Message); return; }
            idea.NamesFound = idea.NamesFound.Where(n => !picked.Contains(n)).ToList();
            idea.NamesFound.Clear();
            Save();
            Say?.Invoke(picked.Count == 1 ? $"Added {picked[0]} to your names list." : $"Added {picked.Count} names to your names list.");
            ShowStep(2);
        }

        void PickTitleAndGo()
        {
            if (busy) return;
            var t = Picked(titleChoices, ownTitle); var m = Picked(messageChoices, ownMessage);
            if (idea.TitleOptions.Count == 0) { SuggestTitles(); return; }
            if (t.Length == 0) { Notice("Pick a title, or write your own."); return; }
            if (m.Length == 0) { Notice("Pick the message, or write your own."); return; }
            bool messageChanged = m != idea.Message;
            idea.Title = t; idea.Message = m;
            foreach (var p in idea.Outline) if (messageChanged) p.Kept = false;
            Save();
            if (idea.Outline.Count == 0) MakeOutline();
            else ShowStep(3);
        }

        void MakeOutline()
        {
            if (!App.SeemsOnline) { Notice("The editor makes the outline once the laptop is online."); return; }
            Ask("The editor is putting your outline together...", s => Planner.MakeOutline(s, idea), r =>
            {
                if (r.Ok) { Save(); ShowStep(3); }
            });
        }

        // ---- Outline, facts, rough draft

        TextBox draftBox;

        void BuildOutline()
        {
            draftBox = null;
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var row = ButtonRow();
            var draft = Look.MakeButton(idea.RoughDraft.Length > 0 ? "Write a new rough draft" : "Write me a rough draft", "primary"); draft.Click += (o, e) => WriteDraft();
            var turn = Look.MakeButton(string.IsNullOrEmpty(idea.ArticleId) ? "Turn into an article" : "Open the article", "publish"); turn.Click += (o, e) => TurnIntoArticle();
            var more = Look.MakeButton("Ask me more"); more.Click += (o, e) => { ShowStep(1); AskMore(); };
            row.Controls.AddRange(new Control[] { draft, turn, more });
            body.Controls.Add(scroll); body.Controls.Add(row);
            int w = Math.Max(700, body.ClientSize.Width - 30), y = 2;

            // The message
            var msg = new RoundPanel { BackColor = MsgFill, Border = MsgLine, Radius = 16, Location = new Point(0, y), Size = new Size(w, 76), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            msg.Controls.Add(new Label { Text = "The message you picked", Location = new Point(20, 8), AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = MsgText, BackColor = MsgFill });
            msg.Controls.Add(new Label { Text = idea.Message.Length > 0 ? idea.Message : "(none yet)", Location = new Point(20, 34), Size = new Size(w - 220, 34), AutoEllipsis = true, Font = new Font("Segoe UI", 17f), ForeColor = Look.Text, BackColor = MsgFill, UseMnemonic = false });
            var another = new LinkLabel { Text = "Pick another", AutoSize = true, Font = Look.Small, LinkColor = Look.Accent, BackColor = MsgFill, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            another.LinkClicked += (o, e) => ShowStep(2);
            msg.Controls.Add(another); another.Location = new Point(w - 160, 26);
            scroll.Controls.Add(msg); y += 92;

            // The outline
            scroll.Controls.Add(new Label { Text = "Outline", Location = new Point(0, y), AutoSize = true, Font = new Font("Segoe UI Semibold", 20f), ForeColor = Look.Text });
            var redo = new LinkLabel { Text = "Make a new outline", AutoSize = true, Font = Look.Small, LinkColor = Look.Accent, Location = new Point(140, y + 8) };
            redo.LinkClicked += (o, e) => { if (Dialogs.Ask(FindForm(), "Make a new outline from your story and answers? Your changes to this one will be replaced.", "Make a new one", "Keep this one")) MakeOutline(); };
            scroll.Controls.Add(redo);
            y += 48;
            int num = 1;
            for (int k = 0; k < idea.Outline.Count; k++)
            {
                var p = idea.Outline[k];
                var label = p.Kind == "opening" ? "Opening" : p.Kind == "closing" ? "Closing" : (num++).ToString() + ".";
                y = OutlineRow(scroll, p, k, label, y, w);
            }
            var addPoint = new LinkLabel { Text = "+ Add a point", AutoSize = true, Font = Look.Small, LinkColor = Look.Accent, Location = new Point(4, y) };
            addPoint.LinkClicked += (o, e) =>
            {
                var at = idea.Outline.FindLastIndex(x => x.Kind != "closing");
                idea.Outline.Insert(at < 0 ? idea.Outline.Count : at + 1, new OutlinePoint { Text = "", Kept = true });
                Save(); ShowStep(3);
            };
            scroll.Controls.Add(addPoint); y += 50;

            // Facts
            scroll.Controls.Add(new Label { Text = "Facts to check (optional)", Location = new Point(0, y), AutoSize = true, Font = new Font("Segoe UI Semibold", 20f), ForeColor = Look.Text });
            var look = Look.MakeButton(idea.Facts.Count > 0 ? "Look up more" : "Look up a few facts", "", 200); look.Font = Look.Small; look.Height = 46; look.Location = new Point(340, y - 2);
            look.Click += (o, e) => LookUpFacts();
            scroll.Controls.Add(look); y += 54;
            if (idea.Facts.Count == 0)
            {
                scroll.Controls.Add(new Label { Text = "Dates, the weather, a score or the history behind the story. Each one shows where it came from, so you can check it before print.", Location = new Point(0, y), Size = new Size(w, 60), Font = Look.Small, ForeColor = Muted });
                y += 64;
            }
            foreach (var f in idea.Facts) y = FactRow(scroll, f, y, w);

            // Rough draft
            if (idea.RoughDraft.Length > 0)
            {
                y += 14;
                var band = new RoundPanel { BackColor = Chip, Border = Color.FromArgb(253, 230, 138), Radius = 14, Location = new Point(0, y), Size = new Size(w, 52), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
                band.Controls.Add(new Label { Text = "Rough draft. Make it yours before you publish.", Location = new Point(18, 12), AutoSize = true, Font = new Font("Segoe UI Semibold", 16f), ForeColor = ChipText, BackColor = Chip });
                scroll.Controls.Add(band); y += 62;
                var gaps = Planner.Gaps(idea.RoughDraft);
                if (gaps.Count > 0)
                {
                    scroll.Controls.Add(new Label { Text = $"Fill in the {gaps.Count} {(gaps.Count == 1 ? "gap" : "gaps")} in [brackets] with what really happened.", Location = new Point(0, y), AutoSize = true, Font = Look.Small, ForeColor = Amber });
                    y += 34;
                }
                draftBox = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Location = new Point(0, y), Size = new Size(w, 420), Font = new Font("Georgia", 17f), Text = App.Windows(idea.RoughDraft), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
                draftBox.Leave += (o, e) => { var t = App.Unix(draftBox.Text).Trim(); if (t != idea.RoughDraft) { idea.RoughDraft = t; Save(); } };
                scroll.Controls.Add(draftBox);
                Round.Frame(draftBox, 14);
                y += 440;
            }
            scroll.Controls.Add(new Panel { Location = new Point(0, y), Size = new Size(10, 20) });
        }

        int OutlineRow(Panel scroll, OutlinePoint p, int k, string label, int y, int w)
        {
            bool flag = !p.Fits && !p.Kept && p.Text.Length > 0;
            int h = flag ? 156 : 96;
            var card = new RoundPanel { BackColor = Color.White, Border = Look.Line, Radius = 14, Location = new Point(0, y), Size = new Size(w, h), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            card.Controls.Add(new Label { Text = label, Location = new Point(16, 16), AutoSize = true, Font = new Font("Segoe UI Semibold", 16f), ForeColor = Muted, BackColor = Color.White });
            var text = new TextBox { Text = p.Text, Location = new Point(110, 12), Width = w - 330, Font = new Font("Segoe UI", 17f) };
            text.Leave += (o, e) => { if (text.Text.Trim() != p.Text) { p.Text = text.Text.Trim(); p.Kept = true; Save(); } };
            card.Controls.Add(text);
            Round.Frame(text, 10);
            if (p.Ties.Length > 0) card.Controls.Add(new Label { Text = "Ties in: " + p.Ties, Location = new Point(112, 62), Size = new Size(w - 340, 26), AutoEllipsis = true, Font = Look.Small, ForeColor = Muted, BackColor = Color.White, UseMnemonic = false });
            int bx = w - 206;
            foreach (var (t, act) in new (string, Action)[] { ("\u2191", () => Move(k, -1)), ("\u2193", () => Move(k, 1)), ("\u2715", () => Remove(k)) })
            {
                var b = Look.MakeButton(t, "", 56); b.Width = 56; b.Height = 46; b.Font = new Font("Segoe UI Symbol", 15f); b.Location = new Point(bx, 12);
                var a = act; b.Click += (o, e) => a();
                card.Controls.Add(b); bx += 64;
            }
            if (flag)
            {
                var tag = new RoundPanel { BackColor = Chip, Radius = 14, Location = new Point(112, 98), Size = new Size(220, 40) };
                tag.Controls.Add(new Label { Text = "Doesn't tie in yet", Location = new Point(14, 8), AutoSize = true, Font = new Font("Segoe UI Semibold", 14f), ForeColor = ChipText, BackColor = Chip });
                card.Controls.Add(tag);
                int x = 350;
                foreach (var (t, act) in new (string, Action)[] { ("Keep it", () => { p.Kept = true; Save(); ShowStep(3); }), ("Cut it", () => Remove(k)), ("Ask me about it", () => AskAbout(p)) })
                {
                    var b = Look.MakeButton(t, "", 120); b.Font = Look.Small; b.Height = 44; b.Location = new Point(x, 96);
                    var a = act; b.Click += (o, e) => a();
                    card.Controls.Add(b); x += b.Width + 10;
                }
            }
            scroll.Controls.Add(card);
            return y + h + 10;
        }

        void Move(int k, int by)
        {
            int to = k + by;
            if (to < 0 || to >= idea.Outline.Count) return;
            var p = idea.Outline[k]; idea.Outline.RemoveAt(k); idea.Outline.Insert(to, p);
            Save(); ShowStep(3);
        }

        void Remove(int k)
        {
            if (k < 0 || k >= idea.Outline.Count) return;
            idea.Outline.RemoveAt(k); Save(); ShowStep(3);
        }

        void AskAbout(OutlinePoint p)
        {
            if (!App.SeemsOnline) { Notice("The editor asks questions once the laptop is online."); return; }
            if (idea.Chat.Any(c => c.Waiting)) { ShowStep(1); return; }
            idea.RoundStart = idea.Chat.Count; idea.Enough = false; Save();
            ShowStep(1);
            if (!idea.Chat.Any(c => c.Waiting)) FetchQuestion($"This part of the outline doesn't seem to tie in to the message yet: \"{p.Text}\". The message is: \"{idea.Message}\". Ask him how that part connects to it, or what he'd want readers to take from it.");
        }

        int FactRow(Panel scroll, Fact f, int y, int w)
        {
            var card = new RoundPanel { BackColor = Color.White, Border = Look.Line, Radius = 14, Location = new Point(0, y), Size = new Size(w, 112), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            var use = new CheckBox { Text = f.Text, Checked = f.Use, Location = new Point(16, 10), Size = new Size(w - 40, 56), Font = new Font("Segoe UI", 16f), BackColor = Color.White, UseMnemonic = false };
            use.CheckedChanged += (o, e) => { f.Use = use.Checked; Save(); };
            card.Controls.Add(use);
            var src = new LinkLabel { Text = "Source: " + f.Site, AutoSize = true, Font = Look.Small, LinkColor = Look.Accent, BackColor = Color.White, Location = new Point(40, 72) };
            src.LinkClicked += (o, e) => { try { if (f.Url.StartsWith("https://")) System.Diagnostics.Process.Start(f.Url); } catch { } };
            card.Controls.Add(src);
            var check = new CheckBox { Text = "I checked it", Checked = f.Checked, AutoSize = true, Font = Look.Small, BackColor = Color.White, Location = new Point(Math.Max(420, w - 420), 70) };
            card.Controls.Add(check);
            var tag = new RoundPanel { BackColor = Chip, Radius = 13, Size = new Size(200, 34), Location = new Point(Math.Max(600, w - 230), 70), Visible = !f.Checked };
            tag.Controls.Add(new Label { Text = "Check before print", Location = new Point(12, 6), AutoSize = true, Font = new Font("Segoe UI Semibold", 12.5f), ForeColor = ChipText, BackColor = Chip });
            card.Controls.Add(tag);
            check.CheckedChanged += (o, e) => { f.Checked = check.Checked; tag.Visible = !f.Checked; Save(); };
            scroll.Controls.Add(card);
            return y + 122;
        }

        void LookUpFacts()
        {
            if (!App.SeemsOnline) { Notice("Looking up facts needs the internet."); return; }
            Ask("The editor is looking up facts with Google Search...", s => Planner.LookUpFacts(s, idea), r =>
            {
                if (r.Ok) { Save(); ShowStep(3); }
            });
        }

        void WriteDraft()
        {
            if (busy) return;
            if (draftBox != null) { var t = App.Unix(draftBox.Text).Trim(); if (t != idea.RoughDraft) { idea.RoughDraft = t; Save(); } }
            if (idea.Outline.Count == 0) { Notice("Make the outline first."); return; }
            if (idea.RoughDraft.Length > 0 && !Dialogs.Ask(FindForm(), "Write a new rough draft? It replaces the one below, including any changes you made to it.", "Write a new one", "Keep mine")) return;
            if (!App.SeemsOnline) { Notice("The editor writes the rough draft once the laptop is online."); return; }
            Ask("The editor is writing a rough draft from your story and answers...", s => Planner.RoughDraft(s, idea), r =>
            {
                if (r.Ok) { idea.RoughDraft = App.Unix(Spacing.Tidy(r.Text)); Save(); ShowStep(3); Say?.Invoke("The rough draft is ready. Make it yours before you publish."); }
            });
        }

        void TurnIntoArticle()
        {
            if (busy) return;
            if (draftBox != null) { var t = App.Unix(draftBox.Text).Trim(); if (t != idea.RoughDraft) { idea.RoughDraft = t; Save(); } }
            if (!string.IsNullOrEmpty(idea.ArticleId) && Store.Get(idea.ArticleId) != null) { OpenArticle?.Invoke(idea.ArticleId); return; }
            var t2 = idea.Title.Length > 0 ? idea.Title : idea.ShownTitle;
            var startsFrom = idea.RoughDraft.Length > 0 ? "the rough draft" : "your story";
            if (!Dialogs.Ask(FindForm(), $"Turn \"{t2}\" into an article?\r\n\r\nIt starts from {startsFrom}, with your plan beside it under See my plan. Then it's Polish It and Publish as usual.", "Turn it into an article", "Not yet")) return;
            var text = idea.RoughDraft.Length > 0 ? idea.RoughDraft : idea.Story;
            var a = Store.Create(t2, App.Unix(Spacing.Tidy(text)));
            Store.Update(a.Id, x => { x.IdeaId = idea.Id; x.PublishBy = idea.PublishBy; x.Message = idea.Message; });
            idea.ArticleId = a.Id; Save();
            OpenArticle?.Invoke(a.Id);
        }

        // ------------------------------------------------------------------ the row of steps

        class StepRow : Control
        {
            static readonly string[] Names = { "Story", "Questions", "Title and message", "Outline" };
            int current; Idea idea; int hover = -1;
            public Action<int> Clicked;
            readonly List<Rectangle> hits = new List<Rectangle>();

            public StepRow() { DoubleBuffered = true; ResizeRedraw = true; Cursor = Cursors.Hand; }

            public void Set(int step, Idea i) { current = step; idea = i; Invalidate(); }

            public bool Reachable(int n)
            {
                if (idea == null) return false;
                switch (n)
                {
                    case 0: return true;
                    case 1: return idea.Story.Trim().Length > 0;
                    case 2: return idea.Chat.Count > 0 || idea.TitleOptions.Count > 0;
                    default: return idea.Outline.Count > 0;
                }
            }

            bool Done(int n)
            {
                switch (n)
                {
                    case 0: return idea.Story.Trim().Length > 0;
                    case 1: return idea.Answered > 0;
                    case 2: return idea.Title.Length > 0 && idea.Message.Length > 0;
                    default: return idea.Outline.Count > 0;
                }
            }

            protected override void OnMouseMove(MouseEventArgs e) { int h = hits.FindIndex(r => r.Contains(e.Location)); if (h != hover) { hover = h; Invalidate(); } }
            protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }
            protected override void OnMouseClick(MouseEventArgs e) { int h = hits.FindIndex(r => r.Contains(e.Location)); if (h >= 0) Clicked?.Invoke(h); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(Parent?.BackColor ?? Color.White); g.SmoothingMode = SmoothingMode.AntiAlias;
                hits.Clear();
                if (idea == null) return;
                int x = 0, cy = Height / 2;
                for (int n = 0; n < Names.Length; n++)
                {
                    bool now = n == current, done = Done(n) && !now, can = Reachable(n);
                    var col = now ? Look.Accent : done ? Look.Publish : Look.Line;
                    using (var b = new SolidBrush(col)) g.FillEllipse(b, x, cy - 17, 34, 34);
                    if (done) using (var pen = new Pen(Color.White, 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(pen, new[] { new Point(x + 9, cy + 1), new Point(x + 15, cy + 7), new Point(x + 26, cy - 6) });
                    if (now) g.FillEllipse(Brushes.White, x + 11, cy - 6, 12, 12);
                    var font = now ? new Font("Segoe UI Semibold", 17f) : new Font("Segoe UI", 17f);
                    var tw = TextRenderer.MeasureText(Names[n], font).Width;
                    TextRenderer.DrawText(g, Names[n], font, new Point(x + 42, cy - 15), can || now ? (hover == n && !now ? Look.Accent : Look.Text) : Look.Muted);
                    hits.Add(new Rectangle(x, 0, 42 + tw, Height));
                    x += 42 + tw + 14;
                    if (n < Names.Length - 1) { using (var pen = new Pen(Look.Line, 3f)) g.DrawLine(pen, x, cy, x + 18, cy); x += 32; }
                    font.Dispose();
                }
            }
        }
    }

    // A small box to change one answer.
    public static class TextPrompt
    {
        public static string Ask(IWin32Window owner, string heading, string question, string value)
        {
            using (var f = new Form { Text = App.Name, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowIcon = false, StartPosition = FormStartPosition.CenterParent, Font = Look.Big, BackColor = Color.White, ClientSize = new Size(860, 420), AutoScaleMode = AutoScaleMode.Dpi })
            {
                f.Controls.Add(new Label { Text = heading, Location = new Point(28, 20), AutoSize = true, Font = new Font("Segoe UI Semibold", 20f) });
                f.Controls.Add(new Label { Text = question, Location = new Point(28, 66), Size = new Size(800, 60), Font = new Font("Segoe UI", 16f), ForeColor = Look.Muted, UseMnemonic = false });
                var box = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Location = new Point(28, 134), Size = new Size(804, 160), Font = new Font("Segoe UI", 18f), Text = value ?? "" };
                f.Controls.Add(box); Round.Frame(box, 12);
                var save = Look.MakeButton("Save", "primary", 150); save.Location = new Point(860 - 28 - 150, 330); save.DialogResult = DialogResult.OK;
                var cancel = Look.MakeButton("Cancel", "", 150); cancel.Location = new Point(860 - 28 - 150 - 164, 330); cancel.DialogResult = DialogResult.Cancel;
                f.Controls.Add(save); f.Controls.Add(cancel); f.CancelButton = cancel;
                return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
            }
        }
    }

    // See my plan: the idea behind an article, beside the writing.
    public class PlanForm : Form
    {
        public PlanForm(Idea i, Action changed)
        {
            Text = "My plan: " + (i.Title.Length > 0 ? i.Title : i.ShownTitle); Font = Look.Big; BackColor = Color.White; AutoScaleMode = AutoScaleMode.Dpi;
            if (Look.AppIcon != null) Icon = Look.AppIcon;
            var area = Screen.PrimaryScreen.WorkingArea;
            StartPosition = FormStartPosition.Manual; Size = new Size(Math.Min(760, area.Width / 2), area.Height); Location = new Point(area.Right - Width, area.Top);
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(24) };
            Controls.Add(scroll);
            int y = 16, w = Width - 90;
            void Head(string t) { scroll.Controls.Add(new Label { Text = t, Location = new Point(20, y), AutoSize = true, Font = new Font("Segoe UI Semibold", 19f) }); y += 44; }
            void Para(string t, Color? c = null)
            {
                var font = new Font("Segoe UI", 15f);
                var h = TextRenderer.MeasureText(t, font, new Size(w, 0), TextFormatFlags.WordBreak).Height + 6;
                scroll.Controls.Add(new Label { Text = t, Location = new Point(20, y), Size = new Size(w, h), Font = font, ForeColor = c ?? Look.Text, UseMnemonic = false });
                y += h + 8;
            }
            if (i.Message.Length > 0) { Head("The message"); Para(i.Message); }
            if (i.Outline.Count > 0) { Head("Outline"); Para(Planner.OutlineText(i)); }
            if (i.Facts.Count > 0)
            {
                Head("Facts");
                foreach (var f in i.Facts)
                {
                    var cb = new CheckBox { Text = (f.Use ? "" : "(not used) ") + f.Text + "   [" + f.Site + "]", Checked = f.Checked, Location = new Point(20, y), Size = new Size(w, 60), Font = new Font("Segoe UI", 14f), UseMnemonic = false };
                    var fact = f;
                    cb.CheckedChanged += (o, e) => { fact.Checked = cb.Checked; IdeaStore.Save(i); changed?.Invoke(); };
                    scroll.Controls.Add(cb); y += 64;
                }
                Para("Tick a fact once you've checked it.", Look.Muted);
            }
            var answered = i.Chat.Where(c => !c.Waiting && !c.Skipped).ToList();
            if (answered.Count > 0)
            {
                Head("Your answers");
                foreach (var c in answered) { Para(c.Question, Look.Muted); Para(c.Answer); }
            }
            Head("Your story"); Para(i.Story);
            scroll.Controls.Add(new Panel { Location = new Point(0, y), Size = new Size(10, 20) });
        }
    }
}
