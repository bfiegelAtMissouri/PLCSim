// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>What an operand must be, so a rung can be checked before it runs, as Studio 5000 verifies a routine.</summary>
public enum OperandKind
{
    /// <summary>A BOOL tag, BOOL member, or one bit of an integer.</summary>
    Bit,

    /// <summary>A tag of the named structure type (the type is in <see cref="Instruction.StructureType"/>).</summary>
    Structure,

    /// <summary>A number: an immediate value or a numeric tag.</summary>
    Source,

    /// <summary>A numeric tag that receives a result.</summary>
    Destination,

    /// <summary>An immediate value only (a timer's preset and accumulated values in the rung).</summary>
    Immediate,

    /// <summary>An integer: an immediate integer or a SINT, INT, or DINT tag (MEQ's operands).</summary>
    Integer,

    /// <summary>An expression of tags, immediate values, and operators (CPT and CMP).</summary>
    Expression,

    /// <summary>The name of a routine in the same program (JSR).</summary>
    Routine,

    /// <summary>A label name (JMP and LBL).</summary>
    Label,

    /// <summary>A value to pass: an immediate value or a BOOL, number, or structure tag (JSR's input parameters and
    /// RET's return parameters).</summary>
    Parameter,

    /// <summary>A BOOL, number, or structure tag that receives a passed value (JSR's return parameters and SBR's input
    /// parameters).</summary>
    ParameterTag,
}

/// <summary>
/// One ladder instruction's behavior. Each instruction receives the rung-condition-in and returns the
/// rung-condition-out, and has its own prescan behavior, as the Logix 5000 instruction help describes them.
/// </summary>
public abstract class Instruction
{
    public abstract string Mnemonic { get; }

    /// <summary>A short name, as the instruction help titles it ("Examine If Closed").</summary>
    public abstract string Title { get; }

    /// <summary>The operands a new instruction has (each written "?" until entered).</summary>
    public abstract OperandKind[] Operands { get; }

    /// <summary>The operands an instruction with these operand texts must have. Most instructions have a fixed list;
    /// JSR, SBR, and RET take as many parameters as are written.</summary>
    public virtual OperandKind[] OperandsFor(IReadOnlyList<string> texts) => Operands;

    /// <summary>For structure operands: the type they must be.</summary>
    public virtual StructType? StructureType => null;

    /// <summary>True for instructions drawn at the right of a rung (outputs); false for conditions on the left.</summary>
    public virtual bool IsOutput => false;

    /// <summary>Executes the instruction in a normal scan.</summary>
    public abstract bool Execute(ScanContext context, InstructionElement element, bool rungIn);

    /// <summary>The instruction's prescan behavior, done when the controller goes to Run.</summary>
    public virtual void Prescan(ScanContext context, InstructionElement element)
    {
    }
}
