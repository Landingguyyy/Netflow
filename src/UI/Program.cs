using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using NetTraffic.Core;
using NetTraffic.Service;

namespace NetTraffic.UI
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool autostart = false;
            string dataDirectory = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--autostart", StringComparison.OrdinalIgnoreCase))
                {
                    autostart = true;
                }
                else if (string.Equals(args[i], "--data-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    dataDirectory = args[++i];
                }
            }

            bool createdNew;
            using (Mutex instanceMutex = new Mutex(true, "Local\\NetTrafficMeter.Instance", out createdNew))
            {
                if (!createdNew)
                {
                    // A second launch just asks the running instance to show its window.
                    try
                    {
                        using (EventWaitHandle existing = EventWaitHandle.OpenExisting("Local\\NetTrafficMeter.ShowWindow"))
                        {
                            existing.Set();
                        }
                    }
                    catch
                    {
                        // The first instance is still starting up; nothing else to do.
                    }
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                bool customDataDirectory = !string.IsNullOrEmpty(dataDirectory);
                string dataPath = Path.Combine(
                    customDataDirectory ? dataDirectory : AppDataStore.DefaultDirectory,
                    "data.json");
                string executablePath = Application.ExecutablePath;
                string autoStartArguments = "--autostart";
                if (customDataDirectory)
                {
                    autoStartArguments += " --data-dir \"" + dataDirectory.Replace("\"", "") + "\"";
                }

                using (EventWaitHandle showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\NetTrafficMeter.ShowWindow"))
                using (TrafficService service = new TrafficService(dataPath, executablePath, autoStartArguments))
                {
                    // Custom data directories are used by tests/portable runs; they
                    // must not rewrite the user's real startup registration.
                    if (!customDataDirectory) service.ApplyDefaultAutoStart();
                    service.Start();
                    using (TrayAppContext context = new TrayAppContext(service, autostart, showSignal, dataPath))
                    {
                        Application.Run(context);
                    }
                }
            }
        }
    }
}
