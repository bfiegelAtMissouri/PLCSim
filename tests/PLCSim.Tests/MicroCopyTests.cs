// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;
using PLCSim.Core.Micro800;
using Xunit;

namespace PLCSim.Tests;

/// <summary>COP of a Micro820 (2080-RM001, COP).</summary>
public sealed class MicroCopyTests
{
    /// <summary>Variables are "Name TYPE", or "Name TYPE 4" for an array.</summary>
    private static Controller Make(string variables, string rung)
    {
        var c = MicroProjects.Create("Test");
        foreach (string[] v in $"Go BOOL, C COP, {variables}".Split(',').Select(v => v.Trim().Split(' ')))
        {
            c.Tags.Add(new Tag(v[0], c.UserTypes.Find(v[1])!, v.Length > 2 ? [int.Parse(v[2], CultureInfo.InvariantCulture)] : []));
        }
        c.Programs[0].Routines[0].Rungs.Clear();
        c.Programs[0].Routines[0].Rungs.Add(Rung.Parse(rung));
        return c;
    }

    private static DataRef At(Controller c, string name) => Operand.Parse(name).Resolve(c.Programs[0].Tags, c.Tags);

    private static long Value(Controller c, string name) => At(c, name).GetInteger();

    /// <summary>Runs one copy after setting some variables, and gives its Sts.</summary>
    private static long Copy(Controller c, params (string Name, object Value)[] values)
    {
        Assert.Empty(c.GoToRun());
        foreach (var (name, value) in values)
        {
            switch (value)
            {
                case string text:
                    At(c, name).SetText(text);
                    break;
                case float real:
                    At(c, name).SetReal(real);
                    break;
                default:
                    At(c, name).SetInteger(Convert.ToInt64(value, CultureInfo.InvariantCulture));
                    break;
            }
        }
        At(c, "Go").SetBool(true);
        c.Advance(1000);
        Assert.Null(c.MajorFault);
        return Value(c, "C.Sts");
    }

    [Fact]
    public void BytesAreCopiedWhateverTheTypes()
    {
        var c = Make("R REAL, W UINT 2", "XIC(Go)COP(C,R,0,W,0,2,FALSE);");
        Assert.Equal(1, Copy(c, ("R", 1.5f)));
        Assert.Equal((0x0000, 0x3FC0), (Value(c, "W[0]"), Value(c, "W[1]")));
        c = Make("R REAL, W UINT 2", "XIC(Go)COP(C,W,0,R,0,1,FALSE);");
        Assert.Equal(1, Copy(c, ("W[1]", 0x3FC0)));
        Assert.Equal(1.5f, At(c, "R").GetReal());
    }

    [Fact]
    public void TheRungIsEnableAndGoesOnWithItsState()
    {
        var c = Make("A DINT, B DINT, Q BOOL, S UINT", "XIC(Go)COP(C,A,0,B,0,1,FALSE,S)OTE(Q);");
        Assert.Empty(c.GoToRun());
        At(c, "A").SetInteger(7);
        c.Advance(1000);
        Assert.Equal((0, 0, 0), (Value(c, "B"), Value(c, "S"), Value(c, "Q")));
        At(c, "Go").SetBool(true);
        c.Advance(1000);
        Assert.Equal((7, 1, 1), (Value(c, "B"), Value(c, "S"), Value(c, "Q")));
        At(c, "Go").SetBool(false);
        c.Advance(1000);
        Assert.Equal((7, 0, 0), (Value(c, "B"), Value(c, "S"), Value(c, "Q")));
    }

    [Theory]
    [InlineData(1, 2, 2, 1)]
    [InlineData(0, 0, 4, 1)]
    [InlineData(0, 0, 0, 4)]
    [InlineData(3, 0, 2, 6)]
    [InlineData(0, 3, 2, 7)]
    [InlineData(4, 0, 1, 8)]
    [InlineData(0, 4, 1, 9)]
    public void OffsetsAndLengthMustStayInTheArrays(int from, int to, int length, int status)
    {
        var c = Make("A DINT 4, B DINT 4", $"XIC(Go)COP(C,A,{from},B,{to},{length},FALSE);");
        Assert.Equal(status, Copy(c, ("A[0]", 1), ("A[1]", 2), ("A[2]", 3), ("A[3]", 4)));
        for (int i = 0; i < 4; ++i)
        {
            Assert.Equal(1 == status && i >= to && i < to + length ? from + 1 + i - to : 0, Value(c, $"B[{i}]"));
        }
    }

    [Fact]
    public void ACopyWithinOneArrayReadsWhatWasThereBefore()
    {
        var c = Make("A INT 4", "XIC(Go)P_CONTACT(Go)COP(C,A,0,A,1,3,FALSE);");
        Copy(c, ("A[0]", 1), ("A[1]", 2), ("A[2]", 3), ("A[3]", 4)); // once, when Go turns on
        Assert.Equal((1, 1, 2, 3), (Value(c, "A[0]"), Value(c, "A[1]"), Value(c, "A[2]"), Value(c, "A[3]")));
    }

    [Fact]
    public void AnElementOrAnIndexSaysWhereToStart()
    {
        var c = Make("A INT 4, B INT, I DINT", "XIC(Go)COP(C,A[I],1,B,0,1,FALSE);");
        Assert.Equal(1, Copy(c, ("I", 2), ("A[3]", 9)));
        Assert.Equal(9, Value(c, "B"));
    }

    [Theory]
    [InlineData("USINT 4", "UDINT", 1, 0x01020304)]
    [InlineData("UDINT", "UDINT", 1, 0x04030201)]
    public void SwapReversesTheBytesOfAnElement(string from, string to, int length, long expected)
    {
        var c = Make($"A {from}, B {to}", $"XIC(Go)COP(C,A,0,B,0,{length},TRUE);");
        (string, object)[] values = from.EndsWith('4') ? [("A[0]", 1), ("A[1]", 2), ("A[2]", 3), ("A[3]", 4)] : [("A", 0x01020304)];
        Assert.Equal(1, Copy(c, values));
        Assert.Equal(expected, Value(c, "B"));
    }

    [Fact]
    public void BoolArraysCopyAnElementToAByteAndBack()
    {
        var c = Make("A BOOL 40, B USINT 3", "XIC(Go)COP(C,A,31,B,0,3,FALSE);");
        Assert.Equal(1, Copy(c, ("A[31]", 1), ("A[33]", 1)));
        Assert.Equal((1, 0, 1), (Value(c, "B[0]"), Value(c, "B[1]"), Value(c, "B[2]")));
        c = Make("A BOOL 40, B USINT 3", "XIC(Go)COP(C,B,0,A,38,3,FALSE);");
        Assert.Equal(7, Copy(c)); // elements 38 and 39 only, though the array's DINTs have room
        c = Make("A BOOL 40, B USINT 3", "XIC(Go)COP(C,B,0,A,31,3,FALSE);");
        Assert.Equal(1, Copy(c, ("B[0]", 1), ("B[2]", 200)));
        Assert.Equal((1, 0, 1), (Value(c, "A[31]"), Value(c, "A[32]"), Value(c, "A[33]")));
    }

    [Theory]
    [InlineData("abc", 4, 1, "3,97,98,99,0,0")]
    [InlineData("abc", 6, 2, "3,97,98,99,0,0")]
    [InlineData("abc", 3, 3, "2,97,98,0,0,0")]
    public void AStringGoesToBytesWithItsLengthFirst(string text, int length, int status, string expected)
    {
        var c = Make("T STRING, B USINT 6", $"XIC(Go)COP(C,T,0,B,0,{length},TRUE);");
        Assert.Equal(status, Copy(c, ("T", text)));
        Assert.Equal(expected, string.Join(',', Enumerable.Range(0, 6).Select(i => Value(c, $"B[{i}]"))));
    }

    [Fact]
    public void BytesGoToStringsAndStringsToStrings()
    {
        var c = Make("B USINT 6, T STRING 2", "XIC(Go)COP(C,B,0,T,0,2,FALSE);");
        Assert.Equal(1, Copy(c, ("B[0]", 2), ("B[1]", 72), ("B[2]", 105), ("B[3]", 1), ("B[4]", 33)));
        Assert.Equal(("Hi", "!"), (At(c, "T[0]").GetText(), At(c, "T[1]").GetText()));
        Assert.Equal(6, Copy(c, ("B[3]", 9))); // the second string would end past the array
        c = Make("T STRING, U STRING", "XIC(Go)COP(C,T,0,U,0,1,FALSE);");
        Assert.Equal(1, Copy(c, ("T", "Ready")));
        Assert.Equal("Ready", At(c, "U").GetText());
        c = Make("T STRING, D DINT", "XIC(Go)COP(C,T,0,D,0,1,FALSE);");
        Assert.Equal(5, Copy(c, ("T", "Ready")));
    }

    [Theory]
    [InlineData("A DINT, T TON", "COP(C,T,0,A,0,1,FALSE);", "single value")]
    [InlineData("A DINT", "COP(C,A,0,_IO_EM_DI_00,0,1,FALSE);", "cannot write")]
    [InlineData("A DINT, B USINT", "COP(C,A.3,0,B,0,1,FALSE);", "not one bit")]
    [InlineData("A DINT, B DINT", "COP(C,A,B,B,0,1,FALSE);", "needs a UINT")]
    [InlineData("A DINT", "COP(C,5,0,A,0,1,FALSE);", "not a number")]
    [InlineData("A DINT", "COP(C,A,0,A[9],0,1,FALSE);", "A")]
    public void TheVerifierExplainsWhatCannotBeCopied(string variables, string rung, string expected) =>
        Assert.Contains(expected, string.Join("|", Make(variables, rung).Verify()));

    [Fact]
    public void StructuredTextAndADiagramNameWholeArrays()
    {
        var c = Make("R REAL, W UINT 2, S UINT, Used COP", "XIC(Go)OTE(Go);");
        var program = new Program("Text") { MainRoutineName = "Text" };
        program.Routines.Add(new Routine("Text", RoutineLanguage.StructuredText) { Text = "C(Go, R, 0, W, 0, 2, FALSE); S := C.Sts;" });
        c.Programs.Add(program);
        Assert.Equal(1, Copy(c, ("R", 1.5f)));
        Assert.Equal((0x3FC0, 1), (Value(c, "W[1]"), Value(c, "S")));
        program.Routines[0].Text = "C(Go, 1.5, 0, W, 0, 2, FALSE);";
        Assert.Contains("needs a variable or an array", string.Join("|", c.Verify()));
        program.Routines[0].Text = "C(Go, R, 0, W, 0, 2);";
        Assert.Contains("takes 7 inputs", string.Join("|", c.Verify()));

        c = Make("R REAL, W UINT 2", "XIC(Go)OTE(Go);");
        var d = MicroProjects.AddProgram(c, "Drawn", RoutineLanguage.FunctionBlockDiagram).Routines[0].Diagram;
        var copy = d.Add("COP", 100, 0);
        copy.Text = "C";
        foreach (var (pin, text) in new[] { ("Enable", "Go"), ("SrcOffset", "0"), ("Dest", "W"), ("DestOffset", "0"), ("Length", "2"), ("Swap", "FALSE") })
        {
            var input = d.Add("Input", 0, 0);
            input.Text = text;
            d.Connect(input.Id, "", copy.Id, pin);
        }
        Assert.Contains("Src of a COP has no wire", string.Join("|", c.Verify()));
        var source = d.Add("Input", 0, 0);
        source.Text = "R";
        d.Connect(source.Id, "", copy.Id, "Src");
        Assert.Equal(1, Copy(c, ("R", 1.5f)));
        Assert.Equal(0x3FC0, Value(c, "W[1]"));
    }

    [Fact]
    public void ACopyKeepsItsOperandsInRungText()
    {
        const string text = "XIC(Go)COP(C,R,0,W,0,2,FALSE);";
        var c = Make("R REAL, W UINT 2", text);
        string written = MicroRungText.Format(c.Programs[0].Routines[0].Rungs, c);
        Assert.Equal("XIC Go COP C R 0 W 0 2 FALSE ?", written);
        Assert.Equal(text, MicroRungText.Parse(written, c)[0].Text);
    }
}
