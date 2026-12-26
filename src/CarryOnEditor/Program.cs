// Carry-on Editor: where it starts.
//   CarryOnEditor.exe                  opens the writing app (files given are added as articles)
//   CarryOnEditor.exe --background     no window: sends waiting articles to the editor and checks for updates
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CarryOnEditor
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            bool background = args.Any(a => a.Equals("--background", StringComparison.OrdinalIgnoreCase));
            var files = args.Where(a => !a.StartsWith("--") && File.Exists(a)).ToArray();
            try
            {
                if (background) return Background();
                return Window(files);
            }
            catch (Exception ex)
            {
                App.Log("Crash: " + ex);
                if (!background) MessageBox.Show("Something went wrong: " + ex.Message, App.Name);
                return 1;
            }
        }

        static int Window(string[] files)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var appLock = App.TryLock("CarryOnEditorApp", 0);
            if (appLock == null)
            {
                Dialogs.Info(null, files.Length > 0 ? "Carry-on Editor is already open. Use Add a Word file there to bring this one in." : "Carry-on Editor is already open. Look for it on the taskbar at the bottom of the screen.");
                return 0;
            }
            try
            {
                DiskQueue.StartBehind();   // saves never wait on Google Drive or the network
                var s = Settings.Load();
                if (!ChooseFolder(s)) return 0;
                Application.Run(new MainForm(s, files));
                return 0;
            }
            finally { App.Unlock(appLock); }
        }

        // Picks where articles are saved. Google Drive (G:\My Drive\Documents) when it's there, otherwise Documents.
        static bool ChooseFolder(Settings s)
        {
            if (string.IsNullOrWhiteSpace(s.DataFolder))
            {
                if (Directory.Exists(@"G:\My Drive")) s.DataFolder = Store.DriveDefault;
                else
                {
                    s.DataFolder = Store.DocumentsFallback;
                    if (!s.FolderNoticeShown)
                    {
                        Dialogs.Info(null, "Google Drive (G:\\My Drive) isn't on this laptop right now, so your articles are saved in Documents\\Carry-on Editor. You can change this in Settings.");
                        s.FolderNoticeShown = true;
                    }
                }
                s.Save();
            }
            // Google Drive can take a moment to start after signing in.
            for (int i = 0; i < 10 && !RootThere(s.DataFolder); i++) Thread.Sleep(1500);
            while (!RootThere(s.DataFolder))
            {
                var choice = Dialogs.Show(null, $"I can't find {s.DataFolder}.\r\n\r\nIf Google Drive is still starting, wait a moment and click Try again.", "Try again", "Use Documents for now", "Close");
                if (choice == 1) { Store.Use(Store.DocumentsFallback); BringOver(s); return true; }
                if (choice != 0) return false;
            }
            Store.Use(s.DataFolder);
            BringOver(s);
            return true;
        }

        static bool RootThere(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) return true;
                var parent = Path.GetDirectoryName(folder.TrimEnd('\\'));
                return parent != null && Directory.Exists(parent);
            }
            catch { return false; }
        }

        // First run of this version: copy articles from the earlier versions' folders.
        static void BringOver(Settings s)
        {
            if (s.ArticlesBroughtOver) return;
            int n = Store.BringOverFrom(Store.OldDataDirs());
            s.ArticlesBroughtOver = true; s.Save();
            if (n > 0) Dialogs.Info(null, $"I brought {n} of your articles over to {Store.DataDir}. The old copies are still in Documents, just in case.");
        }

        static int Background()
        {
            // The open app does this work itself.
            var probe = App.TryLock("CarryOnEditorApp", 0);
            if (probe == null) return 0;
            App.Unlock(probe);
            var s = Settings.Load();
            if (string.IsNullOrWhiteSpace(s.DataFolder)) return 0;
            for (int i = 0; i < 20 && !Directory.Exists(s.DataFolder); i++) Thread.Sleep(3000);
            if (!Directory.Exists(s.DataFolder)) return 0;
            Store.Use(s.DataFolder);
            try { DiskQueue.FinishLeftovers(); } catch (Exception ex) { App.Log("Leftover saves: " + ex.Message); }
            try { Reminders.Show(Reminders.Due()); } catch (Exception ex) { App.Log("Reminder check failed: " + ex.Message); }
            var until = DateTime.Now.AddHours(3);
            while (DateTime.Now < until)
            {
                var appOpen = App.TryLock("CarryOnEditorApp", 0);
                if (appOpen == null) return 0;     // the app was opened; it takes over
                App.Unlock(appOpen);
                s = Settings.Load();
                Worker.RunOnce(s);
                Updater.Check(s);
                if (Updater.InstallPending(Settings.Load())) return 0;
                if (!Store.All().Any(a => a.Status == "Queued")) return 0;
                Thread.Sleep(TimeSpan.FromMinutes(2));
            }
            return 0;
        }
    }
}
