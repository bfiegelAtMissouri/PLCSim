// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.IO;
using PLCSim.Core.Station;

namespace PLCSim.App;

/// <summary>
/// The lab station as students see it: the frame's panels across the top (DC relay, indicator stand, operator
/// panel, motor, analog panel, and the controller bay with the CompactLogix and its I/O LEDs), and the desk modules
/// below. Press pushbuttons (held while the mouse button is down), click selector and toggle switches, and turn
/// knobs with the scroll wheel. To patch a lead, click a jack and then another; right-click a lead to remove it.
/// </summary>
public sealed class StationView : Control
{
    private const double DesignWidth = 1500;
    private const double DesignHeight = 560;

    private static readonly Typeface Font = new("Inter");
    private static readonly IBrush PanelFill = new SolidColorBrush(Color.FromRgb(0x5C, 0x63, 0x75));
    private static readonly IBrush FrameFill = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2E));
    private static readonly IBrush DeskFill = new SolidColorBrush(Color.FromRgb(0xEE, 0xEC, 0xE6));
    private static readonly IBrush LabelYellow = new SolidColorBrush(Color.FromRgb(0xF2, 0xE0, 0x20));
    private static readonly IBrush ControllerFill = new SolidColorBrush(Color.FromRgb(0xDD, 0xDE, 0xDA));
    private static readonly IBrush BoxBlue = new SolidColorBrush(Color.FromRgb(0x2C, 0x4E, 0x86));
    private static readonly IBrush LedOff = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x96));
    private static readonly IBrush LedGreen = new SolidColorBrush(Color.FromRgb(0x30, 0xE0, 0x40));
    private static readonly IBrush LedAmber = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x20));
    private static readonly IBrush LedRed = new SolidColorBrush(Color.FromRgb(0xFF, 0x30, 0x20));
    private static readonly IPen Outline = new Pen(Brushes.Black, 1);
    private static readonly IPen ThinGray = new Pen(Brushes.Gray, 1);
    private static readonly Color[] LeadColors =
    [
        Color.FromRgb(0xD0, 0x20, 0x20), Color.FromRgb(0x20, 0x20, 0x20), Color.FromRgb(0x20, 0x50, 0xD0),
        Color.FromRgb(0xE0, 0xB0, 0x10), Color.FromRgb(0x20, 0x90, 0x30),
    ];

    private abstract record Hit(Rect Area);
    private sealed record JackHit(Rect Area, Terminal Terminal) : Hit(Area);
    private sealed record SwitchHit(Rect Area, Switch Switch) : Hit(Area);
    private sealed record FixtureSwitchHit(Rect Area, Fixture Fixture) : Hit(Area);
    private sealed record KnobHit(Rect Area, Fixture Fixture) : Hit(Area);

    private readonly List<Hit> hits = [];
    private readonly Dictionary<Terminal, Point> jackPositions = [];
    private Terminal? pending;
    private Switch? held;
    private Point pointer;
    private double motorAngle;
    private DrawingContext? dc;

    public StationView()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public Station? Station { get; set; }

    public Controller? Controller { get; set; }

    /// <summary>Raised when the user changes something that the circuit must be solved again for.</summary>
    public event Action? Changed;

    /// <summary>Raised with a short message for the status line (a lead added, a short circuit).</summary>
    public event Action<string>? Message;

    /// <summary>Moves the motor disc on by the time since the last frame.</summary>
    public void Animate(double seconds)
    {
        if (Station?.Parts.OfType<Fixture>().FirstOrDefault(f => "MOTOR" == f.Id) is { On: true } motor && HasPower)
        {
            motorAngle = (motorAngle + seconds * 360 * 1.5 * motor.Knob) % 360;
        }
    }

    /// <summary>Whether the station's power switch is on.</summary>
    private bool HasPower => true == Controller?.IsPowered;

    private double Scale => Math.Min(Bounds.Width / DesignWidth, Bounds.Height / DesignHeight);

    /// <summary>Takes the space it is given; the drawing is scaled to fit and centered across it.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? DesignWidth * 0.75 : availableSize.Width;
        double height = double.IsInfinity(availableSize.Height) ? width * DesignHeight / DesignWidth : availableSize.Height;
        return new Size(width, height);
    }

    /// <summary>The left edge of the drawing, which is centered when the view is wider than the drawing.</summary>
    private double OffsetX => Math.Max(0, (Bounds.Width - DesignWidth * Scale) / 2);

    private Point ToDesign(Point p) => new((p.X - OffsetX) / Scale, p.Y / Scale);

    private Hit? HitAt(Point design) =>
        hits.Where(h => h.Area.Contains(design)).OrderBy(h => h.Area.Width * h.Area.Height).FirstOrDefault();

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (null == Station)
        {
            return;
        }
        var point = ToDesign(e.GetPosition(this));
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            RemoveLeadAt(point);
            return;
        }
        switch (HitAt(point))
        {
            case JackHit jack:
                ClickJack(jack.Terminal);
                break;
            case SwitchHit { Switch.Kind: SwitchKind.Pushbutton } button:
                held = button.Switch;
                held.Actuated = true;
                e.Pointer.Capture(this);
                Changed?.Invoke();
                break;
            case SwitchHit toggle:
                toggle.Switch.Actuated = !toggle.Switch.Actuated;
                Changed?.Invoke();
                break;
            case FixtureSwitchHit fixture:
                fixture.Fixture.On = !fixture.Fixture.On;
                Changed?.Invoke();
                break;
            default:
                pending = null;
                break;
        }
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (null != held)
        {
            held.Actuated = false;
            held = null;
            e.Pointer.Capture(null);
            Changed?.Invoke();
            InvalidateVisual();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        pointer = ToDesign(e.GetPosition(this));
        if (null != pending)
        {
            InvalidateVisual();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (HitAt(ToDesign(e.GetPosition(this))) is KnobHit knob)
        {
            knob.Fixture.Knob = Math.Clamp(knob.Fixture.Knob + 0.05 * Math.Sign(e.Delta.Y), 0, 1);
            Changed?.Invoke();
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Key.Escape == e.Key && null != pending)
        {
            pending = null;
            InvalidateVisual();
            e.Handled = true;
        }
    }

    private void ClickJack(Terminal terminal)
    {
        if (null == pending)
        {
            pending = terminal;
            Message?.Invoke($"Patching from {Describe(terminal)}: click another jack (Esc cancels).");
            return;
        }
        if (!ReferenceEquals(pending, terminal))
        {
            Station!.Patch(pending, terminal);
            Message?.Invoke($"Lead added from {Describe(pending)} to {Describe(terminal)}. Right-click a lead to remove it.");
            Changed?.Invoke();
        }
        pending = null;
    }

    private void RemoveLeadAt(Point point)
    {
        var lead = Station!.Wires.Where(w => w.IsPatchLead).Select(w => (Wire: w, Distance: Distance(w, point)))
            .Where(x => x.Distance < 8).OrderBy(x => x.Distance).Select(x => x.Wire).FirstOrDefault();
        if (null != lead)
        {
            Station.Wires.Remove(lead);
            Message?.Invoke($"Lead removed from {Describe(lead.From)} to {Describe(lead.To)}.");
            Changed?.Invoke();
            InvalidateVisual();
        }
        else
        {
            pending = null;
        }
    }

    private static string Describe(Terminal terminal) => $"{terminal.Part.Label} {terminal.Name}";

    private double Distance(Wire wire, Point point)
    {
        if (!jackPositions.TryGetValue(wire.From, out var a) || !jackPositions.TryGetValue(wire.To, out var b))
        {
            return double.MaxValue;
        }
        double best = double.MaxValue;
        foreach (var p in LeadPoints(a, b))
        {
            best = Math.Min(best, Math.Sqrt((p.X - point.X) * (p.X - point.X) + (p.Y - point.Y) * (p.Y - point.Y)));
        }
        return best;
    }

    /// <summary>Points along a lead that sags between its jacks.</summary>
    private static IEnumerable<Point> LeadPoints(Point a, Point b)
    {
        double sag = 20 + 0.15 * Math.Abs(b.X - a.X);
        var control = new Point((a.X + b.X) / 2, Math.Max(a.Y, b.Y) + sag);
        for (int i = 0; i <= 24; ++i)
        {
            double t = i / 24.0;
            double u = 1 - t;
            yield return new Point(u * u * a.X + 2 * u * t * control.X + t * t * b.X, u * u * a.Y + 2 * u * t * control.Y + t * t * b.Y);
        }
    }

    // Drawing -----------------------------------------------------------------------------------------------------

    public override void Render(DrawingContext context)
    {
        dc = context;
        hits.Clear();
        jackPositions.Clear();
        context.FillRectangle(DeskFill, new Rect(Bounds.Size));
        if (null == Station || null == Controller)
        {
            return;
        }
        using (context.PushTransform(Matrix.CreateScale(Scale, Scale) * Matrix.CreateTranslation(OffsetX, 0)))
        {
            context.FillRectangle(FrameFill, new Rect(0, 0, DesignWidth, 262));
            DrawRelayPanel(new Rect(10, 10, 170, 240));
            DrawStandPanel(new Rect(185, 10, 150, 240));
            DrawOperatorPanel(new Rect(340, 10, 190, 240));
            DrawMotorPanel(new Rect(535, 10, 170, 240));
            DrawAnalogPanel(new Rect(710, 10, 160, 240));
            DrawControllerBay(new Rect(880, 10, 610, 240));
            DrawDeskBox(new Rect(10, 280, 380, 270));
            DrawLabVolt3201("LV1", new Rect(410, 290, 200, 260));
            DrawLabVolt3201("LV2", new Rect(630, 290, 200, 260));
            DrawJackBox(new Rect(850, 290, 220, 260));
            DrawStatus(new Rect(1090, 290, 400, 260));
            DrawLeads();
        }
    }

    private Part P(string id) => Station!.Part(id);

    private void Panel(Rect area, string? title = null)
    {
        dc!.FillRectangle(PanelFill, area, 4);
        foreach (var corner in new[] { area.TopLeft + new Vector(10, 10), area.TopRight + new Vector(-10, 10), area.BottomLeft + new Vector(10, -10), area.BottomRight + new Vector(-10, -10) })
        {
            dc.DrawEllipse(FrameFill, null, corner, 4, 4);
        }
        if (null != title)
        {
            Label(title, area.Center.X, area.Y + 16, LabelYellow, 13, bold: true);
        }
    }

    private void Label(string text, double centerX, double y, IBrush brush, double size = 11, bool bold = false)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(Font.FontFamily, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal), size, brush);
        dc!.DrawText(formatted, new Point(centerX - formatted.Width / 2, y));
    }

    private void Jack(Terminal terminal, double x, double y)
    {
        var color = terminal.Jack switch
        {
            JackColor.Red => Color.FromRgb(0xC8, 0x20, 0x20),
            JackColor.Black => Color.FromRgb(0x18, 0x18, 0x18),
            JackColor.Yellow => Color.FromRgb(0xF0, 0xC8, 0x10),
            JackColor.Blue => Color.FromRgb(0x20, 0x60, 0xD0),
            JackColor.White => Color.FromRgb(0xF4, 0xF4, 0xF0),
            JackColor.Green => Color.FromRgb(0x20, 0x80, 0x30),
            _ => Colors.Gray,
        };
        var center = new Point(x, y);
        dc!.DrawEllipse(new SolidColorBrush(color), Outline, center, 8, 8);
        dc.DrawEllipse(Brushes.DimGray, null, center, 3, 3);
        if (ReferenceEquals(pending, terminal))
        {
            dc.DrawEllipse(null, new Pen(Brushes.DeepSkyBlue, 3), center, 12, 12);
        }
        jackPositions[terminal] = center;
        hits.Add(new JackHit(new Rect(x - 10, y - 10, 20, 20), terminal));
    }

    private void Lamp(Light light, Rect area, bool round = false)
    {
        var (on, off) = light.Color switch
        {
            LightColor.Green => (Color.FromRgb(0x50, 0xFF, 0x60), Color.FromRgb(0x18, 0x60, 0x20)),
            LightColor.Red => (Color.FromRgb(0xFF, 0x50, 0x40), Color.FromRgb(0x70, 0x18, 0x14)),
            LightColor.Amber => (Color.FromRgb(0xFF, 0xC0, 0x30), Color.FromRgb(0x70, 0x50, 0x10)),
            _ => (Colors.White, Colors.Gray),
        };
        var brush = new SolidColorBrush(light.Lit ? on : off);
        if (round)
        {
            dc!.DrawEllipse(brush, Outline, area.Center, area.Width / 2, area.Height / 2);
        }
        else
        {
            dc!.DrawRectangle(brush, Outline, area, 3, 3);
        }
        if (light.Lit)
        {
            dc!.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x50, on.R, on.G, on.B)), null, area.Center, area.Width * 0.9, area.Height * 0.9);
        }
    }

    private void Pushbutton(Switch button, Rect area, Color color, bool round = false)
    {
        var face = button.Actuated ? Color.FromRgb((byte)(color.R * 0.6), (byte)(color.G * 0.6), (byte)(color.B * 0.6)) : color;
        var inset = button.Actuated ? area.Deflate(2) : area;
        if (round)
        {
            dc!.DrawEllipse(Brushes.Silver, Outline, area.Center, area.Width / 2 + 4, area.Height / 2 + 4);
            dc.DrawEllipse(new SolidColorBrush(face), Outline, inset.Center, inset.Width / 2, inset.Height / 2);
        }
        else
        {
            dc!.DrawRectangle(new SolidColorBrush(face), Outline, inset, 3, 3);
        }
        hits.Add(new SwitchHit(area.Inflate(4), button));
    }

    private void Selector(Switch selector, Point center)
    {
        dc!.DrawEllipse(Brushes.Black, Outline, center, 20, 20);
        double angle = (selector.Actuated ? 45 : -45) * Math.PI / 180;
        var tip = new Point(center.X + 16 * Math.Sin(angle), center.Y - 16 * Math.Cos(angle));
        var tail = new Point(center.X - 12 * Math.Sin(angle), center.Y + 12 * Math.Cos(angle));
        dc.DrawLine(new Pen(Brushes.DimGray, 9, lineCap: PenLineCap.Round), tail, tip);
        dc.DrawEllipse(Brushes.White, null, tip, 3, 3);
        hits.Add(new SwitchHit(new Rect(center.X - 22, center.Y - 22, 44, 44), selector));
    }

    private void ToggleSwitch(Fixture fixture, Point center)
    {
        dc!.DrawEllipse(Brushes.Silver, Outline, center, 7, 7);
        var tip = new Point(center.X, center.Y + (fixture.On ? -16 : 16));
        dc.DrawLine(new Pen(Brushes.LightGray, 4, lineCap: PenLineCap.Round), center, tip);
        hits.Add(new FixtureSwitchHit(new Rect(center.X - 12, center.Y - 20, 24, 40), fixture));
    }

    private void Knob(Fixture fixture, Point center, double radius = 13)
    {
        dc!.DrawEllipse(Brushes.Black, Outline, center, radius, radius);
        double angle = (-135 + 270 * fixture.Knob) * Math.PI / 180;
        dc.DrawLine(new Pen(Brushes.White, 2), center, new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle)));
        hits.Add(new KnobHit(new Rect(center.X - radius - 4, center.Y - radius - 4, 2 * radius + 8, 2 * radius + 8), fixture));
    }

    private void DrawRelayPanel(Rect area)
    {
        Panel(area, "DC Relay");
        var relay = (Relay)P("KR");
        var led = (Light)P("KR_LED");
        var body = new Rect(area.X + 16, area.Y + 32, 60, 50);
        dc!.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xE0, 0xDC, 0xD0)), Outline, body, 3, 3);
        dc.DrawRectangle(relay.Energized ? Brushes.OrangeRed : Brushes.SteelBlue, null, new Rect(body.X + 22, body.Y - 2, 16, 8));
        Lamp(led, new Rect(area.X + 110, area.Y + 42, 30, 30));
        Jack(relay.A1, area.X + 28, area.Y + 104);
        Jack(relay.A2, area.X + 58, area.Y + 104);
        Label("24V Coil", area.X + 43, area.Y + 116, LabelYellow, 10, true);
        Jack(led.Plus, area.X + 112, area.Y + 104);
        Jack(led.Minus, area.X + 142, area.Y + 104);
        Label("24V LED", area.X + 127, area.Y + 116, LabelYellow, 10, true);
        Jack(relay.Terminal("COM1"), area.X + 45, area.Y + 152);
        Jack(relay.Terminal("COM2"), area.X + 125, area.Y + 152);
        Label("<Com>", area.Center.X, area.Y + 146, LabelYellow, 10, true);
        Jack(relay.Terminal("NC1"), area.X + 30, area.Y + 192);
        Jack(relay.Terminal("NO1"), area.X + 62, area.Y + 192);
        Jack(relay.Terminal("NC2"), area.X + 110, area.Y + 192);
        Jack(relay.Terminal("NO2"), area.X + 142, area.Y + 192);
        foreach (var (x, text) in new[] { (30, "N.C."), (62, "N.O."), (110, "N.C."), (142, "N.O.") })
        {
            Label(text, area.X + x, area.Y + 204, LabelYellow, 9, true);
        }
    }

    private void DrawStandPanel(Rect area)
    {
        Panel(area);
        var shelf = new Rect(area.X + 14, area.Y + 40, area.Width - 28, area.Height - 70);
        dc!.FillRectangle(Brushes.Black, shelf);
        dc.FillRectangle(PanelFill, new Rect(shelf.X, shelf.Bottom - 12, shelf.Width, 12));
        var stand = new Rect(area.X + 40, area.Y + 90, 70, 100);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x30, 0xA8, 0xE0)), null, stand, 20, 20);
        var indicator = (Light)P("STAND");
        Lamp(indicator, new Rect(stand.X + 18, stand.Y + 18, 34, 34));
        Jack(indicator.Plus, stand.X + 20, stand.Bottom - 22);
        Jack(indicator.Minus, stand.Right - 20, stand.Bottom - 22);
    }

    private void DrawOperatorPanel(Rect area)
    {
        Panel(area);
        var hmi = (Fixture)P("HMI");
        var bezel = new Rect(area.X + 18, area.Y + 34, area.Width - 36, 130);
        dc!.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDA)), Outline, bezel, 4, 4);
        var screen = new Rect(bezel.X + 14, bezel.Y + 20, bezel.Width - 28, 72);
        dc.FillRectangle(hmi.On && HasPower ? new SolidColorBrush(Color.FromRgb(0x20, 0x30, 0x48)) : Brushes.Black, screen);
        Label("Allen-Bradley", bezel.X + 50, bezel.Y + 4, Brushes.DimGray, 9);
        if (hmi.On && HasPower)
        {
            Label("Operator panel", screen.Center.X, screen.Y + 20, Brushes.White, 11);
            Label("not simulated yet", screen.Center.X, screen.Y + 38, Brushes.LightGray, 10);
        }
        for (int i = 0; i < 4; ++i)
        {
            var key = new Rect(bezel.X + 14 + i * 34, bezel.Bottom - 30, 28, 20);
            dc.DrawRectangle(Brushes.Gray, null, key, 4, 4);
            Label($"F{i + 1}", key.Center.X, key.Y + 3, Brushes.White, 10);
        }
        ToggleSwitch(hmi, new Point(area.X + 50, area.Y + 200));
        Label("On/Off", area.X + 100, area.Y + 192, LabelYellow, 12, true);
    }

    private void DrawMotorPanel(Rect area)
    {
        Panel(area);
        var motor = (Fixture)P("MOTOR");
        var center = new Point(area.Center.X + 6, area.Y + 72);
        dc!.DrawEllipse(Brushes.Black, null, center, 52, 52);
        dc.DrawEllipse(null, new Pen(LabelYellow, 3), center, 46, 46);
        dc.DrawEllipse(null, new Pen(LabelYellow, 3), center, 20, 20);
        double angle = motorAngle * Math.PI / 180;
        var mark = new Point(center.X + 46 * Math.Sin(angle), center.Y - 46 * Math.Cos(angle));
        dc.DrawEllipse(LabelYellow, null, mark, 6, 6);
        dc.DrawEllipse(LabelYellow, null, center, 7, 7);
        dc.DrawEllipse(motor.On && HasPower ? LedRed : new SolidColorBrush(Color.FromRgb(0x50, 0x10, 0x10)), Outline, new Point(area.X + 30, area.Y + 140), 4, 4);
        Knob(motor, new Point(area.X + 60, area.Y + 162));
        Label("Speed", area.X + 112, area.Y + 154, LabelYellow, 13, true);
        ToggleSwitch(motor, new Point(area.X + 50, area.Y + 210));
        Label("On/Off", area.X + 105, area.Y + 202, LabelYellow, 12, true);
    }

    private void DrawAnalogPanel(Rect area)
    {
        Panel(area, "Analog Out");
        var analog = (AnalogPanel)P("ANALOG");
        var meter = new Rect(area.X + 14, area.Y + 32, area.Width - 28, 80);
        dc!.DrawRectangle(Brushes.White, Outline, meter, 3, 3);
        var pivot = new Point(meter.Center.X, meter.Bottom - 8);
        for (int v = 0; v <= 10; ++v)
        {
            double a = (-50 + 10 * v) * Math.PI / 180;
            dc.DrawLine(ThinGray, new Point(pivot.X + 52 * Math.Sin(a), pivot.Y - 52 * Math.Cos(a)), new Point(pivot.X + 60 * Math.Sin(a), pivot.Y - 60 * Math.Cos(a)));
            if (0 == v % 2)
            {
                Label(v.ToString(CultureInfo.InvariantCulture), pivot.X + 68 * Math.Sin(a), pivot.Y - 68 * Math.Cos(a) - 7, Brushes.Black, 9);
            }
        }
        // The needle swings 100 degrees across 0 to 10 V and stops a little past each end.
        double needle = (-50 + 10 * Math.Clamp(analog.MeterVolts, -0.3, 10.3)) * Math.PI / 180;
        dc.DrawLine(new Pen(Brushes.Black, 1.5), pivot, new Point(pivot.X + 58 * Math.Sin(needle), pivot.Y - 58 * Math.Cos(needle)));
        Label("DC VOLTS", meter.Center.X, meter.Bottom - 24, Brushes.Black, 8);
        Knob(analog, new Point(area.X + 46, area.Y + 150));
        Label("Analog In", area.X + 46, area.Y + 170, LabelYellow, 11, true);
        Label($"{analog.KnobVolts.ToString("0.00", CultureInfo.InvariantCulture)} V", area.X + 46, area.Y + 120, Brushes.White, 9);
        var rocker = new Rect(area.X + 112, area.Y + 138, 16, 28);
        dc.DrawRectangle(Brushes.Black, Outline, rocker, 2, 2);
        dc.FillRectangle(Brushes.DimGray, analog.On ? new Rect(rocker.X + 3, rocker.Y + 3, 10, 10) : new Rect(rocker.X + 3, rocker.Bottom - 13, 10, 10));
        hits.Add(new FixtureSwitchHit(rocker.Inflate(4), analog));
        Label("On/Off", area.X + 120, area.Y + 120, LabelYellow, 11, true);
        Label("3A/120V", area.X + 46, area.Y + 200, LabelYellow, 11, true);
        dc.DrawEllipse(Brushes.Black, Outline, new Point(area.X + 112, area.Y + 208), 9, 9);
    }

    private void DrawControllerBay(Rect area)
    {
        dc!.FillRectangle(new SolidColorBrush(Color.FromRgb(0xE6, 0xE4, 0xE0)), area.Deflate(6));
        // The DIN rail.
        dc.FillRectangle(Brushes.Silver, new Rect(area.X + 6, area.Y + 120, area.Width - 12, 14));
        // The 24 V supply.
        var supply = new Rect(area.X + 16, area.Y + 20, 92, 200);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xEE)), Outline, supply, 3, 3);
        dc.FillRectangle(new SolidColorBrush(Color.FromRgb(0x22, 0x55, 0x55)), new Rect(supply.X, supply.Y + 110, supply.Width, 90));
        Label("MEAN WELL", supply.Center.X, supply.Y + 50, Brushes.OrangeRed, 9, true);
        Label("SDR-240-24", supply.Center.X, supply.Y + 120, Brushes.White, 10, true);
        Label("24 V 10 A", supply.Center.X, supply.Y + 138, Brushes.White, 9);
        dc.DrawEllipse(HasPower ? LedGreen : LedOff, null, new Point(supply.Right - 18, supply.Y + 84), 3, 3);
        // The controller.
        var plc = new Rect(area.X + 118, area.Y + 20, 300, 200);
        dc.DrawRectangle(ControllerFill, Outline, plc, 3, 3);
        Label("Allen-Bradley", plc.X + 50, plc.Y + 6, Brushes.DimGray, 10, true);
        Label("CompactLogix L16ER", plc.X + 206, plc.Y + 6, Brushes.DimGray, 10, true);
        var controller = Controller!;
        bool run = ControllerMode.Run == controller.Mode;
        bool faulted = ControllerMode.Faulted == controller.Mode;
        (string Name, IBrush Brush)[] status =
        [
            ("RUN", run ? LedGreen : LedOff),
            ("FORCE", LedOff),
            ("I/O", run ? LedGreen : LedOff),
            ("OK", !HasPower ? LedOff : faulted ? LedRed : LedGreen),
        ];
        for (int i = 0; i < status.Length; ++i)
        {
            Label(status[i].Name, plc.X + 24, plc.Y + 28 + 18 * i, Brushes.DimGray, 9);
            dc.FillRectangle(status[i].Brush, new Rect(plc.X + 44, plc.Y + 30 + 18 * i, 14, 8));
        }
        var modules = controller.Modules.OfType<DiscreteModule>().ToList();
        DrawPointLeds(new Rect(plc.X + 76, plc.Y + 26, 216, 34), "DC INPUT", modules.First(m => m.FieldInputs.Length > 0).FieldInputs, LedAmber, Brushes.SteelBlue);
        DrawPointLeds(new Rect(plc.X + 76, plc.Y + 66, 216, 34), "DC OUTPUT", modules.First(m => m.FieldOutputs.Length > 0).FieldOutputs, LedAmber, Brushes.SeaGreen);
        dc.DrawRectangle(Brushes.White, ThinGray, new Rect(plc.X + 120, plc.Y + 116, 160, 30), 3, 3);
        Label("IP Address:", plc.X + 160, plc.Y + 124, Brushes.DimGray, 9);
        for (int column = 0; column < 4; ++column)
        {
            dc.FillRectangle(Brushes.Black, new Rect(plc.X + 150 + 34 * column, plc.Y + 156, 26, 40));
        }
        // POINT I/O analog modules.
        foreach (var (x, name, fill) in new[] { (430.0, "1734 IE2V", Color.FromRgb(0xE0, 0x80, 0x30)), (466.0, "1734 OE2V", Color.FromRgb(0xF0, 0xC0, 0x20)) })
        {
            var module = new Rect(area.X + x, area.Y + 20, 32, 200);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x80, 0x84, 0x88)), Outline, module, 2, 2);
            dc.FillRectangle(new SolidColorBrush(fill), new Rect(module.X + 2, module.Y + 60, module.Width - 4, 6));
            var text = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, 9, Brushes.White);
            using (dc.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(module.X + 10, module.Bottom - 10)))
            {
                dc.DrawText(text, new Point(0, 0));
            }
        }
        // The three relays.
        for (int i = 1; i <= 3; ++i)
        {
            var relay = (Relay)P($"K{i}");
            var body = new Rect(area.X + 506 + (i - 1) * 32, area.Y + 60, 28, 120);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF0, 0x80, 0x30)), Outline, body, 2, 2);
            dc.DrawEllipse(relay.Energized ? LedRed : new SolidColorBrush(Color.FromRgb(0x80, 0x30, 0x20)), null, new Point(body.Center.X, body.Bottom - 16), 5, 5);
        }
    }

    private void DrawPointLeds(Rect area, string title, bool[] points, IBrush on, IBrush frame)
    {
        dc!.DrawRectangle(null, new Pen(frame, 1.5), area, 3, 3);
        var label = new FormattedText(title, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, 7, frame);
        dc.DrawText(label, new Point(area.X - label.Width - 4, area.Y + 12));
        for (int i = 0; i < points.Length; ++i)
        {
            double x = area.X + 8 + 26 * (i % 8);
            double y = area.Y + 4 + 16 * (i / 8);
            dc.FillRectangle(points[i] ? on : LedOff, new Rect(x, y + 2, 14, 7));
            var number = new FormattedText(i.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, 7, Brushes.DimGray);
            dc.DrawText(number, new Point(x + 16, y));
        }
    }

    private void DrawDeskBox(Rect area)
    {
        dc!.DrawRectangle(Brushes.SlateGray, null, area, 6, 6);
        var plate = area.Deflate(10);
        dc.FillRectangle(BoxBlue, plate, 4);
        double columnWidth = plate.Width / 5;
        double X(int column) => plate.X + columnWidth * column + columnWidth / 2;
        for (int i = 0; i < 5; ++i)
        {
            Label($"DO {i}", X(i), plate.Y + 8, Brushes.White, 14);
            Lamp((Light)P($"DO{i}"), new Rect(X(i) - 22, plate.Y + 30, 44, 44));
        }
        Label("DI 0", X(0), plate.Y + 88, Brushes.White, 14);
        Selector((Switch)P("DI0"), new Point(X(0), plate.Y + 132));
        for (int i = 5; i < 9; ++i)
        {
            Label($"DO {i}", X(i - 4), plate.Y + 88, Brushes.White, 14);
            Lamp((Light)P($"DO{i}"), new Rect(X(i - 4) - 22, plate.Y + 110, 44, 44));
        }
        Label("DI 1", X(0), plate.Y + 168, Brushes.White, 14);
        Selector((Switch)P("DI1"), new Point(X(0), plate.Y + 212));
        for (int i = 2; i < 6; ++i)
        {
            Label($"DI {i}", X(i - 1), plate.Y + 168, Brushes.White, 14);
            Pushbutton((Switch)P($"DI{i}"), new Rect(X(i - 1) - 22, plate.Y + 190, 44, 44), Color.FromRgb(0x20, 0x90, 0x30));
        }
    }

    private void DrawLabVolt3201(string id, Rect area)
    {
        dc!.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF2)), Outline, area, 4, 4);
        Label("LabVolt Series 3201-00", area.X + 70, area.Y + 6, Brushes.DimGray, 9);
        Label("FESTO", area.Right - 26, area.Y + 6, Brushes.SteelBlue, 9, true);
        for (int i = 1; i <= 3; ++i)
        {
            double y = area.Y + 30 + 38 * (i - 1);
            var button = (Switch)P($"{id}_PB{i}");
            Jack(button.A, area.X + 22, y);
            Jack(button.B, area.X + 84, y);
            Label(3 == i ? "NC  3" : $"NO  {i}", area.X + 53, y + 4, Brushes.Black, 9);
            var light = (Light)P($"{id}_L{i}");
            Jack(light.Plus, area.X + 120, y);
            Jack(light.Minus, area.X + 180, y);
            Label($"L{i}", area.X + 150, y - 6, Brushes.Black, 10);
        }
        for (int i = 1; i <= 3; ++i)
        {
            double y = area.Y + 160 + 32 * (i - 1);
            Label($"{i}", area.X + 92, y - 6, Brushes.Black, 10);
            Pushbutton((Switch)P($"{id}_PB{i}"), new Rect(area.X + 104, y - 11, 22, 22), 3 == i ? Color.FromRgb(0xD8, 0x20, 0x20) : Color.FromRgb(0x18, 0x18, 0x18), round: true);
            Label($"L{i}", area.X + 150, y - 6, Brushes.Black, 10);
            Lamp((Light)P($"{id}_L{i}"), new Rect(area.X + 166, y - 9, 18, 18), round: true);
        }
    }

    private void DrawJackBox(Rect area)
    {
        dc!.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF2)), Outline, area, 4, 4);
        Label("LabVolt Series 3205-00", area.X + 90, area.Y + 6, Brushes.DimGray, 9);
        Label("FESTO", area.Right - 26, area.Y + 6, Brushes.SteelBlue, 9, true);
        var box = P("TB");
        Jack(box.Terminal("Y1"), area.X + 24, area.Y + 40);
        Jack(box.Terminal("Y2"), area.X + 24, area.Y + 72);
        Jack(box.Terminal("0V"), area.X + 24, area.Y + 112);
        Label("0 V", area.X + 24, area.Y + 122, Brushes.Black, 8);
        Jack(box.Terminal("24V"), area.X + 54, area.Y + 112);
        Label("24 V", area.X + 54, area.Y + 122, Brushes.Black, 8);
        Jack(box.Terminal("BLUE"), area.X + 24, area.Y + 150);
        Jack(box.Terminal("Y3"), area.X + 24, area.Y + 186);
        dc.FillRectangle(Brushes.Black, new Rect(area.X + 78, area.Y + 26, 24, 220));
        for (int i = 1; i <= 8; ++i)
        {
            double x = area.X + (1 == i % 2 ? 182 : 140);
            double y = area.Y + 24 + 26 * i;
            dc.DrawLine(ThinGray, new Point(area.X + 102, y), new Point(x, y));
            Jack(box.Terminal($"{i}"), x, y);
            Label($"{i}", x + 16, y - 6, Brushes.Black, 9);
        }
        Jack(box.Terminal("GND"), area.X + 140, area.Y + 248);
    }

    private void DrawStatus(Rect area)
    {
        var lines = new List<(string Text, IBrush Brush)>
        {
            ("Press a pushbutton with the mouse; click a selector or toggle switch.", Brushes.DimGray),
            ("Turn a knob with the scroll wheel.", Brushes.DimGray),
            ("The analog panel's On/Off rocker powers the whole station.", Brushes.DimGray),
            ("Patch: click a jack, then another. Right-click a lead to remove it.", Brushes.DimGray),
        };
        if (true == Station?.HasShort)
        {
            lines.Insert(0, ("SHORT CIRCUIT: a lead connects +24 V to 0 V.", Brushes.Red));
        }
        if (true == Station?.Unstable)
        {
            lines.Insert(0, ("The relay circuit keeps changing state (it oscillates).", Brushes.Red));
        }
        double y = area.Y + 10;
        foreach (var (text, brush) in lines)
        {
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, 12, brush)
            {
                MaxTextWidth = area.Width,
            };
            dc!.DrawText(formatted, new Point(area.X, y));
            y += formatted.Height + 6;
        }
    }

    private void DrawLeads()
    {
        int index = 0;
        foreach (var wire in Station!.Wires.Where(w => w.IsPatchLead))
        {
            if (jackPositions.TryGetValue(wire.From, out var a) && jackPositions.TryGetValue(wire.To, out var b))
            {
                var color = LeadColors[index % LeadColors.Length];
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    var points = LeadPoints(a, b).ToList();
                    g.BeginFigure(points[0], false);
                    foreach (var p in points.Skip(1))
                    {
                        g.LineTo(p);
                    }
                    g.EndFigure(false);
                }
                dc!.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0xE0, color.R, color.G, color.B)), 3.5, lineCap: PenLineCap.Round), geometry);
            }
            ++index;
        }
        if (null != pending && jackPositions.TryGetValue(pending, out var start))
        {
            dc!.DrawLine(new Pen(Brushes.DeepSkyBlue, 2, new DashStyle([4, 3], 0)), start, pointer);
        }
    }
}
