using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace TRTrackerInstaller
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool startMuted = false;
            bool offlineMode = false;
            bool startModal = false;
            bool startSelfUpdateModal = false;
            string screenshotPath = null;
            string applyUpdateTargetName = null;
            int applyUpdateParentPid = -1;
            string cleanupStagedName = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i] ?? string.Empty;
                    if (string.Equals(arg, "--mute", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(arg, "-m", StringComparison.OrdinalIgnoreCase))
                    {
                        startMuted = true;
                    }
                    else if (string.Equals(arg, "--offline", StringComparison.OrdinalIgnoreCase))
                    {
                        offlineMode = true;
                    }
                    else if (string.Equals(arg, "--modal", StringComparison.OrdinalIgnoreCase))
                    {
                        startModal = true;
                    }
                    else if (string.Equals(arg, "--selfupdate-modal", StringComparison.OrdinalIgnoreCase))
                    {
                        startSelfUpdateModal = true;
                    }
                    else if (string.Equals(arg, "--screenshot", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        screenshotPath = args[++i];
                    }
                    else if (string.Equals(arg, "--apply-update", StringComparison.OrdinalIgnoreCase) && i + 2 < args.Length)
                    {
                        applyUpdateTargetName = args[++i];
                        int.TryParse(args[++i], out applyUpdateParentPid);
                    }
                    else if (string.Equals(arg, "--cleanup-update", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        cleanupStagedName = args[++i];
                    }
                }
            }

            // Helper mode executed by the verified *.update.exe binary to replace the original
            // installer executable in-place once the previous process exits, then relaunch it.
            if (!string.IsNullOrEmpty(applyUpdateTargetName))
            {
                RunApplySelfUpdate(applyUpdateTargetName, applyUpdateParentPid, startMuted);
                return;
            }

            if (!string.IsNullOrEmpty(cleanupStagedName))
            {
                StartCleanupStagedExe(cleanupStagedName);
            }

            Application.SetCompatibleTextRenderingDefault(false);
            using (TavernInstallerForm form = new TavernInstallerForm(startMuted, offlineMode, screenshotPath, startModal, startSelfUpdateModal))
            {
                Application.Run(form);
            }
        }

        private static void RunApplySelfUpdate(string targetFileNameOnly, int parentPid, bool muted)
        {
            try
            {
                string selfPath = Path.GetFullPath(Application.ExecutablePath);
                string selfDir = Path.GetDirectoryName(selfPath);
                string safeName = Path.GetFileName(targetFileNameOnly);
                if (string.IsNullOrEmpty(selfDir)
                    || string.IsNullOrEmpty(safeName)
                    || !safeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                string targetPath = Path.GetFullPath(Path.Combine(selfDir, safeName));
                if (string.Equals(selfPath, targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (parentPid > 0)
                {
                    try
                    {
                        using (Process parent = Process.GetProcessById(parentPid))
                        {
                            parent.WaitForExit(10000);
                        }
                    }
                    catch { }
                }

                bool copied = false;
                for (int attempt = 0; attempt < 25; attempt++)
                {
                    try
                    {
                        File.Copy(selfPath, targetPath, true);
                        copied = true;
                        break;
                    }
                    catch
                    {
                        Thread.Sleep(200);
                    }
                }

                if (!copied) return;

                string selfName = Path.GetFileName(selfPath);
                string relaunchArgs = "--cleanup-update \"" + selfName + "\"" + (muted ? " --mute" : "");
                ProcessStartInfo psi = new ProcessStartInfo(targetPath, relaunchArgs);
                psi.WorkingDirectory = selfDir;
                psi.UseShellExecute = false;
                Process.Start(psi);
            }
            catch { }
        }

        private static void StartCleanupStagedExe(string stagedFileNameOnly)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string selfPath = Path.GetFullPath(Application.ExecutablePath);
                    string selfDir = Path.GetDirectoryName(selfPath);
                    string safeName = Path.GetFileName(stagedFileNameOnly);
                    if (string.IsNullOrEmpty(selfDir)
                        || string.IsNullOrEmpty(safeName)
                        || !safeName.EndsWith(".update.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    string stagedPath = Path.GetFullPath(Path.Combine(selfDir, safeName));
                    if (string.Equals(selfPath, stagedPath, StringComparison.OrdinalIgnoreCase)) return;

                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        if (!File.Exists(stagedPath)) break;
                        try
                        {
                            File.Delete(stagedPath);
                            break;
                        }
                        catch
                        {
                            Thread.Sleep(200);
                        }
                    }
                }
                catch { }
            });
        }
    }
}
