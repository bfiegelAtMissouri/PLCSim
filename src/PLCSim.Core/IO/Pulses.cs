// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core.IO;

/// <summary>
/// A signal that repeats, over one step of the simulation: an encoder's output as its shaft turns, or an output that switches
/// at a set frequency. The place in it goes evenly from <paramref name="From"/> to <paramref name="To"/>, counted in cycles;
/// the signal is on for the share <paramref name="Width"/> of each cycle, from <paramref name="Start"/> on. A counter module
/// takes every edge from it, also those too fast for a controller's ordinary inputs to see.
/// </summary>
public readonly record struct PulseTrain(double From, double To, double Start, double Width)
{
    public bool IsOnAt(double place)
    {
        double along = place - Start;
        return along - Math.Floor(along) < Width;
    }

    /// <summary>The changes during the step, in order: when, as a share of the step, and what the signal is then.</summary>
    public List<(double At, bool On)> Edges()
    {
        var edges = new List<(double At, bool On)>();
        double distance = To - From;
        if (0 == distance || Width is <= 0 or >= 1)
        {
            return edges;
        }
        foreach (var (offset, on) in new[] { (Start, distance > 0), (Start + Width, distance < 0) })
        {
            // Going up, an edge at the end of the step belongs to it; going down, one at its beginning does.
            double low = Math.Min(From, To) - offset, high = Math.Max(From, To) - offset;
            for (double n = Math.Floor(low) + 1; n <= Math.Floor(high); ++n)
            {
                edges.Add((Math.Clamp((n + offset - From) / distance, 0, 1), on));
            }
        }
        edges.Sort((a, b) => a.At.CompareTo(b.At));
        return edges;
    }
}

/// <summary>
/// The A, B, and Z inputs of a counter module with their noise filters. A filter passes on a change only when the input has
/// kept it for half of a cycle of the filter's frequency, so a signal faster than the filter does not come through.
/// </summary>
public sealed class PulseInputs
{
    public const int A = 0, B = 1, Z = 2, Count = 3;

    private readonly bool[] raw = new bool[Count];
    private readonly bool[] filtered = new bool[Count];
    private readonly double?[] due = new double?[Count];

    /// <summary>The filter's frequency in hertz, or 0 for none.</summary>
    public double FilterHertz { get; set; }

    /// <summary>Whether an input's circuit is on.</summary>
    public bool IsOn(int input) => raw[input];

    /// <summary>Whether an input is on after its filter.</summary>
    public bool IsOnAfterFilter(int input) => filtered[input];

    /// <summary>Takes the inputs through a step, and reports each change that passes the filters, in the order they happen:
    /// the input, and when in the step, in seconds.</summary>
    /// <param name="seconds">The length of the step.</param>
    /// <param name="signals">Each input's signal: whether it is on at the start, and its changes as shares of the step.</param>
    /// <param name="changed">What to do at each change.</param>
    public void Step(double seconds, IReadOnlyList<(bool OnAtStart, List<(double At, bool On)> Edges)> signals, Action<int, double> changed)
    {
        double delay = FilterHertz > 0 ? 0.5 / FilterHertz : 0;
        var changes = new List<(double Time, int Input, bool On)>();
        for (int i = 0; i < Count; ++i)
        {
            changes.Add((0, i, signals[i].OnAtStart));
            foreach (var (at, on) in signals[i].Edges)
            {
                changes.Add((at * seconds, i, on));
            }
        }
        foreach (var (time, input, on) in changes.OrderBy(change => change.Time))
        {
            Pass(time, changed);
            if (on == raw[input])
            {
                continue;
            }
            raw[input] = on;
            due[input] = on == filtered[input] ? null : time + delay;
            if (0 == delay)
            {
                Pass(time, changed);
            }
        }
        Pass(seconds, changed);
        for (int i = 0; i < Count; ++i)
        {
            due[i] -= seconds;
        }
    }

    /// <summary>Lets through the changes that have lasted long enough by a time.</summary>
    private void Pass(double time, Action<int, double> changed)
    {
        while (true)
        {
            int next = -1;
            for (int i = 0; i < Count; ++i)
            {
                if (due[i] <= time && (next < 0 || due[i] < due[next]))
                {
                    next = i;
                }
            }
            if (next < 0)
            {
                return;
            }
            double when = due[next]!.Value;
            due[next] = null;
            filtered[next] = raw[next];
            changed(next, Math.Max(0, when));
        }
    }

    /// <summary>
    /// What a change of A or B counts for with an encoder: 1 when A leads B, -1 when B leads A. X1 counts one edge of A in each
    /// cycle, X2 both of A's edges, and X4 all four (1734-UM006, Encoder Mode; 2080-UM004, Quadrature Counter).
    /// </summary>
    public int QuadratureCount(int input, int multiplier)
    {
        bool a = filtered[A], b = filtered[B];
        return input switch
        {
            A when 1 == multiplier => b ? 0 : a ? 1 : -1,
            A => a == b ? -1 : 1,
            B when 4 == multiplier => a == b ? 1 : -1,
            _ => 0,
        };
    }
}
