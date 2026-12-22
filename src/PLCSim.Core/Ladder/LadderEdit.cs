// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core.Ladder;

/// <summary>
/// A place in a rung that an edit acts on: a position in one series (the rung itself or one leg of a branch), and
/// the element at that position when one is selected. With no element, the position is an insertion point between
/// elements (Index 0 is before the first). Through, when set, is the other end of a selection of several elements of
/// the series that starts or ends at Element.
/// </summary>
public sealed record LadderCursor(Rung Rung, List<RungElement> Series, int Index, RungElement? Element = null, RungElement? Through = null)
{
    /// <summary>The selected elements, in order: none at an insertion point.</summary>
    public IReadOnlyList<RungElement> Selected
    {
        get
        {
            int a = null == Element ? -1 : Series.IndexOf(Element);
            int b = null == Through ? a : Series.IndexOf(Through);
            return a < 0 || b < 0 ? [] : Series.GetRange(Math.Min(a, b), Math.Abs(a - b) + 1);
        }
    }

    /// <summary>Where a new instruction goes: after the selected element, or at the insertion point.</summary>
    public int InsertIndex => 0 == Selected.Count ? Index : Series.IndexOf(Selected[^1]) + 1;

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
        return NewInstruction(Instructions.InstructionSet.Find(mnemonic)
            ?? throw new ArgumentException($"{mnemonic} is not an instruction PLCSim knows."));
    }

    /// <summary>The same for an instruction already found, of any controller family.</summary>
    public static InstructionElement NewInstruction(Instructions.Instruction definition)
    {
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
    /// Adds a branch. With elements selected, they become the top leg of a new branch with an empty leg below it (a
    /// parallel path around them); at an insertion point, a branch with two empty legs is added there.
    /// Selects the new branch.
    /// </summary>
    public static LadderCursor AddBranch(LadderCursor at)
    {
        BranchElement branch;
        int index;
        if (null != at.Element)
        {
            var selected = at.Selected.ToList();
            index = at.Series.IndexOf(selected[0]);
            branch = new BranchElement([selected, []]);
            at.Series.RemoveRange(index, selected.Count);
            at.Series.Insert(index, branch);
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
    /// Moves one end of a branch along the rung, as dragging a branch's end does in Studio 5000. Moved out past
    /// elements beside the branch, it takes them onto the branch's top leg; moved in along the top leg, it leaves the
    /// elements it passes beside the branch.
    /// </summary>
    /// <param name="rung">The rung.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="right">True for the branch's right end, false for its left.</param>
    /// <param name="series">The series the end is moved to: the one that holds the branch, or its top leg.</param>
    /// <param name="index">The insertion point in that series.</param>
    /// <returns>The cursor selecting the branch, or null when the end cannot go there.</returns>
    public static LadderCursor? MoveBranchEnd(Rung rung, BranchElement branch, bool right, List<RungElement> series, int index)
    {
        if (SeriesOf(rung.Elements, branch) is not { } parent)
        {
            return null;
        }
        int at = parent.IndexOf(branch);
        var top = branch.Legs[0];
        if (ReferenceEquals(series, parent) && right && index > at + 1)
        {
            top.AddRange(parent.GetRange(at + 1, index - at - 1));
            parent.RemoveRange(at + 1, index - at - 1);
        }
        else if (ReferenceEquals(series, parent) && !right && index < at)
        {
            top.InsertRange(0, parent.GetRange(index, at - index));
            parent.RemoveRange(index, at - index);
        }
        else if (ReferenceEquals(series, top) && right && index < top.Count)
        {
            parent.InsertRange(at + 1, top.GetRange(index, top.Count - index));
            top.RemoveRange(index, top.Count - index);
        }
        else if (ReferenceEquals(series, top) && !right && index > 0)
        {
            parent.InsertRange(at, top.GetRange(0, index));
            top.RemoveRange(0, index);
        }
        else
        {
            return null;
        }
        return LadderCursor.Select(rung, branch);
    }

    /// <summary>
    /// Deletes the selected elements (a branch with everything on it). An empty leg selected as an insertion point is
    /// deleted from its branch; a branch left with one leg is replaced by that leg's elements. Returns the cursor to
    /// select next, or null when nothing was deleted.
    /// </summary>
    public static LadderCursor? Delete(LadderCursor at)
    {
        if (null != at.Element)
        {
            var selected = at.Selected;
            if (0 == selected.Count)
            {
                return null;
            }
            int index = at.Series.IndexOf(selected[0]);
            at.Series.RemoveRange(index, selected.Count);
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
    /// Moves the selected elements (instructions, and branches with everything on them) to a place on a wire, as dragging
    /// them in Studio 5000 does, or with <paramref name="copy"/> puts copies there and leaves them where they were. The
    /// place may be on another rung. Returns the cursor selecting the elements at their new place, or null when the
    /// place is inside a branch being moved, where it cannot go.
    /// </summary>
    public static LadderCursor? Move(LadderCursor from, LadderCursor to, bool copy)
    {
        var moving = from.Selected.ToList();
        if (0 == moving.Count || SeriesOf(from.Rung.Elements, moving[0]) is not { } source)
        {
            return null;
        }
        if (moving.OfType<BranchElement>().SelectMany(branch => branch.Legs).Any(leg => ReferenceEquals(leg, to.Series) || null != FindSeries(leg, to.Series)))
        {
            return null;
        }
        int index = Math.Clamp(to.InsertIndex, 0, to.Series.Count);
        if (copy)
        {
            moving = RungText.Parse(RungText.FormatElements(moving));
        }
        else
        {
            int at = source.IndexOf(moving[0]);
            if (ReferenceEquals(source, to.Series) && at < index)
            {
                index -= Math.Min(moving.Count, index - at);
            }
            source.RemoveRange(at, moving.Count);
        }
        to.Series.InsertRange(index, moving);
        return new LadderCursor(to.Rung, to.Series, index, moving[0], moving.Count > 1 ? moving[^1] : null);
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
            var copies = rungs.GetRange(first, count).Select(rung => Rung.Read(rung.Text, rung.Comment)).ToList();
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

    /// <summary>True when an instruction with this operand reads back the same from its rung text. Undo, copying, and saving go
    /// through the text, so an operand such as "Start)" or "Start,Stop" must not get into a rung.</summary>
    public static bool MayHold(InstructionElement element, int index, string text)
    {
        var trial = new InstructionElement(element.Mnemonic, element.OperandTexts);
        SetOperand(trial, index, text);
        try
        {
            return RungText.Parse(RungText.FormatElements([trial])) is [InstructionElement same] && same.OperandTexts.SequenceEqual(trial.OperandTexts);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Replaces one operand of an instruction.</summary>
    public static void SetOperand(InstructionElement element, int index, string text)
    {
        while (element.OperandTexts.Count <= index)
        {
            element.OperandTexts.Add("?"); // an output of a Micro800 block that had no variable
        }
        element.OperandTexts[index] = string.IsNullOrWhiteSpace(text) ? "?" : text.Trim();
        // GSV and SSV: a class with one object, such as WallClockTime, has an empty Instance Name.
        if (element.Mnemonic is "GSV" or "SSV" && index < 2)
        {
            bool none = Instructions.SystemObjects.HasNoInstance(element.OperandTexts[0]);
            element.OperandTexts[1] = none ? "" : "" == element.OperandTexts[1] ? "?" : element.OperandTexts[1];
        }
    }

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
