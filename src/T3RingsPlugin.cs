namespace Loupedeck.T3RingsPlugin
{
    using System;

    // The plugin is an application plugin for T3 Code: Logi binds its profile to the app, and its
    // actions talk to T3 Code over the client API. There is no Node sidecar; everything is in this assembly.
    public class T3RingsPlugin : Plugin, ISettingsHost
    {
        public override Boolean UsesApplicationApiOnly => true;

        public override Boolean HasNoApplication => false;

        // Pairing and connection state, shared by every action.
        public T3Settings Settings { get; private set; }

        // Serves the little pairing page while the Settings action is open.
        public SettingsServer SettingsServer { get; } = new SettingsServer();

        public T3RingsPlugin()
        {
            PluginLog.Init(this.Log);
        }

        public override void Load()
        {
            this.Settings = T3Settings.Load(this.GetPluginDataDirectory());
            this.EnsurePairedStatus();
        }

        public override void Unload()
        {
            this.SettingsServer.Dispose();
        }

        public void EnsurePairedStatus()
        {
            if (this.Settings?.IsUsable == true)
            {
                this.OnPluginStatusChanged(Loupedeck.PluginStatus.Normal, $"T3 Code: {this.Settings.Label}.");
                return;
            }

            if (this.Settings?.HasToken == true)
            {
                this.OnPluginStatusChanged(Loupedeck.PluginStatus.Warning, "The T3 Code session expired. Open Settings and pair again.");
                return;
            }

            this.OnPluginStatusChanged(Loupedeck.PluginStatus.Warning, "Not paired with T3 Code. Open Settings to paste a pair link.");
        }
    }
}


