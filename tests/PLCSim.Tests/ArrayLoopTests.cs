// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

/// <summary>FAL, FSC, FOR, and BRK, as 1756-RM018 describes them.</summary>
public class ArrayLoopTests
{
    private static readonly (string, DataType, int)[] Tags =
    [
        ("Go", AtomicType.Bool, 0), ("C", StructType.Control, 0), ("A", AtomicType.Dint, 5), ("B", AtomicType.Dint, 5),
        ("S", AtomicType.Sint, 5), ("I", AtomicType.Dint, 0), ("J", AtomicType.Dint, 0), ("Total", AtomicType.Dint, 0), ("After", AtomicType.Dint, 0),
    ];

    /// <summary>A project in Run whose first routine is the main one, with the rungs' lengths and positions entered.</summary>
    private static Controller Start(Dictionary<string, string[]> routines)
    {
        var controller = new Controller(ControllerModel.L16ER);
        foreach (var (name, type, length) in Tags)
        {
            controller.Tags.Add(new Tag(name, type, length));
        }
        var program = new Core.Program("MainProgram");
        foreach (var (name, rungs) in routines)
        {
            var routine = new Routine(name);
            routine.Rungs.AddRange(rungs.Select(text => Rung.Parse(text)));
            program.Routines.Add(routine);
        }
        controller.Programs.Add(program);
        Assert.Empty(controller.Verify());
        foreach (var rung in program.Routines.SelectMany(r => r.Rungs))
        {
            controller.ApplyRungValues(program, rung);
        }
        Assert.Empty(controller.GoToRun());
        return controller;
    }

    private static Controller Start(params string[] rungs) => Start(new Dictionary<string, string[]> { ["MainRoutine"] = rungs });

    private static DataRef At(Controller c, string operand) => Operand.Parse(operand).Resolve(null, c.Tags);

    private static long Int(Controller c, string operand) => At(c, operand).GetInteger();

    private static bool Bit(Controller c, string operand) => At(c, operand).GetBool();

    private static void Fill(Controller c, string array, params long[] values)
    {
        for (int i = 0; i < values.Length; ++i)
        {
            At(c, $"{array}[{i}]").SetInteger(values[i]);
        }
    }

    private static long[] Values(Controller c, string array) => [.. Enumerable.Range(0, 5).Select(i => Int(c, $"{array}[{i}]"))];

    private static void Scan(Controller c, bool go)
    {
        At(c, "Go").SetBool(go);
        c.Scan();
        Assert.Null(c.MajorFault);
    }

    [Fact]
    public void FalInAllModeDoesEveryElementInOneScanAndAFalseRungResetsIt()
    {
        var c = Start("XIC(Go)FAL(C,5,0,ALL,A[C.POS],B[C.POS] * 2);");
        Fill(c, "B", 1, 2, 3, 4, 5);
        Scan(c, true);
        Assert.Equal([2, 4, 6, 8, 10], Values(c, "A"));
        Assert.True(Bit(c, "C.DN") && Bit(c, "C.EN"));
        Assert.Equal(4, Int(c, "C.POS"));
        Fill(c, "B", 9);
        Scan(c, true);
        Assert.Equal(2, Int(c, "A[0]"));
        Scan(c, false);
        Assert.False(Bit(c, "C.DN") || Bit(c, "C.EN"));
        Assert.Equal(0, Int(c, "C.POS"));
        Scan(c, true);
        Assert.Equal(18, Int(c, "A[0]"));
    }

    [Fact]
    public void FalInNumericalModeGoesOnWithItsRungFalseAndClearsDoneAScanLater()
    {
        var c = Start("XIC(Go)FAL(C,5,0,2,A[C.POS],7);");
        Scan(c, true);
        Assert.Equal([7, 7, 0, 0, 0], Values(c, "A"));
        Scan(c, false);
        Assert.Equal([7, 7, 7, 7, 0], Values(c, "A"));
        Assert.True(Bit(c, "C.EN"));
        Scan(c, false);
        Assert.Equal([7, 7, 7, 7, 7], Values(c, "A"));
        Assert.True(Bit(c, "C.DN"));
        Assert.False(Bit(c, "C.EN"));
        Scan(c, false);
        Assert.False(Bit(c, "C.DN"));
        Assert.Equal(0, Int(c, "C.POS"));
    }

    [Fact]
    public void FalInIncrementalModeDoesOneElementAtEachRisingRung()
    {
        var c = Start("XIC(Go)FAL(C,5,0,INC,A[C.POS],C.POS + 1);");
        for (int i = 1; i <= 5; ++i)
        {
            Assert.False(Bit(c, "C.DN"));
            Scan(c, true);
            Scan(c, true);
            Assert.Equal(i, Int(c, $"A[{i - 1}]"));
            Assert.Equal(i, Values(c, "A").Count(value => 0 != value));
            if (i < 5)
            {
                Scan(c, false);
            }
        }
        Assert.True(Bit(c, "C.DN"));
        Scan(c, false);
        Assert.Equal(0, Int(c, "C.POS"));
        Fill(c, "A", 0, 0, 0, 0, 0);
        Scan(c, true);
        Assert.Equal([1, 0, 0, 0, 0], Values(c, "A"));
    }

    [Fact]
    public void AFalOverflowSetsErrorAndStopsWithoutChangingTheMathStatusFlags()
    {
        var c = Start("XIC(Go)FAL(C,5,0,ALL,S[C.POS],A[C.POS]);", "XIC(S:V)ADD(After,1,After);");
        Fill(c, "A", 1, 200, 3, 4, 5);
        Scan(c, true);
        Assert.True(Bit(c, "C.ER"));
        Assert.False(Bit(c, "C.DN"));
        Assert.Equal(1, Int(c, "C.POS"));
        Assert.Equal(0, Int(c, "S[2]"));
        Assert.Equal(0, Int(c, "After"));
        Assert.NotEmpty(c.MinorFaults);
    }

    [Fact]
    public void ALengthPastTheArrayIsTheIndexFault()
    {
        var c = Start("XIC(Go)FAL(C,6,0,ALL,A[C.POS],1);");
        At(c, "Go").SetBool(true);
        c.Scan();
        Assert.Equal((4, 20), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void ANegativeLengthIsMajorFaultType4Code21()
    {
        var c = Start("XIC(Go)FSC(C,5,0,ALL,A[C.POS] = 1);");
        At(c, "C.LEN").SetInteger(-1);
        At(c, "Go").SetBool(true);
        c.Scan();
        Assert.Equal((4, 21), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void FscStopsAtAMatchAndGoesOnFromTheNextElementWhenInhibitIsCleared()
    {
        var c = Start("XIC(Go)FSC(C,5,0,ALL,A[C.POS] <> B[C.POS]);");
        Fill(c, "A", 0, 1, 0, 1, 0);
        Scan(c, true);
        Assert.Equal(1, Int(c, "C.POS"));
        Assert.True(Bit(c, "C.FD") && Bit(c, "C.IN"));
        Assert.False(Bit(c, "C.DN"));
        Scan(c, true);
        Assert.Equal(1, Int(c, "C.POS"));
        At(c, "C.IN").SetBool(false);
        Scan(c, true);
        Assert.Equal(3, Int(c, "C.POS"));
        At(c, "C.IN").SetBool(false);
        Scan(c, true);
        Assert.False(Bit(c, "C.FD"));
        Assert.True(Bit(c, "C.DN"));
    }

    [Fact]
    public void ForRunsTheRoutineUntilTheIndexPassesTheTerminalValue()
    {
        var c = Start(new Dictionary<string, string[]>
        {
            ["MainRoutine"] = ["XIC(Go)FOR(Loop,I,1,5,2)ADD(After,1,After);"],
            ["Loop"] = ["ADD(Total,I,Total);"],
        });
        Scan(c, true);
        Assert.Equal(9, Int(c, "Total"));
        Assert.Equal(7, Int(c, "I"));
        Assert.Equal(1, Int(c, "After"));
        Scan(c, false);
        Assert.Equal(9, Int(c, "Total"));
    }

    [Fact]
    public void ForCountsDownWithANegativeStep()
    {
        var c = Start(new Dictionary<string, string[]>
        {
            ["MainRoutine"] = ["FOR(Loop,I,3,1,-1);"], ["Loop"] = ["ADD(Total,1,Total);"],
        });
        Scan(c, true);
        Assert.Equal(3, Int(c, "Total"));
        Assert.Equal(0, Int(c, "I"));
    }

    [Fact]
    public void BrkEndsOnlyTheInnermostForEvenFromASubroutine()
    {
        var c = Start(new Dictionary<string, string[]>
        {
            ["MainRoutine"] = ["BRK()FOR(Outer,I,1,3,1)ADD(After,1,After);"],
            ["Outer"] = ["FOR(Inner,J,1,10,1);", "ADD(Total,100,Total);"],
            ["Inner"] = ["JSR(Leaf,0);", "ADD(Total,1,Total);"],
            ["Leaf"] = ["EQ(J,3)BRK();", "NOP();"],
        });
        Scan(c, true);
        Assert.Equal(3 * (2 + 100), Int(c, "Total"));
        Assert.Equal(1, Int(c, "After"));
    }

    [Fact]
    public void AForThatNeverEndsIsAWatchdogFaultEvenWithAnEmptyRoutine()
    {
        var c = Start(new Dictionary<string, string[]> { ["MainRoutine"] = ["FOR(Loop,I,0,1,0);"], ["Loop"] = [] });
        c.Scan();
        Assert.Equal((6, 1), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void ForsNestedPastTheLimitAreMajorFaultType4Code94()
    {
        var c = Start(new Dictionary<string, string[]> { ["MainRoutine"] = ["FOR(Loop,I,0,0,1);"], ["Loop"] = ["FOR(Loop,J,0,0,1);"] });
        c.Scan();
        Assert.Equal((4, 94), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Theory]
    [InlineData("FAL(C,5,0,0,A[0],1);")]
    [InlineData("FAL(C,5,0,SOME,A[0],1);")]
    [InlineData("FAL(C,5,0,ALL,A[0],A[0] = 1);")]
    [InlineData("FOR(Nowhere,I,0,1,1);")]
    [InlineData("FOR(MainRoutine,S[0],0,1,1);")]
    public void WrongOperandsDoNotVerify(string rung)
    {
        var controller = new Controller(ControllerModel.L16ER);
        foreach (var (name, type, length) in Tags)
        {
            controller.Tags.Add(new Tag(name, type, length));
        }
        var program = new Core.Program("MainProgram");
        program.Routines.Add(new Routine("MainRoutine"));
        program.Routines[0].Rungs.Add(Rung.Parse(rung));
        controller.Programs.Add(program);
        Assert.NotEmpty(controller.Verify());
    }
}
