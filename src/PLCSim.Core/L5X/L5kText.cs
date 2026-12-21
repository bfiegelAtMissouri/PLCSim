// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using PLCSim.Core.Data;

namespace PLCSim.Core.L5X;

/// <summary>Values as L5X files write them in the L5K format.</summary>
internal static class L5kText
{
    /// <summary>The members that have values in this form, in the order they stand in memory. BOOLs are bits of the
    /// integers among them.</summary>
    private static IEnumerable<Member> Stored(StructType type) => type.Members.Where(m => m.Bit < 0 && !m.IsAlias).OrderBy(m => m.Offset);

    /// <summary>A REAL as Studio 5000 writes it: 5.00000000e+001, and 1.#INF0000e+000 for infinity, as an export from a lab
    /// controller shows. The form for a value that is not a number is the one that goes with it.</summary>
    public static string Real(float value) => float.IsNaN(value) ? "1.#QNAN000e+000"
        : float.IsInfinity(value) ? (value < 0 ? "-1.#INF0000e+000" : "1.#INF0000e+000")
        : value.ToString("0.00000000e+000", CultureInfo.InvariantCulture);

    /// <summary>Reads a number, or for a REAL also infinity and a value that is not a number.</summary>
    public static bool TryNumber(string text, out double value)
    {
        string t = text.Trim();
        if (t.Contains(".#", StringComparison.Ordinal))
        {
            value = !t.Contains("#INF", StringComparison.OrdinalIgnoreCase) ? double.NaN
                : t.StartsWith('-') ? double.NegativeInfinity : double.PositiveInfinity;
            return true;
        }
        return Operand.TryParseNumber(t, out value, out _);
    }

    /// <summary>
    /// Reads a value in L5K form: a number for an atomic tag, and [a,b,c] for a structure or an array, one inside another
    /// as the type is. The brackets are not needed to read it, since the type gives the order of the values.
    /// </summary>
    public static bool Read(Tag tag, string text) => Read(tag.Element, tag.Count, text);

    /// <summary>The same for <paramref name="count"/> values, each at the place <paramref name="element"/> gives.</summary>
    public static bool Read(Func<int, DataRef> element, int count, string text)
    {
        var values = System.Text.RegularExpressions.Regex.Matches(text, @"'(?:\$.|[^'$])*'|[^\[\],\s']+", System.Text.RegularExpressions.RegexOptions.Singleline);
        int next = 0;
        bool missing = false;
        void ReadOne(DataRef place)
        {
            if (next >= values.Count)
            {
                missing = true;
                return;
            }
            string value = values[next++].Value;
            if (value.StartsWith('\'') || !TryNumber(value, out double number))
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
            foreach (var member in Stored(structure))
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
        return next == values.Count && !missing;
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
            return place.IsReal ? Real(place.GetReal()) : place.GetInteger().ToString(CultureInfo.InvariantCulture);
        }
        if (structure.StringSize > 0)
        {
            string text = place.GetText() ?? "";
            return $"[{text.Length},{StringText.Quote(text.PadRight(structure.StringSize, '\0'))}]";
        }
        return "[" + string.Join(',', Stored(structure).Select(member => 0 == member.Length
            ? Write(place.Member(member), false)
            : "[" + string.Join(',', Enumerable.Range(0, member.Length).Select(i =>
                Write(DataRef.ElementOf(place.Buffer, place.Offset + member.Offset, member.Type, member.Length, i), true))) + "]")) + "]";
    }
}
