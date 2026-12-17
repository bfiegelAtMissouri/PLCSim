// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

/// <summary>JSR, SBR, RET, JMP, and LBL, as 1756-RM003 describes them.</summary>
public class ProgramControlTests
{
    /// <summary>A project with a main routine and subroutines, each given as rungs of text, and DINT and BOOL tags
    /// named in <paramref name="tags"/> (a name ending in "?" is a BOOL).</summary>
    private static Controller Project(Dictionary<string, string[]> routines, params string[] tags)
    {
        var controller = new Controller(ControllerModel.L16ER);
        foreach (string name in tags)
        {
            controller.Tags.Add(name.EndsWith('?') ? new Tag(name[..^1], AtomicType.Bool) : new Tag(name, AtomicType.Dint));
        }
        var program = new Core.Program("MainProgram");
        foreach (var (name, rungs) in routines)
        {
            var routine = new Routine(name);
            routine.Rungs.AddRange(rungs.Select(text => Rung.Parse(text)));
            program.Routines.Add(routine);
        }
        controller.Programs.Add(program);
        return controller;
    }

    private static Controller Running(Dictionary<string, string[]> routines, params string[] tags)
    {
        var controller = Project(routines, tags);
        Assert.Empty(controller.Verify());
        Assert.Empty(controller.GoToRun());
        return controller;
    }

    private static long Int(Controller controller, string tag) => controller.Tags.Find(tag)!.Ref.GetInteger();

    private static void Set(Controller controller, string tag, long value) => controller.Tags.Find(tag)!.Ref.SetInteger(value);

    [Fact]
    public void JsrRunsTheSubroutineOnceAndGoesOnAfterIt()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["JSR(Sub,0);", "ADD(Order,10,Order);"],
            ["Sub"] = ["MUL(Order,2,Order);"],
        }, "Order");
        Set(c, "Order", 1);
        c.Scan();
        Assert.Equal(12, Int(c, "Order"));
    }

    [Fact]
    public void AFalseJsrDoesNotRunTheSubroutineAndItsOutputsKeepTheirState()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["XIC(Call)JSR(Sub,0);"],
            ["Sub"] = ["XIC(Input)OTE(Output);"],
        }, "Call?", "Input?", "Output?");
        c.Tags.Find("Call")!.Ref.SetBool(true);
        c.Tags.Find("Input")!.Ref.SetBool(true);
        c.Scan();
        Assert.True(c.Tags.Find("Output")!.Ref.GetBool());
        c.Tags.Find("Call")!.Ref.SetBool(false);
        c.Tags.Find("Input")!.Ref.SetBool(false);
        c.Scan();
        Assert.True(c.Tags.Find("Output")!.Ref.GetBool());
    }

    [Fact]
    public void ParametersPassInThroughSbrAndBackThroughRet()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["JSR(Square,1,Value,Result);"],
            ["Square"] = ["SBR(X);", "MUL(X,X,Y);", "RET(Y);"],
        }, "Value", "Result", "X", "Y");
        Set(c, "Value", 7);
        c.Scan();
        Assert.Equal(49, Int(c, "Result"));
    }

    [Fact]
    public void ImmediateInputParametersPass()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["JSR(Square,1,5,Result);"],
            ["Square"] = ["SBR(X);", "MUL(X,X,Y);", "RET(Y);"],
        }, "Result", "X", "Y");
        c.Scan();
        Assert.Equal(25, Int(c, "Result"));
    }

    [Fact]
    public void ATrueRetEndsTheSubroutineAndTheRestIsNotScanned()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["JSR(Sub,0,Result);"],
            ["Sub"] = ["XIC(Early)RET(1);", "RET(3);", "MOVE(99,Never);"],
        }, "Early?", "Result", "Never");
        c.Tags.Find("Early")!.Ref.SetBool(true);
        c.Scan();
        Assert.Equal(1, Int(c, "Result"));
        c.Tags.Find("Early")!.Ref.SetBool(false);
        c.Scan();
        Assert.Equal(3, Int(c, "Result"));
        Assert.Equal(0, Int(c, "Never"));
    }

    [Fact]
    public void SubroutinesNest()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["JSR(Outer,0);"],
            ["Outer"] = ["ADD(Depth,1,Depth);", "JSR(Inner,0);"],
            ["Inner"] = ["ADD(Depth,10,Depth);"],
        }, "Depth");
        c.Scan();
        Assert.Equal(11, Int(c, "Depth"));
    }

    [Fact]
    public void FewerJsrInputsThanTheSbrTakesIsMajorFault4Code31()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["JSR(Sub,1,5);"],
            ["Sub"] = ["SBR(A,B);"],
        }, "A", "B");
        c.Scan();
        Assert.Equal(ControllerMode.Faulted, c.Mode);
        Assert.Equal((4, 31), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void FewerRetParametersThanTheJsrTakesIsMajorFault4Code31()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["JSR(Sub,0,A,B);"],
            ["Sub"] = ["RET(1);"],
        }, "A", "B");
        c.Scan();
        Assert.Equal((4, 31), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void ARetInTheMainRoutineIsMajorFault4Code31()
    {
        var c = Running(new() { ["MainRoutine"] = ["RET();"] });
        c.Scan();
        Assert.Equal((4, 31), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void ARetInTheMainRoutineCalledByJsrIsMajorFault4Code31()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["XIC(Again)OTU(Again)JSR(MainRoutine,0);", "RET();"],
        }, "Again?");
        c.Tags.Find("Again")!.Ref.SetBool(true);
        c.Scan();
        Assert.Equal((4, 31), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void PrescanRunsEverySubroutineRegardlessOfRungCondition()
    {
        var c = Project(new()
        {
            ["MainRoutine"] = ["XIC(Never)JSR(Sub,0);"],
            ["Sub"] = ["RET();", "OTE(Light);"],
            ["Unused"] = ["OTE(Other);"],
        }, "Never?", "Light?", "Other?");
        c.Tags.Find("Light")!.Ref.SetBool(true);
        c.Tags.Find("Other")!.Ref.SetBool(true);
        Assert.Empty(c.GoToRun());
        // The OTE after the RET is prescanned (cleared); a routine no JSR calls is not.
        Assert.False(c.Tags.Find("Light")!.Ref.GetBool());
        Assert.True(c.Tags.Find("Other")!.Ref.GetBool());
    }

    [Fact]
    public void ARecursiveSubroutineIsPrescannedAndARunawayRecursionFaultsTheWatchdog()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["JSR(Sub,0);"],
            ["Sub"] = ["JSR(Sub,0);"],
        });
        Assert.Equal(ControllerMode.Run, c.Mode);
        c.Scan();
        Assert.Equal((6, 1), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void ATrueJmpSkipsToItsLabelAndJumpedRungsAreNotScanned()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["XIC(Skip)JMP(Ahead);", "ADD(Skipped,1,Skipped);", "LBL(Ahead)ADD(Reached,1,Reached);"],
        }, "Skip?", "Skipped", "Reached");
        c.Tags.Find("Skip")!.Ref.SetBool(true);
        c.Scan();
        Assert.Equal((0, 1), (Int(c, "Skipped"), Int(c, "Reached")));
        c.Tags.Find("Skip")!.Ref.SetBool(false);
        c.Scan();
        Assert.Equal((1, 2), (Int(c, "Skipped"), Int(c, "Reached")));
    }

    [Fact]
    public void ATrueJmpEndsItsRungAtOnceSoTheInstructionsAfterItDoNotRun()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["XIC(Skip)JMP(Ahead)ADD(After,1,After);", "LBL(Ahead)NOP();"],
        }, "Skip?", "After");
        c.Tags.Find("Skip")!.Ref.SetBool(true);
        c.Scan();
        Assert.Equal(0, Int(c, "After"));
    }

    [Fact]
    public void AJmpBackwardRepeatsLogic()
    {
        var c = Running(new()
        {
            ["MainRoutine"] = ["LBL(Again)ADD(Count,1,Count);", "LT(Count,5)JMP(Again);"],
        }, "Count");
        c.Scan();
        Assert.Equal(5, Int(c, "Count"));
    }

    [Fact]
    public void AnEndlessJmpLoopFaultsTheWatchdog()
    {
        var c = Running(new() { ["MainRoutine"] = ["LBL(Forever)JMP(Forever);"] });
        c.Scan();
        Assert.Equal((6, 1), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void AJmpToALabelThatDoesNotExistIsMajorFault4Code42()
    {
        var c = Running(new() { ["MainRoutine"] = ["JMP(Nowhere);"] });
        c.Scan();
        Assert.Equal((4, 42), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Theory]
    [InlineData("XIC(A)LBL(Here);", "LBL must be the first instruction on its rung.")]
    [InlineData("JSR(Missing,0);", "has no routine named Missing")]
    [InlineData("JSR(Sub,3,A);", "second operand is the number of input parameters")]
    [InlineData("JMP(1abc);", "must be a label name")]
    public void VerifyFindsProgramControlMistakes(string rung, string error)
    {
        var c = Project(new() { ["MainRoutine"] = [rung], ["Sub"] = ["NOP();"] }, "A?");
        Assert.Contains(c.Verify(), message => message.Contains(error, StringComparison.Ordinal));
    }

    [Fact]
    public void VerifyFindsAnSbrThatIsNotFirstAndRepeatedLabels()
    {
        var c = Project(new()
        {
            ["MainRoutine"] = ["LBL(Twice)NOP();", "LBL(Twice)NOP();"],
            ["Sub"] = ["NOP();", "SBR(A);"],
        }, "A");
        var errors = c.Verify();
        Assert.Contains(errors, message => message.Contains("SBR must be the first instruction", StringComparison.Ordinal));
        Assert.Contains(errors, message => message.Contains("Twice is used 2 times", StringComparison.Ordinal));
    }

    [Fact]
    public void JsrSbrAndRetRoundTripAsRungText()
    {
        foreach (string text in new[] { "JSR(Sub,2,A,5,B);", "SBR(X,Y);", "RET(Z);", "RET();", "JMP(L1);", "LBL(L1)NOP();" })
        {
            Assert.Equal(text, Rung.Parse(text).Text);
        }
    }
}
