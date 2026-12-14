namespace Silencer.Models;

public sealed record AudioDeviceItem(
    string? Id,
    string DisplayName,
    bool IsSystemDefault = false)
{
    public override string ToString() => DisplayName;
}
