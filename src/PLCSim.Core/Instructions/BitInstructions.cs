// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>XIC: rung-condition-out is true when rung-condition-in is true and the bit is 1.</summary>
public sealed class Xic : Instruction
{
    public override string Mnemonic => "XIC";
    public override string Title => "Examine If Closed";
    public override OperandKind[] Operands => [OperandKind.Bit];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn) =>
        rungIn && context.GetBool(element.Operands[0]);
}

/// <summary>XIO: rung-condition-out is true when rung-condition-in is true and the bit is 0.</summary>
public sealed class Xio : Instruction
{
    public override string Mnemonic => "XIO";
    public override string Title => "Examine If Open";
    public override OperandKind[] Operands => [OperandKind.Bit];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn) =>
        rungIn && !context.GetBool(element.Operands[0]);
}

/// <summary>OTE: writes rung-condition-in to the bit; prescan clears the bit.</summary>
public sealed class Ote : Instruction
{
    public override string Mnemonic => "OTE";
    public override string Title => "Output Energize";
    public override OperandKind[] Operands => [OperandKind.Bit];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        context.Resolve(element.Operands[0]).SetBool(rungIn);
        return rungIn;
    }

    public override void Prescan(ScanContext context, InstructionElement element) =>
        context.Resolve(element.Operands[0]).SetBool(false);
}

/// <summary>OTL: sets the bit when rung-condition-in is true; otherwise leaves it. Prescan does nothing.</summary>
public sealed class Otl : Instruction
{
    public override string Mnemonic => "OTL";
    public override string Title => "Output Latch";
    public override OperandKind[] Operands => [OperandKind.Bit];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            context.Resolve(element.Operands[0]).SetBool(true);
        }
        return rungIn;
    }
}

/// <summary>OTU: clears the bit when rung-condition-in is true; otherwise leaves it. Prescan does nothing.</summary>
public sealed class Otu : Instruction
{
    public override string Mnemonic => "OTU";
    public override string Title => "Output Unlatch";
    public override OperandKind[] Operands => [OperandKind.Bit];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            context.Resolve(element.Operands[0]).SetBool(false);
        }
        return rungIn;
    }
}

/// <summary>
/// ONS: rung-condition-out is true for one scan when rung-condition-in goes from false to true. The storage bit
/// remembers the last rung-condition-in; prescan sets it, so a rung that is true when the controller goes to Run
/// does not fire.
/// </summary>
public sealed class Ons : Instruction
{
    public override string Mnemonic => "ONS";
    public override string Title => "One Shot";
    public override OperandKind[] Operands => [OperandKind.Bit];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var storage = context.Resolve(element.Operands[0]);
        bool was = storage.GetBool();
        storage.SetBool(rungIn);
        return rungIn && !was;
    }

    public override void Prescan(ScanContext context, InstructionElement element) =>
        context.Resolve(element.Operands[0]).SetBool(true);
}

/// <summary>
/// OSR (Storage, Output): sets the output bit for one scan when rung-condition-in goes from false to true.
/// Rung-condition-out is rung-condition-in. Prescan sets the storage bit and clears the output bit.
/// </summary>
public sealed class Osr : Instruction
{
    public override string Mnemonic => "OSR";
    public override string Title => "One Shot Rising";
    public override OperandKind[] Operands => [OperandKind.Bit, OperandKind.Bit];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var storage = context.Resolve(element.Operands[0]);
        bool was = storage.GetBool();
        context.Resolve(element.Operands[1]).SetBool(rungIn && !was);
        storage.SetBool(rungIn);
        return rungIn;
    }

    public override void Prescan(ScanContext context, InstructionElement element)
    {
        context.Resolve(element.Operands[0]).SetBool(true);
        context.Resolve(element.Operands[1]).SetBool(false);
    }
}

/// <summary>
/// OSF (Storage, Output): sets the output bit for one scan when rung-condition-in goes from true to false.
/// Rung-condition-out is rung-condition-in. Prescan clears both bits.
/// </summary>
public sealed class Osf : Instruction
{
    public override string Mnemonic => "OSF";
    public override string Title => "One Shot Falling";
    public override OperandKind[] Operands => [OperandKind.Bit, OperandKind.Bit];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var storage = context.Resolve(element.Operands[0]);
        bool was = storage.GetBool();
        context.Resolve(element.Operands[1]).SetBool(!rungIn && was);
        storage.SetBool(rungIn);
        return rungIn;
    }

    public override void Prescan(ScanContext context, InstructionElement element)
    {
        context.Resolve(element.Operands[0]).SetBool(false);
        context.Resolve(element.Operands[1]).SetBool(false);
    }
}

/// <summary>NOP: no operation; rung-condition-out is rung-condition-in.</summary>
public sealed class Nop : Instruction
{
    public override string Mnemonic => "NOP";
    public override string Title => "No Operation";
    public override OperandKind[] Operands => [];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn) => rungIn;
}

/// <summary>AFI: rung-condition-out is always false (used to disable a rung while testing).</summary>
public sealed class Afi : Instruction
{
    public override string Mnemonic => "AFI";
    public override string Title => "Always False";
    public override OperandKind[] Operands => [];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn) => false;
}
