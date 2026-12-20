using System;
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
            string screenshotPath = null;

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
                    else if (string.Equals(arg, "--screenshot", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        screenshotPath = args[++i];
                    }
                }
            }

            Application.SetCompatibleTextRenderingDefault(false);
            using (TavernInstallerForm form = new TavernInstallerForm(startMuted, offlineMode, screenshotPath, startModal))
            {
                Application.Run(form);
            }
        }
    }
}
