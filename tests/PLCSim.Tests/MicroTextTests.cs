// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;
using PLCSim.Core.Micro800;
using Xunit;

namespace PLCSim.Tests;

/// <summary>Structured text, user-defined blocks, several programs, and initial and retained values on a Micro820.</summary>
public sealed class MicroTextTests
{
    private static Controller Make(string variables, string text)
    {
        var c = MicroProjects.Create("Test");
        Declare(c, variables);
        c.Programs.Clear();
        Add(c, "Main", text);
        return c;
    }

    private static void Declare(Controller c, string variables)
    {
        foreach (string[] v in variables.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => v.Trim().Split(' ')))
        {
            c.Tags.Add(new Tag(v[0], c.UserTypes.Find(v[1])!, v.Length > 2 ? [int.Parse(v[2], System.Globalization.CultureInfo.InvariantCulture)] : []));
        }
    }

    private static void Add(Controller c, string name, string text)
    {
        var program = new Program(name) { MainRoutineName = "Text" };
        program.Routines.Add(new Routine("Text", RoutineLanguage.StructuredText) { Text = text });
        c.Programs.Add(program);
    }

    private static Controller Run(string variables, string text)
    {
        var c = Make(variables, text);
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Null(c.MajorFault);
        return c;
    }

    private static DataRef At(Controller c, string name) => Operand.Parse(name).Resolve(c.Programs[0].Tags, c.Tags);

    private static long Value(Controller c, string name) => At(c, name).GetInteger();

    [Theory]
    [InlineData("X := 2 + 3 * 4;", 14)]
    [InlineData("X := (2 + 3) * 4;", 20)]
    [InlineData("X := -7 / 2;", -3)]
    [InlineData("X := 17 MOD 5;", 2)]
    [InlineData("X := MOD(17, 5);", 2)]
    [InlineData("X := LIMIT(0, 12, 10) + MIN(3, 4);", 13)]
    [InlineData("X := ANY_TO_DINT(2.9) + ANY_TO_DINT(T#1s46ms) + ANY_TO_DINT(TRUE);", 1049)]
    [InlineData("X := 16#FF; X := AND_MASK(X, 16#0F);", 15)]
    [InlineData("X := SHL(1, 4) + ROL(1, 33);", 18)]
    [InlineData("X := ANY_TO_DINT(POW(2.0, 10.0) + EXPT(2.0, 3));", 1032)]
    [InlineData("IF 1 < 2 AND NOT (3 = 4) THEN X := 1; ELSE X := 2; END_IF;", 1)]
    [InlineData("IF FALSE THEN X := 1; ELSIF TRUE XOR TRUE THEN X := 2; ELSE X := 3; END_IF;", 3)]
    [InlineData("X := 5; CASE X OF 1: X := 10; 2..5, 9: X := 20; X := X + 1; ELSE X := 30; END_CASE;", 21)]
    [InlineData("FOR I := 1 TO 4 DO X := X + I; END_FOR;", 10)]
    [InlineData("FOR I := 10 TO 1 BY -3 DO X := X + 1; END_FOR;", 4)]
    [InlineData("WHILE TRUE DO X := X + 1; IF X = 7 THEN EXIT; END_IF; END_WHILE;", 7)]
    [InlineData("REPEAT X := X + 1; UNTIL X >= 3 END_REPEAT; RETURN; X := 99;", 3)]
    [InlineData("A[2] := 5; I := 1; X := A[I + 1]; (* a comment *) // and another", 5)]
    public void StatementsAndExpressionsGiveTheirValues(string text, long expected) =>
        Assert.Equal(expected, Value(Run("X DINT, I DINT, A DINT 4", text), "X"));

    [Theory]
    [InlineData("X := 2.5;", "X needs a DINT")]
    [InlineData("R := 5;", "decimal point")]
    [InlineData("R := X + R;", "ANY_TO")]
    [InlineData("B := X;", "BOOL")]
    [InlineData("T1 := 500;", "T#3s")]
    [InlineData("U := 300;", "range")]
    [InlineData("X := Nothing;", "Nothing")]
    [InlineData("X := FOO(3);", "FOO")]
    [InlineData("LIMIT(1, 2, 3);", "use its result")]
    [InlineData("Wait(B);", "2 inputs")]
    [InlineData("Wait(IN := B, PT := T#3s);", "in order")]
    [InlineData("_IO_EM_DI_00 := TRUE;", "cannot write")]
    [InlineData("IF X THEN X := 1; END_IF;", "BOOL")]
    [InlineData("X := X AND 3;", "AND_MASK")]
    [InlineData("EXIT;", "loop")]
    [InlineData("X := 1", "; is missing")]
    [InlineData("X := Local:1:I;", "not")]
    public void MistakesAreExplained(string text, string expected)
    {
        var c = Make("X DINT, R REAL, B BOOL, T1 TIME, U USINT, Wait TON", text);
        Assert.Contains(expected, string.Join("|", c.Verify()), StringComparison.Ordinal);
    }

    [Fact]
    public void SeveralMistakesShowTogether()
    {
        var c = Make("X DINT", "X := 2.5;\nX := 1;\nX := Y;");
        Assert.Equal([1, 3], c.VerifyText(c.Programs[0], c.Programs[0].Routines[0]).Select(error => error.Line));
    }

    [Fact]
    public void BlocksAreCalledWithTheirInputsInOrder()
    {
        var c = Run("Go BOOL, Wait TON, Done BOOL, Left TIME, C CTU, Sc SCALER, R REAL",
            "Wait(Go, T#100ms); Done := Wait.Q; Left := T#100ms - Wait.ET;\nC(Wait.Q, FALSE, 3);\nSc(5.0, 0.0, 10.0, 0.0, 100.0); R := Sc.Output;");
        Assert.Equal(50, At(c, "R").GetReal());
        At(c, "Go").SetBool(true);
        c.Advance(60_000);
        Assert.False(At(c, "Done").GetBool());
        Assert.InRange(Value(c, "Left"), 38, 45);
        c.Advance(60_000);
        Assert.True(At(c, "Done").GetBool());
        Assert.Equal(1, Value(c, "C.CV"));
    }

    [Fact]
    public void ProgramsRunInOrderEachCycle()
    {
        var c = Make("X DINT", "X := X * 2;");
        Add(c, "Second", "X := X + 3;");
        Assert.Empty(c.GoToRun());
        c.Scan();
        c.Scan();
        Assert.Equal(9, Value(c, "X"));
    }

    private static MicroBlockDefinition Text(Controller c, string name, bool function, string members, string body)
    {
        var block = new MicroBlockDefinition(name, function, MicroBlockDefinition.ParseMembers(members, c.UserTypes),
            new Routine("Text", RoutineLanguage.StructuredText) { Text = body });
        MicroBlockDefinition.Set(c, block);
        return block;
    }

    [Fact]
    public void AFunctionReturnsItsValueAndKeepsNothing()
    {
        var c = Make("X REAL, Y REAL", "X := Fahrenheit(100.0); Y := Fahrenheit(0.0);");
        Text(c, "Fahrenheit", true, "Input Celsius : REAL\nOutput Fahrenheit : REAL\nLocal Calls : DINT", "Calls := Calls + 1;\nFahrenheit := Celsius * 1.8 + 32.0 * ANY_TO_REAL(Calls);");
        c.Programs[0].Routines.Add(new Routine("Ladder"));
        Assert.Empty(c.GoToRun());
        c.Scan();
        c.Scan();
        Assert.Equal((212, 32), (At(c, "X").GetReal(), At(c, "Y").GetReal()));
    }

    [Fact]
    public void FunctionBlocksWorkInTextAndLadderAndInsideEachOther()
    {
        var c = MicroProjects.Create("X");
        Text(c, "Tally", false, "Input Count : BOOL\nInput Step : DINT\nOutput Over : BOOL\nOutput Total : DINT\nLocal Edge : R_TRIG\nLocal Limit : DINT = 25",
            "Edge(Count); IF Edge.Q THEN Total := Total + Step; END_IF; Over := Total > Limit;");
        Text(c, "Pair", false, "Input Count : BOOL\nOutput Sum : DINT\nLocal First : Tally\nLocal Second : Tally",
            "First(Count, 1); Second(Count, 10); Sum := First.Total + Second.Total;");
        Declare(c, "Go BOOL, A Tally, P Pair, High BOOL, Seen DINT");
        var rungs = c.Programs[0].Routines[0].Rungs;
        rungs.Clear();
        rungs.AddRange([Rung.Parse("XIC(Go)Tally(A,20,Seen)OTE(High);"), Rung.Parse("XIC(Go)Pair(P);")]);
        Assert.Empty(c.GoToRun());
        for (int i = 0; i < 2; ++i)
        {
            Assert.False(At(c, "High").GetBool());
            At(c, "Go").SetBool(true);
            c.Advance(5000);
            At(c, "Go").SetBool(false);
            c.Advance(5000);
        }
        Assert.True(At(c, "High").GetBool());
        Assert.Equal((40, 22), (Value(c, "Seen"), Value(c, "P.Sum")));

        // A changed definition keeps the values of the variables it still has, in every block that uses it.
        c.GoToProgram();
        Text(c, "Tally", false, "Input Count : BOOL\nInput Step : DINT\nOutput Over : BOOL\nOutput Total : DINT\nLocal Edge : R_TRIG\nLocal More : REAL",
            "Edge(Count); IF Edge.Q THEN Total := Total + Step; END_IF;");
        Assert.Equal((40, 2), (Value(c, "A.Total"), Value(c, "P.First.Total")));
        Assert.Empty(c.Verify());
        Assert.Contains("A", MicroBlockDefinition.UsersOf(c, c.UserTypes.FindBlock("Tally")!));

        var again = L5xFile.Load(L5xFile.Save(c), out var notes);
        Assert.Empty(notes);
        Assert.Empty(again.Verify());
        Assert.Equal(L5xFile.Save(again), L5xFile.Save(L5xFile.Load(L5xFile.Save(again))));
        Assert.Equal("XIC Go Tally A 20 Seen OTE High", MicroRungText.Format([rungs[0]], c));
        Assert.Equal(rungs[0].Text, MicroRungText.Parse("XIC Go Tally A 20 Seen OTE High", c)[0].Text);
    }

    [Fact]
    public void BlocksThatCallThemselvesAreRefused()
    {
        var c = MicroProjects.Create("X");
        Text(c, "Loop", true, "Input N : DINT\nOutput Loop : DINT", "Loop := Loop(N - 1);");
        Assert.Contains(c.Verify(), error => error.Contains("calls itself", StringComparison.Ordinal));
        Assert.Throws<FormatException>(() => Text(c, "Bad", true, "Input N : DINT\nOutput Result : DINT", ""));
        Assert.Throws<FormatException>(() => Text(c, "TON", false, "Input N : DINT", ""));
    }

    [Fact]
    public void InitialAndRetainedValuesFollowAPowerCycle()
    {
        var c = Run("Speed REAL, Count DINT, Other DINT, Wait TIME", ";");
        Assert.Null(c.Tags.Find("Speed")!.SetInitial("2.5"));
        Assert.Null(c.Tags.Find("Wait")!.SetInitial("T#3s"));
        Assert.NotNull(c.Tags.Find("Wait")!.SetInitial("3"));
        c.Tags.Find("Count")!.IsRetained = true;
        At(c, "Speed").SetReal(9);
        At(c, "Count").SetInteger(7);
        At(c, "Other").SetInteger(7);
        c.PowerOff();
        c.PowerOn();
        Assert.Equal((2.5f, 7, 0, 3000), (At(c, "Speed").GetReal(), Value(c, "Count"), Value(c, "Other"), Value(c, "Wait")));
        var again = L5xFile.Load(L5xFile.Save(c));
        Assert.True(again.Tags.Find("Count")!.IsRetained);
        Assert.Equal("T#3s", again.Tags.Find("Wait")!.Initial);
        c.Tags.Add(new Tag("Big", AtomicType.Dint, 100) { IsRetained = true });
        Assert.Contains(c.Verify(), error => error.Contains("400", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("S := DELETE(INSERT('ABCD', 'EFGH', 5), 4, 3);", "ABGH")]
    [InlineData("S := 'ABCD' + 'EFGH'; X := FIND(S, 'CDEF');", "ABCDEFGH", 3)]
    [InlineData("S := INSERT('Mr JONES', 'Frank ', 4);", "Mr Frank JONES")]
    [InlineData("S := RIGHT('12345678', 4) + LEFT('12345678', 4);", "56781234")]
    [InlineData("S := MID('abcdefgh', 2, 4); X := MLEN(S);", "de", 2)]
    [InlineData("S := REPLACE('Mr X JONES', 'Frank', 1, 4);", "Mr Frank JONES")]
    [InlineData("S := CHAR(3 + 48); X := ASCII('A', 1);", "3", 65)]
    [InlineData("S := INSERT('AB', 'C', 0); X := ASCII('A', 2);", "", 0)]
    [InlineData("S := ANY_TO_STRING(T#13ms) + ANY_TO_STRING(TRUE) + ANY_TO_STRING(125); X := ANY_TO_DINT('0198');", "0s13TRUE125", 198)]
    [InlineData("S := 'It$'s (a) test'; IF S = 'It$'s (a) test' AND S <> 'B' AND 'A' < 'B' THEN X := 1; END_IF; // 'x", "It's (a) test", 1)]
    [InlineData("IF ANY_TO_BOOL('FALSE') THEN X := 1; ELSE X := 2; END_IF;", "", 2)]
    public void StringsAreWorkedOn(string text, string expected, long number = 0)
    {
        var c = Run("S STRING, X DINT", text);
        Assert.Equal((expected, number), (At(c, "S").GetText(), Value(c, "X")));
    }

    [Fact]
    public void StringsWorkOnRungsAndInRungText()
    {
        var c = MicroProjects.Create("X");
        var rungs = MicroRungText.Parse("MOV 'On (1, 2)' State\nEQU State 'On (1, 2)' OTE Same\nADD State '!' Longer\nLEFT Longer 2 Short\nMLEN Longer Size\nANY_TO_STRING Size Digits");
        MicroRungText.AddMissing(c, c.Programs[0], rungs);
        c.Programs[0].Routines[0].Rungs.Clear();
        c.Programs[0].Routines[0].Rungs.AddRange(rungs.Select(rung => Rung.Parse(rung.Text)));
        Assert.Equal("MOV 'On (1, 2)' State", MicroRungText.Format([rungs[0]]));
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Equal(("On (1, 2)!", "On", "10"), (At(c, "Longer").GetText(), At(c, "Short").GetText(), At(c, "Digits").GetText()));
        Assert.True(At(c, "Same").GetBool());
        Assert.Null(c.Tags.Find("Short")!.SetInitial("'Hello'"));
        Assert.Equal("'Hello'", L5xFile.Load(L5xFile.Save(c)).Tags.Find("Short")!.Initial);
        TagEdit.Rename(c, null, "State", "On");
        Assert.Equal("MOVE('On (1, 2)',On);", c.Programs[0].Routines[0].Rungs[0].Text);
    }

    [Theory]
    [InlineData("X := 'A';", "STRING")]
    [InlineData("S := 5;", "single quotes")]
    [InlineData("S := 'A' - 'B';", "does not work")]
    [InlineData("S := LEFT(5, 2);", "single quotes")]
    [InlineData("S := 'A;", "closing quote")]
    [InlineData("X := MLEN('A', 2);", "takes 1 input")]
    public void StringMistakesAreExplained(string text, string expected) => Assert.Contains(expected, string.Join("|", Make("S STRING, X DINT", text).Verify()), StringComparison.Ordinal);

    [Fact]
    public void ChoicesAndTablesGiveTheirBit()
    {
        var c = Run("A BOOL, B BOOL, C BOOL, N USINT", "N := 2; A := MUX4B(N, FALSE, FALSE, TRUE, FALSE); B := MUX8B(9, TRUE, TRUE, TRUE, TRUE, TRUE, TRUE, TRUE, TRUE); C := TTABLE(16#0080, TRUE, TRUE, TRUE, FALSE);");
        Assert.Equal((true, false, true), (At(c, "A").GetBool(), At(c, "B").GetBool(), At(c, "C").GetBool()));
    }

    [Fact]
    public void TndEndsTheCycleAndSusStopsTheController()
    {
        var c = Make("X DINT, Y DINT, Stop BOOL, Halt BOOL, S SUS, Ok BOOL", "S(Halt, 7); X := X + 1; Ok := TND(Stop); Y := Y + 1;");
        Add(c, "Second", "Y := Y + 100;");
        Assert.Empty(c.GoToRun());
        c.Scan();
        At(c, "Stop").SetBool(true);
        c.Scan();
        Assert.Equal((2, 101), (Value(c, "X"), Value(c, "Y")));
        At(c, "Halt").SetBool(true);
        c.Advance(5000);
        Assert.Equal((7, 2, ControllerMode.Run), (c.Suspension, Value(c, "X"), c.Mode));
        c.GoToProgram();
        At(c, "Halt").SetBool(false);
        Assert.Empty(c.GoToRun());
        Assert.Null(c.Suspension);
    }

    [Fact]
    public void AStackKeepsWhatIsPushed()
    {
        var c = Run("Push BOOL, Pop BOOL, V DINT, S STACKINT", "S(Push, Pop, FALSE, V, 3);");
        foreach (int value in new[] { 10, 20 })
        {
            At(c, "V").SetInteger(value);
            At(c, "Push").SetBool(true);
            c.Scan();
            At(c, "Push").SetBool(false);
            c.Scan();
        }
        Assert.Equal(20, Value(c, "S.OUT"));
        At(c, "Pop").SetBool(true);
        c.Scan();
        c.Scan();
        Assert.Equal((10, false), (Value(c, "S.OUT"), At(c, "S.EMPTY").GetBool()));
    }

    [Fact]
    public void TheClockIsReadSetAndCompared()
    {
        var c = Run("Read RTC_READ, Set RTC_SET, Data RTC, D DOYDATA, NoDay DOYDATA, W TOWDATA, NoTime TOWDATA, Summer BOOL, Work BOOL, Go BOOL",
            "Set(Go, TRUE, Data); Read(TRUE); Summer := DOY(D, NoDay, NoDay, NoDay); Work := TOW(W, NoTime, NoTime, NoTime);");
        foreach (var (name, value) in new[] { ("Data.Year", 2027), ("Data.Month", 7), ("Data.Day", 4), ("Data.Hour", 22), ("Data.Minute", 30), ("D.Enable", 1), ("D.MonthOn", 6),
            ("D.DayOn", 21), ("D.MonthOff", 9), ("D.DayOff", 21), ("W.Enable", 1), ("W.HourOn", 22), ("W.HourOff", 6), ("Go", 1) })
        {
            At(c, name).SetInteger(value);
        }
        c.Scan();
        Assert.Equal((2027, 22, 0, 1), (Value(c, "Read.RTCData.Year"), Value(c, "Read.RTCData.Hour"), Value(c, "Read.RTCData.DayOfWeek"), Value(c, "Set.Sts"))); // a Sunday
        Assert.True(At(c, "Summer").GetBool() && At(c, "Work").GetBool());
        At(c, "Data.Hour").SetInteger(6);
        At(c, "Data.Month").SetInteger(12);
        c.Scan();
        Assert.False(At(c, "Summer").GetBool() || At(c, "Work").GetBool());
        At(c, "Data.Day").SetInteger(32);
        c.Scan();
        Assert.Equal(2, Value(c, "Set.Sts"));
        At(c, "D.MonthOn").SetInteger(13);
        c.Scan();
        Assert.Equal(ControllerMode.Faulted, c.Mode);
    }

    [Fact]
    public void ATimedInterruptRunsAtItsIntervalApartFromTheCycle()
    {
        var c = Make("N DINT, Cycles DINT, Off BOOL, On BOOL, Fast BOOL, Ok BOOL", "Cycles := Cycles + 1; Ok := UID(Off, IRQ_STI0); Ok := UIE(On, IRQ_STI0); Ok := STIS(Fast, IRQ_STI0, 5);");
        Add(c, "Timed", "N := N + 1; _IO_EM_DO_00 := TRUE;");
        c.Assign(c.Programs[1], 0, 20);
        Assert.Throws<ArgumentException>(() => c.Assign(c.Programs[0], 0, 20));
        c = L5xFile.Load(L5xFile.Save(c), out var notes);
        Assert.Empty(notes);
        Assert.Null(Controller.InterruptOf(c.Programs[0])); // also after a project is opened
        Assert.Equal(20_000, Controller.InterruptOf(c.Programs[1])!.PeriodMicroseconds);
        Assert.Empty(c.GoToRun());
        c.Advance(99_500);
        Assert.Equal(4, Value(c, "N"));
        Assert.InRange(Value(c, "Cycles"), 99, 101);
        At(c, "Off").SetBool(true);
        c.Advance(100_000);
        Assert.InRange(Value(c, "N"), 4, 5);
        long before = Value(c, "N");
        At(c, "Off").SetBool(false);
        At(c, "On").SetBool(true);
        At(c, "Fast").SetBool(true);
        c.Advance(1000);
        At(c, "Fast").SetBool(false);
        c.Advance(50_000);
        Assert.InRange(Value(c, "N") - before, 9, 11);
        c.GoToProgram();
        c.Assign(c.Programs[1], null);
        Assert.Null(c.TimedInterrupt(0));
    }

    [Fact]
    public void TheUserFaultRoutineRunsOnceAndTheFaultStands()
    {
        var c = Make("X DINT, Zero DINT, Seen DINT", "X := 5 / Zero;");
        Add(c, "OnFault", "Seen := Seen + 1;");
        c.Assign(c.Programs[1], null, onFault: true);
        c = L5xFile.Load(L5xFile.Save(c));
        Assert.Empty(c.GoToRun());
        c.Advance(5000);
        Assert.Equal((ControllerMode.Faulted, 1), (c.Mode, Value(c, "Seen")));
    }

    [Fact]
    public void ImmediateIoWorksInTheMiddleOfACycle()
    {
        var c = Make("I IIM, O IOM, Before BOOL, After BOOL", "Before := _IO_EM_DI_04; _IO_EM_DO_01 := TRUE; O(TRUE, 0, 0); I(TRUE, 1, 0);");
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Equal((1, 2), (Value(c, "O.Sts"), Value(c, "I.Sts")));
        Assert.True(c.Micro820!.FieldOutputs[1]);
    }

    [Fact]
    public void TextAndDiagramsAreEditedWhileTheControllerRuns()
    {
        var c = Run("X DINT, B BOOL", "X := X + 1;");
        var program = c.Programs[0];
        var edit = new OnlineEdit(program.Routines[0]);
        edit.Pending.Text = "X := X + 'a';";
        c.Scan();
        Assert.NotEmpty(edit.Finalize(c, program));
        c.Scan();
        Assert.Equal(3, Value(c, "X"));
        edit.Pending.Text = "X := X + 100;";
        Assert.Empty(edit.Finalize(c, program));
        c.Scan();
        Assert.Equal((103, ControllerMode.Run), (Value(c, "X"), c.Mode));

        c.GoToProgram();
        var drawn = MicroProjects.AddProgram(c, "Drawn", RoutineLanguage.FunctionBlockDiagram);
        Assert.Empty(c.GoToRun());
        edit = new OnlineEdit(drawn.Routines[0]);
        var from = edit.Pending.Diagram.Add(DiagramNode.Input, 0, 0);
        var to = edit.Pending.Diagram.Add(DiagramNode.Output, 0, 0);
        (from.Text, to.Text) = ("TRUE", "B");
        Assert.NotEmpty(c.VerifyText(drawn, edit.Pending));
        edit.Pending.Diagram.Connect(from.Id, "", to.Id, "");
        c.Scan();
        Assert.False(At(c, "B").GetBool());
        Assert.Empty(edit.Finalize(c, drawn));
        c.Scan();
        Assert.True(At(c, "B").GetBool());
    }

    [Fact]
    public void ThePidBringsATankToItsSetPoint()
    {
        // A first-order process with a gain of 2 and a time constant of 1 s, stepped with the scan.
        var c = Run("P IPIDCONTROLLER, G GAIN_PID, A AT_PARAM, Level REAL, Out REAL, Auto BOOL",
            "P(Level, 40.0, Out, Auto, FALSE, G, FALSE, A);\nIF Auto THEN Out := P.Output; END_IF;\nLevel := Level + (2.0 * Out - Level) * 0.001;");
        At(c, "G.ProportionalGain").SetReal(1.5f);
        At(c, "G.TimeIntegral").SetReal(0.8f);
        At(c, "Out").SetReal(5);
        c.Advance(5_000_000);
        Assert.Equal(10, At(c, "Level").GetReal(), 0.2);
        Assert.Equal(5, At(c, "P.Output").GetReal(), 0.001); // not in Auto, it follows the feedback
        At(c, "Auto").SetBool(true);
        c.Advance(2_000);
        Assert.InRange(At(c, "P.Output").GetReal(), 4.9, 5.2); // no jump
        c.Advance(20_000_000);
        Assert.Equal(40, At(c, "Level").GetReal(), 0.2);
        Assert.InRange(At(c, "P.AbsoluteError").GetReal(), -0.2, 0.2);
        c.PowerOff();
        Assert.Contains(c.UserTypes.Find("GAIN_PID")!, MicroTypes.All);
    }

    [Fact]
    public void TonoffDelaysBothWays()
    {
        var c = Run("Go BOOL, T TONOFF, Q BOOL", "T(Go, T#50ms, T#100ms); Q := T.Q;");
        At(c, "Go").SetBool(true);
        c.Advance(30_000);
        Assert.False(At(c, "Q").GetBool());
        c.Advance(30_000);
        Assert.True(At(c, "Q").GetBool());
        At(c, "Go").SetBool(false);
        c.Advance(80_000);
        Assert.True(At(c, "Q").GetBool());
        c.Advance(30_000);
        Assert.False(At(c, "Q").GetBool());
        Assert.Equal(100, Value(c, "T.ET"));
    }

    [Fact]
    public void AlarmsHaveTheirHysteresis()
    {
        var c = Run("X REAL, H HYSTER, A LIM_ALRM", "H(X, 50.0, 5.0); A(80.0, X, 20.0, 10.0);");
        void Set(float value)
        {
            At(c, "X").SetReal(value);
            c.Scan();
        }
        Set(52);
        Assert.False(At(c, "H.Q").GetBool());
        Set(56);
        Assert.True(At(c, "H.Q").GetBool());
        Set(46);
        Assert.True(At(c, "H.Q").GetBool());
        Set(44);
        Assert.False(At(c, "H.Q").GetBool());
        Set(81);
        Assert.True(At(c, "A.QH").GetBool());
        Set(76);
        Assert.True(At(c, "A.QH").GetBool());
        Set(74);
        Assert.False(At(c, "A.Q").GetBool());
        Set(19);
        Assert.True(At(c, "A.QL").GetBool());
    }

    [Fact]
    public void AverageDerivateAndIntegralWorkOverTime()
    {
        var c = Run("Go BOOL, X REAL, A AVERAGE, D DERIVATE, I INTEGRAL", "A(Go, X, 4); D(Go, X, T#10ms); I(Go, FALSE, X, 0.0, T#10ms); X := X + 1.0;");
        Assert.Equal(0, At(c, "A.XOUT").GetReal());
        At(c, "Go").SetBool(true);
        c.Advance(100_000);
        float x = At(c, "X").GetReal();
        Assert.Equal(x - 2.5f, At(c, "A.XOUT").GetReal()); // the last four, before the last one was added
        Assert.Equal(1, At(c, "D.XOUT").GetReal(), 0.001); // one each cycle, of 1 ms
        Assert.InRange(At(c, "I.XOUT").GetReal(), 4000, 6000);
    }

    [Fact]
    public void AverageTakesANewNumberOfSamplesOnlyAfterAReset()
    {
        var c = Run("Go BOOL, X REAL, N DINT, A AVERAGE", "A(Go, X, N); X := X + 1.0;");
        At(c, "N").SetInteger(4);
        At(c, "Go").SetBool(true);
        c.Advance(20_000);
        At(c, "N").SetInteger(2);
        c.Advance(20_000);
        Assert.Equal(At(c, "X").GetReal() - 2.5f, At(c, "A.XOUT").GetReal());
        At(c, "Go").SetBool(false);
        c.Advance(2000);
        At(c, "Go").SetBool(true);
        c.Advance(20_000);
        Assert.Equal(At(c, "X").GetReal() - 1.5f, At(c, "A.XOUT").GetReal());
    }

    [Fact]
    public void StructuredTextOrdersNumbersButNotBools()
    {
        var errors = Make("A BOOL, B BOOL, Q BOOL", "Q := A > B;").Verify();
        Assert.Contains("does not compare BOOL", string.Join("|", errors));
        Assert.Empty(Make("A BOOL, B BOOL, Q BOOL", "Q := A <> B;").Verify());
    }
}
