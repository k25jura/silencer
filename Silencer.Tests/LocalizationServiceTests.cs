using System.ComponentModel;
using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class LocalizationServiceTests
{
    [Fact]
    public void Dictionaries_EnglishAndUkrainianHaveExactKeyParityAndNonEmptyValues()
    {
        var loc = new LocalizationService();
        var en = loc.GetDictionary("en");
        var uk = loc.GetDictionary("uk");

        Assert.NotEmpty(en);
        Assert.Equal(en.Keys.OrderBy(k => k), uk.Keys.OrderBy(k => k));
        Assert.All(en.Values, v => Assert.False(string.IsNullOrWhiteSpace(v)));
        Assert.All(uk.Values, v => Assert.False(string.IsNullOrWhiteSpace(v)));
    }

    [Fact]
    public void SetLanguage_SwitchesStringsAndRaisesPropertyChanged()
    {
        var loc = new LocalizationService("en");
        var changedProps = new List<string?>();
        ((INotifyPropertyChanged)loc).PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        var enBanner = loc["Overlay_KeepItDown"];
        loc.SetLanguage("uk");
        var ukBanner = loc["Overlay_KeepItDown"];

        Assert.Equal("uk", loc.CurrentLanguage);
        Assert.NotEqual(enBanner, ukBanner);
        Assert.Contains("CurrentLanguage", changedProps);
        Assert.Contains("Item[]", changedProps);
    }

    [Fact]
    public void SetLanguage_UnknownCode_FallsBackToEnglish()
    {
        var loc = new LocalizationService("uk");

        loc.SetLanguage("de");

        Assert.Equal("en", loc.CurrentLanguage);
    }

    [Fact]
    public void Indexer_MissingKey_ReturnsKeyName()
    {
        var loc = new LocalizationService("en");

        Assert.Equal("NonExistent_Key", loc["NonExistent_Key"]);
    }
}
