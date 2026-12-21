// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using System.Xml.Linq;
using PLCSim.Core.Data;

namespace PLCSim.Core.L5X;

/// <summary>
/// Values as L5X files write them in the Decorated format, each with its member's name. PLCSim uses it for
/// the types of Add-On Instructions and of structured text's timers, counters, and one-shots. An Add-On Instruction's local
/// tags are not in it: they are in the L5K form beside it when its layout is known, and otherwise PLCSim keeps them in an
/// instruction of its own (<see cref="SourceFile.ValuesInstruction"/>).
/// </summary>
internal static class DecoratedData
{
    /// <summary>True when the order of a type's values in the L5K form is known, for it and all its members.</summary>
    public static bool IsLayoutKnown(DataType type) =>
        type is not StructType structure || (structure.HasKnownLayout && structure.Members.All(member => IsLayoutKnown(member.Type)));

    /// <summary>True for a type that is, or has a member of, an Add-On Instruction's type with local tags.</summary>
    public static bool HasLocalTags(DataType type) => type is StructType structure
        && ((structure.AddOn?.Members.Any(m => Instructions.AddOnUsage.Local == m.Usage) ?? false) || structure.Members.Any(member => HasLocalTags(member.Type)));

    /// <summary>
    /// True when two tags of one type agree in every value this format gives. It is the check on a reading of the L5K form:
    /// if the parameters come out as the file lists them by name, the local tags beside them are taken to be right too.
    /// </summary>
    public static bool Agrees(Tag a, Tag b)
    {
        var x = Write(a).Descendants().Select(e => (string?)e.Attribute("Value") ?? (e.HasElements ? null : e.Value)).ToList();
        var y = Write(b).Descendants().Select(e => (string?)e.Attribute("Value") ?? (e.HasElements ? null : e.Value)).ToList();
        return x.Count == y.Count && x.Zip(y).All(pair => pair.First == pair.Second
            || (double.TryParse(pair.First, NumberStyles.Float, CultureInfo.InvariantCulture, out double p)
                && double.TryParse(pair.Second, NumberStyles.Float, CultureInfo.InvariantCulture, out double q) && Math.Abs(p - q) <= 1e-5 * Math.Max(Math.Abs(p), Math.Abs(q))));
    }

    /// <summary>True for a type that is, or has a member of, such a type.</summary>
    public static bool IsNeededFor(DataType type) =>
        type is StructType structure && (structure.WritesMembers || structure.Members.Any(member => IsNeededFor(member.Type)));

    public static void Read(Tag tag, XElement? data)
    {
        if (data?.Elements().FirstOrDefault() is not { } value)
        {
            return;
        }
        if (!tag.IsArray)
        {
            Read(tag.Ref, value);
            return;
        }
        int i = 0;
        foreach (var element in value.Elements("Element").Take(tag.Length))
        {
            Read(tag.Element(i++), element.Element("Structure") ?? element);
        }
    }

    private static void Read(DataRef place, XElement value)
    {
        if (place.IsBit || place.Type is not StructType type)
        {
            if (L5kText.TryNumber((string?)value.Attribute("Value") ?? "", out double number))
            {
                if (place.IsReal)
                {
                    place.SetReal((float)number);
                }
                else
                {
                    place.SetInteger((long)number);
                }
            }
            return;
        }
        if (type.StringSize > 0)
        {
            string text = value.Elements().FirstOrDefault(member => "DATA" == (string?)member.Attribute("Name"))?.Value.Trim() ?? "";
            place.SetText(StringText.Unquote(text));
            return;
        }
        foreach (var element in value.Elements())
        {
            if (type.Find((string?)element.Attribute("Name") ?? "") is not { Hidden: false } member)
            {
                continue;
            }
            if (0 == member.Length)
            {
                Read(place.Member(member), element);
                continue;
            }
            int i = 0;
            foreach (var item in element.Elements("Element").Take(member.Length))
            {
                Read(DataRef.ElementOf(place.Buffer, place.Offset + member.Offset, member.Type, member.Length, i++), item.Element("Structure") ?? item);
            }
        }
    }

    public static XElement Write(Tag tag)
    {
        var data = new XElement("Data", new XAttribute("Format", "Decorated"));
        if (!tag.IsArray)
        {
            data.Add(Write(tag.Ref, "Structure", null));
            return data;
        }
        var index = new int[tag.Dimensions.Count];
        data.Add(new XElement("Array", new XAttribute("DataType", tag.Type.Name), new XAttribute("Dimensions", string.Join(',', tag.Dimensions)),
            Enumerable.Range(0, tag.Length).Select(i =>
            {
                var element = new XElement("Element", new XAttribute("Index", $"[{string.Join(',', index)}]"), Write(tag.Element(i), "Structure", null));
                for (int d = index.Length - 1; d >= 0 && ++index[d] == tag.Dimensions[d]; --d)
                {
                    index[d] = 0;
                }
                return element;
            }).ToList()));
        return data;
    }

    private static string Text(DataRef place) => place.IsReal
        ? float.IsFinite(place.GetReal()) ? place.GetReal().ToString("0.0########", CultureInfo.InvariantCulture) : L5kText.Real(place.GetReal())
        : place.GetInteger().ToString(CultureInfo.InvariantCulture);

    private static XAttribute? Radix(DataType type) => ReferenceEquals(type, AtomicType.Bool) ? null
        : new XAttribute("Radix", ReferenceEquals(type, AtomicType.Real) ? "Float" : "Decimal");

    private static XElement Write(DataRef place, string elementName, string? name)
    {
        var type = (StructType)place.Type;
        var element = new XElement(elementName, null == name ? null : new XAttribute("Name", name), new XAttribute("DataType", type.Name));
        if (type.StringSize > 0)
        {
            string text = place.GetText() ?? "";
            element.Add(new XElement("DataValueMember", new XAttribute("Name", "LEN"), new XAttribute("DataType", "DINT"), new XAttribute("Radix", "Decimal"), new XAttribute("Value", text.Length)),
                new XElement("DataValueMember", new XAttribute("Name", "DATA"), new XAttribute("DataType", type.Name), new XAttribute("Radix", "ASCII"), new XCData(StringText.Quote(text))));
            return element;
        }
        foreach (var member in type.Members.Where(member => !member.Hidden))
        {
            if (member.Length > 0)
            {
                element.Add(new XElement("ArrayMember", new XAttribute("Name", member.Name), new XAttribute("DataType", member.Type.Name),
                    new XAttribute("Dimensions", member.Length), member.Type is StructType ? null : Radix(member.Type),
                    Enumerable.Range(0, member.Length).Select(i =>
                    {
                        var item = DataRef.ElementOf(place.Buffer, place.Offset + member.Offset, member.Type, member.Length, i);
                        return new XElement("Element", new XAttribute("Index", $"[{i}]"),
                            member.Type is StructType ? Write(item, "Structure", null) : new XAttribute("Value", Text(item)));
                    })));
            }
            else if (member.Type is StructType)
            {
                element.Add(Write(place.Member(member), "StructureMember", member.Name));
            }
            else
            {
                element.Add(new XElement("DataValueMember", new XAttribute("Name", member.Name), new XAttribute("DataType", member.Type.Name),
                    Radix(member.Type), new XAttribute("Value", Text(place.Member(member)))));
            }
        }
        return element;
    }
}
