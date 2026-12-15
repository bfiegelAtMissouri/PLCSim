// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

public class LadderEditTests
{
    [Fact]
    public void ANewJsrPassesNoParameters() =>
        Assert.Equal("JSR(?,0);", new Rung([LadderEdit.NewInstruction("JSR")]).Text);

    [Fact]
    public void ACopiedBranchIsWrittenAsRungTextWithoutTheSemicolon()
    {
        var rung = Rung.Parse("[XIC(A),XIC(B)]OTE(C);");
        Assert.Equal("[XIC(A),XIC(B)]", RungText.FormatElements([rung.Elements[0]]));
    }

    [Fact]
    public void PastedElementsGoAfterTheSelectedInstructionInOrder()
    {
        var rung = Rung.Parse("XIC(A)OTE(B);");
        var at = LadderCursor.Select(rung, rung.Elements[0])!;
        var next = LadderEdit.Paste(at, RungText.Parse("XIO(C)[XIC(D),XIC(E)]"));
        Assert.Equal("XIC(A)XIO(C)[XIC(D),XIC(E)]OTE(B);", rung.Text);
        Assert.IsType<BranchElement>(next.Element);
    }

    [Fact]
    public void PastedTextSplitsIntoRungsAtSemicolonsOutsideParentheses()
    {
        Assert.Equal(["XIC(A)OTE(B);", "CPT(X,A;B);", "NOP();"],
            RungText.SplitRungs("XIC(A)OTE(B);\nCPT(X,A;B); NOP();"));
    }

    [Fact]
    public void NewInstructionsHaveAQuestionMarkForEachOperand() =>
        Assert.Equal("TON(?,?,?);", new Rung([LadderEdit.NewInstruction("TON")]).Text);

    [Fact]
    public void InsertGoesAfterTheSelectedInstruction()
    {
        var rung = Rung.Parse("XIC(A)OTE(B);");
        var at = LadderCursor.Select(rung, rung.Elements[0])!;
        var next = LadderEdit.Insert(at, LadderEdit.NewInstruction("XIO"));
        Assert.Equal("XIC(A)XIO(?)OTE(B);", rung.Text);
        Assert.Same(rung.Elements[1], next.Element);
    }

    [Fact]
    public void InsertGoesAtAnInsertionPoint()
    {
        var rung = Rung.Parse("OTE(B);");
        LadderEdit.Insert(new LadderCursor(rung, rung.Elements, 0), LadderEdit.NewInstruction("XIC"));
        Assert.Equal("XIC(?)OTE(B);", rung.Text);
    }

    [Fact]
    public void BranchAroundAnInstructionMakesAParallelLeg()
    {
        var rung = Rung.Parse("XIC(Start)XIO(Stop)OTE(Motor);");
        var branch = LadderEdit.AddBranch(LadderCursor.Select(rung, rung.Elements[0])!);
        Assert.Equal("[XIC(Start),]XIO(Stop)OTE(Motor);", rung.Text);
        var leg = ((BranchElement)branch.Element!).Legs[1];
        LadderEdit.Insert(new LadderCursor(rung, leg, 0), new InstructionElement("XIC", ["Motor"]));
        Assert.Equal("[XIC(Start),XIC(Motor)]XIO(Stop)OTE(Motor);", rung.Text);
    }

    [Fact]
    public void LegsCanBeAddedAndEmptyLegsDeleted()
    {
        var rung = Rung.Parse("[XIC(A),XIC(B)]OTE(C);");
        var branch = (BranchElement)rung.Elements[0];
        var leg = LadderEdit.AddLeg(rung, branch);
        Assert.Equal("[XIC(A),XIC(B),]OTE(C);", rung.Text);
        LadderEdit.Delete(leg);
        Assert.Equal("[XIC(A),XIC(B)]OTE(C);", rung.Text);
    }

    [Fact]
    public void DeletingTheLastSpareLegRemovesTheBranch()
    {
        var rung = Rung.Parse("[XIC(A),]OTE(C);");
        var empty = ((BranchElement)rung.Elements[0]).Legs[1];
        LadderEdit.Delete(new LadderCursor(rung, empty, 0));
        Assert.Equal("XIC(A)OTE(C);", rung.Text);
    }

    [Fact]
    public void DeletingAnInstructionLeavesAnInsertionPoint()
    {
        var rung = Rung.Parse("XIC(A)XIO(B)OTE(C);");
        var next = LadderEdit.Delete(LadderCursor.Select(rung, rung.Elements[1])!)!;
        Assert.Equal("XIC(A)OTE(C);", rung.Text);
        Assert.Null(next.Element);
        Assert.Equal(1, next.Index);
    }

    [Fact]
    public void ElementsInsideBranchesCanBeSelected()
    {
        var rung = Rung.Parse("[XIC(A),XIC(B)XIO(D)]OTE(C);");
        var inner = ((BranchElement)rung.Elements[0]).Legs[1][1];
        var at = LadderCursor.Select(rung, inner)!;
        LadderEdit.Insert(at, new InstructionElement("XIC", ["E"]));
        Assert.Equal("[XIC(A),XIC(B)XIO(D)XIC(E)]OTE(C);", rung.Text);
    }

    [Fact]
    public void EmptyLegsRunAsAShortCircuit()
    {
        var controller = new PLCSim.Core.Controller(PLCSim.Core.ControllerModel.L16ER);
        controller.Tags.Add(new PLCSim.Core.Data.Tag("A", PLCSim.Core.Data.AtomicType.Bool));
        controller.Tags.Add(new PLCSim.Core.Data.Tag("C", PLCSim.Core.Data.AtomicType.Bool));
        var program = new PLCSim.Core.Program("MainProgram");
        var routine = new PLCSim.Core.Routine("MainRoutine");
        routine.Rungs.Add(Rung.Parse("[XIC(A),]OTE(C);"));
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        Assert.Empty(controller.GoToRun());
        controller.Scan();
        Assert.True(PLCSim.Core.Data.Operand.Parse("C").Resolve(null, controller.Tags).GetBool());
    }
    [Fact]
    public void DraggingAnInstructionLaterOnItsWireMovesIt()
    {
        var rung = Rung.Parse("XIC(A)XIC(B)OTE(C);");
        var moved = LadderEdit.Move(LadderCursor.Select(rung, rung.Elements[0])!, new LadderCursor(rung, rung.Elements, 2), copy: false);
        Assert.Equal("XIC(B)XIC(A)OTE(C);", rung.Text);
        Assert.Same(rung.Elements[1], moved!.Element);
    }

    [Fact]
    public void DraggingAnInstructionIntoABranchLegOfAnotherRungMovesIt()
    {
        var from = Rung.Parse("XIC(A)OTE(B);");
        var to = Rung.Parse("[XIC(C),XIC(D)]OTE(E);");
        var leg = ((BranchElement)to.Elements[0]).Legs[1];
        LadderEdit.Move(LadderCursor.Select(from, from.Elements[0])!, new LadderCursor(to, leg, 1), copy: false);
        Assert.Equal("OTE(B);", from.Text);
        Assert.Equal("[XIC(C),XIC(D)XIC(A)]OTE(E);", to.Text);
    }

    [Fact]
    public void DraggingWithCopyLeavesTheOriginal()
    {
        var rung = Rung.Parse("XIC(A)OTE(B);");
        var copied = LadderEdit.Move(LadderCursor.Select(rung, rung.Elements[1])!, LadderCursor.Select(rung, rung.Elements[1])!, copy: true);
        Assert.Equal("XIC(A)OTE(B)OTE(B);", rung.Text);
        Assert.NotSame(rung.Elements[1], copied!.Element);
    }

    [Fact]
    public void ABranchCannotBeDroppedIntoItself()
    {
        var rung = Rung.Parse("[XIC(A),[XIC(B),XIC(C)]]OTE(D);");
        var branch = (BranchElement)rung.Elements[0];
        var inner = ((BranchElement)branch.Legs[1][0]).Legs[0];
        Assert.Null(LadderEdit.Move(LadderCursor.Select(rung, branch)!, new LadderCursor(rung, inner, 0), copy: false));
        Assert.Equal("[XIC(A),[XIC(B),XIC(C)]]OTE(D);", rung.Text);
    }

    [Theory]
    [InlineData(0, 1, 4, false, "C;D;A;B;", 2)]
    [InlineData(2, 3, 0, false, "C;D;A;B;", 0)]
    [InlineData(1, 1, 2, false, "A;B;C;D;", 1)]
    [InlineData(0, 0, 4, true, "A;B;C;D;A;", 4)]
    public void SelectedRungsMoveOrCopyAsAGroup(int first, int last, int to, bool copy, string expected, int firstAfter)
    {
        var rungs = new[] { "A", "B", "C", "D" }.Select(name => Rung.Parse($"OTE({name});")).ToList();
        int at = LadderEdit.MoveRungs(rungs, first, last, to, copy);
        Assert.Equal(expected, string.Concat(rungs.Select(rung => rung.Text.Replace("OTE(", "").Replace(")", ""))));
        Assert.Equal(firstAfter, at);
    }
}
