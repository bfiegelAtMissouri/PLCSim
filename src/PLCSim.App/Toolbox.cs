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
/// The instruction toolbox, modeled on the Toolbox pane of Studio 5000 Logix Designer 38: a search box over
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
        ("Special", [("PID", "PID")]),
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

    private static readonly IBrush CategoryFill = new SolidColorBrush(Color.FromRgb(0xDC, 0xE3, 0xEE));
    private static readonly IBrush HoverFill = new SolidColorBrush(Color.FromRgb(0xC8, 0xD6, 0xEA));
    private static readonly IBrush IconBrush = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x88));

    private readonly TextBox search = new() { PlaceholderText = "Search", Margin = new Thickness(4) };
    private readonly List<(StackPanel Items, TextBlock Arrow, Border Header, List<(Control Row, string Key, string Name)> Rows)> groups = [];
    private readonly HashSet<string> collapsed = [];

    public Toolbox()
    {
        foreach (var (category, items) in Categories)
        {
            AddCategory(category, items);
        }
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
        var panel = new DockPanel();
        var title = PaneHeader("Toolbox");
        DockPanel.SetDock(title, Dock.Top);
        DockPanel.SetDock(search, Dock.Top);
        panel.Children.AddRange([title, search, new ScrollViewer { Content = list }]);
        Content = panel;
    }

    private readonly StackPanel list = new();
    private const string AddOns = "Add-On";

    /// <summary>Lists the project's Add-On Instructions in a category of their own.</summary>
    public void ShowAddOns(IEnumerable<Core.Instructions.AddOnDefinition> definitions)
    {
        if (groups.FindIndex(group => AddOns == (string)group.Header.Tag!) is var at and >= 0)
        {
            list.Children.Remove(groups[at].Header);
            list.Children.Remove(groups[at].Items);
            groups.RemoveAt(at);
        }
        var items = definitions.Select(definition => (definition.Name, definition.Name)).ToArray();
        if (items.Length > 0)
        {
            AddCategory(AddOns, items, 2); // after Common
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
        foreach (var (key, name) in items)
        {
            var row = Row(key, name);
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

    /// <summary>A pane's title bar, as Studio 5000 draws its docked panes.</summary>
    public static Border PaneHeader(string text) => new()
    {
        Background = new SolidColorBrush(Color.FromRgb(0x3B, 0x55, 0x84)),
        Padding = new Thickness(8, 4),
        Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 13 },
    };

    private Control Row(string key, string name)
    {
        string icon = key switch { "Rung" => "├─┤", "Branch" => "└┬┘", "Leg" => "└─┘", _ => key };
        string tip = key switch
        {
            "Rung" => "Add a rung below the selected one (Ctrl+R)",
            "Branch" => "Add a branch around the selected instruction, or at the selected place",
            "Leg" => "Add a level (leg) to the selected branch",
            _ => $"{key}: {InstructionSet.Find(key)?.Title}",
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
                        Text = icon, Width = 44, FontSize = 10, Foreground = IconBrush, VerticalAlignment = VerticalAlignment.Center,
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
