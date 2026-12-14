using System.IO;
using System.Text.Json;
using Silencer.Models;

namespace Silencer.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _ioLock = new();

    public string ConfigPath { get; }

    public ConfigService(string? configPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configPath))
        {
            ConfigPath = configPath;
        }
        else
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            ConfigPath = Path.Combine(appData, "Silencer", "config.json");
        }
    }

    public AppConfig Load()
    {
        lock (_ioLock)
        {
            try
            {
                if (!File.Exists(ConfigPath))
                {
                    return new AppConfig().Sanitize();
                }

                var json = File.ReadAllText(ConfigPath);
                var parsed = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                return (parsed ?? new AppConfig()).Sanitize();
            }
            catch
            {
                return new AppConfig().Sanitize();
            }
        }
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var sanitized = config.Sanitize();

        lock (_ioLock)
        {
            var directory = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(sanitized, JsonOptions);
            var tempPath = ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, ConfigPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch
                    {
                        // Ignore cleanup failure for transient temp file.
                    }
                }
            }
        }
    }
}
