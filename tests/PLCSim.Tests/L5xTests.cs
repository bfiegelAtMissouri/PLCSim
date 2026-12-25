// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;

namespace PLCSim.Tests;

public class L5xTests
{
    /// <summary>An export shaped like Studio 5000's, with things PLCSim does not support yet mixed in.</summary>
    private const string Project = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <RSLogix5000Content SchemaRevision="1.0" SoftwareRevision="33.01" TargetName="Lab3" TargetType="Controller" ContainsContext="false" ExportDate="Mon Dec 14 08:00:00 2026" ExportOptions="NoRawData L5KData DecoratedData ForceProtectedEncoding AllProjDocTrans">
        <Controller Use="Target" Name="Lab3" ProcessorType="1769-L16ER-BB1B" MajorRev="33" MinorRev="11">
        <DataTypes>
        <DataType Name="Line" Family="NoFamily" Class="User"><Members>
        <Member Name="Cells" DataType="Station" Dimension="2" Radix="NullType" Hidden="false"/>
        <Member Name="Title" DataType="Short" Dimension="0" Radix="NullType" Hidden="false"/>
        </Members></DataType>
        <DataType Name="Short" Family="StringFamily" Class="User"><Members>
        <Member Name="LEN" DataType="DINT" Dimension="0" Radix="Decimal" Hidden="false"/>
        <Member Name="DATA" DataType="SINT" Dimension="8" Radix="ASCII" Hidden="false"/>
        </Members></DataType>
        <DataType Name="Station" Family="NoFamily" Class="User"><Members>
        <Member Name="ZZZZZZZZZZStation0" DataType="SINT" Dimension="0" Radix="Decimal" Hidden="true"/>
        <Member Name="Ready" DataType="BIT" Dimension="0" Radix="Decimal" Hidden="false" Target="ZZZZZZZZZZStation0" BitNumber="0"/>
        <Member Name="Jammed" DataType="BIT" Dimension="0" Radix="Decimal" Hidden="false" Target="ZZZZZZZZZZStation0" BitNumber="1"/>
        <Member Name="Count" DataType="INT" Dimension="0" Radix="Decimal" Hidden="false"><Description><![CDATA[Parts made]]></Description></Member>
        <Member Name="Speed" DataType="REAL" Dimension="0" Radix="Float" Hidden="false"/>
        <Member Name="Cycle" DataType="TIMER" Dimension="0" Radix="NullType" Hidden="false"/>
        </Members></DataType>
        <DataType Name="Odd" Family="NoFamily" Class="User"><Members>
        <Member Name="Axis" DataType="AXIS_SERVO" Dimension="0" Radix="NullType" Hidden="false"/>
        </Members></DataType>
        </DataTypes>
        <Modules>
        <Module Name="Local" CatalogNumber="1769-L16ER-BB1B"/>
        </Modules>
        <Tags>
        <Tag Name="Start" TagType="Alias" Radix="Decimal" AliasFor="Local:1:I.Data.2" ExternalAccess="Read/Write">
        <Description><![CDATA[Start pushbutton]]></Description>
        </Tag>
        <Tag Name="Lamp" TagType="Alias" AliasFor="Local:1:O.Data.0" ExternalAccess="Read/Write"/>
        <Tag Name="Run" TagType="Base" DataType="BOOL" Radix="Decimal" Constant="false" ExternalAccess="Read/Write">
        <Data Format="L5K"><![CDATA[0]]></Data>
        <Data Format="Decorated"><DataValue DataType="BOOL" Radix="Decimal" Value="0"/></Data>
        </Tag>
        <Tag Name="Delay" TagType="Base" DataType="TIMER" Constant="false" ExternalAccess="Read/Write">
        <Data Format="L5K"><![CDATA[[0,2500,0]]]></Data>
        </Tag>
        <Tag Name="Main" TagType="Base" DataType="Line" ExternalAccess="Read/Write">
        <Data Format="L5K"><![CDATA[[[[2,7,1.5,[0,500,0]],[1,-3,2.5,[0,900,0]]],[3,'abc$00$00$00$00$00']]]]></Data>
        </Tag>
        <Tag Name="Grid" TagType="Base" DataType="DINT" Dimensions="2 3" ExternalAccess="Read/Write">
        <Data Format="L5K"><![CDATA[[1,2,3,4,5,6]]]></Data>
        </Tag>
        <Tag Name="Flags" TagType="Base" DataType="BOOL" Dimensions="64" ExternalAccess="Read/Write"/>
        <Tag Name="Servo" TagType="Base" DataType="Odd" ExternalAccess="Read/Write"/>
        </Tags>
        <Programs>
        <Program Name="MainProgram" TestEdits="false" MainRoutineName="MainRoutine" Disabled="false" UseAsFolder="false">
        <Tags/>
        <Routines>
        <Routine Name="MainRoutine" Type="RLL">
        <RLLContent>
        <Rung Number="0" Type="N">
        <Comment><![CDATA[Seal in]]></Comment>
        <Text><![CDATA[[XIC(Start) ,XIC(Run) ]OTE(Run);]]></Text>
        </Rung>
        <Rung Number="1" Type="N">
        <Text><![CDATA[XIC(Run)TON(Delay,?,?);]]></Text>
        </Rung>
        <Rung Number="2" Type="N">
        <Text><![CDATA[XIC(Delay.DN)OTE(Lamp);]]></Text>
        </Rung>
        </RLLContent>
        </Routine>
        <Routine Name="Blocks" Type="FBD"/>
        </Routines>
        </Program>
        <Program Name="Alarms" MainRoutineName="MainRoutine">
        <Routines><Routine Name="MainRoutine" Type="RLL"><RLLContent/></Routine></Routines>
        </Program>
        </Programs>
        <Tasks>
        <Task Name="MainTask" Type="CONTINUOUS" Priority="10" Watchdog="500">
        <ScheduledPrograms><ScheduledProgram Name="MainProgram"/></ScheduledPrograms>
        </Task>
        <Task Name="Fast" Type="PERIODIC" Rate="10" Priority="5">
        <ScheduledPrograms><ScheduledProgram Name="Alarms"/></ScheduledPrograms>
        </Task>
        <Task Name="OnEvent" Type="EVENT" Priority="3"><ScheduledPrograms/></Task>
        </Tasks>
        </Controller>
        </RSLogix5000Content>
        """;

    [Fact]
    public void ALabProjectOpensWithWarningsForWhatIsLeftOut()
    {
        var controller = L5xFile.Load(Project.Trim(), out var warnings);
        Assert.Contains(warnings, w => w.Contains("data type Odd", StringComparison.Ordinal) && w.Contains("AXIS_SERVO", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.Contains("Tag Servo", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.Contains("MainProgram/Blocks", StringComparison.Ordinal) && w.Contains("Function Block Diagram", StringComparison.Ordinal));
        Assert.Equal(3, warnings.Count);
        Assert.Equal(3, controller.Programs[0].Routines[0].Rungs.Count);
        Assert.True(controller.Programs[0].Scheduled);
        Assert.Empty(controller.Verify());
    }

    private static DataRef At(Controller c, string operand) => Operand.Parse(operand).Resolve(null, c.Tags);

    [Fact]
    public void UserTypesArraysAndTasksAreReadAndRoundTrip()
    {
        var first = L5xFile.Load(Project.Trim());
        At(first, "Flags[33]").SetBool(true);
        var again = L5xFile.Load(L5xFile.Save(first), out var warnings);
        Assert.Equal(3, warnings.Count); // what PLCSim cannot use is still in the file
        foreach (var c in new[] { first, again })
        {
            Assert.False(At(c, "Main.Cells[0].Ready").GetBool());
            Assert.True(At(c, "Main.Cells[0].Jammed").GetBool());
            Assert.True(At(c, "Main.Cells[1].Ready").GetBool());
            Assert.Equal(-3, At(c, "Main.Cells[1].Count").GetInteger());
            Assert.Equal(2.5f, At(c, "Main.Cells[1].Speed").GetReal());
            Assert.Equal(900, At(c, "Main.Cells[1].Cycle.PRE").GetInteger());
            Assert.Equal("abc", At(c, "Main.Title").GetText());
            Assert.Equal(6, At(c, "Grid[1,2]").GetInteger());
            Assert.True(At(c, "Flags[33]").GetBool());
            Assert.False(At(c, "Flags[1]").GetBool());
            var station = (StructType)c.UserTypes.Find("Station")!;
            Assert.Equal("Parts made", station.Find("Count")!.Description);
            Assert.Equal((0, 2, 4, 8, 20), (station.Find("Ready")!.Offset, station.Find("Count")!.Offset, station.Find("Speed")!.Offset, station.Find("Cycle")!.Offset, station.Size));
            var fast = c.Tasks.Single(task => "Fast" == task.Name);
            Assert.Equal((TaskKind.Periodic, 10_000, 5), (fast.Kind, fast.PeriodMicroseconds, fast.Priority));
            Assert.Same(fast, c.TaskOf(c.Programs.Single(p => "Alarms" == p.Name)));
        }
    }

    [Fact]
    public void AliasTagsRunAsTheTagsTheyNameAndTheTimerPresetComesFromTheTag()
    {
        var controller = L5xFile.Load(Project.Trim());
        var inputs = (PLCSim.Core.IO.DiscreteModule)controller.Modules[0];
        var outputs = (PLCSim.Core.IO.DiscreteModule)controller.Modules[0];
        Assert.Empty(controller.GoToRun());
        inputs.FieldInputs[2] = true;
        controller.Advance(10_000);
        inputs.FieldInputs[2] = false;
        controller.Advance(2_400_000);
        Assert.False(outputs.FieldOutputs[0]);
        controller.Advance(200_000);
        Assert.True(outputs.FieldOutputs[0]);
    }

    [Fact]
    public void AliasesAreSavedAndReadBack()
    {
        var controller = L5xFile.Load(Project.Trim());
        var again = L5xFile.Load(L5xFile.Save(controller));
        Assert.Equal("Local:1:I.Data.2", again.Tags.FindAlias("Start"));
        Assert.Empty(again.Verify());
    }

    [Fact]
    public void AnAliasCannotShareATagsName()
    {
        var scope = new TagScope();
        scope.Add(new Tag("Start", AtomicType.Bool));
        Assert.Throws<ArgumentException>(() => scope.AddAlias("Start", "Local:1:I.Data.0"));
    }

    [Fact]
    public void ProgramsKeepTheirOrderWhenOneThatIsNotScheduledStandsBetweenOthers()
    {
        var controller = new Controller(ControllerModel.L16ER);
        foreach (string name in new[] { "First", "PowerUpHandler", "Last" })
        {
            controller.Programs.Add(new Program(name) { Scheduled = "PowerUpHandler" != name });
        }
        string text = L5xFile.Save(controller);
        Assert.Equal(["First", "PowerUpHandler", "Last"], L5xFile.Load(text).Programs.Select(p => p.Name));

        // The task's own list decides the order in which its programs run.
        string swapped = text.Replace("<ScheduledProgram Name=\"First\"", "<ScheduledProgram Name=\"X\"", StringComparison.Ordinal)
            .Replace("<ScheduledProgram Name=\"Last\"", "<ScheduledProgram Name=\"First\"", StringComparison.Ordinal)
            .Replace("<ScheduledProgram Name=\"X\"", "<ScheduledProgram Name=\"Last\"", StringComparison.Ordinal);
        Assert.Equal(["Last", "PowerUpHandler", "First"], L5xFile.Load(swapped).Programs.Select(p => p.Name));
    }
}
