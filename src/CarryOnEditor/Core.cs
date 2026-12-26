// Carry-on Editor: settings, the article store, logging and small helpers.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace CarryOnEditor
{
    public static class App
    {
        public const string Name = "Carry-on Editor";
        public static readonly string ProgramDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
        // Settings, the editor instructions, the voice guide and the names list live here.
        public static readonly string SettingsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CarryOnEditor");
        public static readonly string OldProgramDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChatGPTEditor");
        public static string SettingsPath => Path.Combine(SettingsDir, "settings.json");
        public static string LogPath => Path.Combine(SettingsDir, "log.txt");
        public static string InstructionsPath => Path.Combine(SettingsDir, "instructions.txt");
        public static string VoicePath => Path.Combine(SettingsDir, "voice.txt");
        public static string VoiceDefaultPath => Path.Combine(ProgramDir, "voice.default.txt");
        public static string NamesPath => Path.Combine(SettingsDir, "names.txt");
        public static string NamesDefaultPath => Path.Combine(ProgramDir, "names.default.txt");
        public static string UpdateDir => Path.Combine(SettingsDir, "update");
        public const string DriveDocuments = @"G:\My Drive\Documents";
        public static Version Version => typeof(App).Assembly.GetName().Version;
        public static string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Build}";

        static readonly object logLock = new object();
        public static void Log(string message)
        {
            try
            {
                lock (logLock)
                {
                    Directory.CreateDirectory(SettingsDir);
                    if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 1_000_000) File.Delete(LogPath);
                    File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }

        public static string NowText() => DateTimeOffset.Now.ToString("o");

        public static DateTimeOffset? ParseTime(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            if (DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t)) return t;
            return null;
        }

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(bytes);
        }

        public static string Unprotect(string cipher)
        {
            if (string.IsNullOrEmpty(cipher)) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(cipher), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }

        // Reads a secret saved by the earlier PowerShell version (ConvertFrom-SecureString: hex DPAPI, UTF-16 text).
        public static string UnprotectPowerShell(string hex)
        {
            try
            {
                if (string.IsNullOrEmpty(hex) || hex.Length % 2 != 0) return "";
                var bytes = new byte[hex.Length / 2];
                for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                return Encoding.Unicode.GetString(ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser));
            }
            catch { return ""; }
        }

        public static bool Reachable(string host, int port = 443, int timeoutMs = 4000)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    var r = c.BeginConnect(host, port, null, null);
                    bool ok = r.AsyncWaitHandle.WaitOne(timeoutMs) && c.Connected;
                    try { c.EndConnect(r); } catch { ok = false; }
                    return ok;
                }
            }
            catch { return false; }
        }

        // Checks the internet (up to 4 seconds). Never call this on the window's thread; use SeemsOnline there.
        public static bool Online() { var on = Reachable("generativelanguage.googleapis.com"); lastOnline = on; return on; }
        static volatile bool lastOnline = true;
        public static bool SeemsOnline => lastOnline;

        public static int WordCount(string text) => string.IsNullOrWhiteSpace(text) ? 0 : Regex.Split(text.Trim(), @"\s+").Length;

        public static string Unix(string text) => (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
        public static string Windows(string text) => Unix(text).Replace("\n", "\r\n");

        public static string SafeFileName(string name)
        {
            var clean = Regex.Replace(name ?? "", "[\\\\/:*?\"<>|\\x00-\\x1F]", " ").Trim().TrimEnd('.');
            clean = Regex.Replace(clean, @"\s{2,}", " ");
            if (clean.Length == 0) clean = "Article";
            if (clean.Length > 80) clean = clean.Substring(0, 80).Trim();
            return clean;
        }

        public static string UniquePath(string folder, string baseName, string ext)
        {
            var p = Path.Combine(folder, baseName + ext);
            for (int n = 2; File.Exists(p); n++) p = Path.Combine(folder, $"{baseName} ({n}){ext}");
            return p;
        }

        public static void WriteTextAtomic(string path, string text)
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); }
                catch { File.Copy(tmp, path, true); try { File.Delete(tmp); } catch { } }
            }
            else File.Move(tmp, path);
        }

        public static string ReadText(string path) => File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";

        public static string DefaultInstructions()
        {
            using (var s = typeof(App).Assembly.GetManifestResourceStream("instructions.txt"))
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd().Trim();
        }

        public static Mutex TryLock(string name, int timeoutMs)
        {
            var m = new Mutex(false, @"Local\" + name);
            try { if (m.WaitOne(timeoutMs)) return m; }
            catch (AbandonedMutexException) { return m; }
            m.Dispose();
            return null;
        }

        public static void Unlock(Mutex m) { if (m == null) return; try { m.ReleaseMutex(); } catch { } m.Dispose(); }
    }

    // ------------------------------------------------------------------ settings

    public class Settings
    {
        public string Model { get; set; } = Models.EditDefault;          // Polish It
        public string PlannerModel { get; set; } = Models.IdeasDefault;  // the model for ideas (questions, titles, outline, rough draft)
        public string FallbackModel { get; set; } = Models.FallbackDefault;  // used when the one above is used up for the day or unavailable
        public List<string> AvailableModels { get; set; } = new List<string>();  // what Google said his key can use, last time it was asked
        public int ModelsVersion { get; set; } = 0;
        public string GeminiKey { get; set; } = "";          // DPAPI, this Windows user only
        public string SenderName { get; set; } = "";
        public string PublisherName { get; set; } = "";
        public string PublisherEmail { get; set; } = "";
        public string EmailMode { get; set; } = "manual";    // outlook | smtp | manual
        public string EmailSubject { get; set; } = "New article: {Title}";
        public const string OldEmailBody = "Hi {PublisherName},\n\nAttached is my new article, \"{Title}\".\n\nThanks,\n{SenderName}";
        public const string DefaultEmailBody = "{PublisherName},\nConsider this a finished article for publication in {Paper}.\n\nThanks,\n{SenderName}";
        public string EmailBody { get; set; } = DefaultEmailBody;
        public string Paper { get; set; } = "";                // the newspaper's name as it reads in the email
        public string SmtpFrom { get; set; } = "";
        public string SmtpHost { get; set; } = "";
        public int SmtpPort { get; set; } = 587;
        public string SmtpUser { get; set; } = "";
        public string SmtpPassword { get; set; } = "";       // DPAPI
        public bool SmtpBccMe { get; set; } = true;
        public bool ReviewEmail { get; set; } = false;
        public string HelpContact { get; set; } = "";
        public string DataFolder { get; set; } = "";         // the folder that holds Articles, Sent copies and Deleted
        public bool ShowChangeNote { get; set; } = true;
        public string LastTab { get; set; } = "articles";
        public bool InstructionsCustom { get; set; } = false;
        public string PublishMethod { get; set; } = "email";
        public string UpdateRepo { get; set; } = "clintnhill/Carry-on-editor";
        public int UpdateEveryHours { get; set; } = 6;
        public string LastUpdateCheck { get; set; } = "";
        public string PendingUpdate { get; set; } = "";      // path of a downloaded, checked setup program
        public string PendingUpdateVersion { get; set; } = "";
        public string NextEditTry { get; set; } = "";
        public bool MovedFromOldVersion { get; set; } = false;
        public bool ArticlesBroughtOver { get; set; } = false;
        public bool SetupDone { get; set; } = false;
        public bool FolderNoticeShown { get; set; } = false;

        static readonly object fileLock = new object();

        public static Settings Load()
        {
            lock (fileLock)
            {
                Settings s = null;
                try { if (File.Exists(App.SettingsPath)) s = new JavaScriptSerializer().Deserialize<Settings>(App.ReadText(App.SettingsPath)); }
                catch (Exception ex) { App.Log("settings.json unreadable: " + ex.Message); }
                if (s == null) { s = new Settings(); s.ImportOldVersion(); s.Save(); }
                if (App.Unix(s.EmailBody).Trim() == App.Unix(OldEmailBody).Trim()) { s.EmailBody = DefaultEmailBody; s.Save(); }
                // 3.5: Polish It moves to the smarter model, with the old one as the fallback.
                if (s.ModelsVersion < 1)
                {
                    if (string.IsNullOrWhiteSpace(s.Model) || s.Model.Trim() == "gemini-3.5-flash-lite") s.Model = Models.EditDefault;
                    if (string.IsNullOrWhiteSpace(s.FallbackModel)) s.FallbackModel = Models.FallbackDefault;
                    if (s.AvailableModels == null) s.AvailableModels = new List<string>();
                    s.ModelsVersion = 1; s.Save();
                }
                return s;
            }
        }

        public void Save()
        {
            lock (fileLock)
            {
                Directory.CreateDirectory(App.SettingsDir);
                App.WriteTextAtomic(App.SettingsPath, new JavaScriptSerializer().Serialize(this));
            }
        }

        public string Key => App.Unprotect(GeminiKey);
        public bool IsSetUp => !string.IsNullOrEmpty(GeminiKey);
        public string WriterName => string.IsNullOrWhiteSpace(SenderName) ? "the writer" : SenderName.Trim();
        public string FirstName => string.IsNullOrWhiteSpace(SenderName) ? "" : SenderName.Trim().Split(' ')[0];
        public string HelpLine => string.IsNullOrWhiteSpace(HelpContact) ? "" : $" If this keeps happening, call {HelpContact}.";

        // Brings settings over from the PowerShell version (config.json), if it was on this laptop.
        void ImportOldVersion()
        {
            foreach (var dir in new[] { App.SettingsDir, App.OldProgramDir })
            {
                var path = Path.Combine(dir, "config.json");
                if (!File.Exists(path)) continue;
                try
                {
                    var c = new JavaScriptSerializer().DeserializeObject(App.ReadText(path).TrimStart('\uFEFF')) as Dictionary<string, object>;
                    if (c == null) continue;
                    string S(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) && v != null ? v.ToString() : "";
                    var key = App.UnprotectPowerShell(S(c, "GeminiKey"));
                    if (key.Length > 0) GeminiKey = App.Protect(key);
                    if (S(c, "Model").Length > 0) Model = S(c, "Model");
                    SenderName = S(c, "SenderName"); PublisherName = S(c, "PublisherName"); PublisherEmail = S(c, "PublisherEmail");
                    HelpContact = S(c, "HelpContact");
                    if (S(c, "EmailMode").Length > 0) EmailMode = S(c, "EmailMode");
                    if (S(c, "EmailSubject").Length > 0) EmailSubject = S(c, "EmailSubject");
                    if (S(c, "EmailBody").Length > 0) EmailBody = S(c, "EmailBody");
                    if (c.TryGetValue("Smtp", out var smtpObj) && smtpObj is Dictionary<string, object> smtp)
                    {
                        SmtpFrom = S(smtp, "From"); SmtpHost = S(smtp, "Host"); SmtpUser = S(smtp, "User");
                        if (int.TryParse(S(smtp, "Port"), out var port)) SmtpPort = port;
                        SmtpBccMe = S(smtp, "BccMe").Equals("True", StringComparison.OrdinalIgnoreCase);
                        var pw = App.UnprotectPowerShell(S(smtp, "Password"));
                        if (pw.Length > 0) SmtpPassword = App.Protect(pw);
                    }
                    MovedFromOldVersion = true;
                    // A voice guide the earlier version had, if this copy doesn't have one yet.
                    var oldVoice = Path.Combine(dir, "voice.txt");
                    if (dir != App.SettingsDir && File.Exists(oldVoice) && !File.Exists(App.VoicePath)) { Directory.CreateDirectory(App.SettingsDir); File.Copy(oldVoice, App.VoicePath); }
                    App.Log("Brought settings over from " + path);
                    return;
                }
                catch (Exception ex) { App.Log("Couldn't read old settings " + path + ": " + ex.Message); }
            }
        }
    }

    // ------------------------------------------------------------------ articles

    // Status: Draft (writing), Queued (with the editor), Edited (editor's version back),
    // Published (emailed to the publisher), Problem (the editor couldn't finish).
    public class Article
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Text { get; set; } = "";            // what the writer has (sent to the editor)
        public string OriginalText { get; set; } = "";    // the writer's very first version, before any editing
        public string EditedText { get; set; } = "";
        public string EditSummary { get; set; } = "";
        public string NameWarning { get; set; } = "";
        public string NameSource { get; set; } = "";       // the text the editor got last time, to compare names against
        public string IdeaId { get; set; } = "";           // the idea it came from, if any
        public string PublishBy { get; set; } = "";        // yyyy-MM-dd
        public string Message { get; set; } = "";          // the takeaway he picked for readers
        public string RemindedFor { get; set; } = "";      // the due date a reminder was shown for
        public List<string> NamesOk { get; set; } = new List<string>();   // flagged names the writer said are fine
        public string Status { get; set; } = "Draft";
        public string Created { get; set; } = "";
        public string Modified { get; set; } = "";
        public string QueuedAt { get; set; } = "";
        public string EditedAt { get; set; } = "";
        public string PublishedAt { get; set; } = "";
        public string PublishedFile { get; set; } = "";
        public string LastError { get; set; } = "";
        public string Note { get; set; } = "";
        public int Rounds { get; set; } = 0;              // how many times the editor has been through it

        public string MyOriginal => string.IsNullOrEmpty(OriginalText) ? Text : OriginalText;
        public string PublishText => (Status == "Edited" || Status == "Published") && !string.IsNullOrEmpty(EditedText) ? EditedText : Text;
        public string ShownText => Status == "Edited" || (Status == "Published" && !string.IsNullOrEmpty(EditedText)) ? EditedText : Text;

        public string StatusText
        {
            get
            {
                switch (Status)
                {
                    case "Queued": return "With the editor";
                    case "Edited": return "Edited";
                    case "Problem": return "Needs another try";
                    case "Published":
                        var t = App.ParseTime(PublishedAt);
                        return t.HasValue ? "Published " + t.Value.LocalDateTime.ToString("MMM d") : "Published";
                    default: return Rounds > 0 ? "Changed since the edit" : "Writing";
                }
            }
        }
    }

    public static class Store
    {
        public static string DataDir { get; private set; }
        public static string ArticlesDir => Path.Combine(DataDir, "Articles");
        public static string SentDir => Path.Combine(DataDir, "Sent copies");
        public static string DeletedDir => Path.Combine(DataDir, "Deleted");
        const string LockName = "CarryOnEditorStore";

        public static string DocumentsFallback => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), App.Name);
        public static string DriveDefault => Path.Combine(App.DriveDocuments, App.Name);

        // Folders from earlier versions that may still hold articles.
        public static IEnumerable<string> OldDataDirs()
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            yield return Path.Combine(docs, App.Name);
            yield return Path.Combine(docs, "Article Editor");
            yield return Path.Combine(docs, "ChatGPT Editor");
        }

        public static void Use(string dataDir)
        {
            lock (gate) cache = null;
            DataDir = dataDir;
            Directory.CreateDirectory(ArticlesDir);
            Directory.CreateDirectory(SentDir);
        }

        // Copies articles from earlier folders into the current one (never deletes anything).
        public static int BringOverFrom(IEnumerable<string> folders)
        {
            int count = 0;
            foreach (var old in folders)
            {
                if (string.Equals(Path.GetFullPath(old).TrimEnd('\\'), Path.GetFullPath(DataDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var sub in new[] { "Articles", "Sent copies" })
                {
                    var from = Path.Combine(old, sub);
                    if (!Directory.Exists(from)) continue;
                    var to = Path.Combine(DataDir, sub);
                    Directory.CreateDirectory(to);
                    foreach (var f in Directory.GetFiles(from))
                    {
                        var dest = Path.Combine(to, Path.GetFileName(f));
                        if (File.Exists(dest)) continue;
                        try { File.Copy(f, dest); if (sub == "Articles") count++; } catch (Exception ex) { App.Log("Copy failed " + f + ": " + ex.Message); }
                    }
                }
            }
            if (count > 0) App.Log($"Brought {count} articles over to {DataDir}");
            lock (gate) cache = null;
            return count;
        }

        static string PathOf(string id) => Path.Combine(ArticlesDir, id + ".json");

        static Article Read(string path)
        {
            var a = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Article>(App.ReadText(path).TrimStart('\uFEFF'));
            foreach (var p in typeof(Article).GetProperties().Where(p => p.CanWrite && p.PropertyType == typeof(string)))
                if (p.GetValue(a) == null) p.SetValue(a, "");
            return a;
        }

        static string Json(Article a) => new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(a);
        static Article Clone(Article a)
        {
            var c = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Article>(Json(a));
            if (c.NamesOk == null) c.NamesOk = new List<string>();
            return c;
        }

        static void Write(Article a)
        {
            a.Modified = App.NowText();
            if (!DiskQueue.Behind) { App.WriteTextAtomic(PathOf(a.Id), Json(a)); return; }
            lock (gate) cache[a.Id] = Clone(a);
            DiskQueue.Write(PathOf(a.Id), Json(a));
        }

        static T Locked<T>(Func<T> body)
        {
            var m = App.TryLock(LockName, 15000);
            if (m == null) throw new IOException(App.Name + " is busy for a moment. Please try again.");
            try { return body(); } finally { App.Unlock(m); }
        }

        // ---- What the app window works from: a copy in memory, refreshed from the folder in the background.
        static readonly object gate = new object();
        static Dictionary<string, Article> cache;

        static Dictionary<string, Article> LoadFolder()
        {
            var d = new Dictionary<string, Article>(StringComparer.Ordinal);
            if (Directory.Exists(ArticlesDir))
                foreach (var f in Directory.GetFiles(ArticlesDir, "*.json"))
                {
                    try { var a = Read(f); if (!string.IsNullOrEmpty(a.Id)) d[a.Id] = a; } catch (Exception ex) { App.Log("Skipped unreadable article " + f + ": " + ex.Message); }
                }
            foreach (var (path, json, delete) in DiskQueue.PendingIn(ArticlesDir))
            {
                var id = Path.GetFileNameWithoutExtension(path);
                if (delete) { d.Remove(id); continue; }
                try { var a = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Article>(json); if (a != null) d[id] = a; } catch { }
            }
            return d;
        }

        static void EnsureLoaded()
        {
            if (cache != null) return;
            var d = LoadFolder();
            lock (gate) if (cache == null) cache = d;
        }

        // Reads the folder again (in the background) to pick up changes made outside the window.
        public static void Refresh()
        {
            if (!DiskQueue.Behind) return;
            if (cache == null) { EnsureLoaded(); return; }
            var started = DateTimeOffset.Now;
            var disk = LoadFolder();
            lock (gate)
            {
                var next = new Dictionary<string, Article>(StringComparer.Ordinal);
                foreach (var kv in disk)
                    next[kv.Key] = cache.TryGetValue(kv.Key, out var mine) && string.CompareOrdinal(mine.Modified, kv.Value.Modified) > 0 ? mine : kv.Value;
                foreach (var kv in cache)
                    if (!next.ContainsKey(kv.Key) && (App.ParseTime(kv.Value.Modified) ?? DateTimeOffset.MinValue) > started.AddMinutes(-2)) next[kv.Key] = kv.Value;
                cache = next;
            }
        }

        public static Article Create(string title, string text)
        {
            var a = new Article
            {
                Id = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                Title = title, Text = text, Created = App.NowText()
            };
            if (DiskQueue.Behind) { EnsureLoaded(); Write(a); return Clone(a); }
            return Locked(() => { Write(a); return a; });
        }

        public static Article Get(string id)
        {
            if (id == null) return null;
            if (!DiskQueue.Behind) return File.Exists(PathOf(id)) ? Read(PathOf(id)) : null;
            EnsureLoaded();
            lock (gate) return cache.TryGetValue(id, out var a) ? Clone(a) : null;
        }

        public static List<Article> All()
        {
            if (!DiskQueue.Behind)
            {
                var list = new List<Article>();
                if (!Directory.Exists(ArticlesDir)) return list;
                foreach (var f in Directory.GetFiles(ArticlesDir, "*.json"))
                {
                    try { list.Add(Read(f)); } catch (Exception ex) { App.Log("Skipped unreadable article " + f + ": " + ex.Message); }
                }
                return list.OrderByDescending(a => a.Created, StringComparer.Ordinal).ToList();
            }
            EnsureLoaded();
            lock (gate) return cache.Values.Select(Clone).OrderByDescending(a => a.Created, StringComparer.Ordinal).ToList();
        }

        // A quick read-only look at the articles in memory (no copies made). Don't change what it returns.
        public static List<Article> Peek()
        {
            if (!DiskQueue.Behind) return All();
            EnsureLoaded();
            lock (gate) return cache.Values.OrderByDescending(a => a.Created, StringComparer.Ordinal).ToList();
        }

        // Changes an article. In the window it changes the copy in memory at once and saves in the background;
        // elsewhere it reads the newest copy from the folder, changes it and writes it back under the lock.
        public static Article Update(string id, Action<Article> change)
        {
            if (DiskQueue.Behind)
            {
                EnsureLoaded();
                lock (gate)
                {
                    if (!cache.TryGetValue(id, out var cur)) return null;
                    var a = Clone(cur);
                    change(a);
                    Write(a);
                    return Clone(a);
                }
            }
            return Locked(() =>
            {
                var p = PathOf(id);
                if (!File.Exists(p)) return null;
                var a = Read(p);
                change(a);
                Write(a);
                return a;
            });
        }

        public static void Delete(string id)
        {
            if (DiskQueue.Behind)
            {
                EnsureLoaded();
                lock (gate) cache.Remove(id);
                DiskQueue.Delete(PathOf(id), Path.Combine(DeletedDir, id + ".json"));
                return;
            }
            Locked(() =>
            {
                var p = PathOf(id);
                if (File.Exists(p)) { Directory.CreateDirectory(DeletedDir); File.Copy(p, Path.Combine(DeletedDir, id + ".json"), true); File.Delete(p); }
                return 0;
            });
        }
    }
}
