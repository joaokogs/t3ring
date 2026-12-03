namespace Loupedeck.T3RingsPlugin
{
    using System;
    using System.IO;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    // What the plugin keeps between sessions: one paired T3 Code environment and its Bearer session.
    // The file lives in the plugin data directory, never in the package, so an update does not unlink it.
    public sealed class T3Settings
    {
        [JsonPropertyName("url")]
        public String Url { get; set; }

        [JsonPropertyName("token")]
        public String Token { get; set; }

        [JsonPropertyName("environmentId")]
        public String EnvironmentId { get; set; }

        [JsonPropertyName("label")]
        public String Label { get; set; }

        // Epoch milliseconds, as T3 Code reports `expires_in` on the token exchange.
        [JsonPropertyName("expiresAt")]
        public Int64 ExpiresAt { get; set; }

        [JsonIgnore]
        public String FilePath { get; private set; }

        [JsonIgnore]
        public Boolean HasToken => !String.IsNullOrWhiteSpace(this.Token);

        [JsonIgnore]
        public Boolean IsUsable => this.HasToken && this.ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public static T3Settings Load(String dataDirectory)
        {
            var path = Path.Combine(dataDirectory, "settings.json");
            if (!File.Exists(path))
            {
                return new T3Settings { FilePath = path };
            }

            try
            {
                var settings = JsonSerializer.Deserialize<T3Settings>(File.ReadAllText(path)) ?? new T3Settings();
                settings.FilePath = path;
                return settings;
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, "Couldn't read T3 Rings settings; starting unpaired.");
                return new T3Settings { FilePath = path };
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(this.FilePath)!);
                var temporary = this.FilePath + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
                // A crash mid-write then leaves the old settings intact instead of a truncated token.
                File.Move(temporary, this.FilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "Couldn't save T3 Rings settings.");
                throw;
            }
        }

        public void Clear()
        {
            this.Url = null;
            this.Token = null;
            this.EnvironmentId = null;
            this.Label = null;
            this.ExpiresAt = 0;
            this.Save();
        }
    }
}
