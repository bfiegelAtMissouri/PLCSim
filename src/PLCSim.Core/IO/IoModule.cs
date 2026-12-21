// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;

namespace PLCSim.Core.IO;

/// <summary>
/// An I/O module. Logix I/O is not tied to the scan: each module sends its inputs to the controller's input tag,
/// and receives the output tag, at its requested packet interval (RPI), so an input tag can change in the middle of
/// a scan. PLCSim updates each module at its own RPI on the simulated clock.
/// </summary>
public abstract class IoModule
{
    protected IoModule(string name, string catalog, int slot, long rpiMicroseconds)
    {
        Name = name;
        Catalog = catalog;
        Slot = slot;
        RpiMicroseconds = rpiMicroseconds;
    }

    /// <summary>The module's name in the I/O configuration ("Embedded Discrete_IO").</summary>
    public string Name { get; }

    /// <summary>The catalog number, or a description for a module that is part of the controller.</summary>
    public string Catalog { get; }

    public int Slot { get; }

    /// <summary>True for a module on the controller's expansion bus (POINT I/O); false for the embedded I/O.</summary>
    public virtual bool IsExpansion => false;

    public long RpiMicroseconds { get; set; }

    /// <summary>When the module next exchanges data with the controller.</summary>
    public long NextUpdate { get; private set; }

    /// <summary>The tag the controller reads the module's inputs from (Local:1:I).</summary>
    public abstract Tag InputTag { get; }

    /// <summary>The tag the controller writes the module's outputs to (Local:1:O), or null for an input module.</summary>
    public virtual Tag? OutputTag => null;

    /// <summary>Raised when the module's field outputs change.</summary>
    public event Action? OutputsChanged;

    /// <summary>The controller's clock, in microseconds, at the exchange in progress.</summary>
    protected long Now { get; private set; }

    internal void Update(Controller controller, bool running)
    {
        Now = controller.Now;
        Exchange(running);
        NextUpdate = controller.Now + Math.Max(1, RpiMicroseconds);
    }

    internal void UpdateOutputs(Controller controller, bool running)
    {
        Now = controller.Now;
        Exchange(running);
    }

    /// <summary>Sends the output tag to the module now, as an IOT instruction does, without waiting for the RPI.</summary>
    internal void SendOutputs(Controller controller)
    {
        Now = controller.Now;
        ExchangeOutputs(true);
    }

    private void Exchange(bool running)
    {
        ExchangeInputs();
        ExchangeOutputs(running);
    }

    /// <summary>Copies the field inputs to the input tag.</summary>
    protected abstract void ExchangeInputs();

    /// <summary>Copies the output tag to the field outputs (turned off when the controller is not in Run).</summary>
    protected virtual void ExchangeOutputs(bool running)
    {
    }

    protected void RaiseOutputsChanged() => OutputsChanged?.Invoke();
}

/// <summary>
/// Discrete inputs and outputs: the field side is a set of bits that the lab hardware (switches, sensors, lights)
/// reads and writes; the controller side is the module's I/O tags.
/// </summary>
public class DiscreteModule : IoModule
{
    private readonly Tag inputTag;
    private readonly Tag? outputTag;
    private readonly DataRef inputData;
    private readonly DataRef? outputData;

    public DiscreteModule(string name, string catalog, int slot, int inputs, int outputs, long rpiMicroseconds)
        : base(name, catalog, slot, rpiMicroseconds)
    {
        FieldInputs = new bool[inputs];
        FieldOutputs = new bool[outputs];
        // The embedded discrete I/O's tags, as a project exported from a lab 1769-L16ER shows them: the input tag
        // (AB:Embedded_DiscreteIO:I:0) holds a Fault DINT and a Data INT whose bits are the points, and the output tag
        // (AB:Embedded_DiscreteIO:O:0) a Data INT. Its configuration tag (Local:1:C, input filter times and the
        // outputs' fault and program modes) is not modeled (GAPS.md).
        var inputType = new StructType("AB:Embedded_DiscreteIO:I:0", 8, new Member[]
        {
            new("Fault", AtomicType.Dint, 0),
            new("Data", AtomicType.Int, 4),
        });
        inputTag = new Tag(inputType, 0, $"Local:{slot}:I");
        inputData = inputTag.Ref.Member("Data")!.Value;
        if (outputs > 0)
        {
            var outputType = new StructType("AB:Embedded_DiscreteIO:O:0", 4, new Member[]
            {
                new("Data", AtomicType.Int, 0),
            });
            outputTag = new Tag(outputType, 0, $"Local:{slot}:O");
            outputData = outputTag.Ref.Member("Data")!.Value;
        }
    }

    public override Tag InputTag => inputTag;

    public override Tag? OutputTag => outputTag;

    /// <summary>The voltage at each input terminal: true for on.</summary>
    public bool[] FieldInputs { get; }

    /// <summary>Each output terminal: true for on.</summary>
    public bool[] FieldOutputs { get; }

    protected override void ExchangeInputs()
    {
        long bits = 0;
        for (int i = 0; i < FieldInputs.Length; ++i)
        {
            if (FieldInputs[i])
            {
                bits |= 1L << i;
            }
        }
        inputData.SetInteger(bits);
    }

    protected override void ExchangeOutputs(bool running)
    {
        if (null == outputData)
        {
            return;
        }
        long output = running ? outputData.Value.GetInteger() : 0;
        bool changed = false;
        for (int i = 0; i < FieldOutputs.Length; ++i)
        {
            bool on = 0 != ((output >> i) & 1);
            changed |= on != FieldOutputs[i];
            FieldOutputs[i] = on;
        }
        if (changed)
        {
            RaiseOutputsChanged();
        }
    }
}
