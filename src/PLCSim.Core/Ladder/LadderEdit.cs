// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core.Ladder;

/// <summary>
/// A place in a rung that an edit acts on: a position in one series (the rung itself or one leg of a branch), and
/// the element at that position when one is selected. With no element, the position is an insertion point between
/// elements (Index 0 is before the first).
/// </summary>
public sealed record LadderCursor(Rung Rung, List<RungElement> Series, int Index, RungElement? Element = null)
{
    /// <summary>Where a new instruction goes: after the selected element, or at the insertion point.</summary>
    public int InsertIndex => null == Element ? Index : Index + 1;

    /// <summary>A cursor selecting an element, or null when the element is not on the rung.</summary>
    public static LadderCursor? Select(Rung rung, RungElement element)
    {
        var series = LadderEdit.SeriesOf(rung.Elements, element);
        return null == series ? null : new LadderCursor(rung, series, series.IndexOf(element), element);
    }
}

/// <summary>Edits to rungs, as the ladder editor makes them. Each returns the cursor to select afterward.</summary>
public static class LadderEdit
{
    /// <summary>A new instruction with "?" for each operand, as Studio 5000 adds one from its toolbar.</summary>
    public static InstructionElement NewInstruction(string mnemonic)
    {
        var definition = Instructions.InstructionSet.Find(mnemonic)
            ?? throw new ArgumentException($"{mnemonic} is not an instruction PLCSim knows.");
        // A new JSR passes no parameters: JSR(?,0), as Studio 5000 writes it.
        return definition is Instructions.Jsr
            ? new InstructionElement(definition.Mnemonic, ["?", "0"])
            : new InstructionElement(definition.Mnemonic, definition.Operands.Select(_ => "?"));
    }

    /// <summary>Inserts an element at the cursor and selects it.</summary>
    public static LadderCursor Insert(LadderCursor at, RungElement element)
    {
        int index = Math.Clamp(at.InsertIndex, 0, at.Series.Count);
        at.Series.Insert(index, element);
        return new LadderCursor(at.Rung, at.Series, index, element);
    }

    /// <summary>
    /// Adds a branch. With an element selected, the element becomes the top leg of a new branch with an empty leg
    /// below it (a parallel path around it); at an insertion point, a branch with two empty legs is added there.
    /// Selects the new branch.
    /// </summary>
    public static LadderCursor AddBranch(LadderCursor at)
    {
        BranchElement branch;
        int index;
        if (null != at.Element)
        {
            index = at.Series.IndexOf(at.Element);
            branch = new BranchElement([[at.Element], []]);
            at.Series[index] = branch;
        }
        else
        {
            index = Math.Clamp(at.Index, 0, at.Series.Count);
            branch = new BranchElement([[], []]);
            at.Series.Insert(index, branch);
        }
        return new LadderCursor(at.Rung, at.Series, index, branch);
    }

    /// <summary>Adds an empty leg at the bottom of a branch and selects the insertion point on it.</summary>
    public static LadderCursor AddLeg(Rung rung, BranchElement branch)
    {
        var leg = new List<RungElement>();
        branch.Legs.Add(leg);
        return new LadderCursor(rung, leg, 0);
    }

    /// <summary>
    /// Deletes the selected element (a branch with everything on it). An empty leg selected as an insertion point is
    /// deleted from its branch; a branch left with one leg is replaced by that leg's elements. Returns the cursor to
    /// select next, or null when nothing was deleted.
    /// </summary>
    public static LadderCursor? Delete(LadderCursor at)
    {
        if (null != at.Element)
        {
            int index = at.Series.IndexOf(at.Element);
            if (index < 0)
            {
                return null;
            }
            at.Series.RemoveAt(index);
            return new LadderCursor(at.Rung, at.Series, index);
        }
        if (0 == at.Series.Count && BranchOf(at.Rung.Elements, at.Series) is var (branch, parent) && null != branch)
        {
            branch.Legs.Remove(at.Series);
            int index = parent.IndexOf(branch);
            if (1 == branch.Legs.Count)
            {
                parent.RemoveAt(index);
                parent.InsertRange(index, branch.Legs[0]);
                return new LadderCursor(at.Rung, parent, index);
            }
            return new LadderCursor(at.Rung, parent, index, branch);
        }
        return null;
    }

    /// <summary>Inserts elements (pasted instructions or branches) at the cursor, in order, and selects the last.</summary>
    public static LadderCursor Paste(LadderCursor at, IReadOnlyList<RungElement> elements)
    {
        var cursor = at;
        foreach (var element in elements)
        {
            cursor = Insert(cursor, element);
        }
        return cursor;
    }

    /// <summary>
    /// Moves an element (an instruction, or a branch with everything on it) to a place on a wire, as dragging it in
    /// Studio 5000 does, or with <paramref name="copy"/> puts a copy there and leaves the element where it was. The
    /// place may be on another rung. Returns the cursor selecting the element at its new place, or null when the
    /// place is inside the branch being moved, where it cannot go.
    /// </summary>
    public static LadderCursor? Move(LadderCursor from, LadderCursor to, bool copy)
    {
        if (from.Element is not { } element || SeriesOf(from.Rung.Elements, element) is not { } source)
        {
            return null;
        }
        if (element is BranchElement branch && branch.Legs.Any(leg => ReferenceEquals(leg, to.Series) || null != FindSeries(leg, to.Series)))
        {
            return null;
        }
        int index = Math.Clamp(to.InsertIndex, 0, to.Series.Count);
        if (copy)
        {
            var clone = RungText.Parse(RungText.FormatElements([element]))[0];
            to.Series.Insert(index, clone);
            return new LadderCursor(to.Rung, to.Series, index, clone);
        }
        int at = source.IndexOf(element);
        if (ReferenceEquals(source, to.Series) && at < index)
        {
            --index;
        }
        source.RemoveAt(at);
        to.Series.Insert(index, element);
        return new LadderCursor(to.Rung, to.Series, index, element);
    }

    /// <summary>
    /// Moves rungs <paramref name="first"/> to <paramref name="last"/> so they stand before the rung at
    /// <paramref name="to"/> (the number of rungs puts them at the end), or with <paramref name="copy"/> puts copies
    /// there. Returns the index of the first moved or copied rung.
    /// </summary>
    public static int MoveRungs(List<Rung> rungs, int first, int last, int to, bool copy)
    {
        to = Math.Clamp(to, 0, rungs.Count);
        int count = last - first + 1;
        if (copy)
        {
            var copies = rungs.GetRange(first, count).Select(rung => Rung.Parse(rung.Text, rung.Comment)).ToList();
            rungs.InsertRange(to, copies);
            return to;
        }
        if (to >= first && to <= last + 1)
        {
            return first;
        }
        var moving = rungs.GetRange(first, count);
        rungs.RemoveRange(first, count);
        if (to > last)
        {
            to -= count;
        }
        rungs.InsertRange(to, moving);
        return to;
    }

    /// <summary>A series inside another (a leg of a branch somewhere on it), or null.</summary>
    private static List<RungElement>? FindSeries(List<RungElement> within, List<RungElement> series)
    {
        foreach (var leg in within.OfType<BranchElement>().SelectMany(branch => branch.Legs))
        {
            if (ReferenceEquals(leg, series) || FindSeries(leg, series) is not null)
            {
                return leg;
            }
        }
        return null;
    }

    /// <summary>Replaces one operand of an instruction.</summary>
    public static void SetOperand(InstructionElement element, int index, string text) =>
        element.OperandTexts[index] = string.IsNullOrWhiteSpace(text) ? "?" : text.Trim();

    /// <summary>The series (the rung's or a leg's) that holds an element, or null.</summary>
    public static List<RungElement>? SeriesOf(List<RungElement> series, RungElement element)
    {
        if (series.Contains(element))
        {
            return series;
        }
        foreach (var branch in series.OfType<BranchElement>())
        {
            foreach (var leg in branch.Legs)
            {
                if (SeriesOf(leg, element) is { } found)
                {
                    return found;
                }
            }
        }
        return null;
    }

    /// <summary>The branch that has a given leg, and the series that holds that branch.</summary>
    public static (BranchElement? Branch, List<RungElement> Parent) BranchOf(List<RungElement> series, List<RungElement> leg)
    {
        foreach (var branch in series.OfType<BranchElement>())
        {
            if (branch.Legs.Contains(leg))
            {
                return (branch, series);
            }
            foreach (var inner in branch.Legs)
            {
                var found = BranchOf(inner, leg);
                if (null != found.Branch)
                {
                    return found;
                }
            }
        }
        return (null, series);
    }
}
