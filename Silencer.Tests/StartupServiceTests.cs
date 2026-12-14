using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class StartupServiceTests
{
    private sealed class InMemoryStartupStore : IStartupRegistryStore
    {
        public string? RunValue { get; set; }
        public byte[]? StartupApprovedValue { get; set; }

        public string? GetRunValue(string valueName) => RunValue;
        public void SetRunValue(string valueName, string command) => RunValue = command;
        public void DeleteRunValue(string valueName) => RunValue = null;
        public byte[]? GetStartupApprovedValue(string valueName) => StartupApprovedValue;
        public void DeleteStartupApprovedValue(string valueName) => StartupApprovedValue = null;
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

        Assert.Equal("\"C:\\Program Files\\Silencer\\Silencer.exe\"", store.RunValue);
        Assert.True(service.IsEnabled());
    }

    [Fact]
    public void IsEnabled_WhenDisabledInTaskManagerStartupApproved_ReturnsFalse()
    {
        var store = new InMemoryStartupStore
        {
            RunValue = "\"C:\\Apps\\Silencer.exe\"",
            StartupApprovedValue = new byte[] { 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }
        };
        var service = new StartupService(store, () => @"C:\Apps\\Silencer.exe");

        Assert.False(service.IsEnabled());

        // Re-enabling from the app clears the Task Manager disabled flag
        service.SetEnabled(true);
        Assert.Null(store.StartupApprovedValue);
        Assert.True(service.IsEnabled());
    }

    [Fact]
    public void SetEnabled_False_RemovesRunKey()
    {
        var store = new InMemoryStartupStore { RunValue = "\"C:\\Apps\\Silencer.exe\"" };
        var service = new StartupService(store, () => @"C:\Apps\Silencer.exe");

        service.SetEnabled(false);

        Assert.Null(store.RunValue);
        Assert.False(service.IsEnabled());
    }
}
