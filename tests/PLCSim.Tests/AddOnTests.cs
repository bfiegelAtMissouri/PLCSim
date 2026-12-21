// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Xml.Linq;
using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

/// <summary>Add-On Instructions as 1756-PM010 describes them, event tasks, and what a saved project keeps of the file it
/// was opened from.</summary>
public class AddOnTests
{
    private static Routine Ladder(string name, params string[] rungs)
    {
        var routine = new Routine(name);
        routine.Rungs.AddRange(rungs.Select(text => Rung.Parse(text)));
        return routine;
    }

    private static Routine Text(string name, string text) => new(name, RoutineLanguage.StructuredText) { Text = text };

    private static Controller Make(params string[] rungs)
    {
        var c = new Controller(ControllerModel.L16ER);
        foreach (string name in new[] { "N", "M", "Count" })
        {
            c.Tags.Add(new Tag(name, AtomicType.Dint));
        }
        foreach (string name in new[] { "Go", "Lamp", "Lamp2" })
        {
            c.Tags.Add(new Tag(name, AtomicType.Bool));
        }
        c.Tags.Add(new Tag("Row", AtomicType.Dint, 6));
        var program = new Core.Program("MainProgram");
        program.Routines.Add(Ladder("MainRoutine", rungs));
        c.Programs.Add(program);
        return c;
    }

    private static AddOnDefinition Define(Controller c, string name, string members, params Routine[] routines)
    {
        var definition = new AddOnDefinition(name, AddOnDefinition.ParseMembers(members, c.UserTypes));
        definition.Body.Routines.AddRange(routines);
        c.UserTypes.Add(definition);
        return definition;
    }

    private static DataRef At(Controller c, string operand) => Operand.Parse(operand).Resolve(null, c.Tags);

    private static long Int(Controller c, string operand) => At(c, operand).GetInteger();

    private static void Run(Controller c)
    {
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Null(c.MajorFault);
    }

    private const string ScaleMembers = "Input Value : DINT\nInput Gain : DINT optional = 3\nOutput Result : DINT // scaled\nOutput High : BOOL\nInOut Log : DINT[4]\nLocal Uses : DINT";

    private static Controller WithScale(params string[] rungs)
    {
        var c = Make(rungs);
        Define(c, "Scale", ScaleMembers, Ladder("Logic", "MUL(Value,Gain,Result)ADD(Uses,1,Uses)MOVE(Uses,Log[2]);", "GT(Result,100)OTE(High);"));
        c.Tags.Add(new Tag("S1", c.UserTypes.Find("Scale")!));
        c.Tags.Add(new Tag("S2", c.UserTypes.Find("Scale")!));
        return c;
    }

    [Fact]
    public void ParametersAreCopiedInAndOutAndEachUseHasItsOwnLocalTags()
    {
        var c = WithScale("Scale(S1,N,M,Lamp,Row);", "Scale(S2,50,Count,Lamp2,Row)OTE(Go);");
        At(c, "S2.Gain").SetInteger(4);
        At(c, "N").SetInteger(7);
        Run(c);
        c.Scan();
        Assert.Equal((21, 200, 2), (Int(c, "M"), Int(c, "Count"), Int(c, "Row[2]")));
        Assert.Equal((false, true, true), (At(c, "Lamp").GetBool(), At(c, "Lamp2").GetBool(), At(c, "Go").GetBool()));
        Assert.Equal(21, Int(c, "S1.Result"));
        Assert.Throws<OperandException>(() => At(c, "S1.Uses"));
    }

    [Fact]
    public void WithTheRungFalseInputsAreCopiedButNothingRuns()
    {
        var c = WithScale("XIC(Go)Scale(S1,N,M,Lamp,Row)OTE(Lamp2);");
        At(c, "N").SetInteger(7);
        At(c, "M").SetInteger(-1);
        Run(c);
        Assert.Equal((7, 0), (Int(c, "S1.Value"), Int(c, "M"))); // prescan copied Result out
        At(c, "M").SetInteger(-1);
        c.Scan();
        Assert.Equal(-1, Int(c, "M"));
        Assert.False(At(c, "Lamp2").GetBool());
    }

    [Fact]
    public void TheEnableInFalseAndPrescanRoutinesRunWhenInUse()
    {
        var c = Make("XIC(Go)Hold(H,N);");
        var hold = Define(c, "Hold", "Output Out : DINT\nLocal Starts : DINT", Text("Logic", "Out := 1;"), Text("EnableInFalse", "Out := 2; EnableOut := 1;"),
            Text("Prescan", "Starts := Starts + 1; Out := 30 + Starts;"));
        c.Tags.Add(new Tag("H", hold.Type));
        Run(c);
        Assert.Equal(0, Int(c, "N"));
        c.GoToProgram();
        hold.RunsEnableInFalse = true;
        hold.RunsPrescan = true;
        Assert.Empty(c.GoToRun());
        Assert.Equal(31, Int(c, "N"));
        c.Scan();
        Assert.Equal(2, Int(c, "N"));
        Assert.False(At(c, "H.EnableOut").GetBool());
        At(c, "Go").SetBool(true);
        c.Scan();
        Assert.Equal(1, Int(c, "N"));
    }

    [Fact]
    public void TheLogicMayClearEnableOutToMakeTheRungFalse()
    {
        var c = Make("Check(K,N)OTE(Lamp);");
        c.Tags.Add(new Tag("K", Define(c, "Check", "Input Value : DINT", Ladder("Logic", "GT(Value,5)OTE(EnableOut);")).Type));
        Assert.False(c.UserTypes.AddOns[0].Instruction.IsOutput);
        Run(c);
        Assert.False(At(c, "Lamp").GetBool());
        At(c, "N").SetInteger(6);
        c.Scan();
        Assert.True(At(c, "Lamp").GetBool());
    }

    [Fact]
    public void TimersInAnAddOnKeepTheirOwnTimeForEachUse()
    {
        var c = Make("XIC(Go)Delay(D1,Lamp);", "Delay(D2,Lamp2);");
        var delay = Define(c, "Delay", "Output Done : BOOL\nLocal T : TIMER", Ladder("Logic", "TON(T,?,?);", "XIC(T.DN)OTE(Done);"));
        c.Tags.Add(new Tag("D1", delay.Type));
        c.Tags.Add(new Tag("D2", delay.Type));
        c.ScanMicroseconds = 300;
        delay.Body.Routines[0].Rungs.Insert(0, Rung.Parse("MOVE(50,T.PRE);"));
        Assert.Empty(c.GoToRun());
        c.Advance(30_000);
        At(c, "Go").SetBool(true);
        c.Advance(25_000);
        Assert.Equal((false, true), (At(c, "Lamp").GetBool(), At(c, "Lamp2").GetBool()));
        c.Advance(30_000);
        Assert.True(At(c, "Lamp").GetBool());
    }

    [Fact]
    public void AddOnsNestAndStructuredTextCallsThem()
    {
        var c = Make("JSR(Calls,0);");
        Define(c, "Twice", "Input X : DINT\nOutput Y : DINT", Text("Logic", "Y := X * 2;"));
        var four = Define(c, "Four", "Input X : DINT\nOutput Y : DINT\nLocal A : Twice\nLocal Middle : DINT", Text("Logic", "Twice(A, X, Middle); Twice(A, Middle, Y);"));
        c.Tags.Add(new Tag("F", four.Type));
        c.Programs[0].Routines.Add(Text("Calls", "Four(F, 5, N);"));
        Run(c);
        Assert.Equal(20, Int(c, "N"));
    }

    [Fact]
    public void AParameterMayBeAnAliasForALocalTag()
    {
        var c = Make("Timed(D,N);");
        var timed = Define(c, "Timed", "Input Preset : DINT alias T.PRE\nOutput Running : BOOL optional alias T.EN\nLocal T : TIMER", Ladder("Logic", "TON(T,?,?);"));
        c.Tags.Add(new Tag("D", timed.Type));
        At(c, "N").SetInteger(500);
        Run(c);
        Assert.Equal(500, Int(c, "D.Preset"));
        Assert.True(At(c, "D.Running").GetBool());
    }

    [Theory]
    [InlineData("Scale(S1,N,M,Lamp);")]
    [InlineData("Scale(S1,N,M,Lamp,N);")]
    [InlineData("Scale(S1,N,M,Lamp,Row[0]);")]
    [InlineData("Scale(N,N,M,Lamp,Row);")]
    [InlineData("Scale(S1,N,5,Lamp,Row);")]
    [InlineData("Scale(S1,N,M,N,Row);")]
    public void WrongArgumentsDoNotVerify(string rung) => Assert.NotEmpty(WithScale(rung).Verify());

    [Theory]
    [InlineData("MOVE(Outside,Value);")]
    [InlineData("JSR(Logic,0);")]
    [InlineData("OTE(Local:1:O.Data.0);")]
    public void TheLogicSeesOnlyItsOwnTags(string rung)
    {
        var c = WithScale();
        c.Tags.Add(new Tag("Outside", AtomicType.Dint));
        Assert.Empty(c.Verify());
        c.UserTypes.AddOns[0].Body.Routines[0].Rungs.Add(Rung.Parse(rung));
        Assert.StartsWith("Scale/Logic rung 2", Assert.Single(c.Verify()), StringComparison.Ordinal);
    }

    [Fact]
    public void AFaultInTheLogicEndsTheInstructionAndGoesOnAfterItWhenCleared()
    {
        var c = Make("Bad(B,N,M)ADD(Count,1,Count);");
        c.Tags.Add(new Tag("B", Define(c, "Bad", "Input I : DINT\nOutput O : DINT\nLocal A : DINT[2]", Ladder("Logic", "MOVE(1,A[I]);", "MOVE(9,O);")).Type));
        c.Tags.Add(new Tag("Fault", AtomicType.Dint, 11));
        c.Programs[0].Routines.Add(Text("OnFault", "GSV(Program,THIS,MajorFaultRecord,Fault[0]); Fault[2] := 0; SSV(Program,THIS,MajorFaultRecord,Fault[0]);"));
        c.Programs[0].FaultRoutineName = "OnFault";
        At(c, "N").SetInteger(8);
        Run(c);
        Assert.Equal((0, 1), (Int(c, "M"), Int(c, "Count")));
    }

    [Fact]
    public void ChangingADefinitionKeepsValuesAndRoutines()
    {
        var c = WithScale("Scale(S1,N,M,Lamp,Row);");
        At(c, "S1.Gain").SetInteger(9);
        var old = c.UserTypes.AddOns[0];
        TagEdit.SetAddOn(c, new AddOnDefinition("Scale", AddOnDefinition.ParseMembers(old.FormatMembers() + "\nLocal Extra : REAL", c.UserTypes, old)));
        Assert.Equal(9, Int(c, "S1.Gain"));
        Assert.Equal(3, Int(c, "S2.Gain"));
        Assert.Equal(2, c.UserTypes.AddOns[0].Body.Routines[0].Rungs.Count);
        Assert.Empty(c.Verify());
        Assert.Contains("tag S1", TagEdit.UsersOf(c, c.UserTypes.AddOns[0]));
    }

    [Theory]
    [InlineData("Speed : REAL")]
    [InlineData("Input Speed : TIMER")]
    [InlineData("Input Speed : NOTHING")]
    [InlineData("Input A : DINT\nLocal A : DINT")]
    [InlineData("Input A : DINT = x")]
    public void WrongMembersAreRefused(string text) => Assert.Throws<FormatException>(() => AddOnDefinition.ParseMembers(text, new UserTypes()));

    [Fact]
    public void AddOnsRoundTripThroughL5x()
    {
        var c = WithScale("Scale(S1,N,M,Lamp,Row);");
        At(c, "S1.Gain").SetInteger(8);
        At(c, "N").SetInteger(2);
        var again = L5xFile.Load(L5xFile.Save(c), out var warnings);
        Assert.Empty(warnings);
        Assert.Equal(c.UserTypes.AddOns[0].FormatMembers(), again.UserTypes.AddOns[0].FormatMembers());
        Assert.Equal((8, 3), (Int(again, "S1.Gain"), Int(again, "S2.Gain")));
        Run(again);
        Assert.Equal(16, Int(again, "M"));
    }

    [Fact]
    public void LocalTagsKeepTheirValuesInASavedProject()
    {
        var c = Make("Work(W[1],N);");
        var work = Define(c, "Work", "Output Runs : DINT\nLocal Total : DINT\nLocal T : TIMER\nLocal Note : STRING\nLocal Marks : BOOL[32]",
            Text("Logic", "Total := Total + 1; T.ACC := T.ACC + 5; Note := 'a ?> b'; Marks[31] := 1; Runs := Total;"));
        c.Tags.Add(new Tag("W", work.Type, 2));
        c.Programs[0].Tags.Add(new Tag("Own", work.Type));
        c.Programs[0].Routines[0].Rungs.Add(Rung.Parse("Work(Own,M);"));
        Run(c);
        c.Scan();
        var again = L5xFile.Load(L5xFile.Save(c), out var warnings);
        Assert.Empty(warnings);
        Assert.Equal(c.Tags.Find("W")!.Data, again.Tags.Find("W")!.Data);
        Assert.Equal(c.Programs[0].Tags.Find("Own")!.Data, again.Programs[0].Tags.Find("Own")!.Data);
        Run(again);
        Assert.Equal((3, 3), (Int(again, "N"), Int(again, "M")));
    }

    [Fact]
    public void DataPLCSimCannotReadIsWrittenBackUntilTheTagChanges()
    {
        string file = LabFile.Replace("<Tag Name=\"Servo\"", "<Tag Name=\"Use\" TagType=\"Base\" DataType=\"Good\"><Data Format=\"L5K\"><![CDATA[[1,42,99]]]></Data>"
            + "<Data Format=\"Decorated\"><Structure DataType=\"Good\"><DataValueMember Name=\"X\" DataType=\"DINT\" Value=\"42\"/></Structure></Data></Tag><Tag Name=\"Servo\"",
            StringComparison.Ordinal);
        var c = L5xFile.Load(file);
        Assert.Equal(42, Int(c, "Use.X"));
        Assert.Contains("[1,42,99]", L5xFile.Save(c), StringComparison.Ordinal);
        At(c, "Use.X").SetInteger(43);
        string saved = L5xFile.Save(c);
        Assert.DoesNotContain("[1,42,99]", saved, StringComparison.Ordinal);
        Assert.Equal(43, Int(L5xFile.Load(saved), "Use.X"));
    }

    private static string L5kOf(string file, string tag) => XDocument.Parse(file).Descendants("Tag").Single(t => tag == (string?)t.Attribute("Name"))
        .Elements("Data").Where(d => "L5K" == (string?)d.Attribute("Format")).Select(d => d.Value).SingleOrDefault() ?? "";

    [Fact]
    public void AnAddOnsValuesAreWrittenInTheOrderRockwellPublishes()
    {
        // BOOLs of parameters and local tags share hidden DINTs, each where its first BOOL is listed (1756-RM084).
        var c = Make();
        string bits = string.Join('\n', Enumerable.Range(0, 31).Select(i => $"Local B{i} : BOOL = {(29 == i || 30 == i ? 1 : 0)}"));
        var type = Define(c, "Packed", $"Input First : DINT = 11\nInput Flag : BOOL = 1\nOutput Second : REAL = 2.5\nInput Third : INT = 13\nLocal Small : SINT = 14\n"
            + $"Local Wide : DINT[2]\n{bits}\nLocal Last : DINT = 15").Type;
        c.Tags.Add(new Tag("P", type));
        string saved = L5xFile.Save(c);
        Assert.Equal("[5,11,2.50000000e+000,13,14,[0,0],3,15]", L5kOf(saved, "P"));
        Assert.DoesNotContain("PLCSim-values", saved, StringComparison.Ordinal);
    }

    private static string StudioFile(string members, string l5k, string value)
    {
        string file = LabFile.Replace("<LocalTags/><Routines><Routine Name=\"Logic\" Type=\"RLL\">", $"<LocalTags>{members}</LocalTags><Routines><Routine Name=\"Logic\" Type=\"RLL\">",
            StringComparison.Ordinal);
        return file.Replace("<Tag Name=\"Servo\"", $"<Tag Name=\"Use\" TagType=\"Base\" DataType=\"Good\"><Data Format=\"L5K\"><![CDATA[{l5k}]]></Data><Data Format=\"Decorated\">"
            + $"<Structure DataType=\"Good\"><DataValueMember Name=\"X\" DataType=\"DINT\" Value=\"{value}\"/></Structure></Data></Tag><Tag Name=\"Servo\"", StringComparison.Ordinal);
    }

    [Fact]
    public void LocalTagsOfAStudio5000FileAreReadWhenTheParametersAgree()
    {
        const string Locals = "<LocalTag Name=\"Total\" DataType=\"DINT\"/><LocalTag Name=\"T\" DataType=\"TIMER\"/>";
        var c = L5xFile.Load(StudioFile(Locals, "[1,42,99,[0,500,120]]", "42"), out var warnings);
        Assert.DoesNotContain(warnings, w => w.Contains("Tag Use", StringComparison.Ordinal));
        var use = c.Tags.Find("Use")!;
        var type = (StructType)use.Type;
        Assert.Equal(99, use.Ref.Member(type.Members.Single(m => "Total" == m.Name)).GetInteger());
        Assert.Equal(120, use.Ref.Member(type.Members.Single(m => "T" == m.Name)).Member("ACC")!.Value.GetInteger());

        // Parameters that do not agree, or a different number of values: the first values, and a note.
        foreach (string l5k in new[] { "[1,43,99,[0,500,120]]", "[1,42,99,[0,500,120],7]", "[1,42,99]" })
        {
            c = L5xFile.Load(StudioFile(Locals, l5k, "42"), out warnings);
            Assert.Contains(warnings, w => w.Contains("Tag Use", StringComparison.Ordinal));
            Assert.Equal(42, Int(c, "Use.X"));
            use = c.Tags.Find("Use")!;
            Assert.Equal(0, use.Ref.Member(((StructType)use.Type).Members.Single(m => "Total" == m.Name)).GetInteger());
            Assert.Contains(l5k, L5xFile.Save(c), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ALayoutWhereASmallLocalTagMovesIsNotTakenAsKnown()
    {
        var c = Make();
        var type = Define(c, "Moves", "Input A : SINT = 1\nLocal Big : DINT = 2\nLocal Little : SINT = 3").Type;
        Assert.False(type.HasKnownLayout);
        c.Tags.Add(new Tag("V", type));
        c.Tags.Find("V")!.Ref.Member(type.Members.Single(m => "Little" == m.Name)).SetInteger(77);
        string saved = L5xFile.Save(c);
        Assert.Equal("", L5kOf(saved, "V"));
        Assert.Equal(c.Tags.Find("V")!.Data, L5xFile.Load(saved).Tags.Find("V")!.Data);
    }

    // Event tasks -------------------------------------------------------------------------------------------------

    private static ControllerTask AddEvent(Controller c, string name, int priority, string text)
    {
        var task = new ControllerTask(name, TaskKind.Event) { Priority = priority };
        var program = new Core.Program(name + "Program") { Task = task };
        program.Routines.Add(Text("MainRoutine", text));
        c.Tasks.Add(task);
        c.Programs.Add(program);
        return task;
    }

    [Fact]
    public void AnEventInstructionRunsItsTaskAtOnceInTheMiddleOfTheContinuousTask()
    {
        var c = Make("ADD(N,1,N)EVENT(Alarm)MOVE(N,M);", "ADD(Count,1,Count);");
        var task = AddEvent(c, "Alarm", 5, "N := N * 10; GSV(Task,THIS,Status,Row[0]);");
        Run(c);
        Assert.Equal((10, 10, 1, 1), (Int(c, "N"), Int(c, "M"), Int(c, "Count"), Int(c, "Row[0]")));
        Assert.Equal((1, 0), (task.ScanCount, task.OverlapCount));
    }

    [Fact]
    public void ATaskOfLowerPriorityWaitsAndASecondTriggerIsAnOverlap()
    {
        var c = Make("EVENT(First);");
        AddEvent(c, "First", 3, "EVENT(Second); EVENT(Second); N := 1;");
        var second = AddEvent(c, "Second", 7, "M := N;");
        Run(c);
        Assert.Equal((1, 1, 1), (Int(c, "M"), second.ScanCount, second.OverlapCount));
        Assert.Equal(5, second.Status);
    }

    [Fact]
    public void AnEventTaskWithATimeoutRunsWhenNothingTriggersIt()
    {
        var c = Make("NOP();");
        var task = AddEvent(c, "Watch", 5, "N := N + 1;");
        task.HasTimeout = true;
        task.PeriodMicroseconds = 10_000;
        Assert.Empty(c.GoToRun());
        c.Advance(35_000);
        Assert.Equal((3, 2), (Int(c, "N"), task.Status));
        var again = L5xFile.Load(L5xFile.Save(c), out var warnings);
        Assert.Empty(warnings);
        Assert.Equal((TaskKind.Event, true, 10_000), (again.Tasks[1].Kind, again.Tasks[1].HasTimeout, again.Tasks[1].PeriodMicroseconds));
    }

    // Keeping the file --------------------------------------------------------------------------------------------

    private const string LabFile = """
        <RSLogix5000Content SchemaRevision="1.0" SoftwareRevision="38.03" TargetName="Lab" TargetType="Controller" ContainsContext="false" ExportDate="x" Owner="Lab">
        <Controller Use="Target" Name="Lab" ProcessorType="1769-L18ER-BB1B" MajorRev="38" MinorRev="12" TimeSlice="20" CommPath="AB\1">
        <RedundancyInfo Enabled="false"/>
        <DataTypes><DataType Name="Odd" Family="NoFamily" Class="User"><Members><Member Name="A" DataType="AXIS_SERVO" Dimension="0"/></Members></DataType></DataTypes>
        <Modules><Module Name="Local" CatalogNumber="1769-L18ER-BB1B"/><Module Name="Valves" CatalogNumber="1734-OB8"><Ports/></Module></Modules>
        <AddOnInstructionDefinitions>
        <AddOnInstructionDefinition Name="Blocks" Revision="2.1"><Parameters/><LocalTags/><Routines><Routine Name="Logic" Type="FBD"><FBDContent SheetSize="A"/></Routine></Routines></AddOnInstructionDefinition>
        <AddOnInstructionDefinition Name="Good" Revision="3.4" Vendor="Lab" ExecutePrescan="false" ExecuteEnableInFalse="false">
        <RevisionNote><![CDATA[kept]]></RevisionNote>
        <Parameters><Parameter Name="EnableIn" TagType="Base" DataType="BOOL" Usage="Input" Required="false" Visible="false"/>
        <Parameter Name="X" TagType="Base" DataType="DINT" Usage="Input" Radix="Hex" Required="true" Visible="true"/></Parameters>
        <LocalTags/><Routines><Routine Name="Logic" Type="RLL"><RLLContent><Rung Number="0" Type="N"><Text><![CDATA[NOP();]]></Text></Rung></RLLContent></Routine></Routines>
        </AddOnInstructionDefinition>
        </AddOnInstructionDefinitions>
        <Tags>
        <Tag Name="Mask" TagType="Base" DataType="DINT" Radix="Hex" Constant="true" ExternalAccess="Read Only"><Comments><Comment Operand=".0"><![CDATA[first]]></Comment></Comments><Data Format="L5K"><![CDATA[5]]></Data><Data Format="Decorated"><DataValue DataType="DINT" Radix="Hex" Value="16#0000_0005"/></Data></Tag>
        <Tag Name="Servo" TagType="Base" DataType="Odd"/>
        <Tag Name="Shared" TagType="Consumed" DataType="DINT"><ConsumeInfo Producer="P"/></Tag>
        <Tag Name="Gone" TagType="Base" DataType="DINT" Constant="true"/>
        </Tags>
        <Programs>
        <Program Name="MainProgram" TestEdits="false" MainRoutineName="MainRoutine" UseAsFolder="false">
        <Description><![CDATA[The program]]></Description>
        <Tags/>
        <Routines>
        <Routine Name="Sheet" Type="FBD"><FBDContent SheetSize="B"><Sheet Number="1"/></FBDContent></Routine>
        <Routine Name="MainRoutine" Type="RLL"><Description><![CDATA[Main]]></Description><RLLContent>
        <Rung Number="0" Type="N"><Text><![CDATA[XIC(]]></Text></Rung>
        <Rung Number="1" Type="N"><Text><![CDATA[NOP();]]></Text></Rung>
        </RLLContent></Routine>
        </Routines>
        </Program>
        </Programs>
        <Tasks><Task Name="MainTask" Type="CONTINUOUS" Priority="10" Watchdog="500" DisableUpdateOutputs="true"><ScheduledPrograms><ScheduledProgram Name="MainProgram"/></ScheduledPrograms></Task></Tasks>
        <WallClockTime LocalTimeAdjustment="0" TimeZone="0"/>
        <Trends><Trend Name="Speed"/></Trends>
        </Controller>
        </RSLogix5000Content>
        """;

    [Fact]
    public void SavingKeepsWhatPLCSimCannotUse()
    {
        var c = L5xFile.Load(LabFile, out var warnings);
        foreach (string name in new[] { "Odd", "Valves", "Blocks", "Servo", "Shared", "Sheet", "rung 0" })
        {
            Assert.Contains(warnings, w => w.Contains(name, StringComparison.Ordinal));
        }
        c.Tags.Find("Mask")!.Ref.SetInteger(6);
        c.Tags.Remove("Gone");
        c.Tags.Add(new Tag("Added", AtomicType.Bool));
        string saved = L5xFile.Save(c);
        var controller = XDocument.Parse(saved).Root!.Element("Controller")!;
        XElement Named(string list, string name) => controller.Descendants(list).First().Elements().Single(e => name == (string?)e.Attribute("Name"));

        Assert.Equal(("1769-L18ER-BB1B", "12", "20"), ((string?)controller.Attribute("ProcessorType"), (string?)controller.Attribute("MinorRev"), (string?)controller.Attribute("TimeSlice")));
        Assert.Equal(["RedundancyInfo", "DataTypes", "Modules", "AddOnInstructionDefinitions", "Tags", "Programs", "Tasks", "WallClockTime", "Trends"],
            controller.Elements().Select(e => e.Name.LocalName));
        Assert.Equal("AXIS_SERVO", (string?)Named("DataTypes", "Odd").Descendants("Member").Single().Attribute("DataType"));
        Assert.NotNull(Named("Modules", "Valves").Element("Ports"));
        Assert.Equal("A", (string?)Named("AddOnInstructionDefinitions", "Blocks").Descendants("FBDContent").Single().Attribute("SheetSize"));
        var good = Named("AddOnInstructionDefinitions", "Good");
        Assert.Equal(("3.4", "Lab", "kept"), ((string?)good.Attribute("Revision"), (string?)good.Attribute("Vendor"), good.Element("RevisionNote")!.Value));
        Assert.Equal("Hex", (string?)good.Descendants("Parameter").Single(p => "X" == (string?)p.Attribute("Name")).Attribute("Radix"));

        var mask = Named("Tags", "Mask");
        Assert.Equal(("Hex", "true", "Read Only"), ((string?)mask.Attribute("Radix"), (string?)mask.Attribute("Constant"), (string?)mask.Attribute("ExternalAccess")));
        Assert.Equal(["Comments", "Data"], mask.Elements().Select(e => e.Name.LocalName));
        Assert.Equal("6", mask.Element("Data")!.Value);
        Assert.Equal(["Added", "Mask", "Servo", "Shared"], controller.Element("Tags")!.Elements().Select(e => (string)e.Attribute("Name")!).Order());

        var program = Named("Programs", "MainProgram");
        Assert.Equal("The program", program.Element("Description")!.Value);
        Assert.NotNull(program.Descendants("Sheet").SingleOrDefault());
        Assert.Equal(["XIC(", "NOP();"], program.Descendants("Text").Select(t => t.Value));
        Assert.Equal("true", (string?)Named("Tasks", "MainTask").Attribute("DisableUpdateOutputs"));

        Assert.Equal(saved, L5xFile.Save(L5xFile.Load(saved)));
    }
}
