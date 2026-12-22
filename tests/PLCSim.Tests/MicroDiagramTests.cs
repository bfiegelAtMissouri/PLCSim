// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;
using PLCSim.Core.Micro800;
using Xunit;

namespace PLCSim.Tests;

/// <summary>Function block diagrams of a Micro820.</summary>
public sealed class MicroDiagramTests
{
    private static (Controller Controller, MicroDiagram Diagram) Make(string variables)
    {
        var c = MicroProjects.Create("Test");
        c.Programs.Clear();
        var program = MicroProjects.AddProgram(c, "Main", RoutineLanguage.FunctionBlockDiagram);
        foreach (string[] v in variables.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => v.Trim().Split(' ')))
        {
            c.Tags.Add(new Tag(v[0], c.UserTypes.Find(v[1])!));
        }
        return (c, program.Routines[0].Diagram);
    }

    private static DiagramNode Node(MicroDiagram d, string kind, double y, string text = "?", double x = 0)
    {
        var node = d.Add(kind, x, y);
        node.Text = text;
        return node;
    }

    private static string Text(Controller c)
    {
        Assert.Empty(c.Verify());
        return c.Programs[0].Routines[0].Text;
    }

    [Fact]
    public void AnExpressionIsWrittenWithItsOperators()
    {
        var (c, d) = Make("A BOOL, B BOOL, Speed REAL, Out REAL, High BOOL");
        var or = Node(d, "OR", 10);
        or.InputCount = 3;
        d.Connect(Node(d, "Input", 0, "A").Id, "", or.Id, "i1");
        d.Connect(Node(d, "Input", 5, "B").Id, "", or.Id, "i2", negated: true);
        var greater = Node(d, "GT", 20);
        d.Connect(Node(d, "Input", 15, "Speed").Id, "", greater.Id, "i1");
        d.Connect(Node(d, "Input", 20, "50.0").Id, "", greater.Id, "i2");
        d.Connect(greater.Id, "o1", or.Id, "i3");
        d.Connect(or.Id, "o1", Node(d, "Output", 10, "High").Id, "");
        Assert.Equal("High := A OR (NOT B) OR (Speed > 50.0);", Text(c));
        Assert.Equal("Speed > 50.0", d.Expression(greater, "o1", c));
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.True(c.Tags.Find("High")!.Ref.GetBool());
    }

    [Fact]
    public void AStatementComesAfterTheOnesItUses()
    {
        var (c, d) = Make("Go BOOL, T TON, C CTU, Done BOOL, Clear BOOL");
        // The counter stands above the timer it counts.
        var counter = Node(d, "CTU", 0, "C");
        var timer = Node(d, "TON", 100, "T");
        d.Connect(timer.Id, "Q", counter.Id, "CU");
        d.Connect(Node(d, "Input", 0, "Clear").Id, "", counter.Id, "RESET");
        d.Connect(Node(d, "Input", 0, "3").Id, "", counter.Id, "PV");
        d.Connect(Node(d, "Input", 100, "Go").Id, "", timer.Id, "IN");
        d.Connect(Node(d, "Input", 100, "T#50ms").Id, "", timer.Id, "PT");
        d.Connect(counter.Id, "Q", Node(d, "Output", 0, "Done").Id, "");
        Assert.Equal("T(Go, T#50ms);\nC(T.Q, Clear, 3);\nDone := C.Q;", Text(c));
        Assert.True(timer.Order < counter.Order);
        Assert.Empty(c.GoToRun());
        c.Tags.Find("Go")!.Ref.SetBool(true);
        c.Advance(100_000);
        Assert.Equal(1, Operand.Parse("C.CV").Resolve(null, c.Tags).GetInteger());
    }

    [Fact]
    public void ALoopRunsThroughAFunctionBlockButNotThroughFunctionsAlone()
    {
        var (c, d) = Make("Set BOOL, L RS, X DINT");
        var latch = Node(d, "RS", 0, "L");
        var or = Node(d, "OR", 0);
        d.Connect(Node(d, "Input", 0, "Set").Id, "", or.Id, "i1");
        d.Connect(latch.Id, "Q1", or.Id, "i2");
        d.Connect(or.Id, "o1", latch.Id, "SET");
        Assert.Equal("L(Set OR L.Q1, L.RESET1);", Text(c)); // an input with no wire keeps its value
        var add = Node(d, "ADD", 50);
        d.Connect(add.Id, "o1", add.Id, "i1");
        d.Connect(Node(d, "Input", 50, "1").Id, "", add.Id, "i2");
        d.Connect(add.Id, "o1", Node(d, "Output", 50, "X").Id, "");
        Assert.Contains(c.Verify(), error => error.Contains("loop", StringComparison.Ordinal));
    }

    [Fact]
    public void MistakesNameTheirNode()
    {
        var (c, d) = Make("X DINT, R REAL");
        var output = Node(d, "Output", 0, "X");
        Assert.Contains("Nothing is connected", c.VerifyText(c.Programs[0], c.Programs[0].Routines[0]).Single().Message, StringComparison.Ordinal);
        d.Connect(Node(d, "Input", 0, "R").Id, "", output.Id, "");
        var error = c.VerifyText(c.Programs[0], c.Programs[0].Routines[0]).Single();
        Assert.Equal(output.Order, error.Line);
        Assert.Contains("ANY_TO_DINT", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NewVariablesGetTheTypeOfTheirPin()
    {
        var (c, d) = Make("Speed REAL");
        var timer = Node(d, "TON", 0);
        var time = Node(d, "Input", 0);
        d.Connect(time.Id, "", timer.Id, "PT");
        var add = Node(d, "ADD", 0);
        var other = Node(d, "Input", 0);
        d.Connect(Node(d, "Input", 0, "Speed").Id, "", add.Id, "i1");
        d.Connect(other.Id, "", add.Id, "i2");
        var program = c.Programs[0];
        Assert.Equal(("TON", "TIME", "REAL"), (d.TypeFor(timer, c, program)!.Name, d.TypeFor(time, c, program)!.Name, d.TypeFor(other, c, program)!.Name));
    }

    [Fact]
    public void ADiagramIsSavedAndUserBlocksHaveTheirPins()
    {
        var (c, d) = Make("Out REAL");
        MicroBlockDefinition.Set(c, new MicroBlockDefinition("Twice", true, MicroBlockDefinition.ParseMembers("Input X : REAL\nOutput Twice : REAL", c.UserTypes),
            MicroProjects.NewRoutine(RoutineLanguage.FunctionBlockDiagram)));
        var body = c.UserTypes.FindBlock("Twice")!.Routine.Diagram;
        var add = Node(body, "ADD", 0);
        var x = Node(body, "Input", 0, "X");
        body.Connect(x.Id, "", add.Id, "i1");
        body.Connect(x.Id, "", add.Id, "i2");
        body.Connect(add.Id, "o1", Node(body, "Output", 0, "Twice").Id, "");
        var call = Node(d, "Twice", 0);
        d.Connect(Node(d, "Input", 0, "2.5").Id, "", call.Id, "X");
        d.Connect(call.Id, "Twice", Node(d, "Output", 0, "Out").Id, "");
        string saved = L5xFile.Save(c);
        var again = L5xFile.Load(saved, out var notes);
        Assert.Empty(notes);
        Assert.Equal(saved, L5xFile.Save(again));
        Assert.Empty(again.GoToRun());
        again.Scan();
        Assert.Equal(5, again.Tags.Find("Out")!.Ref.GetReal());
        Assert.Null(d.Expression(call, "Twice", c)); // showing a value must not call a user's function
    }
}
