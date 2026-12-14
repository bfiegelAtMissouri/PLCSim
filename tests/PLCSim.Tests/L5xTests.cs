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
        <DataType Name="Station" Family="NoFamily" Class="User"><Members/></DataType>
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
        <Tag Name="Cell" TagType="Base" DataType="Station" ExternalAccess="Read/Write"/>
        <Tag Name="Grid" TagType="Base" DataType="DINT" Dimensions="4 4" ExternalAccess="Read/Write"/>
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
        </Tasks>
        </Controller>
        </RSLogix5000Content>
        """;

    [Fact]
    public void ALabProjectOpensWithWarningsForWhatIsLeftOut()
    {
        var controller = L5xFile.Load(Project.Trim(), out var warnings);
        Assert.Contains(warnings, w => w.Contains("User-defined data types", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.Contains("Tag Cell", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.Contains("Tag Grid", StringComparison.Ordinal) && w.Contains("multidimensional", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.Contains("MainProgram/Blocks", StringComparison.Ordinal) && w.Contains("Function Block Diagram", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.Contains("Task Fast", StringComparison.Ordinal));
        Assert.Equal(3, controller.Programs[0].Routines[0].Rungs.Count);
        Assert.True(controller.Programs[0].Scheduled);
        Assert.False(controller.Programs[1].Scheduled);
        Assert.Empty(controller.Verify());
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
}
