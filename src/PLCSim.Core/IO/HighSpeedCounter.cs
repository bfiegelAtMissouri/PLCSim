// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core.IO;

/// <summary>
/// The counter of a 2080-MOT-HSC, the high-speed counter plug-in module of a Micro800 (2080-UM004, chapter 4). A program sets
/// it up and starts it with the block RA_HSCPlugIn. It counts between scans, and loses its count when the controller loses
/// power. Its modes: 0 counts A up; 2 counts A up, or down while B is on; 4 counts A up and B down; 6, 8, and 10 count an
/// encoder's cycles (X1), all four edges (X4), and A's two edges (X2); 12 counts A down.
/// </summary>
public sealed class HighSpeedCounter
{
    /// <summary>The filters, by their number: none, and then from 250 kHz down (2080-UM004, RA_HSCPlugIn).</summary>
    public static readonly double[] Filters = [0, 250_000, 200_000, 80_000, 40_000, 13_300, 10_000, 4000, 2000, 1000, 500, 250, 125, 62.5, 31.25];

    /// <summary>The time over which the block works out the rate.</summary>
    public const double RateSeconds = 0.010;

    private readonly PulseInputs inputs = new();
    private int mode;
    private double sampled;
    private long atSample;

    public bool IsCounting { get; private set; }

    public long Accumulator { get; private set; }

    /// <summary>Counts each second, negative while it counts down.</summary>
    public double Rate { get; private set; }

    public bool IsOn(int input) => inputs.IsOn(input);

    public static bool IsMode(long mode) => mode is >= 0 and <= 12 && 0 == mode % 2;

    /// <summary>Sets the counter up, stopped at 0.</summary>
    public void Initialize(int newMode, int filter)
    {
        mode = newMode;
        inputs.FilterHertz = Filters[filter];
        Clear();
    }

    public void Start() => IsCounting = true;

    public void Stop()
    {
        IsCounting = false;
        Rate = 0;
    }

    /// <summary>Stops the counter at 0, as a loss of power does.</summary>
    public void Clear()
    {
        Stop();
        Accumulator = atSample = 0;
        sampled = 0;
    }

    internal void Count(double seconds, IReadOnlyList<(bool, List<(double, bool)>)> signals)
    {
        inputs.Step(seconds, signals, (input, _) =>
        {
            if (IsCounting)
            {
                Accumulator += CountFor(input);
            }
        });
        sampled += seconds;
        if (sampled >= RateSeconds - 1e-9)
        {
            Rate = IsCounting ? (Accumulator - atSample) / sampled : 0;
            atSample = Accumulator;
            sampled = 0;
        }
    }

    private int CountFor(int input)
    {
        bool rising = inputs.IsOnAfterFilter(input);
        return mode switch
        {
            6 => inputs.QuadratureCount(input, 1),
            8 => inputs.QuadratureCount(input, 4),
            10 => inputs.QuadratureCount(input, 2),
            4 => !rising ? 0 : PulseInputs.A == input ? 1 : PulseInputs.B == input ? -1 : 0,
            _ => !rising || PulseInputs.A != input ? 0 : 12 == mode || (2 == mode && inputs.IsOnAfterFilter(PulseInputs.B)) ? -1 : 1,
        };
    }
}
