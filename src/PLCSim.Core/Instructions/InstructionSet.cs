// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core.Instructions;

/// <summary>The instructions PLCSim knows, by mnemonic.</summary>
public static class InstructionSet
{
    private static readonly Dictionary<string, Instruction> all = new Instruction[]
    {
        new Xic(), new Xio(), new Ote(), new Otl(), new Otu(), new Ons(), new Osr(), new Osf(), new Nop(), new Afi(),
        new Ton(), new Tof(), new Rto(), new Ctu(), new Ctd(), new Res(),
        new Jsr(), new Sbr(), new Ret(), new Jmp(), new Lbl(), new Mcr(), new Tnd(), new UserInterrupt(disable: true),
        new UserInterrupt(disable: false),
        new Compare("EQ", "Equal", (a, b) => a == b),
        new Compare("NE", "Not Equal", (a, b) => a != b),
        new Compare("LT", "Less Than", (a, b) => a < b),
        new Compare("LE", "Less Than or Equal", (a, b) => a <= b),
        new Compare("GT", "Greater Than", (a, b) => a > b),
        new Compare("GE", "Greater Than or Equal", (a, b) => a >= b),
        new Lim(), new Meq(), new Cmp(), new Mov(), new Clr(),
        Arithmetic.Add(), Arithmetic.Sub(), Arithmetic.Mul(), Arithmetic.Div(), Arithmetic.Mod(),
        UnaryMath.Abs(), UnaryMath.Neg(), UnaryMath.Sqrt(), new Cpt(), new Expt(),
        new Mvm(), new Swpb(), Bitwise.And(), Bitwise.Or(), Bitwise.Xor(), new Not(), new Btd(),
        new Trunc(), new ToBcd(), new BcdTo(),
        new Cop(), new Cop(synchronous: true), new Fll(), new SizeInElements(), FileStatistic.Average(), FileStatistic.StandardDeviation(),
        new Srt(), new BitShift(left: true), new BitShift(left: false), new Ffl(), new Ffu(), new Lfl(), new Lfu(),
        new Sqi(), new Sqo(), new Sql(), new Pid(), new Fal(), new Fsc(), new For(), new Brk(),
        new SystemValue(set: false), new SystemValue(set: true), new ImmediateOutput(), new Concat(), new Substring(delete: false),
        new Substring(delete: true), new InsertString(), new FindString(), new ChangeCase(upper: true),
        new ChangeCase(upper: false), new NumberToString(real: false), new NumberToString(real: true),
        new StringToNumber(real: false), new StringToNumber(real: true), new TriggerEvent(),
        new FunctionTimer("TONR", "Timer On Delay with Reset", offDelay: false, retentive: false),
        new FunctionTimer("TOFR", "Timer Off Delay with Reset", offDelay: true, retentive: false),
        new FunctionTimer("RTOR", "Retentive Timer On with Reset", offDelay: false, retentive: true), new FunctionCounter(),
        new DataTransition(), new CompareBits(updatesReference: false), new CompareBits(updatesReference: true), new DigitalAlarm(), new AnalogAlarm(),
        new MoveWithTarget(bitField: true), new MoveWithTarget(bitField: false),
        new FunctionOneShot(falling: false), new FunctionOneShot(falling: true),
    }.Concat(RealFunction.All()).ToDictionary(instruction => instruction.Mnemonic, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The mnemonics Logix Designer version 36 renamed to follow IEC 61131-3, old name to new name. Studio 5000 updates
    /// them when it imports or converts a project, and PLCSim does the same when it reads a rung.
    /// </summary>
    private static readonly Dictionary<string, string> renamed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ACS"] = "ACOS", ["ASN"] = "ASIN", ["ATN"] = "ATAN", ["TOD"] = "TO_BCD", ["FRD"] = "BCD_TO", ["EQU"] = "EQ",
        ["GRT"] = "GT", ["GEQ"] = "GE", ["LEQ"] = "LE", ["LES"] = "LT", ["LIM"] = "LIMIT", ["MOV"] = "MOVE",
        ["NEQ"] = "NE", ["SQR"] = "SQRT", ["TRN"] = "TRUNC", ["XPY"] = "EXPT",
    };

    /// <summary>The current (version 36 and later) mnemonic for one that was renamed; others that PLCSim
    /// knows are returned in upper case, and a name it does not know (an Add-On Instruction's) as it is.</summary>
    public static string CurrentMnemonic(string mnemonic) =>
        renamed.TryGetValue(mnemonic, out string? current) ? current : all.ContainsKey(mnemonic) ? mnemonic.ToUpperInvariant() : mnemonic;

    public static Instruction? Find(string mnemonic) => all.GetValueOrDefault(CurrentMnemonic(mnemonic));

    public static IEnumerable<Instruction> All => all.Values;
}
