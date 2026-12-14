using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;
using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class AudioFormatDetectionTests
{
    [Fact]
    public void IsIeeeFloatFormat_DetectsPlainIeeeFloatAndWaveFormatExtensibleFloat()
    {
        var plainFloat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        var extensibleFloat32 = new WaveFormatExtensible(48000, 32, 2);
        var extensiblePcm24 = new WaveFormatExtensible(48000, 24, 2);
        var pcm16 = new WaveFormat(48000, 16, 1);

        // WaveFormat.Serialize prefixes a 4-byte struct length; strip it to get the raw 40-byte WAVEFORMATEXTENSIBLE.
        byte[] rawStruct;
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms))
        {
            extensibleFloat32.Serialize(bw);
            rawStruct = ms.ToArray()[4..];
        }

        // Path 1: WaveFormatExtraData via FromFormatChunk
        WaveFormat parsedFromChunk;
        using (var ms = new MemoryStream(rawStruct))
        using (var br = new BinaryReader(ms))
        {
            parsedFromChunk = WaveFormat.FromFormatChunk(br, rawStruct.Length);
        }

        // Path 2: WaveFormatExtensible via MarshalFromPtr (exact WASAPI MixFormat path)
        IntPtr ptr = Marshal.AllocHGlobal(rawStruct.Length);
        WaveFormat marshaledExtensibleFloat;
        try
        {
            Marshal.Copy(rawStruct, 0, ptr, rawStruct.Length);
            marshaledExtensibleFloat = WaveFormat.MarshalFromPtr(ptr);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        Assert.IsType<WaveFormatExtensible>(marshaledExtensibleFloat);
        Assert.Equal(WaveFormatEncoding.Extensible, marshaledExtensibleFloat.Encoding);
        Assert.True(AudioMonitorService.IsIeeeFloatFormat(plainFloat));
        Assert.True(AudioMonitorService.IsIeeeFloatFormat(extensibleFloat32));
        Assert.True(AudioMonitorService.IsIeeeFloatFormat(parsedFromChunk));
        Assert.True(AudioMonitorService.IsIeeeFloatFormat(marshaledExtensibleFloat));
        Assert.False(AudioMonitorService.IsIeeeFloatFormat(pcm16));
        Assert.False(AudioMonitorService.IsIeeeFloatFormat(extensiblePcm24));
    }

    [Fact]
    public void TrayIconService_CreatesValidIconsForAllStates()
    {
        foreach (var state in Enum.GetValues<TrayVisualState>())
        {
            using var icon = TrayIconService.CreateTrayIcon(state);
            Assert.Equal(32, icon.Width);
            Assert.Equal(32, icon.Height);
        }
    }
}
