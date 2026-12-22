// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Micro800;

/// <summary>
/// Rungs in the text of Connected Components Workbench's LD Text Input window, which Rockwell describes as a way to copy
/// ladder logic in and out of it (9328-QR001; CCW 12 release notes): a rung on each line, a mnemonic and its operands with
/// spaces between, and a branch as BST ... NXB ... BND. A block has its instance, its inputs, and its other outputs, with ?
/// for one that has nothing, as in "BST XIC Start NXB XIC Motor BND TON Timer_1 T#3s ? OTE Motor". Published examples show
/// XIC, XIO, OTE, TON, and ATN; the other mnemonics here have not been compared with CCW (GAPS.md).
/// </summary>
public static class MicroRungText
{
    /// <summary>The mnemonics this text has in place of PLCSim's: the names Logix used before version 36, of which ATN is in
    /// Rockwell's examples.</summary>
    private static readonly Dictionary<string, string> written = new(StringComparer.Ordinal)
    {
        ["EQ"] = "EQU", ["NE"] = "NEQ", ["LT"] = "LES", ["LE"] = "LEQ", ["GT"] = "GRT", ["GE"] = "GEQ", ["MOVE"] = "MOV", ["SQRT"] = "SQR",
    };

    public static string Format(IEnumerable<Rung> rungs, Controller? controller = null) =>
        string.Join(Environment.NewLine, rungs.Select(rung => Format(rung.Elements, controller)));

    public static string Format(IEnumerable<RungElement> elements, Controller? controller = null)
    {
        var words = new List<string>();
        Write(elements, words, controller);
        return string.Join(' ', words);
    }

    private static void Write(IEnumerable<RungElement> elements, List<string> words, Controller? controller)
    {
        foreach (var element in elements)
        {
            if (element is BranchElement branch)
            {
                for (int i = 0; i < branch.Legs.Count; ++i)
                {
                    words.Add(0 == i ? "BST" : "NXB");
                    Write(branch.Legs[i], words, controller);
                }
                words.Add("BND");
                continue;
            }
            var instruction = (InstructionElement)element;
            words.Add(written.GetValueOrDefault(instruction.Mnemonic, instruction.Mnemonic));
            words.AddRange(instruction.OperandTexts.Select(operand => string.IsNullOrWhiteSpace(operand) ? "?" : operand.StartsWith('\'') ? operand : operand.Replace(" ", "", StringComparison.Ordinal)));
            int count = Find(instruction.Mnemonic, controller) is { } definition ? definition.Operands.Length + definition.ShownMembers.Length : 0;
            words.AddRange(Enumerable.Repeat("?", Math.Max(0, count - instruction.OperandTexts.Count)));
        }
    }

    /// <summary>True for this text, false for PLCSim's own, which has parentheses.</summary>
    public static bool IsThis(string text) => !System.Text.RegularExpressions.Regex.Replace(text, @"'(?:\$.|[^'$])*'", "").Contains('(', StringComparison.Ordinal);

    /// <summary>Reads rungs, one on each line. A FormatException says what is wrong and where.</summary>
    public static List<Rung> Parse(string text, Controller? controller = null) => [.. text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).Select(line => new Rung(ParseRung(line, controller)))];

    /// <summary>Reads one rung's elements.</summary>
    public static List<RungElement> ParseRung(string line, Controller? controller = null)
    {
        // SOR and EOR mark a rung's start and end in text from RSLogix 500.
        var words = System.Text.RegularExpressions.Regex.Matches(line.TrimEnd(';'), @"'(?:\$.|[^'$])*'|\S+").Select(word => word.Value).Where(word => word is not ("SOR" or "EOR")).ToList();
        int next = 0;
        var series = Series(words, ref next, inBranch: false, controller);
        return next == words.Count ? series : throw new FormatException($"{words[next]} has no BST before it.");
    }

    private static bool IsBranchWord(string word) => word.ToUpperInvariant() is "BST" or "NXB" or "BND";

    private static Instruction? Find(string word, Controller? controller) => null != controller ? controller.FindInstruction(InstructionSet.CurrentMnemonic(word))
        : MicroInstructionSet.Find(InstructionSet.CurrentMnemonic(word));

    private static List<RungElement> Series(List<string> words, ref int next, bool inBranch, Controller? controller)
    {
        var series = new List<RungElement>();
        while (next < words.Count)
        {
            string word = words[next];
            if (string.Equals("BST", word, StringComparison.OrdinalIgnoreCase))
            {
                ++next;
                var legs = new List<List<RungElement>> { Series(words, ref next, inBranch: true, controller) };
                while (next < words.Count && string.Equals("NXB", words[next], StringComparison.OrdinalIgnoreCase))
                {
                    ++next;
                    legs.Add(Series(words, ref next, inBranch: true, controller));
                }
                if (next >= words.Count)
                {
                    throw new FormatException("A branch has a BST without a BND.");
                }
                ++next; // BND
                series.Add(new BranchElement(legs));
                continue;
            }
            if (IsBranchWord(word))
            {
                if (inBranch)
                {
                    return series;
                }
                throw new FormatException($"{word} has no BST before it.");
            }
            var definition = Find(word, controller) ?? throw new FormatException($"{word} is not a Micro820 instruction PLCSim knows.");
            ++next;
            int inputs = definition.Operands.Length;
            var operands = new List<string>();
            while (operands.Count < inputs + definition.ShownMembers.Length && next < words.Count && !IsBranchWord(words[next])
                && (operands.Count < Math.Min(1, inputs) || null == Find(words[next], controller)))
            {
                operands.Add(words[next++]);
            }
            while (operands.Count < inputs)
            {
                operands.Add("?"); // CCW lets a block's inputs be left for later
            }
            if (definition is MicroTimer)
            {
                // A rung from Logix has a preset in milliseconds and an accumulated value.
                operands[1] = long.TryParse(operands[1], out long preset) && preset >= 0 ? TimeText.Format(preset) : operands[1];
                operands = [.. operands.Take(inputs), .. operands.Skip(inputs).Select(o => long.TryParse(o, out _) ? "?" : o)];
            }
            while (operands.Count > inputs && "?" == operands[^1])
            {
                operands.RemoveAt(operands.Count - 1);
            }
            series.Add(new InstructionElement(word, operands));
        }
        return series;
    }

    /// <summary>
    /// Makes the variables that rungs name and the controller does not have, each with the type its first use needs, as
    /// global variables. Returns them. A name that is not a plain variable's (a member, an I/O address of another controller)
    /// is left for the verifier to report.
    /// </summary>
    public static List<Tag> AddMissing(Controller controller, Program program, IEnumerable<Rung> rungs)
    {
        var made = new List<Tag>();
        bool Exists(string name) => controller.Tags.Contains(name) || program.Tags.Contains(name);
        foreach (var element in rungs.SelectMany(rung => rung.Instructions))
        {
            if (controller.FindInstruction(element.Mnemonic) is not { } definition || definition is Jmp or Lbl)
            {
                continue;
            }
            for (int i = 0; i < Math.Min(element.OperandTexts.Count, definition.Operands.Length + definition.ShownMembers.Length); ++i)
            {
                string name = element.OperandTexts[i].Trim();
                if (!Tag.IsValidName(name) || Exists(name) || name.StartsWith("_IO_", StringComparison.OrdinalIgnoreCase) || name.ToUpperInvariant() is "TRUE" or "FALSE")
                {
                    continue;
                }
                var type = definition is not MicroInstruction block ? AtomicType.Bool
                    : block.TakesAnyType(i) ? TypeOfOthers(element) ?? block.TypeFor(i) : block.TypeFor(i);
                made.Add(controller.Tags.Add(new Tag(name, type)));
            }
        }
        return made;

        // The type of a number or an existing variable beside it: ADD(Speed,2.5,Next) makes REALs.
        DataType? TypeOfOthers(InstructionElement element)
        {
            foreach (string text in element.OperandTexts)
            {
                try
                {
                    var operand = Operand.Parse(text);
                    var type = null != operand.TextConstant ? MicroTypes.String : operand.IsTimeConstant ? AtomicType.Time : operand.IsRealConstant ? AtomicType.Real
                        : operand.IsConstant ? null : operand.Resolve(program.Tags, controller.Tags) is var place && place.IsBoolean ? AtomicType.Bool : place.Type;
                    if (type is AtomicType || (null != type && MicroTypes.IsText(type)))
                    {
                        return type;
                    }
                }
                catch (OperandException)
                {
                    // Not made yet, or not entered.
                }
            }
            return null;
        }
    }
}
