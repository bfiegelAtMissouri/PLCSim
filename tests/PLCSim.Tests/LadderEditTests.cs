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
}
