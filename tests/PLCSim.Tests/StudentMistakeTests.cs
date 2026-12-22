// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;
using Xunit;

namespace PLCSim.Tests;

/// <summary>What happens to half-finished rungs, mistyped operands, and damaged files.</summary>
public sealed class StudentMistakeTests
{
    private static (Controller Controller, Program Program, InstructionElement Timer) MakeTimer()
    {
        var controller = new Controller(ControllerModel.L16ER);
        var rung = Rung.Parse("XIO(?)TON(?,?,?);");
        var program = new Program("P") { Routines = { new Routine("MainRoutine") { Rungs = { rung } } } };
        controller.Programs.Add(program);
        return (controller, program, rung.Instructions.Last());
    }

    private static void Enter(Controller controller, Program program, InstructionElement element, int index, string text)
    {
        string before = element.OperandTexts[index];
        LadderEdit.SetOperand(element, index, text);
        controller.ApplyEntered(program, element, index, before);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APresetIsKeptWhateverOrderTheRungIsFilledIn(bool tagFirst)
    {
        var (controller, program, timer) = MakeTimer();
        controller.Tags.Add(new Tag("Flash", StructType.Timer));
        foreach (int index in tagFirst ? new[] { 0, 1 } : [1, 0])
        {
            Enter(controller, program, timer, index, 0 == index ? "Flash" : "1000"); // the contact beside it still has no tag
        }
        Assert.Equal(1000, controller.Tags.Find("Flash")!.Ref.Member("PRE")!.Value.GetInteger());
    }

    [Fact]
    public void AnotherTimerBringsItsOwnPreset()
    {
        var (controller, program, timer) = MakeTimer();
        controller.Tags.Add(new Tag("Flash", StructType.Timer));
        controller.Tags.Add(new Tag("Slow", StructType.Timer)).Ref.Member("PRE")!.Value.SetInteger(5000);
        Enter(controller, program, timer, 0, "Flash");
        Enter(controller, program, timer, 1, "1000");
        Enter(controller, program, timer, 0, "Slow");
        Assert.Equal(5000, controller.Tags.Find("Slow")!.Ref.Member("PRE")!.Value.GetInteger());
        Assert.Equal("5000", timer.OperandTexts[1]);
    }

    [Theory]
    [InlineData("Start", true)]
    [InlineData("", true)]
    [InlineData("Parts[Index + 1].DN", true)]
    [InlineData("Local:1:I.Data.2", true)]
    [InlineData("Start)", false)]
    [InlineData("(", false)]
    [InlineData("Start,Stop", false)]
    [InlineData("Start OTE(Motor", false)]
    public void AnOperandMustReadBackFromTheRungsText(string text, bool allowed) =>
        Assert.Equal(allowed, LadderEdit.MayHold(new InstructionElement("XIC", ["?"]), 0, text));

    [Theory]
    [InlineData("CPT", 1, "(A + B[1,2]) * SIN(C)")]
    [InlineData("MOV", 0, "'a, b) c'")]
    [InlineData("GSV", 1, "")]
    public void ExpressionsAndTextMayHoldCommasAndParentheses(string mnemonic, int index, string text) =>
        Assert.True(LadderEdit.MayHold(new InstructionElement(mnemonic, ["?", "?"]), index, text));

    [Fact]
    public void ARungThatCannotBeReadSurvivesOnlineEditsAndCopying()
    {
        var rung = Rung.Read("XIC(Start", "note");
        Assert.NotNull(rung.Problem);
        var edit = new OnlineEdit(new Routine("R") { Rungs = { rung } });
        Assert.Equal(("XIC(Start", "note"), (edit.Pending.Rungs[0].Text, edit.Pending.Rungs[0].Comment));
        var rungs = new List<Rung> { rung };
        LadderEdit.MoveRungs(rungs, 0, 0, 1, copy: true);
        Assert.Equal("XIC(Start", rungs[1].Text);
    }

    [Theory]
    [InlineData("FAL(C,2147483647,0,ALL,N,1);")]
    [InlineData("FSC(C,2147483647,0,ALL,N>1);")]
    public void AnArrayLoopWithAMistakenLengthStopsWithAWatchdogFault(string text)
    {
        var (controller, program, _) = MakeTimer();
        controller.Tags.Add(new Tag("C", StructType.Control));
        controller.Tags.Add(new Tag("N", AtomicType.Dint));
        program.Routines[0].Rungs[0] = Rung.Parse(text);
        Assert.Empty(controller.VerifyRung(program, program.Routines[0].Rungs[0], program.Routines[0]));
        controller.ApplyRungValues(program, program.Routines[0].Rungs[0]);
        Assert.Empty(controller.GoToRun());
        controller.Advance(2000);
        Assert.Equal((6, 1), (controller.MajorFault!.Type, controller.MajorFault.Code));
    }

    [Theory]
    [InlineData("TON(Numbers[Index],100,0);", false)] // an INT is not a TIMER, wherever Index points now
    [InlineData("SRT(Numbers[Index],0,Controls[Index],2,0);", true)]
    [InlineData("TON(Timers[Index],100,0);", true)]
    [InlineData("SIZE(Numbers[Index],0,Numbers[0]);", true)]
    [InlineData("MOVE(Numbers[7],Numbers[0]);", false)] // an index written as a number is checked
    [InlineData("OTE(Numbers[0].[Index]);", true)]
    public void AnIndexInATagIsNotCheckedForItsValueOfNow(string text, bool verifies)
    {
        var (controller, program, _) = MakeTimer();
        controller.Tags.Add(new Tag("Index", AtomicType.Dint)).Ref.SetInteger(99);
        controller.Tags.Add(new Tag("Numbers", AtomicType.Int, 5));
        controller.Tags.Add(new Tag("Controls", StructType.Control, 5));
        controller.Tags.Add(new Tag("Timers", StructType.Timer, 5));
        var rung = Rung.Parse(text);
        program.Routines[0].Rungs[0] = rung;
        Assert.Equal(verifies, 0 == controller.VerifyRung(program, rung, program.Routines[0]).Count);
        if (verifies)
        {
            controller.ApplyRungValues(program, rung);
            Assert.Empty(controller.GoToRun());
            controller.Advance(2000);
            Assert.Equal((4, 20), (controller.MajorFault!.Type, controller.MajorFault.Code));
        }
    }

    [Theory]
    [InlineData("16#FFFFFFFFFFFFFFFFFFFF")]
    [InlineData("16#")]
    [InlineData("2#102")]
    [InlineData("16#-5")]
    public void ANumberThatCannotBeReadIsAMistakeNotACrash(string text)
    {
        var (controller, program, _) = MakeTimer();
        controller.Tags.Add(new Tag("N", AtomicType.Dint));
        program.Routines[0].Rungs[0] = Rung.Parse($"MOVE({text},N);");
        Assert.Single(controller.VerifyRung(program, program.Routines[0].Rungs[0], program.Routines[0]));
        Assert.NotNull(controller.Tags.Find("N")!.Ref.SetFromText(text));
    }

    [Fact]
    public void AFileWithAnArrayTooLargeOpensWithoutThatTag()
    {
        const string Text = "<RSLogix5000Content><Controller Name=\"T\" ProcessorType=\"1769-L16ER-BB1B\"><Tags><Tag Name=\"A\" TagType=\"Base\" DataType=\"DINT\" Dimensions=\"2147483648\"/></Tags></Controller></RSLogix5000Content>";
        var controller = L5xFile.Load(Text, out var notes);
        Assert.Contains(notes, note => note.Contains("2147483648", StringComparison.Ordinal));
        Assert.Contains("2147483648", L5xFile.Save(controller), StringComparison.Ordinal); // the file's own tag stays in it
        Assert.Throws<ArgumentException>(() => new Tag("A", AtomicType.Dint, [2_000_000_000, 2_000_000_000, 2_000_000_000]));
        Assert.Throws<ArgumentException>(() => new Tag("A", AtomicType.Dint, [2_097_152, 2_097_152, 2_097_152]));
    }
}
