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
    private const double LabHeight = 560;
    private const double BenchHeight = 330;

    /// <summary>The height of the drawing. A bench is as tall as its parts need, so that a few parts are drawn large.</summary>
    private double DesignHeight => IsLab ? LabHeight
        : Math.Max(BenchHeight, Station?.Added.Select(a => a.Y + a.Kind.Height + Edge).DefaultIfEmpty(0).Max() ?? 0);

    private const double Edge = 10;

    /// <summary>True for the lab station, false for an empty bench.</summary>
    private bool IsLab => null != Station && Station.Parts.Any(p => "KR" == p.Id);

    /// <summary>The width of the drawing: the lab station or the bench, and more when added parts stand beyond it.</summary>
    private double DesignWidth => Math.Max(IsLab ? 1500 : 1100, (Station?.Added.Select(a => a.X + a.Kind.Width + Edge).DefaultIfEmpty(0).Max()) ?? 0);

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
    private sealed record SupplyHit(Rect Area, Supply24 Supply) : Hit(Area);
    private sealed record PartHit(Rect Area, AddedPart Part) : Hit(Area);
    private sealed record ActionHit(Rect Area, Action Run) : Hit(Area);
    private sealed record KnobHit(Rect Area, Fixture Fixture) : Hit(Area);

    private readonly List<Hit> hits = [];
    private readonly Dictionary<Terminal, Point> jackPositions = [];
    private Terminal? pending;
    private Switch? held;
    private AddedPart? moving;
    private Point movingFrom;
    private bool moved;
    private Point pointer;
    private double motorAngle;
    private DrawingContext? dc;

    public StationView()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public Station? Station { get; set; }

    /// <summary>The lab station's own controller, or null on an empty bench.</summary>
    public Controller? Controller { get; set; }

    /// <summary>The controller whose program is open in the editor.</summary>
    public Controller? Active { get; set; }

    /// <summary>Raised when an added controller is clicked, to open its program.</summary>
    public event Action<Micro820Terminals>? ControllerChosen;

    /// <summary>Raised to see or change the settings of a counter module.</summary>
    public event Action<CounterTerminals>? SettingsWanted;

    /// <summary>Raised when a module has been taken off a controller.</summary>
    public event Action? ModuleRemoved;

    /// <summary>Raised when an added controller is right-clicked, since removing it would lose its program.</summary>
    public event Action<AddedPart>? RemovalAsked;

    /// <summary>Adds a part at the first free place: on the lab station beside the desk modules, on a bench from the top
    /// left, and past the right edge when there is no room.</summary>
    public AddedPart AddPart(PartKind kind)
    {
        var taken = Station!.Added.Select(a => new Rect(a.X, a.Y, a.Kind.Width, a.Kind.Height)).ToList();
        taken.Add(IsLab ? new Rect(0, 0, 1090, DesignHeight) : new Rect(0, 0, 122, 140));
        if (IsLab)
        {
            taken.Add(new Rect(0, 0, 1500, 285));
        }
        // A bench fills the space it shows first, then more rows below.
        var tries = IsLab ? new[] { (double.MaxValue, LabHeight) } : [(DesignWidth, BenchHeight), (DesignWidth, LabHeight), (double.MaxValue, LabHeight)];
        foreach (var (right, bottom) in tries)
        {
            for (double x = Edge; x + kind.Width + Edge <= right; x += 10)
            {
                for (double y = Edge; y + kind.Height <= bottom - 5; y += 10)
                {
                    var area = new Rect(x, y, kind.Width, kind.Height).Inflate(4);
                    if (!taken.Any(other => other.Intersects(area)))
                    {
                        var added = Station.AddPart(kind, x, y);
                        Changed?.Invoke();
                        InvalidateVisual();
                        return added;
                    }
                }
            }
        }
        throw new InvalidOperationException("There is no place for another part."); // the last try has no right edge
    }

    /// <summary>The jack or terminal under the pointer, or null.</summary>
    public string? Pointed { get; private set; }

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
            if (!RemoveLeadAt(point) && PartAt(point) is { } unwanted)
            {
                if (unwanted.Part is Micro820Terminals)
                {
                    RemovalAsked?.Invoke(unwanted);
                }
                else if (PLCSim.Core.Station.Station.WhyNotRemove(unwanted) is { } reason)
                {
                    Message?.Invoke(reason);
                }
                else
                {
                    Station.RemovePart(unwanted);
                    Message?.Invoke($"Removed {unwanted.Part.Label} and its leads.");
                    Changed?.Invoke();
                    if (unwanted.Part is CounterTerminals)
                    {
                        ModuleRemoved?.Invoke();
                    }
                }
                InvalidateVisual();
            }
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
            case ActionHit action:
                action.Run();
                Changed?.Invoke();
                break;
            case SupplyHit supply:
                supply.Supply.On = !supply.Supply.On;
                Changed?.Invoke();
                break;
            case PartHit part:
                pending = null;
                moving = part.Part;
                movingFrom = point;
                moved = false;
                e.Pointer.Capture(this);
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
        if (null != moving)
        {
            if (!moved && moving.Part is Micro820Terminals micro)
            {
                ControllerChosen?.Invoke(micro);
            }
            moving = null;
            e.Pointer.Capture(null);
            InvalidateVisual();
        }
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
        Pointed = HitAt(pointer) is JackHit jack ? Describe(jack.Terminal) : null;
        if (null != moving)
        {
            var by = pointer - movingFrom;
            if (moved || Math.Abs(by.X) + Math.Abs(by.Y) > 6)
            {
                moved = true;
                movingFrom = pointer;
                moving.X = Math.Max(0, moving.X + by.X);
                moving.Y = Math.Clamp(moving.Y + by.Y, 0, LabHeight - moving.Kind.Height);
                InvalidateVisual();
            }
        }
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
            knob.Fixture.Turn(Math.Sign(e.Delta.Y));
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

    private AddedPart? PartAt(Point point) => hits.OfType<PartHit>().LastOrDefault(hit => hit.Area.Contains(point))?.Part;

    /// <summary>Removes the lead at a point. Returns false when there is none.</summary>
    private bool RemoveLeadAt(Point point)
    {
        var lead = Station!.Wires.Where(w => w.IsPatchLead).Select(w => (Wire: w, Distance: Distance(w, point)))
            .Where(x => x.Distance < 8).OrderBy(x => x.Distance).Select(x => x.Wire).FirstOrDefault();
        if (null != lead)
        {
            Station.Wires.Remove(lead);
            Message?.Invoke($"Lead removed from {Describe(lead.From)} to {Describe(lead.To)}.");
            Changed?.Invoke();
            InvalidateVisual();
            return true;
        }
        bool cancelled = null != pending;
        pending = null;
        return cancelled;
    }

    private static string Describe(Terminal terminal)
    {
        int copy = terminal.Name.IndexOf('(', StringComparison.Ordinal);
        return $"{terminal.Part.Label} {(copy < 0 ? terminal.Name : terminal.Name[..copy])}";
    }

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
        if (null == Station)
        {
            return;
        }
        using (context.PushTransform(Matrix.CreateScale(Scale, Scale) * Matrix.CreateTranslation(OffsetX, 0)))
        {
            if (IsLab && null != Controller)
            {
                context.FillRectangle(FrameFill, new Rect(0, 0, 1500, 262));
                DrawRelayPanel(new Rect(10, 10, 170, 240), "DC Relay", (Relay)P("KR"), (Light)P("KR_LED"));
                DrawStandPanel(new Rect(185, 10, 150, 240));
                DrawOperatorPanel(new Rect(340, 10, 190, 240));
                DrawMotorPanel(new Rect(535, 10, 170, 240));
                DrawAnalogPanel(new Rect(710, 10, 160, 240));
                DrawControllerBay(new Rect(880, 10, 610, 240));
                DrawDeskBox(new Rect(10, 280, 380, 270));
                DrawButtonsAndLights("LV1", "Pushbuttons and lights", new Rect(410, 290, 200, 260));
                DrawButtonsAndLights("LV2", "Pushbuttons and lights", new Rect(630, 290, 200, 260));
                DrawJackBox(new Rect(850, 290, 220, 260));
            }
            else
            {
                DrawSupply(new Rect(12, 12, 104, 122));
            }
            foreach (var part in Station.Added)
            {
                DrawAdded(part);
            }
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
            LightColor.Blue => (Color.FromRgb(0x50, 0xA0, 0xFF), Color.FromRgb(0x14, 0x28, 0x68)),
            _ => (Colors.White, Colors.Gray),
        };
        // An eye sees an output that switches fast as dimmer light, though not in proportion.
        double seen = Math.Sqrt(light.Brightness);
        byte Mixed(byte dark, byte bright) => (byte)(dark + (bright - dark) * seen);
        var brush = new SolidColorBrush(Color.FromRgb(Mixed(off.R, on.R), Mixed(off.G, on.G), Mixed(off.B, on.B)));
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
            dc!.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(0x50 * seen), on.R, on.G, on.B)), null, area.Center, area.Width * 0.9, area.Height * 0.9);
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

    private void DrawRelayPanel(Rect area, string title, Relay relay, Light led)
    {
        Panel(area, title);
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
        DrawMeter(new Rect(area.X + 14, area.Y + 32, area.Width - 28, 80), analog.MeterVolts);
        Knob(analog, new Point(area.X + 46, area.Y + 150));
        Label("Analog In", area.X + 46, area.Y + 170, LabelYellow, 11, true);
        Label($"{analog.KnobVolts.ToString("0.00", CultureInfo.InvariantCulture)} V", area.X + 46, area.Y + 120, Brushes.White, 9);
        var rocker = new Rect(area.X + 112, area.Y + 138, 16, 28);
        dc!.DrawRectangle(Brushes.Black, Outline, rocker, 2, 2);
        dc.FillRectangle(Brushes.DimGray, analog.On ? new Rect(rocker.X + 3, rocker.Y + 3, 10, 10) : new Rect(rocker.X + 3, rocker.Bottom - 13, 10, 10));
        hits.Add(new FixtureSwitchHit(rocker.Inflate(4), analog));
        Label("On/Off", area.X + 120, area.Y + 120, LabelYellow, 11, true);
        Label("3A/120V", area.X + 46, area.Y + 200, LabelYellow, 11, true);
        dc.DrawEllipse(Brushes.Black, Outline, new Point(area.X + 112, area.Y + 208), 9, 9);
    }

    /// <summary>A panel meter with a needle and a scale of 0 to 10 V.</summary>
    private void DrawMeter(Rect meter, double volts)
    {
        dc!.DrawRectangle(Brushes.White, Outline, meter, 3, 3);
        var pivot = new Point(meter.Center.X, meter.Bottom - 8);
        for (int v = 0; v <= 10; ++v)
        {
            double a = (-50 + 10 * v) * Math.PI / 180;
            dc.DrawLine(ThinGray, new Point(pivot.X + 46 * Math.Sin(a), pivot.Y - 46 * Math.Cos(a)), new Point(pivot.X + 54 * Math.Sin(a), pivot.Y - 54 * Math.Cos(a)));
            if (0 == v % 2)
            {
                Label(v.ToString(CultureInfo.InvariantCulture), pivot.X + 61 * Math.Sin(a), pivot.Y - 61 * Math.Cos(a) - 7, Brushes.Black, 9);
            }
        }
        // The needle swings 100 degrees across 0 to 10 V and stops a little past each end.
        double needle = (-50 + 10 * Math.Clamp(volts, -0.3, 10.3)) * Math.PI / 180;
        dc.DrawLine(new Pen(Brushes.Black, 1.5), pivot, new Point(pivot.X + 52 * Math.Sin(needle), pivot.Y - 52 * Math.Cos(needle)));
        Label("DC VOLTS", meter.Center.X, meter.Bottom - 24, Brushes.Black, 8);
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
        Label("Power supply", supply.Center.X, supply.Y + 50, Brushes.DimGray, 9, true);
        Label("24 V DC", supply.Center.X, supply.Y + 120, Brushes.White, 10, true);
        Label("10 A", supply.Center.X, supply.Y + 138, Brushes.White, 9);
        dc.DrawEllipse(HasPower ? LedGreen : LedOff, null, new Point(supply.Right - 18, supply.Y + 84), 3, 3);
        // The controller.
        var plc = new Rect(area.X + 118, area.Y + 20, 300, 200);
        dc.DrawRectangle(ControllerFill, Outline, plc, 3, 3);
        Label("Controller 1769-L16ER", plc.Center.X, plc.Y + 6, Brushes.DimGray, 10, true);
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
        foreach (var (x, name, fill) in new[] { (430.0, "Analog in", Color.FromRgb(0xE0, 0x80, 0x30)), (466.0, "Analog out", Color.FromRgb(0xF0, 0xC0, 0x20)) })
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

    private void DrawButtonsAndLights(string id, string title, Rect area)
    {
        dc!.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF2)), Outline, area, 4, 4);
        Label(title, area.Center.X, area.Y + 6, Brushes.DimGray, 9);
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
        Label("Terminal strip", area.Center.X, area.Y + 6, Brushes.DimGray, 9);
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

    /// <summary>What is wrong with the circuit, or null.</summary>
    public string? CircuitProblem => true == Station?.HasShort ? "SHORT CIRCUIT: a lead connects +24 V to 0 V."
        : true == Station?.Unstable ? "The relay circuit keeps changing state (it oscillates)." : null;

    // Added parts -------------------------------------------------------------------------------------------------

    private void DrawSupply(Rect area)
    {
        var supply = (Supply24)P("PS");
        dc!.DrawRectangle(ControllerFill, Outline, area, 4, 4);
        Label("24 V supply", area.Center.X, area.Y + 6, Brushes.Black, 11, true);
        var rocker = new Rect(area.Center.X - 14, area.Y + 28, 28, 30);
        dc.DrawRectangle(Brushes.Black, Outline, rocker, 3, 3);
        dc.FillRectangle(supply.On ? LedGreen : Brushes.DimGray, supply.On ? new Rect(rocker.X + 5, rocker.Y + 4, 18, 10) : new Rect(rocker.X + 5, rocker.Bottom - 14, 18, 10));
        hits.Add(new SupplyHit(rocker.Inflate(4), supply));
        Label(supply.On ? "On" : "Off", area.Center.X, rocker.Bottom + 3, Brushes.Black, 10);
        Jack(supply.Plus, area.X + 28, area.Bottom - 32);
        Jack(supply.Minus, area.Right - 28, area.Bottom - 32);
        Label("+24 V", area.X + 28, area.Bottom - 20, Brushes.Black, 9);
        Label("0 V", area.Right - 28, area.Bottom - 20, Brushes.Black, 9);
    }

    private void DrawAdded(AddedPart added)
    {
        var area = new Rect(added.X, added.Y, added.Kind.Width, added.Kind.Height);
        hits.Add(new PartHit(area, added));
        if (added.Part is Micro820Terminals micro)
        {
            DrawMicro820(micro, area);
            return;
        }
        if (added.Part is DeviceModule module)
        {
            DrawModule(module, added.Kind, area);
            return;
        }
        dc!.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF6, 0xF5, 0xF1)), ThinGray, area, 5, 5);
        Label(added.Part.Label, area.Center.X, area.Y + 4, Brushes.Black, 11, true);
        var middle = new Point(area.Center.X, area.Y + 44);
        double jacks = area.Bottom - 26;
        void Jacks(double y, params (Terminal Terminal, string Name)[] row)
        {
            for (int i = 0; i < row.Length; ++i)
            {
                double x = area.X + area.Width * (2 * i + 1) / (2 * row.Length);
                Jack(row[i].Terminal, x, y);
                Label(row[i].Name, x, y + 9, Brushes.Black, 8);
            }
        }
        // A row of first terminals over a row of second ones, with a light for each input.
        void Pairs(double y, IReadOnlyList<Terminal> terminals, int columns, Func<int, bool> isOn)
        {
            for (int i = 0; i < columns; ++i)
            {
                double x = area.X + area.Width * (2 * i + 1) / (2 * columns);
                Jack(terminals[2 * i], x, y);
                Label(terminals[2 * i].Name, x, y + 9, Brushes.Black, 8);
                Jack(terminals[2 * i + 1], x, y + 38);
                Label(terminals[2 * i + 1].Name, x, y + 47, Brushes.Black, 8);
                if (i < PulseInputs.Count)
                {
                    dc!.DrawEllipse(isOn(i) ? LedAmber : LedOff, null, new Point(x - 17, y), 3, 3);
                }
            }
        }
        void AllJacks() => Jacks(jacks, [.. added.Part.Terminals.Select(terminal => (terminal, terminal.Name))]);
        switch (added.Part)
        {
            case Switch { Kind: SwitchKind.EmergencyStop } stop:
                dc.DrawEllipse(LabelYellow, Outline, middle, 21, 21);
                dc.DrawEllipse(stop.Actuated ? Brushes.DarkRed : LedRed, Outline, middle, stop.Actuated ? 14 : 16, stop.Actuated ? 14 : 16);
                hits.Add(new SwitchHit(new Rect(middle.X - 21, middle.Y - 21, 42, 42), stop));
                Label(stop.Actuated ? "In" : "Out", area.Center.X, jacks - 5, Brushes.Black, 9);
                Jacks(jacks, (stop.A, ""), (stop.B, ""));
                break;
            case ThreePositionSwitch selector:
                dc.DrawEllipse(Brushes.Black, Outline, middle, 20, 20);
                double turned = 45 * selector.Position * Math.PI / 180;
                var tip = new Point(middle.X + 16 * Math.Sin(turned), middle.Y - 16 * Math.Cos(turned));
                dc.DrawLine(new Pen(Brushes.DimGray, 9, lineCap: PenLineCap.Round), new Point(middle.X - 12 * Math.Sin(turned), middle.Y + 12 * Math.Cos(turned)), tip);
                dc.DrawEllipse(Brushes.White, null, tip, 3, 3);
                hits.Add(new ActionHit(new Rect(middle.X - 24, middle.Y - 24, 24, 48), () => selector.Turn(-1)));
                hits.Add(new ActionHit(new Rect(middle.X, middle.Y - 24, 24, 48), () => selector.Turn(1)));
                AllJacks();
                break;
            case ChangeoverSwitch limit:
                var box = new Rect(middle.X - 20, middle.Y - 2, 40, 18);
                dc.DrawRectangle(Brushes.SteelBlue, Outline, box, 2, 2);
                var roller = new Point(box.Right + 2, box.Y - (limit.Actuated ? 5 : 15));
                dc.DrawLine(new Pen(Brushes.DimGray, 3, lineCap: PenLineCap.Round), new Point(box.X + 6, box.Y), roller);
                dc.DrawEllipse(Brushes.Silver, Outline, roller, 4, 4);
                hits.Add(new ActionHit(new Rect(middle.X - 26, middle.Y - 22, 54, 42), () => limit.Actuated = !limit.Actuated));
                AllJacks();
                break;
            case StackLight stack:
                Color[] on = [Color.FromRgb(0xFF, 0x50, 0x40), Color.FromRgb(0xFF, 0xC0, 0x30), Color.FromRgb(0x50, 0xFF, 0x60)];
                for (int i = 0; i < on.Length; ++i)
                {
                    var lens = new Rect(area.Center.X - 14, area.Y + 22 + 21 * i, 28, 20);
                    var color = stack.Lit[i] ? on[i] : Color.FromRgb((byte)(on[i].R * 0.4), (byte)(on[i].G * 0.4), (byte)(on[i].B * 0.4));
                    dc.DrawRectangle(new SolidColorBrush(color), Outline, lens, 2, 2);
                    if (stack.Lit[i])
                    {
                        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x50, color.R, color.G, color.B)), null, lens.Center, 26, 14);
                    }
                }
                AllJacks();
                break;
            case Buzzer buzzer:
                dc.DrawEllipse(Brushes.Black, Outline, middle, 15, 15);
                dc.DrawEllipse(Brushes.DimGray, null, middle, 4, 4);
                for (int i = 0; buzzer.Sounding && i < 2; ++i)
                {
                    dc.DrawEllipse(null, new Pen(Brushes.OrangeRed, 2), middle, 19 + 5 * i, 19 + 5 * i);
                }
                if (buzzer.Muted)
                {
                    dc.DrawLine(new Pen(Brushes.Firebrick, 3), new Point(middle.X - 13, middle.Y + 13), new Point(middle.X + 13, middle.Y - 13));
                }
                Label(buzzer.Muted ? "Muted" : "Mute", area.Right - 18, area.Y + 18, buzzer.Muted ? Brushes.Firebrick : Brushes.DimGray, 8);
                hits.Add(new ActionHit(new Rect(middle.X - 20, area.Y + 16, area.Right - middle.X + 18, 50), () => buzzer.Muted = !buzzer.Muted));
                AllJacks();
                break;
            case JoinedJacks joined when "Strip" == added.Kind.Key:
                foreach (var (pair, i) in joined.Terminals.Chunk(2).Select((pair, i) => (pair, i)))
                {
                    double x = area.X + area.Width * (2 * i + 1) / 16;
                    dc.DrawLine(new Pen(Brushes.DimGray, 3), new Point(x, area.Y + 32), new Point(x, area.Y + 60));
                    Jack(pair[0], x, area.Y + 32);
                    Jack(pair[1], x, area.Y + 60);
                    Label($"{i + 1}", x, area.Y + 72, Brushes.Black, 9);
                }
                break;
            case JoinedJacks:
                dc.DrawLine(new Pen(Brushes.DimGray, 3), new Point(area.X + 14, area.Y + 36), new Point(area.Right - 14, area.Y + 36));
                Jacks(area.Y + 36, [.. added.Part.Terminals.Select(terminal => (terminal, ""))]);
                break;
            case ProximitySensor sensor:
                var barrel = new Rect(area.X + 12, middle.Y - 7, 40, 14);
                dc.DrawRectangle(Brushes.Silver, Outline, barrel, 2, 2);
                dc.FillRectangle(Brushes.SteelBlue, new Rect(barrel.Right - 6, barrel.Y + 1, 5, 12));
                dc.DrawEllipse(sensor.Senses ? LedAmber : LedOff, null, new Point(barrel.X + 9, barrel.Center.Y), 3, 3);
                var target = new Rect(barrel.Right + 8, middle.Y - 13, 24, 26);
                Target(target, SensorTarget.None != sensor.Target, SensorTarget.Plastic == sensor.Target ? Plastic : Brushes.Silver);
                Label(sensor.Target switch { SensorTarget.Metal => "metal", SensorTarget.Plastic => "plastic", _ => "" }, target.Center.X, target.Y - 11, Brushes.DimGray, 8);
                Label(sensor.MetalOnly ? "Inductive" : "Capacitive", barrel.Center.X, barrel.Y - 12, Brushes.DimGray, 8);
                hits.Add(new ActionHit(target.Inflate(4), sensor.ChangeTarget));
                AllJacks();
                break;
            case BeamSensor beam:
                dc.DrawRectangle(ControllerFill, Outline, new Rect(area.X + 10, middle.Y - 11, 14, 22), 2, 2);
                dc.DrawRectangle(ControllerFill, Outline, new Rect(area.Right - 24, middle.Y - 11, 14, 22), 2, 2);
                var blocker = new Rect(middle.X - 10, middle.Y - 14, 20, 28);
                if (beam.HasPower)
                {
                    dc.DrawLine(new Pen(Brushes.Red, 2), new Point(area.X + 24, middle.Y), new Point(beam.Blocked ? blocker.X : area.Right - 24, middle.Y));
                }
                Target(blocker, beam.Blocked, Plastic);
                hits.Add(new ActionHit(blocker.Inflate(4), () => beam.Blocked = !beam.Blocked));
                AllJacks();
                break;
            case DistanceSensor distance:
                dc.DrawRectangle(ControllerFill, Outline, new Rect(area.X + 8, area.Y + 34, 14, 26), 2, 2);
                double away = area.X + 26 + 62 * distance.Knob;
                dc.DrawLine(new Pen(Brushes.Gray, 1, new DashStyle([3, 3], 0)), new Point(area.X + 22, area.Y + 47), new Point(away, area.Y + 47));
                Target(new Rect(away, area.Y + 35, 12, 24), true, Plastic);
                Knob(distance, new Point(area.Right - 28, area.Y + 44), 16);
                Label($"{distance.Centimeters:0} cm", area.X + 56, area.Y + 66, Brushes.Black, 9);
                AllJacks();
                NoPower(distance, area);
                break;
            case HeaterBlock heater:
                byte warm = (byte)Math.Clamp((heater.Celsius - HeaterBlock.Room) * 3.6, 0, 255);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb((byte)Math.Max((int)warm, 0x60), 0x50, 0x48)), Outline, new Rect(area.X + 14, area.Y + 28, 76, 46), 3, 3);
                Label($"{heater.Celsius:0.0} °C", area.X + 52, area.Y + 43, Brushes.White, 13, true);
                Label(heater.Heating ? "Heating" : "", area.X + 52, area.Y + 78, Brushes.Firebrick, 9);
                var hub = new Point(area.X + 136, area.Y + 51);
                dc.DrawEllipse(Brushes.White, Outline, hub, 23, 23);
                for (int blade = 0; blade < 3; ++blade)
                {
                    double angle = (heater.FanAngle + 120 * blade) * Math.PI / 180;
                    dc.DrawLine(new Pen(Brushes.SteelBlue, 8, lineCap: PenLineCap.Round), hub, new Point(hub.X + 15 * Math.Sin(angle), hub.Y - 15 * Math.Cos(angle)));
                }
                Label(heater.FanOn ? "Fan on" : "Fan off", hub.X, area.Y + 78, heater.FanOn ? Brushes.DarkGreen : Brushes.DimGray, 9);
                AllJacks();
                NoPower(heater, area);
                break;
            case DigitDisplay display:
                var face = new Rect(area.Center.X - 24, area.Y + 22, 48, 62);
                dc.DrawRectangle(Brushes.Black, Outline, face, 3, 3);
                DrawDigit(face.Deflate(new Thickness(13, 10)), display.Digit);
                AllJacks();
                NoPower(display, area);
                break;
            case Thumbwheel wheel:
                PushKey("-", new Rect(area.Center.X - 46, area.Y + 32, 24, 26), () => wheel.Turn(-1));
                PushKey("+", new Rect(area.Center.X + 22, area.Y + 32, 24, 26), () => wheel.Turn(1));
                dc.DrawRectangle(Brushes.Black, Outline, new Rect(area.Center.X - 16, area.Y + 26, 32, 38), 3, 3);
                Label($"{wheel.Digit}", area.Center.X, area.Y + 32, Brushes.White, 21, true);
                AllJacks();
                break;
            case DelayRelay delay:
                Knob(delay, new Point(area.X + 44, middle.Y), 16);
                Label($"{delay.Delay:0.0} s", area.X + 86, middle.Y - 7, Brushes.Black, 11);
                dc.DrawRectangle(delay.TimedOut ? Brushes.OrangeRed : delay.Energized ? LedAmber : Brushes.SteelBlue, null, new Rect(area.X + 112, middle.Y - 5, 16, 9));
                Label(delay.TimedOut ? "On" : delay.Energized ? "Timing" : "Off", area.X + 120, middle.Y + 6, Brushes.DimGray, 8);
                AllJacks();
                break;
            case MotorStarter starter:
                Disc(new Point(area.X + 38, area.Y + 52), 26, starter.Angle);
                dc.DrawRectangle(starter.Energized ? Brushes.OrangeRed : Brushes.SteelBlue, Outline, new Rect(area.X + 78, area.Y + 30, 24, 14), 2, 2);
                Label(starter.Energized ? "Running" : "Stopped", area.X + 138, area.Y + 30, Brushes.Black, 10);
                PushKey(starter.Tripped ? "Reset" : "Trip overload", new Rect(area.X + 78, area.Y + 54, 86, 20), () => starter.Tripped = !starter.Tripped);
                Label(starter.Tripped ? "Overload tripped" : "", area.X + 121, area.Y + 77, Brushes.Firebrick, 8);
                AllJacks();
                break;
            case HandEncoder encoder:
                var wheelAt = new Point(area.X + 46, area.Y + 56);
                Disc(wheelAt, 30, encoder.Angle);
                hits.Add(new KnobHit(new Rect(wheelAt.X - 32, wheelAt.Y - 32, 64, 64), encoder));
                PushKey("<", new Rect(area.X + 92, area.Y + 30, 30, 22), () => encoder.Turn(-1));
                PushKey(">", new Rect(area.X + 128, area.Y + 30, 30, 22), () => encoder.Turn(1));
                Channels(encoder, area.X + 100, area.Y + 68);
                AllJacks();
                NoPower(encoder, area);
                break;
            case EncoderMotor motor:
                Disc(new Point(area.X + 46, area.Y + 54), 30, motor.Angle);
                Label(motor.Direction switch { 1 => "Forward", -1 => "Reverse", _ => "Stopped" } + (motor.IsFast ? $", {100 * Math.Abs(motor.Speed):0}%" : ""), area.X + 124, area.Y + 26, Brushes.Black, 10);
                Channels(motor, area.X + 104, area.Y + (motor.IsFast ? 48 : 60));
                if (motor.IsFast)
                {
                    PushKey(motor.Loaded ? "Load on" : "Load off", new Rect(area.X + 168, area.Y + 44, 46, 20), () => motor.Loaded = !motor.Loaded);
                    Label($"{Math.Abs(motor.Hertz):0} cycles/s", area.X + 150, area.Y + 76, Brushes.DimGray, 9);
                }
                AllJacks();
                break;
            case CounterTerminals counter:
                Label($"1734-IK, slot {counter.Module.Slot}", area.X + 58, area.Y + 20, Brushes.DimGray, 9);
                PushKey("Settings...", new Rect(area.X + 118, area.Y + 20, 62, 20), () => SettingsWanted?.Invoke(counter));
                Label(CounterKind.RateMeasurement == counter.Module.Settings.Kind ? $"{counter.Module.Present} Hz" : $"{counter.Module.Present}", area.Center.X, area.Y + 48, Brushes.Black, 17, true);
                Label(CounterPanel.NameOf(counter.Module.Settings.Kind), area.Center.X, area.Y + 70, Brushes.DimGray, 9);
                Pairs(area.Y + 104, counter.Terminals, 3, counter.Module.IsOn);
                break;
            case HighSpeedCounterTerminals plugIn:
                Label($"2080-MOT-HSC, plug-in slot {plugIn.Slot}", area.Center.X, area.Y + 19, Brushes.DimGray, 9);
                Label($"{plugIn.Counter.Accumulator}", area.X + 70, area.Y + 32, Brushes.Black, 15, true);
                Label(plugIn.Counter.IsCounting ? "Counting" : "Stopped", area.X + 166, area.Y + 36, plugIn.Counter.IsCounting ? Brushes.DarkGreen : Brushes.DimGray, 10);
                Pairs(area.Y + 66, plugIn.Terminals, 4, plugIn.Counter.IsOn);
                break;
            case StepperSlide slide:
                Disc(new Point(area.X + 34, area.Y + 52), 22, slide.Angle);
                double from = area.X + 72, travel = 170;
                dc.FillRectangle(Brushes.DimGray, new Rect(area.X + 56, area.Y + 50, travel + 50, 4));
                foreach (var (x, reached) in new[] { (from - 8, 0 == slide.Position), (from + travel + 24, StepperSlide.Travel == slide.Position) })
                {
                    dc.DrawRectangle(slide.HasPower && reached ? LedAmber : LedOff, Outline, new Rect(x, area.Y + 34, 8, 12), 1, 1);
                }
                dc.DrawRectangle(Brushes.SteelBlue, Outline, new Rect(from + travel * slide.Position / StepperSlide.Travel, area.Y + 40, 24, 24), 3, 3);
                Label($"{slide.Position} mm", area.X + 110, area.Y + 72, Brushes.Black, 11, true);
                if (slide.LostSteps > 0)
                {
                    Label($"{slide.LostSteps} lost against an end", area.X + 200, area.Y + 73, Brushes.Firebrick, 9);
                }
                AllJacks();
                NoPower(slide, area);
                break;
            case ServoArm servo:
                var axis = new Point(area.X + 74, area.Y + 84);
                for (int mark = 0; mark <= 180; mark += 30)
                {
                    double at = mark * Math.PI / 180;
                    dc.DrawLine(ThinGray, new Point(axis.X - 50 * Math.Cos(at), axis.Y - 50 * Math.Sin(at)), new Point(axis.X - 56 * Math.Cos(at), axis.Y - 56 * Math.Sin(at)));
                }
                double arm = servo.Angle * Math.PI / 180;
                dc.DrawLine(new Pen(Brushes.SteelBlue, 8, lineCap: PenLineCap.Round), axis, new Point(axis.X - 44 * Math.Cos(arm), axis.Y - 44 * Math.Sin(arm)));
                dc.DrawEllipse(Brushes.Black, Outline, axis, 9, 9);
                Knob(servo, new Point(area.Right - 34, area.Y + 48), 14);
                Label($"{servo.Angle:0.0}°", area.X + 158, area.Y + 32, Brushes.Black, 13, true);
                Label($"to {servo.Command:0}°", area.X + 158, area.Y + 50, Brushes.DimGray, 9);
                Label(!servo.Enabled ? "Not enabled" : servo.InPosition ? "In position" : "Moving", area.Right - 52, area.Y + 76, servo.InPosition ? Brushes.DarkGreen : Brushes.DimGray, 9);
                AllJacks();
                NoPower(servo, area);
                break;
            case DcMotor motor:
                Disc(new Point(area.Center.X, area.Y + 50), 26, motor.Angle);
                Label(motor.Direction switch { 1 => "Forward", -1 => "Reverse", _ => "" }, area.Center.X, area.Y + 79, Brushes.DarkGreen, 9);
                AllJacks();
                break;
            case MotorDrive drive:
                Disc(new Point(area.X + 44, area.Y + 60), 32, drive.Angle);
                Label($"{100 * drive.Speed:0}%", area.X + 104, area.Y + 32, Brushes.Black, 15, true);
                PushKey(drive.Loaded ? "Load on" : "Load off", new Rect(area.X + 82, area.Y + 66, 46, 20), () => drive.Loaded = !drive.Loaded);
                Knob(drive, new Point(area.X + 168, area.Y + 48), 16);
                Label($"Speed {drive.Knob * 100:0}%", area.X + 168, area.Y + 72, Brushes.DimGray, 9);
                AllJacks();
                NoPower(drive, area);
                break;
            case AirCylinder cylinder:
                var tube = new Rect(area.X + 16, area.Y + 32, 92, 26);
                double piston = tube.X + 8 + 68 * cylinder.Position;
                dc.DrawRectangle(Brushes.White, Outline, tube, 2, 2);
                dc.FillRectangle(Brushes.SteelBlue, new Rect(tube.X + 1, tube.Y + 1, piston - tube.X, 24));
                dc.DrawLine(new Pen(Brushes.DimGray, 6), new Point(piston + 8, tube.Center.Y), new Point(piston + 104, tube.Center.Y));
                dc.DrawRectangle(Brushes.Gray, Outline, new Rect(piston, tube.Y + 1, 8, 24));
                dc.DrawRectangle(Brushes.Silver, Outline, new Rect(piston + 104, tube.Y + 3, 8, 20), 2, 2);
                Label(cylinder.Extending ? "Valve: out" : "Valve: back", area.X + 34, area.Y + 62, cylinder.Extending ? Brushes.DarkGreen : Brushes.DimGray, 9);
                AllJacks();
                NoPower(cylinder, area);
                break;
            case Tank tank:
                DrawTank(tank, area);
                AllJacks();
                NoPower(tank, area);
                break;
            case Switch { Kind: SwitchKind.Selector } selector:
                Selector(selector, middle);
                Jacks(jacks, (selector.A, ""), (selector.B, ""));
                break;
            case Switch button:
                Pushbutton(button, new Rect(middle.X - 14, middle.Y - 14, 28, 28), button.NormallyClosed ? Color.FromRgb(0xD8, 0x20, 0x20) : Color.FromRgb(0x20, 0x90, 0x30), round: true);
                Label(button.NormallyClosed ? "N.C." : "N.O.", area.Center.X, jacks - 5, Brushes.Black, 9);
                Jacks(jacks, (button.A, ""), (button.B, ""));
                break;
            case Light light:
                Lamp(light, new Rect(middle.X - 14, middle.Y - 14, 28, 28), round: true);
                Jacks(jacks, (light.Plus, "+"), (light.Minus, "-"));
                break;
            case Relay relay:
                dc.DrawRectangle(relay.Energized ? Brushes.OrangeRed : Brushes.SteelBlue, null, new Rect(middle.X - 8, area.Y + 32, 16, 9));
                Jacks(area.Y + 38, (relay.A1, "A1"), (relay.A2, "A2"));
                Jacks(jacks, (relay.Terminal("COM1"), "COM"), (relay.Terminal("NC1"), "NC"), (relay.Terminal("NO1"), "NO"));
                break;
            case Potentiometer knob:
                Knob(knob, middle, 16);
                Label($"{knob.Knob * 100:0}%", area.Right - 14, area.Y + 18, Brushes.DimGray, 8);
                Jacks(jacks, (knob.High, "+"), (knob.Wiper, "W"), (knob.Low, "-"));
                break;
            case Conveyor conveyor:
                DrawConveyor(conveyor, area);
                break;
            case Voltmeter { HasNeedle: true } meter:
                DrawMeter(new Rect(area.X + 6, area.Y + 22, 132, 80), meter.Reading ?? 0);
                Jacks(jacks, (meter.Plus, "+"), (meter.Minus, "-"));
                break;
            case Voltmeter meter:
                var screen = new Rect(area.X + 10, area.Y + 28, area.Width - 20, 28);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xC8, 0xD4, 0xBC)), Outline, screen, 3, 3);
                Label(meter.Reading is { } volts ? volts.ToString("0.00", CultureInfo.InvariantCulture) + " V" : "- - -", screen.Center.X, screen.Y + 6, Brushes.Black, 13, true);
                Jacks(jacks, (meter.Plus, "+"), (meter.Minus, "-"));
                break;
        }
    }

    private static readonly IBrush Plastic = new SolidColorBrush(Color.FromRgb(0xC8, 0x50, 0x30));

    /// <summary>An object in front of a sensor, or a dashed outline where one can be put.</summary>
    private void Target(Rect area, bool present, IBrush fill) =>
        dc!.DrawRectangle(present ? fill : null, present ? Outline : new Pen(Brushes.Gray, 1, new DashStyle([3, 3], 0)), area, 2, 2);

    /// <summary>A digit in seven segments, all dark when there is none.</summary>
    private void DrawDigit(Rect area, int? digit)
    {
        // The segments a to g of each digit: top, right upper, right lower, bottom, left lower, left upper, middle.
        string[] lit = ["abcdef", "bc", "abdeg", "abcdg", "bcfg", "acdfg", "acdefg", "abc", "abcdefg", "abcdfg"];
        double middle = area.Center.Y;
        (char Name, Point From, Point To)[] segments =
        [
            ('a', area.TopLeft, area.TopRight), ('b', area.TopRight, new Point(area.Right, middle)), ('c', new Point(area.Right, middle), area.BottomRight),
            ('d', area.BottomLeft, area.BottomRight), ('e', new Point(area.X, middle), area.BottomLeft), ('f', area.TopLeft, new Point(area.X, middle)),
            ('g', new Point(area.X, middle), new Point(area.Right, middle)),
        ];
        var dark = new SolidColorBrush(Color.FromRgb(0x30, 0x10, 0x10));
        foreach (bool on in new[] { false, true })
        {
            foreach (var (name, from, to) in segments.Where(s => on == (digit is { } d && lit[d].Contains(s.Name))))
            {
                dc!.DrawLine(new Pen(on ? LedRed : dark, 5, lineCap: PenLineCap.Round), from, to);
            }
        }
    }

    /// <summary>A light for each of an encoder's outputs.</summary>
    private void Channels(Part encoder, double x, double y)
    {
        foreach (string channel in new[] { "A", "B", "Z" })
        {
            dc!.DrawEllipse(Potential.Plus24 == Station!.PotentialOf(encoder.Terminal(channel)) ? LedAmber : LedOff, null, new Point(x, y), 5, 5);
            Label(channel, x, y + 7, Brushes.Black, 9);
            x += 24;
        }
    }

    /// <summary>A motor's disc, with a mark that shows how far it has turned.</summary>
    private void Disc(Point center, double radius, double degrees)
    {
        double angle = degrees * Math.PI / 180;
        dc!.DrawEllipse(Brushes.Black, null, center, radius, radius);
        dc.DrawEllipse(null, new Pen(Brushes.Silver, 2), center, radius - 4, radius - 4);
        dc.DrawEllipse(LabelYellow, null, new Point(center.X + (radius - 8) * Math.Sin(angle), center.Y - (radius - 8) * Math.Cos(angle)), 4, 4);
        dc.DrawEllipse(Brushes.Silver, null, center, 4, 4);
    }

    private void NoPower(PoweredPart part, Rect area)
    {
        if (!part.HasPower)
        {
            Label("No power", area.Right - 30, area.Y + 5, Brushes.Firebrick, 9);
        }
    }

    private void DrawTank(Tank tank, Rect area)
    {
        var wall = new Rect(area.X + 78, area.Y + 34, 84, 96);
        var water = new SolidColorBrush(Color.FromRgb(0x50, 0xA0, 0xE0));
        double full = wall.Height - 8;
        dc!.FillRectangle(Brushes.White, wall);
        dc.FillRectangle(water, new Rect(wall.X, wall.Bottom - full * tank.Level, wall.Width, full * tank.Level));
        dc.DrawLine(new Pen(Brushes.Black, 2), wall.TopLeft, wall.BottomLeft);
        dc.DrawLine(new Pen(Brushes.Black, 2), wall.BottomLeft, wall.BottomRight);
        dc.DrawLine(new Pen(Brushes.Black, 2), wall.TopRight, wall.BottomRight);
        void Valve(double x, double y, string name, bool open)
        {
            dc!.DrawLine(new Pen(open ? water : Brushes.Gray, 6), new Point(x - 24, y), new Point(x + 24, y));
            dc.DrawEllipse(open ? LedGreen : LedOff, Outline, new Point(x, y), 7, 7);
            Label(name, x, y + 10, Brushes.Black, 9);
        }
        Valve(wall.X - 24, wall.Y + 6, "Fill", tank.Filling);
        Valve(wall.Right + 24, wall.Bottom - 6, "Drain", tank.Draining);
        if (tank.Filling)
        {
            dc.DrawLine(new Pen(water, 4), new Point(wall.X + 4, wall.Y + 6), new Point(wall.X + 4, wall.Bottom - 2));
        }
        foreach (var (at, name) in new[] { (Tank.LowAt, "LOW"), (Tank.HighAt, "HIGH") })
        {
            double y = wall.Bottom - full * at;
            dc.DrawRectangle(tank.HasPower && tank.Level >= at ? LedAmber : LedOff, Outline, new Rect(wall.Right - 6, y - 4, 12, 8));
            Label(name, wall.Right - 19, y - 5, Brushes.Black, 8);
        }
        Label($"{100 * tank.Level:0}%", wall.Center.X, wall.Center.Y - 8, Brushes.Black, 14, true);
        if (tank.RunsOver)
        {
            Label("Overflowing", wall.Center.X, wall.Y - 13, Brushes.Firebrick, 9);
        }
    }

    private void DrawModule(DeviceModule module, PartKind kind, Rect area)
    {
        switch (kind.Key)
        {
            case "ButtonsAndLights":
                DrawButtonsAndLights(module.Id, $"{module.Id}: pushbuttons and lights", area);
                break;
            case "RelayPanel":
                DrawRelayPanel(area, module.Id, module.Device<Relay>("K"), module.Device<Light>("LED"));
                break;
            default:
                DrawSwitchBox(module, area);
                break;
        }
    }

    /// <summary>The box of switches and lights: the lights in the upper row, each above its jack, and the switches below.</summary>
    private void DrawSwitchBox(DeviceModule box, Rect area)
    {
        dc!.DrawRectangle(BoxBlue, Outline, area, 5, 5);
        Label(box.Id, area.Center.X, area.Y + 4, Brushes.White, 11, true);
        double X(int column) => area.X + 25 + 40 * column;
        for (int i = 0; i < 9; ++i)
        {
            Label($"DO {i}", X(i), area.Y + 20, Brushes.White, 9);
            Lamp(box.Device<Light>($"DO{i}"), new Rect(X(i) - 11, area.Y + 34, 22, 22));
            Jack(box.Terminal($"DO{i}"), X(i), area.Y + 74);
        }
        for (int i = 0; i < 6; ++i)
        {
            double x = i < 2 ? X(0) + 5 + 50 * i : X(i) + 24;
            Label($"DI {i}", x, area.Y + 94, Brushes.White, 9);
            var device = box.Device<Switch>($"DI{i}");
            if (SwitchKind.Selector == device.Kind)
            {
                Selector(device, new Point(x, area.Y + 130));
            }
            else
            {
                Pushbutton(device, new Rect(x - 13, area.Y + 117, 26, 26), Color.FromRgb(0x20, 0x90, 0x30));
            }
            Jack(box.Terminal($"DI{i}"), x, area.Y + 170);
        }
        foreach (var (name, x) in new[] { ("24V", X(7) + 5), ("0V", X(8) + 2) })
        {
            Jack(box.Terminal(name), x, area.Y + 170);
            Label(name, x, area.Y + 148, Brushes.White, 9);
        }
    }

    private void PushKey(string text, Rect area, Action run)
    {
        dc!.DrawRectangle(Palette.Tab, ThinGray, area, 3, 3);
        Label(text, area.Center.X, area.Center.Y - 6, Brushes.Black, 9);
        hits.Add(new ActionHit(area, run));
    }

    private void DrawConveyor(Conveyor conveyor, Rect area)
    {
        double left = area.X + 24;
        double length = area.Width - 130;
        double belt = area.Y + 84;
        double At(double position) => left + length * position;
        PushKey("Add metal part", new Rect(area.X + 10, area.Y + 6, 84, 18), () => Placed(conveyor, true));
        PushKey("Add plastic part", new Rect(area.X + 100, area.Y + 6, 84, 18), () => Placed(conveyor, false));
        PushKey("Clear", new Rect(area.Right - 52, area.Y + 6, 42, 18), conveyor.Clear);

        // The belt, with marks that move, and the slide below the diverter.
        beltOffset = 0 == conveyor.Direction ? beltOffset : (beltOffset + conveyor.Direction * 0.6 + 16) % 16;
        var slide = new StreamGeometry();
        using (var g = slide.Open())
        {
            g.BeginFigure(new Point(At(Conveyor.DiverterAt) - 16, belt + 12), true);
            g.LineTo(new Point(At(Conveyor.DiverterAt) + 24, belt + 12));
            g.LineTo(new Point(At(Conveyor.DiverterAt) + 40, belt + 52));
            g.LineTo(new Point(At(Conveyor.DiverterAt), belt + 52));
            g.EndFigure(true);
        }
        dc!.DrawGeometry(Brushes.LightGray, ThinGray, slide);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x38, 0x3C, 0x40)), Outline, new Rect(left - 14, belt - 12, length + 28, 24), 12, 12);
        for (double x = left - 8 + beltOffset; x < left + length + 8; x += 16)
        {
            dc.DrawLine(new Pen(Brushes.DimGray, 1), new Point(x, belt - 9), new Point(x, belt + 9));
        }
        foreach (var (position, name, on) in new[] { (Conveyor.OpticalAt, "Optical", conveyor.SeesPart), (Conveyor.InductiveAt, "Inductive", conveyor.SeesMetal) })
        {
            var sensor = new Rect(At(position) - 6, belt - 32, 12, 16);
            dc.DrawRectangle(ControllerFill, Outline, sensor, 2, 2);
            dc.DrawEllipse(on ? LedAmber : LedOff, null, new Point(sensor.Center.X, sensor.Y + 5), 3, 3);
            Label(name, sensor.Center.X, sensor.Y - 12, Brushes.Black, 8);
        }
        var hinge = new Point(At(Conveyor.DiverterAt) - 12, belt - 14);
        dc.DrawLine(new Pen(conveyor.Diverting ? Palette.Selection : Brushes.SteelBlue, 5, lineCap: PenLineCap.Round), hinge,
            conveyor.Diverting ? new Point(hinge.X + 30, belt + 10) : new Point(hinge.X + 32, belt - 15));
        Label("Diverter", hinge.X + 16, belt - 44, Brushes.Black, 8);
        foreach (var item in conveyor.Items)
        {
            dc.DrawEllipse(item.IsMetal ? Brushes.Silver : new SolidColorBrush(Color.FromRgb(0xC8, 0x50, 0x30)), Outline, new Point(At(item.Position), belt), 10, 9);
        }
        string Count((int Metal, int Plastic) bin) => $"{bin.Metal} metal, {bin.Plastic} plastic";
        Label("Slide: " + Count(conveyor.OnSlide), At(Conveyor.DiverterAt) - 78, belt + 34, Brushes.Black, 9);
        Label("Off the end:", area.Right - 48, belt - 14, Brushes.Black, 9);
        Label($"{conveyor.OffEnd.Metal} metal", area.Right - 48, belt - 1, Brushes.Black, 9);
        Label($"{conveyor.OffEnd.Plastic} plastic", area.Right - 48, belt + 11, Brushes.Black, 9);
        string[] names = ["24V", "0V", "FWD", "REV", "DIV", "OPT", "IND"];
        for (int i = 0; i < names.Length; ++i)
        {
            double x = area.X + 30 + 48 * i;
            Jack(conveyor.Terminal(names[i]), x, area.Bottom - 26);
            Label(names[i], x, area.Bottom - 16, Brushes.Black, 8);
        }
        if (!conveyor.HasPower)
        {
            Label("No power", area.Right - 48, area.Bottom - 30, Brushes.Firebrick, 10);
        }
    }

    private double beltOffset;

    private void Placed(Conveyor conveyor, bool metal)
    {
        if (!conveyor.Place(metal))
        {
            Message?.Invoke("There is a part at the start of the belt already.");
        }
    }

    private void DrawMicro820(Micro820Terminals micro, Rect area)
    {
        var controller = micro.Controller;
        bool powered = controller.IsPowered;
        bool active = ReferenceEquals(controller, Active);
        dc!.DrawRectangle(ControllerFill, active ? new Pen(Palette.Selection, 3) : Outline, area, 5, 5);
        void Block(string[] names, double y, double labelY)
        {
            dc!.FillRectangle(new SolidColorBrush(Color.FromRgb(0x3C, 0x8C, 0x58)), new Rect(area.X + 88, y - 12, 26 * names.Length + 4, 24), 3);
            for (int i = 0; i < names.Length; ++i)
            {
                double x = area.X + 103 + 26 * i;
                Jack(micro.Terminal(names[i]), x, y);
                int copy = names[i].IndexOf('(', StringComparison.Ordinal);
                Label(copy < 0 ? names[i] : names[i][..copy], x, labelY, Brushes.Black, 7);
            }
        }
        Block(Micro820Terminals.InputBlock, area.Y + 18, area.Y + 33);
        Block(micro.OutputBlock, area.Bottom - 18, area.Bottom - 42);

        // The status lights: run and fault, then a number for each input and output, lit as the real one lights it.
        double left = area.X + 10;
        bool faulted = ControllerMode.Faulted == controller.Mode;
        foreach (var (text, row, on, brush) in new[] { ("RUN", 0, ControllerMode.Run == controller.Mode && null == controller.Suspension, LedGreen), ("FAULT", 1, faulted, LedRed) })
        {
            dc.FillRectangle(powered && on ? brush : LedOff, new Rect(left, area.Y + 14 + 14 * row, 14, 8));
            var label = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, 8, Brushes.Black);
            dc.DrawText(label, new Point(left + 18, area.Y + 12 + 14 * row));
        }
        void Points(string title, bool[] points, double y, int columns)
        {
            var label = new FormattedText(title, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, 8, Brushes.DimGray);
            dc!.DrawText(label, new Point(left, y));
            for (int i = 0; i < points.Length; ++i)
            {
                var cell = new Rect(left + 18 * (i % columns), y + 12 + 14 * (i / columns), 16, 12);
                dc.FillRectangle(powered && points[i] ? LedAmber : LedOff, cell, 2);
                Label(i.ToString(CultureInfo.InvariantCulture), cell.Center.X, cell.Y + 1, Brushes.Black, 8);
            }
        }
        Points("IN", micro.Io.FieldInputs, area.Y + 52, 4);
        Points("OUT", null == micro.Io.Pulsing ? micro.Io.FieldOutputs : [.. micro.Io.FieldOutputs[..6], micro.Io.Pulsing.Value.Share > 0], area.Y + 120, 4);

        double center = area.X + 88 + 210;
        if (micro.Io.Pulsing is { } pulsing)
        {
            Label($"PWM on output 6: {pulsing.Hertz} Hz, on {100 * pulsing.Share:0.#}% of the time", center, area.Y + 137, Brushes.DarkGreen, 9);
        }
        Label(micro.Label, center, area.Y + 60, Brushes.Black, 20, true);
        Label($"Micro820  {micro.Model.Catalog}", center, area.Y + 86, Brushes.DimGray, 11);
        string state = !powered ? "No power: wire +DC24 and -DC24 to the supply"
            : faulted ? "Faulted" : ControllerMode.Run == controller.Mode ? null != controller.Suspension ? $"Suspended by SUS {controller.Suspension}" : "Running" : "Program mode";
        Label(state, center, area.Y + 106, powered && !faulted ? Brushes.DarkGreen : Brushes.Firebrick, 12);
        Label(active ? "Its program is open" : "Click here to open its program", center, area.Y + 124, Brushes.DimGray, 10);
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
