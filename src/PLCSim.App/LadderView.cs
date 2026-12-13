// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.App;

/// <summary>
/// Draws a ladder routine in the style of Studio 5000's ladder editor: numbered rungs between power rails,
/// contacts and coils with their tag names above, and boxes for other instructions with their operands and live
/// values. In Run, wires that carry power and instructions whose condition is true are drawn green, as Studio 5000
/// shows them online. Clicking selects a rung, an instruction, a branch, or a place on a wire to insert at; clicking
/// an operand asks to edit it.
/// </summary>
public sealed class LadderView : Control
{
    private const double Gutter = 48;
    private const double Rail = 3;
    private const double Lead = 16;
    private const double CellWidth = 112;
    private const double CellHeight = 58;
    private const double BoxWidth = 190;
    private const double WireY = 32;
    private const double BranchInset = 16;
    private const double EmptyLeg = 40;
    private const double RungGap = 18;
    private const double CommentLine = 16;

    private static readonly Typeface Font = new("Inter");
    private static readonly Typeface Mono = new("Consolas, Menlo, monospace");
    private static readonly IBrush Ink = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
    private static readonly IBrush Faint = new SolidColorBrush(Color.FromRgb(0x70, 0x70, 0x70));
    private static readonly IBrush Live = new SolidColorBrush(Color.FromRgb(0x10, 0xA0, 0x10));
    private static readonly IBrush LiveFill = new SolidColorBrush(Color.FromArgb(0x40, 0x30, 0xD0, 0x30));
    private static readonly IBrush SelectedRungFill = new SolidColorBrush(Color.FromArgb(0x18, 0x30, 0x70, 0xE0));
    private static readonly IBrush Selection = new SolidColorBrush(Color.FromRgb(0x20, 0x60, 0xE0));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xD0, 0x20, 0x20));
    private static readonly IBrush CommentFill = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xE8));
    private static readonly IPen InkPen = new Pen(Ink, 1.5);
    private static readonly IPen LivePen = new Pen(Live, 3);
    private static readonly IPen RailPen = new Pen(Ink, Rail);
    private static readonly IPen SelectionPen = new Pen(Selection, 2);

    /// <summary>A place on the drawing that a click can select, with what it selects.</summary>
    private abstract record Hit(Rect Area);
    private sealed record OperandHit(Rect Area, int Rung, InstructionElement Element, int Index) : Hit(Area);
    private sealed record ElementHit(Rect Area, int Rung, RungElement Element) : Hit(Area);
    private sealed record InsertHit(Rect Area, int Rung, List<RungElement> Series, int Index) : Hit(Area);
    private sealed record RungHit(Rect Area, int Rung) : Hit(Area);

    private readonly List<Hit> hits = [];
    private int drawingRung;

    public LadderView()
    {
        Focusable = true;
    }

    public Controller? Controller { get; set; }

    public Core.Program? Program { get; set; }

    public Routine? Routine { get; set; }

    /// <summary>The selected rung, or -1.</summary>
    public int SelectedRung { get; set; } = -1;

    /// <summary>The selected element or insertion point on the selected rung, or null when the whole rung is selected.</summary>
    public LadderCursor? EditCursor { get; set; }

    /// <summary>Verification errors by rung, for the error marks in the margin.</summary>
    public Dictionary<Rung, List<string>> RungErrors { get; } = [];

    /// <summary>Raised when a click selects a rung (index), with the element or insertion point, if any.</summary>
    public event Action<int, LadderCursor?>? SelectionChanged;

    /// <summary>Raised when an operand is clicked: the instruction, the operand's index, and where it is drawn.</summary>
    public event Action<InstructionElement, int, Rect>? OperandClicked;

    private bool Online => ControllerMode.Run == Controller?.Mode;

    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 20;
        double width = 600;
        foreach (var rung in Routine?.Rungs ?? [])
        {
            var (w, h) = MeasureSeries(rung.Elements);
            height += CommentHeight(rung) + Math.Max(h, CellHeight) + RungGap;
            width = Math.Max(width, Gutter + Lead + w + 80);
        }
        return new Size(width, height + 60);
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
        hits.Clear();
        if (null == Routine)
        {
            return;
        }
        double right = Math.Max(Bounds.Width - 20, 600);
        double y = 14;
        for (int i = 0; i < Routine.Rungs.Count; ++i)
        {
            drawingRung = i;
            var rung = Routine.Rungs[i];
            var (_, h) = MeasureSeries(rung.Elements);
            double commentHeight = CommentHeight(rung);
            double height = commentHeight + Math.Max(h, CellHeight);
            var rungArea = new Rect(0, y - RungGap / 2, Bounds.Width, height + RungGap);
            hits.Add(new RungHit(rungArea, i));
            if (i == SelectedRung)
            {
                context.FillRectangle(SelectedRungFill, rungArea);
            }
            if (commentHeight > 0)
            {
                var commentText = Text(rung.Comment, 12, Faint, Font, right - Gutter - 20, 4);
                context.FillRectangle(CommentFill, new Rect(Gutter + 6, y, right - Gutter - 10, commentHeight - 6));
                context.DrawText(commentText, new Point(Gutter + 10, y + 2));
                y += commentHeight;
            }
            context.DrawText(Text(i.ToString(CultureInfo.InvariantCulture), 13, Ink, Font), new Point(10, y + WireY - 9));
            if (RungErrors.TryGetValue(rung, out var errors) && errors.Count > 0)
            {
                context.DrawText(Text("e", 15, ErrorBrush, Font), new Point(30, y + WireY - 11));
            }
            double railBottom = y + Math.Max(h, CellHeight);
            context.DrawLine(Online ? new Pen(Live, Rail) : RailPen, new Point(Gutter, y), new Point(Gutter, railBottom));
            context.DrawLine(RailPen, new Point(right, y), new Point(right, railBottom));
            DrawSeries(context, rung.Elements, Gutter, right, y, Online);
            y += Math.Max(h, CellHeight) + RungGap;
        }
        context.DrawText(Text("(End)", 12, Faint, Font), new Point(Gutter + 10, y));
    }

    private static double CommentHeight(Rung rung) =>
        string.IsNullOrWhiteSpace(rung.Comment) ? 0 : CommentLine * Math.Min(4, 1 + rung.Comment.Length / 110) + 10;

    // Layout ------------------------------------------------------------------------------------------------------

    /// <summary>The size of a series, including its lead-in wire and (for an empty series) room to click.</summary>
    private static (double Width, double Height) MeasureSeries(IReadOnlyList<RungElement> elements)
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

    private static (double Width, double Height) Measure(RungElement element)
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
        return IsSymbol(instruction.Mnemonic)
            ? (CellWidth, CellHeight)
            : (BoxWidth + 40, Math.Max(CellHeight, 34 + 18 * instruction.OperandTexts.Count + 8));
    }

    private static bool IsSymbol(string mnemonic) => mnemonic is "XIC" or "XIO" or "OTE" or "OTL" or "OTU" or "ONS";

    // Drawing -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Draws a series from x and its wire on to end (the right rail, or the end of a branch). Power is whether the
    /// series' start carries power. The lead-in wire at the start and the wire after the last element are places to
    /// click to insert there.
    /// </summary>
    private void DrawSeries(DrawingContext context, List<RungElement> elements, double x, double end, double y, bool power)
    {
        double mid = y + WireY;
        bool leadPower = power && (0 == elements.Count || elements[0].LastIn);
        context.DrawLine(leadPower ? LivePen : InkPen, new Point(x, mid), new Point(x + Lead, mid));
        AddInsert(elements, 0, x + 2, mid, Lead - 2);
        x += Lead;
        foreach (var element in elements)
        {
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
                context.DrawRectangle(null, SelectionPen, new Rect(x + 2, y + 1, w - 4, (element is BranchElement ? h : Math.Max(CellHeight, h)) - 4), 4, 4);
            }
            x += w;
        }
        bool tailPower = Online && (0 == elements.Count ? power : elements[^1].LastOut);
        context.DrawLine(tailPower ? LivePen : InkPen, new Point(x, mid), new Point(end, mid));
        AddInsert(elements, elements.Count, x, mid, Math.Max(12, Math.Min(end - x, 60)));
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

    private DrawingContext? context;

    private bool IsSelected(RungElement element) => ReferenceEquals(EditCursor?.Element, element);

    private void DrawBranch(DrawingContext context, BranchElement branch, double x, double y, double width)
    {
        double legY = y;
        double lastLegY = y;
        bool inPower = Online && branch.LastIn;
        bool outPower = Online && branch.LastOut;
        foreach (var leg in branch.Legs)
        {
            var (_, h) = MeasureSeries(leg);
            bool legIn = Online && branch.LastIn;
            context.DrawLine(legIn ? LivePen : InkPen, new Point(x, legY + WireY), new Point(x + BranchInset, legY + WireY));
            DrawSeries(context, leg, x + BranchInset, x + width, legY, legIn);
            lastLegY = legY;
            legY += h;
        }
        context.DrawLine(inPower ? LivePen : InkPen, new Point(x, y + WireY), new Point(x, lastLegY + WireY));
        context.DrawLine(outPower ? LivePen : InkPen, new Point(x + width, y + WireY), new Point(x + width, lastLegY + WireY));
    }

    private void DrawInstruction(DrawingContext context, InstructionElement element, double x, double y, double width)
    {
        bool inPower = Online && element.LastIn;
        bool outPower = Online && element.LastOut;
        double mid = y + WireY;
        if (IsSymbol(element.Mnemonic))
        {
            bool on = Online && IsTrue(element);
            double cx = x + width / 2;
            context.DrawLine(inPower ? LivePen : InkPen, new Point(x, mid), new Point(cx - 14, mid));
            context.DrawLine(outPower ? LivePen : InkPen, new Point(cx + 14, mid), new Point(x + width, mid));
            string operand = element.OperandTexts.Count > 0 ? element.OperandTexts[0] : "?";
            var label = Text(operand, 11, RungErrors.ContainsKey(Routine!.Rungs[drawingRung]) && "?" == operand ? ErrorBrush : Ink, Font, width - 4);
            var labelArea = new Rect(x + 2, y, width - 4, 18);
            context.DrawText(label, new Point(cx - label.Width / 2, y + 2));
            hits.Add(new OperandHit(labelArea, drawingRung, element, 0));
            var pen = on ? LivePen : InkPen;
            if (on)
            {
                context.FillRectangle(LiveFill, new Rect(cx - 14, mid - 12, 28, 24));
            }
            switch (element.Mnemonic)
            {
                case "XIC":
                case "XIO":
                case "ONS":
                    context.DrawLine(pen, new Point(cx - 8, mid - 12), new Point(cx - 8, mid + 12));
                    context.DrawLine(pen, new Point(cx + 8, mid - 12), new Point(cx + 8, mid + 12));
                    context.DrawLine(InkPen, new Point(cx - 14, mid), new Point(cx - 8, mid));
                    context.DrawLine(InkPen, new Point(cx + 8, mid), new Point(cx + 14, mid));
                    if ("XIO" == element.Mnemonic)
                    {
                        context.DrawLine(pen, new Point(cx - 6, mid + 10), new Point(cx + 6, mid - 10));
                    }
                    if ("ONS" == element.Mnemonic)
                    {
                        var ons = Text("ONS", 9, Ink, Font);
                        context.DrawText(ons, new Point(cx - ons.Width / 2, mid + 13));
                    }
                    break;
                default:
                    context.DrawLine(InkPen, new Point(cx - 14, mid), new Point(cx - 10, mid));
                    context.DrawLine(InkPen, new Point(cx + 10, mid), new Point(cx + 14, mid));
                    context.DrawGeometry(null, pen, Arc(cx - 6, mid, 11, left: true));
                    context.DrawGeometry(null, pen, Arc(cx + 6, mid, 11, left: false));
                    string letter = element.Mnemonic switch { "OTL" => "L", "OTU" => "U", _ => "" };
                    if (letter.Length > 0)
                    {
                        var t = Text(letter, 12, Ink, Font);
                        context.DrawText(t, new Point(cx - t.Width / 2, mid - t.Height / 2));
                    }
                    break;
            }
            return;
        }
        // A box instruction.
        double left = x + 16;
        double boxWidth = BoxWidth - 30;
        double top = y + 6;
        double height = 26 + 18 * element.OperandTexts.Count;
        context.DrawLine(inPower ? LivePen : InkPen, new Point(x, mid), new Point(left, mid));
        context.DrawLine(outPower ? LivePen : InkPen, new Point(left + boxWidth, mid), new Point(x + width, mid));
        context.DrawRectangle(Online && element.LastIn ? LiveFill : Brushes.White, InkPen, new Rect(left, top, boxWidth, height));
        var title = Text($"{element.Mnemonic}  {Title(element.Mnemonic)}", 11, Ink, Font, boxWidth - 6);
        context.DrawText(title, new Point(left + 4, top + 3));
        var labels = OperandLabels(element.Mnemonic, element.OperandTexts.Count);
        for (int i = 0; i < element.OperandTexts.Count; ++i)
        {
            double rowY = top + 22 + 18 * i;
            context.DrawText(Text(labels[i], 10, Faint, Font), new Point(left + 4, rowY));
            string value = DisplayValue(element, i);
            context.DrawText(Text(value, 11, "?" == element.OperandTexts[i] ? ErrorBrush : Ink, Mono, boxWidth - 70), new Point(left + 66, rowY - 1));
            hits.Add(new OperandHit(new Rect(left + 62, rowY - 2, boxWidth - 64, 18), drawingRung, element, i));
        }
        var bits = StatusBits(element.Mnemonic);
        for (int i = 0; i < bits.Length; ++i)
        {
            // The first status bit sits above the rung wire and the second below it, so neither covers the wire.
            double by = 0 == i ? mid - 15 : mid + 3;
            bool set = BitValue(element, bits[i]);
            var t = Text($"({bits[i]})", 10, set && Online ? Live : Ink, Font);
            if (set && Online)
            {
                context.FillRectangle(LiveFill, new Rect(left + boxWidth + 4, by, t.Width + 2, t.Height));
            }
            context.DrawText(t, new Point(left + boxWidth + 5, by));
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

    private bool IsTrue(InstructionElement element)
    {
        try
        {
            bool bit = Resolve(element.OperandTexts[0])?.GetBool() ?? false;
            return element.Mnemonic switch
            {
                "XIO" => !bit,
                "ONS" => element.LastOut,
                _ => bit,
            };
        }
        catch (InvalidOperationException)
        {
            return false;
        }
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
        // Timer and counter presets and accumulators show the tag's live values.
        if (element.Mnemonic is "TON" or "TOF" or "RTO" or "CTU" or "CTD" && index > 0)
        {
            var structure = Resolve(element.OperandTexts[0]);
            var member = structure?.Member(1 == index ? "PRE" : "ACC");
            return member?.GetInteger().ToString(CultureInfo.InvariantCulture) ?? text;
        }
        var place = Resolve(text);
        if (null == place || place.Value.Type is StructType)
        {
            return text;
        }
        string value = place.Value.IsReal
            ? place.Value.GetReal().ToString("G7", CultureInfo.InvariantCulture)
            : place.Value.GetInteger().ToString(CultureInfo.InvariantCulture);
        return $"{text}  {value}";
    }

    private bool BitValue(InstructionElement element, string bit)
    {
        var structure = Resolve(element.OperandTexts.Count > 0 ? element.OperandTexts[0] : "");
        return structure?.Member(bit)?.GetBool() ?? false;
    }

    private static string Title(string mnemonic) =>
        Core.Instructions.InstructionSet.Find(mnemonic)?.Title ?? "(unknown)";

    private static string[] OperandLabels(string mnemonic, int count)
    {
        string[] labels = mnemonic switch
        {
            "TON" or "TOF" or "RTO" => ["Timer", "Preset", "Accum"],
            "CTU" or "CTD" => ["Counter", "Preset", "Accum"],
            "MOV" => ["Source", "Dest"],
            "ADD" or "SUB" or "MUL" or "DIV" => ["Source A", "Source B", "Dest"],
            "EQU" or "NEQ" or "LES" or "LEQ" or "GRT" or "GEQ" => ["Source A", "Source B"],
            "LIM" => ["Low Limit", "Test", "High Limit"],
            "OSR" or "OSF" => ["Storage Bit", "Output Bit"],
            "RES" => ["Structure"],
            "CLR" => ["Dest"],
            _ => [],
        };
        return Enumerable.Range(0, count).Select(i => i < labels.Length ? labels[i] : $"Operand {i + 1}").ToArray();
    }

    private static string[] StatusBits(string mnemonic) => mnemonic switch
    {
        "TON" or "TOF" or "RTO" => ["EN", "DN"],
        "CTU" => ["CU", "DN"],
        "CTD" => ["CD", "DN"],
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
