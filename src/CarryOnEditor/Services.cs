// Carry-on Editor: Gemini editing, the names check, Word files, email, the background worker and updates.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml;

namespace CarryOnEditor
{
    // ------------------------------------------------------------------ spacing

    public static class Spacing
    {
        // One paragraph per line of text, with exactly one empty line between every paragraph.
        public static string Tidy(string text)
        {
            var lines = App.Unix(text).Split('\n').Select(l => l.TrimEnd()).Where(l => l.Trim().Length > 0);
            return string.Join("\r\n\r\n", lines);
        }

        public static string[] Paragraphs(string text) => App.Unix(text).Split('\n').Select(l => l.TrimEnd()).Where(l => l.Trim().Length > 0).ToArray();

        // A short line with no sentence ending: a title, a byline ("By Pat Smith") or a sign-off.
        public static bool IsHeading(string line)
        {
            var t = (line ?? "").Trim();
            if (t.Length == 0) return false;
            if (Regex.IsMatch(t, @"^by\s+\S", RegexOptions.IgnoreCase) && App.WordCount(t) <= 8) return true;
            return App.WordCount(t) <= 12 && !Regex.IsMatch(t, @"[.?!,;:\u201D""]$");
        }

        // Puts back a title or byline at the top, or a short sign-off at the end, if the editor dropped it.
        public static string RestoreEnds(string original, string edited)
        {
            var mine = Paragraphs(original);
            var theirs = Paragraphs(edited).ToList();
            bool Has(string p) => theirs.Any(x => string.Equals(Norm(x), Norm(p), StringComparison.OrdinalIgnoreCase));
            var top = new List<string>();
            for (int i = 0; i < Math.Min(3, mine.Length) && IsHeading(mine[i]); i++) if (!Has(mine[i])) top.Add(mine[i].Trim());
            var bottom = new List<string>();
            for (int i = mine.Length - 1; i >= Math.Max(top.Count, mine.Length - 3) && App.WordCount(mine[i]) <= 4; i--) if (!Has(mine[i])) bottom.Insert(0, mine[i].Trim());
            if (top.Count == 0 && bottom.Count == 0) return edited;
            return Tidy(string.Join("\n", top.Concat(theirs).Concat(bottom)));
        }

        static string Norm(string s) => Regex.Replace((s ?? "").Replace('\u2019', '\'').Replace('\u201C', '"').Replace('\u201D', '"'), @"\s+", " ").Trim();
    }

    // ------------------------------------------------------------------ names

    public static class Names
    {
        public static List<string> List()
        {
            var path = File.Exists(App.NamesPath) ? App.NamesPath : App.NamesDefaultPath;
            return App.Unix(App.ReadText(path)).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().ToList();
        }

        // Capitalized words and runs of them (with 's), skipping the first word of a sentence when it's common.
        static readonly Regex NameRx = new Regex(@"\b(?:(?:Dr|Mr|Mrs|Ms|St|Mt)\.[ \t])?[A-Z][A-Za-z\-]+(?:['\u2019]s)?(?:[ \t]+(?:of[ \t]+|the[ \t]+)?[A-Z][A-Za-z\-]+(?:['\u2019]s)?)*\b", RegexOptions.Compiled);
        static readonly HashSet<string> Common = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "I","I'm","I'd","I've","I'll","The","A","An","And","But","So","Then","When","We","He","She","It","They","My","Our","His","Her","Their","That","This","There","Well","Now","If","In","On","At","Of","To","For","With","After","Before","As","Or","Not","No","Yes","Good","Carry","Friends"
        };

        // Capitalized words that aren't people or places: months, days, holidays and the like.
        static readonly HashSet<string> NotNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "January","February","March","April","May","June","July","August","September","October","November","December",
            "Monday","Tuesday","Wednesday","Thursday","Friday","Saturday","Sunday",
            "Christmas","Xmas","Easter","Thanksgiving","Halloween","New","Year","Year's","Years","Eve","Day","Night","Morning","Independence",
            "Labor","Memorial","Veterans","Valentine's","Valentine","Mother's","Father's","Mother","Father","Mom","Dad","Mama","Daddy","Momma",
            "Grandma","Grandpa","Granny","Papa","God","God's","Lord","Lord's","Heaven","Bible","Scripture","Amen","Sir","Ma'am","Miss","Mister",
            "Spring","Summer","Fall","Autumn","Winter","American","Americans","Southern","Northern","English","Okay","OK","TV"
        };

        public static HashSet<string> Find(string text)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in Spacing.Paragraphs(text))
            {
                if (Spacing.IsHeading(line)) continue;   // titles, bylines and sign-offs aren't checked
                FindIn(line, set);
            }
            return set;
        }

        static void FindIn(string t, HashSet<string> set)
        {
            foreach (Match m in NameRx.Matches(t))
            {
                var words = Regex.Split(m.Value, @"\s+").ToList();
                while (words.Count > 0 && Common.Contains(words[0].Trim('\'', '\u2019'))) words.RemoveAt(0);
                var name = string.Join(" ", words).Trim();
                if (name.Length < 2) continue;
                // A single capitalized word at the start of a sentence is usually just the first word.
                var before = t.Substring(0, m.Index).TrimEnd(' ', '"', '\u201C', '(');
                bool sentenceStart = before.Length == 0 || before.EndsWith("\n") || ".!?:".IndexOf(before[before.Length - 1]) >= 0;
                if (sentenceStart && words.Count == 1 && name == m.Value && !name.Contains("'")) continue;
                if (words.Count > 4) continue;   // a long run of capitals is a headline, not a name
                if (words.All(w => NotNames.Contains(w.Trim('\'', '\u2019')) || NotNames.Contains(w.Replace('\u2019', '\'')))) continue;
                set.Add(name.Replace('\u2019', '\''));
            }
        }

        // Names in the writer's text that don't appear, exactly, in the edit.
        public static List<string> Changed(string mine, string edited)
        {
            var e = App.Unix(edited).Replace('\u2019', '\'');
            return Find(mine).Where(n => !Has(e, n)).OrderBy(n => n).ToList();
        }

        // The name as whole words, so "Ann" isn't found inside "Anne".
        static bool Has(string text, string name) =>
            Regex.IsMatch(text, @"(?<![A-Za-z])" + Regex.Escape(name) + @"(?![A-Za-z])");

        static int Count(string text, string word) =>
            Regex.Matches(App.Unix(text ?? "").Replace('\u2019', '\''), @"(?<![A-Za-z])" + Regex.Escape(word) + @"(?![A-Za-z])").Count;

        static HashSet<string> Words(string p) =>
            new HashSet<string>(Regex.Matches((p ?? "").ToLowerInvariant().Replace('\u2019', '\''), @"[a-z']{3,}").Cast<Match>().Select(m => m.Value));

        // The editor must not slip in the writer's own name, or a name he didn't write. Finds each edited paragraph
        // that has one of those more times than his matching paragraph, and puts his paragraph back as he wrote it.
        // Returns the text, the names it caught and how many of his paragraphs it put back.
        public static (string text, List<string> added, int restored) KeepOutAdded(string original, string edited, string writer)
        {
            var mine = Spacing.Paragraphs(original);
            var theirs = Spacing.Paragraphs(edited);
            var none = (edited, new List<string>(), 0);
            if (mine.Length == 0 || theirs.Length == 0) return none;

            var watch = new HashSet<string>(StringComparer.Ordinal);
            var shown = new Dictionary<string, string>(StringComparer.Ordinal);   // word -> the name to show him
            foreach (var w in Regex.Split((writer ?? "").Trim(), @"\s+"))
            {
                var t = w.Trim(',', '.', '"');
                if (t.Length >= 2 && char.IsUpper(t[0])) watch.Add(t);
            }
            var orig = App.Unix(original).Replace('\u2019', '\'');
            foreach (var n in Find(edited))
            {
                if (Closest(n, original).Length > 0) continue;   // a respelling (like a fix from his Names list), not a new name
                foreach (var w in n.Split(' '))
                {
                    var b = Regex.Replace(w, "'s$", "");
                    if (b.Length < 2 || !char.IsUpper(b[0]) || NotNames.Contains(b) || Common.Contains(b)) continue;
                    if (Regex.IsMatch(orig, @"(?<![A-Za-z])" + Regex.Escape(b) + @"(?![A-Za-z])", RegexOptions.IgnoreCase)) continue;
                    watch.Add(b);
                    if (!shown.ContainsKey(b)) shown[b] = Regex.Replace(n, "'s$", "");
                }
            }
            if (watch.Count == 0) return none;

            // Match each edited paragraph to the paragraph of his it came from (most shared words).
            var mineWords = mine.Select(Words).ToArray();
            var map = new int[theirs.Length];
            for (int i = 0; i < theirs.Length; i++)
            {
                if (Spacing.IsHeading(theirs[i]))
                {
                    // A title, byline or sign-off only counts as his if he wrote that same line.
                    var line = Regex.Replace(theirs[i], @"\s+", " ").Trim();
                    map[i] = Array.FindIndex(mine, m => string.Equals(Regex.Replace(m, @"\s+", " ").Trim(), line, StringComparison.OrdinalIgnoreCase));
                    continue;
                }
                var tw = Words(theirs[i]);
                int best = -1; double bestScore = 0;
                for (int j = 0; j < mine.Length; j++)
                {
                    if (tw.Count == 0) break;
                    double score = (double)tw.Count(x => mineWords[j].Contains(x)) / tw.Count;
                    if (score > bestScore) { bestScore = score; best = j; }
                }
                map[i] = bestScore >= 0.3 ? best : -1;
            }

            var output = new List<string>();
            var caught = new List<string>();
            var restored = new HashSet<int>();
            int dropped = 0;
            for (int i = 0; i < theirs.Length;)
            {
                int k = i;
                while (k + 1 < theirs.Length && map[k + 1] == map[i] && map[i] >= 0) k++;
                var group = theirs.Skip(i).Take(k - i + 1).ToList();
                var groupText = string.Join("\n", group);
                int j = map[i];
                var extra = watch.Where(w => Count(groupText, w) > (j >= 0 ? Count(mine[j], w) : 0)).ToList();
                if (extra.Count == 0) output.AddRange(group);
                else if (j >= 0 && !restored.Contains(j)) { output.Add(mine[j].Trim()); restored.Add(j); caught.AddRange(extra); }
                else if (j >= 0) caught.AddRange(extra);   // his paragraph is already back once
                else if (group.All(Spacing.IsHeading)) { caught.AddRange(extra); dropped++; }   // a short line he never wrote, like an added sign-off: leave it out
                else output.AddRange(group);
                i = k + 1;
            }
            if (caught.Count == 0) return none;
            return (Spacing.Tidy(string.Join("\n", output)), caught.Select(w => shown.TryGetValue(w, out var full) ? full : w).Distinct().OrderBy(x => x).ToList(), restored.Count + dropped);
        }

        public class Flag
        {
            public string Mine;     // how the writer spelled it
            public string Theirs;   // what the editor's version has instead ("" if nothing close)
        }

        static string Norm(string t) => Regex.Replace((t ?? "").ToLowerInvariant().Replace("\u2019", "").Replace("'", "").Replace(".", ""), @"\s+", " ").Trim();

        static int Distance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }

        static readonly Regex CapRun = new Regex(@"(?:(?:Dr|Mr|Mrs|Ms|St|Mt)\.[ \t])?[A-Z][A-Za-z\-]+(?:['\u2019]s)?(?:[ \t]+(?:of[ \t]+|the[ \t]+)?[A-Z][A-Za-z\-]+(?:['\u2019]s)?)*", RegexOptions.Compiled);

        // The closest capitalized words in the edit to a name the writer used, or "" if nothing is close.
        public static string Closest(string name, string edited)
        {
            var target = Norm(name); int want = name.Split(' ').Length;
            string best = ""; double bestScore = 0;
            foreach (Match m in CapRun.Matches(App.Unix(edited ?? "")))
            {
                var words = m.Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < words.Length; i++)
                    for (int len = 1; len <= Math.Min(4, words.Length - i); len++)
                    {
                        if (Math.Abs(len - want) > 1) continue;
                        var cand = string.Join(" ", words, i, len);
                        var c = Norm(cand);
                        if (c.Length == 0) continue;
                        double score = 1.0 - (double)Distance(target, c) / Math.Max(target.Length, c.Length);
                        if (c.StartsWith(target) || target.StartsWith(c)) score = Math.Max(score, 0.7);
                        if (score > bestScore) { bestScore = score; best = cand; }
                    }
            }
            return bestScore >= 0.6 ? best.Replace('\u2019', '\'') : "";
        }

        // What to show in the names box: names the writer used that the current text doesn't have exactly,
        // leaving out ones he said are fine and ones the editor changed to match his Names list.
        public static List<Flag> Check(Article a, string current)
        {
            var flags = new List<Flag>();
            var ok = new HashSet<string>(a.NamesOk ?? new List<string>(), StringComparer.Ordinal);
            var known = new HashSet<string>(List().Select(Norm2), StringComparer.Ordinal);
            IEnumerable<string> missing;
            if (!string.IsNullOrEmpty(a.NameSource)) missing = Changed(a.NameSource, current);
            else
            {
                var cur = App.Unix(current ?? "").Replace('\u2019', '\'');
                missing = (a.NameWarning ?? "").Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries).Where(n => !Has(cur, n));
            }
            foreach (var n in missing)
            {
                if (ok.Contains(n)) continue;
                var theirs = Closest(n, current);
                if (theirs.Length > 0 && known.Contains(Norm2(theirs)) && !known.Contains(Norm2(n))) continue;   // the editor fixed it to match the Names list
                flags.Add(new Flag { Mine = n, Theirs = theirs });
            }
            return flags;
        }

        static string Norm2(string t) => (t ?? "").Replace('\u2019', '\'').Trim();

        // Puts the writer's spelling back everywhere the editor's spelling is used.
        public static string UseMine(string text, string mine, string theirs)
        {
            if (string.IsNullOrEmpty(theirs)) return text;
            var rx = new Regex(@"(?<![A-Za-z'\u2019])" + Regex.Escape(theirs).Replace("'", "['\u2019]") + @"(?![A-Za-z])");
            return rx.Replace(text, mine);
        }

        // Adds a spelling to the writer's own Names list (starting from the default list if he has none yet).
        public static void AddToList(string name)
        {
            var names = List();
            if (names.Any(n => Norm2(n) == Norm2(name))) return;
            names.Add(name);
            Directory.CreateDirectory(App.SettingsDir);
            App.WriteTextAtomic(App.NamesPath, App.Windows(string.Join("\n", names) + "\n"));
        }
    }

    // ------------------------------------------------------------------ Gemini

    public class EditResult
    {
        public bool Ok; public string Message = ""; public bool Offline; public string Edited = ""; public string Note = ""; public string Limit = "";
        public bool FellBack; public string Model = ""; public List<string> NamesKeptOut = new List<string>();
        public static EditResult Fail(string msg, string limit = "", bool offline = false) => new EditResult { Message = msg, Limit = limit, Offline = offline };
    }

    public static class Gemini
    {
        internal const string Base = "https://generativelanguage.googleapis.com/v1beta/models";
        const string Marker = "NOTES FOR THE WRITER";

        public static string Instructions(Settings s)
        {
            var custom = s.InstructionsCustom ? App.ReadText(App.InstructionsPath).Trim() : "";
            return custom.Length > 0 ? custom : App.DefaultInstructions();
        }

        public static string BuildRequest(Settings s, string title, string text, string message = "")
        {
            var names = Names.List();
            var namesBlock = names.Count > 0 ? string.Join("\n", names.Select(n => "  " + n)) : "  (none listed yet)";
            var voice = App.ReadText(App.VoicePath).Trim();
            if (voice.Length == 0) voice = App.ReadText(App.VoiceDefaultPath).Trim();
            var ins = Instructions(s).Replace("{Names}", namesBlock).Replace("{VoiceGuide}", voice).Replace("{Title}", title).Replace("{Writer}", s.WriterName);
            ins = Regex.Replace(App.Unix(ins), @"\n{3,}", "\n\n");
            ins += "\n\nWho is talking: the article is in the writer's own first person (\"I\", \"me\", \"my\", \"we\"). Keep it that way. Never add the writer's name"
                + (s.WriterName != "the writer" ? " (" + s.WriterName + ")" : "")
                + " anywhere it isn't already in the article, never turn \"I\" into his name, and never write about him in the third person. Don't add any other name of a person or place that isn't already in the article either. The voice guide only describes how he writes; nothing from it goes into the article.";
            if (!string.IsNullOrWhiteSpace(message))
                ins += "\n\nThe writer's overall message for this article: \"" + message.Trim() + "\". Don't rewrite anything to make it fit. In your notes for the writer, add one line saying whether the article lands that message.";
            return ins + "\n\n----- ARTICLE -----\n\n" + App.Unix(Spacing.Tidy(text)).Trim();
        }

        internal static (int status, string body, string error) Post(string url, string key, string json)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST"; req.ContentType = "application/json; charset=utf-8"; req.Timeout = 600000; req.ReadWriteTimeout = 600000;
            req.Headers["x-goog-api-key"] = key;
            var bytes = Encoding.UTF8.GetBytes(json);
            try
            {
                using (var rs = req.GetRequestStream()) rs.Write(bytes, 0, bytes.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return ((int)resp.StatusCode, r.ReadToEnd(), "");
            }
            catch (WebException ex)
            {
                if (ex.Response is HttpWebResponse er)
                    using (var r = new StreamReader(er.GetResponseStream(), Encoding.UTF8)) return ((int)er.StatusCode, r.ReadToEnd(), ex.Message);
                return (0, "", ex.Message);
            }
        }

        // Builds the request body. Gemini 3 models get "thinking" turned on, so they work the edit through first.
        internal static string Payload(string model, string prompt, bool think, bool json = false, bool search = false)
        {
            var payload = new Dictionary<string, object>
            {
                ["contents"] = new object[] { new Dictionary<string, object> { ["role"] = "user", ["parts"] = new object[] { new Dictionary<string, object> { ["text"] = prompt } } } }
            };
            var gen = new Dictionary<string, object>();
            if (json) gen["responseMimeType"] = "application/json";
            if (think && (model ?? "").StartsWith("gemini-3")) gen["thinkingConfig"] = new Dictionary<string, object> { ["thinkingLevel"] = "medium" };
            if (gen.Count > 0) payload["generationConfig"] = gen;
            if (search) payload["tools"] = new object[] { new Dictionary<string, object> { ["google_search"] = new Dictionary<string, object>() } };
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(payload);
        }

        // One call to a model. If the model won't take the thinking setting, it asks once more without it.
        internal static (int status, string body, string error) Ask(Settings s, string model, string prompt, bool think, bool json = false, bool search = false)
        {
            var r = Post($"{Base}/{model}:generateContent", s.Key, Payload(model, prompt, think, json, search));
            if (r.status == 400 && think && model.StartsWith("gemini-3") && Regex.IsMatch(r.body ?? "", "thinking", RegexOptions.IgnoreCase))
            {
                App.Log($"{model} wouldn't take the thinking setting; asking without it.");
                r = Post($"{Base}/{model}:generateContent", s.Key, Payload(model, prompt, false, json, search));
            }
            return r;
        }

        // Worth trying the fallback model: the model is gone, used up, refused the request, or Google is overloaded.
        internal static bool TryFallback(int status, string body) =>
            status == 404 || status == 429 || status == 400 || status >= 500 || (body ?? "").Contains("RESOURCE_EXHAUSTED");

        public static EditResult Edit(Settings s, string title, string text, string message = "")
        {
            if (!s.IsSetUp) return EditResult.Fail("There's no Gemini key set up yet. Open Settings to add it." + s.HelpLine);
            var prompt = BuildRequest(s, title, text, message);
            var model = string.IsNullOrWhiteSpace(s.Model) ? Models.EditDefault : s.Model.Trim();
            var fallback = string.IsNullOrWhiteSpace(s.FallbackModel) ? Models.FallbackDefault : s.FallbackModel.Trim();
            var (status, body, error) = Ask(s, model, prompt, think: true);
            bool fellBack = false;
            if (status != 200 && status != 0 && model != fallback && TryFallback(status, body) && !(status == 400 && body.Contains("API_KEY")))
            {
                App.Log($"Polish It: {model} gave {status} {Truncate(body, 300)}; using {fallback} instead.");
                (status, body, error) = Ask(s, fallback, prompt, think: true);
                fellBack = true; model = fallback;
            }
            if (status != 200)
            {
                App.Log($"Gemini error {status}: {error} {Truncate(body, 600)}");
                if (status == 0) return EditResult.Fail("I couldn't reach Gemini. The internet may have dropped.", offline: true);
                if (status == 429 || body.Contains("RESOURCE_EXHAUSTED"))
                {
                    if (Regex.IsMatch(body, "PerDay|per day|daily", RegexOptions.IgnoreCase)) return EditResult.Fail("Google's free editing allowance for today is used up. It will try again tomorrow by itself.", "day");
                    return EditResult.Fail("Google's free plan asked to slow down. It will try again in a few minutes by itself.", "minute");
                }
                if (status == 401 || status == 403 || body.Contains("API_KEY")) return EditResult.Fail("Google didn't accept the editing key. Check it in Settings." + s.HelpLine);
                if (status == 404) return EditResult.Fail($"Google says the editing model ({model}) isn't available any more. Pick another one in Settings." + s.HelpLine);
                if (status >= 500) return EditResult.Fail("The editor is busy right now. It will try again in a few minutes by itself.", "minute");
                return EditResult.Fail($"Gemini couldn't edit this one ({status})." + s.HelpLine);
            }
            var result = Parse(body);
            if (!result.Ok) return result;
            result.Model = model; result.FellBack = fellBack;
            result.Edited = Spacing.RestoreEnds(text, result.Edited);
            // Puts his own wording back anywhere the editor slipped in his name, or a name he didn't write.
            var (kept, added, paras) = Names.KeepOutAdded(text, result.Edited, s.SenderName);
            if (paras > 0)
            {
                result.Edited = kept; result.NamesKeptOut = added;
                result.Note = result.Note.TrimEnd() + $"\n- The editor added {string.Join(", ", added)} where you hadn't written it, so I put back your own wording there ({(paras == 1 ? "1 spot" : paras + " spots")}).";
                App.Log($"Kept out added names ({string.Join(", ", added)}) in {paras} paragraph(s).");
            }
            if (fellBack) result.Note = result.Note.TrimEnd() + "\n- Your smarter editor wasn't available just now (its free allowance may be used up for today), so the quicker editor did this one.";
            App.Log($"Edited OK with {model}, {App.WordCount(text)} words.");
            return result;
        }

        public static EditResult Parse(string body)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            Dictionary<string, object> resp;
            try { resp = js.DeserializeObject(body) as Dictionary<string, object>; } catch { resp = null; }
            if (resp == null) return EditResult.Fail("Gemini's answer came back garbled. Please try again.");
            if (resp.TryGetValue("promptFeedback", out var pf) && pf is Dictionary<string, object> pfd && pfd.ContainsKey("blockReason"))
                return EditResult.Fail("The editor wouldn't edit this article. You can still publish it as you wrote it.");
            var sb = new StringBuilder(); string finish = "";
            if (resp.TryGetValue("candidates", out var cands) && cands is object[] ca && ca.Length > 0 && ca[0] is Dictionary<string, object> c0)
            {
                finish = c0.TryGetValue("finishReason", out var fr) ? fr?.ToString() ?? "" : "";
                if (c0.TryGetValue("content", out var co) && co is Dictionary<string, object> cod && cod.TryGetValue("parts", out var parts) && parts is object[] pa)
                    foreach (var p in pa.OfType<Dictionary<string, object>>())
                    {
                        if (p.TryGetValue("thought", out var th) && th is bool tb && tb) continue;
                        if (p.TryGetValue("text", out var t) && t != null) sb.Append(t);
                    }
            }
            if (finish == "MAX_TOKENS") return EditResult.Fail("This article was too long for the editor to finish in one go. Try splitting it into two articles.");
            if (sb.Length == 0) return EditResult.Fail(finish.Length > 0 && finish != "STOP" ? "The editor wouldn't edit this article. You can still publish it as you wrote it." : "Gemini sent back an empty answer. Please try again.");
            var (article, note) = Split(sb.ToString());
            if (article.Trim().Length == 0) return EditResult.Fail("Gemini sent back only notes, not the article. Please try again.");
            if (note.Length == 0) note = "The editor didn't leave a note this time. Click See my original to compare.";
            return new EditResult { Ok = true, Edited = Repair(article), Note = note };
        }

        internal static string Truncate(string s, int n) => s == null ? "" : (s.Length <= n ? s : s.Substring(0, n));

        public static (string article, string note) Split(string answer)
        {
            var lines = App.Unix(answer).Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                if (Regex.IsMatch(lines[i], @"^\W*" + Marker + @"\W*$", RegexOptions.IgnoreCase))
                {
                    var article = string.Join("\n", lines.Take(i));
                    var note = string.Join("\n", lines.Skip(i + 1)).Trim();
                    note = Regex.Replace(note, @"\*\*(.+?)\*\*", "$1");
                    note = Regex.Replace(note, @"(?m)^\s*\*\s+", "- ");
                    return (article, note);
                }
            }
            return (App.Unix(answer), "");
        }

        // Cleans up the model's answer and enforces one empty line between every paragraph.
        public static string Repair(string edited)
        {
            var t = App.Unix(edited).Trim();
            var fence = Regex.Match(t, @"^```[^\n]*\n([\s\S]*?)\n```$");
            if (fence.Success) t = fence.Groups[1].Value.Trim();
            t = Regex.Replace(t, @"^-{3,}\s*ARTICLE\s*-{3,}\s*", "");
            t = Regex.Replace(t, @"(?m)^#{1,6}\s+", "");
            t = Regex.Replace(t, @"\*\*(.+?)\*\*", "$1");
            return Spacing.Tidy(t);
        }
    }

    // ------------------------------------------------------------------ Word files

    public static class Docx
    {
        const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        public static string Read(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".txt") return App.ReadText(path);
            if (ext == ".doc") throw new IOException("This is an older Word file (.doc). Open it in Word, choose File > Save As, pick 'Word Document (*.docx)', then add the new file.");
            if (ext != ".docx") throw new IOException("I can only bring in Word documents (.docx) and text files (.txt).");
            var tmp = Path.Combine(Path.GetTempPath(), "coe_" + Guid.NewGuid().ToString("N") + ".docx");
            File.Copy(path, tmp);   // works even while the file is open in Word
            try
            {
                string xmlText;
                using (var zip = ZipFile.OpenRead(tmp))
                {
                    var entry = zip.GetEntry("word/document.xml") ?? throw new IOException("That file doesn't look like a Word document.");
                    using (var r = new StreamReader(entry.Open(), Encoding.UTF8)) xmlText = r.ReadToEnd();
                }
                var doc = new XmlDocument { PreserveWhitespace = true };
                doc.LoadXml(xmlText);
                var ns = new XmlNamespaceManager(doc.NameTable); ns.AddNamespace("w", W);
                var paras = new List<string>();
                foreach (XmlNode p in doc.SelectNodes("/w:document/w:body//w:p[not(ancestor::w:txbxContent)]", ns))
                {
                    var sb = new StringBuilder();
                    foreach (XmlNode n in p.SelectNodes(".//w:r[not(ancestor::w:txbxContent)]/*[self::w:t or self::w:tab or self::w:br or self::w:cr]", ns))
                        sb.Append(n.LocalName == "t" ? n.InnerText : n.LocalName == "tab" ? "\t" : " ");
                    paras.Add(sb.ToString());
                }
                return string.Join("\n", paras);
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        static string Esc(string s) => SecurityElement.Escape(Regex.Replace(s ?? "", @"[\x00-\x08\x0B\x0C\x0E-\x1F]", ""));

        static string Para(string text, bool bold = false, int halfPoints = 0)
        {
            if (string.IsNullOrEmpty(text)) return "<w:p/>";
            var rpr = (bold || halfPoints > 0) ? "<w:rPr>" + (bold ? "<w:b/>" : "") + (halfPoints > 0 ? $"<w:sz w:val=\"{halfPoints}\"/><w:szCs w:val=\"{halfPoints}\"/>" : "") + "</w:rPr>" : "";
            var sb = new StringBuilder("<w:p>");
            var pieces = text.Split('\t');
            for (int i = 0; i < pieces.Length; i++)
            {
                if (i > 0) sb.Append("<w:r><w:tab/></w:r>");
                if (pieces[i].Length > 0) sb.Append("<w:r>" + rpr + "<w:t xml:space=\"preserve\">" + Esc(pieces[i]) + "</w:t></w:r>");
            }
            return sb.Append("</w:p>").ToString();
        }

        // The headline in bold, then every paragraph with one empty line between them.
        public static void Write(string path, string title, string text)
        {
            var body = new StringBuilder();
            var paras = Spacing.Paragraphs(text).ToList();
            // If the article starts with its own title line, that's the headline. Otherwise use the article's title.
            bool ownHeadline = paras.Count > 1 && Spacing.IsHeading(paras[0]) && !Regex.IsMatch(paras[0].Trim(), @"^by\s", RegexOptions.IgnoreCase);
            bool startsWithTitle = paras.Count > 0 && paras[0].Trim().Equals((title ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
            if (!ownHeadline && !startsWithTitle && !string.IsNullOrWhiteSpace(title))
                body.Append(Para(title.Trim(), true, 28)).Append(Para(""));
            for (int i = 0; i < paras.Count; i++)
            {
                if (i > 0) body.Append(Para(""));
                body.Append(i == 0 && ownHeadline ? Para(paras[i].Trim(), true, 28) : Para(paras[i]));
            }
            var document = $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"{W}\"><w:body>{body}<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>";
            var parts = new Dictionary<string, string>
            {
                ["[Content_Types].xml"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/><Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/></Types>",
                ["_rels/.rels"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>",
                ["word/_rels/document.xml.rels"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>",
                ["word/styles.xml"] = $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:styles xmlns:w=\"{W}\"><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Times New Roman\" w:hAnsi=\"Times New Roman\" w:cs=\"Times New Roman\" w:eastAsia=\"Times New Roman\"/><w:sz w:val=\"24\"/><w:szCs w:val=\"24\"/><w:lang w:val=\"en-US\"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after=\"0\" w:line=\"276\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults><w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/></w:style></w:styles>",
                ["word/document.xml"] = document
            };
            if (File.Exists(path)) File.Delete(path);
            using (var fs = File.Open(path, FileMode.CreateNew))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                foreach (var kv in parts)
                    using (var w = new StreamWriter(zip.CreateEntry(kv.Key).Open(), new UTF8Encoding(false))) w.Write(kv.Value);
        }
    }

    // ------------------------------------------------------------------ publishing (email for now)

    public static class Mail
    {
        // Sends one email from the writer's account (SMTP with STARTTLS). Throws with a plain reason.
        // .NET's mail client only speaks STARTTLS, so port 465 is changed to 587.
        public static void Send(Settings s, string to, string subject, string body, string file)
        {
            int port = s.SmtpPort == 465 || s.SmtpPort <= 0 ? 587 : s.SmtpPort;
            var user = string.IsNullOrWhiteSpace(s.SmtpUser) ? s.SmtpFrom : s.SmtpUser;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var msg = new MailMessage())
                using (var client = new SmtpClient(s.SmtpHost, port) { EnableSsl = true, Timeout = 60000, DeliveryMethod = SmtpDeliveryMethod.Network, UseDefaultCredentials = false })
                {
                    client.Credentials = new NetworkCredential(user, App.Unprotect(s.SmtpPassword).Replace(" ", ""));
                    msg.From = new MailAddress(s.SmtpFrom, s.SenderName);
                    msg.To.Add(to);
                    if (s.SmtpBccMe && !string.Equals(to, s.SmtpFrom, StringComparison.OrdinalIgnoreCase)) msg.Bcc.Add(s.SmtpFrom);
                    msg.Subject = subject; msg.Body = body;
                    if (!string.IsNullOrEmpty(file)) msg.Attachments.Add(new Attachment(file));
                    client.Send(msg);
                    foreach (var at in msg.Attachments) at.Dispose();
                }
            }
            catch (Exception ex)
            {
                var chain = new List<string>();
                for (var e = ex; e != null; e = e.InnerException) chain.Add(e.GetType().Name + ": " + e.Message);
                var all = string.Join(" | ", chain);
                App.Log($"SMTP error on {s.SmtpHost}:{port} as {user}: {all}");
                throw new InvalidOperationException(Explain(s, port, all) + "\r\n\r\nDetails: " + Short(chain[chain.Count - 1]));
            }
        }

        static string Short(string t) => t.Length > 160 ? t.Substring(0, 160) + "..." : t;

        static string Explain(Settings s, int port, string all)
        {
            bool gmail = (s.SmtpHost ?? "").IndexOf("gmail", StringComparison.OrdinalIgnoreCase) >= 0;
            if (all.Contains("5.7.8") || all.Contains("535") || all.IndexOf("Username and Password not accepted", StringComparison.OrdinalIgnoreCase) >= 0 || all.Contains("5.7.0") || all.Contains("5.7.9"))
                return gmail ? "Gmail didn't accept the email address and password. Gmail needs a 16-letter app password (made at myaccount.google.com/apppasswords), not the regular password, and the address has to be a Gmail or Google Workspace account."
                             : "The mail server didn't accept the email address and password.";
            if (all.Contains("AuthenticationException") || all.IndexOf("SSL", StringComparison.Ordinal) >= 0 || all.IndexOf("TLS", StringComparison.Ordinal) >= 0 || all.IndexOf("certificate", StringComparison.OrdinalIgnoreCase) >= 0)
                return $"The encrypted connection to {s.SmtpHost} failed. Antivirus email scanning (McAfee does this) is the usual cause.";
            if (all.IndexOf("5.7.", StringComparison.Ordinal) >= 0 || all.IndexOf("auth", StringComparison.OrdinalIgnoreCase) >= 0)
                return "The mail server wouldn't let this account send. Check the email address and password in Settings.";
            if (all.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 || all.Contains("SocketException"))
                return $"I couldn't reach {s.SmtpHost} on port {port}. The internet may be down, or something on this laptop (antivirus or a firewall) is blocking email.";
            if (all.IndexOf("connectionclosed", StringComparison.OrdinalIgnoreCase) >= 0 || all.IndexOf("closed", StringComparison.OrdinalIgnoreCase) >= 0 || all.IndexOf("forcibly", StringComparison.OrdinalIgnoreCase) >= 0 || all.IndexOf("authentication failed", StringComparison.OrdinalIgnoreCase) >= 0)
                return $"The connection to {s.SmtpHost} was cut off before the email went. That's usually antivirus email scanning (McAfee does this) or a security setting on the network, not your password.";
            if (all.IndexOf("remote name could not be resolved", StringComparison.OrdinalIgnoreCase) >= 0 || all.IndexOf("No such host", StringComparison.OrdinalIgnoreCase) >= 0)
                return $"There's no mail server called {s.SmtpHost}. Check the server name in Settings.";
            return "The email didn't go through.";
        }
    }

    public class PublishResult { public bool Done; public string Message = ""; public string File = ""; }

    public static class Publisher
    {
        static string Expand(string template, Settings s, string title)
        {
            template = App.Unix(template ?? "");
            if (string.IsNullOrWhiteSpace(s.PublisherName))
                template = System.Text.RegularExpressions.Regex.Replace(template.Replace(" {PublisherName}", ""), @"(?m)^\{PublisherName\},?[ \t]*\n", "");
            template = string.IsNullOrWhiteSpace(s.Paper) ? template.Replace(" in {Paper}", "").Replace("{Paper}", "") : template.Replace("{Paper}", s.Paper.Trim());
            return template.Replace("{PublisherName}", s.PublisherName ?? "").Replace("{SenderName}", s.SenderName ?? "").Replace("{Title}", title);
        }

        // A copy of the Word file named just for the title, in a small folder on this laptop.
        static string CleanCopy(string file, string title)
        {
            try
            {
                var outbox = Path.Combine(App.SettingsDir, "Outbox");
                Directory.CreateDirectory(outbox);
                foreach (var old in Directory.GetFiles(outbox)) { try { File.Delete(old); } catch { } }
                var copy = Path.Combine(outbox, App.SafeFileName(title) + ".docx");
                File.Copy(file, copy, true);
                return copy;
            }
            catch (Exception ex) { App.Log("Couldn't make the plain-named copy: " + ex.Message); return file; }
        }

        // The Publish button calls this. Today publishing means emailing a Word file to the publisher.
        // A fuller publishing process can replace this one method later (PublishMethod in settings).
        public static PublishResult Publish(Article a, Settings s, Func<string, string, string, string, (bool send, string subject, string body)> review)
        {
            if (s.PublishMethod != "email") throw new InvalidOperationException($"Publishing method '{s.PublishMethod}' isn't set up yet.");
            if (string.IsNullOrWhiteSpace(s.PublisherEmail)) throw new InvalidOperationException("There's no publisher email address yet. Add it in Settings.");
            Directory.CreateDirectory(Store.SentDir);
            var file = App.UniquePath(Store.SentDir, App.SafeFileName(a.Title), ".docx");
            Docx.Write(file, a.Title, a.PublishText);
            // Sent copies keeps every try, so a second try is saved as "Title (2).docx". The publisher always
            // gets a copy with the plain title as its name.
            var attach = CleanCopy(file, a.Title);
            var subject = Expand(s.EmailSubject, s, a.Title);
            var body = App.Windows(Expand(s.EmailBody, s, a.Title));
            var to = s.PublisherEmail.Trim();
            switch (s.EmailMode)
            {
                case "outlook":
                    {
                        var t = Type.GetTypeFromProgID("Outlook.Application") ?? throw new InvalidOperationException("Outlook isn't on this laptop. Pick another way to send email in Settings.");
                        dynamic outlook = Activator.CreateInstance(t);
                        dynamic mail = outlook.CreateItem(0);
                        mail.To = to; mail.Subject = subject; mail.Body = body;
                        mail.Attachments.Add(attach);
                        mail.Display(false);
                        return new PublishResult { Done = true, File = file, Message = "Your email is open in Outlook with the article attached. Look it over and press Send." };
                    }
                case "smtp":
                    {
                        if (s.ReviewEmail && review != null)
                        {
                            var r = review(to, subject, body, Path.GetFileName(attach));
                            if (!r.send) { try { File.Delete(file); } catch { } return new PublishResult { Done = false, Message = "The email was not sent." }; }
                            subject = r.subject; body = r.body;
                        }
                        try { Mail.Send(s, to, subject, body, attach); }
                        catch (InvalidOperationException ex) { throw new InvalidOperationException(ex.Message + "\r\n\r\nTo see exactly where it goes wrong, open Settings and click Check email.\r\n\r\nYour Word file is saved in Sent copies, so nothing is lost." + s.HelpLine); }
                        App.Log("Emailed " + a.Title + " to " + to);
                        return new PublishResult { Done = true, File = file, Message = "Sent to " + to + "." };
                    }
                default:
                    {
                        var mailto = "mailto:" + to + "?subject=" + Uri.EscapeDataString(subject) + "&body=" + Uri.EscapeDataString(body);
                        Process.Start(new ProcessStartInfo(mailto) { UseShellExecute = true });
                        Process.Start("explorer.exe", "/select,\"" + attach + "\"");
                        return new PublishResult { Done = true, File = file, Message = $"A new email to your publisher is open. Drag the highlighted file '{Path.GetFileName(attach)}' into the email, then press Send." };
                    }
            }
        }
    }

    // ------------------------------------------------------------------ the background editor

    public static class Worker
    {
        // Sends every article that's waiting to the editor, oldest first. Safe to call from the app or at sign-in.
        // Returns true if it did anything.
        public static bool RunOnce(Settings s)
        {
            var m = App.TryLock("CarryOnEditorWorker", 0);
            if (m == null) return false;
            bool any = false;
            try
            {
                if (!s.IsSetUp) return false;
                var next = App.ParseTime(s.NextEditTry);
                if (next.HasValue && next.Value > DateTimeOffset.Now) return false;
                var queued = Store.All().Where(a => a.Status == "Queued").OrderBy(a => a.QueuedAt, StringComparer.Ordinal).ToList();
                if (queued.Count == 0 || !App.Online()) return false;
                for (int i = 0; i < queued.Count; i++)
                {
                    if (i > 0) Thread.Sleep(8000);   // stay inside Google's free per-minute limit
                    var a = queued[i];
                    var sent = a.Text;
                    var r = Gemini.Edit(s, a.Title, sent, a.Message);
                    if (r.Ok)
                    {
                        var changedNames = Names.Changed(sent, r.Edited);
                        Store.Update(a.Id, x =>
                        {
                            if (x.Status != "Queued" || x.Text != sent) return;   // the writer took it back or changed it meanwhile
                            x.Status = "Edited"; x.EditedText = r.Edited; x.EditSummary = r.Note; x.EditedAt = App.NowText(); x.LastError = ""; x.Rounds++;
                            x.NameWarning = changedNames.Count > 0 ? string.Join(", ", changedNames) : "";
                            x.NameSource = sent;
                        });
                        any = true;
                        continue;
                    }
                    if (r.Offline) break;
                    if (r.Limit == "day") { s.NextEditTry = NextPacificMidnight().ToString("o"); s.Save(); break; }
                    if (r.Limit == "minute") { s.NextEditTry = DateTimeOffset.Now.AddMinutes(3).ToString("o"); s.Save(); break; }
                    Store.Update(a.Id, x => { if (x.Status == "Queued") { x.Status = "Problem"; x.LastError = r.Message; } });
                    any = true;
                }
            }
            catch (Exception ex) { App.Log("Worker: " + ex); }
            finally { App.Unlock(m); }
            return any;
        }

        static DateTimeOffset NextPacificMidnight()
        {
            try
            {
                var tz = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
                var nowPt = TimeZoneInfo.ConvertTime(DateTimeOffset.Now, tz);
                var mid = new DateTime(nowPt.Year, nowPt.Month, nowPt.Day).AddDays(1).AddMinutes(10);
                return new DateTimeOffset(mid, tz.GetUtcOffset(mid));
            }
            catch { return DateTimeOffset.Now.AddHours(12); }
        }
    }

    // ------------------------------------------------------------------ updates from GitHub

    public static class Updater
    {
        // Checks the repository's latest release. If it's newer, downloads the setup program and its
        // checksum list and keeps it ready only when the SHA-256 matches. Installs nothing by itself.
        public static void Check(Settings s, bool force = false)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(s.UpdateRepo)) return;
                var last = App.ParseTime(s.LastUpdateCheck);
                if (!force && last.HasValue && last.Value.AddHours(Math.Max(1, s.UpdateEveryHours)) > DateTimeOffset.Now) return;
                if (!App.Reachable("api.github.com")) return;
                s.LastUpdateCheck = App.NowText(); s.Save();
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string json;
                using (var wc = new WebClient()) { wc.Headers["User-Agent"] = "CarryOnEditor-Updater"; wc.Headers["Accept"] = "application/vnd.github+json"; json = wc.DownloadString($"https://api.github.com/repos/{s.UpdateRepo}/releases/latest"); }
                var rel = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                var tag = (rel?["tag_name"]?.ToString() ?? "").TrimStart('v', 'V');
                if (!Version.TryParse(tag, out var v) || v <= App.Version) return;
                string exeUrl = null, sumsUrl = null;
                foreach (var asset in ((object[])rel["assets"]).OfType<Dictionary<string, object>>())
                {
                    var name = asset["name"]?.ToString();
                    if (name == "CarryOnEditorSetup.exe") exeUrl = asset["browser_download_url"]?.ToString();
                    if (name == "SHA256SUMS.txt") sumsUrl = asset["browser_download_url"]?.ToString();
                }
                if (exeUrl == null || sumsUrl == null || !exeUrl.StartsWith("https://github.com/") || !sumsUrl.StartsWith("https://github.com/")) { App.Log("Update " + tag + " has no setup program or checksum list."); return; }
                Directory.CreateDirectory(App.UpdateDir);
                var exe = Path.Combine(App.UpdateDir, "CarryOnEditorSetup-" + tag + ".exe");
                string sums;
                using (var wc = new WebClient()) { wc.Headers["User-Agent"] = "CarryOnEditor-Updater"; sums = wc.DownloadString(sumsUrl); wc.Headers["User-Agent"] = "CarryOnEditor-Updater"; wc.DownloadFile(exeUrl, exe + ".part"); }
                var want = Regex.Match(sums, @"([0-9a-fA-F]{64})\s+\*?CarryOnEditorSetup\.exe").Groups[1].Value.ToLowerInvariant();
                string have;
                using (var sha = SHA256.Create()) using (var f = File.OpenRead(exe + ".part")) have = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                if (want.Length != 64 || want != have) { App.Log("Update " + tag + " didn't match its checksum. Not used."); File.Delete(exe + ".part"); return; }
                if (File.Exists(exe)) File.Delete(exe);
                File.Move(exe + ".part", exe);
                s.PendingUpdate = exe; s.PendingUpdateVersion = tag; s.Save();
                App.Log("Update " + tag + " downloaded and checked.");
            }
            catch (Exception ex) { App.Log("Update check: " + ex.Message); }
        }

        // Runs a downloaded, checked setup program quietly. Called when the app closes, or at sign-in when it isn't open.
        public static bool InstallPending(Settings s, bool reopen = false)
        {
            if (string.IsNullOrEmpty(s.PendingUpdate) || !File.Exists(s.PendingUpdate)) return false;
            if (!Version.TryParse(s.PendingUpdateVersion, out var v) || v <= App.Version) { s.PendingUpdate = ""; s.Save(); return false; }
            var exe = s.PendingUpdate;
            s.PendingUpdate = ""; s.Save();
            App.Log("Installing update " + s.PendingUpdateVersion);
            Process.Start(new ProcessStartInfo(exe, reopen ? "/S /reopen" : "/S") { UseShellExecute = true });
            return true;
        }
    }
}
