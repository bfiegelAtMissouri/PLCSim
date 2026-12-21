// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

/// <summary>SWPB, CPS, SIZE, AVE, STD, and SRT, as 1756-RM018 describes them.</summary>
public class FileMiscTests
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

    /// <summary>Verifies, enters the rungs' values, and goes to Run.</summary>
    private static Controller Start(string[] rungs, params (string Name, DataType Type, int Length)[] tags)
    {
        var controller = Make(rungs, tags);
        Assert.Empty(controller.Verify());
        foreach (var program in controller.Programs)
        {
            foreach (var rung in program.Routines.SelectMany(r => r.Rungs))
            {
                controller.ApplyRungValues(program, rung);
            }
        }
        Assert.Empty(controller.GoToRun());
        return controller;
    }

    private static List<string> VerifyErrors(string rung, params (string Name, DataType Type, int Length)[] tags) =>
        Make([rung], tags).Verify();

    private static DataRef At(Controller controller, string operand) => Operand.Parse(operand).Resolve(null, controller.Tags);

    private static long Int(Controller controller, string operand) => At(controller, operand).GetInteger();

    private static void Set(Controller controller, string operand, long value) => At(controller, operand).SetInteger(value);

    private static bool Bit(Controller controller, string operand) => At(controller, operand).GetBool();

    private static void Fill(Controller controller, string array, params long[] values)
    {
        for (int i = 0; i < values.Length; ++i)
        {
            Set(controller, $"{array}[{i}]", values[i]);
        }
    }

    [Theory]
    [InlineData("REVERSE", 0x44434241)]
    [InlineData("WORD", 0x43444142)]
    [InlineData("HIGHLOW", 0x42414443)]
    public void SwpbRearrangesTheBytesOfADintAsTheOrderModeSays(string mode, long expected)
    {
        var c = Start([$"SWPB(Source,{mode},Dest);"], ("Source", AtomicType.Dint, 0), ("Dest", AtomicType.Dint, 0));
        Set(c, "Source", 0x41424344);
        c.Scan();
        Assert.Equal(expected, Int(c, "Dest"));
    }

    [Fact]
    public void SwpbSwapsTheTwoBytesOfAnIntAndSignExtendsIntoADint()
    {
        var c = Start(["SWPB(Source,WORD,Narrow);", "SWPB(Source,REVERSE,Wide);"],
            ("Source", AtomicType.Int, 0), ("Narrow", AtomicType.Int, 0), ("Wide", AtomicType.Dint, 0));
        Set(c, "Source", 0x00FF);
        c.Scan();
        Assert.Equal(unchecked((short)0xFF00), Int(c, "Narrow"));
        Assert.Equal(-256, Int(c, "Wide"));
    }

    [Fact]
    public void SwpbOnAFalseRungDoesNothing()
    {
        var c = Start(["XIC(Go)SWPB(Source,REVERSE,Dest);"],
            ("Go", AtomicType.Bool, 0), ("Source", AtomicType.Dint, 0), ("Dest", AtomicType.Dint, 0));
        Set(c, "Source", 0x01020304);
        c.Scan();
        Assert.Equal(0, Int(c, "Dest"));
    }

    [Theory]
    [InlineData("SWPB(D,BOTH,D2);", "must be REVERSE, WORD or HIGHLOW")]
    [InlineData("SWPB(D,WORD,I);", "must be a DINT when the Source is a DINT")]
    [InlineData("SWPB(S,WORD,D);", "must be an INT or DINT, not a SINT")]
    public void VerifyFindsSwpbMistakes(string rung, string error)
    {
        var errors = VerifyErrors(rung, ("D", AtomicType.Dint, 0), ("D2", AtomicType.Dint, 0), ("I", AtomicType.Int, 0),
            ("S", AtomicType.Sint, 0));
        Assert.Contains(errors, message => message.Contains(error, StringComparison.Ordinal));
    }

    [Fact]
    public void CpsCopiesAsCopDoes()
    {
        var c = Start(["CPS(From[0],To[0],3);"], ("From", AtomicType.Dint, 4), ("To", AtomicType.Dint, 4));
        Fill(c, "From", 7, 8, 9, 10);
        c.Scan();
        Assert.Equal([7L, 8, 9, 0], Enumerable.Range(0, 4).Select(i => Int(c, $"To[{i}]")));
    }

    [Fact]
    public void SizeStoresTheNumberOfElementsInTheArray()
    {
        var c = Start(["SIZE(Values,0,Count);", "SIZE(Values[3],0,Real);"],
            ("Values", AtomicType.Int, 10), ("Count", AtomicType.Dint, 0), ("Real", AtomicType.Real, 0));
        c.Scan();
        Assert.Equal(10, Int(c, "Count"));
        Assert.Equal(10f, At(c, "Real").GetReal());
    }

    [Theory]
    [InlineData("SIZE(Single,0,Count);", "must be an array tag")]
    [InlineData("SIZE(Values,1,Count);", "Dimension to Vary must be 0")]
    public void VerifyFindsSizeMistakes(string rung, string error)
    {
        var errors = VerifyErrors(rung, ("Single", AtomicType.Dint, 0), ("Values", AtomicType.Dint, 4), ("Count", AtomicType.Dint, 0));
        Assert.Contains(errors, message => message.Contains(error, StringComparison.Ordinal));
    }

    private static readonly (string, DataType, int)[] averageTags =
    [
        ("Go", AtomicType.Bool, 0), ("Values", AtomicType.Dint, 4), ("Whole", AtomicType.Dint, 0),
        ("Real", AtomicType.Real, 0), ("Ctl", StructType.Control, 0), ("Ctl2", StructType.Control, 0),
    ];

    [Fact]
    public void AveAveragesTheElementsAndRoundsIntoAnIntegerAsTheReferenceExampleDoes()
    {
        var c = Start(["XIC(Go)AVE(Values[0],0,Whole,Ctl,4,0);", "XIC(Go)AVE(Values[0],0,Real,Ctl2,4,0);"], averageTags);
        Fill(c, "Values", 19, 14, 9, 4);
        Set(c, "Go", 1);
        c.Scan();
        Assert.Equal(12, Int(c, "Whole"));
        Assert.Equal(11.5f, At(c, "Real").GetReal());
        Assert.True(Bit(c, "Ctl.EN"));
        Assert.True(Bit(c, "Ctl.DN"));
        Assert.Equal(4, Int(c, "Ctl.POS"));
    }

    [Fact]
    public void AveRunsOnceForEachFalseToTrueRung()
    {
        var c = Start(["XIC(Go)AVE(Values[0],0,Whole,Ctl,4,0);"], averageTags);
        Fill(c, "Values", 4, 4, 4, 4);
        Set(c, "Go", 1);
        c.Scan();
        Fill(c, "Values", 8, 8, 8, 8);
        c.Scan();
        Assert.Equal(4, Int(c, "Whole"));
        Set(c, "Go", 0);
        c.Scan();
        Assert.False(Bit(c, "Ctl.DN"));
        Assert.Equal(0, Int(c, "Ctl.POS"));
        Set(c, "Go", 1);
        c.Scan();
        Assert.Equal(8, Int(c, "Whole"));
    }

    [Fact]
    public void AveReadingPastTheEndOfTheArraySetsErAndStaysStoppedUntilErIsCleared()
    {
        var c = Start(["XIC(Go)AVE(Values[1],0,Whole,Ctl,4,0);"], averageTags);
        Set(c, "Whole", -1);
        Set(c, "Go", 1);
        c.Scan();
        Assert.True(Bit(c, "Ctl.ER"));
        Assert.False(Bit(c, "Ctl.DN"));
        Assert.Equal(-1, Int(c, "Whole"));
        Assert.Null(c.MajorFault);
        Set(c, "Go", 0);
        c.Scan();
        Assert.True(Bit(c, "Ctl.ER"));
    }

    [Fact]
    public void AveWithANegativeLengthIsMajorFault4Code21()
    {
        var c = Start(["AVE(Values[0],0,Whole,Ctl,-1,0);"], averageTags);
        c.Scan();
        Assert.Equal((4, 21), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void StdIsTheSampleStandardDeviation()
    {
        var c = Start(["STD(Values[0],0,Real,Ctl,8,0);"],
            ("Values", AtomicType.Dint, 8), ("Real", AtomicType.Real, 0), ("Ctl", StructType.Control, 0));
        Fill(c, "Values", 2, 4, 4, 4, 5, 5, 7, 9);
        c.Scan();
        Assert.Equal(Math.Sqrt(32.0 / 7), At(c, "Real").GetReal(), 5);
        Assert.True(Bit(c, "Ctl.DN"));
    }

    [Fact]
    public void StdOnAFalseRungClearsItsStatusAndPosition()
    {
        var c = Start(["XIC(Go)STD(Values[0],0,Real,Ctl,4,0);"],
            ("Go", AtomicType.Bool, 0), ("Values", AtomicType.Dint, 4), ("Real", AtomicType.Real, 0), ("Ctl", StructType.Control, 0));
        Set(c, "Go", 1);
        c.Scan();
        Assert.True(Bit(c, "Ctl.DN"));
        Set(c, "Go", 0);
        c.Scan();
        Assert.False(Bit(c, "Ctl.EN"));
        Assert.False(Bit(c, "Ctl.DN"));
        Assert.Equal(0, Int(c, "Ctl.POS"));
    }

    [Fact]
    public void SrtSortsTheElementsIntoAscendingOrderOnceForEachFalseToTrueRung()
    {
        var c = Start(["XIC(Go)SRT(Values[1],0,Ctl,3,0);"],
            ("Go", AtomicType.Bool, 0), ("Values", AtomicType.Dint, 5), ("Ctl", StructType.Control, 0));
        Fill(c, "Values", 50, 9, -3, 4, 1);
        Set(c, "Go", 1);
        c.Scan();
        Assert.Equal([50L, -3, 4, 9, 1], Enumerable.Range(0, 5).Select(i => Int(c, $"Values[{i}]")));
        Assert.True(Bit(c, "Ctl.EN"));
        Assert.True(Bit(c, "Ctl.DN"));
        Set(c, "Values[1]", 100);
        c.Scan();
        Assert.Equal(100, Int(c, "Values[1]"));
        Set(c, "Go", 0);
        c.Scan();
        Assert.False(Bit(c, "Ctl.DN"));
    }

    [Fact]
    public void SrtSortsRealValues()
    {
        var c = Start(["SRT(Values[0],0,Ctl,3,0);"], ("Values", AtomicType.Real, 3), ("Ctl", StructType.Control, 0));
        At(c, "Values[0]").SetReal(2.5f);
        At(c, "Values[1]").SetReal(-1.25f);
        At(c, "Values[2]").SetReal(0f);
        c.Scan();
        Assert.Equal([-1.25f, 0f, 2.5f], Enumerable.Range(0, 3).Select(i => At(c, $"Values[{i}]").GetReal()));
    }

    [Theory]
    [InlineData(4, 4, 20)]
    [InlineData(-1, 4, 21)]
    public void SrtFaultsOnALengthPastTheArrayOrBelowZero(int length, int type, int code)
    {
        var c = Start([$"SRT(Values[0],0,Ctl,{length},0);"], ("Values", AtomicType.Dint, 3), ("Ctl", StructType.Control, 0));
        c.Scan();
        Assert.Equal((type, code), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Theory]
    [InlineData("SWPB(A,HIGHLOW,B);")]
    [InlineData("CPS(A[0],B[0],2);")]
    [InlineData("SIZE(A,0,B);")]
    [InlineData("AVE(A[0],0,B,C,4,0);")]
    [InlineData("STD(A[0],0,B,C,4,0);")]
    [InlineData("SRT(A[0],0,C,4,0);")]
    [InlineData("XIC(A)MCR();")]
    [InlineData("TND();")]
    [InlineData("UID();")]
    [InlineData("UIE();")]
    public void TheNewInstructionsRoundTripAsRungText(string text) => Assert.Equal(text, Rung.Parse(text).Text);
}
