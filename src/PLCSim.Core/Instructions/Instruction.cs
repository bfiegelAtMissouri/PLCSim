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

    /// <summary>A SINT, INT, or DINT tag that receives a result (the logical and BCD instructions' Dest).</summary>
    IntegerTag,

    /// <summary>An element of a DINT array, the first of those the instruction works on (the Array of BSL, BSR, SQI,
    /// SQO, and SQL), written with its index: Bits[0].</summary>
    Array,

    /// <summary>Any tag, element, or member: a number, a structure, or an element of an array (COP's and FLL's
    /// Source and Dest).</summary>
    AnyTag,

    /// <summary>An element of a SINT, INT, DINT, REAL, or structure array, the first of those the instruction works
    /// on (the FIFO of FFL and FFU, the LIFO of LFL and LFU), written with its index: Queue[0].</summary>
    AnyArray,

    /// <summary>An array tag, or an element of one (SIZE's Source): Values or Values[0].</summary>
    ArrayTag,

    /// <summary>What a Micro800 COP copies from: a variable or element of a single value or a STRING, or a whole array by its
    /// name.</summary>
    CopySource,

    /// <summary>What a Micro800 COP copies to, which must be one a program can write.</summary>
    CopyTarget,

    /// <summary>One of a list of words (SWPB's Order Mode); the words are in <see cref="Instruction.Choices"/>.</summary>
    Choice,

    /// <summary>How FAL and FSC spread their work over scans: ALL, INC, or a number of elements for each scan.</summary>
    Mode,

    /// <summary>The class, instance, or attribute name of a system object (GSV and SSV).</summary>
    SystemName,

    /// <summary>A STRING tag, element, or member.</summary>
    String,

    /// <summary>A number, or a STRING tag to compare with another (EQ, NE, LT, LE, GT, and GE).</summary>
    SourceOrString,

    /// <summary>The output tag of an I/O module, such as Local:1:O (IOT).</summary>
    OutputTag,

    /// <summary>The name of a task (EVENT).</summary>
    TaskName,

    /// <summary>A BOOL tag, a bit, 0, or 1 (a BOOL Input parameter of an Add-On Instruction).</summary>
    BitSource,

    /// <summary>A tag of the type of an Add-On Instruction's InOut parameter; an array is named without an
    /// index.</summary>
    Reference,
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

    /// <summary>What the instruction's box has at its top: the mnemonic, or for a Micro800 operator its symbol.</summary>
    public virtual string BoxTitle => Mnemonic;

    /// <summary>The names the box shows for its operands, or null where the display knows them.</summary>
    public virtual string[]? OperandLabels => null;

    /// <summary>Members of the instruction's structure that the box shows below its operands (a Micro800 timer's ET).</summary>
    public virtual (string Label, string Member)[] ShownMembers => [];

    /// <summary>True for an operand that may be left as "?" (an output of a Micro800 block with no variable).</summary>
    public virtual bool IsOptional(int operand) => false;

    /// <summary>The operands a new instruction has (each written "?" until entered).</summary>
    public abstract OperandKind[] Operands { get; }

    /// <summary>The operands an instruction with these operand texts must have. Most instructions have a fixed list;
    /// JSR, SBR, and RET take as many parameters as are written.</summary>
    public virtual OperandKind[] OperandsFor(IReadOnlyList<string> texts) => Operands;

    /// <summary>For a <see cref="OperandKind.Choice"/> operand: the words it may be, as the rung text writes them.</summary>
    public virtual IReadOnlyList<string> Choices(int operand) => [];

    /// <summary>For structure operands: the type they must be.</summary>
    public virtual StructType? StructureType => null;

    /// <summary>
    /// The operands written in the rung that stand for members of the instruction's structure, as a timer's Preset
    /// and Accum stand for .PRE and .ACC: the index of the structure operand, and for each pseudo-operand its index and
    /// the member. The instruction uses the members; Studio 5000 copies an entered value into the member.
    /// </summary>
    public virtual (int Structure, (int Operand, string Member)[] Members) PseudoOperands => (-1, []);

    /// <summary>All of an instruction's pseudo-operands, for one that has two structures (FBC and DDT).</summary>
    public virtual IEnumerable<(int Structure, (int Operand, string Member)[] Members)> AllPseudoOperands => [PseudoOperands];

    /// <summary>For an instruction whose operands differ between ladder and structured text (ALMD): what is wrong with their
    /// number, or null.</summary>
    public virtual string? CheckForm(int operands, bool inStructuredText) => null;

    /// <summary>A further check of an instruction's operands once each has the right kind (a bit number within its
    /// tag's bits), or null when they are valid. <paramref name="resolve"/> gives the place a tag operand names.</summary>
    public virtual string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => null;

    /// <summary>For an instruction with a Dimension to Vary: the index of its array operand and of that operand;
    /// otherwise -1.</summary>
    public virtual (int Array, int Dimension) DimensionOperand => (-1, -1);

    /// <summary>True for an instruction only structured text has.</summary>
    public virtual bool IsStructuredTextOnly => false;

    /// <summary>True for instructions drawn at the right of a rung (outputs); false for conditions on the left.</summary>
    public virtual bool IsOutput => false;

    /// <summary>Executes the instruction in a normal scan.</summary>
    public abstract bool Execute(ScanContext context, InstructionElement element, bool rungIn);

    /// <summary>The instruction's prescan behavior, done when the controller goes to Run.</summary>
    public virtual void Prescan(ScanContext context, InstructionElement element)
    {
    }
}
