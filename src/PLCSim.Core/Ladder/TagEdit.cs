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
    /// Changes a tag's data type or array dimensions (none for a single value). Values are kept where the new type can
    /// hold them: number to number, characters to characters, and a structure's members by name. The others start at 0.
    /// </summary>
    public static Tag ChangeType(TagScope scope, string name, DataType type, params IReadOnlyList<int> dimensions)
    {
        var old = scope.Find(name) ?? throw new ArgumentException($"There is no tag named {name}.");
        var tag = new Tag(old.Name, type, dimensions) { Description = old.Description };
        for (int i = 0; i < Math.Min(old.Count, tag.Count); ++i)
        {
            CopyValue(old.Element(i), tag.Element(i));
        }
        scope.Replace(tag);
        return tag;
    }

    /// <summary>
    /// Puts a new version of a user-defined type in the project, or a new type. Types that have members of it, and tags
    /// of all of them, follow, keeping the values of members that keep their names. An ArgumentException says why the
    /// type was refused.
    /// </summary>
    public static void SetUserType(Controller controller, StructType type)
    {
        if (controller.UserTypes.Find(type.Name) is not StructType { IsUserDefined: true } old)
        {
            controller.UserTypes.Add(type);
            return;
        }
        if (Uses(type, old))
        {
            throw new ArgumentException($"{type.Name} cannot have a member that has a {type.Name} in it.");
        }
        // The types its members use may stand after the old version, so the new one goes in once they have.
        var rebuilt = new Dictionary<StructType, StructType>(ReferenceEqualityComparer.Instance) { [old] = type };
        var next = new List<StructType>();
        var waiting = controller.UserTypes.All.Where(t => !ReferenceEquals(t, old)).ToList();
        void Take(StructType t)
        {
            foreach (var part in t.Members.Select(m => m.Type).OfType<StructType>().Where(waiting.Contains).Distinct().ToList())
            {
                waiting.Remove(part);
                Take(part);
            }
            next.Add(t);
        }
        foreach (var other in controller.UserTypes.All)
        {
            if (ReferenceEquals(other, old))
            {
                Take(type);
            }
            else if (waiting.Remove(other))
            {
                if (other.Members.Any(m => m.Type is StructType part && rebuilt.ContainsKey(part)))
                {
                    if (!next.Contains(type))
                    {
                        Take(type);
                    }
                    next.Add(rebuilt[other] = Rebuild(other, rebuilt));
                }
                else
                {
                    Take(other);
                }
            }
        }
        controller.UserTypes.Set(next.Distinct());
        foreach (var scope in controller.Programs.Select(p => p.Tags).Prepend(controller.Tags))
        {
            foreach (var tag in scope.Tags.Where(tag => tag.Type is StructType used && rebuilt.ContainsKey(used)).ToList())
            {
                ChangeType(scope, tag.Name, rebuilt[(StructType)tag.Type], tag.Dimensions);
            }
        }
    }

    /// <summary>The tags and types that keep a user-defined type from being deleted; none when it can be.</summary>
    public static List<string> UsersOf(Controller controller, StructType type) =>
    [
        .. controller.UserTypes.All.Where(t => !ReferenceEquals(t, type) && Uses(t, type)).Select(t => $"data type {t.Name}"),
        .. controller.Programs.Select(p => p.Tags).Prepend(controller.Tags).SelectMany(scope => scope.Tags)
            .Where(tag => tag.Type is StructType used && Uses(used, type)).Select(tag => $"tag {tag.Name}"),
    ];

    /// <summary>Deletes a user-defined type nothing uses.</summary>
    public static void DeleteUserType(Controller controller, StructType type) =>
        controller.UserTypes.Set(controller.UserTypes.All.Where(t => !ReferenceEquals(t, type)));

    private static bool Uses(StructType type, StructType part) =>
        ReferenceEquals(type, part) || type.Members.Any(m => m.Type is StructType inner && Uses(inner, part));

    private static StructType Rebuild(StructType type, Dictionary<StructType, StructType> rebuilt)
    {
        var builder = new UserTypeBuilder(type.Name);
        foreach (var member in type.Members)
        {
            if (member.Bit >= 0)
            {
                builder.AddBit(member.Name, type.Members.First(m => m.Bit < 0 && m.Offset == member.Offset).Name, member.Bit, member.Description);
                continue;
            }
            var memberType = member.Type is StructType part && rebuilt.TryGetValue(part, out var next) ? next : member.Type;
            builder.Add(member.Name, memberType, member.Length, member.Description, member.Hidden);
        }
        return builder.Build(type.Description, type.StringSize > 0);
    }

    private static void CopyValue(DataRef from, DataRef into)
    {
        if (!from.IsBit && !into.IsBit && ReferenceEquals(from.Type, into.Type))
        {
            from.Buffer.AsSpan(from.Offset, from.Type.Size).CopyTo(into.Buffer.AsSpan(into.Offset));
        }
        else if (from.IsString && into.IsString)
        {
            into.SetText(from.GetText() ?? "");
        }
        else if (from.IsBoolean || into.IsBoolean)
        {
            if (from.IsBoolean && (into.IsBoolean || into.Type is AtomicType))
            {
                into.SetFromText(from.Format());
            }
        }
        else if (from.Type is AtomicType && into.Type is AtomicType)
        {
            into.SetFromText(from.IsReal && !into.IsReal
                ? Math.Round(from.GetReal(), MidpointRounding.ToEven).ToString("F0", System.Globalization.CultureInfo.InvariantCulture)
                : from.Format());
        }
        else if (from.Type is StructType old && into.Type is StructType type)
        {
            foreach (var member in type.Members.Where(m => !m.Hidden))
            {
                if (old.Find(member.Name) is not { Hidden: false } same || (same.Length > 0) != (member.Length > 0))
                {
                    continue;
                }
                if (0 == member.Length)
                {
                    CopyValue(from.Member(same), into.Member(member));
                    continue;
                }
                for (int i = 0; i < Math.Min(same.Length, member.Length); ++i)
                {
                    CopyValue(DataRef.ElementOf(from.Buffer, from.Offset + same.Offset, same.Type, same.Length, i),
                        DataRef.ElementOf(into.Buffer, into.Offset + member.Offset, member.Type, member.Length, i));
                }
            }
        }
    }
}
