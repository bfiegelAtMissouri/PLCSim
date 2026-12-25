// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.App;

/// <summary>Plays one sound over and over until it is stopped. Each host has its own way to do that.</summary>
public interface ISpeaker
{
    void Start();

    void Stop();
}

/// <summary>The computer's speaker, which a station's buzzers use. Without a <see cref="Speaker"/> (the host has none, or
/// it failed) the buzzers are only drawn.</summary>
public static class Sounder
{
    private const int SamplesPerSecond = 22_050;

    /// <summary>The samples in one period of the tone, about 2200 Hz, near that of a panel buzzer.</summary>
    private const int Period = 10;

    /// <summary>Set by the host before Avalonia starts.</summary>
    public static ISpeaker? Speaker { get; set; }

    /// <summary>Turns the buzzer's sound on or off.</summary>
    public static void Sound(bool on)
    {
        try
        {
            if (on)
            {
                Speaker?.Start();
            }
            else
            {
                Speaker?.Stop();
            }
        }
        catch (Exception exception)
        {
            // A computer that cannot play a sound still simulates.
            CrashLog.Note($"no sound: {exception.Message}");
            Speaker = null;
        }
    }

    /// <summary>The buzzer's tone as a WAV file: four seconds of whole periods, so that it repeats without a click.</summary>
    public static byte[] Tone()
    {
        const int Count = SamplesPerSecond * 4;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + 2 * Count);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write((short)1); // one channel
        writer.Write(SamplesPerSecond);
        writer.Write(2 * SamplesPerSecond);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(2 * Count);
        for (int i = 0; i < Count; ++i)
        {
            double angle = 2 * Math.PI * (i % Period) / Period;
            writer.Write((short)(5000 * (Math.Sin(angle) + Math.Sin(3 * angle) / 3)));
        }
        writer.Flush();
        return stream.ToArray();
    }
}
