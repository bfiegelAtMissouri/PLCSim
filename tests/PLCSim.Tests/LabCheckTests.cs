// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;

namespace PLCSim.Tests;

/// <summary>
/// The lab check program (tools/LabChecks) gives the values its README lists: those a lab 1769-L16ER-BB1B gave, and
/// PLCSim's own answers for the checks of the next visit.
/// When a check is added or a controller answers differently, change PLCSim, this test, the README, and GAPS.md
/// together.
/// </summary>
public class LabCheckTests
{
    private static string ReadCheck(string file)
    {
        string folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "PLCSim.sln")))
        {
            folder = Path.GetDirectoryName(folder) ?? throw new DirectoryNotFoundException("PLCSim.sln was not found.");
        }
        return File.ReadAllText(Path.Combine(folder, "tools", "LabChecks", file));
    }

    private static Controller RunLabChecks()
    {
        var controller = L5xFile.Load(ReadCheck("PLCSim-lab-checks.L5X"));
        Assert.Empty(controller.GoToRun());
        for (int i = 0; i < 5; ++i)
        {
            controller.Advance(1000);
        }
        return controller;
    }

    private static double Value(Controller controller, string operand)
    {
        var place = Operand.Parse(operand).Resolve(null, controller.Tags);
        return place.IsReal ? place.GetReal() : place.GetInteger();
    }

    [Fact]
    public void TheLabCheckProgramGivesTheValuesALabControllerGave()
    {
        var controller = RunLabChecks();
        (string Operand, double Expected)[] expected =
        [
            ("T01_Cpt7Div2", 3), ("T01_CmpIsThree", 1),
            ("T02_AddDint", 0), ("T02_AddCarry", 1),
            ("T03_SubDint", -7), ("T03_SubBorrow", 1),
            ("T04_AddSint", -56), ("T04_Overflow", 1), ("T04_Carry", 0),
            ("T05_BcdSint", 0x50), ("T05_BcdOverflow", 1),
            ("T06_OrSint", -1), ("T06_OrOverflow", 0), ("T06_OrNegative", 1),
            ("T07_PidOut", 10), ("T07_PidCV", 10),
            ("T10_AfterJump", 0), ("T10_Skipped", 0),
            ("T11_Count.ACC", 0),
            ("T12_Round2p5", 2), ("T12_Round3p5", 4), ("T12_RoundNeg2p5", -2),
            ("T13_MulReal", 1.0e10), ("T14_CptDivZero", 5), ("T15_ExptNeg", 0),
            ("T16_Ln0", double.NegativeInfinity), ("T17_SinBig", double.PositiveInfinity),
        ];
        foreach (var (operand, value) in expected)
        {
            Assert.True(value == Value(controller, operand), $"{operand} is {Value(controller, operand)}, not {value}");
        }
    }

    /// <summary>The checks for the next visit are not measured yet; these are PLCSim's answers, as VISIT.md lists
    /// them.</summary>
    [Fact]
    public void TheVisitChecksGiveTheAnswersTheGuideListsForPLCSim()
    {
        var controller = L5xFile.Load(ReadCheck("PLCSim-visit-checks.L5X"));
        var routine = L5xFile.Load(ReadCheck("PLCSim-T22-routine.L5X")).Programs[0].Routines[0];
        controller.Programs[0].Routines.Add(routine);
        Assert.Empty(controller.GoToRun());
        controller.Advance(5_000);
        Assert.Null(controller.MajorFault);
        (string Operand, double Expected)[] expected =
        [
            ("T21_AfterTnd", 1), ("T22_AfterRet", 1), ("T23_Ctl.POS", 4), ("T23_Dest[4]", 4), ("T24_AddReal", int.MinValue), ("T26_Average", 20),
            ("T27_LnNegative", double.NaN), ("T27_SinNegative", double.PositiveInfinity), ("T28_Starts", 1),
        ];
        Assert.All(expected, e => Assert.Equal(e.Expected, Value(controller, e.Operand)));
        Assert.Equal("1E+10", Operand.Parse("T25_Big").Resolve(null, controller.Tags).GetText());
        Assert.Equal("9.99999975E-06", Operand.Parse("T25_Small").Resolve(null, controller.Tags).GetText());
        controller.PowerOff();
        controller.PowerOn();
        controller.Advance(5_000);
        Assert.Equal(2, Value(controller, "T28_Starts"));
        // Infinity and values that are not numbers are kept in a saved project.
        var again = L5xFile.Load(L5xFile.Save(controller));
        Assert.Equal(double.PositiveInfinity, Value(again, "T27_SinNegative"));
        Assert.Equal(double.NaN, Value(again, "T27_LnNegative"));
    }

    [Theory]
    [InlineData("PLCSim-layout-1.L5X", "LayMixed.InDint", 1202)]
    [InlineData("PLCSim-layout-2.L5X", "LayNest.Preset", 7101)]
    public void TheLayoutFilesOpenWithTheirKnownValues(string file, string operand, double expected)
    {
        var controller = L5xFile.Load(ReadCheck(file));
        Assert.Empty(controller.Verify());
        Assert.Equal(expected, Value(controller, operand));
    }
}
