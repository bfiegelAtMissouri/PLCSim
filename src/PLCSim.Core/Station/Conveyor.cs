// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core.Station;

/// <summary>A part on the conveyor: how far along the belt it is, 0 to 1, and whether it is metal.</summary>
public sealed class ConveyorItem(bool isMetal)
{
    public bool IsMetal { get; } = isMetal;

    public double Position { get; internal set; }
}

/// <summary>
/// A small sorting conveyor: a belt that runs forward or in reverse, an optical sensor at its start that sees every part, an
/// inductive sensor farther along that sees metal ones, and a diverter that sends a part onto a slide while its solenoid is
/// on. Parts that are not diverted go off the end. It needs 24 V between 24V and 0V. Its inputs FWD, REV, and DIV work at
/// +24 V; its sensors put +24 V on OPT and IND, as sensors with PNP outputs do. Its layout and speeds are PLCSim's (GAPS.md).
/// </summary>
public sealed class Conveyor : Part
{
    /// <summary>Where the sensors and the diverter are along the belt.</summary>
    public const double OpticalAt = 0.08, InductiveAt = 0.5, DiverterAt = 0.72;

    /// <summary>Half the length of a part, as a share of the belt.</summary>
    public const double HalfPart = 0.035;

    /// <summary>The time a part takes from one end to the other.</summary>
    public const double SecondsAlong = 5;

    private readonly List<ConveyorItem> items = [];
    private (bool Optical, bool Inductive) seen;

    public Conveyor(string id, string label)
        : base(id, label)
    {
        foreach (var (name, jack) in new[] { ("24V", JackColor.Red), ("0V", JackColor.Black), ("FWD", JackColor.Yellow), ("REV", JackColor.Yellow), ("DIV", JackColor.Yellow),
            ("OPT", JackColor.Blue), ("IND", JackColor.Blue) })
        {
            AddTerminal(name, jack);
        }
    }

    public IReadOnlyList<ConveyorItem> Items => items;

    public bool HasPower { get; private set; }

    /// <summary>1 while the belt runs forward, -1 in reverse, and 0 while it stands. With both inputs on it stands.</summary>
    public int Direction { get; private set; }

    public bool Diverting { get; private set; }

    /// <summary>True while a part is in front of the optical sensor.</summary>
    public bool SeesPart => HasPower && items.Any(item => Math.Abs(item.Position - OpticalAt) < HalfPart);

    /// <summary>True while a metal part is in front of the inductive sensor.</summary>
    public bool SeesMetal => HasPower && items.Any(item => item.IsMetal && Math.Abs(item.Position - InductiveAt) < HalfPart);

    /// <summary>The parts on the slide, and those that went off the end.</summary>
    public (int Metal, int Plastic) OnSlide { get; private set; }

    public (int Metal, int Plastic) OffEnd { get; private set; }

    /// <summary>Puts a part at the start of the belt. Returns false when another part is in the way.</summary>
    public bool Place(bool isMetal)
    {
        if (items.Any(item => item.Position < 2 * HalfPart))
        {
            return false;
        }
        items.Add(new ConveyorItem(isMetal));
        return true;
    }

    public void Clear()
    {
        items.Clear();
        OnSlide = OffEnd = (0, 0);
    }

    public override void Advance(double seconds)
    {
        if (0 == Direction)
        {
            return;
        }
        // Small steps, so that no part jumps past a sensor or the diverter.
        for (double left = seconds; left > 0; left -= 0.01)
        {
            double by = Direction * Math.Min(left, 0.01) / SecondsAlong;
            foreach (var item in items.ToList())
            {
                double was = item.Position;
                item.Position += by;
                if (Diverting && was < DiverterAt && item.Position >= DiverterAt)
                {
                    items.Remove(item);
                    OnSlide = item.IsMetal ? (OnSlide.Metal + 1, OnSlide.Plastic) : (OnSlide.Metal, OnSlide.Plastic + 1);
                }
                else if (item.Position > 1)
                {
                    items.Remove(item);
                    OffEnd = item.IsMetal ? (OffEnd.Metal + 1, OffEnd.Plastic) : (OffEnd.Metal, OffEnd.Plastic + 1);
                }
                else if (item.Position < -HalfPart)
                {
                    items.Remove(item); // off the start, in reverse
                }
            }
        }
    }

    public override IEnumerable<(Terminal, Potential)> Sources()
    {
        if (seen.Optical)
        {
            yield return (Terminal("OPT"), Potential.Plus24);
        }
        if (seen.Inductive)
        {
            yield return (Terminal("IND"), Potential.Plus24);
        }
    }

    public override bool Update(Station station)
    {
        bool On(string name) => HasPower && Potential.Plus24 == station.PotentialOf(Terminal(name));
        HasPower = Potential.Plus24 == station.PotentialOf(Terminal("24V")) && Potential.Zero == station.PotentialOf(Terminal("0V"));
        Direction = (On("FWD") ? 1 : 0) - (On("REV") ? 1 : 0);
        Diverting = On("DIV");
        var now = (SeesPart, SeesMetal);
        bool changed = now != seen;
        seen = now;
        return changed;
    }
}
