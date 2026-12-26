// Carry-on Editor: saving without waiting on the network.
// In the app window, every save goes to memory and to a small file on this laptop first (fast), then a background
// thread copies it to the articles folder (often Google Drive, which can stall when the internet is flaky) and retries
// until it lands. If the app closes first, the next start or the sign-in run finishes the copy.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CarryOnEditor
{
    public static class DiskQueue
    {
        public static bool Behind { get; private set; }

        class Op
        {
            public string Path { get; set; } = "";
            public string Json { get; set; } = "";
            public bool Delete { get; set; }
            public string DeletedCopy { get; set; } = "";
            public long Seq;
            public DateTime Since;
            public string Local = "";
            public bool Logged;
        }

        static readonly object gate = new object();
        static readonly Dictionary<string, Op> pending = new Dictionary<string, Op>(StringComparer.OrdinalIgnoreCase);
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static readonly ManualResetEvent idle = new ManualResetEvent(true);
        static Thread thread;
        static long seq;

        static string LocalDir => Path.Combine(App.SettingsDir, "Pending");
        static JavaScriptSerializer Js => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        // Turns on saving in the background. Call once, in the app window, before the first save.
        public static void StartBehind()
        {
            Behind = true;
            LoadLeftovers();
        }

        public static void Write(string path, string json) => Add(new Op { Path = path, Json = json });
        public static void Delete(string path, string deletedCopy) => Add(new Op { Path = path, Delete = true, DeletedCopy = deletedCopy });

        static void Add(Op op)
        {
            if (!Behind) { Apply(op); return; }
            lock (gate)
            {
                op.Seq = ++seq;
                if (pending.TryGetValue(op.Path, out var old)) { op.Since = old.Since; op.Local = old.Local; }
                else op.Since = DateTime.Now;
                op.Local = SaveLocal(op);
                pending[op.Path] = op;
                idle.Reset();
            }
            EnsureThread();
            wake.Set();
        }

        // What's waiting to be copied into a folder, so the app shows the newest version.
        public static List<(string path, string json, bool delete)> PendingIn(string folder)
        {
            var dir = Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            lock (gate)
                return pending.Values.Where(o => Path.GetFullPath(o.Path).StartsWith(dir, StringComparison.OrdinalIgnoreCase))
                                     .Select(o => (o.Path, o.Json, o.Delete)).ToList();
        }

        public static int Count { get { lock (gate) return pending.Count; } }

        // How long the oldest save has been waiting, or zero.
        public static TimeSpan Waiting
        {
            get { lock (gate) return pending.Count == 0 ? TimeSpan.Zero : DateTime.Now - pending.Values.Min(o => o.Since); }
        }

        // Waits up to the given time for everything to be copied. True if nothing is left.
        public static bool Flush(int timeoutMs)
        {
            if (!Behind) return true;
            wake.Set();
            return idle.WaitOne(timeoutMs);
        }

        static void EnsureThread()
        {
            lock (gate)
            {
                if (thread != null) return;
                thread = new Thread(Loop) { IsBackground = true, Name = "Carry-on Editor saving" };
                thread.Start();
            }
        }

        static void Loop()
        {
            while (true)
            {
                List<Op> todo;
                lock (gate) todo = pending.Values.OrderBy(o => o.Seq).ToList();
                bool failed = false;
                foreach (var op in todo)
                {
                    try
                    {
                        Apply(op);
                        lock (gate)
                        {
                            if (pending.TryGetValue(op.Path, out var cur) && cur.Seq == op.Seq)
                            {
                                pending.Remove(op.Path);
                                try { if (op.Local.Length > 0) File.Delete(op.Local); } catch { }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        failed = true;
                        if (!op.Logged) { op.Logged = true; App.Log($"Couldn't save {op.Path} yet, will keep trying: {ex.Message}"); }
                    }
                }
                lock (gate) if (pending.Count == 0) idle.Set();
                wake.WaitOne(failed ? 5000 : 30000);
            }
        }

        // Writes (or deletes) one file in the articles folder, under the same lock as before.
        static void Apply(Op op)
        {
            var m = App.TryLock("CarryOnEditorStore", 15000);
            if (m == null) throw new IOException(App.Name + " is busy for a moment.");
            try
            {
                if (op.Delete)
                {
                    if (!File.Exists(op.Path)) return;
                    if (op.DeletedCopy.Length > 0) { Directory.CreateDirectory(Path.GetDirectoryName(op.DeletedCopy)); File.Copy(op.Path, op.DeletedCopy, true); }
                    File.Delete(op.Path);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(op.Path));
                    App.WriteTextAtomic(op.Path, op.Json);
                }
            }
            finally { App.Unlock(m); }
        }

        static string SaveLocal(Op op)
        {
            try
            {
                Directory.CreateDirectory(LocalDir);
                string name;
                using (var sha = SHA1.Create()) name = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(op.Path.ToLowerInvariant()))).Replace("-", "").Substring(0, 24) + ".json";
                var local = Path.Combine(LocalDir, name);
                App.WriteTextAtomic(local, Js.Serialize(new Dictionary<string, object> { ["Path"] = op.Path, ["Json"] = op.Json, ["Delete"] = op.Delete, ["DeletedCopy"] = op.DeletedCopy }));
                return local;
            }
            catch (Exception ex) { App.Log("Couldn't keep a local copy of a save: " + ex.Message); return ""; }
        }

        // Saves left over from last time (the app closed before they reached the folder).
        static void LoadLeftovers()
        {
            if (!Directory.Exists(LocalDir)) return;
            foreach (var f in Directory.GetFiles(LocalDir, "*.json").OrderBy(f => File.GetLastWriteTimeUtc(f)))
            {
                try
                {
                    var d = Js.DeserializeObject(File.ReadAllText(f)) as Dictionary<string, object>;
                    if (d == null) { File.Delete(f); continue; }
                    var op = new Op
                    {
                        Path = d.TryGetValue("Path", out var p) ? p?.ToString() ?? "" : "",
                        Json = d.TryGetValue("Json", out var j) ? j?.ToString() ?? "" : "",
                        Delete = d.TryGetValue("Delete", out var del) && del is bool b && b,
                        DeletedCopy = d.TryGetValue("DeletedCopy", out var dc) ? dc?.ToString() ?? "" : "",
                        Local = f
                    };
                    if (op.Path.Length == 0) { File.Delete(f); continue; }
                    if (Behind)
                    {
                        lock (gate) { op.Seq = ++seq; op.Since = DateTime.Now; pending[op.Path] = op; idle.Reset(); }
                    }
                    else { Apply(op); File.Delete(f); }
                }
                catch (Exception ex) { App.Log("A saved change is still waiting: " + ex.Message); }
            }
            if (Behind && Count > 0) { EnsureThread(); wake.Set(); }
        }

        // The sign-in run (no window) finishes any saves the app left behind.
        public static void FinishLeftovers()
        {
            Behind = false;
            LoadLeftovers();
        }
    }
}
