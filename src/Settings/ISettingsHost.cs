namespace Loupedeck.T3RingsPlugin
{
    // What the pairing page needs from the plugin: the live settings object and a way to refresh
    // Logi's status banner after a pair or a disconnect.
    public interface ISettingsHost
    {
        T3Settings Settings { get; }

        void EnsurePairedStatus();
    }
}
