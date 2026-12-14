using System.Text;
using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class SoundAlertServiceTests
{
    private sealed class FakeSoundBackend : ISoundPlayerBackend
    {
        public int WavPlayCount { get; private set; }
        public int FallbackPlayCount { get; private set; }
        public bool ThrowOnWav { get; set; }

        public void PlayWav(byte[] wavBytes)
        {
            if (ThrowOnWav)
            {
                throw new InvalidOperationException("Audio output unavailable");
            }
            WavPlayCount++;
        }

        public void PlayFallback()
        {
            FallbackPlayCount++;
        }
    }

    [Fact]
    public void TryPlayAlert_EnforcesStrictCooldown()
    {
        var now = TimeSpan.FromSeconds(10);
        var backend = new FakeSoundBackend();
        using var service = new SoundAlertService(() => now, backend)
        {
            IsEnabled = true,
            CooldownSeconds = 3.0
        };

        Assert.True(service.TryPlayAlert());
        Assert.Equal(1, backend.WavPlayCount);

        now += TimeSpan.FromSeconds(2.9);
        Assert.False(service.TryPlayAlert());
        Assert.Equal(1, backend.WavPlayCount);

        now += TimeSpan.FromSeconds(0.15);
        Assert.True(service.TryPlayAlert());
        Assert.Equal(2, backend.WavPlayCount);
    }

    [Fact]
    public void TryPlayAlert_WhenDisabled_DoesNotPlay()
    {
        var backend = new FakeSoundBackend();
        using var service = new SoundAlertService(() => TimeSpan.Zero, backend)
        {
            IsEnabled = false
        };

        Assert.False(service.TryPlayAlert());
        Assert.False(service.TryPlayAlert(bypassCooldown: true));
        Assert.Equal(0, backend.WavPlayCount);
    }

    [Fact]
    public void TryPlayAlert_BypassCooldown_PlaysImmediatelyForTestPreview()
    {
        var now = TimeSpan.FromSeconds(5);
        var backend = new FakeSoundBackend();
        using var service = new SoundAlertService(() => now, backend)
        {
            IsEnabled = true,
            CooldownSeconds = 5.0
        };

        Assert.True(service.TryPlayAlert());
        Assert.False(service.TryPlayAlert());
        Assert.True(service.TryPlayAlert(bypassCooldown: true));
        Assert.Equal(2, backend.WavPlayCount);
    }

    [Fact]
    public void TryPlayAlert_WhenWavPlaybackThrows_UsesSystemFallback()
    {
        var backend = new FakeSoundBackend { ThrowOnWav = true };
        using var service = new SoundAlertService(() => TimeSpan.Zero, backend)
        {
            IsEnabled = true
        };

        Assert.True(service.TryPlayAlert());
        Assert.Equal(0, backend.WavPlayCount);
        Assert.Equal(1, backend.FallbackPlayCount);
    }

    [Fact]
    public void GenerateSoftChimeWav_ProducesValidPcmWaveHeaderAndAudioData()
    {
        byte[] wav = SoundAlertService.GenerateSoftChimeWav(sampleRate: 44100);

        Assert.True(wav.Length > 44);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal("fmt ", Encoding.ASCII.GetString(wav, 12, 4));
        Assert.Equal("data", Encoding.ASCII.GetString(wav, 36, 4));
        // Must contain actual non-zero audio waveform bytes
        Assert.Contains(wav.Skip(44), b => b != 0);
    }
}
