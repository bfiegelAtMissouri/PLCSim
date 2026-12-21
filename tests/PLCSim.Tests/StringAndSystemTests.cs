// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

/// <summary>The STRING type, the ASCII string and conversion instructions, and GSV and SSV, as 1756-RM018 describes
/// them.</summary>
public class StringAndSystemTests
{
    private static Controller Make(params string[] rungs)
    {
        var controller = new Controller(ControllerModel.L16ER);
        foreach (string name in new[] { "A", "B", "D" })
        {
            controller.Tags.Add(new Tag(name, StructType.String));
        }
        controller.Tags.Add(new Tag("Names", StructType.String, 3));
        controller.Tags.Add(new Tag("N", AtomicType.Dint));
        controller.Tags.Add(new Tag("S", AtomicType.Sint));
        controller.Tags.Add(new Tag("R", AtomicType.Real));
        controller.Tags.Add(new Tag("X", AtomicType.Bool));
        controller.Tags.Add(new Tag("C", StructType.Control));
        controller.Tags.Add(new Tag("Time", AtomicType.Dint, 7));
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.AddRange(rungs.Select(text => Rung.Parse(text)));
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        return controller;
    }

    private static DataRef At(Controller c, string operand) => Operand.Parse(operand).Resolve(null, c.Tags);

    private static Controller Run(string rung, string a = "", string b = "", Action<Controller>? before = null)
    {
        var c = Make(rung);
        At(c, "A").SetText(a);
        At(c, "B").SetText(b);
        At(c, "D").SetText("before");
        before?.Invoke(c);
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Null(c.MajorFault);
        return c;
    }

    [Theory]
    [InlineData("CONCAT(A,B,D);", "Hello", " there", "Hello there")]
    [InlineData("MID(A,3,2,D);", "ABCDEF", "", "BCD")]
    [InlineData("DELETE(A,3,2,D);", "ABCDEF", "", "AEF")]
    [InlineData("INSERT(A,B,2,D);", "AD", "BC", "ABCD")]
    [InlineData("INSERT(A,B,3,D);", "AD", "BC", "ADBC")]
    [InlineData("UPPER(A,D);", "Part 7b", "", "PART 7B")]
    [InlineData("LOWER(A,D);", "Part 7B", "", "part 7b")]
    [InlineData("DTOS(N,D);", "", "", "-42")]
    [InlineData("RTOS(R,D);", "", "", "15.3001003")]
    public void StringInstructionsStoreTheirResult(string rung, string a, string b, string expected)
    {
        var c = Run(rung, a, b, c =>
        {
            At(c, "N").SetInteger(-42);
            At(c, "R").SetReal(15.3001f);
        });
        Assert.Equal(expected, At(c, "D").GetText());
        Assert.Empty(c.MinorFaults);
    }

    [Theory]
    [InlineData("MID(A,3,5,D);", "ABCDEF", 56)]
    [InlineData("MID(A,1,0,D);", "ABCDEF", 56)]
    [InlineData("DELETE(A,-1,1,D);", "ABCDEF", 56)]
    [InlineData("INSERT(A,B,9,D);", "ABCDEF", 56)]
    public void AStartOrQuantityOutsideTheStringIsAMinorFaultAndLeavesTheDestination(string rung, string a, int code)
    {
        var c = Run(rung, a);
        Assert.Equal((4, code), (c.MinorFaults[^1].Type, c.MinorFaults[^1].Code));
        Assert.Equal("before", At(c, "D").GetText());
    }

    [Fact]
    public void ConcatCutsAResultThatDoesNotFitWithMinorFaultCode51()
    {
        var c = Run("CONCAT(A,B,D);", new string('a', 80), "bcde");
        Assert.Equal(new string('a', 80) + "bc", At(c, "D").GetText());
        Assert.Equal(51, c.MinorFaults[^1].Code);
    }

    [Fact]
    public void ALengthAboveTheDataSizeIsMinorFaultCode51()
    {
        var c = Run("UPPER(A,D);", "abc", "", c => At(c, "A.LEN").SetInteger(83));
        Assert.Equal(51, c.MinorFaults[^1].Code);
        Assert.Equal("before", At(c, "D").GetText());
    }

    [Theory]
    [InlineData("a\\b\\c", "\\", 1, 2)]
    [InlineData("a\\b\\c", "\\", 3, 4)]
    [InlineData("abc", "z", 1, 0)]
    public void FindGivesThePositionOrZero(string a, string b, int start, int expected)
    {
        var c = Run($"FIND(A,B,{start},N);", a, b, c => At(c, "N").SetInteger(99));
        Assert.Equal(expected, At(c, "N").GetInteger());
    }

    [Theory]
    [InlineData("\u0006324\\Part", 324)]
    [InlineData("Temp -12.9 C", -12)]
    [InlineData("12/31", 12)]
    [InlineData("none", 0)]
    public void StodTakesTheFirstWholeNumber(string a, int expected) =>
        Assert.Equal(expected, At(Run("STOD(A,N);", a), "N").GetInteger());

    [Fact]
    public void StodOfANumberBeyondTheDestinationIsMinorFaultCode53()
    {
        var c = Run("STOD(A,S);", "200");
        Assert.Equal(53, c.MinorFaults[^1].Code);
        Assert.Equal(0, At(c, "S").GetInteger());
    }

    [Fact]
    public void StorTakesTheDecimalPoint() => Assert.Equal(-7.25f, At(Run("STOR(A,R);", "kg -7.25/8.5"), "R").GetReal());

    [Theory]
    [InlineData("EQ(A,B)OTE(X);", "abc", "abc", true)]
    [InlineData("EQ(A,B)OTE(X);", "abc", "ABC", false)]
    [InlineData("LT(A,B)OTE(X);", "ab", "abc", true)]
    [InlineData("GT(A,B)OTE(X);", "a", "B", true)]
    [InlineData("CMP(A <> B)OTE(X);", "abc", "abd", true)]
    [InlineData("CMP(A = B)OTE(X);", "abc", "abd", false)]
    public void StringsCompareByTheirAsciiCodes(string rung, string a, string b, bool expected) =>
        Assert.Equal(expected, At(Run(rung, a, b), "X").GetBool());

    [Fact]
    public void FscFindsAStringInAnArray()
    {
        var c = Run("FSC(C,3,0,ALL,Names[C.POS] = A);", "Bolt", "", c =>
        {
            At(c, "Names[0]").SetText("Nut");
            At(c, "Names[2]").SetText("Bolt");
            At(c, "C.LEN").SetInteger(3);
        });
        Assert.True(At(c, "C.FD").GetBool());
        Assert.Equal(2, At(c, "C.POS").GetInteger());
    }

    [Theory]
    [InlineData("EQ(A,5)OTE(X);")]
    [InlineData("CMP(A = N)OTE(X);")]
    [InlineData("CMP(A = B AND X)OTE(X);")]
    [InlineData("ADD(A,1,N);")]
    [InlineData("UPPER(N,D);")]
    [InlineData("MOVE(A.DATA,N);")]
    [InlineData("GSV(Nothing,,DateTime,Time[0]);")]
    [InlineData("GSV(WallClockTime,THIS,DateTime,Time[0]);")]
    [InlineData("GSV(Program,Other,LastScanTime,N);")]
    [InlineData("GSV(Program,THIS,Color,N);")]
    [InlineData("SSV(Program,THIS,Name,A);")]
    public void WrongOperandsDoNotVerify(string rung) => Assert.NotEmpty(Make(rung).Verify());

    [Fact]
    public void AStringsCharactersAreReachedAsElementsOfItsData()
    {
        var c = Run("MOVE(A.DATA[1],N);", "AB");
        Assert.Equal('B', At(c, "N").GetInteger());
        Assert.Throws<OperandException>(() => At(c, "A.DATA[82]"));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("it's $5\r\n\u0006end, [x]")]
    [InlineData("")]
    public void StringTagsRoundTripThroughL5x(string text)
    {
        var c = Make("GSV(WallClockTime,,DateTime,Time[0]);");
        At(c, "A").SetText(text);
        At(c, "Names[1]").SetText(text);
        var again = L5xFile.Load(L5xFile.Save(c), out var warnings);
        Assert.Empty(warnings);
        Assert.Equal(text, At(again, "A").GetText());
        Assert.Equal(text, At(again, "Names[1]").GetText());
        Assert.Equal("", At(again, "Names[2]").GetText());
        Assert.Equal("GSV(WallClockTime,,DateTime,Time[0]);", again.Programs[0].Routines[0].Rungs[0].Text);
        Assert.Empty(again.Verify());
    }

    [Fact]
    public void GsvReadsTheDateAndTimeAndSsvSetsIt()
    {
        var c = Make("XIO(X)GSV(WallClockTime,,LocalDateTime,Time[0]);", "XIC(X)SSV(WallClockTime,,DateTime,Time[0]);");
        c.SetClock(new DateTimeOffset(2026, 12, 21, 20, 30, 15, TimeSpan.Zero), TimeZoneInfo.CreateCustomTimeZone("T", TimeSpan.FromHours(-6), "T", "T"));
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Equal([2026, 12, 21, 14, 30, 15, 0], Enumerable.Range(0, 7).Select(i => At(c, $"Time[{i}]").GetInteger()));

        At(c, "Time[0]").SetInteger(2030);
        At(c, "X").SetBool(true);
        c.Scan();
        At(c, "X").SetBool(false);
        c.Scan();
        Assert.Equal((2030, 8), (At(c, "Time[0]").GetInteger(), At(c, "Time[3]").GetInteger()));

        At(c, "Time[1]").SetInteger(13);
        At(c, "X").SetBool(true);
        c.Scan();
        Assert.Equal((4, 6), (c.MinorFaults[^1].Type, c.MinorFaults[^1].Code));
    }

    [Fact]
    public void GsvIntoATagThatIsTooSmallIsMinorFaultCode7AndCopiesNothing()
    {
        var c = Run("GSV(WallClockTime,,DateTime,Time[1]);");
        Assert.Equal((4, 7), (c.MinorFaults[^1].Type, c.MinorFaults[^1].Code));
        Assert.Equal(0, At(c, "Time[1]").GetInteger());
    }

    [Fact]
    public void AnAttributeSmallerThanTheDestinationChangesOnlyItsLowBytes()
    {
        var c = Run("GSV(Program,THIS,DisableFlag,N);", before: c => At(c, "N").SetInteger(0x11223344));
        Assert.Equal(0x11223300, At(c, "N").GetInteger());
    }

    [Fact]
    public void GsvReadsTheFaultLogAndNames()
    {
        var c = Make("ADD(100,100,S)GSV(FaultLog,,MinorFaultBits,N)GSV(Program,THIS,Name,A)GSV(Task,MainTask,Name,B);");
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Equal(1 << 4, At(c, "N").GetInteger());
        Assert.Equal("MainProgram", At(c, "A").GetText());
        Assert.Equal("MainTask", At(c, "B").GetText());
    }

    [Fact]
    public void SsvOfDisableFlagStopsTheProgram()
    {
        var c = Make("ADD(N,1,N)MOVE(1,S)SSV(Program,THIS,DisableFlag,S);");
        Assert.Empty(c.GoToRun());
        c.Scan();
        c.Scan();
        Assert.Equal(1, At(c, "N").GetInteger());
    }

    [Fact]
    public void ChoosingAClassWithOneObjectLeavesTheInstanceNameEmpty()
    {
        var gsv = LadderEdit.NewInstruction("GSV");
        LadderEdit.SetOperand(gsv, 0, "WallClockTime");
        Assert.Equal("", gsv.OperandTexts[1]);
        LadderEdit.SetOperand(gsv, 0, "Program");
        Assert.Equal("?", gsv.OperandTexts[1]);
    }
}
