// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.Ladder;

namespace PLCSim.App;

/// <summary>
/// Draws a ladder routine, arranged so that a student can read the same rungs in Studio 5000: rung numbers in a margin, power rails
/// that run the length of the routine and turn green while the controller is in Run, conditions from the left and
/// the outputs that end a rung against the right rail, tag names above contacts and coils (an alias with the tag it
/// stands for in angle brackets below), boxes for other instructions with their status bits on short wires at the
/// right, and an (End) marker after the last rung. Online, Studio 5000 does not color the rung's wires: it marks each
/// true instruction with green bars on either side, and each status bit that is on, and PLCSim does the same. Clicking
/// selects a rung, an instruction, a branch, or a place on a wire to insert at; clicking an operand asks to edit it.
/// Shift with a click selects the rungs from the last one selected to the one clicked, or with an instruction selected,
/// the instructions to the one clicked on the same wire. A selected branch has a handle at each end to drag along the
/// wire. Dragging an instruction or a
/// branch to a place on a wire moves it there, and dragging rungs by their numbers moves them; holding Ctrl (Command
/// on a Mac) when dropping copies instead.
/// </summary>
public sealed class LadderView : Control
{
    private const double Gutter = 56;
    private const double LeftRail = 64;
    private const double RailWidth = 4;
    private const double RightMargin = 24;
    private const double Lead = 16;
    private const double CellWidth = 112;
    private const double CellHeight = 66;
    private const double WireY = 42;
    private const double BoxLead = 14;
    private const double BoxWidth = 176;
    private const double BoxHeader = 18;
    private const double BoxRow = 18;
    private const double StatusStub = 52;
    private const double BranchInset = 16;
    private const double EmptyLeg = 40;
    private const double RungGap = 14;
    private const double CommentLine = 16;
    private const double EndHeight = 34;
    private const double BarLength = 16;
    private const double BarThickness = 5;

    private static readonly Typeface Font = new("Inter");
    private static readonly Typeface Bold = new("Inter", FontStyle.Normal, FontWeight.SemiBold);
    private static readonly IBrush Ink = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
    private static readonly IBrush Faint = new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60));
    private static readonly IBrush Wire = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80));
    private static readonly IBrush Live = new SolidColorBrush(Color.FromRgb(0x22, 0xC0, 0x22));
    private static readonly IBrush RailIdle = new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50));
    private static readonly IBrush GutterFill = Palette.Gutter;
    private static readonly IBrush BoxFill = Palette.Box;
    private static readonly IBrush BoxHeaderFill = Palette.BoxHeader;
    private static readonly IBrush SelectedRungFill = Palette.SelectedRung;
    private static readonly IBrush Selection = Palette.Selection;
    private static readonly IBrush EndFill = Palette.Selection;
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xD0, 0x20, 0x20));
    private static readonly IBrush CommentFill = Palette.Comment;
    private static readonly IPen WirePen = new Pen(Wire, 1.2);
    private static readonly IPen SymbolPen = new Pen(Ink, 1.5);
    private static readonly IPen BoxPen = new Pen(Palette.BoxOutline, 1);
    private static readonly IPen SeparatorPen = new Pen(new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE4)), 1);
    private static readonly IPen SelectionPen = new Pen(Selection, 2);
    private static readonly IPen DropPen = new Pen(Selection, 4);

    /// <summary>How far the pointer must move with the button down before a press becomes a drag.</summary>
    private const double DragThreshold = 6;

    /// <summary>A place on the drawing that a click can select, with what it selects.</summary>
    private abstract record Hit(Rect Area);
    private sealed record OperandHit(Rect Area, int Rung, InstructionElement Element, int Index) : Hit(Area);
    private sealed record ElementHit(Rect Area, int Rung, RungElement Element) : Hit(Area);
    private sealed record InsertHit(Rect Area, int Rung, List<RungElement> Series, int Index) : Hit(Area);
    private sealed record RungHit(Rect Area, int Rung) : Hit(Area);
    private sealed record BranchEndHit(Rect Area, int Rung, BranchElement Branch, bool Right) : Hit(Area);

    private readonly List<Hit> hits = [];
    private int drawingRung;
    private DrawingContext? context;
    private int selectedRung = -1;
    private int selectionAnchor = -1;
    private Point pressPoint;
    private Hit? dragSource;
    private bool dragging;
    private Hit? dropTarget;
    private int deferredSelect = -1;

    public LadderView()
    {
        Focusable = true;
    }

    public Controller? Controller { get; set; }

    public Core.Program? Program { get; set; }

    public Routine? Routine { get; set; }

    /// <summary>The selected rung; the number of rungs when the (End) marker is selected; or -1. Setting it selects that
    /// rung alone.</summary>
    public int SelectedRung
    {
        get => selectedRung;
        set
        {
            selectedRung = value;
            selectionAnchor = value;
        }
    }

    /// <summary>The whole rungs selected, first to last (Shift with a click selects several), or null when an
    /// instruction or a place on a wire is selected, or no rung is.</summary>
    public (int First, int Last)? SelectedRungs
    {
        get
        {
            int count = Routine?.Rungs.Count ?? 0;
            if (null != EditCursor || selectedRung < 0 || selectedRung >= count)
            {
                return null;
            }
            int anchor = selectionAnchor >= 0 && selectionAnchor < count ? selectionAnchor : selectedRung;
            return (Math.Min(anchor, selectedRung), Math.Max(anchor, selectedRung));
        }
    }

    /// <summary>Extends the selection of whole rungs from the anchor to <paramref name="rung"/> (Shift with a click, or
    /// Shift with an arrow key).</summary>
    public void ExtendSelection(int rung)
    {
        int count = Routine?.Rungs.Count ?? 0;
        if (rung < 0 || rung >= count)
        {
            return;
        }
        if (selectionAnchor < 0 || selectionAnchor >= count || null != EditCursor)
        {
            selectionAnchor = Math.Clamp(selectedRung, 0, count - 1);
        }
        selectedRung = rung;
        EditCursor = null;
        InvalidateVisual();
        SelectionChanged?.Invoke(rung, null);
    }

    /// <summary>Raised when an instruction or branch is dropped on a place on a wire: from, to, and whether to copy.</summary>
    public event Action<LadderCursor, LadderCursor, bool>? ElementDropped;

    /// <summary>Raised when selected rungs are dropped before another rung (or the (End) marker): first, last, the
    /// index to put them before, and whether to copy.</summary>
    public event Action<int, int, int, bool>? RungsDropped;

    /// <summary>Raised when an end of the selected branch is dropped on a place on a wire: the branch, whether it is the
    /// right end, and the place.</summary>
    public event Action<BranchElement, bool, LadderCursor>? BranchEndDropped;

    /// <summary>The rungs marked as pending online edits.</summary>
    public HashSet<Rung> PendingRungs { get; set; } = [];

    /// <summary>The selected element or insertion point on the selected rung, or null when the whole rung is selected.</summary>
    public LadderCursor? EditCursor { get; set; }

    /// <summary>Verification errors by rung, for the error marks in the margin.</summary>
    public Dictionary<Rung, List<string>> RungErrors { get; } = [];

    /// <summary>Raised when a click selects a rung (index), with the element or insertion point, if any.</summary>
    public event Action<int, LadderCursor?>? SelectionChanged;

    /// <summary>Raised when an operand is clicked: the instruction, the operand's index, and where it is drawn.</summary>
    public event Action<InstructionElement, int, Rect>? OperandClicked;

    private Instruction? Find(string mnemonic) => null == Controller ? InstructionSet.Find(mnemonic) : Controller.FindInstruction(mnemonic);

    private bool Online => ControllerMode.Run == Controller?.Mode;

    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 14;
        double width = 640;
        foreach (var rung in Routine?.Rungs ?? [])
        {
            var (w, h) = MeasureRung(rung.Elements);
            height += CommentHeight(rung) + Math.Max(h, CellHeight) + RungGap;
            width = Math.Max(width, LeftRail + w + RightMargin + 20);
        }
        return new Size(width, height + EndHeight + 40);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetPosition(this);
        // The smallest area that holds the point wins, so an operand beats its instruction, and an instruction beats
        // the rung around it.
        var hit = hits.Where(h => h.Area.Contains(point)).OrderBy(h => h.Area.Width * h.Area.Height).FirstOrDefault();
        var rungs = Routine?.Rungs;
        pressPoint = point;
        dragging = false;
        dropTarget = null;
        deferredSelect = -1;
        int rungCount = rungs?.Count ?? 0;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && EditCursor is { Element: not null } cursor
            && (hit switch { ElementHit h => h.Element, OperandHit h => h.Element, _ => null }) is { } through && cursor.Series.Contains(through))
        {
            // Shift with a click on another instruction of the same series selects them and all between.
            Select(selectedRung, cursor with { Through = through });
            dragSource = null;
            return;
        }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && RungOf(hit) is int clicked && clicked < rungCount)
        {
            ExtendSelection(clicked);
            dragSource = null;
            return;
        }
        // A press on an instruction or branch, or on a selected rung's number, may become a drag.
        dragSource = hit switch
        {
            ElementHit or BranchEndHit => hit,
            RungHit rungHit when point.X < Gutter && rungHit.Rung < rungCount => hit,
            _ => null,
        };
        if (hit is BranchEndHit)
        {
            return;
        }
        if (hit is ElementHit part && EditCursor is { Through: not null } several && several.Selected.Contains(part.Element))
        {
            return; // keep the selected instructions, to drag them together
        }
        if (dragSource is RungHit pressed && SelectedRungs is var (first, last) && pressed.Rung >= first && pressed.Rung <= last)
        {
            deferredSelect = pressed.Rung; // keep the selected rungs, to drag them together; a click selects this one
            return;
        }
        switch (hit)
        {
            case OperandHit operand when null != rungs:
                Select(operand.Rung, LadderCursor.Select(rungs[operand.Rung], operand.Element));
                OperandClicked?.Invoke(operand.Element, operand.Index, operand.Area);
                break;
            case ElementHit element when null != rungs:
                Select(element.Rung, LadderCursor.Select(rungs[element.Rung], element.Element));
                break;
            case InsertHit insert when null != rungs:
                Select(insert.Rung, new LadderCursor(rungs[insert.Rung], insert.Series, insert.Index));
                break;
            case RungHit rung:
                Select(rung.Rung, null);
                break;
            default:
                Select(-1, null);
                break;
        }
    }

    private static int? RungOf(Hit? hit) => hit switch
    {
        OperandHit h => h.Rung,
        ElementHit h => h.Rung,
        InsertHit h => h.Rung,
        RungHit h => h.Rung,
        BranchEndHit h => h.Rung,
        _ => null,
    };

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (null == dragSource || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        var point = e.GetPosition(this);
        if (!dragging && Math.Abs(point.X - pressPoint.X) + Math.Abs(point.Y - pressPoint.Y) < DragThreshold)
        {
            return;
        }
        dragging = true;
        var under = hits.Where(h => h.Area.Contains(point)).OrderBy(h => h.Area.Width * h.Area.Height);
        dropTarget = dragSource switch
        {
            RungHit => under.OfType<RungHit>().FirstOrDefault(),
            BranchEndHit end => under.OfType<InsertHit>().FirstOrDefault(h => h.Rung == end.Rung),
            _ => under.FirstOrDefault(h => h is InsertHit || (h is ElementHit target && !Dragged((ElementHit)dragSource).Selected.Contains(target.Element))),
        };
        InvalidateVisual();
    }

    /// <summary>What dragging an element moves: all the selected ones when it is one of several, or it alone.</summary>
    private LadderCursor Dragged(ElementHit hit) => EditCursor is { Through: not null } several && several.Selected.Contains(hit.Element)
        ? several
        : LadderCursor.Select(Routine!.Rungs[hit.Rung], hit.Element)!;

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var source = dragSource;
        var target = dropTarget;
        bool wasDragging = dragging;
        dragSource = null;
        dropTarget = null;
        dragging = false;
        if (!wasDragging && deferredSelect >= 0)
        {
            Select(deferredSelect, null);
        }
        deferredSelect = -1;
        if (!wasDragging || null == target || Routine is not { } routine)
        {
            InvalidateVisual();
            return;
        }
        bool copy = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var rungs = routine.Rungs;
        switch (source, target)
        {
            case (BranchEndHit from, InsertHit to):
                BranchEndDropped?.Invoke(from.Branch, from.Right, new LadderCursor(rungs[to.Rung], to.Series, to.Index));
                break;
            case (ElementHit from, InsertHit to):
                ElementDropped?.Invoke(Dragged(from), new LadderCursor(rungs[to.Rung], to.Series, to.Index), copy);
                break;
            case (ElementHit from, ElementHit to):
                ElementDropped?.Invoke(Dragged(from), LadderCursor.Select(rungs[to.Rung], to.Element)!, copy);
                break;
            case (RungHit from, RungHit to):
                var (first, last) = SelectedRungs is var (f, l) && from.Rung >= f && from.Rung <= l ? (f, l) : (from.Rung, from.Rung);
                RungsDropped?.Invoke(first, last, to.Rung, copy);
                break;
        }
        InvalidateVisual();
    }

    private void Select(int rung, LadderCursor? cursor)
    {
        SelectedRung = rung;
        EditCursor = cursor;
        InvalidateVisual();
        SelectionChanged?.Invoke(rung, cursor);
    }

    public override void Render(DrawingContext context)
    {
        this.context = context;
        context.FillRectangle(Brushes.White, new Rect(Bounds.Size));
        context.FillRectangle(GutterFill, new Rect(0, 0, Gutter, Bounds.Height));
        context.DrawLine(SeparatorPen, new Point(Gutter, 0), new Point(Gutter, Bounds.Height));
        hits.Clear();
        if (null == Routine)
        {
            return;
        }
        double right = Math.Max(Bounds.Width - RightMargin, LeftRail + 560);
        double top = 10;
        double y = top;
        for (int i = 0; i < Routine.Rungs.Count; ++i)
        {
            drawingRung = i;
            var rung = Routine.Rungs[i];
            var (_, h) = MeasureRung(rung.Elements);
            double commentHeight = CommentHeight(rung);
            double body = Math.Max(h, CellHeight);
            var rungArea = new Rect(0, y - RungGap / 2, Bounds.Width, commentHeight + body + RungGap);
            hits.Add(new RungHit(rungArea, i));
            if (i == SelectedRung || (SelectedRungs is var (first, last) && i >= first && i <= last))
            {
                context.FillRectangle(SelectedRungFill, rungArea);
            }
            if (commentHeight > 0)
            {
                var commentText = Text(rung.Comment, 12, Faint, Font, right - LeftRail - 24, 4);
                context.FillRectangle(CommentFill, new Rect(LeftRail + 8, y, right - LeftRail - 16, commentHeight - 6));
                context.DrawText(commentText, new Point(LeftRail + 12, y + 2));
                y += commentHeight;
            }
            var number = Text(i.ToString(CultureInfo.InvariantCulture), 13, Faint, Font);
            context.DrawText(number, new Point(Gutter - 10 - number.Width, y + WireY - number.Height / 2));
            if (RungErrors.TryGetValue(rung, out var errors) && errors.Count > 0)
            {
                var mark = Text("e", 14, ErrorBrush, Bold);
                context.DrawText(mark, new Point(6, y + WireY - mark.Height / 2));
            }
            if (PendingRungs.Contains(rung))
            {
                var pendingMark = Text("i", 14, Live, Bold);
                context.DrawText(pendingMark, new Point(16, y + WireY - pendingMark.Height / 2));
                context.FillRectangle(Live, new Rect(Gutter - 4, y, 4, body));
            }
            DrawSeries(context, rung.Elements, LeftRail, right, y, topLevel: true);
            y += body + RungGap;
            context.DrawLine(SeparatorPen, new Point(LeftRail, y - RungGap / 2), new Point(right, y - RungGap / 2));
        }

        // The (End) marker, selected as Studio 5000 shows it when the cursor is past the last rung.
        drawingRung = Routine.Rungs.Count;
        var endArea = new Rect(0, y - RungGap / 2, Bounds.Width, EndHeight);
        hits.Add(new RungHit(endArea, Routine.Rungs.Count));
        bool endSelected = Routine.Rungs.Count == SelectedRung;
        if (endSelected)
        {
            context.FillRectangle(EndFill, new Rect(0, y - RungGap / 2, Gutter, EndHeight));
        }
        var end = Text("(End)", 13, endSelected ? Brushes.White : Faint, Font);
        context.DrawText(end, new Point(8, y - RungGap / 2 + (EndHeight - end.Height) / 2));
        context.DrawLine(WirePen, new Point(LeftRail, y - RungGap / 2 + EndHeight / 2), new Point(right, y - RungGap / 2 + EndHeight / 2));

        // The power rails run the whole routine and turn green in Run.
        var railPen = new Pen(Online ? Live : RailIdle, RailWidth);
        context.DrawLine(railPen, new Point(LeftRail - RailWidth / 2, top), new Point(LeftRail - RailWidth / 2, y - RungGap / 2));
        context.DrawLine(railPen, new Point(right + RailWidth / 2, top), new Point(right + RailWidth / 2, y - RungGap / 2));

        // Where a drag would drop: a bar at the place on the wire, after the instruction, or above the rung.
        if (dragging && null != dropTarget)
        {
            var area = dropTarget.Area;
            switch (dropTarget)
            {
                case RungHit:
                    context.DrawLine(DropPen, new Point(0, area.Top), new Point(Bounds.Width, area.Top));
                    break;
                case ElementHit:
                    context.DrawLine(DropPen, area.TopRight, area.BottomRight);
                    break;
                default:
                    context.DrawLine(DropPen, new Point(area.Center.X, area.Top), new Point(area.Center.X, area.Bottom));
                    break;
            }
        }
    }

    private static double CommentHeight(Rung rung) =>
        string.IsNullOrWhiteSpace(rung.Comment) ? 0 : CommentLine * Math.Min(4, 1 + rung.Comment.Length / 110) + 10;

    // Layout ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Where the outputs that end a rung begin: the index of the first of the instructions (and branches holding only
    /// outputs) after the last condition. Studio 5000 draws those against the right rail.
    /// </summary>
    private int OutputStart(IReadOnlyList<RungElement> elements)
    {
        int start = elements.Count;
        while (start > 0 && IsOutput(elements[start - 1]))
        {
            --start;
        }
        return start;
    }

    private bool IsOutput(RungElement element) => element switch
    {
        InstructionElement instruction => Find(instruction.Mnemonic)?.IsOutput ?? false,
        BranchElement branch => branch.Legs.All(leg => leg.Count > 0 && leg.All(IsOutput)),
        _ => false,
    };

    /// <summary>The size of a rung's top-level series: its conditions, a wire, its outputs, and a wire to the rail.</summary>
    private (double Width, double Height) MeasureRung(IReadOnlyList<RungElement> elements)
    {
        var (w, h) = MeasureSeries(elements);
        return (w + Lead * 2, h);
    }

    /// <summary>The size of a series, including its lead-in wire and (for an empty series) room to click.</summary>
    private (double Width, double Height) MeasureSeries(IReadOnlyList<RungElement> elements)
    {
        double width = Lead;
        double height = CellHeight;
        foreach (var element in elements)
        {
            var (w, h) = Measure(element);
            width += w;
            height = Math.Max(height, h);
        }
        return (0 == elements.Count ? Math.Max(width, EmptyLeg) : width, height);
    }

    private (double Width, double Height) Measure(RungElement element)
    {
        if (element is BranchElement branch)
        {
            double width = 0;
            double height = 0;
            foreach (var leg in branch.Legs)
            {
                var (w, h) = MeasureSeries(leg);
                width = Math.Max(width, w);
                height += h;
            }
            return (width + 2 * BranchInset, height);
        }
        var instruction = (InstructionElement)element;
        if (IsSymbol(instruction.Mnemonic))
        {
            return (CellWidth, CellHeight);
        }
        double boxWidth = BoxLead + BoxWidth + (StatusBits(instruction.Mnemonic).Length > 0 ? StatusStub : BoxLead);
        double boxBottom = BoxTop(0) + BoxHeader + BoxRow * Math.Max(1, instruction.OperandTexts.Count + DisplayRowCount(instruction)) + 10;
        return (boxWidth, Math.Max(CellHeight, boxBottom));
    }

    /// <summary>The top of a box relative to its rung: the rung's wire meets the box at its first operand row.</summary>
    private static double BoxTop(double y) => y + WireY - BoxHeader - BoxRow / 2;

    private static bool IsSymbol(string mnemonic) => mnemonic is "XIC" or "XIO" or "OTE" or "OTL" or "OTU" or "ONS" or "LBL" or "JMP"
        or "P_CONTACT" or "N_CONTACT" or "REV_COIL" or "P_COIL" or "N_COIL";

    private bool IsMicro => null != Controller?.Micro820;

    // Drawing -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Draws a series from x and its wire on to end (the right rail, or the end of a branch). On a rung's top level,
    /// the outputs that end it are drawn against the end. The lead-in wire, the wire before the outputs, and the wire
    /// after the last element are places to click to insert there.
    /// </summary>
    private void DrawSeries(DrawingContext context, List<RungElement> elements, double x, double end, double y, bool topLevel)
    {
        double mid = y + WireY;
        context.DrawLine(WirePen, new Point(x, mid), new Point(x + Lead, mid));
        AddInsert(elements, 0, x + 2, mid, Lead - 2);
        x += Lead;
        int outputs = topLevel ? OutputStart(elements) : elements.Count;
        x = DrawElements(context, elements, 0, outputs, x, y);
        if (outputs < elements.Count)
        {
            double outputWidth = elements.Skip(outputs).Sum(element => Measure(element).Width);
            double outputX = Math.Max(x, end - Lead - outputWidth);
            context.DrawLine(WirePen, new Point(x, mid), new Point(outputX, mid));
            if (outputs > 0)
            {
                AddInsert(elements, outputs, x, mid, Math.Max(12, Math.Min(outputX - x, 80)));
            }
            x = DrawElements(context, elements, outputs, elements.Count, outputX, y);
        }
        context.DrawLine(WirePen, new Point(x, mid), new Point(end, mid));
        AddInsert(elements, elements.Count, x, mid, Math.Max(12, Math.Min(end - x, 60)));
    }

    private double DrawElements(DrawingContext context, List<RungElement> elements, int from, int to, double x, double y)
    {
        for (int i = from; i < to; ++i)
        {
            var element = elements[i];
            var (w, h) = Measure(element);
            if (element is BranchElement branch)
            {
                DrawBranch(context, branch, x, y, w);
            }
            else
            {
                DrawInstruction(context, (InstructionElement)element, x, y, w);
            }
            hits.Add(new ElementHit(new Rect(x, y, w, h), drawingRung, element));
            if (IsSelected(element))
            {
                context.DrawRectangle(null, SelectionPen, new Rect(x + 2, y + 1, w - 4, Math.Max(CellHeight, h) - 4), 4, 4);
                if (element is BranchElement selectedBranch && null == EditCursor?.Through)
                {
                    // Handles at the branch's ends, to drag along the wire.
                    foreach (bool atRight in new[] { false, true })
                    {
                        var handle = new Rect((atRight ? x + w : x) - 5, y + WireY - 5, 10, 10);
                        context.DrawRectangle(Selection, null, handle, 2, 2);
                        hits.Add(new BranchEndHit(handle, drawingRung, selectedBranch, atRight));
                    }
                }
            }
            x += w;
        }
        return x;
    }

    private void AddInsert(List<RungElement> series, int index, double x, double mid, double width)
    {
        var area = new Rect(x, mid - 9, width, 18);
        hits.Add(new InsertHit(area, drawingRung, series, index));
        if (null != EditCursor && null == EditCursor.Element && ReferenceEquals(EditCursor.Series, series) && EditCursor.Index == index)
        {
            context!.FillRectangle(Selection, new Rect(x + 1, mid - 8, 5, 16));
        }
    }

    private bool IsSelected(RungElement element) => EditCursor is { Element: not null } cursor && cursor.Selected.Contains(element);

    private void DrawBranch(DrawingContext context, BranchElement branch, double x, double y, double width)
    {
        double legY = y;
        double lastLegY = y;
        foreach (var leg in branch.Legs)
        {
            var (_, h) = MeasureSeries(leg);
            context.DrawLine(WirePen, new Point(x, legY + WireY), new Point(x + BranchInset, legY + WireY));
            DrawSeries(context, leg, x + BranchInset, x + width, legY, topLevel: false);
            lastLegY = legY;
            legY += h;
        }
        context.DrawLine(WirePen, new Point(x, y + WireY), new Point(x, lastLegY + WireY));
        context.DrawLine(WirePen, new Point(x + width, y + WireY), new Point(x + width, lastLegY + WireY));
    }

    /// <summary>Studio 5000's mark of a true instruction: a green bar on the wire on each side of it.</summary>
    private static void DrawTrueBars(DrawingContext context, double leftEdge, double rightEdge, double mid, double length = BarLength)
    {
        context.FillRectangle(Live, new Rect(leftEdge - length - 2, mid - BarThickness / 2, length, BarThickness));
        context.FillRectangle(Live, new Rect(rightEdge + 2, mid - BarThickness / 2, length, BarThickness));
    }

    private void DrawInstruction(DrawingContext context, InstructionElement element, double x, double y, double width)
    {
        double mid = y + WireY;
        if (IsSymbol(element.Mnemonic))
        {
            DrawSymbol(context, element, x, y, width, mid);
        }
        else
        {
            DrawBox(context, element, x, y, width, mid);
        }
    }

    private void DrawSymbol(DrawingContext context, InstructionElement element, double x, double y, double width, double mid)
    {
        double cx = x + width / 2;
        bool contact = element.Mnemonic is "XIC" or "XIO" or "ONS" or "LBL" or "P_CONTACT" or "N_CONTACT";
        double half = contact ? 8 : 12;
        context.DrawLine(WirePen, new Point(x, mid), new Point(cx - half, mid));
        context.DrawLine(WirePen, new Point(cx + half, mid), new Point(x + width, mid));

        // The tag name, and for an alias the tag it stands for, in angle brackets on the line below.
        string operand = element.OperandTexts.Count > 0 ? element.OperandTexts[0] : "?";
        bool missing = "?" == operand && RungErrors.ContainsKey(Routine!.Rungs[drawingRung]);
        string? alias = AliasTarget(operand);
        var label = Text(operand, 12, missing ? ErrorBrush : Ink, Font, width - 4);
        double labelY = null == alias ? y + 12 : y + 3;
        context.DrawText(label, new Point(cx - label.Width / 2, labelY));
        if (null != alias)
        {
            var target = Text($"<{alias}>", 11, Faint, Font, width - 4);
            context.DrawText(target, new Point(cx - target.Width / 2, y + 17));
        }
        hits.Add(new OperandHit(new Rect(x + 2, y, width - 4, mid - y - 12), drawingRung, element, 0));

        if (Online && IsTrue(element))
        {
            DrawTrueBars(context, cx - half, cx + half, mid);
        }
        if (contact)
        {
            context.DrawLine(SymbolPen, new Point(cx - 8, mid - 11), new Point(cx - 8, mid + 11));
            context.DrawLine(SymbolPen, new Point(cx + 8, mid - 11), new Point(cx + 8, mid + 11));
            if ("XIO" == element.Mnemonic)
            {
                context.DrawLine(SymbolPen, new Point(cx - 6, mid + 9), new Point(cx + 6, mid - 9));
            }
            if (element.Mnemonic is "P_CONTACT" or "N_CONTACT")
            {
                var edge = Text(element.Mnemonic[..1], 11, Ink, Font);
                context.DrawText(edge, new Point(cx - edge.Width / 2, mid - edge.Height / 2));
            }
            if (element.Mnemonic is "ONS" or "LBL")
            {
                var name = Text(element.Mnemonic, 9, Ink, Font);
                context.DrawText(name, new Point(cx - name.Width / 2, mid + 12));
            }
            return;
        }
        if ("JMP" == element.Mnemonic)
        {
            var jmp = Text("JMP", 9, Ink, Font);
            context.DrawText(jmp, new Point(cx - jmp.Width / 2, mid + 14));
        }
        context.DrawGeometry(null, SymbolPen, Arc(cx - 4, mid, 11, left: true));
        context.DrawGeometry(null, SymbolPen, Arc(cx + 4, mid, 11, left: false));
        if ("REV_COIL" == element.Mnemonic)
        {
            context.DrawLine(SymbolPen, new Point(cx - 6, mid + 8), new Point(cx + 6, mid - 8));
        }
        string letter = element.Mnemonic switch { "OTL" => IsMicro ? "S" : "L", "OTU" => IsMicro ? "R" : "U", "P_COIL" => "P", "N_COIL" => "N", _ => "" };
        if (letter.Length > 0)
        {
            var t = Text(letter, 11, Ink, Font);
            context.DrawText(t, new Point(cx - t.Width / 2, mid - t.Height / 2));
        }
    }

    private void DrawBox(DrawingContext context, InstructionElement element, double x, double y, double width, double mid)
    {
        double left = x + BoxLead;
        double top = BoxTop(y);
        var display = DisplayRows(element);
        // The wire meets the first row, so a box without operands has one too, with the instruction's name.
        int rows = element.OperandTexts.Count + display.Length;
        double height = BoxHeader + BoxRow * Math.Max(1, rows) + 4;
        var bits = StatusBits(element.Mnemonic);
        context.DrawLine(WirePen, new Point(x, mid), new Point(left, mid));
        context.FillRectangle(BoxFill, new Rect(left, top, BoxWidth, height));
        context.FillRectangle(BoxHeaderFill, new Rect(left, top, BoxWidth, BoxHeader));
        context.DrawRectangle(null, BoxPen, new Rect(left, top, BoxWidth, height));
        var title = Text(Find(element.Mnemonic)?.BoxTitle ?? element.Mnemonic, 12, Ink, Bold);
        context.DrawText(title, new Point(left + 6, top + (BoxHeader - title.Height) / 2));
        if (0 == rows)
        {
            var what = Text(Find(element.Mnemonic)?.Title ?? "", 11, Faint, Font, BoxWidth - 12);
            context.DrawText(what, new Point(left + 6, top + BoxHeader + (BoxRow - what.Height) / 2));
        }
        var labels = OperandLabels(element);
        for (int i = 0; i < element.OperandTexts.Count; ++i)
        {
            double rowY = top + BoxHeader + BoxRow * i;
            var name = Text(labels[i], 11, Faint, Font);
            context.DrawText(name, new Point(left + 6, rowY + (BoxRow - name.Height) / 2));
            string value = DisplayValue(element, i);
            var text = Text(value, 12, "?" == element.OperandTexts[i] ? ErrorBrush : Ink, Font, BoxWidth - 78);
            context.DrawText(text, new Point(left + BoxWidth - 8 - text.Width, rowY + (BoxRow - text.Height) / 2));
            hits.Add(new OperandHit(new Rect(left + 70, rowY, BoxWidth - 72, BoxRow), drawingRung, element, i));
        }
        for (int i = 0; i < display.Length; ++i)
        {
            double rowY = top + BoxHeader + BoxRow * (element.OperandTexts.Count + i);
            var name = Text(display[i].Label, 11, Faint, Font);
            context.DrawText(name, new Point(left + 6, rowY + (BoxRow - name.Height) / 2));
            if (IsMicro)
            {
                hits.Add(new OperandHit(new Rect(left + 70, rowY, BoxWidth - 72, BoxRow), drawingRung, element, element.OperandTexts.Count + i));
            }
            var text = Text(display[i].Value, 12, Ink, Font, BoxWidth - 78);
            context.DrawText(text, new Point(left + BoxWidth - 8 - text.Width, rowY + (BoxRow - text.Height) / 2));
        }
        double boxRight = left + BoxWidth;
        if (0 == bits.Length)
        {
            // A box without status bits: its wire continues from its right side, and when it is true (a condition
            // that passes, or an output whose rung is true) it is marked as Studio 5000 marks a true instruction.
            context.DrawLine(WirePen, new Point(boxRight, mid), new Point(x + width, mid));
            bool output = Find(element.Mnemonic)?.IsOutput ?? false;
            if (Online && (output ? element.LastIn : element.LastOut))
            {
                DrawTrueBars(context, left, boxRight, mid, BoxLead - 4);
            }
            return;
        }
        // Status bits on short wires at the right of the box, one per row; the rung's wire continues from the first.
        for (int i = 0; i < bits.Length; ++i)
        {
            double rowMid = top + BoxHeader + BoxRow * i + BoxRow / 2;
            var label = Text(bits[i], 10, Faint, Font);
            double labelX = boxRight + 14;
            context.DrawLine(WirePen, new Point(boxRight, rowMid), new Point(labelX - 2, rowMid));
            double after = labelX + Math.Max(label.Width, 14) + 2;
            context.DrawLine(WirePen, new Point(after, rowMid), new Point(0 == i ? x + width : after + 10, rowMid));
            context.FillRectangle(Brushes.White, new Rect(labelX - 1, rowMid - label.Height / 2, label.Width + 2, label.Height));
            context.DrawText(label, new Point(labelX, rowMid - label.Height / 2));
            if (Online && BitValue(element, bits[i]))
            {
                context.FillRectangle(Live, new Rect(boxRight + 2, rowMid - BarThickness / 2, 9, BarThickness));
                context.FillRectangle(Live, new Rect(after + 1, rowMid - BarThickness / 2, 9, BarThickness));
            }
        }
    }

    private static Geometry Arc(double cx, double cy, double r, bool left)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.BeginFigure(new Point(cx, cy - r), false);
        g.ArcTo(new Point(cx, cy + r), new Size(r * 0.7, r), 0, false, left ? SweepDirection.CounterClockwise : SweepDirection.Clockwise);
        g.EndFigure(false);
        return geometry;
    }

    /// <summary>
    /// Whether Studio 5000 would show a contact or coil as true: a contact whose bit makes it pass (XIC on, XIO off),
    /// a coil whose bit is on, a one-shot whose output went true this scan.
    /// </summary>
    private bool IsTrue(InstructionElement element)
    {
        try
        {
            bool bit = Resolve(element.OperandTexts[0])?.GetBool() ?? false;
            return element.Mnemonic switch
            {
                "XIO" => !bit,
                "ONS" or "P_CONTACT" or "N_CONTACT" => element.LastOut,
                _ => bit,
            };
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>For an operand that starts with an alias tag, the reference it stands for (Local:1:I.Data.0).</summary>
    private string? AliasTarget(string text)
    {
        if (null == Controller)
        {
            return null;
        }
        int split = text.IndexOfAny(['.', '[']);
        string name = split < 0 ? text : text[..split];
        string? target = Program?.Tags.FindAlias(name) ?? Controller.Tags.FindAlias(name);
        return null == target ? null : target + (split < 0 ? "" : text[split..]);
    }

    private DataRef? Resolve(string text)
    {
        if (null == Controller)
        {
            return null;
        }
        try
        {
            var operand = Operand.Parse(text);
            return operand.IsConstant ? null : operand.Resolve(Program?.Tags, Controller.Tags);
        }
        catch (OperandException)
        {
            return null;
        }
    }

    private string DisplayValue(InstructionElement element, int index)
    {
        string text = element.OperandTexts[index];
        // Pseudo-operands (a timer's preset and accumulator, a sequencer's length and position) show the structure's
        // live values.
        foreach (var (structureIndex, operand, memberName) in (Find(element.Mnemonic)?.AllPseudoOperands ?? []).SelectMany(set => set.Members.Select(m => (set.Structure, m.Operand, m.Member))))
        {
            if (operand == index && structureIndex < element.OperandTexts.Count)
            {
                var member = Resolve(element.OperandTexts[structureIndex])?.Member(memberName);
                return member?.GetInteger().ToString(CultureInfo.InvariantCulture) ?? text;
            }
        }
        if (Find(element.Mnemonic)?.OperandsFor(element.OperandTexts).ElementAtOrDefault(index)
            is OperandKind.Mode or OperandKind.SystemName or OperandKind.Routine or OperandKind.OutputTag or OperandKind.TaskName)
        {
            return text; // a name that is not a tag's
        }
        var place = Resolve(text);
        if (place is { IsString: true })
        {
            return $"{text}  {place.Value.Format()}";
        }
        if (null == place || place.Value.Type is StructType)
        {
            return text;
        }
        string value = place.Value.IsTime ? place.Value.Format() : place.Value.IsReal
            ? place.Value.GetReal().ToString("G7", CultureInfo.InvariantCulture)
            : place.Value.GetInteger().ToString(CultureInfo.InvariantCulture);
        return $"{text}  {value}";
    }

    private bool BitValue(InstructionElement element, string bit)
    {
        int structureIndex = Math.Max(0, Find(element.Mnemonic)?.PseudoOperands.Structure ?? 0);
        var structure = Resolve(element.OperandTexts.Count > structureIndex ? element.OperandTexts[structureIndex] : "");
        return structure?.Member(bit)?.GetBool() ?? false;
    }

    private string[] OperandLabels(InstructionElement element)
    {
        int count = element.OperandTexts.Count;
        if (Find(element.Mnemonic)?.OperandLabels is { } own)
        {
            return [.. Enumerable.Range(0, count).Select(i => i < own.Length ? own[i] : (Find(element.Mnemonic) as Core.Micro800.MicroInstruction)?.LabelFor(i) ?? $"Operand {i + 1}")];
        }
        if ("JSR" == element.Mnemonic)
        {
            int inputs = Math.Max(0, Jsr.InputCount(element.OperandTexts));
            return Enumerable.Range(0, count).Select(i => i switch
            {
                0 => "Routine Name",
                1 => "Input Count",
                _ when i < 2 + inputs => "Input Par",
                _ => "Return Par",
            }).ToArray();
        }
        string[] labels = element.Mnemonic switch
        {
            "TON" or "TOF" or "RTO" => ["Timer", "Preset", "Accum"],
            "CTU" or "CTD" => ["Counter", "Preset", "Accum"],
            "MOVE" or "ABS" or "NEG" or "SQRT" or "SIN" or "COS" or "TAN" or "ASIN" or "ACOS" or "ATAN" or "LN" or "LOG"
                or "NOT" or "TRUNC" or "TO_BCD" or "BCD_TO" => ["Source", "Dest"],
            "ADD" or "SUB" or "MUL" or "DIV" or "MOD" or "AND" or "OR" or "XOR" => ["Source A", "Source B", "Dest"],
            "MVM" => ["Source", "Mask", "Dest"],
            "BTD" => ["Source", "Source Bit", "Dest", "Dest Bit", "Length"],
            "COP" or "CPS" or "FLL" => ["Source", "Dest", "Length"],
            "SWPB" => ["Source", "Order Mode", "Dest"],
            "SIZE" => ["Source", "Dim. To Vary", "Size"],
            "AVE" or "STD" => ["Array", "Dim. To Vary", "Dest", "Control", "Length", "Position"],
            "SRT" => ["Array", "Dim. To Vary", "Control", "Length", "Position"],
            "BSL" or "BSR" => ["Array", "Control", "Source Bit", "Length"],
            "SQI" => ["Array", "Mask", "Source", "Control", "Length", "Position"],
            "SQO" => ["Array", "Mask", "Dest", "Control", "Length", "Position"],
            "SQL" => ["Array", "Source", "Control", "Length", "Position"],
            "PID" => ["PID", "Process Variable", "Tieback", "Control Variable", "PID Master Loop", "Inhold Bit", "Inhold Value"],
            "FFL" => ["Source", "FIFO", "Control", "Length", "Position"],
            "FFU" => ["FIFO", "Dest", "Control", "Length", "Position"],
            "LFL" => ["Source", "LIFO", "Control", "Length", "Position"],
            "LFU" => ["LIFO", "Dest", "Control", "Length", "Position"],
            "EXPT" => ["Source X", "Source Y", "Dest"],
            "EQ" or "NE" or "LT" or "LE" or "GT" or "GE" => ["Source A", "Source B"],
            "LIMIT" => ["Low Limit", "Test", "High Limit"],
            "MEQ" => ["Source", "Mask", "Compare"],
            "FAL" => ["Control", "Length", "Position", "Mode", "Dest", "Expression"],
            "FSC" => ["Control", "Length", "Position", "Mode", "Expression"],
            "FOR" => ["Routine Name", "Index", "Initial Value", "Terminal Value", "Step Size"],
            "IOT" => ["Update Tag"],
            "GSV" => ["Class Name", "Instance Name", "Attribute Name", "Dest"],
            "SSV" => ["Class Name", "Instance Name", "Attribute Name", "Source"],
            "DTOS" or "RTOS" or "STOD" or "STOR" or "UPPER" or "LOWER" => ["Source", "Dest"],
            "CONCAT" => ["Source A", "Source B", "Dest"],
            "MID" or "DELETE" => ["Source", "Quantity", "Start", "Dest"],
            "INSERT" => ["Source A", "Source B", "Start", "Dest"],
            "FIND" => ["Source", "Search", "Start", "Result"],
            "CPT" => ["Dest", "Expression"],
            "CMP" => ["Expression"],
            "OSR" or "OSF" => ["Storage Bit", "Output Bit"],
            "RES" => ["Structure"],
            "CLR" => ["Dest"],
            "SBR" => [.. Enumerable.Repeat("Input Par", count)],
            "RET" => [.. Enumerable.Repeat("Return Par", count)],
            "EVENT" => ["Task"],
            var name => Find(name) is AddOnInstruction addOn ? [.. addOn.Labels] : [],
        };
        return Enumerable.Range(0, count).Select(i => i < labels.Length ? labels[i] : $"Operand {i + 1}").ToArray();
    }

    /// <summary>
    /// The rows a box shows below its operands that are not operands: PID's Setpoint, Process Variable, and Output %,
    /// which Studio 5000 shows from the PID tag (1756-RM018: display only). Each shows "0.0" offline.
    /// </summary>
    private int DisplayRowCount(InstructionElement element) => "PID" == element.Mnemonic ? 3 : Shown(element).Length;

    /// <summary>The outputs of a Micro800 block that do not go to a variable, with their labels.</summary>
    private (string Label, string Member)[] Shown(InstructionElement element) =>
        Find(element.Mnemonic) is { ShownMembers.Length: > 0 } block ? block.ShownMembers[Math.Clamp(element.OperandTexts.Count - block.Operands.Length, 0, block.ShownMembers.Length)..] : [];

    private (string Label, string Value)[] DisplayRows(InstructionElement element)
    {
        if (Shown(element) is { Length: > 0 } members)
        {
            var instance = Resolve(element.OperandTexts.ElementAtOrDefault(0) ?? "");
            return [.. members.Select(m => (m.Label, instance?.Member(m.Member)?.Format() ?? ""))];
        }
        if (0 == DisplayRowCount(element))
        {
            return [];
        }
        var pid = Resolve(element.OperandTexts.Count > 0 ? element.OperandTexts[0] : "");
        string Value(string member) => (pid?.Type == StructType.Pid ? pid.Value.Member(member)!.Value.GetReal() : 0)
            .ToString("0.0###", CultureInfo.InvariantCulture);
        return [("Setpoint", Value("SP")), ("Process Variable", Value("PV")), ("Output %", Value("OUT"))];
    }

    private string[] StatusBits(string mnemonic) => IsMicro ? [] : mnemonic switch
    {
        "TON" or "TOF" or "RTO" => ["EN", "DN"],
        "CTU" => ["CU", "DN"],
        "CTD" => ["CD", "DN"],
        "BSL" or "BSR" or "SQO" or "SQL" => ["EN", "DN"],
        "FFL" or "LFL" => ["EN", "DN", "EM"],
        "AVE" or "STD" or "SRT" or "FAL" or "FSC" => ["EN", "DN", "ER"],
        "FBC" or "DDT" => ["EN", "DN", "FD", "IN", "ER"],
        "ALMD" => ["InAlarm", "Acked"],
        "ALMA" => ["HHInAlarm", "HInAlarm", "LInAlarm", "LLInAlarm"],
        "FFU" or "LFU" => ["EU", "DN", "EM"],
        _ => [],
    };

    private static FormattedText Text(string text, double size, IBrush brush, Typeface typeface, double maxWidth = 0, int maxLines = 1)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, brush);
        if (maxWidth > 0)
        {
            formatted.MaxTextWidth = maxWidth;
            formatted.Trimming = TextTrimming.CharacterEllipsis;
            formatted.MaxLineCount = maxLines;
        }
        return formatted;
    }
}
