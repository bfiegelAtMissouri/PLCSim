// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Xml.Linq;

namespace PLCSim.Core.L5X;

/// <summary>
/// The L5X file a project was opened from. PLCSim does not hold everything Studio 5000 puts in one (the I/O configuration,
/// routines in other languages, how values are displayed, and more), so saving starts from what PLCSim holds and adds the
/// rest from here. Things deleted or replaced in PLCSim do not come back.
/// </summary>
internal sealed class SourceFile(XElement root)
{
    /// <summary>The items in the file that PLCSim could not use, and so does not hold.</summary>
    public HashSet<XElement> LeftOut { get; } = [];

    /// <summary>The XML processing instruction that holds every value of a tag whose type PLCSim otherwise writes by member
    /// name, so that an Add-On Instruction's local tags are kept too: "Program/Tag" and the values in L5K form, in PLCSim's
    /// own layout. A program that does not know it must skip it by XML's rules.</summary>
    public const string ValuesInstruction = "PLCSim-values";

    private Dictionary<string, string>? values;

    /// <summary>All of a tag's values from the file, or null when PLCSim did not write it.</summary>
    public string? ValuesOf(string program, string tag)
    {
        values ??= root.Nodes().OfType<XProcessingInstruction>().Where(i => ValuesInstruction == i.Target)
            .Select(i => i.Data.Split(' ', 2)).Where(parts => 2 == parts.Length).GroupBy(parts => parts[0], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First()[1], StringComparer.OrdinalIgnoreCase);
        return values.GetValueOrDefault($"{program}/{tag}");
    }

    /// <summary>The instruction for a tag. A string's &gt; is written as its code, since ?&gt; would end the
    /// instruction.</summary>
    public static XProcessingInstruction WriteValues(string program, Data.Tag tag) =>
        new(ValuesInstruction, $"{program}/{tag.Name} {L5kText.Write(tag).Replace(">", "$3E", StringComparison.Ordinal)}");

    /// <summary>Elements that hold items with names, matched one by one.</summary>
    private static readonly HashSet<string> Lists =
        ["DataTypes", "AddOnInstructionDefinitions", "Tags", "Programs", "Tasks", "Routines", "Parameters", "LocalTags", "Members"];

    /// <summary>Elements PLCSim writes itself whenever the project has them.</summary>
    private static readonly HashSet<string> Written =
        ["Data", "DefaultData", "Description", "RLLContent", "STContent", "ScheduledPrograms", "EventInfo"];

    /// <summary>Elements whose Description PLCSim holds and writes.</summary>
    private static readonly HashSet<string> Described = ["DataType", "Member", "Tag", "Parameter", "LocalTag", "AddOnInstructionDefinition"];

    /// <summary>Attributes that are not copied, because PLCSim leaves one out when the project has no value for it, or
    /// because it says when and how the file was exported.</summary>
    private static readonly HashSet<string> NotCopied =
        ["ExportDate", "ExportOptions", "FaultRoutineName", "Disabled", "MajorFaultProgram", "PowerLossProgram", "Dimensions", "AliasFor", "Rate"];

    /// <summary>Attributes PLCSim writes a usual value for, where the file's own is better.</summary>
    private static readonly HashSet<string> FilesOwn =
    [
        "SchemaRevision", "SoftwareRevision", "ProcessorType", "MajorRev", "MinorRev", "Radix", "ExternalAccess", "Visible", "Revision", "ExecutePostscan",
        "DisableUpdateOutputs",
    ];

    /// <summary>The order in which Studio 5000 writes the parts of an element. Parts not named here keep their order, and
    /// go where the star is.</summary>
    private static readonly Dictionary<string, string[]> Orders = new()
    {
        ["Controller"] =
        [
            "Description", "RedundancyInfo", "Security", "SafetyInfo", "DataTypes", "Modules", "AddOnInstructionDefinitions", "AlarmDefinitions", "Tags",
            "Programs", "ParameterConnections", "Tasks", "*",
        ],
        ["Program"] = ["Description", "Tags", "Routines", "*"],
        ["Task"] = ["Description", "EventInfo", "ScheduledPrograms", "*"],
        ["Tag"] = ["ConsumeInfo", "ProduceInfo", "Description", "Comments", "*", "Data"],
        ["Parameter"] = ["Description", "Comments", "*", "DefaultData"],
        ["LocalTag"] = ["Description", "Comments", "*", "DefaultData"],
        ["AddOnInstructionDefinition"] = ["Description", "RevisionNote", "SignatureHistory", "AdditionalHelpText", "Parameters", "LocalTags", "Routines", "*"],
    };

    /// <summary>Adds to a file PLCSim has written what this file has besides.</summary>
    public void AddTo(XElement written)
    {
        CopyAttributes(root, written);
        if (root.Element("Controller") is { } from && written.Element("Controller") is { } into)
        {
            Merge(from, into);
        }
    }

    private static void CopyAttributes(XElement from, XElement into)
    {
        foreach (var attribute in from.Attributes().Where(a => !a.IsNamespaceDeclaration && !NotCopied.Contains(a.Name.LocalName)))
        {
            if (null == into.Attribute(attribute.Name) || FilesOwn.Contains(attribute.Name.LocalName))
            {
                into.SetAttributeValue(attribute.Name, attribute.Value);
            }
        }
    }

    private void Merge(XElement from, XElement into)
    {
        CopyAttributes(from, into);
        var had = into.Elements().Select(element => element.Name).ToHashSet();
        foreach (var part in from.Elements())
        {
            string name = part.Name.LocalName;
            if (Lists.Contains(name))
            {
                MergeList(part, into);
            }
            else if ((!Written.Contains(name) || ("Description" == name && !Described.Contains(into.Name.LocalName))) && !had.Contains(part.Name))
            {
                into.Add(new XElement(part));
            }
        }
        if (Orders.TryGetValue(into.Name.LocalName, out var order))
        {
            int Rank(XElement element) => Array.IndexOf(order, element.Name.LocalName) is var at and >= 0 ? at : Array.IndexOf(order, "*");
            var parts = into.Elements().OrderBy(Rank).ToList(); // a stable sort
            parts.ForEach(part => part.Remove());
            into.Add(parts);
        }
    }

    private void MergeList(XElement from, XElement parent)
    {
        var into = parent.Element(from.Name);
        if (null == into && !from.HasElements)
        {
            parent.Add(new XElement(from));
            return;
        }
        foreach (var item in from.Elements())
        {
            var same = into?.Elements(item.Name).FirstOrDefault(element =>
                string.Equals((string?)element.Attribute("Name"), (string?)item.Attribute("Name"), StringComparison.OrdinalIgnoreCase));
            if (null != same)
            {
                if (SameKind(item, same))
                {
                    Merge(item, same);
                }
            }
            else if (LeftOut.Contains(item))
            {
                if (null == into)
                {
                    parent.Add(into = new XElement(from.Name));
                }
                into.Add(new XElement(item));
            }
        }
    }

    /// <summary>True when two items of one name are the same sort of thing, so what one has fits the other.</summary>
    private static bool SameKind(XElement a, XElement b) => new[] { "DataType", "TagType", "Type", "Usage" }.All(attribute =>
        null == a.Attribute(attribute) || null == b.Attribute(attribute)
        || string.Equals((string?)a.Attribute(attribute), (string?)b.Attribute(attribute), StringComparison.OrdinalIgnoreCase));
}
