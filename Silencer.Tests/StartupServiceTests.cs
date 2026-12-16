using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class StartupServiceTests
{
    private sealed class InMemoryStartupStore : IStartupRegistryStore
    {
        public Dictionary<string, string> RunValues { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, byte[]> StartupApprovedValues { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? GetRunValue(string valueName) =>
            RunValues.TryGetValue(valueName, out var v) ? v : null;

        public IReadOnlyDictionary<string, string> GetAllRunValues() =>
            new Dictionary<string, string>(RunValues, StringComparer.OrdinalIgnoreCase);

        public void SetRunValue(string valueName, string command) => RunValues[valueName] = command;
        public void DeleteRunValue(string valueName) => RunValues.Remove(valueName);

        public byte[]? GetStartupApprovedValue(string valueName) =>
            StartupApprovedValues.TryGetValue(valueName, out var v) ? v : null;

        public void DeleteStartupApprovedValue(string valueName) => StartupApprovedValues.Remove(valueName);
    }

    [Fact]
    public void IsEnabled_WhenRunKeyMissing_ReturnsFalse()
    {
        var store = new InMemoryStartupStore();
        var service = new StartupService(store, () => @"C:\Apps\Silencer.exe");

        Assert.False(service.IsEnabled());
    }

    [Fact]
    public void SetEnabled_True_WritesQuotedExecutablePathAndEnables()
    {
        var store = new InMemoryStartupStore();
        var service = new StartupService(store, () => @"C:\Program Files\Silencer\Silencer.exe");

        service.SetEnabled(true);

        Assert.Equal("\"C:\\Program Files\\Silencer\\Silencer.exe\" --startup", store.GetRunValue("Silencer"));
        Assert.True(service.IsEnabled());
    }

    [Fact]
    public void IsEnabled_WhenDisabledInTaskManagerStartupApproved_ReturnsFalse()
    {
        var store = new InMemoryStartupStore();
        store.RunValues["Silencer"] = "\"C:\\Apps\\Silencer.exe\"";
        store.StartupApprovedValues["Silencer"] = [0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var service = new StartupService(store, () => @"C:\Apps\Silencer.exe");

        Assert.False(service.IsEnabled());

        service.SetEnabled(true);
        Assert.Null(store.GetStartupApprovedValue("Silencer"));
        Assert.True(service.IsEnabled());
    }

    [Fact]
    public void SetEnabled_False_RemovesRunKey()
    {
        var store = new InMemoryStartupStore();
        store.RunValues["Silencer"] = "\"C:\\Apps\\Silencer.exe\"";
        var service = new StartupService(store, () => @"C:\Apps\Silencer.exe");

        service.SetEnabled(false);

        Assert.Null(store.GetRunValue("Silencer"));
        Assert.False(service.IsEnabled());
    }

    [Fact]
    public void SyncExecutablePathIfEnabled_ReplacesOldVersionPathAndRemovesLegacyDuplicates()
    {
        var store = new InMemoryStartupStore();
        store.RunValues["Silencer"] = "\"C:\\Old\\v1.0\\Silencer.exe\"";
        store.RunValues["SilencerLegacy"] = "\"C:\\Older\\Silencer.exe\"";
        store.RunValues["Discord"] = "\"C:\\Discord\\Update.exe\"";

        var service = new StartupService(store, () => @"C:\New\v1.1\Silencer.exe");
        service.SyncExecutablePathIfEnabled();

        Assert.Equal("\"C:\\New\\v1.1\\Silencer.exe\" --startup", store.GetRunValue("Silencer"));
        Assert.Null(store.GetRunValue("SilencerLegacy"));
        Assert.Equal("\"C:\\Discord\\Update.exe\"", store.GetRunValue("Discord"));
    }

    [Fact]
    public void SyncExecutablePathIfEnabled_RespectsTaskManagerDisabledState()
    {
        var store = new InMemoryStartupStore();
        store.RunValues["Silencer"] = "\"C:\\Old\\Silencer.exe\"";
        store.StartupApprovedValues["Silencer"] = [0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

        var service = new StartupService(store, () => @"C:\New\\Silencer.exe");
        service.SyncExecutablePathIfEnabled();

        Assert.False(service.IsEnabled());
        Assert.Equal("\"C:\\Old\\Silencer.exe\"", store.GetRunValue("Silencer"));
    }

    [Fact]
    public void HasStartupArgument_MatchesCaseInsensitiveStartupFlag()
    {
        Assert.True(StartupService.HasStartupArgument(["--startup"]));
        Assert.True(StartupService.HasStartupArgument(["--foo", "--STARTUP"]));
        Assert.False(StartupService.HasStartupArgument([]));
        Assert.False(StartupService.HasStartupArgument(null));
    }

    [Fact]
    public void SyncExecutablePathIfEnabled_RecognizesLegacyDuplicateWithArguments()
    {
        var store = new InMemoryStartupStore();
        store.RunValues["SilencerLegacy"] = "\"C:\\Older\\Silencer.exe\" --startup";

        var service = new StartupService(store, () => @"C:\New\v1.1\Silencer.exe");
        service.SyncExecutablePathIfEnabled();

        Assert.Equal("\"C:\\New\\v1.1\\Silencer.exe\" --startup", store.GetRunValue("Silencer"));
        Assert.Null(store.GetRunValue("SilencerLegacy"));
    }
}
