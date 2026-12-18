using System.Globalization;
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
    private readonly Func<CultureInfo> _uiCultureProvider;

    public string ConfigPath { get; }

    public ConfigService(string? configPath = null, Func<CultureInfo>? uiCultureProvider = null)
    {
        _uiCultureProvider = uiCultureProvider ?? (() => CultureInfo.CurrentUICulture);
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
                    return CreateFirstLaunchDefaults();
                }

                var json = File.ReadAllText(ConfigPath);
                var parsed = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
                MigrateLegacyFields(json, parsed);
                return parsed.Sanitize();
            }
            catch
            {
                return CreateFirstLaunchDefaults();
            }
        }
    }

    private AppConfig CreateFirstLaunchDefaults()
    {
        return new AppConfig
        {
            Language = AppConfig.DetectSystemLanguage(_uiCultureProvider())
        }.Sanitize();
    }

    private static void MigrateLegacyFields(string json, AppConfig parsed)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            bool hasCloseToTray = false;
            bool? legacyMinimizeToTray = null;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, nameof(AppConfig.CloseToTray), StringComparison.OrdinalIgnoreCase))
                {
                    hasCloseToTray = true;
                }
                else if (string.Equals(prop.Name, "MinimizeToTray", StringComparison.OrdinalIgnoreCase) &&
                         prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    legacyMinimizeToTray = prop.Value.GetBoolean();
                }
            }

            if (!hasCloseToTray && legacyMinimizeToTray.HasValue)
            {
                parsed.CloseToTray = legacyMinimizeToTray.Value;
            }
        }
        catch
        {
            // Ignore malformed legacy migration probes.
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
