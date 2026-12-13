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
/// shows them online.
/// </summary>
public sealed class LadderView : Control
{
    private const double Gutter = 48;
    private const double Rail = 3;
    private const double CellWidth = 112;
    private const double CellHeight = 58;
    private const double BoxWidth = 190;
    private const double WireY = 32;
    private const double BranchInset = 14;
    private const double RungGap = 18;
    private const double CommentLine = 16;

    private static readonly Typeface Font = new("Inter");
    private static readonly Typeface Mono = new("Consolas, Menlo, monospace");
    private static readonly IBrush Ink = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
    private static readonly IBrush Faint = new SolidColorBrush(Color.FromRgb(0x70, 0x70, 0x70));
    private static readonly IBrush Live = new SolidColorBrush(Color.FromRgb(0x10, 0xA0, 0x10));
    private static readonly IBrush LiveFill = new SolidColorBrush(Color.FromArgb(0x40, 0x30, 0xD0, 0x30));
    private static readonly IBrush SelectedFill = new SolidColorBrush(Color.FromArgb(0x30, 0x30, 0x70, 0xE0));
    private static readonly IBrush CommentFill = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xE8));
    private static readonly IPen InkPen = new Pen(Ink, 1.5);
    private static readonly IPen LivePen = new Pen(Live, 3);
    private static readonly IPen RailPen = new Pen(Ink, Rail);

    private readonly List<(double Top, double Bottom)> rungBounds = [];

    public Controller? Controller { get; set; }

    public Core.Program? Program { get; set; }

    public Routine? Routine { get; set; }

    /// <summary>The selected rung, or -1.</summary>
    public int SelectedRung { get; set; } = -1;

    public event Action<int>? RungClicked;

    private bool Online => ControllerMode.Run == Controller?.Mode;

    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 20;
        double width = 600;
        foreach (var rung in Routine?.Rungs ?? [])
        {
            var (w, h) = MeasureSeries(rung.Elements);
            height += CommentHeight(rung) + Math.Max(h, CellHeight) + RungGap;
            width = Math.Max(width, Gutter + w + 80);
        }
        return new Size(width, height + 60);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        double y = e.GetPosition(this).Y;
        int index = rungBounds.FindIndex(bounds => y >= bounds.Top && y < bounds.Bottom);
        RungClicked?.Invoke(index);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.White, new Rect(Bounds.Size));
        rungBounds.Clear();
        if (null == Routine)
        {
            return;
        }
        double right = Math.Max(Bounds.Width - 20, 600);
        double y = 14;
        for (int i = 0; i < Routine.Rungs.Count; ++i)
        {
            var rung = Routine.Rungs[i];
            var (_, h) = MeasureSeries(rung.Elements);
            double commentHeight = CommentHeight(rung);
            double height = commentHeight + Math.Max(h, CellHeight);
            if (i == SelectedRung)
            {
                context.FillRectangle(SelectedFill, new Rect(0, y - 6, Bounds.Width, height + 12));
            }
            rungBounds.Add((y - RungGap / 2, y + height + RungGap / 2));
            if (commentHeight > 0)
            {
                var commentText = Text(rung.Comment, 12, Faint, Font, right - Gutter - 20);
                context.FillRectangle(CommentFill, new Rect(Gutter + 6, y, right - Gutter - 10, commentHeight - 6));
                context.DrawText(commentText, new Point(Gutter + 10, y + 2));
                y += commentHeight;
            }
            context.DrawText(Text(i.ToString(CultureInfo.InvariantCulture), 13, Ink, Font), new Point(10, y + WireY - 9));
            double railTop = y;
            double railBottom = y + Math.Max(h, CellHeight);
            context.DrawLine(Online ? new Pen(Live, Rail) : RailPen, new Point(Gutter, railTop), new Point(Gutter, railBottom));
            context.DrawLine(RailPen, new Point(right, railTop), new Point(right, railBottom));
            double end = DrawSeries(context, rung.Elements, Gutter, y, true);
            bool power = Online && (0 == rung.Elements.Count || rung.Elements[^1].LastOut);
            context.DrawLine(power ? LivePen : InkPen, new Point(end, y + WireY), new Point(right, y + WireY));
            y += Math.Max(h, CellHeight) + RungGap;
        }
        context.DrawText(Text("(End)", 12, Faint, Font), new Point(Gutter + 10, y));
    }

    private static double CommentHeight(Rung rung) =>
        string.IsNullOrWhiteSpace(rung.Comment) ? 0 : CommentLine * (1 + rung.Comment.Length / 110) + 10;

    // Layout ------------------------------------------------------------------------------------------------------

    private static (double Width, double Height) MeasureSeries(IReadOnlyList<RungElement> elements)
    {
        double width = 0;
        double height = CellHeight;
        foreach (var element in elements)
        {
            var (w, h) = Measure(element);
            width += w;
            height = Math.Max(height, h);
        }
        return (width, height);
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

    /// <summary>Draws elements in series from x; returns the x where the series ends.</summary>
    private double DrawSeries(DrawingContext context, IReadOnlyList<RungElement> elements, double x, double y, bool powerIn)
    {
        foreach (var element in elements)
        {
            var (w, _) = Measure(element);
            if (element is BranchElement branch)
            {
                DrawBranch(context, branch, x, y, w);
            }
            else
            {
                DrawInstruction(context, (InstructionElement)element, x, y, w);
            }
            x += w;
        }
        return x;
    }

    private void DrawBranch(DrawingContext context, BranchElement branch, double x, double y, double width)
    {
        double legY = y;
        double lastLegY = y;
        bool inPower = Online && branch.LastIn;
        bool outPower = Online && branch.LastOut;
        foreach (var leg in branch.Legs)
        {
            var (_, h) = MeasureSeries(leg);
            bool legIn = Online && (leg.Count > 0 ? leg[0].LastIn : branch.LastIn);
            bool legOut = Online && (leg.Count > 0 ? leg[^1].LastOut : branch.LastIn);
            context.DrawLine(legIn ? LivePen : InkPen, new Point(x, legY + WireY), new Point(x + BranchInset, legY + WireY));
            double end = DrawSeries(context, leg, x + BranchInset, legY, legIn);
            context.DrawLine(legOut ? LivePen : InkPen, new Point(end, legY + WireY), new Point(x + width, legY + WireY));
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
            var label = Text(operand, 11, Ink, Font, width - 4);
            context.DrawText(label, new Point(cx - label.Width / 2, y + 2));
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
                    var arcPen = pen;
                    context.DrawLine(InkPen, new Point(cx - 14, mid), new Point(cx - 10, mid));
                    context.DrawLine(InkPen, new Point(cx + 10, mid), new Point(cx + 14, mid));
                    context.DrawGeometry(null, arcPen, Arc(cx - 6, mid, 11, left: true));
                    context.DrawGeometry(null, arcPen, Arc(cx + 6, mid, 11, left: false));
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
            context.DrawText(Text(value, 11, Ink, Mono, boxWidth - 70), new Point(left + 66, rowY - 1));
        }
        var bits = StatusBits(element.Mnemonic);
        for (int i = 0; i < bits.Length; ++i)
        {
            double by = top + 4 + 15 * i;
            bool set = BitValue(element, bits[i]);
            var t = Text($"-({bits[i]})", 10, set && Online ? Live : Ink, Font);
            if (set && Online)
            {
                context.FillRectangle(LiveFill, new Rect(left + boxWidth + 2, by, t.Width + 2, t.Height));
            }
            context.DrawText(t, new Point(left + boxWidth + 3, by));
        }
    }

    private static Geometry Arc(double cx, double cy, double r, bool left)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        double dx = left ? -1 : 1;
        g.BeginFigure(new Point(cx + dx * 0, cy - r), false);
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

    private static FormattedText Text(string text, double size, IBrush brush, Typeface typeface, double maxWidth = 0)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, brush);
        if (maxWidth > 0)
        {
            formatted.MaxTextWidth = maxWidth;
            formatted.Trimming = TextTrimming.CharacterEllipsis;
            formatted.MaxLineCount = text.Length > 110 ? 3 : 1;
        }
        return formatted;
    }
}
