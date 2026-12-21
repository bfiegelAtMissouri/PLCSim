// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Text.RegularExpressions;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;

namespace PLCSim.Core.Ladder;

/// <summary>Changes to tags that reach the rungs and aliases using them, as Studio 5000's tag editor makes them.</summary>
public static class TagEdit
{
    /// <summary>
    /// Renames a tag or alias tag, and every use of it in rungs and alias targets. A controller tag's uses are not
    /// changed in a program that has its own tag of that name, since those name the program's tag. An
    /// ArgumentException says why a name was refused.
    /// </summary>
    /// <param name="controller">The project.</param>
    /// <param name="program">The program whose tag it is, or null for a controller tag.</param>
    /// <param name="from">The tag's name.</param>
    /// <param name="to">Its new name.</param>
    public static void Rename(Controller controller, Program? program, string from, string to)
    {
        var scope = program?.Tags ?? controller.Tags;
        scope.Rename(from, to);
        // A name, not part of a longer one, a member, a module tag, a radix value, or a function.
        var use = new Regex($@"(?<![\w.:#]){Regex.Escape(from)}(?![\w:(])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (var target in null == program ? controller.Programs.Where(p => !p.Tags.Contains(from)) : [program])
        {
            foreach (var element in target.Routines.SelectMany(routine => routine.Rungs).SelectMany(rung => rung.Instructions))
            {
                var kinds = InstructionSet.Find(element.Mnemonic)?.OperandsFor(element.OperandTexts) ?? [];
                for (int i = 0; i < element.OperandTexts.Count; ++i)
                {
                    if (kinds.ElementAtOrDefault(i) is not (OperandKind.Routine or OperandKind.Label or OperandKind.Choice
                        or OperandKind.Mode or OperandKind.SystemName) || i >= kinds.Length)
                    {
                        element.OperandTexts[i] = use.Replace(element.OperandTexts[i], to);
                    }
                }
            }
            target.Tags.ChangeAliasTargets(text => use.Replace(text, to));
        }
        if (null == program)
        {
            controller.Tags.ChangeAliasTargets(text => use.Replace(text, to));
        }
    }

    /// <summary>
    /// Changes a tag's data type or number of elements (0 for a single value). Numbers are kept where the new type can
    /// hold them, element by element, and characters from STRING to STRING; otherwise values start at 0.
    /// </summary>
    public static Tag ChangeType(TagScope scope, string name, DataType type, int length)
    {
        var old = scope.Find(name) ?? throw new ArgumentException($"There is no tag named {name}.");
        var tag = new Tag(old.Name, type, length) { Description = old.Description };
        for (int i = 0; i < Math.Min(Math.Max(1, old.Length), Math.Max(1, length)); ++i)
        {
            var from = new DataRef(old.Data, i * old.Type.Size, old.Type);
            var into = new DataRef(tag.Data, i * type.Size, type);
            if (ReferenceEquals(old.Type, type))
            {
                from.Buffer.AsSpan(from.Offset, type.Size).CopyTo(into.Buffer.AsSpan(into.Offset));
            }
            else if (old.Type is AtomicType && type is AtomicType)
            {
                into.SetFromText(from.IsReal && !into.IsReal
                    ? Math.Round(from.GetReal(), MidpointRounding.ToEven).ToString("F0", System.Globalization.CultureInfo.InvariantCulture)
                    : from.Format());
            }
        }
        scope.Replace(tag);
        return tag;
    }
}
