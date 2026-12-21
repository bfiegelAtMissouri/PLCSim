// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

/// <summary>Structured text, as 1756-RM018 describes it, and the instructions only it has.</summary>
public class StructuredTextTests
{
    private static Controller Make(string text)
    {
        var c = new Controller(ControllerModel.L16ER);
        foreach (string name in new[] { "I", "J", "N", "Total" })
        {
            c.Tags.Add(new Tag(name, AtomicType.Dint));
        }
        foreach (string name in new[] { "A", "B", "Go" })
        {
            c.Tags.Add(new Tag(name, AtomicType.Bool));
        }
        c.Tags.Add(new Tag("R", AtomicType.Real));
        c.Tags.Add(new Tag("S", StructType.String));
        c.Tags.Add(new Tag("Row", AtomicType.Dint, 5));
        c.Tags.Add(new Tag("Ctl", StructType.Control));
        c.Tags.Add(new Tag("T", StructType.Predefined("FBD_TIMER")!));
        c.Tags.Add(new Tag("C", StructType.Predefined("FBD_COUNTER")!));
        c.Tags.Add(new Tag("Edge", StructType.Predefined("FBD_ONESHOT")!));
        var program = new Core.Program("MainProgram");
        program.Routines.Add(new Routine("MainRoutine", RoutineLanguage.StructuredText) { Text = text });
        c.Programs.Add(program);
        return c;
    }

    private static DataRef At(Controller c, string operand) => Operand.Parse(operand).Resolve(null, c.Tags);

    private static long Int(Controller c, string operand) => At(c, operand).GetInteger();

    private static Controller Run(string text, Action<Controller>? before = null)
    {
        var c = Make(text);
        before?.Invoke(c);
        Assert.Empty(c.GoToRun());
        c.Scan();
        return c;
    }

    [Theory]
    [InlineData("N := 2 + 3 * 4;", 14)]
    [InlineData("N := -2 ** 2;", -4)]
    [InlineData("N := (2 + 3) * 4 MOD 7;", 6)]
    [InlineData("N := 7 / 2;", 3)]
    [InlineData("N := 7.0 / 2;", 4)]
    [InlineData("N := 16#F0 AND 2#1010_0000 OR 1;", 0xA1)]
    [InlineData("N := NOT 0;", -1)]
    [InlineData("N := ABS(-5) + TRUNC(2.9);", 7)]
    [InlineData("n := sqrt(16); // case does not matter", 4)]
    [InlineData("N := 10L;", 10)]
    public void ExpressionsFollowTheOrderOfOperation(string text, int expected) => Assert.Equal(expected, Int(Run(text), "N"));

    [Theory]
    [InlineData("A := 1 < 2 AND 3 <> 4;", true)]
    [InlineData("A := NOT B & 2 > 1;", true)]
    [InlineData("A := 1 = 1 = B;", false)]
    [InlineData("A := 1; A := B = 0 XOR A;", false)]
    [InlineData("S := 'ab'; A := S < 'abc';", true)]
    [InlineData("A := Row[2].0 OR B;", false)]
    public void ConditionsAreBools(string text, bool expected) => Assert.Equal(expected, At(Run(text), "A").GetBool());

    [Theory]
    [InlineData(1, 10)]
    [InlineData(3, 20)]
    [InlineData(6, 30)]
    [InlineData(-1, 40)]
    [InlineData(9, 50)]
    public void CaseRunsTheFirstArmThatMatches(int selector, int expected)
    {
        var c = Run("""
            CASE I OF
                1: N := 10;
                2, 3: N := 20;
                4..7, 9..8: N := 30;
                -1: N := 40;
            ELSE
                N := 50;
            END_CASE;
            """, c => At(c, "I").SetInteger(selector));
        Assert.Equal(expected, Int(c, "N"));
    }

    [Fact]
    public void IfRunsTheFirstTrueBranch()
    {
        var c = Run("IF I > 10 THEN N := 1; ELSIF I > 5 THEN N := 2; ELSIF I > 4 THEN N := 3; ELSE N := 4; END_IF;", c => At(c, "I").SetInteger(7));
        Assert.Equal(2, Int(c, "N"));
    }

    [Fact]
    public void LoopsCountAndExit()
    {
        var c = Run("""
            FOR I := 0 TO 4 DO Row[I] := I * I; END_FOR;
            FOR I := 4 TO 0 BY -2 DO Total := Total + Row[I]; END_FOR;
            WHILE NOT B DO
                N := N + 1;
                IF N = 7 THEN EXIT; END_IF;
            END_WHILE;
            REPEAT J := J + 1; UNTIL J >= 3 END_REPEAT;
            """);
        Assert.Equal((20, 7, 3), (Int(c, "Total"), Int(c, "N"), Int(c, "J")));
        Assert.Equal(-2, Int(c, "I"));
    }

    [Theory]
    [InlineData("WHILE NOT B DO END_WHILE;")]
    [InlineData("REPEAT N := 1; UNTIL B END_REPEAT;")]
    public void ALoopThatNeverEndsIsTheWatchdogFault(string text)
    {
        var c = Run(text);
        Assert.Equal((6, 1), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void CommentsAndStringsKeepTheirLinesAndCharacters()
    {
        var c = Run("(* two\nlines *) S := 'it$'s // (* here'; /* N := 5; */ // N := 6;\nN := 7;");
        Assert.Equal("it's // (* here", At(c, "S").GetText());
        Assert.Equal(7, Int(c, "N"));
    }

    [Fact]
    public void NonRetentiveAssignmentsAreClearedByPrescanEvenWhereTheirConditionIsFalse()
    {
        var c = Run("IF Go THEN A [:=] 1; N [:=] 5; B := 1; END_IF;", c =>
        {
            At(c, "A").SetBool(true);
            At(c, "B").SetBool(true);
            At(c, "N").SetInteger(9);
        });
        Assert.False(At(c, "A").GetBool());
        Assert.True(At(c, "B").GetBool());
        Assert.Equal(0, Int(c, "N"));
    }

    [Fact]
    public void InstructionsRunAsStatements()
    {
        var c = Run("Row[0] := 5; Row[1] := 2; SRT(Row[0],0,Ctl); SIZE(Row,0,N); COP(Row[3],Row[0],2); CONCAT(S,S,S); JSR(Work,1,N,Total);", c =>
        {
            At(c, "Ctl.LEN").SetInteger(5);
            At(c, "S").SetText("ab");
            var work = new Routine("Work", RoutineLanguage.StructuredText) { Text = "SBR(I); RET(I * 0 + 1);" };
            work.Text = "SBR(I); J := I * 2; RET(J); J := 99;";
            c.Programs[0].Routines.Add(work);
        });
        Assert.Equal((2, 5, 5, 10, 10), (Int(c, "Row[0]"), Int(c, "Row[1]"), Int(c, "N"), Int(c, "J"), Int(c, "Total")));
        Assert.Equal("abab", At(c, "S").GetText());
    }

    [Fact]
    public void LadderAndStructuredTextCallEachOther()
    {
        var c = Make("JSR(Rungs,0);");
        var ladder = new Routine("Rungs");
        ladder.Rungs.Add(Rung.Parse("ADD(N,1,N)JSR(More,0);"));
        c.Programs[0].Routines.Add(ladder);
        c.Programs[0].Routines.Add(new Routine("More", RoutineLanguage.StructuredText) { Text = "N := N * 10;" });
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Equal(10, Int(c, "N"));
    }

    [Fact]
    public void ArithmeticDoesNotChangeTheMathStatusFlagsButRecordsAnOverflow()
    {
        var c = Run("N := 2147483647 + 1; A := S:V;");
        Assert.Equal(int.MinValue, Int(c, "N"));
        Assert.False(At(c, "A").GetBool() && c.Status.V);
        Assert.NotEmpty(c.MinorFaults);
    }

    [Theory]
    [InlineData("N := 1", 1)]
    [InlineData("N := 1;\nIF A THEN\nN := 2;\n", 3)]
    [InlineData("\nQ := 1;", 2)]
    [InlineData("A := 5;", 1)]
    [InlineData("N := A;", 1)]
    [InlineData("IF N THEN N := 1; END_IF;", 1)]
    [InlineData("N := 'text';", 1)]
    [InlineData("N := A AND I;", 1)]
    [InlineData("\n\nEXIT;", 3)]
    [InlineData("XIC(A);", 1)]
    [InlineData("FOR R := 1 TO 2 DO N := 1; END_FOR;", 1)]
    [InlineData("N := COP(Row[0],Row[1],1);", 1)]
    [InlineData("N := 1; (* open", 1)]
    [InlineData("N := Row;", 1)]
    [InlineData("T := T;", 1)]
    public void ErrorsGiveTheirLine(string text, int line)
    {
        var c = Make(text);
        var errors = c.VerifyText(c.Programs[0], c.Programs[0].Routines[0]);
        Assert.Equal(line, Assert.Single(errors).Line);
        Assert.NotEmpty(c.GoToRun());
    }

    [Fact]
    public void LadderCannotUseTheStructuredTextInstructions()
    {
        var c = Make("");
        var ladder = new Routine("Rungs");
        ladder.Rungs.Add(Rung.Parse("TONR(T);"));
        c.Programs[0].Routines.Add(ladder);
        Assert.NotEmpty(c.Verify());
    }

    [Fact]
    public void AFaultRoutineThatClearsAFaultGoesOnWithTheNextStatement()
    {
        var c = Make("Row[I] := 1; N := 2;");
        c.Tags.Add(new Tag("Fault", AtomicType.Dint, 11));
        c.Programs[0].Routines.Add(new Routine("OnFault", RoutineLanguage.StructuredText)
        {
            Text = "GSV(Program,THIS,MajorFaultRecord,Fault[0]); Fault[2] := 0; SSV(Program,THIS,MajorFaultRecord,Fault[0]);",
        });
        c.Programs[0].FaultRoutineName = "OnFault";
        At(c, "I").SetInteger(50);
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Null(c.MajorFault);
        Assert.Equal(2, Int(c, "N"));
    }

    // TONR and the others ------------------------------------------------------------------------------------------

    [Fact]
    public void TonrTimesWhileEnabledAndClearsWhenNot()
    {
        var c = Make("T.PRE := 100; T.TimerEnable := Go; TONR(T); A := T.DN;");
        Assert.Empty(c.GoToRun());
        c.Advance(20_000);
        At(c, "Go").SetBool(true);
        c.Advance(60_000);
        Assert.InRange(Int(c, "T.ACC"), 55, 60);
        Assert.True(At(c, "T.TT").GetBool());
        c.Advance(60_000);
        Assert.True(At(c, "A").GetBool());
        At(c, "Go").SetBool(false);
        c.Advance(2_000);
        Assert.Equal((0, false), (Int(c, "T.ACC"), At(c, "T.DN").GetBool()));
    }

    [Fact]
    public void TofrStaysDoneUntilItsTimeAfterItIsDisabledAndRtorKeepsItsTime()
    {
        var c = Make("T.PRE := 50; T.TimerEnable := Go; TOFR(T); T2.PRE := 50; T2.TimerEnable := Go; T2.Reset := B; RTOR(T2);");
        c.Tags.Add(new Tag("T2", StructType.Predefined("FBD_TIMER")!));
        Assert.Empty(c.GoToRun());
        c.Advance(10_000);
        Assert.False(At(c, "T.DN").GetBool());
        At(c, "Go").SetBool(true);
        c.Advance(30_000);
        Assert.True(At(c, "T.DN").GetBool());
        At(c, "Go").SetBool(false);
        c.Advance(30_000);
        Assert.True(At(c, "T.DN").GetBool() && At(c, "T.TT").GetBool());
        Assert.InRange(Int(c, "T2.ACC"), 25, 30);
        c.Advance(30_000);
        Assert.False(At(c, "T.DN").GetBool());
        At(c, "Go").SetBool(true);
        c.Advance(30_000);
        Assert.True(At(c, "T2.DN").GetBool());
        At(c, "B").SetBool(true);
        c.Advance(2_000);
        Assert.Equal(0, Int(c, "T2.ACC"));
    }

    [Fact]
    public void CtudAndOsriWorkOnRisingInputs()
    {
        var c = Make("C.PRE := 2; C.CUEnable := Go; C.CDEnable := B; CTUD(C); Edge.InputBit := Go; OSRI(Edge); IF Edge.OutputBit THEN N := N + 1; END_IF;");
        At(c, "Go").SetBool(true);
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Equal((0, 0), (Int(c, "C.ACC"), Int(c, "N"))); // true from the first scan: no rising edge
        foreach (bool go in new[] { false, true, true, false, true })
        {
            At(c, "Go").SetBool(go);
            c.Scan();
        }
        Assert.Equal((2, 2, true), (Int(c, "C.ACC"), Int(c, "N"), At(c, "C.DN").GetBool()));
        At(c, "B").SetBool(true);
        c.Scan();
        Assert.Equal(1, Int(c, "C.ACC"));
    }

    [Fact]
    public void StructuredTextAndItsTimersRoundTripThroughL5x()
    {
        const string Text = "// a <comment> & more\n\nIF Go THEN\n    N := 1;\nEND_IF;\nTONR(T);";
        var c = Make(Text);
        At(c, "T.PRE").SetInteger(750);
        var again = L5xFile.Load(L5xFile.Save(c), out var warnings);
        Assert.Empty(warnings);
        Assert.Equal(Text, again.Programs[0].Routines[0].Text);
        Assert.Equal(750, Int(again, "T.PRE"));
        Assert.Empty(again.Verify());
    }

    [Fact]
    public void RenamingATagChangesItInTheTextButNotInStringsOrComments()
    {
        var c = Make("N := Total / 2; (* N *) S := 'N'; // N\nRow[N] := N;");
        TagEdit.Rename(c, null, "N", "Count");
        Assert.Equal("Count := Total / 2; (* N *) S := 'N'; // N\nRow[Count] := Count;", c.Programs[0].Routines[0].Text);
    }
}
