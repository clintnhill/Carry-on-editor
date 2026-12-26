// Carry-on Editor: which Gemini models his key can use, and a rough guide to how smart, fast and costly each one is.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CarryOnEditor
{
    public static class Models
    {
        public const string EditDefault = "gemini-3.8-flash";      // Polish It
        public const string IdeasDefault = "gemini-3.8-flash";     // questions, titles, outline, rough draft
        public const string FallbackDefault = "gemini-3.5-flash-lite";   // used when the smarter one is used up or unavailable
        public const string AsOf = "December 2026";

        public class Info
        {
            public string Id = "";
            public int Smarts;      // 1 Basic .. 5 Smartest, 0 unknown
            public int Cost;        // 1 ($) cheapest .. 5 ($$$$$), 0 unknown
            public string Speed = "";
            public bool? Free;      // has a free plan (works on a free key)
            public string Name => Pretty(Id);
            public override string ToString() => Label(this);
        }

        // Rough ranks from Google's model tiers (Flash-Lite below Flash below Pro, newer above older) and its
        // price list as read in December 2026. Paid prices per 1M words-ish (tokens) in/out are in the comments.
        static readonly Info[] Known =
        {
            new Info { Id = "gemini-4-carbon",        Smarts = 5, Cost = 5, Speed = "slower",  Free = false },  // $4.00 / $20.00
            new Info { Id = "gemini-4-neon",          Smarts = 5, Cost = 5, Speed = "fast",    Free = false },  // $3.00 / $15.00
            new Info { Id = "gemini-3.1-pro-preview", Smarts = 4, Cost = 5, Speed = "slower",  Free = false },  // $2.00 / $12.00
            new Info { Id = "gemini-4-hydrogen",      Smarts = 4, Cost = 4, Speed = "fast",    Free = true  },  // $1.50 / $7.50
            new Info { Id = "gemini-helium",          Smarts = 4, Cost = 4, Speed = "fast",    Free = true  },  // $1.50 / $7.50
            new Info { Id = "gemini-3.8-flash",       Smarts = 4, Cost = 3, Speed = "fast",    Free = true  },  // $0.75 / $3.75 (double from 2027)
            new Info { Id = "gemini-3.6-flash",       Smarts = 3, Cost = 3, Speed = "fast",    Free = true  },  // $0.75 / $3.75 (double from 2027)
            new Info { Id = "gemini-3-flash-preview", Smarts = 3, Cost = 3, Speed = "fast",    Free = true  },  // $0.50 / $3.00
            new Info { Id = "gemini-3.5-flash-lite",  Smarts = 2, Cost = 2, Speed = "fastest", Free = true  },  // $0.30 / $2.50
            new Info { Id = "gemini-3.1-flash-lite",  Smarts = 2, Cost = 2, Speed = "fastest", Free = true  },  // $0.25 / $1.50
            new Info { Id = "gemini-2.5-flash-lite",  Smarts = 1, Cost = 1, Speed = "fastest", Free = true  },  // $0.10 / $0.40
        };

        static readonly string[] SmartsWords = { "", "Basic", "Good", "Smart", "Smarter", "Smartest" };

        public static Info Describe(string id)
        {
            id = (id ?? "").Trim();
            var k = Known.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            return k ?? new Info { Id = id };
        }

        public static string Label(Info i)
        {
            if (i.Smarts == 0) return i.Name + ": smarts and cost unknown";
            var free = i.Free == true ? "free plan" : i.Free == false ? "no free plan" : "free plan unknown";
            return $"{i.Name}: {SmartsWords[i.Smarts]}, {i.Speed}, costs {new string('$', i.Cost)}, {free}";
        }

        // "gemini-3.8-flash" -> "Gemini 3.8 Flash"
        public static string Pretty(string id)
        {
            var parts = (id ?? "").Split('-').Where(p => p.Length > 0).Select(p => char.IsLetter(p[0]) ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(p) : p);
            return string.Join(" ", parts);
        }

        // Smartest first, then cheapest, then the ones we know nothing about.
        public static List<Info> Choices(IEnumerable<string> ids, params string[] alwaysInclude)
        {
            var all = (ids ?? Enumerable.Empty<string>()).Concat(alwaysInclude.Where(x => !string.IsNullOrWhiteSpace(x)))
                .Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Select(Describe).ToList();
            return all.OrderBy(m => m.Smarts == 0 ? 1 : 0).ThenByDescending(m => m.Smarts).ThenBy(m => m.Cost).ThenBy(m => m.Id).ToList();
        }

        public static IEnumerable<string> BuiltIn => Known.Select(m => m.Id);

        static readonly Regex NotForWriting = new Regex(@"tts|image|embedding|live|audio|transcribe|translate|robotics|computer-use|customtools|aqa|vision", RegexOptions.IgnoreCase);

        // Asks Google which models this key can use for writing. Returns null (and why) if it couldn't ask.
        public static List<string> Fetch(string key, out string problem)
        {
            problem = "";
            if (string.IsNullOrWhiteSpace(key)) { problem = "There's no Gemini key yet."; return null; }
            var found = new List<string>();
            string page = "";
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                for (int n = 0; n < 10; n++)
                {
                    var req = (HttpWebRequest)WebRequest.Create(Gemini.Base + "?pageSize=1000" + (page.Length > 0 ? "&pageToken=" + Uri.EscapeDataString(page) : ""));
                    req.Headers["x-goog-api-key"] = key.Trim(); req.Timeout = 20000; req.ReadWriteTimeout = 20000;
                    string body;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) body = r.ReadToEnd();
                    found.AddRange(Parse(js, body, out page));
                    if (string.IsNullOrEmpty(page)) break;
                }
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse er)
            {
                problem = (int)er.StatusCode == 400 || (int)er.StatusCode == 401 || (int)er.StatusCode == 403 ? "Google didn't accept the key." : $"Google couldn't list the models ({(int)er.StatusCode}).";
                return null;
            }
            catch (Exception ex) { problem = "I couldn't reach Google. Are you online? (" + ex.Message + ")"; return null; }
            return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static List<string> Parse(JavaScriptSerializer js, string body, out string nextPage)
        {
            nextPage = "";
            var list = new List<string>();
            if (!(js.DeserializeObject(body) is Dictionary<string, object> d)) return list;
            if (d.TryGetValue("nextPageToken", out var t) && t != null) nextPage = t.ToString();
            if (!(d.TryGetValue("models", out var ms) && ms is object[] arr)) return list;
            foreach (var m in arr.OfType<Dictionary<string, object>>())
            {
                var name = m.TryGetValue("name", out var nv) ? nv?.ToString() ?? "" : "";
                if (name.StartsWith("models/")) name = name.Substring(7);
                if (!name.StartsWith("gemini", StringComparison.OrdinalIgnoreCase) || NotForWriting.IsMatch(name)) continue;
                var methods = m.TryGetValue("supportedGenerationMethods", out var sv) && sv is object[] sa ? sa.Select(x => x?.ToString()) : Enumerable.Empty<string>();
                if (!methods.Contains("generateContent")) continue;
                list.Add(name);
            }
            return list;
        }
    }
}
