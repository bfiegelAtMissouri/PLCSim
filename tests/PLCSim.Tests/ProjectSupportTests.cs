// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.IO;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

/// <summary>Arrays of several dimensions, BOOL arrays, user-defined types, tasks, fault routines, and IOT.</summary>
public class ProjectSupportTests
{
    private static Controller Make(params string[] rungs)
    {
        var c = new Controller(ControllerModel.L16ER);
        var program = new Core.Program("MainProgram");
        program.Routines.Add(Routine("MainRoutine", rungs));
        c.Programs.Add(program);
        foreach (string name in new[] { "N", "I", "J", "After", "Handled" })
        {
            c.Tags.Add(new Tag(name, AtomicType.Dint));
        }
        c.Tags.Add(new Tag("Go", AtomicType.Bool));
        c.Tags.Add(new Tag("R", AtomicType.Real));
        c.Tags.Add(new Tag("Ctl", StructType.Control));
        c.Tags.Add(new Tag("Row", AtomicType.Dint, 4));
        c.Tags.Add(new Tag("Grid", AtomicType.Dint, [2, 3]));
        c.Tags.Add(new Tag("Cube", AtomicType.Dint, [2, 3, 4]));
        c.Tags.Add(new Tag("Flags", AtomicType.Bool, 64));
        return c;
    }

    private static Routine Routine(string name, params string[] rungs)
    {
        var routine = new Routine(name);
        routine.Rungs.AddRange(rungs.Select(text => Rung.Parse(text)));
        return routine;
    }

    private static DataRef At(Controller c, string operand) => Operand.Parse(operand).Resolve(c.Programs[0].Tags, c.Tags);

    private static long Int(Controller c, string operand) => At(c, operand).GetInteger();

    private static Controller Run(Controller c, Action<Controller>? before = null)
    {
        Assert.Empty(c.Verify());
        foreach (var program in c.Programs)
        {
            foreach (var rung in program.Routines.SelectMany(r => r.Rungs))
            {
                c.ApplyRungValues(program, rung);
            }
        }
        before?.Invoke(c);
        Assert.Empty(c.GoToRun());
        c.Scan();
        return c;
    }

    // Arrays ------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheLastDimensionChangesFastestInMemory()
    {
        var c = Run(Make("COP(Cube[1,0,2],Row[0],3);"), c =>
        {
            for (int i = 0; i < 24; ++i)
            {
                c.Tags.Find("Cube")!.Element(i).SetInteger(i);
            }
        });
        Assert.Equal(14, Int(c, "Cube[1,0,2]"));
        Assert.Equal([14, 15, 16], Enumerable.Range(0, 3).Select(i => Int(c, $"Row[{i}]")));
    }

    [Theory]
    [InlineData("Grid[1,3]")]
    [InlineData("Grid[-1,0]")]
    public void EachIndexIsCheckedAgainstItsOwnDimension(string operand)
    {
        var exception = Assert.Throws<OperandException>(() => At(Make(), operand));
        Assert.Equal((4, 20), (exception.FaultType, exception.FaultCode));
    }

    [Theory]
    [InlineData("MOVE(Grid[1],N);")]
    [InlineData("MOVE(Row[1,1],N);")]
    [InlineData("MOVE(N[1],N);")]
    [InlineData("MOVE(Row[R],N);")]
    [InlineData("SIZE(Grid,2,N);")]
    [InlineData("SIZE(N,0,N);")]
    [InlineData("AVE(Grid[0,0],2,R,Ctl,3,0);")]
    [InlineData("IOT(N);")]
    [InlineData("IOT(Local:1:I);")]
    public void WrongReferencesDoNotVerify(string rung) => Assert.NotEmpty(Make(rung).Verify());

    [Fact]
    public void AnIndexMayBeAnExpressionAndABitNumberATag()
    {
        var c = Run(Make("MOVE(Grid[I,J + 1],N);", "XIC(N.[J])OTE(Go);", "XIC(Flags[I * 32 + J])ADD(After,1,After);"), c =>
        {
            At(c, "I").SetInteger(1);
            At(c, "J").SetInteger(1);
            At(c, "Grid[1,2]").SetInteger(2);
            At(c, "Flags[33]").SetBool(true);
        });
        Assert.Equal(2, Int(c, "N"));
        Assert.True(At(c, "Go").GetBool());
        Assert.Equal(1, Int(c, "After"));
    }

    [Fact]
    public void ABoolArrayIsStoredAsTheBitsOfDints()
    {
        var c = Run(Make("OTE(Flags[33]);", "SIZE(Flags,0,N);"));
        var tag = c.Tags.Find("Flags")!;
        Assert.Equal(8, tag.Data.Length);
        Assert.Equal(2, tag.Data[4]);
        Assert.Equal(64, Int(c, "N"));
    }

    [Theory]
    [InlineData(0, "Grid[0,1]", 2, 35)]
    [InlineData(1, "Grid[1,0]", 3, 50)]
    public void AveWorksAlongTheDimensionToVary(int dimension, string from, int length, float expected)
    {
        var c = Run(Make($"AVE({from},{dimension},R,Ctl,{length},0);"), c =>
        {
            for (int i = 0; i < 6; ++i)
            {
                c.Tags.Find("Grid")!.Element(i).SetInteger(10 * i + 10);
            }
        });
        Assert.Equal(expected, At(c, "R").GetReal());
        Assert.False(At(c, "Ctl.ER").GetBool());
    }

    [Fact]
    public void SrtSortsOneColumnAndSizeGivesEachDimension()
    {
        var c = Run(Make("SRT(Grid[0,1],0,Ctl,2,0);", "SIZE(Grid,1,N);", "SIZE(Grid[0,0],0,I);"), c =>
        {
            At(c, "Grid[0,1]").SetInteger(9);
            At(c, "Grid[1,1]").SetInteger(4);
            At(c, "Grid[0,2]").SetInteger(-1);
        });
        Assert.Equal((4, 9, -1), (Int(c, "Grid[0,1]"), Int(c, "Grid[1,1]"), Int(c, "Grid[0,2]")));
        Assert.Equal((3, 2), (Int(c, "N"), Int(c, "I")));
    }

    [Fact]
    public void AnAliasOfAnArrayMayBeIndexed()
    {
        var c = Make("MOVE(Second[2],N);", "MOVE(Table[1,0],I);");
        c.Tags.AddAlias("Second", "Row");
        c.Tags.AddAlias("Table", "Grid");
        Run(c, c =>
        {
            At(c, "Row[2]").SetInteger(5);
            At(c, "Grid[1,0]").SetInteger(6);
        });
        Assert.Equal((5, 6), (Int(c, "N"), Int(c, "I")));
    }

    // User-defined types ------------------------------------------------------------------------------------------

    private static Controller WithTypes(params string[] rungs)
    {
        var c = Make(rungs);
        c.UserTypes.Add(c.UserTypes.Parse("Tank", "Full : BOOL\nLow : BOOL // alarm\nLevels : REAL[3]\nFill : TIMER"));
        c.UserTypes.Add(c.UserTypes.Parse("Code", "STRING[5]"));
        c.UserTypes.Add(c.UserTypes.Parse("Plant", "Tanks : Tank[2]\nName : Code\nBits : BOOL[32]\nTotal : DINT"));
        c.Tags.Add(new Tag("P", c.UserTypes.Find("Plant")!));
        c.Tags.Add(new Tag("Spare", c.UserTypes.Find("Tank")!, 2));
        return c;
    }

    [Fact]
    public void InstructionsWorkOnMembersOfUserTypes()
    {
        var c = Run(WithTypes("OTE(P.Tanks[1].Full)MOVE(2.5,P.Tanks[1].Levels[2])TON(P.Tanks[0].Fill,100,0);", "OTE(P.Bits[31]);",
            "SIZE(P.Tanks[0].Levels,0,N)SIZE(P.Name.DATA[0],0,I);", "COP(P.Tanks[1],Spare[0],1);", "FAL(Ctl,5,0,ALL,P.Tanks[0].Levels[Ctl.POS],1);"));
        Assert.True(At(c, "Spare[0].Full").GetBool());
        Assert.False(At(c, "Spare[0].Low").GetBool());
        Assert.Equal(2.5f, At(c, "Spare[0].Levels[2]").GetReal());
        Assert.Equal(100, Int(c, "P.Tanks[0].Fill.PRE"));
        Assert.True(At(c, "P.Bits[31]").GetBool());
        Assert.Equal((3, 5), (Int(c, "N"), Int(c, "I")));
        // The FAL runs past the member array's end: the index is out of range, not the next member overwritten.
        Assert.Equal((4, 20), (c.MajorFault!.Type, c.MajorFault.Code));
    }

    [Fact]
    public void AnArrayInstructionStopsAtTheEndOfAMemberArray()
    {
        var c = Run(WithTypes("FLL(7.0,P.Tanks[0].Levels[1],10);"));
        Assert.Equal(7f, At(c, "P.Tanks[0].Levels[2]").GetReal());
        Assert.Equal(0, Int(c, "P.Tanks[0].Fill.PRE"));
        Assert.Null(c.MajorFault);
    }

    [Fact]
    public void AStringTypeHoldsItsOwnNumberOfCharacters()
    {
        var c = WithTypes("CONCAT(A,A,P.Name);", "EQ(P.Name,A)ADD(After,1,After);");
        c.Tags.Add(new Tag("A", StructType.String));
        Run(c, c => At(c, "A").SetText("abc"));
        Assert.Equal("abcab", At(c, "P.Name").GetText());
        Assert.Equal(51, c.MinorFaults[^1].Code);
        Assert.Equal(0, Int(c, "After"));
    }

    [Fact]
    public void ChangingATypeKeepsTheValuesOfMembersThatStay()
    {
        var c = WithTypes();
        At(c, "P.Tanks[1].Levels[2]").SetReal(4.5f);
        At(c, "P.Tanks[1].Low").SetBool(true);
        At(c, "P.Total").SetInteger(12);
        At(c, "P.Name").SetText("east");
        At(c, "Spare[1].Fill.PRE").SetInteger(300);
        TagEdit.SetUserType(c, c.UserTypes.Parse("Tank", "Low : BOOL\nId : DINT\nLevels : REAL[4]\nFill : TIMER"));
        Assert.Equal(4.5f, At(c, "P.Tanks[1].Levels[2]").GetReal());
        Assert.True(At(c, "P.Tanks[1].Low").GetBool());
        Assert.Equal((12, 300), (Int(c, "P.Total"), Int(c, "Spare[1].Fill.PRE")));
        Assert.Equal("east", At(c, "P.Name").GetText());
        Assert.Throws<OperandException>(() => At(c, "P.Tanks[1].Full"));
        Assert.Equal(["Tank", "Code", "Plant"], c.UserTypes.All.Select(t => t.Name));
        Assert.Throws<ArgumentException>(() => TagEdit.SetUserType(c, c.UserTypes.Parse("Tank", "Owner : Plant")));
        Assert.Equal(["data type Plant", "tag P", "tag Spare"], TagEdit.UsersOf(c, (StructType)c.UserTypes.Find("Tank")!));
        Assert.Empty(L5xFile.Load(L5xFile.Save(c), out var warnings).Verify());
        Assert.Empty(warnings);
    }

    [Fact]
    public void ATypeMayBeChangedToUseOneMadeAfterIt()
    {
        var c = WithTypes();
        c.UserTypes.Add(c.UserTypes.Parse("Later", "X : DINT"));
        TagEdit.SetUserType(c, c.UserTypes.Parse("Tank", "Full : BOOL\nExtra : Later"));
        Assert.Equal(["Later", "Tank", "Code", "Plant"], c.UserTypes.All.Select(t => t.Name));
        Assert.Equal(0, Int(c, "P.Tanks[1].Extra.X"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("A DINT")]
    [InlineData("A : NOTHING")]
    [InlineData("A : DINT\nA : REAL")]
    [InlineData("A : BOOL[10]")]
    [InlineData("A : DINT[0]")]
    public void AWrongTypeIsRefused(string text) => Assert.ThrowsAny<FormatException>(() => new UserTypes().Parse("T", text));

    [Fact]
    public void ATypesTextReadsBackTheSame()
    {
        var c = WithTypes();
        foreach (var type in c.UserTypes.All)
        {
            var again = c.UserTypes.Parse(type.Name, UserTypes.Format(type));
            Assert.Equal((type.Size, type.StringSize), (again.Size, again.StringSize));
            Assert.Equal(type.Members, again.Members);
        }
    }

    // Tasks -------------------------------------------------------------------------------------------------------

    private static (ControllerTask Task, Core.Program Program) AddPeriodic(Controller c, string name, long period, params string[] rungs)
    {
        var task = new ControllerTask(name, TaskKind.Periodic) { PeriodMicroseconds = period };
        var program = new Core.Program(name + "Program") { Task = task };
        program.Routines.Add(Routine("MainRoutine", rungs));
        c.Tasks.Add(task);
        c.Programs.Add(program);
        return (task, program);
    }

    [Fact]
    public void APeriodicTaskRunsItsProgramsOnceEachPeriodWithItsOwnFirstScan()
    {
        var c = Make("ADD(N,1,N);");
        var (task, _) = AddPeriodic(c, "Fast", 10_000, "ADD(I,1,I)XIC(S:FS)ADD(J,1,J);");
        Assert.Empty(c.GoToRun());
        c.Advance(100_500);
        Assert.Equal((10, 1), (Int(c, "I"), Int(c, "J")));
        Assert.Equal(10, task.ScanCount);
        Assert.InRange(Int(c, "N"), 100, 102);
        task.Inhibited = true;
        c.Advance(50_000);
        Assert.Equal(10, Int(c, "I"));
    }

    [Fact]
    public void ThePeriodicTaskWithTheLowerPriorityNumberRunsFirst()
    {
        var c = Make("NOP();");
        AddPeriodic(c, "Slow", 10_000, "MUL(N,10,N)ADD(N,1,N);").Task.Priority = 9;
        AddPeriodic(c, "Urgent", 10_000, "MUL(N,10,N)ADD(N,2,N);").Task.Priority = 2;
        Assert.Empty(c.GoToRun());
        c.Advance(10_000);
        Assert.Equal(21, Int(c, "N"));
    }

    [Fact]
    public void SsvChangesATasksPeriodAndGsvReadsIt()
    {
        var c = Make("SSV(Task,Fast,Rate,N)GSV(Task,Fast,Rate,I);");
        var (task, _) = AddPeriodic(c, "Fast", 10_000, "GSV(Task,THIS,Name,Me);");
        c.Tags.Add(new Tag("Me", StructType.String));
        At(c, "N").SetInteger(5_000);
        Assert.Empty(c.GoToRun());
        c.Advance(20_000);
        Assert.Equal((5_000, 5_000), (task.PeriodMicroseconds, Int(c, "I")));
        Assert.Equal("Fast", At(c, "Me").GetText());
    }

    // Fault routines ----------------------------------------------------------------------------------------------

    private static readonly string[] ClearIndexFaults =
    [
        "GSV(Program,THIS,MajorFaultRecord,Fault.TimeLow)ADD(Handled,1,Handled);",
        "EQ(Fault.Type,4)EQ(Fault.Code,20)CLR(Fault.Type)CLR(Fault.Code)SSV(Program,THIS,MajorFaultRecord,Fault.TimeLow);",
    ];

    private static Controller WithFaultRoutine(params string[] rungs)
    {
        var c = Make(rungs);
        c.UserTypes.Add(c.UserTypes.Parse("FaultRecord", "TimeLow : DINT\nTimeHigh : DINT\nType : INT\nCode : INT\nInfo : DINT[8]"));
        c.Tags.Add(new Tag("Fault", c.UserTypes.Find("FaultRecord")!));
        c.Programs[0].Routines.Add(Routine("OnFault", ClearIndexFaults));
        return c;
    }

    [Fact]
    public void AFaultRoutineThatClearsTheFaultLetsTheScanGoOnAfterTheInstruction()
    {
        var c = WithFaultRoutine("MOVE(Row[I],N)ADD(After,1,After);", "ADD(J,1,J);");
        c.Programs[0].FaultRoutineName = "OnFault";
        Run(c, c =>
        {
            At(c, "I").SetInteger(9);
            At(c, "N").SetInteger(77);
        });
        Assert.Null(c.MajorFault);
        Assert.Equal(ControllerMode.Run, c.Mode);
        Assert.Equal((77, 1, 1, 1), (Int(c, "N"), Int(c, "After"), Int(c, "J"), Int(c, "Handled")));
    }

    [Fact]
    public void AFaultItDoesNotClearGoesToTheControllerFaultHandlerAndThenStopsTheController()
    {
        var c = WithFaultRoutine("DIV(1,2,N)MOVE(Row[I],N);");
        c.Programs[0].Routines.Add(Routine("Quiet", "ADD(J,1,J);"));
        c.Programs[0].FaultRoutineName = "Quiet";
        var handler = new Core.Program("Handler") { Scheduled = false };
        handler.Routines.Add(Routine("MainRoutine", "ADD(After,1,After);"));
        c.Programs.Add(handler);
        c.FaultHandlerName = "Handler";
        Run(c, c => At(c, "I").SetInteger(9));
        Assert.Equal((4, 20), (c.MajorFault!.Type, c.MajorFault.Code));
        Assert.Equal((1, 1), (Int(c, "J"), Int(c, "After")));

        c.ClearFaults();
        handler.Routines[0].Rungs.AddRange(ClearIndexFaults.Select(text => Rung.Parse(text)));
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Null(c.MajorFault);
    }

    [Fact]
    public void AFaultInASubroutineResumesInTheSubroutine()
    {
        var c = WithFaultRoutine("JSR(Work,0)ADD(J,1,J);");
        c.Programs[0].Routines.Add(Routine("Work", "MOVE(Row[I],N);", "ADD(After,1,After);"));
        c.Programs[0].FaultRoutineName = "OnFault";
        Run(c, c => At(c, "I").SetInteger(-1));
        Assert.Null(c.MajorFault);
        Assert.Equal((1, 1, 1), (Int(c, "After"), Int(c, "J"), Int(c, "Handled")));
    }

    [Theory]
    [InlineData("JSR(OnFault,1,995);", 995)]
    [InlineData("JSR(OnFault,0);", 990)]
    public void AJsrToTheFaultRoutineIsAUserDefinedMajorFault(string rung, int code)
    {
        var c = WithFaultRoutine(rung);
        c.Programs[0].FaultRoutineName = "OnFault";
        Run(c);
        Assert.Equal((4, code), (c.MajorFault!.Type, c.MajorFault.Code));
        Assert.Equal((code, 1), (Int(c, "Fault.Code"), Int(c, "Handled")));
    }

    [Fact]
    public void ArrayFaultsDuringPrescanAreIgnored()
    {
        var c = Make("XIC(Go)OTE(Flags[I]);");
        At(c, "I").SetInteger(99);
        Assert.Empty(c.GoToRun());
        Assert.Equal(ControllerMode.Run, c.Mode);
    }

    [Fact]
    public void APowerUpHandlerMustClearTheFaultForTheControllerToRunAgain()
    {
        var c = WithFaultRoutine("NOP();");
        var handler = new Core.Program("PowerUp") { Scheduled = false };
        handler.Routines.Add(Routine("MainRoutine"));
        c.Programs.Add(handler);
        c.PowerUpHandlerName = "PowerUp";
        Run(c);
        c.PowerOff();
        c.PowerOn();
        Assert.Equal((1, 1), (c.MajorFault!.Type, c.MajorFault.Code));

        c.ClearFaults();
        handler.Routines[0].Rungs.Add(Rung.Parse("GSV(Program,THIS,MajorFaultRecord,Fault.TimeLow)CLR(Fault.Type)CLR(Fault.Code)SSV(Program,THIS,MajorFaultRecord,Fault.TimeLow);"));
        Assert.Empty(c.GoToRun());
        c.PowerOff();
        c.PowerOn();
        Assert.Equal(ControllerMode.Run, c.Mode);
    }

    [Fact]
    public void FaultRoutinesAndHandlersRoundTripThroughL5x()
    {
        var c = WithFaultRoutine("NOP();");
        c.Programs[0].FaultRoutineName = "OnFault";
        c.Programs.Add(new Core.Program("Handler") { Scheduled = false, Routines = { Routine("MainRoutine", "NOP();") } });
        c.FaultHandlerName = "Handler";
        var again = L5xFile.Load(L5xFile.Save(c), out var warnings);
        Assert.Empty(warnings);
        Assert.Equal("OnFault", again.Programs[0].FaultRoutine!.Name);
        Assert.Equal("Handler", again.FaultHandlerName);
        Assert.Null(again.PowerUpHandlerName);
        Assert.False(again.Programs[1].Scheduled);
    }

    [Fact]
    public void TheMinorFaultFlagClearsAtTheNextScan()
    {
        var c = Run(Make("XIO(Go)ADD(2147483647,1,N);"));
        Assert.True(c.Status.MinorFault);
        At(c, "Go").SetBool(true);
        c.Scan();
        Assert.False(c.Status.MinorFault);
    }

    // IOT ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void IotSendsTheOutputTagWithoutWaitingForTheRpi()
    {
        var c = Make("OTE(Local:1:O.Data.3);", "XIC(Go)IOT(Local:1:O);");
        var module = c.Modules.OfType<DiscreteModule>().First();
        Assert.Empty(c.GoToRun());
        c.Advance(0);
        c.Scan();
        Assert.False(module.FieldOutputs[3]);
        At(c, "Go").SetBool(true);
        c.Scan();
        Assert.True(module.FieldOutputs[3]);
    }
}
