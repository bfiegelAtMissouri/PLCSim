// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using PLCSim.Core.Data;

namespace PLCSim.Core.L5X;

/// <summary>Values as L5X files write them in the L5K format.</summary>
internal static class L5kText
{
    /// <summary>
    /// Reads a value in L5K form: a number for an atomic tag, and [a,b,c] for a structure or an array, one inside another
    /// as the type is. The brackets are not needed to read it, since the type gives the order of the values.
    /// </summary>
    public static void Read(Tag tag, string text) => Read(tag.Element, tag.Count, text);

    /// <summary>The same for <paramref name="count"/> values, each at the place <paramref name="element"/> gives.</summary>
    public static void Read(Func<int, DataRef> element, int count, string text)
    {
        var values = System.Text.RegularExpressions.Regex.Matches(text, @"'(?:\$.|[^'$])*'|[^\[\],\s']+", System.Text.RegularExpressions.RegexOptions.Singleline);
        int next = 0;
        void ReadOne(DataRef place)
        {
            if (next >= values.Count)
            {
                return;
            }
            string value = values[next++].Value;
            if (value.StartsWith('\'') || !Operand.TryParseNumber(value, out double number, out _))
            {
                return;
            }
            if (place.IsReal)
            {
                place.SetReal((float)number);
            }
            else
            {
                place.SetInteger((long)number);
            }
        }
        void ReadAll(DataRef place)
        {
            if (place.IsBit || place.Type is not StructType structure)
            {
                ReadOne(place);
                return;
            }
            foreach (var member in structure.Members.Where(member => member.Bit < 0))
            {
                if (structure.StringSize > 0 && member.Length > 0)
                {
                    // The characters of a string type: 'Hello$00$00', of which .LEN count.
                    if (next < values.Count)
                    {
                        string characters = StringText.Unquote(values[next++].Value);
                        int length = (int)Math.Clamp(place.Member("LEN")!.Value.GetInteger(), 0, characters.Length);
                        place.SetText(characters[..length]);
                    }
                }
                else if (member.Length > 0)
                {
                    for (int i = 0; i < member.Length; ++i)
                    {
                        ReadAll(DataRef.ElementOf(place.Buffer, place.Offset + member.Offset, member.Type, member.Length, i));
                    }
                }
                else
                {
                    ReadAll(place.Member(member));
                }
            }
        }
        for (int i = 0; i < count; ++i)
        {
            ReadAll(element(i));
        }
    }

    /// <summary>Writes a tag's value in L5K form.</summary>
    public static string Write(Tag tag) => tag.IsArray
        ? $"[{string.Join(',', Enumerable.Range(0, tag.Count).Select(i => Write(tag.Element(i), true)))}]"
        : Write(tag.Ref, false);

    private static string Write(DataRef place, bool isElement)
    {
        if (place.IsBit && isElement)
        {
            return place.GetBool() ? "2#1" : "2#0"; // an element of a BOOL array
        }
        if (place.IsBoolean || place.Type is not StructType structure)
        {
            return place.IsReal ? place.GetReal().ToString("R", CultureInfo.InvariantCulture) : place.GetInteger().ToString(CultureInfo.InvariantCulture);
        }
        if (structure.StringSize > 0)
        {
            string text = place.GetText() ?? "";
            return $"[{text.Length},{StringText.Quote(text.PadRight(structure.StringSize, '\0'))}]";
        }
        return "[" + string.Join(',', structure.Members.Where(member => member.Bit < 0).Select(member => 0 == member.Length
            ? Write(place.Member(member), false)
            : "[" + string.Join(',', Enumerable.Range(0, member.Length).Select(i =>
                Write(DataRef.ElementOf(place.Buffer, place.Offset + member.Offset, member.Type, member.Length, i), true))) + "]")) + "]";
    }
}
