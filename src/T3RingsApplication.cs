namespace Loupedeck.T3RingsPlugin
{
    using System;

    // Binds the plugin to the T3 Code desktop app. Logi uses the process name (Windows) or bundle id
    // (macOS) to show the app's profile; the actions themselves talk to T3 Code over its client API.
    public class T3RingsApplication : ClientApplication
    {
        public T3RingsApplication()
        {
        }

        protected override String[] GetProcessNames()
        {
            var installed = T3App.ProcessNames;
            return installed.Length > 0 ? installed : new[] { "T3 Code", "T3 Code (Nightly)" };
        }

        protected override String GetBundleName() => T3App.BundleId;

        public override String GetDisplayName() => "T3 Code";

        protected override String GetExecutablePath() => T3App.ExecutablePath();

        public override ClientApplicationStatus GetApplicationStatus()
        {
            if (OperatingSystem.IsWindows())
            {
                // Unknown with no local install: the actions still reach T3 Code on another machine.
                return T3App.Installed() ? ClientApplicationStatus.Installed : ClientApplicationStatus.Unknown;
            }

            return T3App.Installed() ? ClientApplicationStatus.Installed : ClientApplicationStatus.NotInstalled;
        }
    }
}
