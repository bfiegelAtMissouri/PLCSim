// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

/// <summary>Move/logical, math conversion, SCP, file, bit shift, and sequencer instructions, as 1756-RM003 and
/// 1756-RM018 describe them.</summary>
public class MoveFileTests
{
    private static Controller Make(string[] rungs, params (string Name, DataType Type, int Length)[] tags)
    {
        var controller = new Controller(ControllerModel.L16ER);
        foreach (var (name, type, length) in tags)
        {
            controller.Tags.Add(new Tag(name, type, length));
        }
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.AddRange(rungs.Select(text => Rung.Parse(text)));
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        return controller;
    }

    /// <summary>Verifies, enters the rungs' values, goes to Run, and scans once.</summary>
    private static Controller Run(string rung, params (string Name, DataType Type, int Length)[] tags)
    {
        var controller = Make([rung], tags);
        Start(controller);
        controller.Scan();
        return controller;
    }

    private static void Start(Controller controller)
    {
        Assert.Empty(controller.Verify());
        foreach (var program in controller.Programs)
        {
            foreach (var rung in program.Routines.SelectMany(r => r.Rungs))
            {
                controller.ApplyRungValues(program, rung);
            }
        }
        Assert.Empty(controller.GoToRun());
    }

    private static List<string> VerifyErrors(string rung, params (string Name, DataType Type, int Length)[] tags) =>
        Make([rung], tags).Verify();

    private static DataRef At(Controller controller, string operand) => Operand.Parse(operand).Resolve(null, controller.Tags);

    private static long Int(Controller controller, string operand) => At(controller, operand).GetInteger();

    private static void Set(Controller controller, string operand, long value) => At(controller, operand).SetInteger(value);

    private static bool Bit(Controller controller, string operand) => At(controller, operand).GetBool();

    private static (string, DataType, int) Dint(string name, int length = 0) => (name, AtomicType.Dint, length);

    private static (string, DataType, int) Control(string name) => (name, StructType.Control, 0);

    private static readonly (string, DataType, int) Go = ("Go", AtomicType.Bool, 0);

    // Move/logical ---------------------------------------------------------------------------------------------

    [Fact]
    public void MvmPassesSourceBitsWhereTheMaskIsOneAndKeepsTheRestOfDest()
    {
        var c = Make(["MVM(-1,16#0F0F,D);"], Dint("D"));
        Set(c, "D", 0x7000);
        Start(c);
        c.Scan();
        Assert.Equal(0x7F0F, Int(c, "D"));
    }

    [Theory]
    [InlineData("AND", 0b1100 & 0b1010)]
    [InlineData("OR", 0b1100 | 0b1010)]
    [InlineData("XOR", 0b1100 ^ 0b1010)]
    public void BitwiseInstructionsCombineEachBit(string mnemonic, long expected)
    {
        var c = Run($"{mnemonic}(2#1100,2#1010,D);", Dint("D"));
        Assert.Equal(expected, Int(c, "D"));
    }

    [Fact]
    public void NotZeroFillsASintSource()
    {
        var c = Make(["NOT(S,D);"], ("S", AtomicType.Sint, 0), Dint("D"));
        Set(c, "S", -1);
        Start(c);
        c.Scan();
        // 16#FF zero-filled is 16#0000_00FF; its NOT is 16#FFFF_FF00.
        Assert.Equal(unchecked((int)0xFFFF_FF00), Int(c, "D"));
        Assert.True(c.Status.N);
    }

    [Fact]
    public void ALogicalResultKeepsTheBitsThatFitASmallerDestWithoutAnOverflow()
    {
        var c = Run("OR(16#0F00,16#00FF,S);", ("S", AtomicType.Sint, 0));
        Assert.Equal(-1, Int(c, "S"));
        Assert.False(c.Status.V);
    }

    [Fact]
    public void BtdCopiesTheBitFieldToTheDestBit()
    {
        // The reference's example 2: ten bits of an all-ones value into value_2 starting at bit 5.
        var c = Run("BTD(-1,0,D,5,10);", Dint("D"));
        Assert.Equal(0b11_1111_1111L << 5, Int(c, "D"));
    }

    [Fact]
    public void BtdDoesNotSaveBitsPastTheEndOfDest()
    {
        var c = Make(["BTD(16#FF,0,S,4,8);"], ("S", AtomicType.Sint, 0));
        Set(c, "S", 0x05);
        Start(c);
        c.Scan();
        Assert.Equal(unchecked((sbyte)0xF5), Int(c, "S"));
    }

    [Fact]
    public void BtdVerifyRejectsABitOutsideItsOperand()
    {
        Assert.NotEmpty(VerifyErrors("BTD(A,0,S,8,1);", Dint("A"), ("S", AtomicType.Sint, 0)));
        Assert.NotEmpty(VerifyErrors("BTD(A,0,D,0,33);", Dint("A"), Dint("D")));
    }

    [Fact]
    public void LogicalDestMustBeAnIntegerTag()
    {
        Assert.NotEmpty(VerifyErrors("AND(1,2,R);", ("R", AtomicType.Real, 0)));
        Assert.NotEmpty(VerifyErrors("AND(1.5,2,D);", Dint("D")));
    }

    // Math conversion and SCP ----------------------------------------------------------------------------------

    [Fact]
    public void TruncRemovesTheFractionWithoutRounding()
    {
        var c = Run("TRUNC(-2.7,D)TRUNC(2.9,R);", Dint("D"), ("R", AtomicType.Real, 0));
        Assert.Equal(-2, Int(c, "D"));
        Assert.Equal(2.0f, At(c, "R").GetReal());
    }

    [Fact]
    public void ToBcdAndBcdToConvertBetweenDecimalAndBcd()
    {
        var c = Run("TO_BCD(1234,B)BCD_TO(16#5678,D);", Dint("B"), Dint("D"));
        Assert.Equal(0x1234, Int(c, "B"));
        Assert.Equal(5678, Int(c, "D"));
    }

    [Fact]
    public void ToBcdOfASourceAboveEightDigitsFillsDestWithNines()
    {
        var c = Run("TO_BCD(100000000,D)TO_BCD(100000000,I)TO_BCD(100000000,S);",
            Dint("D"), ("I", AtomicType.Int, 0), ("S", AtomicType.Sint, 0));
        Assert.Equal(unchecked((int)0x9999_9999), Int(c, "D"));
        Assert.Equal(unchecked((short)0x9999), Int(c, "I"));
        Assert.Equal(unchecked((sbyte)0x99), Int(c, "S"));
        Assert.True(c.Status.V);
    }

    [Fact]
    public void ToBcdOfANegativeSourceIsAMinorFaultAndClearsDest()
    {
        var c = Make(["TO_BCD(-5,B);"], Dint("B"));
        Set(c, "B", 99);
        Start(c);
        c.Scan();
        Assert.Equal(0, Int(c, "B"));
        Assert.True(c.Status.V);
        Assert.Contains(c.MinorFaults, f => 4 == f.Type && 4 == f.Code);
    }

    [Fact]
    public void TheOldConversionNamesBecomeTheVersion36Names()
    {
        var rung = Rung.Parse("TOD(A,B)FRD(A,B)TRN(A,B);");
        Assert.Equal(["TO_BCD", "BCD_TO", "TRUNC"], rung.Instructions.Select(i => i.Mnemonic));
    }

    [Fact]
    public void CptComputesTodAndFrd()
    {
        var c = Run("CPT(B,TOD(99))CPT(D,FRD(16#42) + 1);", Dint("B"), Dint("D"));
        Assert.Equal(0x99, Int(c, "B"));
        Assert.Equal(43, Int(c, "D"));
    }

    [Fact]
    public void ScpScalesAlongTheLineAndDoesNotLimitTheOutput()
    {
        var c = Run("SCP(5000,0,10000,0.0,100.0,R)SCP(12000,0,10000,0.0,100.0,S);", ("R", AtomicType.Real, 0), ("S", AtomicType.Real, 0));
        Assert.Equal(50.0f, At(c, "R").GetReal());
        Assert.Equal(120.0f, At(c, "S").GetReal());
    }

    [Fact]
    public void ScpScalesIntoAnIntegerByRounding()
    {
        var c = Run("SCP(3,0,8,0,100,D);", Dint("D"));
        Assert.Equal(38, Int(c, "D"));
    }

    [Fact]
    public void ScpWithEqualInputLimitsSetsOverflowAndLeavesOutput()
    {
        var c = Make(["SCP(5,10,10,0,100,D);"], Dint("D"));
        Set(c, "D", 7);
        Start(c);
        c.Scan();
        Assert.Equal(7, Int(c, "D"));
        Assert.True(c.Status.V);
    }

    // File ----------------------------------------------------------------------------------------------------

    [Fact]
    public void CopCopiesElementsAndStopsAtTheEndOfTheDestArray()
    {
        var c = Make(["COP(A[0],B[0],10);"], Dint("A", 5), Dint("B", 3));
        for (int i = 0; i < 5; ++i)
        {
            Set(c, $"A[{i}]", i + 1);
        }
        Start(c);
        c.Scan();
        Assert.Equal([1L, 2, 3], Enumerable.Range(0, 3).Select(i => Int(c, $"B[{i}]")));
        Assert.Equal(ControllerMode.Run, c.Mode);
    }

    [Fact]
    public void CopIntoTheNextElementOfTheSameArrayRepeatsTheFirst()
    {
        var c = Make(["COP(A[0],A[1],4);"], Dint("A", 5));
        Set(c, "A[0]", 7);
        Start(c);
        c.Scan();
        Assert.All(Enumerable.Range(0, 5), i => Assert.Equal(7, Int(c, $"A[{i}]")));
    }

    [Fact]
    public void CopCopiesAStructureIntoAnArrayElement()
    {
        var c = Make(["COP(T1,Timers[2],1);"], ("T1", StructType.Timer, 0), ("Timers", StructType.Timer, 5));
        Set(c, "T1.PRE", 500);
        Start(c);
        c.Scan();
        Assert.Equal(500, Int(c, "Timers[2].PRE"));
        Assert.Equal(0, Int(c, "Timers[3].PRE"));
    }

    [Fact]
    public void FllConvertsTheSourceToTheDestTypeKeepingTheLowBits()
    {
        var c = Run("FLL(16#1234_5678,S[0],3)FLL(2.0,I[0],2);", ("S", AtomicType.Sint, 4), ("I", AtomicType.Int, 2));
        Assert.Equal([0x78L, 0x78, 0x78, 0], Enumerable.Range(0, 4).Select(i => Int(c, $"S[{i}]")));
        Assert.Equal(2, Int(c, "I[1]"));
    }

    [Fact]
    public void CopAndFllTakeTheirLengthFromATag()
    {
        var c = Make(["FLL(7,A[0],N)COP(A[0],B[0],N);"], Dint("A", 4), Dint("B", 4), ("N", AtomicType.Int, 0));
        Set(c, "N", 2);
        Start(c);
        c.Scan();
        Assert.Equal([7L, 7, 0, 0], Enumerable.Range(0, 4).Select(i => Int(c, $"B[{i}]")));
    }

    [Fact]
    public void FllFillsAStructureWithTheSourceBytesUnconverted()
    {
        var c = Make(["FLL(One,T,1);"], ("One", AtomicType.Sint, 0), ("T", StructType.Timer, 0));
        Set(c, "One", 1);
        Start(c);
        c.Scan();
        Assert.Equal(0x0101_0101, Int(c, "T.PRE"));
        Assert.Equal(0x0101_0101, Int(c, "T.ACC"));
    }

    // Bit shift -----------------------------------------------------------------------------------------------

    [Fact]
    public void BslShiftsOnceForEachFalseToTrueRung()
    {
        var c = Make(["XIC(Go)BSL(Bits[0],C,In,10);"], Go, ("In", AtomicType.Bool, 0), Dint("Bits", 2), Control("C"));
        Start(c);
        At(c, "In").SetBool(true);
        At(c, "Go").SetBool(true);
        c.Scan();
        c.Scan();
        Assert.Equal(1, Int(c, "Bits[0]"));
        Assert.True(Bit(c, "C.DN"));
        Assert.Equal(10, Int(c, "C.LEN"));
        At(c, "Go").SetBool(false);
        c.Scan();
        Assert.False(Bit(c, "C.EN"));
        Assert.False(Bit(c, "C.DN"));
        At(c, "Go").SetBool(true);
        c.Scan();
        Assert.Equal(0b11, Int(c, "Bits[0]"));
    }

    [Fact]
    public void BslUnloadsTheUppermostBitAndShiftsAcrossDints()
    {
        var c = Make(["BSL(Bits[0],C,In,40);"], ("In", AtomicType.Bool, 0), Dint("Bits", 2), Control("C"));
        Set(c, "Bits[0]", int.MinValue);
        Set(c, "Bits[1]", 1 << 7);
        // Prescan clears .EN, so the first true scan shifts.
        Start(c);
        c.Scan();
        Assert.True(Bit(c, "C.UL"));
        Assert.Equal(0, Int(c, "Bits[0]"));
        Assert.Equal(1, Int(c, "Bits[1]"));
    }

    [Fact]
    public void BsrUnloadsBitZeroAndLoadsTheUppermostBit()
    {
        var c = Make(["BSR(Bits[0],C,In,10);"], ("In", AtomicType.Bool, 0), Dint("Bits", 1), Control("C"));
        Set(c, "Bits[0]", 0b101);
        Start(c);
        At(c, "In").SetBool(true);
        c.Scan();
        Assert.True(Bit(c, "C.UL"));
        Assert.Equal((1 << 9) | 0b10, Int(c, "Bits[0]"));
    }

    [Fact]
    public void ABitShiftWithANegativeLengthSetsTheErrorBit()
    {
        var c = Run("BSL(Bits[0],C,In,-1);", ("In", AtomicType.Bool, 0), Dint("Bits", 1), Control("C"));
        Assert.True(Bit(c, "C.ER"));
        Assert.False(Bit(c, "C.DN"));
    }

    [Fact]
    public void ABitShiftSetsThePositionToTheLength()
    {
        var c = Run("BSL(Bits[0],C,In,10);", ("In", AtomicType.Bool, 0), Dint("Bits", 1), Control("C"));
        Assert.Equal(10, Int(c, "C.POS"));
    }

    [Fact]
    public void ABitShiftWithLengthZeroSetsDoneAndCopiesTheSourceBitToUnload()
    {
        var c = Make(["BSL(Bits[0],C,In,0);"], ("In", AtomicType.Bool, 0), Dint("Bits", 1), Control("C"));
        Set(c, "Bits[0]", 0b101);
        Start(c);
        At(c, "In").SetBool(true);
        c.Scan();
        Assert.True(Bit(c, "C.DN"));
        Assert.True(Bit(c, "C.UL"));
        Assert.Equal(0b101, Int(c, "Bits[0]"));
    }

    [Fact]
    public void ABitShiftWithALengthPastTheArrayIsMajorFault4Code20()
    {
        var c = Run("BSR(Bits[1],C,In,40);", ("In", AtomicType.Bool, 0), Dint("Bits", 2), Control("C"));
        Assert.Equal(ControllerMode.Faulted, c.Mode);
        Assert.Equal((4, 20), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void BitShiftArrayMustBeADintArrayElementAndControlACONTROL()
    {
        Assert.NotEmpty(VerifyErrors("BSL(D,C,In,8);", Dint("D"), Control("C"), ("In", AtomicType.Bool, 0)));
        Assert.NotEmpty(VerifyErrors("BSL(D[0],T,In,8);", Dint("D", 2), ("T", StructType.Timer, 0), ("In", AtomicType.Bool, 0)));
        Assert.Empty(VerifyErrors("BSL(D[0],C,In,8);", Dint("D", 2), Control("C"), ("In", AtomicType.Bool, 0)));
    }

    // FIFO and LIFO -------------------------------------------------------------------------------------------

    private static Controller Stack(string load, string unload, int elements = 3)
    {
        var c = Make([$"XIC(Load){load};", $"XIC(Unload){unload};"], ("Load", AtomicType.Bool, 0), ("Unload", AtomicType.Bool, 0),
            Dint("Q", elements), Dint("In"), Dint("Out"), Control("C"));
        Start(c);
        c.Scan();
        return c;
    }

    private static void Pulse(Controller c, string bit)
    {
        At(c, bit).SetBool(true);
        c.Scan();
        At(c, bit).SetBool(false);
        c.Scan();
    }

    private static void Push(Controller c, long value)
    {
        Set(c, "In", value);
        Pulse(c, "Load");
    }

    [Fact]
    public void FflLoadsAtTheEndOnceForEachFalseToTrueRungUntilFull()
    {
        var c = Stack("FFL(In,Q[0],C,3,0)", "FFU(Q[0],Out,C,3,0)");
        Assert.True(Bit(c, "C.EM"));
        Push(c, 10);
        Assert.False(Bit(c, "C.EM"));
        Push(c, 20);
        Set(c, "In", 30);
        At(c, "Load").SetBool(true);
        c.Scan();
        c.Scan();
        Assert.Equal(3, Int(c, "C.POS"));
        Assert.True(Bit(c, "C.DN"));
        At(c, "Load").SetBool(false);
        c.Scan();
        Push(c, 40);
        Assert.Equal(3, Int(c, "C.POS"));
        Assert.Equal([10L, 20L, 30L], Enumerable.Range(0, 3).Select(i => Int(c, $"Q[{i}]")));
    }

    [Fact]
    public void FfuUnloadsTheFirstElementAndMovesTheRestDown()
    {
        var c = Stack("FFL(In,Q[0],C,3,0)", "FFU(Q[0],Out,C,3,0)");
        Push(c, 10);
        Push(c, 20);
        Push(c, 30);
        Pulse(c, "Unload");
        Assert.Equal(10, Int(c, "Out"));
        Assert.Equal(2, Int(c, "C.POS"));
        Assert.False(Bit(c, "C.DN"));
        Assert.Equal([20L, 30L, 30L], Enumerable.Range(0, 3).Select(i => Int(c, $"Q[{i}]")));
        Pulse(c, "Unload");
        Pulse(c, "Unload");
        Assert.Equal(30, Int(c, "Out"));
        Assert.True(Bit(c, "C.EM"));
        Pulse(c, "Unload");
        Assert.Equal(0, Int(c, "Out"));
        Assert.Equal(0, Int(c, "C.POS"));
    }

    [Fact]
    public void LfuUnloadsTheLastElementLoadedAndClearsIt()
    {
        var c = Stack("LFL(In,Q[0],C,3,0)", "LFU(Q[0],Out,C,3,0)");
        Push(c, 1);
        Push(c, 2);
        Pulse(c, "Unload");
        Assert.Equal(2, Int(c, "Out"));
        Assert.Equal(1, Int(c, "C.POS"));
        Assert.Equal(0, Int(c, "Q[1]"));
        Pulse(c, "Unload");
        Assert.Equal(1, Int(c, "Out"));
        Assert.True(Bit(c, "C.EM"));
        Pulse(c, "Unload");
        Assert.Equal(0, Int(c, "Out"));
    }

    [Fact]
    public void PrescanSetsTheEnableBitsSoATrueFirstScanDoesNotLoadOrUnload()
    {
        var c = Run("FFL(5,Q[0],C,3,0)FFU(Q[0],Out,C,3,0);", Dint("Q", 3), Dint("Out"), Control("C"));
        Assert.Equal(0, Int(c, "C.POS"));
        Assert.True(Bit(c, "C.EN"));
        Assert.True(Bit(c, "C.EU"));
    }

    [Fact]
    public void FflConvertsTheSourceToTheFifosType()
    {
        var c = Make(["XIC(Load)FFL(R,Q[0],C,3,0);"], ("Load", AtomicType.Bool, 0), ("Q", AtomicType.Int, 3), ("R", AtomicType.Real, 0), Control("C"));
        At(c, "R").SetReal(2.5f);
        Start(c);
        c.Scan();
        Pulse(c, "Load");
        Assert.Equal(2, Int(c, "Q[0]"));
    }

    [Fact]
    public void AFifoWithAnInvalidLengthOrPositionIsBothEmptyAndFull()
    {
        var c = Run("FFL(5,Q[0],C,0,0);", Dint("Q", 3), Control("C"));
        Assert.True(Bit(c, "C.EM"));
        Assert.True(Bit(c, "C.DN"));
    }

    [Fact]
    public void FfuWithALengthPastTheArrayIsMajorFault4Code20()
    {
        var c = Stack("FFL(In,Q[0],C,5,0)", "FFU(Q[0],Out,C,5,0)");
        Push(c, 1);
        Pulse(c, "Unload");
        Assert.Equal(ControllerMode.Faulted, c.Mode);
        Assert.Equal((4, 20), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void FifoOperandsMustBeAnArrayElementAndMatchingValues()
    {
        Assert.NotEmpty(VerifyErrors("FFL(5,Q,C,3,0);", Dint("Q"), Control("C")));
        Assert.NotEmpty(VerifyErrors("FFL(T,Q[0],C,3,0);", Dint("Q", 3), ("T", StructType.Timer, 0), Control("C")));
        Assert.Empty(VerifyErrors("FFL(T,Q[0],C,3,0);", ("Q", StructType.Timer, 3), ("T", StructType.Timer, 0), Control("C")));
        Assert.Empty(VerifyErrors("FFU(Q[0],R,C,3,0);", Dint("Q", 3), ("R", AtomicType.Real, 0), Control("C")));
    }

    // Sequencers ----------------------------------------------------------------------------------------------

    private static Controller Sequencer(string instruction)
    {
        var c = Make([$"XIC(Go){instruction};"], Go, Dint("Steps", 4), Dint("Out"), Dint("In"), Control("C"));
        for (int i = 0; i < 4; ++i)
        {
            Set(c, $"Steps[{i}]", 0x10 * i + i);
        }
        Start(c);
        return c;
    }

    private static void Pulse(Controller c)
    {
        At(c, "Go").SetBool(false);
        c.Scan();
        At(c, "Go").SetBool(true);
        c.Scan();
    }

    [Fact]
    public void SqoStepsOnEachFalseToTrueRungAndMovesTheMaskedStepOnEveryTrueScan()
    {
        var c = Sequencer("SQO(Steps[0],16#0F,Out,C,3,0)");
        Set(c, "Out", 0x70);
        Pulse(c);
        Assert.Equal(1, Int(c, "C.POS"));
        Assert.Equal(0x71, Int(c, "Out"));
        Set(c, "Steps[1]", 0x0C);
        c.Scan();
        Assert.Equal(1, Int(c, "C.POS"));
        Assert.Equal(0x7C, Int(c, "Out"));
        Pulse(c);
        Pulse(c);
        Assert.Equal(3, Int(c, "C.POS"));
        Assert.Equal(0x73, Int(c, "Out"));
        Assert.True(Bit(c, "C.DN"));
        Pulse(c);
        Assert.Equal(1, Int(c, "C.POS"));
    }

    [Fact]
    public void SqoPrescanSetsEnSoATrueFirstScanDoesNotStep()
    {
        var c = Run("SQO(Steps[0],-1,Out,C,3,0);", Dint("Steps", 4), Dint("Out"), Control("C"));
        Assert.Equal(0, Int(c, "C.POS"));
        Assert.True(Bit(c, "C.EN"));
    }

    [Fact]
    public void SqiIsTrueWhenTheMaskedSourceEqualsTheCurrentStep()
    {
        var c = Make(["SQI(Steps[0],16#0F,In,C,3,2)OTE(Match);"], Dint("Steps", 4), Dint("In"), Control("C"), ("Match", AtomicType.Bool, 0));
        Set(c, "Steps[2]", 0x22);
        Set(c, "In", 0x52);
        Start(c);
        c.Scan();
        Assert.True(Bit(c, "Match"));
        Set(c, "In", 0x53);
        c.Scan();
        Assert.False(Bit(c, "Match"));
    }

    [Fact]
    public void SqiWithThePositionPastTheLengthSetsTheErrorBit()
    {
        var c = Run("SQI(Steps[0],-1,0,C,3,4)OTE(Match);", Dint("Steps", 8), Control("C"), ("Match", AtomicType.Bool, 0));
        Assert.True(Bit(c, "C.ER"));
        Assert.False(Bit(c, "Match"));
    }

    [Fact]
    public void SqiZeroExtendsASintMask()
    {
        var c = Make(["SQI(Steps[0],M,In,C,3,2)OTE(Match);"], Dint("Steps", 4), Dint("In"), ("M", AtomicType.Sint, 0), Control("C"), ("Match", AtomicType.Bool, 0));
        Set(c, "M", -1);
        Set(c, "Steps[2]", 0x1222);
        Set(c, "In", 0x22);
        Start(c);
        c.Scan();
        Assert.True(Bit(c, "Match"));
    }

    [Fact]
    public void SqiWithThePositionPastTheArraySetsTheErrorBitWithoutAFault()
    {
        var c = Run("SQI(Steps[0],-1,0,C,5,3)OTE(Match);", Dint("Steps", 2), Control("C"), ("Match", AtomicType.Bool, 0));
        Assert.Equal(ControllerMode.Run, c.Mode);
        Assert.True(Bit(c, "C.ER"));
        Assert.False(Bit(c, "Match"));
    }

    [Fact]
    public void SqlLoadsTheSourceIntoTheNextPosition()
    {
        var c = Sequencer("SQL(Steps[0],In,C,3,0)");
        Set(c, "In", 55);
        Pulse(c);
        Assert.Equal(1, Int(c, "C.POS"));
        Assert.Equal(55, Int(c, "Steps[1]"));
    }

    [Fact]
    public void SqlWithThePositionPastTheEndOfTheArrayIsMajorFault4Code20()
    {
        var c = Sequencer("SQL(Steps[0],In,C,5,3)");
        Pulse(c);
        Assert.Equal(ControllerMode.Faulted, c.Mode);
        Assert.Equal((4, 20), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void ResClearsAControlsPositionAndStatusBitsAndKeepsItsLength()
    {
        var c = Make(["XIC(Go)RES(C);"], Go, Control("C"));
        Set(c, "C.LEN", 5);
        Set(c, "C.POS", 3);
        At(c, "C.DN").SetBool(true);
        Start(c);
        At(c, "Go").SetBool(true);
        c.Scan();
        Assert.Equal(0, Int(c, "C.POS"));
        Assert.Equal(5, Int(c, "C.LEN"));
        Assert.False(Bit(c, "C.DN"));
    }

    [Fact]
    public void AControlTagAndAnArraySaveAndOpenAsL5x()
    {
        var c = Make(["NOP();"], Control("C"), Dint("Steps", 3));
        Set(c, "C.LEN", 4);
        Set(c, "C.POS", 2);
        Set(c, "Steps[2]", 9);
        var loaded = Core.L5X.L5xFile.Load(Core.L5X.L5xFile.Save(c), out var warnings);
        Assert.Empty(warnings);
        Assert.Equal(4, Int(loaded, "C.LEN"));
        Assert.Equal(2, Int(loaded, "C.POS"));
        Assert.Equal(9, Int(loaded, "Steps[2]"));
    }
}
