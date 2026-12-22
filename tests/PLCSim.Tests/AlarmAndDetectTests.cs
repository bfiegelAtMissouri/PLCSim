// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;
using Xunit;

namespace PLCSim.Tests;

/// <summary>ALMD, ALMA, DTR, FBC, DDT, BTDT, and MVMT (1756-RM018).</summary>
public sealed class AlarmAndDetectTests
{
    private static Controller Make(string tags, params string[] rungs)
    {
        var c = new Controller(ControllerModel.L16ER);
        foreach (string[] t in tags.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim().Split(' ')))
        {
            c.Tags.Add(new Tag(t[0], c.UserTypes.Find(t[1])!, t.Length > 2 ? [int.Parse(t[2], System.Globalization.CultureInfo.InvariantCulture)] : []));
        }
        var routine = new Routine("MainRoutine");
        routine.Rungs.AddRange(rungs.Select(rung => Rung.Parse(rung)));
        c.Programs.Add(new Program("P") { Routines = { routine } });
        Assert.Empty(c.Verify());
        routine.Rungs.ForEach(rung => c.ApplyRungValues(c.Programs[0], rung));
        return c;
    }

    private static DataRef At(Controller c, string name) => Operand.Parse(name).Resolve(c.Programs[0].Tags, c.Tags);

    private static bool On(Controller c, string name) => At(c, name).GetBool();

    private static long Value(Controller c, string name) => At(c, name).GetInteger();

    private static void Set(Controller c, string name, bool value, long microseconds = 2000)
    {
        At(c, name).SetBool(value);
        c.Advance(microseconds);
    }

    private static void Input(Controller c, float value, long microseconds = 2000)
    {
        At(c, "X").SetReal(value);
        c.Advance(microseconds);
    }

    [Fact]
    public void AnUnlatchedAlarmStaysUnacknowledgedAfterItGoesOff()
    {
        var c = Make("Go BOOL, Ack BOOL, A ALARM_DIGITAL", "XIC(Go)ALMD(A,Ack,0,0,0,100,0);");
        Assert.Empty(c.GoToRun());
        Set(c, "Go", true, 90_000);
        Assert.False(On(c, "A.InAlarm"));
        c.Advance(20_000);
        Assert.True(On(c, "A.InAlarm") && On(c, "A.InAlarmUnack") && !On(c, "A.Acked"));
        Assert.Equal((1, 0), (Value(c, "A.AlarmCount"), Value(c, "A.MinDurationACC")));
        Set(c, "Go", false);
        Assert.False(On(c, "A.InAlarm") || On(c, "A.Acked"));
        Set(c, "Ack", true);
        Assert.True(On(c, "A.Acked"));
        Assert.True(Value(c, "A.RetToNormalTime") > Value(c, "A.InAlarmTime"));
    }

    [Fact]
    public void ALatchedAlarmNeedsAResetOnceItsConditionIsGone()
    {
        var c = Make("Go BOOL, Reset BOOL, A ALARM_DIGITAL", "XIC(Go)ALMD(A,0,Reset,0,0,0,0);");
        At(c, "A.Latched").SetBool(true);
        Assert.Empty(c.GoToRun());
        Set(c, "Go", true);
        Set(c, "Reset", true); // the condition is still there
        Assert.True(On(c, "A.InAlarm"));
        Set(c, "Go", false);
        Assert.True(On(c, "A.InAlarm")); // Reset has not gone from false to true again
        Set(c, "Reset", false);
        Set(c, "Reset", true);
        Assert.True(!On(c, "A.InAlarm") && On(c, "A.Acked"));
    }

    [Fact]
    public void ShelvingLastsForItsTimeAndDisablingClearsTheAlarm()
    {
        var c = Make("Go BOOL, Off BOOL, A ALARM_DIGITAL", "XIC(Go)ALMD(A,0,0,Off,0,0,0);");
        Assert.Empty(c.GoToRun());
        c.Advance(2000);
        Set(c, "A.OperShelve", true);
        Assert.True(On(c, "A.Shelved") && !On(c, "A.OperShelve"));
        Set(c, "Go", true);
        Assert.True(On(c, "A.InAlarm") && On(c, "A.Acked"));
        c.Advance(60_000_000);
        Assert.True(!On(c, "A.Shelved") && !On(c, "A.Acked")); // still active when the minute ends
        Set(c, "Off", true);
        Assert.True(On(c, "A.Disabled") && !On(c, "A.InAlarm") && On(c, "A.Acked"));
        Set(c, "Off", false);
        Assert.True(On(c, "A.Disabled"));
        Set(c, "A.OperEnable", true);
        Assert.True(On(c, "A.InAlarm"));
    }

    [Fact]
    public void AnAnalogAlarmHasLevelsWithADeadband()
    {
        var c = Make("X REAL, A ALARM_ANALOG", "ALMA(A,X,0,0,0);");
        Assert.Empty(c.GoToRun());
        c.Advance(2000);
        Assert.Equal(9, Value(c, "A.Status")); // the limits are all 0
        foreach (var (name, limit) in new[] { ("HH", 90f), ("H", 80f), ("L", 20f), ("LL", 10f) })
        {
            At(c, $"A.{name}Limit").SetReal(limit);
        }
        At(c, "A.Deadband").SetReal(5);
        At(c, "A.MinDurationPRE").SetInteger(50);
        Input(c, 50);
        Assert.Equal(0, Value(c, "A.Status"));
        Input(c, 80, 45_000);
        Assert.False(On(c, "A.HInAlarm"));
        c.Advance(10_000);
        Assert.True(On(c, "A.HInAlarm") && !On(c, "A.HHInAlarm") && On(c, "A.AnyInAlarmUnack"));
        Input(c, 95); // at once, since High is on already
        Assert.True(On(c, "A.HHInAlarm"));
        Input(c, 76);
        Assert.True(On(c, "A.HInAlarm") && !On(c, "A.HHInAlarm"));
        Input(c, 74);
        Assert.False(On(c, "A.InAlarm"));
        Input(c, 5);
        Assert.False(On(c, "A.LLInAlarm"));
        c.Advance(60_000);
        Assert.True(On(c, "A.LLInAlarm") && On(c, "A.LInAlarm"));
        Set(c, "A.OperAckAll", true);
        Assert.True(On(c, "A.LAcked") && !On(c, "A.AnyInAlarmUnack"));
        At(c, "A.Deadband").SetReal(70);
        c.Advance(2000);
        Assert.Equal(17, Value(c, "A.Status"));
    }

    [Fact]
    public void AnAnalogAlarmWatchesTheRateOfChange()
    {
        var c = Make("X REAL, A ALARM_ANALOG", "ALMA(A,X,0,0,0);");
        At(c, "A.ROCPeriod").SetReal(0.1f);
        At(c, "A.ROCPosLimit").SetReal(50);
        At(c, "A.ROCNegLimit").SetReal(50);
        Assert.Empty(c.GoToRun());
        c.Advance(1500);
        Input(c, 10, 100_000);
        Assert.Equal(100, At(c, "A.ROC").GetReal(), 0.01);
        Assert.True(On(c, "A.ROCPosInAlarm"));
        Input(c, 0, 100_000);
        Assert.True(On(c, "A.ROCNegInAlarm") && !On(c, "A.ROCPosInAlarm"));
    }

    [Fact]
    public void AlarmsWorkInStructuredTextWithTheInputAsAnOperand()
    {
        var c = Make("Go BOOL, Ack BOOL, A ALARM_DIGITAL, B ALARM_ANALOG, X REAL");
        c.Programs[0].Routines[0] = new Routine("MainRoutine", RoutineLanguage.StructuredText) { Text = "ALMD(A,Go,Ack,0,0,0); ALMA(B,X,Ack,0,0);" };
        Assert.Empty(c.GoToRun());
        Set(c, "Go", true);
        Assert.True(On(c, "A.InAlarm"));
        c.GoToProgram();
        c.Programs[0].Routines[0] = new Routine("MainRoutine", RoutineLanguage.StructuredText) { Text = "ALMD(A,Ack,0,0,0,0,0);" };
        Assert.Contains("ALMD in structured text", c.Verify().Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void DtrPassesOneScanForAChangeInTheMaskedBits()
    {
        var c = Make("S DINT, R DINT, Go BOOL, N DINT", "XIC(Go)DTR(S,16#0FFF,R)ADD(N,1,N);");
        At(c, "S").SetInteger(0x183);
        Assert.Empty(c.GoToRun());
        Set(c, "Go", true);
        Assert.Equal((0, 0x183), (Value(c, "N"), Value(c, "R")));
        At(c, "S").SetInteger(0x7187);
        c.Advance(5000);
        Assert.Equal((1, 0x187), (Value(c, "N"), Value(c, "R")));
        At(c, "S").SetInteger(0x8187); // only bits the mask blocks
        c.Advance(5000);
        Assert.Equal(1, Value(c, "N"));
    }

    [Theory]
    [InlineData("FBC", 0)]
    [InlineData("DDT", 0x2_0008)]
    public void BitComparisonsListTheBitsThatDiffer(string name, long reference)
    {
        var c = Make("S DINT 2, R DINT 2, D DINT 4, CC CONTROL, RC CONTROL, Go BOOL", $"XIC(Go){name}(S[0],R[0],D[0],CC,40,0,RC,4,0);");
        At(c, "S[0]").SetInteger(0x2_0008);
        At(c, "S[1]").SetInteger(1);
        Assert.Empty(c.GoToRun());
        Set(c, "Go", true);
        Assert.Equal((3, 17, 32), (Value(c, "D[0]"), Value(c, "D[1]"), Value(c, "D[2]")));
        Assert.True(On(c, "CC.DN") && On(c, "CC.FD") && !On(c, "RC.DN"));
        Assert.Equal((40, 3, reference), (Value(c, "CC.POS"), Value(c, "RC.POS"), Value(c, "R[0]")));
        Set(c, "Go", false);
        Assert.Equal((0, 0), (Value(c, "CC.POS"), Value(c, "RC.POS")));
    }

    [Fact]
    public void WithTheInhibitBitABitComparisonFindsOneAtATime()
    {
        var c = Make("S DINT 1, R DINT 1, D DINT 2, CC CONTROL, RC CONTROL, Go BOOL", "XIC(Go)FBC(S[0],R[0],D[0],CC,32,0,RC,2,0);");
        At(c, "S[0]").SetInteger(0b100100);
        At(c, "CC.IN").SetBool(true);
        Assert.Empty(c.GoToRun());
        Set(c, "Go", true);
        Assert.Equal((3, 2, false), (Value(c, "CC.POS"), Value(c, "D[0]"), On(c, "CC.DN")));
        Set(c, "Go", false);
        Set(c, "Go", true);
        Assert.Equal((6, 5, true), (Value(c, "CC.POS"), Value(c, "D[1]"), On(c, "RC.DN")));
        Set(c, "Go", false);
        Set(c, "Go", true);
        Assert.True(On(c, "CC.DN") && !On(c, "CC.FD"));
    }

    [Fact]
    public void ABitComparisonPastItsArrayFaults()
    {
        var c = Make("S DINT 1, R DINT 1, D DINT 2, CC CONTROL, RC CONTROL", "FBC(S[0],R[0],D[0],CC,33,0,RC,2,0);");
        Assert.Empty(c.GoToRun());
        c.Advance(2000);
        Assert.Equal((4, 20), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void MovesWithATargetStartFromIt()
    {
        var c = Make("B FBD_BIT_FIELD_DISTRIBUTE, M FBD_MASKED_MOVE");
        c.Programs[0].Routines[0] = new Routine("MainRoutine", RoutineLanguage.StructuredText)
        {
            Text = "B.Source := 16#F3; B.SourceBit := 4; B.Length := 4; B.DestBit := 30; B.Target := 5; BTDT(B); M.Source := 16#1234; M.Mask := 16#0F0F; M.Target := 16#ABCD; MVMT(M);",
        };
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Equal((unchecked((int)0xC000_0005), 0xA2C4), (Value(c, "B.Dest"), Value(c, "M.Dest")));
    }

    [Fact]
    public void AnAlarmTagOfAFileKeepsItsOwnDataWithTheSettingsOfNow()
    {
        const string Text = "<RSLogix5000Content><Controller Name=\"T\" ProcessorType=\"1769-L16ER-BB1B\"><Tags><Tag Name=\"A\" TagType=\"Base\" DataType=\"ALARM_DIGITAL\">"
            + "<Data Format=\"Alarm\"><AlarmDigitalParameters Severity=\"750\" Latched=\"true\" ProgTime=\"DT#1970\"/><AlarmConfig><Messages/></AlarmConfig></Data></Tag></Tags></Controller></RSLogix5000Content>";
        var c = L5xFile.Load(Text, out var notes);
        Assert.DoesNotContain(notes, note => note.Contains("Tag A", StringComparison.Ordinal));
        var tag = c.Tags.Find("A")!;
        Assert.True(tag.Ref.Member("Latched")!.Value.GetBool());
        Assert.Contains("Severity=\"750\" Latched=\"true\"", L5xFile.Save(c), StringComparison.Ordinal);
        tag.Ref.Member("Severity")!.Value.SetInteger(100);
        string saved = L5xFile.Save(c);
        Assert.Contains("Severity=\"100\" Latched=\"true\" ProgTime=\"DT#1970\"", saved, StringComparison.Ordinal);
        Assert.Contains("<Messages", saved, StringComparison.Ordinal);
        c.Tags.Add(new Tag("B", c.UserTypes.Find("ALARM_ANALOG")!));
        c.Tags.Find("B")!.Ref.Member("HLimit")!.Value.SetReal(42);
        Assert.Equal(42, L5xFile.Load(L5xFile.Save(c)).Tags.Find("B")!.Ref.Member("HLimit")!.Value.GetReal());
    }
}
