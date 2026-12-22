// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;
using PLCSim.Core.Micro800;
using Xunit;

namespace PLCSim.Tests;

/// <summary>The rung text of Connected Components Workbench (9328-QR001).</summary>
public sealed class MicroRungTextTests
{
    private static string Own(string text) => Assert.Single(MicroRungText.Parse(text)).Text;

    [Theory]
    [InlineData("XIC A OTE B", "XIC(A)OTE(B);")]
    [InlineData("BST XIC _IO_EM_DI_00 TON TON_1 NXB XIC _IO_EM_DO_06 BND XIO _IO_EM_DI_01 OTE _IO_EM_DO_06",
        "[XIC(_IO_EM_DI_00)TON(TON_1,?),XIC(_IO_EM_DO_06)]XIO(_IO_EM_DI_01)OTE(_IO_EM_DO_06);")]
    [InlineData("XIC A TON T T#3s ? OTE B", "XIC(A)TON(T,T#3s)OTE(B);")]
    [InlineData("XIC A TON T T#3s Elapsed OTE B", "XIC(A)TON(T,T#3s,Elapsed)OTE(B);")]
    [InlineData("SOR XIC A TON T 1000 0 EOR", "XIC(A)TON(T,T#1s);")]
    [InlineData("BST BST XIC A NXB BND XIC C NXB XIC D BND OTE E", "[[XIC(A),]XIC(C),XIC(D)]OTE(E);")]
    [InlineData("GRT Speed 100 OTE Fast", "GT(Speed,100)OTE(Fast);")]
    public void RungsAreRead(string text, string own) => Assert.Equal(own, Own(text));

    [Theory]
    [InlineData("[XIC(A),XIC(B)]XIO(C)TON(T,T#3s)OTE(D);", "BST XIC A NXB XIC B BND XIO C TON T T#3s ? OTE D")]
    [InlineData("XIC(A)MOVE(B,C);", "XIC A MOV B C")]
    [InlineData("XIC(A)CTUD(C,Down,FALSE,Load,5,?,Count);", "XIC A CTUD C Down FALSE Load 5 ? Count")]
    public void RungsAreWritten(string own, string text) => Assert.Equal(text, MicroRungText.Format(Rung.Parse(own).Elements));

    [Fact]
    public void TheExampleGoesOutAndComesBack()
    {
        var rungs = MicroProjects.CreateExample("X").Programs[0].Routines[0].Rungs;
        string text = MicroRungText.Format(rungs);
        Assert.Equal(rungs.Select(rung => rung.Text), MicroRungText.Parse(text).Select(rung => rung.Text));
    }

    [Theory]
    [InlineData("BST XIC A NXB XIC B", "BND")]
    [InlineData("XIC A BND", "BST")]
    [InlineData("XIC A JSR Sub", "JSR")]
    public void ProblemsAreExplained(string text, string expected) =>
        Assert.Contains(expected, Assert.Throws<FormatException>(() => MicroRungText.Parse(text)).Message, StringComparison.Ordinal);

    [Fact]
    public void MissingVariablesAreMadeWithTheTypeTheirUseNeeds()
    {
        var c = MicroProjects.Create("X");
        var program = c.Programs[0];
        var rungs = MicroRungText.Parse("XIC Go TON Wait T#2s Elapsed OTE Done\nADD Speed 2.5 Next\nXIC _IO_EM_DI_00 CTU Parts Clear 5 ? OTE Full\nGRT Level 100 OTE High");
        var made = MicroRungText.AddMissing(c, program, rungs).ToDictionary(tag => tag.Name, tag => tag.Type.Name);
        Assert.Equal(("BOOL", "TON", "TIME", "REAL", "REAL", "CTU", "BOOL", "DINT"),
            (made["Go"], made["Wait"], made["Elapsed"], made["Speed"], made["Next"], made["Parts"], made["Clear"], made["Level"]));
        Assert.False(made.ContainsKey("_IO_EM_DI_00"));
        program.Routines[0].Rungs.Clear();
        program.Routines[0].Rungs.AddRange(rungs);
        Assert.Empty(c.Verify());
        Assert.Empty(MicroRungText.AddMissing(c, program, rungs));
    }

    [Fact]
    public void ABlocksOtherOutputsGoToTheirVariables()
    {
        var c = MicroProjects.Create("X");
        var program = c.Programs[0];
        program.Routines[0].Rungs.Clear();
        program.Routines[0].Rungs.AddRange(MicroRungText.Parse("XIC Go TON Wait T#1s Elapsed\nXIC Go CTUD C FALSE FALSE FALSE 5 ? Count"));
        MicroRungText.AddMissing(c, program, program.Routines[0].Rungs);
        Assert.Empty(c.GoToRun());
        c.Tags.Find("Go")!.Ref.SetBool(true);
        c.Advance(500_000);
        Assert.InRange(c.Tags.Find("Elapsed")!.Ref.GetInteger(), 490, 500);
        Assert.Equal(1, c.Tags.Find("Count")!.Ref.GetInteger());
    }

    [Theory]
    [InlineData("XIC(A)OTE(B)OTE(C);", true)]
    [InlineData("XIC(A)[OTE(B),OTE(C)];", false)]
    [InlineData("[XIC(A)OTE(B),XIC(C)]OTE(C);", true)]
    public void ACoilEndsItsWire(string rung, bool wrong)
    {
        var c = MicroProjects.Create("X");
        var parsed = Rung.Parse(rung);
        MicroRungText.AddMissing(c, c.Programs[0], [parsed]);
        Assert.Equal(wrong ? 1 : 0, c.VerifyRung(c.Programs[0], parsed).Count);
    }
}
