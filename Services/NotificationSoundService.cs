using System;
using System.IO;
using System.Media;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace HorizonLoader.Services;

/// <summary>
/// Plays a soft synthesized UI chime or the user's WAV/MP3 notification sound.
/// Routine launcher toasts never call this service.
/// </summary>
public static class NotificationSoundService
{
    private static readonly object BuiltInLock = new();
    private static readonly MemoryStream BuiltInWave = new(CreateSoftChimeWave());
    private static readonly SoundPlayer BuiltInPlayer = new(BuiltInWave);
    private static MediaPlayer? _customPlayer;

    static NotificationSoundService()
    {
        try { BuiltInPlayer.Load(); }
        catch { }
    }

    public static void Play(string? customPath = null)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            _ = dispatcher.BeginInvoke(new Action(() => Play(customPath)));
            return;
        }

        if (!string.IsNullOrWhiteSpace(customPath) &&
            File.Exists(customPath) &&
            (Path.GetExtension(customPath).Equals(".wav", StringComparison.OrdinalIgnoreCase) ||
             Path.GetExtension(customPath).Equals(".mp3", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                _customPlayer ??= new MediaPlayer { Volume = 0.58d };
                _customPlayer.Stop();
                _customPlayer.Close();
                _customPlayer.MediaOpened -= CustomPlayer_MediaOpened;
                _customPlayer.MediaFailed -= CustomPlayer_MediaFailed;
                _customPlayer.MediaOpened += CustomPlayer_MediaOpened;
                _customPlayer.MediaFailed += CustomPlayer_MediaFailed;
                _customPlayer.Open(new Uri(Path.GetFullPath(customPath), UriKind.Absolute));
                return;
            }
            catch
            {
                // A stale path or unsupported codec falls back to the built-in chime.
            }
        }

        PlayBuiltIn();
    }

    private static void CustomPlayer_MediaOpened(object? sender, EventArgs e)
    {
        try { _customPlayer?.Play(); }
        catch { PlayBuiltIn(); }
    }

    private static void CustomPlayer_MediaFailed(object? sender, ExceptionEventArgs e) => PlayBuiltIn();

    private static void PlayBuiltIn()
    {
        lock (BuiltInLock)
        {
            try
            {
                BuiltInWave.Position = 0;
                BuiltInPlayer.Play();
            }
            catch
            {
                // Audio devices may be unavailable; notification UI remains unaffected.
            }
        }
    }

    private static byte[] CreateSoftChimeWave()
    {
        const int sampleRate = 44100;
        const int durationMilliseconds = 360;
        const short channels = 1;
        const short bitsPerSample = 16;
        var samples = sampleRate * durationMilliseconds / 1000;
        var dataLength = samples * sizeof(short);

        using var stream = new MemoryStream(44 + dataLength);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * bitsPerSample / 8);
        writer.Write((short)(channels * bitsPerSample / 8));
        writer.Write(bitsPerSample);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);

        for (var i = 0; i < samples; i++)
        {
            var time = i / (double)sampleRate;
            var attack = Math.Min(1d, time / 0.018d);
            var decay = Math.Exp(-time * 5.2d);
            var firstTone = Math.Sin(2d * Math.PI * 784d * time);
            var secondTone = Math.Sin(2d * Math.PI * 1174.66d * time);
            var sample = (firstTone * 0.46d + secondTone * 0.22d) * attack * decay * 0.72d;
            writer.Write((short)Math.Clamp(sample * short.MaxValue, short.MinValue, short.MaxValue));
        }

        writer.Flush();
        return stream.ToArray();
    }
}
