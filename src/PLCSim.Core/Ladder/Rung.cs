// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Text;
using PLCSim.Core.Data;

namespace PLCSim.Core.Ladder;

/// <summary>Something on a rung: an instruction, or a branch of parallel legs.</summary>
public abstract class RungElement
{
    /// <summary>The rung-condition-out of the element's last execution, for showing power flow.</summary>
    public bool LastOut { get; internal set; }

    /// <summary>The rung-condition-in of the element's last execution.</summary>
    public bool LastIn { get; internal set; }
}

/// <summary>An instruction with its operands, such as XIC(Start) or TON(Timer1,1000,0).</summary>
public sealed class InstructionElement : RungElement
{
    /// <summary>An instruction element. A mnemonic that Logix Designer version 36 renamed (EQU, MOV, SQR, and others)
    /// is changed to its current name (EQ, MOVE, SQRT), as Studio 5000 changes it when it imports a project.</summary>
    public InstructionElement(string mnemonic, IEnumerable<string> operandTexts)
    {
        Mnemonic = Instructions.InstructionSet.CurrentMnemonic(mnemonic);
        OperandTexts = [.. operandTexts];
    }

    public string Mnemonic { get; }

    /// <summary>The operands as written ("?" for one not yet entered, as Studio 5000 shows it).</summary>
    public List<string> OperandTexts { get; }

    /// <summary>The parsed operands, filled in when the routine is verified.</summary>
    public Operand[] Operands { get; internal set; } = [];

    /// <summary>The instruction's behavior, filled in when the routine is verified.</summary>
    internal Instructions.Instruction? Definition { get; set; }

    /// <summary>The parsed expression of a CPT or CMP instruction, filled in when the routine is verified.</summary>
    internal Instructions.Expression? Expression { get; set; }
}

/// <summary>A branch: legs side by side, each a series of elements. Power leaves the branch when any leg passes it.</summary>
public sealed class BranchElement(IEnumerable<List<RungElement>> legs) : RungElement
{
    /// <summary>The legs, top to bottom. A leg may be empty: it passes power straight through.</summary>
    public List<List<RungElement>> Legs { get; } = [.. legs];
}

/// <summary>A ladder rung: its elements in series, and its comment.</summary>
public sealed class Rung(IEnumerable<RungElement> elements, string comment = "")
{
    public List<RungElement> Elements { get; } = [.. elements];

    public string Comment { get; set; } = comment;

    /// <summary>The rung in Studio 5000's neutral text, as its ASCII rung editor and L5X files write it.</summary>
    public string Text => unreadable ?? RungText.Format(this);

    private string? unreadable;

    /// <summary>What kept a rung's text from being read, or null. Such a rung does not verify, and keeps its text as it
    /// was.</summary>
    public string? Problem { get; private init; }

    /// <summary>A rung whose text PLCSim cannot read.</summary>
    internal static Rung Unreadable(string text, string comment, string problem) => new([], comment) { unreadable = text, Problem = problem };

    /// <summary>Reads a rung back from its own text, as Undo and online edits do. One that PLCSim could not read when its file was
    /// opened stays as it was.</summary>
    public static Rung Read(string text, string comment = "")
    {
        try
        {
            return Parse(text, comment);
        }
        catch (FormatException exception)
        {
            return Unreadable(text, comment, exception.Message);
        }
    }

    public static Rung Parse(string text, string comment = "") => new(RungText.Parse(text), comment);

    /// <summary>Every instruction on the rung, left to right and top to bottom.</summary>
    public IEnumerable<InstructionElement> Instructions => Walk(Elements);

    private static IEnumerable<InstructionElement> Walk(IEnumerable<RungElement> elements)
    {
        foreach (var element in elements)
        {
            if (element is InstructionElement instruction)
            {
                yield return instruction;
            }
            else if (element is BranchElement branch)
            {
                foreach (var inner in branch.Legs.SelectMany(Walk))
                {
                    yield return inner;
                }
            }
        }
    }
}

/// <summary>
/// Reads and writes Studio 5000's neutral rung text: instructions as MNEMONIC(operand,operand), branches as
/// [leg,leg], and a semicolon at the end, for example "XIC(Start)[XIC(Run),OTE(Light)]OTE(Motor);".
/// </summary>
public static class RungText
{
    public static List<RungElement> Parse(string text)
    {
        string t = text.Trim();
        if (t.EndsWith(';'))
        {
            t = t[..^1];
        }
        int position = 0;
        var series = ParseSeries(t, ref position, inBranch: false);
        SkipSpace(t, ref position);
        if (position != t.Length)
        {
            throw new FormatException($"Unexpected \"{t[position]}\" at character {position + 1} of the rung.");
        }
        return series;
    }

    private static List<RungElement> ParseSeries(string t, ref int position, bool inBranch)
    {
        var series = new List<RungElement>();
        while (true)
        {
            SkipSpace(t, ref position);
            if (position >= t.Length || (inBranch && (',' == t[position] || ']' == t[position])))
            {
                return series;
            }
            if ('[' == t[position])
            {
                ++position;
                var legs = new List<List<RungElement>>();
                while (true)
                {
                    legs.Add(ParseSeries(t, ref position, inBranch: true));
                    SkipSpace(t, ref position);
                    if (position >= t.Length)
                    {
                        throw new FormatException("A branch has a [ without a ].");
                    }
                    if (']' == t[position])
                    {
                        ++position;
                        break;
                    }
                    ++position; // the comma between legs
                }
                series.Add(new BranchElement(legs));
                continue;
            }
            series.Add(ParseInstruction(t, ref position));
        }
    }

    private static InstructionElement ParseInstruction(string t, ref int position)
    {
        int start = position;
        while (position < t.Length && (char.IsAsciiLetterOrDigit(t[position]) || '_' == t[position]))
        {
            ++position;
        }
        if (start == position)
        {
            throw new FormatException($"Expected an instruction at character {position + 1} of the rung, not \"{t[position]}\".");
        }
        string mnemonic = t[start..position];
        SkipSpace(t, ref position);
        if (position >= t.Length || '(' != t[position])
        {
            throw new FormatException($"{mnemonic} needs its operands in parentheses, such as {mnemonic}(...).");
        }
        ++position;
        var operands = new List<string>();
        var current = new StringBuilder();
        int depth = 0;
        while (true)
        {
            if (position >= t.Length)
            {
                throw new FormatException($"{mnemonic}( has no closing parenthesis.");
            }
            char c = t[position++];
            if ('\'' == c && EndOfQuote(t, position) is var end and > 0)
            {
                current.Append(t, position - 1, end - position + 1);
                position = end;
                continue;
            }
            if (0 == depth && ')' == c)
            {
                break;
            }
            if (0 == depth && ',' == c)
            {
                operands.Add(current.ToString().Trim());
                current.Clear();
                continue;
            }
            if ('(' == c || '[' == c)
            {
                ++depth;
            }
            else if (')' == c || ']' == c)
            {
                --depth;
            }
            current.Append(c);
        }
        if (operands.Count > 0 || current.ToString().Trim().Length > 0)
        {
            operands.Add(current.ToString().Trim());
        }
        return new InstructionElement(mnemonic, operands);
    }

    /// <summary>The position after the quote that ends characters in single quotes, or -1 when none does. A dollar sign takes
    /// the character after it along.</summary>
    private static int EndOfQuote(string t, int position)
    {
        for (; position < t.Length; ++position)
        {
            if ('$' == t[position])
            {
                ++position;
            }
            else if ('\'' == t[position])
            {
                return position + 1;
            }
        }
        return -1;
    }

    private static void SkipSpace(string t, ref int position)
    {
        while (position < t.Length && char.IsWhiteSpace(t[position]))
        {
            ++position;
        }
    }

    /// <summary>Elements in neutral text without the closing semicolon, such as "XIC(A)[XIC(B),XIC(C)]", as a copied
    /// instruction or branch is written.</summary>
    public static string FormatElements(IEnumerable<RungElement> elements)
    {
        var text = new StringBuilder();
        FormatSeries(elements, text);
        return text.ToString();
    }

    /// <summary>
    /// Splits text holding whole rungs ("XIC(A)OTE(B);XIC(C)OTE(D);", one or more, each ending in a semicolon) into
    /// rung texts. Semicolons inside parentheses or brackets do not end a rung.
    /// </summary>
    public static List<string> SplitRungs(string text)
    {
        var rungs = new List<string>();
        var current = new StringBuilder();
        int depth = 0;
        for (int i = 0; i < text.Length; ++i)
        {
            char c = text[i];
            current.Append(c);
            if ('\'' == c && depth > 0 && EndOfQuote(text, i + 1) is var end and > 0)
            {
                current.Append(text, i + 1, end - i - 1);
                i = end - 1;
                continue;
            }
            if ('(' == c || '[' == c)
            {
                ++depth;
            }
            else if (')' == c || ']' == c)
            {
                --depth;
            }
            else if (';' == c && 0 == depth)
            {
                rungs.Add(current.ToString().Trim());
                current.Clear();
            }
        }
        if (current.ToString().Trim().Length > 0)
        {
            rungs.Add(current.ToString().Trim());
        }
        return rungs;
    }

    public static string Format(Rung rung)
    {
        var text = new StringBuilder();
        FormatSeries(rung.Elements, text);
        return text.Append(';').ToString();
    }

    private static void FormatSeries(IEnumerable<RungElement> elements, StringBuilder text)
    {
        foreach (var element in elements)
        {
            switch (element)
            {
                case InstructionElement instruction:
                    text.Append(instruction.Mnemonic).Append('(').AppendJoin(',', instruction.OperandTexts).Append(')');
                    break;
                case BranchElement branch:
                    text.Append('[');
                    for (int i = 0; i < branch.Legs.Count; ++i)
                    {
                        if (i > 0)
                        {
                            text.Append(',');
                        }
                        FormatSeries(branch.Legs[i], text);
                    }
                    text.Append(']');
                    break;
            }
        }
    }
}
