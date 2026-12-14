using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Silencer.Models;

namespace Silencer.Services;

public sealed record LanguageOption(string Code, string NativeName);

public sealed class LocalizationService : INotifyPropertyChanged
{
    private readonly Dictionary<string, Dictionary<string, string>> _dictionaries;
    private string _currentLanguage;

    public static IReadOnlyList<LanguageOption> SupportedLanguages { get; } =
    [
        new LanguageOption("en", "English"),
        new LanguageOption("uk", "Українська")
    ];

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<string>? LanguageChanged;

    public LocalizationService(string initialLanguage = AppConfig.DefaultLanguage)
    {
        _dictionaries = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["en"] = LoadEmbeddedDictionary("en"),
            ["uk"] = LoadEmbeddedDictionary("uk")
        };
        _currentLanguage = AppConfig.NormalizeLanguage(initialLanguage);
    }

    public string CurrentLanguage => _currentLanguage;

    public string this[string key]
    {
        get
        {
            if (_dictionaries.TryGetValue(_currentLanguage, out var active) &&
                active.TryGetValue(key, out var value))
            {
                return value;
            }

            if (_dictionaries.TryGetValue("en", out var fallback) &&
                fallback.TryGetValue(key, out var fallbackValue))
            {
                return fallbackValue;
            }

            return key;
        }
    }

    public string Format(string key, params object[] args)
    {
        var template = this[key];
        try
        {
            return string.Format(template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public void SetLanguage(string languageCode)
    {
        var normalized = AppConfig.NormalizeLanguage(languageCode);
        if (string.Equals(_currentLanguage, normalized, StringComparison.Ordinal))
        {
            return;
        }

        _currentLanguage = normalized;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        LanguageChanged?.Invoke(this, _currentLanguage);
    }

    public IReadOnlyDictionary<string, string> GetDictionary(string languageCode)
    {
        var normalized = AppConfig.NormalizeLanguage(languageCode);
        return _dictionaries.TryGetValue(normalized, out var dict)
            ? dict
            : _dictionaries["en"];
    }

    private static Dictionary<string, string> LoadEmbeddedDictionary(string code)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var suffix = $".Localization.{code}.json";
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
        {
            throw new InvalidOperationException($"Embedded localization resource '{suffix}' not found.");
        }

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Unable to open resource stream '{resourceName}'.");
        using var reader = new StreamReader(stream);
        var json = reader.ReadToEnd();
        return JsonSerializer.Deserialize<Dictionary<string, string>>(json)
            ?? new Dictionary<string, string>();
    }
}
