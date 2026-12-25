// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.IO;

namespace PLCSim.Core.Station;

/// <summary>The state of a net in the 24 V DC control circuit.</summary>
public enum Potential
{
    /// <summary>Connected to nothing that sets a voltage.</summary>
    Floating,

    /// <summary>At +24 V.</summary>
    Plus24,

    /// <summary>At 0 V (the supply's negative, the common).</summary>
    Zero,

    /// <summary>Connected to both +24 V and 0 V: a short circuit.</summary>
    Short,
}

/// <summary>The color of a banana jack, as on the lab's panels and modules.</summary>
public enum JackColor
{
    None,
    Red,
    Black,
    Yellow,
    Blue,
    White,
    Green,

    /// <summary>A screw terminal on a controller, which students wire.</summary>
    Screw,
}

/// <summary>A connection point on a part: a banana jack students patch, or a terminal wired at the station.</summary>
public sealed class Terminal(Part part, string name, JackColor jack = JackColor.None)
{
    public Part Part { get; } = part;

    public string Name { get; } = name;

    /// <summary>The jack's color, or None for a terminal that is wired, not patched.</summary>
    public JackColor Jack { get; } = jack;

    public bool IsJack => JackColor.None != Jack;

    public override string ToString() => $"{Part.Id}.{Name}";
}

/// <summary>A wire between two terminals: a patch lead a student adds, or wiring that is part of the station.</summary>
public sealed record Wire(Terminal From, Terminal To, bool IsPatchLead);

/// <summary>
/// A part of the station: a supply, a switch, a light, a relay, or the controller's I/O terminals. A part may connect
/// its terminals to each other (a closed contact), set a terminal's potential (a supply, a controller output that
/// is on), and change its state from the potentials it sees (a light, a relay coil, a controller input).
/// </summary>
public abstract class Part
{
    private readonly List<Terminal> terminals = [];

    protected Part(string id, string label)
    {
        Id = id;
        Label = label;
    }

    /// <summary>A name unique in the station ("PB1", "K1").</summary>
    public string Id { get; }

    /// <summary>The name printed on the panel ("DI 2", "L1").</summary>
    public string Label { get; }

    public IReadOnlyList<Terminal> Terminals => terminals;

    /// <summary>The parts inside this one, which come and go with it.</summary>
    public virtual IReadOnlyList<Part> Inside => [];

    public Terminal Terminal(string name) =>
        terminals.FirstOrDefault(t => t.Name == name) ?? throw new ArgumentException($"{Id} has no terminal {name}.");

    protected Terminal AddTerminal(string name, JackColor jack = JackColor.None)
    {
        var terminal = new Terminal(this, name, jack);
        terminals.Add(terminal);
        return terminal;
    }

    /// <summary>The terminal pairs the part connects inside itself now (closed contacts).</summary>
    public virtual IEnumerable<(Terminal, Terminal)> Connections() => [];

    /// <summary>The potentials the part sets now.</summary>
    public virtual IEnumerable<(Terminal, Potential)> Sources() => [];

    /// <summary>The voltages the part sets between the supply's rails now (an analog output, a potentiometer's middle).</summary>
    public virtual IEnumerable<(Terminal, double)> Voltages() => [];

    /// <summary>Whether the part makes or counts pulses, which are shorter than a frame of the display.</summary>
    public virtual bool HasPulses => false;

    /// <summary>The repeating signals the part put on its terminals in the last step.</summary>
    public virtual IEnumerable<(Terminal, PulseTrain)> Pulses() => [];

    /// <summary>Choices made for the part that a project saves, as one word, or empty when it has none.</summary>
    public virtual string Settings { get => ""; set { } }

    /// <summary>Whether the station has what the part belongs to, such as the controller a module plugs into.</summary>
    internal virtual bool MayStand(Station station) => true;

    /// <summary>Connects the part to a controller of the station, when it is added.</summary>
    internal virtual void Attach(Station station)
    {
    }

    /// <summary>Why the part cannot be removed now, or null.</summary>
    internal virtual string? WhyNotRemove() => null;

    /// <summary>Whether the part goes when another one is removed.</summary>
    internal virtual bool GoesWith(Part removed) => false;

    /// <summary>Takes the part off its controller, when it is removed.</summary>
    internal virtual void Detach(Station station)
    {
    }

    /// <summary>Counts the pulses of a step that is just over.</summary>
    internal virtual void Count(Station station, double seconds)
    {
    }

    /// <summary>Moves the part on by a time (a conveyor's belt).</summary>
    public virtual void Advance(double seconds)
    {
    }

    /// <summary>Updates the part from the potentials just solved. Returns true when the change alters the part's
    /// connections or sources, so the circuit must be solved again (a relay that picks up).</summary>
    public virtual bool Update(Station station) => false;
}

/// <summary>
/// A station: its parts and the wires between them. <see cref="Solve"/> finds the nets (terminals joined by wires
/// and closed contacts), gives each net its potential, and updates the parts, repeating while relays change state.
/// The model is of 24 V DC control logic: a net is at +24 V, at 0 V, floating, or shorted; currents and voltage drops
/// are not modeled.
/// </summary>
public sealed class Station
{
    private readonly Dictionary<Terminal, Potential> potentials = [];
    private readonly Dictionary<Terminal, double> voltages = [];
    private readonly List<AddedPart> added = [];
    private readonly Dictionary<Terminal, Terminal> nets = [];
    private readonly Dictionary<Terminal, PulseTrain> pulses = [];

    public List<Part> Parts { get; } = [];

    public List<Wire> Wires { get; } = [];

    /// <summary>The lab station's own controller, which takes POINT I/O modules, or null on a bench.</summary>
    public Controller? LogixController { get; init; }

    /// <summary>The parts a student added.</summary>
    public IReadOnlyList<AddedPart> Added => added;

    /// <summary>The Micro820 controllers a student added.</summary>
    public IEnumerable<Micro820Terminals> Micro820s => Parts.OfType<Micro820Terminals>();

    /// <summary>Adds a part a student chose, with the first free name for its kind unless one is given.</summary>
    public AddedPart AddPart(PartKind kind, double x, double y, string? id = null)
    {
        if (null == id && kind.WhyNot(this) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }
        id ??= kind.NextName?.Invoke(this);
        for (int i = 1; null == id; ++i)
        {
            string free = $"{kind.Prefix}{i}";
            id = IsFree(free) ? free : null;
        }
        var made = kind.Create(id);
        if (!made.MayStand(this))
        {
            throw new ArgumentException($"{id} belongs to a controller that is not there.");
        }
        var part = new AddedPart(kind, Add(made), x, y);
        made.Attach(this);
        foreach (var inside in part.Part.Inside)
        {
            Add(inside);
        }
        added.Add(part);
        return part;
    }

    /// <summary>Whether a new part can have a name: no part has it, nor a name that starts with it, as the parts inside it would.</summary>
    public bool IsFree(string id) => !Parts.Any(p => p.Id == id || p.Id.StartsWith(id + "_", StringComparison.Ordinal));

    /// <summary>Why a part cannot be removed now, or null when it can.</summary>
    public static string? WhyNotRemove(AddedPart part) => part.Part.WhyNotRemove();

    /// <summary>Removes a part a student added, with the leads to it and the modules plugged into it.</summary>
    public void RemovePart(AddedPart part)
    {
        if (added.Contains(part))
        {
            foreach (var pluggedIn in added.Where(other => other.Part.GoesWith(part.Part)).ToList())
            {
                RemovePart(pluggedIn);
            }
            part.Part.Detach(this);
            added.Remove(part);
            foreach (var gone in part.Part.Inside.Append(part.Part))
            {
                Parts.Remove(gone);
                Wires.RemoveAll(wire => ReferenceEquals(gone, wire.From.Part) || ReferenceEquals(gone, wire.To.Part));
            }
        }
    }

    /// <summary>True when the last solve found a net shorted between +24 V and 0 V.</summary>
    public bool HasShort { get; private set; }

    /// <summary>True when the last solve stopped because relays kept changing (a circuit that oscillates).</summary>
    public bool Unstable { get; private set; }

    public T Add<T>(T part) where T : Part
    {
        if (Parts.Any(p => p.Id == part.Id))
        {
            throw new ArgumentException($"The station already has a part {part.Id}.");
        }
        Parts.Add(part);
        return part;
    }

    public Part Part(string id) => Parts.FirstOrDefault(p => p.Id == id) ?? throw new ArgumentException($"No part {id}.");

    /// <summary>Wires two terminals as part of the station (not a patch lead).</summary>
    public void Wire(Terminal from, Terminal to) => Wires.Add(new Wire(from, to, false));

    /// <summary>Adds a patch lead between two jacks.</summary>
    public Wire Patch(Terminal from, Terminal to)
    {
        if (!from.IsJack || !to.IsJack || ReferenceEquals(from, to))
        {
            throw new ArgumentException("A patch lead goes between two different jacks.");
        }
        var wire = new Wire(from, to, true);
        Wires.Add(wire);
        return wire;
    }

    /// <summary>The patch leads, each as its two jacks written as part and terminal ("TB.24V", "LV1_PB1.A").</summary>
    public IEnumerable<(string From, string To)> PatchLeads =>
        Wires.Where(wire => wire.IsPatchLead).Select(wire => (wire.From.ToString(), wire.To.ToString()));

    /// <summary>Adds a patch lead between two jacks named as <see cref="PatchLeads"/> gives them. Returns false when
    /// the station has no such jacks.</summary>
    public bool TryPatch(string from, string to)
    {
        var jacks = Parts.SelectMany(part => part.Terminals).Where(terminal => terminal.IsJack).ToList();
        var a = jacks.FirstOrDefault(jack => jack.ToString() == from);
        var b = jacks.FirstOrDefault(jack => jack.ToString() == to);
        if (null == a || null == b || ReferenceEquals(a, b))
        {
            return false;
        }
        Patch(a, b);
        return true;
    }

    public Potential PotentialOf(Terminal terminal) => potentials.GetValueOrDefault(terminal);

    /// <summary>The repeating signal at a terminal, or null when it has none.</summary>
    public PulseTrain? PulsesAt(Terminal terminal) =>
        pulses.Count > 0 && nets.TryGetValue(terminal, out var net) && pulses.TryGetValue(net, out var train) ? train : null;

    /// <summary>Gathers the signals the parts make now. Of two on one net, the first one stands.</summary>
    private void FindPulses()
    {
        pulses.Clear();
        foreach (var (from, train) in Parts.SelectMany(part => part.Pulses()))
        {
            if (nets.TryGetValue(from, out var net))
            {
                pulses.TryAdd(net, train);
            }
        }
    }

    /// <summary>The share of the time a terminal is at +24 V, 0 to 1: what a motor, a lamp, or a heater makes of an output that
    /// switches faster than it can follow.</summary>
    public double ShareOn(Terminal terminal) => PotentialOf(terminal) is Potential.Zero or Potential.Short ? 0
        : PulsesAt(terminal) is { } train ? train.Width : Potential.Plus24 == PotentialOf(terminal) ? 1 : 0;

    /// <summary>The voltage at a terminal against the supply's 0 V, or null when nothing sets one.</summary>
    public double? VoltsAt(Terminal terminal) => PotentialOf(terminal) switch
    {
        Potential.Plus24 => 24,
        Potential.Zero => 0,
        Potential.Short => null,
        _ => voltages.TryGetValue(terminal, out double volts) ? volts : null,
    };

    /// <summary>Moves the parts that work over time on by a time.</summary>
    public void Advance(double seconds) => Parts.ForEach(part => part.Advance(seconds));

    /// <summary>
    /// Runs the station and its controllers together for a time: the circuit is solved, each controller runs, and the parts
    /// move. With parts that make or count pulses it does so in steps of 1 ms, or of longer ones when that would take more than
    /// <paramref name="mostSteps"/>, so that the controllers see each pulse, and the parts each one from a controller.
    /// </summary>
    /// <returns>The number of steps.</returns>
    public int Run(IReadOnlyList<Controller> controllers, long microseconds, int mostSteps = int.MaxValue)
    {
        int steps = Parts.Any(part => part.HasPulses) ? (int)Math.Clamp((microseconds + 999) / 1000, 1, Math.Max(1, mostSteps)) : 1;
        long done = 0;
        for (int i = 1; i <= steps; ++i)
        {
            long step = microseconds * i / steps - done;
            done += step;
            Solve();
            foreach (var controller in controllers)
            {
                controller.Advance(step);
            }
            Solve(); // the outputs reach the parts before they move
            Advance(step / 1_000_000.0);
            FindPulses();
            foreach (var part in Parts)
            {
                part.Count(this, step / 1_000_000.0);
            }
        }
        Solve();
        return steps;
    }

    /// <summary>Solves the circuit and updates the parts.</summary>
    public void Solve()
    {
        Unstable = true;
        for (int pass = 0; pass < 20; ++pass)
        {
            SolveNets();
            bool changed = false;
            foreach (var part in Parts)
            {
                changed |= part.Update(this);
            }
            if (!changed)
            {
                Unstable = false;
                return;
            }
        }
    }

    private void SolveNets()
    {
        var parent = new Dictionary<Terminal, Terminal>();
        Terminal Find(Terminal t)
        {
            while (parent.TryGetValue(t, out var p) && !ReferenceEquals(p, t))
            {
                t = p;
            }
            return t;
        }
        void Union(Terminal a, Terminal b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (!ReferenceEquals(ra, rb))
            {
                parent[ra] = rb;
            }
        }
        foreach (var terminal in Parts.SelectMany(p => p.Terminals))
        {
            parent[terminal] = terminal;
        }
        foreach (var wire in Wires)
        {
            Union(wire.From, wire.To);
        }
        foreach (var (a, b) in Parts.SelectMany(p => p.Connections()))
        {
            Union(a, b);
        }
        var netPotential = new Dictionary<Terminal, Potential>();
        foreach (var (terminal, potential) in Parts.SelectMany(p => p.Sources()))
        {
            var root = Find(terminal);
            var now = netPotential.GetValueOrDefault(root);
            netPotential[root] = Potential.Floating == now || now == potential ? potential : Potential.Short;
        }
        potentials.Clear();
        HasShort = netPotential.Values.Any(p => Potential.Short == p);
        nets.Clear();
        foreach (var terminal in parent.Keys)
        {
            var net = Find(terminal);
            nets[terminal] = net;
            potentials[terminal] = netPotential.GetValueOrDefault(net);
        }
        FindPulses();
        // A net on one of the supply's rails stays there; of two voltages on another net, the first one stands.
        var netVolts = new Dictionary<Terminal, double>();
        foreach (var (terminal, volts) in Parts.SelectMany(p => p.Voltages()))
        {
            netVolts.TryAdd(Find(terminal), volts);
        }
        voltages.Clear();
        foreach (var terminal in 0 == netVolts.Count ? [] : parent.Keys.ToList())
        {
            if (netVolts.TryGetValue(Find(terminal), out double volts))
            {
                voltages[terminal] = volts;
            }
        }
    }
}
