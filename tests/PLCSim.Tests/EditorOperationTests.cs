// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

/// <summary>Selecting several instructions, moving a branch's ends, renaming tags, and online edits.</summary>
public class EditorOperationTests
{
    private static LadderCursor Range(Rung rung, List<RungElement> series, int from, int to) =>
        new(rung, series, from, series[from], series[to]);

    [Fact]
    public void SeveralInstructionsAreDeletedMovedCopiedAndBranchedTogether()
    {
        var rung = Rung.Parse("XIC(A)XIC(B)XIC(C)OTE(D);");
        LadderEdit.Delete(Range(rung, rung.Elements, 2, 1));
        Assert.Equal("XIC(A)OTE(D);", rung.Text);

        rung = Rung.Parse("XIC(A)XIC(B)XIC(C)OTE(D);");
        var moved = LadderEdit.Move(Range(rung, rung.Elements, 0, 1), new LadderCursor(rung, rung.Elements, 3), copy: false)!;
        Assert.Equal("XIC(C)XIC(A)XIC(B)OTE(D);", rung.Text);
        Assert.Equal(2, moved.Selected.Count);
        LadderEdit.Move(moved, new LadderCursor(rung, rung.Elements, 0), copy: true);
        Assert.Equal("XIC(A)XIC(B)XIC(C)XIC(A)XIC(B)OTE(D);", rung.Text);

        rung = Rung.Parse("XIC(A)XIC(B)OTE(D);");
        LadderEdit.AddBranch(Range(rung, rung.Elements, 0, 1));
        Assert.Equal("[XIC(A)XIC(B),]OTE(D);", rung.Text);
    }

    [Fact]
    public void ANewInstructionGoesAfterTheLastOneSelected()
    {
        var rung = Rung.Parse("XIC(A)XIC(B)OTE(D);");
        LadderEdit.Insert(Range(rung, rung.Elements, 1, 0), new InstructionElement("XIO", ["C"]));
        Assert.Equal("XIC(A)XIC(B)XIO(C)OTE(D);", rung.Text);
    }

    [Theory]
    [InlineData(true, false, 3, "XIC(A)[XIC(B)XIC(C),XIC(E)]OTE(D);")]
    [InlineData(false, false, 0, "[XIC(A)XIC(B),XIC(E)]XIC(C)OTE(D);")]
    [InlineData(true, true, 0, "XIC(A)[,XIC(E)]XIC(B)XIC(C)OTE(D);")]
    [InlineData(false, true, 1, "XIC(A)XIC(B)[,XIC(E)]XIC(C)OTE(D);")]
    [InlineData(true, false, 0, null)]
    [InlineData(false, false, 3, null)]
    public void ABranchEndTakesInOrLeavesTheInstructionsItPasses(bool right, bool onTopLeg, int index, string? expected)
    {
        var rung = Rung.Parse("XIC(A)[XIC(B),XIC(E)]XIC(C)OTE(D);");
        var branch = (BranchElement)rung.Elements[1];
        var cursor = LadderEdit.MoveBranchEnd(rung, branch, right, onTopLeg ? branch.Legs[0] : rung.Elements, index);
        Assert.Equal(null == expected, null == cursor);
        Assert.Equal(expected ?? "XIC(A)[XIC(B),XIC(E)]XIC(C)OTE(D);", rung.Text);
    }

    private static (Controller Controller, Core.Program Program, Routine Routine) Make(params string[] rungs)
    {
        var controller = new Controller(ControllerModel.L16ER);
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.AddRange(rungs.Select(text => Rung.Parse(text)));
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        return (controller, program, routine);
    }

    [Fact]
    public void RenamingATagChangesItsUsesAndNothingElse()
    {
        var (c, program, routine) = Make("XIC(Run.EN)XIC(Runs)CPT(Out[Run.ACC],ABS(Run.PRE) + 16#1F)JSR(Run,0);", "XIC(Short)OTE(Local:1:O.Data.0);");
        c.Tags.Add(new Tag("Run", StructType.Timer));
        c.Tags.AddAlias("Short", "Run.DN");
        TagEdit.Rename(c, null, "run", "Cycle");
        Assert.Equal("XIC(Cycle.EN)XIC(Runs)CPT(Out[Cycle.ACC],ABS(Cycle.PRE) + 16#1F)JSR(Run,0);", routine.Rungs[0].Text);
        Assert.Equal("Cycle.DN", c.Tags.FindAlias("Short"));
        Assert.Equal("Cycle", c.Tags.Find("CYCLE")!.Name);
        Assert.Null(c.Tags.Find("Run"));

        program.Tags.Add(new Tag("Cycle", StructType.Timer));
        TagEdit.Rename(c, null, "Cycle", "Other");
        Assert.Contains("XIC(Cycle.EN)", routine.Rungs[0].Text, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => TagEdit.Rename(c, null, "Other", "Short"));
        Assert.Throws<ArgumentException>(() => TagEdit.Rename(c, null, "Other", "2nd"));
    }

    [Fact]
    public void ChangingATagsTypeKeepsTheValuesThatFit()
    {
        var scope = new TagScope();
        var tag = scope.Add(new Tag("Level", AtomicType.Real) { Description = "Tank" });
        scope.Add(new Tag("After", AtomicType.Bool));
        tag.Ref.SetReal(41.6f);
        var changed = TagEdit.ChangeType(scope, "Level", AtomicType.Dint, 3);
        Assert.Equal(42, changed.Ref.GetInteger());
        Assert.Equal((3, "Tank"), (changed.Length, changed.Description));
        Assert.Equal(["Level", "After"], scope.Tags.Select(t => t.Name));
        Assert.Same(changed, scope.Find("level"));
    }

    [Fact]
    public void OnlineEditsRunOnlyOnceFinalizedAndUnchangedRungsKeepTheirState()
    {
        var (c, program, routine) = Make("ADD(N,1,N);", "TON(T,1000,0);");
        c.Tags.Add(new Tag("N", AtomicType.Dint));
        c.Tags.Add(new Tag("T", StructType.Timer));
        c.Tags.Find("T")!.Ref.Member("PRE")!.Value.SetInteger(1000);
        Assert.Empty(c.GoToRun());
        c.Advance(100_000);
        var timerRung = routine.Rungs[1];

        var edit = new OnlineEdit(routine);
        edit.Pending.Rungs[0] = Rung.Parse("ADD(N,1000000,N);");
        Assert.Equal([edit.Pending.Rungs[0]], edit.ChangedRungs());
        Assert.Empty(c.VerifyRung(program, edit.Pending.Rungs[0], edit.Pending));
        c.Advance(100_000);
        Assert.InRange(c.Tags.Find("N")!.Ref.GetInteger(), 190, 210);

        Assert.Empty(edit.Finalize(c, c.Programs[0]));
        c.Advance(1);
        c.Advance(1_000);
        Assert.True(c.Tags.Find("N")!.Ref.GetInteger() >= 1_000_000);
        Assert.Same(timerRung, routine.Rungs[1]);
        Assert.Equal(ControllerMode.Run, c.Mode);
        Assert.InRange(c.Tags.Find("T")!.Ref.Member("ACC")!.Value.GetInteger(), 195, 205);
    }

    [Fact]
    public void OnlineEditsWithErrorsLeaveTheRunningRoutineAsItWas()
    {
        var (c, _, routine) = Make("NOP();");
        Assert.Empty(c.GoToRun());
        var edit = new OnlineEdit(routine);
        edit.Pending.Rungs.Add(Rung.Parse("OTE(Missing);"));
        Assert.NotEmpty(edit.Finalize(c, c.Programs[0]));
        Assert.Equal("NOP();", Assert.Single(routine.Rungs).Text);
        c.Scan();
        Assert.Null(c.MajorFault);
    }
}
