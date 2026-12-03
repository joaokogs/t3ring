namespace Loupedeck.T3RingsPlugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;

    // Where the T3 Code desktop app lives, shared by the Logi application binding and by the
    // New Thread action, which has to bring the app to the front.
    public static class T3App
    {
        public const String BundleId = "com.t3tools.t3code";

        public static readonly String[] MacApps = { "/Applications/T3 Code.app", "/Applications/T3 Code (Nightly).app" };

        public static readonly String[] WindowsExeNames = { "T3 Code.exe", "T3 Code (Nightly).exe", "T3 Code (Beta).exe" };

        private static readonly Lazy<String[]> WindowsExesCache = new Lazy<String[]>(() => FindWindowsExes().ToArray());

        // The process names T3 Code uses on Windows, as the installer names the executable.
        private static readonly Lazy<String[]> ProcessNamesCache = new Lazy<String[]>(() =>
            WindowsExes.Select(path => Path.GetFileNameWithoutExtension(path)).Where(name => !String.IsNullOrEmpty(name)).ToArray());

        public static String[] ProcessNames => ProcessNamesCache.Value;

        public static String[] WindowsExes => WindowsExesCache.Value;

        private static IEnumerable<String> FindWindowsExes()
        {
            String[] directories;
            try
            {
                var programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
                directories = Directory.Exists(programs) ? Directory.GetDirectories(programs) : Array.Empty<String>();
            }
            catch (Exception ex)
            {
                // A locked or redirected Programs folder must not stop the plugin from loading.
                PluginLog.Warning(ex, "Couldn't list %LOCALAPPDATA%\\Programs for T3 Code.");
                yield break;
            }

            foreach (var directory in directories)
            {
                foreach (var name in WindowsExeNames)
                {
                    String path;
                    try
                    {
                        path = Path.Combine(directory, name);
                    }
                    catch
                    {
                        continue;
                    }

                    if (File.Exists(path))
                    {
                        yield return path;
                    }
                }
            }
        }

        public static String ExecutablePath() =>
            OperatingSystem.IsWindows()
                ? WindowsExes.FirstOrDefault() ?? ""
                : MacApps.FirstOrDefault(Directory.Exists) ?? "";

        public static Boolean Installed() =>
            OperatingSystem.IsWindows() ? WindowsExes.Length > 0 : MacApps.Any(Directory.Exists);

        // The app's data directory, which holds keybindings.json: T3CODE_HOME when set, else ~/.t3.
        public static String DataDirectory()
        {
            var configured = Environment.GetEnvironmentVariable("T3CODE_HOME");
            return String.IsNullOrWhiteSpace(configured)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".t3")
                : configured;
        }
    }
}
