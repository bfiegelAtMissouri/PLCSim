// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using PLCSim.Core.Instructions;

namespace PLCSim.App;

/// <summary>
/// The instruction toolbox, with the categories students will find in Studio 5000: a search box over
/// collapsible categories, Common (Rung, Branch, Branch Level) first and the instruction categories after it in
/// alphabetical order, each instruction listed by mnemonic and name, in the order and with the names the v38 Toolbox
/// shows for the L16ER (alphabetical by name). Only the instructions PLCSim simulates are listed; GAPS.md lists the
/// rest of the v38 Toolbox. Clicking an entry adds it at the selected place in the ladder.
/// </summary>
public sealed class Toolbox : UserControl
{
    /// <summary>The categories and their entries (an entry's key is its mnemonic, or Rung, Branch, or Leg), with the
    /// names the Studio 5000 toolbox shows for them.</summary>
    private static readonly (string Category, (string Key, string Name)[] Items)[] Categories =
    [
        ("Common", [("Rung", "Rung"), ("Branch", "Branch"), ("Leg", "Branch Level")]),
        ("Advanced Math", [("LOG", "Log Base 10"), ("LN", "Natural Log"), ("EXPT", "X To Power Of Y")]),
        ("Alarms", [("ALMA", "Analog Alarm"), ("ALMD", "Digital Alarm")]),
        ("ASCII Conversion",
        [
            ("DTOS", "DINT to String"), ("LOWER", "Lower Case"), ("RTOS", "Real to String"), ("STOD", "String To DINT"),
            ("STOR", "String to Real"), ("UPPER", "Upper Case"),
        ]),
        ("ASCII String",
        [
            ("DELETE", "Delete Characters From String"), ("MID", "Extract part of String"), ("FIND", "Find a String"),
            ("INSERT", "Insert String into a String"), ("CONCAT", "String Concatenate"),
        ]),
        ("Bit",
        [
            ("XIO", "Examine Off"), ("XIC", "Examine On"), ("ONS", "One Shot"), ("OSF", "One Shot Falling"),
            ("OSR", "One Shot Rising"), ("OTE", "Output Energize"), ("OTL", "Output Latch"), ("OTU", "Output Unlatch"),
        ]),
        ("Compare",
        [
            ("CMP", "Compare"), ("EQ", "Equal"), ("GT", "Greater Than (A>B)"), ("GE", "Grtr Than or Eql (A>=B)"),
            ("LT", "Less Than (A<B)"), ("LE", "Less Than or Eql (A<=B)"), ("LIMIT", "Limit Test (CIRC)"),
            ("MEQ", "Mask Equal"), ("NE", "Not Equal"),
        ]),
        ("Compute/Math",
        [
            ("ABS", "Absolute Value"), ("ADD", "Add"), ("CPT", "Compute"), ("DIV", "Divide"), ("MOD", "Modulo"),
            ("MUL", "Multiply"), ("NEG", "Negate"), ("SQRT", "Square Root"), ("SUB", "Subtract"),
        ]),
        ("File/Misc.",
        [
            ("AVE", "Average"), ("FAL", "File Arithmetic and Logic"), ("COP", "File Copy"), ("FLL", "File Fill"),
            ("FSC", "File Search and Compare"), ("CPS", "File Synchronous Copy"),
            ("SIZE", "Size in Elements"), ("SRT", "Sort"), ("STD", "Standard Deviation"),
        ]),
        ("File/Shift",
        [
            ("BSL", "Bit Shift Left"), ("BSR", "Bit Shift Right"), ("FFL", "FIFO Load"), ("FFU", "FIFO Unload"),
            ("LFL", "LIFO Load"), ("LFU", "LIFO Unload"),
        ]),
        ("For/Break", [("BRK", "Break"), ("FOR", "For")]),
        ("Input/Output", [("GSV", "Get System Value"), ("IOT", "Immediate Output"), ("SSV", "Set System Value")]),
        ("Math Conversions",
        [
            ("RAD", "Degrees To Radians"), ("BCD_TO", "From BCD"), ("DEG", "Radians To Degrees"), ("TO_BCD", "To BCD"),
            ("TRUNC", "Truncate"),
        ]),
        ("Move/Logical",
        [
            ("BTD", "Bit Distribute"), ("AND", "Bitwise AND"), ("XOR", "Bitwise Exclusive OR"),
            ("OR", "Bitwise Inclusive OR"), ("NOT", "Bitwise NOT"), ("CLR", "Clear"), ("MVM", "Masked Move"),
            ("MOVE", "Move"), ("SWPB", "Swap Byte"),
        ]),
        ("Program Control",
        [
            ("AFI", "Always False"), ("JMP", "Jump to Label"), ("JSR", "Jump to Subroutine"), ("LBL", "Label"),
            ("MCR", "Master Control Reset"), ("NOP", "No Operation"), ("RET", "Return from Subroutine"),
            ("SBR", "Subroutine Label"), ("TND", "Temporary End"), ("EVENT", "Trigger Event Task"), ("UID", "User Interrupt Disable"),
            ("UIE", "User Interrupt Enable"),
        ]),
        ("Sequencer", [("SQI", "Sequencer Input"), ("SQL", "Sequencer Load"), ("SQO", "Sequencer Output")]),
        ("Special", [("DTR", "Data Transition"), ("DDT", "Diagnostic Detect"), ("FBC", "File Bit Comparison"), ("PID", "PID")]),
        ("Timer/Counter",
        [
            ("CTD", "Count Down"), ("CTU", "Count Up"), ("RES", "Reset"), ("RTO", "Retentive Timer On Delay"),
            ("TOF", "Timer Off Delay"), ("TON", "Timer On Delay"),
        ]),
        ("Trigonometry",
        [
            ("ACOS", "Arccosine"), ("ASIN", "Arcsine"), ("ATAN", "Arctangent"), ("COS", "Cosine"), ("SIN", "Sine"),
            ("TAN", "Tangent"),
        ]),
    ];

    /// <summary>The Micro820's instructions, in the groups 2080-RM001 puts them in.</summary>
    private static readonly (string Category, (string Key, string Name)[] Items)[] MicroCategories =
    [
        ("Ladder", [("Rung", "Rung"), ("Branch", "Branch"), ("Leg", "Branch Level")]),
        ("Contacts", [("XIC", "Direct Contact"), ("XIO", "Reverse Contact"), ("P_CONTACT", "Pulse Rising Edge Contact"), ("N_CONTACT", "Pulse Falling Edge Contact")]),
        ("Coils",
        [
            ("OTE", "Direct Coil"), ("REV_COIL", "Reverse Coil"), ("OTL", "Set Coil"), ("OTU", "Reset Coil"),
            ("P_COIL", "Pulse Rising Edge Coil"), ("N_COIL", "Pulse Falling Edge Coil"),
        ]),
        ("Timers", [("TON", "On-Delay Timer"), ("TOF", "Off-Delay Timer"), ("TP", "Pulse Timer"), ("TONOFF", "On-Delay and Off-Delay"), ("TDF", "Time Difference"),
            ("DOY", "Days of the Year"), ("TOW", "Times of the Week")]),
        ("Counters", [("CTU", "Count Up"), ("CTD", "Count Down"), ("CTUD", "Count Up and Down"), ("RA_HSCPlugIn", "High-Speed Counter Plug-In")]),
        ("Boolean", [("R_TRIG", "Rising Edge"), ("F_TRIG", "Falling Edge"), ("SR", "Set Dominant"), ("RS", "Reset Dominant"), ("MUX4B", "One of 4 BOOLs"),
            ("MUX8B", "One of 8 BOOLs"), ("TTABLE", "Truth Table")]),
        ("Compare",
        [
            ("EQ", "Equal"), ("NE", "Not Equal"), ("LT", "Less Than"), ("LE", "Less or Equal"), ("GT", "Greater Than"), ("GE", "Greater or Equal"),
        ]),
        ("Arithmetic",
        [
            ("ADD", "Addition"), ("SUB", "Subtraction"), ("MUL", "Multiplication"), ("DIV", "Division"), ("MOD", "Remainder"), ("NEG", "Negate"),
            ("ABS", "Absolute Value"), ("SQRT", "Square Root"), ("POW", "Power"), ("EXPT", "Integer Power"), ("LOG", "Logarithm, Base 10"), ("TRUNC", "Truncate"),
            ("SIN", "Sine"), ("COS", "Cosine"), ("TAN", "Tangent"), ("ASIN", "Arc Sine"), ("ACOS", "Arc Cosine"), ("ATAN", "Arc Tangent"), ("RAND", "Random Number"),
            ("MOVE", "Move"),
        ]),
        ("Binary",
        [
            ("AND_MASK", "AND Bits"), ("OR_MASK", "OR Bits"), ("XOR_MASK", "XOR Bits"), ("NOT_MASK", "NOT Bits"), ("SHL", "Shift Left"), ("SHR", "Shift Right"),
            ("ROL", "Rotate Left"), ("ROR", "Rotate Right"),
        ]),
        ("Data Manipulation", [("AVERAGE", "Running Average"), ("COP", "Copy"), ("MIN", "Minimum"), ("MAX", "Maximum")]),
        ("Process Control",
        [
            ("DERIVATE", "Rate of Change"), ("HYSTER", "Hysteresis"), ("INTEGRAL", "Integral over Time"), ("IPIDCONTROLLER", "PID Controller"), ("LIMIT", "Limit"), ("PWM", "Pulse Width Modulation"), ("SCALER", "Scale a Value"),
            ("STACKINT", "Stack of Integers"), ("TND", "End This Cycle"), ("SUS", "Suspend"),
        ]),
        ("Alarm", [("LIM_ALRM", "Limit Alarm")]),
        ("String",
        [
            ("ASCII", "Code of a Character"), ("CHAR", "Character of a Code"), ("DELETE", "Delete Characters"), ("FIND", "Find Characters"), ("INSERT", "Insert Characters"),
            ("LEFT", "Left Part"), ("MID", "Middle Part"), ("MLEN", "Length"), ("REPLACE", "Replace Characters"), ("RIGHT", "Right Part"),
        ]),
        ("Input/Output", [("IIM", "Read Inputs Now"), ("IOM", "Write Outputs Now"), ("RTC_READ", "Read the Clock"), ("RTC_SET", "Set the Clock")]),
        ("Interrupt", [("STIS", "Start a Timed Interrupt"), ("UID", "Disable an Interrupt"), ("UIE", "Enable an Interrupt")]),
        ("Data Conversion",
        [
            ("ANY_TO_BOOL", "To BOOL"), ("ANY_TO_DINT", "To DINT"), ("ANY_TO_INT", "To INT"), ("ANY_TO_LINT", "To LINT"), ("ANY_TO_REAL", "To REAL"),
            ("ANY_TO_SINT", "To SINT"), ("ANY_TO_STRING", "To STRING"), ("ANY_TO_TIME", "To TIME"), ("ANY_TO_UDINT", "To UDINT"), ("ANY_TO_UINT", "To UINT"), ("ANY_TO_USINT", "To USINT"),
        ]),
        ("Program Control", [("JMP", "Jump"), ("LBL", "Label"), ("RET", "Return")]),
    ];

    private static readonly IBrush CategoryFill = Palette.Category;
    private static readonly IBrush HoverFill = Palette.Hover;
    private static readonly IBrush IconBrush = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x88));

    private const double IconFontSize = 10;

    private readonly TextBox search = new() { PlaceholderText = "Search", Margin = new Thickness(4) };
    private readonly List<(StackPanel Items, TextBlock Arrow, Border Header, List<(Control Row, string Key, string Name)> Rows)> groups = [];
    private readonly HashSet<string> collapsed = [];

    public Toolbox()
    {
        search.TextChanged += (_, _) => Filter();
        var note = new TextBlock
        {
            Text = "Only the instructions PLCSim simulates are listed.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = Brushes.DimGray,
            Margin = new Thickness(6, 8),
        };
        list.Children.Add(note);
        ShowFamily(micro: false);
        var panel = new DockPanel();
        var title = PaneHeader("Toolbox");
        DockPanel.SetDock(title, Dock.Top);
        DockPanel.SetDock(search, Dock.Top);
        panel.Children.AddRange([title, search, new ScrollViewer { Content = list }]);
        Content = panel;
    }

    private readonly StackPanel list = new();
    private bool? shownMicro;
    private bool shownDiagram;

    /// <summary>What a function block diagram has in place of rungs, contacts, and coils.</summary>
    private static readonly (string Category, (string Key, string Name)[] Items)[] DiagramCategories =
    [
        ("Diagram", [("Input", "Variable or Value"), ("Output", "Output Variable")]),
        ("Logic", [("AND", "AND"), ("OR", "OR"), ("XOR", "Exclusive OR"), ("NOT", "NOT")]),
    ];

    /// <summary>Lists the instructions of a Logix controller or of a Micro820.</summary>
    public void ShowFamily(bool micro, bool diagram = false)
    {
        if (micro == shownMicro && diagram == shownDiagram)
        {
            return;
        }
        shownMicro = micro;
        shownDiagram = diagram;
        foreach (var group in groups)
        {
            list.Children.Remove(group.Header);
            list.Children.Remove(group.Items);
        }
        groups.Clear();
        foreach (var (category, items) in diagram ? [.. DiagramCategories, .. MicroCategories.Where(c => c.Category is not ("Ladder" or "Contacts" or "Coils" or "Program Control"))]
            : micro ? MicroCategories : Categories)
        {
            AddCategory(category, items, list.Children.Count - 1); // before the note
        }
        Filter();
    }
    private const string AddOns = "Add-On";
    private const string Blocks = "User-Defined";

    /// <summary>Lists a Micro800 project's own functions and function blocks in a category of their own.</summary>
    public void ShowBlocks(IEnumerable<Core.Micro800.MicroBlockDefinition> definitions) => ShowOwn(Blocks, [.. definitions.Select(d => (d.Name, d.Name))]);

    /// <summary>Lists the project's Add-On Instructions in a category of their own.</summary>
    public void ShowAddOns(IEnumerable<Core.Instructions.AddOnDefinition> definitions) => ShowOwn(AddOns, [.. definitions.Select(d => (d.Name, d.Name))]);

    private void ShowOwn(string category, (string, string)[] items)
    {
        if (groups.FindIndex(group => category == (string)group.Header.Tag!) is var at and >= 0)
        {
            list.Children.Remove(groups[at].Header);
            list.Children.Remove(groups[at].Items);
            groups.RemoveAt(at);
        }
        if (items.Length > 0)
        {
            AddCategory(category, items, 2); // after Common
        }
        Filter();
    }

    /// <summary>Adds a category's header and rows, at the end or at a place in the list.</summary>
    private void AddCategory(string category, (string Key, string Name)[] items, int at = -1)
    {
        var arrow = new TextBlock { Text = "▾", Width = 14, Foreground = Brushes.DimGray };
        var header = new Border
        {
            Background = CategoryFill,
            Padding = new Thickness(6, 3),
            Margin = new Thickness(0, 1, 0, 0),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { arrow, new TextBlock { Text = category, FontWeight = FontWeight.SemiBold, FontSize = 13 } },
            },
        };
        var rows = new StackPanel();
        var entries = new List<(Control, string, string)>();
        // One width for the whole category keeps its names in line, and leaves room for its longest mnemonic.
        double iconWidth = Math.Max(44, items.Max(item => Icon(item.Key).Length) * IconFontSize * 0.62 + 6);
        foreach (var (key, name) in items)
        {
            var row = Row(key, name, iconWidth);
            rows.Children.Add(row);
            entries.Add((row, key, name));
        }
        string captured = category;
        header.PointerPressed += (_, _) =>
        {
            if (!collapsed.Remove(captured))
            {
                collapsed.Add(captured);
            }
            Filter();
        };
        header.Tag = category;
        at = at < 0 ? list.Children.Count : at;
        list.Children.Insert(at, header);
        list.Children.Insert(at + 1, rows);
        groups.Add((rows, arrow, header, entries));
    }

    /// <summary>Raised when an entry is clicked, with its key (a mnemonic, or Rung, Branch, or Leg).</summary>
    public event Action<string>? ItemChosen;

    /// <summary>A pane's title bar.</summary>
    public static Border PaneHeader(string text) => new()
    {
        Background = Palette.Title,
        Padding = new Thickness(8, 4),
        Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 13 },
    };

    /// <summary>Contacts, coils, and operators by their symbols, and the others by name.</summary>
    private static string MicroIcon(string key) => key switch
    {
        "Input" => "( )─",
        "Output" => "─( )",
        "AND" => "&",
        "OR" => ">=1",
        "XOR" => "=1",
        "NOT" => "1",
        "XIC" => "┤ ├",
        "XIO" => "┤/├",
        "P_CONTACT" => "┤P├",
        "N_CONTACT" => "┤N├",
        "OTE" => "( )",
        "REV_COIL" => "(/)",
        "OTL" => "(S)",
        "OTU" => "(R)",
        "P_COIL" => "(P)",
        "N_COIL" => "(N)",
        "IPIDCONTROLLER" => "PID",
        _ => Core.Micro800.MicroInstructionSet.Find(key)?.BoxTitle ?? "[ ]", // one of the project's own
    };

    /// <summary>What a row shows before the name: a symbol, a mnemonic, or a plain box for one of the project's own.</summary>
    private string Icon(string key) => key switch
    {
        "Rung" => "├─┤",
        "Branch" => "└┬┘",
        "Leg" => "└─┘",
        _ when true == shownMicro => MicroIcon(key),
        _ => null == InstructionSet.Find(key) ? "[ ]" : key,
    };

    private Control Row(string key, string name, double iconWidth)
    {
        string tip = key switch
        {
            "Rung" => "Add a rung below the selected one (Ctrl+R)",
            "Branch" => "Add a branch around the selected instruction, or at the selected place",
            "Leg" => "Add a level (leg) to the selected branch",
            _ => $"{key}: {(true == shownMicro ? Core.Micro800.MicroInstructionSet.Find(key) : InstructionSet.Find(key))?.Title ?? name}",
        };
        var row = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(22, 3, 4, 3),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock
                    {
                        Text = Icon(key), Width = iconWidth, FontSize = IconFontSize, Foreground = IconBrush, VerticalAlignment = VerticalAlignment.Center,
                        FontFamily = new FontFamily("Consolas, Menlo, monospace"),
                    },
                    new TextBlock { Text = name, FontSize = 13 },
                },
            },
        };
        ToolTip.SetTip(row, tip);
        row.PointerEntered += (_, _) => row.Background = HoverFill;
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        row.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed)
            {
                ItemChosen?.Invoke(key);
                e.Handled = true;
            }
        };
        return row;
    }

    /// <summary>Shows the entries that match the search text; while searching, every category with a match is open.</summary>
    private void Filter()
    {
        string text = (search.Text ?? "").Trim();
        bool searching = text.Length > 0;
        foreach (var (items, arrow, header, rows) in groups)
        {
            int shown = 0;
            foreach (var (row, key, name) in rows)
            {
                bool match = !searching || key.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || name.Contains(text, StringComparison.OrdinalIgnoreCase);
                row.IsVisible = match;
                shown += match ? 1 : 0;
            }
            bool open = searching || !collapsed.Contains((string)header.Tag!);
            header.IsVisible = shown > 0;
            items.IsVisible = open && shown > 0;
            arrow.Text = open ? "▾" : "▸";
        }
    }
}
