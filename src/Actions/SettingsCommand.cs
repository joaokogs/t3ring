namespace Loupedeck.T3RingsPlugin
{
    using System.Threading;
    using System.Threading.Tasks;

    // Opens the local pairing page: one pair link, then the plugin can act on T3 Code.
    public class SettingsCommand : T3Command
    {
        public SettingsCommand()
            : base("T3 Rings Settings", "Pairs this plugin with T3 Code and shows the current environment.", Faces.Settings, requiresHold: false)
        {
        }

        protected override Task<String> ExecuteAsync(T3Settings settings, CancellationToken ct)
        {
            var url = this.Host.SettingsServer.Start(this.Host);
            T3Actions.OpenUrl(url);
            return Task.FromResult("Settings opened");
        }
    }
}
