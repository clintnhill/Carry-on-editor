// Carry-on Editor: ideas. A story idea, the editor's questions about it, a title and message, facts and an outline,
// until it is turned into an article.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CarryOnEditor
{
    public class ChatTurn
    {
        public string Question { get; set; } = "";
        public string Answer { get; set; } = "";       // "" while waiting for his answer
        public bool Skipped { get; set; }
        public bool Waiting => !Skipped && string.IsNullOrEmpty(Answer);
    }

    public class Fact
    {
        public string Text { get; set; } = "";
        public string Site { get; set; } = "";
        public string Url { get; set; } = "";
        public bool Use { get; set; }
        public bool Checked { get; set; }
    }

    public class OutlinePoint
    {
        public string Kind { get; set; } = "point";    // opening, point, closing
        public string Text { get; set; } = "";
        public string Ties { get; set; } = "";         // how it ties to the message
        public bool Fits { get; set; } = true;
        public bool Kept { get; set; }                 // he said keep it anyway
    }

    public class Idea
    {
        public string Id { get; set; } = "";
        public string Created { get; set; } = "";
        public string Modified { get; set; } = "";
        public string PublishBy { get; set; } = "";    // yyyy-MM-dd, or "" for no date
        public string Story { get; set; } = "";
        public List<ChatTurn> Chat { get; set; } = new List<ChatTurn>();
        public int RoundStart { get; set; }            // where the current round of questions began
        public bool Enough { get; set; }               // the editor thinks it has the key details
        public List<string> TitleOptions { get; set; } = new List<string>();
        public List<string> MessageOptions { get; set; } = new List<string>();
        public List<string> NamesFound { get; set; } = new List<string>();
        public string Title { get; set; } = "";
        public string Message { get; set; } = "";
        public bool FriendStory { get; set; }
        public bool FriendOk { get; set; }
        public List<Fact> Facts { get; set; } = new List<Fact>();
        public List<OutlinePoint> Outline { get; set; } = new List<OutlinePoint>();
        public string RoughDraft { get; set; } = "";
        public string ArticleId { get; set; } = "";
        public string RemindedFor { get; set; } = "";  // the date a reminder was shown for

        public int Answered => Chat.Count(c => !c.Skipped && !string.IsNullOrEmpty(c.Answer));
        public int AnsweredThisRound => Chat.Skip(Math.Min(RoundStart, Chat.Count)).Count(c => !c.Skipped && !string.IsNullOrEmpty(c.Answer));

        // Which step it's on, for the tag in the list.
        public string Step
        {
            get
            {
                if (!string.IsNullOrEmpty(ArticleId)) return "Article";
                if (Outline.Count > 0) return RoughDraft.Length > 0 ? "Draft" : "Outline";
                if (Title.Length > 0 || TitleOptions.Count > 0) return "Title";
                if (Chat.Count > 0) return "Questions";
                return "Story";
            }
        }

        public string ShownTitle
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Title)) return Title.Trim();
                var words = Regex.Split(App.Unix(Story ?? "").Trim(), @"\s+").Where(w => w.Length > 0).Take(7).ToList();
                return words.Count == 0 ? "New story" : string.Join(" ", words) + (Regex.Split(Story.Trim(), @"\s+").Length > 7 ? "..." : "");
            }
        }

        public DateTime? Due => DateTime.TryParse(PublishBy, out var d) ? d.Date : (DateTime?)null;

        public static string DueText(DateTime? due)
        {
            if (due == null) return "";
            var days = (due.Value.Date - DateTime.Today).Days;
            var when = "Due " + due.Value.ToString("ddd, MMM d");
            if (days < 0) return when + " (past)";
            if (days == 0) return when + " (today)";
            if (days == 1) return when + " (tomorrow)";
            if (days == 2) return when + " (in 2 days)";
            return when;
        }

        public static bool Soon(DateTime? due) => due != null && (due.Value.Date - DateTime.Today).Days <= 2;
    }

    public static class IdeaStore
    {
        static string Dir => Path.Combine(Store.DataDir, "Ideas");
        static string PathOf(string id) => Path.Combine(Dir, id + ".json");
        static JavaScriptSerializer Js => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        static Idea Read(string path)
        {
            return Fix(Js.Deserialize<Idea>(App.ReadText(path).TrimStart('\uFEFF')));
        }

        static Idea Clone(Idea i) => Fix(Js.Deserialize<Idea>(Js.Serialize(i)));

        static Idea Fix(Idea i)
        {
            foreach (var p in typeof(Idea).GetProperties().Where(p => p.CanWrite && p.PropertyType == typeof(string)))
                if (p.GetValue(i) == null) p.SetValue(i, "");
            if (i.Chat == null) i.Chat = new List<ChatTurn>();
            if (i.TitleOptions == null) i.TitleOptions = new List<string>();
            if (i.MessageOptions == null) i.MessageOptions = new List<string>();
            if (i.NamesFound == null) i.NamesFound = new List<string>();
            if (i.Facts == null) i.Facts = new List<Fact>();
            if (i.Outline == null) i.Outline = new List<OutlinePoint>();
            return i;
        }

        // In the window, ideas are kept in memory and saved in the background (see DiskQueue).
        static readonly object gate = new object();
        static Dictionary<string, Idea> cache;
        static string cacheDir;

        static Dictionary<string, Idea> LoadFolder()
        {
            var d = new Dictionary<string, Idea>(StringComparer.Ordinal);
            if (Store.DataDir == null) return d;
            if (Directory.Exists(Dir))
                foreach (var f in Directory.GetFiles(Dir, "*.json"))
                {
                    try { var i = Read(f); if (!string.IsNullOrEmpty(i.Id)) d[i.Id] = i; } catch (Exception ex) { App.Log("Skipped unreadable idea " + f + ": " + ex.Message); }
                }
            foreach (var (path, json, delete) in DiskQueue.PendingIn(Dir))
            {
                var id = Path.GetFileNameWithoutExtension(path);
                if (delete) { d.Remove(id); continue; }
                try { var i = Js.Deserialize<Idea>(json); if (i != null) d[id] = Fix(i); } catch { }
            }
            return d;
        }

        static void EnsureLoaded()
        {
            if (cache != null && cacheDir == Store.DataDir) return;
            var d = LoadFolder();
            lock (gate) { cache = d; cacheDir = Store.DataDir; }
        }

        public static void Refresh()
        {
            if (!DiskQueue.Behind || Store.DataDir == null) return;
            if (cache == null || cacheDir != Store.DataDir) { EnsureLoaded(); return; }
            var started = DateTimeOffset.Now;
            var disk = LoadFolder();
            lock (gate)
            {
                var next = new Dictionary<string, Idea>(StringComparer.Ordinal);
                foreach (var kv in disk)
                    next[kv.Key] = cache.TryGetValue(kv.Key, out var mine) && string.CompareOrdinal(mine.Modified, kv.Value.Modified) > 0 ? mine : kv.Value;
                foreach (var kv in cache)
                    if (!next.ContainsKey(kv.Key) && (App.ParseTime(kv.Value.Modified) ?? DateTimeOffset.MinValue) > started.AddMinutes(-2)) next[kv.Key] = kv.Value;
                cache = next;
            }
        }

        public static Idea Create(string publishBy)
        {
            var i = new Idea { Id = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6), Created = App.NowText(), PublishBy = publishBy ?? "" };
            Save(i);
            return i;
        }

        public static void Save(Idea i)
        {
            i.Modified = App.NowText();
            var json = Js.Serialize(i);
            if (DiskQueue.Behind)
            {
                EnsureLoaded();
                lock (gate) cache[i.Id] = Clone(i);
                DiskQueue.Write(PathOf(i.Id), json);
                return;
            }
            Directory.CreateDirectory(Dir);
            App.WriteTextAtomic(PathOf(i.Id), json);
        }

        public static Idea Get(string id)
        {
            if (id == null || Store.DataDir == null) return null;
            if (!DiskQueue.Behind) return File.Exists(PathOf(id)) ? Read(PathOf(id)) : null;
            EnsureLoaded();
            lock (gate) return cache.TryGetValue(id, out var i) ? Clone(i) : null;
        }

        // Soonest publish date first, then ideas with no date, newest first.
        static List<Idea> Sorted(IEnumerable<Idea> ideas) => ideas.OrderBy(i => i.Due ?? DateTime.MaxValue).ThenByDescending(i => i.Created, StringComparer.Ordinal).ToList();

        public static List<Idea> All()
        {
            if (Store.DataDir == null) return new List<Idea>();
            if (DiskQueue.Behind)
            {
                EnsureLoaded();
                lock (gate) return Sorted(cache.Values.Select(Clone));
            }
            var list = new List<Idea>();
            if (!Directory.Exists(Dir)) return list;
            foreach (var f in Directory.GetFiles(Dir, "*.json"))
            {
                try { list.Add(Read(f)); } catch (Exception ex) { App.Log("Skipped unreadable idea " + f + ": " + ex.Message); }
            }
            return Sorted(list);
        }

        // Quick read-only looks at the ideas in memory (no copies made). Don't change what they return.
        public static List<Idea> Peek()
        {
            if (!DiskQueue.Behind || Store.DataDir == null) return All();
            EnsureLoaded();
            lock (gate) return Sorted(cache.Values);
        }

        public static Idea PeekOne(string id)
        {
            if (!DiskQueue.Behind || id == null || Store.DataDir == null) return Get(id);
            EnsureLoaded();
            lock (gate) return cache.TryGetValue(id, out var i) ? i : null;
        }

        public static void Delete(string id)
        {
            var deleted = Path.Combine(Store.DeletedDir, "idea-" + id + ".json");
            if (DiskQueue.Behind)
            {
                EnsureLoaded();
                lock (gate) cache.Remove(id);
                DiskQueue.Delete(PathOf(id), deleted);
                return;
            }
            var p = PathOf(id);
            if (!File.Exists(p)) return;
            Directory.CreateDirectory(Store.DeletedDir);
            File.Copy(p, deleted, true);
            File.Delete(p);
        }
    }

    // The editor's planning help: questions, titles and messages, facts, the outline and the rough draft.
    public static class Planner
    {
        public const string FactsModel = "gemini-2.5-flash-lite";   // Google Search is free on this one

        public class Reply
        {
            public bool Ok;
            public string Text = "";
            public string Problem = "";
            public int Status;
            public bool Offline;
            public bool FellBack;          // the smarter model wasn't available, so the everyday one answered
            public Dictionary<string, object> Raw;
        }

        static string Rules(Settings s) =>
$@"You are helping {s.WriterName}, who writes a column for a small town newspaper. Every column is about something that really happened, usually in his own life and often in a friend's.
Ground rules:
- His memory is the source. Never make up a person, a quote, an event or a detail he didn't give you. If you need something, ask.
- Keep his words and his way of telling it.
- Use these exact spellings for people and places:
{NamesBlock()}";

        static string NamesBlock()
        {
            var names = Names.List();
            return names.Count > 0 ? string.Join("\n", names.Select(n => "  " + n)) : "  (none listed yet)";
        }

        static string Voice()
        {
            var v = App.ReadText(App.VoicePath).Trim();
            return v.Length > 0 ? v : App.ReadText(App.VoiceDefaultPath).Trim();
        }

        public static string StoryBlock(Idea i, bool withFacts = false)
        {
            var sb = new StringBuilder();
            sb.Append("----- HIS STORY, IN HIS WORDS -----\n").Append(App.Unix(i.Story).Trim()).Append("\n");
            var answered = i.Chat.Where(c => !c.Waiting).ToList();
            if (answered.Count > 0)
            {
                sb.Append("\n----- YOUR QUESTIONS AND HIS ANSWERS -----\n");
                foreach (var c in answered)
                    sb.Append("Q: ").Append(c.Question).Append("\nA: ").Append(c.Skipped ? "(he skipped this one)" : App.Unix(c.Answer).Trim()).Append("\n");
            }
            if (i.Title.Length > 0) sb.Append("\n----- TITLE -----\n").Append(i.Title).Append("\n");
            if (i.Message.Length > 0) sb.Append("\n----- THE MESSAGE FOR READERS -----\n").Append(i.Message).Append("\n");
            if (withFacts && i.Facts.Any(f => f.Use))
            {
                sb.Append("\n----- OUTSIDE FACTS HE CHOSE (each one still needs checking) -----\n");
                foreach (var f in i.Facts.Where(f => f.Use)) sb.Append("- ").Append(f.Text).Append("\n");
            }
            return sb.ToString();
        }

        static Reply Call(Settings s, string model, string prompt, bool json, bool search = false, bool think = false)
        {
            if (!s.IsSetUp) return new Reply { Problem = "There's no Gemini key set up yet. Open Settings to add it." + s.HelpLine };
            var payload = new Dictionary<string, object>
            {
                ["contents"] = new object[] { new Dictionary<string, object> { ["role"] = "user", ["parts"] = new object[] { new Dictionary<string, object> { ["text"] = prompt } } } }
            };
            var gen = new Dictionary<string, object>();
            if (json) gen["responseMimeType"] = "application/json";
            if (think && model.StartsWith("gemini-3")) gen["thinkingConfig"] = new Dictionary<string, object> { ["thinkingLevel"] = "medium" };
            if (gen.Count > 0) payload["generationConfig"] = gen;
            if (search) payload["tools"] = new object[] { new Dictionary<string, object> { ["google_search"] = new Dictionary<string, object>() } };
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var (status, body, error) = Gemini.Post($"{Gemini.Base}/{model}:generateContent", s.Key, js.Serialize(payload));
            if (status != 200)
            {
                App.Log($"Planner {model} error {status}: {error} {Gemini.Truncate(body, 600)}");
                var failed = Problem(s, status, body);
                failed.Status = status;
                return failed;
            }
            return Read(js, body);
        }

        static Reply Problem(Settings s, int status, string body)
        {
                if (status == 0) return new Reply { Offline = true, Problem = "I couldn't reach the editor. The internet may be down. Your story is saved, so try again once you're online." };
                if (status == 429 || body.Contains("RESOURCE_EXHAUSTED"))
                    return new Reply { Problem = Regex.IsMatch(body, "PerDay|per day|daily", RegexOptions.IgnoreCase) ? "Google's free allowance for today is used up. Try again tomorrow." : "Google's free plan asked to slow down. Wait a minute and try again." };
                if (status == 401 || status == 403 || body.Contains("API_KEY")) return new Reply { Problem = "Google didn't accept the editing key. Check it in Settings." + s.HelpLine };
                if (status >= 500) return new Reply { Problem = "The editor is busy right now. Try again in a minute." };
                return new Reply { Problem = $"The editor couldn't do that one ({status}). Try again in a minute." + s.HelpLine };
        }

        static Reply Read(JavaScriptSerializer js, string body)
        {
            Dictionary<string, object> resp;
            try { resp = js.DeserializeObject(body) as Dictionary<string, object>; } catch { resp = null; }
            var text = new StringBuilder();
            if (resp != null && resp.TryGetValue("candidates", out var cands) && cands is object[] ca && ca.Length > 0 && ca[0] is Dictionary<string, object> c0
                && c0.TryGetValue("content", out var co) && co is Dictionary<string, object> cod && cod.TryGetValue("parts", out var parts) && parts is object[] pa)
                foreach (var p in pa.OfType<Dictionary<string, object>>())
                {
                    if (p.TryGetValue("thought", out var th) && th is bool tb && tb) continue;
                    if (p.TryGetValue("text", out var t) && t != null) text.Append(t);
                }
            if (text.Length == 0) return new Reply { Problem = "The editor sent back an empty answer. Try again." };
            return new Reply { Ok = true, Text = text.ToString(), Raw = resp };
        }

        // Uses the smarter model for ideas, and falls back to the everyday editing model when the smarter one
        // isn't available or its free allowance (about 20 a day) is used up.
        static Reply Smart(Settings s, string prompt, bool json)
        {
            var model = string.IsNullOrWhiteSpace(s.PlannerModel) ? s.Model : s.PlannerModel.Trim();
            var r = Call(s, model, prompt, json, think: true);
            if (r.Ok || r.Offline || model == s.Model || !(r.Status == 404 || r.Status == 429 || r.Status == 400)) return r;
            App.Log($"Ideas model {model} gave {r.Status}; using {s.Model} instead.");
            var again = Call(s, s.Model, prompt, json);
            again.FellBack = again.Ok;
            return again;
        }

        static Dictionary<string, object> Json(string text)
        {
            var t = text.Trim();
            t = Regex.Replace(t, @"^```(?:json)?\s*|\s*```$", "");
            int a = t.IndexOf('{'), b = t.LastIndexOf('}');
            if (a < 0 || b <= a) return null;
            try { return new JavaScriptSerializer().DeserializeObject(t.Substring(a, b - a + 1)) as Dictionary<string, object>; } catch { return null; }
        }

        static string Str(Dictionary<string, object> d, string key) => d != null && d.TryGetValue(key, out var v) && v != null ? Clean(v.ToString()) : "";
        static bool Bool(Dictionary<string, object> d, string key) => d != null && d.TryGetValue(key, out var v) && v is bool b && b;
        static List<string> List(Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) && v is object[] arr ? arr.Select(x => Clean(x?.ToString() ?? "")).Where(x => x.Length > 0).ToList() : new List<string>();
        static string Clean(string t) => Regex.Replace(t.Replace("**", "").Replace("\u2014", ", ").Trim(), @"\s+", " ");

        // ---------------------------------------------------------------- questions

        public static Reply NextQuestion(Settings s, Idea i, string focus = "")
        {
            var last = i.Chat.LastOrDefault(c => !c.Waiting && !c.Skipped);
            var prompt = Rules(s) + $@"

You are his editor at the paper, sitting across the table from him over a cup of coffee, helping him get this story down right before he writes it. You ask one good question at a time, the way a friendly small town newspaper editor would.

How he writes, so your questions suit his kind of column:
{Voice()}

Before you ask, read his whole story and everything he has told you so far. Then work out quietly, without writing it down:
- what a reader would most want to know that he hasn't said yet,
- which moment is the most vivid, funny or surprising and deserves more detail,
- what in his most recent answer is worth following up.
Then ask ONE question about the single best of those. When his last answer opened a door, follow it up rather than jumping to a new topic.

Ask for things only he would know: what someone said, as near as he remembers; what it looked, sounded or smelled like; how people felt; what happened next; why it still matters to him.
- Don't ask about anything he already told you, and don't repeat a question.
- Don't ask a yes or no question, and don't ask two things at once.
- Don't ask about facts anyone could look up, like dates, scores or the weather. Those get looked up later.
- If the story is about a friend or someone else and he hasn't said, at some point ask whose story it is, whether they're OK with it running in the paper and how they'd like to be named.
- Never suggest an answer or guess at a detail.

The kind of questions a good editor asks:
- ""You said Earl stood up and hollered at the TV. What did he holler, as near as you remember?""
- ""What did the kitchen smell like that afternoon? Was somebody cooking?""
- ""On the drive home that night, what were the two of you talking about?""
- ""Why do you reckon that day stuck with you all these years?""

Keep it warm and plain, under 30 words, the way you'd say it to him.
{(last != null ? "\nHis most recent answer was to: \"" + last.Question + "\"\n" : "")}{(focus.Length > 0 ? "\nThis time, ask about this: " + focus + "\n" : "")}
Reply as JSON only: {{""question"": ""..."", ""enough"": true or false}}. Set enough to true only when a reader would know who was there, where it happened, what happened, how it ended and why it matters to him.

" + StoryBlock(i);
            var r = Smart(s, prompt, true);
            if (!r.Ok) return r;
            var d = Json(r.Text);
            var q = Str(d, "question");
            if (q.Length == 0) return new Reply { Problem = "The editor's question came back garbled. Click Ask me more to try again." };
            return new Reply { Ok = true, Text = q, FellBack = r.FellBack, Raw = new Dictionary<string, object> { ["enough"] = Bool(d, "enough") } };
        }

        // ---------------------------------------------------------------- title and message

        public static Reply TitleAndMessage(Settings s, Idea i)
        {
            var prompt = Rules(s) + @"

Your job now: read his story and his answers, then suggest:
- three titles for the column, short like a newspaper headline, in his plain style
- three possible overarching messages: one plain sentence each, the takeaway for readers, like the reminder he closes his columns with. Draw them only from what he told you.
Also say whether the story is mostly about a friend or another person (friend_story), and list every person and place he named, spelled exactly as he wrote them (names).
Reply as JSON only: {""titles"": [""..."", ""..."", ""...""], ""messages"": [""..."", ""..."", ""...""], ""friend_story"": true or false, ""names"": [""...""]}

" + StoryBlock(i);
            var r = Smart(s, prompt, true);
            if (!r.Ok) return r;
            var d = Json(r.Text);
            var titles = List(d, "titles").Select(t => t.Trim('"')).Take(3).ToList();
            var messages = List(d, "messages").Take(3).ToList();
            if (titles.Count == 0 || messages.Count == 0) return new Reply { Problem = "The editor's ideas came back garbled. Click Suggest again." };
            i.TitleOptions = titles; i.MessageOptions = messages;
            i.FriendStory = Bool(d, "friend_story");
            var known = new HashSet<string>(Names.List().Select(n => n.Replace('\u2019', '\'')), StringComparer.OrdinalIgnoreCase);
            i.NamesFound = List(d, "names").Select(n => n.Replace('\u2019', '\'')).Where(n => n.Length > 1 && !known.Contains(n) && (i.Story + " " + string.Join(" ", i.Chat.Select(c => c.Answer))).IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0).Distinct().Take(12).ToList();
            return new Reply { Ok = true, FellBack = r.FellBack };
        }

        // ---------------------------------------------------------------- facts (Google Search)

        public static Reply LookUpFacts(Settings s, Idea i)
        {
            var prompt = $@"Here is a true story a newspaper columnist is writing about. Use Google Search to find 3 to 5 outside facts that relate to it and that a reader could check: dates, the weather, history, game results, prices of the time and the like.
Only facts you found with Google Search. Nothing about the writer or his friends themselves. One fact per line, each starting with ""- "", in one plain sentence. No other text.

" + StoryBlock(i);
            var r = Call(s, FactsModel, prompt, false, search: true);
            if (!r.Ok) return r;
            var facts = ParseFacts(r.Text, r.Raw);
            if (facts.Count == 0) return new Reply { Problem = "The editor didn't find any facts with a source this time. You can try again, or skip this step." };
            foreach (var f in facts) if (!i.Facts.Any(x => x.Text == f.Text)) i.Facts.Add(f);
            return new Reply { Ok = true };
        }

        // Pairs each fact line with the web pages Google Search used for it. Facts with no source are dropped.
        public static List<Fact> ParseFacts(string text, Dictionary<string, object> raw)
        {
            var chunks = new List<(string uri, string title)>();
            var supports = new List<(string seg, List<int> idx)>();
            if (raw != null && raw.TryGetValue("candidates", out var cands) && cands is object[] ca && ca.Length > 0 && ca[0] is Dictionary<string, object> c0
                && c0.TryGetValue("groundingMetadata", out var gm) && gm is Dictionary<string, object> g)
            {
                if (g.TryGetValue("groundingChunks", out var gc) && gc is object[] gca)
                    foreach (var ch in gca.OfType<Dictionary<string, object>>())
                        if (ch.TryGetValue("web", out var w) && w is Dictionary<string, object> wd)
                            chunks.Add((wd.TryGetValue("uri", out var u) ? u?.ToString() ?? "" : "", wd.TryGetValue("title", out var t) ? t?.ToString() ?? "" : ""));
                        else chunks.Add(("", ""));
                if (g.TryGetValue("groundingSupports", out var gs) && gs is object[] gsa)
                    foreach (var sp in gsa.OfType<Dictionary<string, object>>())
                    {
                        var seg = sp.TryGetValue("segment", out var sg) && sg is Dictionary<string, object> sgd && sgd.TryGetValue("text", out var st) ? st?.ToString() ?? "" : "";
                        var idx = sp.TryGetValue("groundingChunkIndices", out var gi) && gi is object[] gia ? gia.Select(x => Convert.ToInt32(x)).ToList() : new List<int>();
                        supports.Add((seg, idx));
                    }
            }
            var facts = new List<Fact>();
            foreach (var line in App.Unix(text).Split('\n'))
            {
                var t = line.Trim();
                if (!t.StartsWith("-") && !t.StartsWith("*")) continue;
                t = Clean(t.TrimStart('-', '*', ' '));
                if (t.Length < 8) continue;
                var src = supports.Where(sp => sp.seg.Length > 0 && (t.Contains(Clean(sp.seg)) || Clean(sp.seg).Contains(t)))
                                  .SelectMany(sp => sp.idx).Where(n => n >= 0 && n < chunks.Count && chunks[n].uri.StartsWith("https://")).Select(n => chunks[n]).FirstOrDefault();
                if (src.uri == null) continue;
                facts.Add(new Fact { Text = t, Url = src.uri, Site = src.title.Length > 0 ? src.title : "source" });
            }
            return facts.Take(5).ToList();
        }

        // ---------------------------------------------------------------- outline

        public static Reply MakeOutline(Settings s, Idea i)
        {
            var prompt = Rules(s) + @"

Your job now: build an outline for the column from his story, his answers, the message and any facts he chose.
- One opening, three to five points in the order of the story, and one closing that lands the message.
- Each item is one short line in his own words where you can. Don't add anything he didn't give you.
- For each item, say in a few words how it ties to the message (ties), and whether it supports the message (fits).
Reply as JSON only: {""outline"": [{""kind"": ""opening"" or ""point"" or ""closing"", ""text"": ""..."", ""ties"": ""..."", ""fits"": true or false}]}

" + StoryBlock(i, withFacts: true);
            var r = Smart(s, prompt, true);
            if (!r.Ok) return r;
            var d = Json(r.Text);
            var items = d != null && d.TryGetValue("outline", out var o) && o is object[] arr ? arr.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
            var points = items.Select(x => new OutlinePoint
            {
                Kind = new[] { "opening", "point", "closing" }.Contains(Str(x, "kind").ToLowerInvariant()) ? Str(x, "kind").ToLowerInvariant() : "point",
                Text = Str(x, "text"), Ties = Str(x, "ties"),
                Fits = !(x.TryGetValue("fits", out var f) && f is bool fb && !fb)
            }).Where(p => p.Text.Length > 0).Take(9).ToList();
            if (points.Count == 0) return new Reply { Problem = "The editor's outline came back garbled. Click Make my outline to try again." };
            i.Outline = points;
            return new Reply { Ok = true, FellBack = r.FellBack };
        }

        public static string OutlineText(Idea i)
        {
            var sb = new StringBuilder();
            int n = 1;
            foreach (var p in i.Outline)
            {
                var label = p.Kind == "opening" ? "Opening" : p.Kind == "closing" ? "Closing" : (n++).ToString();
                sb.Append(label).Append(": ").Append(p.Text).Append("\n");
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- rough draft

        public static Reply RoughDraft(Settings s, Idea i)
        {
            var title = i.Title.Length > 0 ? i.Title : i.ShownTitle;
            var prompt = Rules(s) + $@"

Your job now: write a rough first draft of the column for him to rewrite, following the outline.
- Use only his story, his answers and the facts he chose. No people, quotes or events he didn't give you.
- Where the draft needs a detail he didn't give, leave a short gap in square brackets with a question, like [what did he say?]. Never fill it in yourself.
- Write it in his voice, using the voice guide below. Close on the message.
- Start with the title on its own line, then ""By {s.WriterName}"" on its own line. Put exactly one empty line between every paragraph. Plain text only: no bold, no headings, no notes.

----- VOICE GUIDE -----
{Voice()}

----- OUTLINE -----
{OutlineText(i)}
" + StoryBlock(i, withFacts: true).Replace("----- TITLE -----\n" + i.Title, "----- TITLE -----\n" + title);
            var r = Smart(s, prompt, false);
            if (!r.Ok) return r;
            var text = Gemini.Repair(r.Text);
            if (text.Trim().Length < 40) return new Reply { Problem = "The rough draft came back empty. Try again." };
            return new Reply { Ok = true, Text = text, FellBack = r.FellBack };
        }

        // Gaps the rough draft left for him, like [what did he say?].
        public static List<string> Gaps(string text) =>
            Regex.Matches(text ?? "", @"\[[^\]\n]{2,120}\]").Cast<Match>().Select(m => m.Value).Distinct().ToList();
    }

    // A pop-up the morning before something is due (and on the day, if it was missed).
    public static class Reminders
    {
        public static List<string> Due()
        {
            var lines = new List<string>();
            var today = DateTime.Today;
            bool morning = DateTime.Now.Hour >= 7;
            foreach (var i in IdeaStore.All())
            {
                if (!string.IsNullOrEmpty(i.ArticleId) || i.Due == null) continue;
                var days = (i.Due.Value - today).Days;
                if (!((days == 1 && morning) || days == 0)) continue;
                var key = i.PublishBy + (days == 0 ? "-today" : "-before");
                if (i.RemindedFor == key) continue;
                i.RemindedFor = key; IdeaStore.Save(i);
                lines.Add((days == 0 ? "Due today: " : "Due tomorrow: ") + i.ShownTitle);
            }
            foreach (var a in Store.All())
            {
                if (a.Status == "Published" || !DateTime.TryParse(a.PublishBy, out var d)) continue;
                var days = (d.Date - today).Days;
                if (!((days == 1 && morning) || days == 0)) continue;
                var key = a.PublishBy + (days == 0 ? "-today" : "-before");
                if (a.RemindedFor == key) continue;
                Store.Update(a.Id, x => x.RemindedFor = key);
                lines.Add((days == 0 ? "Due today: " : "Due tomorrow: ") + a.Title);
            }
            return lines;
        }

        // Shows a Windows notification. Works with or without the app's window.
        public static void Show(List<string> lines, System.Windows.Forms.NotifyIcon icon = null)
        {
            if (lines == null || lines.Count == 0) return;
            var text = string.Join("\n", lines.Take(4));
            bool own = icon == null;
            try
            {
                if (own) icon = new System.Windows.Forms.NotifyIcon { Icon = Look.AppIcon ?? System.Drawing.SystemIcons.Information, Text = App.Name };
                icon.Visible = true;
                icon.ShowBalloonTip(15000, App.Name + " reminder", text, System.Windows.Forms.ToolTipIcon.Info);
                if (own)
                {
                    var until = DateTime.Now.AddSeconds(12);
                    while (DateTime.Now < until) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(100); }
                    icon.Visible = false; icon.Dispose();
                }
            }
            catch (Exception ex) { App.Log("Reminder failed: " + ex.Message); }
            App.Log("Reminder: " + text.Replace("\n", " / "));
        }
    }
}
