// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.App;

/// <summary>A row of the tag grid: a tag, an alias tag, or a member, element, or bit of a tag opened with its
/// arrow.</summary>
public sealed class TagRow(string tagName, string path, string label, int depth, string aliasFor, string dataType, bool canOpen, bool isOpen)
{
    private string value = "";
    private string description = "";

    /// <summary>The tag's name.</summary>
    public string TagName { get; } = tagName;

    /// <summary>What follows the tag's name to reach the row's value: ".PRE", "[2]", or nothing for the tag.</summary>
    public string Path { get; } = path;

    /// <summary>The name as the grid shows it.</summary>
    public string Label { get; } = label;

    public int Depth { get; } = depth;

    public string AliasFor { get; } = aliasFor;

    public string DataType { get; } = dataType;

    public bool CanOpen { get; } = canOpen;

    public bool IsOpen { get; } = isOpen;

    public string Key => TagName + Path;

    /// <summary>Raised when the value or the description changes.</summary>
    public event Action? Changed;

    public string Value
    {
        get => value;
        set
        {
            if (value != this.value)
            {
                this.value = value;
                Changed?.Invoke();
            }
        }
    }

    public string Description
    {
        get => description;
        set
        {
            if (value != description)
            {
                description = value;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>True when the rows are the same but for value and description.</summary>
    public bool SameAs(TagRow other) => Key == other.Key && AliasFor == other.AliasFor && DataType == other.DataType && IsOpen == other.IsOpen
        && CanOpen == other.CanOpen;
}

/// <summary>
/// A tags tab: the tags of the controller or of one program in a grid with the columns of Studio 5000's tag windows
/// (Name, Value, Alias For, Data Type, Description). An arrow opens a structure, an array, or an integer's bits. Below
/// the grid are the selected tag's name, type, and description, the value of the selected row, and a row to add a tag.
/// Double-clicking a row, or Enter, goes to its value.
/// </summary>
public sealed class TagsView : UserControl
{
    private const string Columns = "250,170,180,110,*";
    private static readonly IBrush Red = Brushes.Firebrick;
    private static readonly IBrush Green = Brushes.DarkGreen;

    private readonly TextBlock header = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
    private readonly ListBox list = new() { FontSize = 12 };
    private readonly HashSet<string> open = [];
    private readonly TextBox newName = new() { PlaceholderText = "New tag name", MinWidth = 200 };
    private readonly ComboBox newType = new() { MinWidth = 100 };
    private readonly TextBox newLength = new() { PlaceholderText = "dimensions", Width = 104 };
    private readonly TextBox newAliasFor = new() { PlaceholderText = "Alias for (optional)", MinWidth = 180 };
    private readonly TextBox name = new() { PlaceholderText = "Name", MinWidth = 200 };
    private readonly ComboBox type = new() { MinWidth = 100 };
    private readonly TextBox length = new() { PlaceholderText = "dimensions", Width = 104 };
    private readonly TextBox description = new() { PlaceholderText = "Description", MinWidth = 300 };
    private readonly TextBox member = new() { PlaceholderText = "Member or element, such as .SP or [2]", MinWidth = 240 };
    private readonly TextBox value = new() { PlaceholderText = "Value", MinWidth = 160 };
    private readonly TextBox initial = new() { PlaceholderText = "Initial value, such as 5 or T#3s", MinWidth = 220 };
    private readonly CheckBox retained = new() { Content = "Keep without power" };
    private readonly StackPanel microLine;
    private readonly Button change = new() { Content = "Change name or type" };
    private readonly Button delete = new() { Content = "Delete tag" };
    private readonly Button setDescription = new() { Content = "Set description" };
    private readonly Control editor;
    private List<TagRow> rows = [];
    private bool refreshing;

    /// <summary>True while the Value box has something typed that has not been set. It stays there when the box loses the focus, as
    /// it does when Set value is pressed, until it is set or another place is chosen.</summary>
    private bool hasTypedValue;
    private string? shown;
    private Controller? controller;
    private Core.Program? program;

    public TagsView()
    {
        var add = new Button { Content = "Add tag" };
        add.Click += (_, _) => AddTag();
        change.Click += (_, _) => ChangeTag();
        delete.Click += (_, _) => DeleteTag();
        setDescription.Click += (_, _) => SetDescription();
        var setValue = new Button { Content = "Set value" };
        setValue.Click += (_, _) => SetValue();
        member.TextChanged += (_, _) => ShowValue(forAnotherPlace: true);
        value.TextChanged += (_, _) => hasTypedValue |= value.Text != shownValue;
        value.KeyDown += (_, e) =>
        {
            if (Key.Escape == e.Key)
            {
                ShowValue(forAnotherPlace: true);
                e.Handled = true;
            }
        };
        OnEnter(value, SetValue);
        OnEnter(description, SetDescription);
        OnEnter(name, ChangeTag);
        OnEnter(newName, AddTag);
        list.ItemTemplate = new FuncDataTemplate<TagRow>((row, _) => null == row ? new Panel() : Draw(row));
        // Rows as low as Studio 5000's, with the columns under their titles.
        list.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x))
        {
            Setters = { new Avalonia.Styling.Setter(PaddingProperty, new Thickness(0, 2)), new Avalonia.Styling.Setter(MinHeightProperty, 0.0) },
        });
        list.SelectionChanged += (_, _) => ShowSelected();
        list.DoubleTapped += (_, _) => EditValue();
        OnEnter(list, EditValue);

        var titles = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Background = Palette.Tab };
        foreach (var (title, column) in new[] { "Name", "Value", "Alias For", "Data Type", "Description" }.Select((t, i) => (t, i)))
        {
            var text = new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0 == column ? 24 : 4, 3) };
            Grid.SetColumn(text, column);
            titles.Children.Add(text);
        }
        static StackPanel Line(params Control[] controls)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            line.Children.AddRange(controls);
            return line;
        }
        var setInitial = new Button { Content = "Set initial value" };
        setInitial.Click += (_, _) => SetInitial();
        OnEnter(initial, SetInitial);
        retained.IsCheckedChanged += (_, _) => SetRetained();
        ToolTip.SetTip(retained, "Retain the variable's value while the controller has no power (400 bytes in all)");
        microLine = Line(initial, setInitial, retained);
        editor = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(0, 6, 0, 0),
            IsVisible = false,
            Children = { Line(name, type, length, change, delete), Line(description, setDescription), Line(member, value, setValue), microLine },
        };
        var adder = Line(newName, newType, newLength, newAliasFor, add);
        adder.Margin = new Thickness(0, 6, 0, 0);
        var dock = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(titles, Dock.Top);
        DockPanel.SetDock(adder, Dock.Bottom);
        DockPanel.SetDock(editor, Dock.Bottom);
        dock.Children.AddRange([header, titles, adder, editor, list]);
        Content = dock;
    }

    /// <summary>Raised with a message for the message line, and its color.</summary>
    public event Action<string, IBrush>? Message;

    /// <summary>Raised when a tag is added, deleted, or changed, so rungs must be verified again. True when rungs were
    /// changed to follow it.</summary>
    public event Action<bool>? TagsChanged;

    /// <summary>Raised when a value was entered in the grid's fields.</summary>
    public event Action? ValueSet;

    /// <summary>Asks whether the project may be edited in ways only Program mode allows (delete, rename, retype).</summary>
    public Func<bool>? CheckProgramMode { get; set; }

    /// <summary>Shows a program's tags, or with no program the controller's.</summary>
    public void Show(Controller controller, Core.Program? program, string title)
    {
        if (!ReferenceEquals(this.controller, controller) || !ReferenceEquals(this.program, program))
        {
            open.Clear();
            rows = [];
            shown = null;
            list.ItemsSource = null;
            editor.IsVisible = false;
        }
        this.controller = controller;
        this.program = program;
        header.Text = title;
        var types = OperandEditor.TypeNames(controller);
        string chosen = newType.SelectedItem as string ?? "BOOL";
        newType.ItemsSource = types;
        newType.SelectedItem = types.Contains(chosen) ? chosen : "BOOL";
        microLine.IsVisible = null != controller.Micro820;
        type.ItemsSource = types;
        shown = null;
        Refresh();
        ShowSelected();
    }

    private TagScope Scope => program?.Tags ?? controller!.Tags;

    private TagRow? Selected => list.SelectedItem as TagRow;

    /// <summary>Brings the grid up to date. The rows stay while only values change, so the selection and scrolling
    /// do too.</summary>
    public void Refresh()
    {
        if (null == controller)
        {
            return;
        }
        var now = new List<TagRow>();
        // A Micro820 shows its I/O and system variables, but has none of Logix's status flags (S:FS and the others).
        foreach (var tag in Scope.Tags.Where(tag => !Scope.IsSystem(tag) || (null != controller.Micro820 && !tag.Name.StartsWith("S:", StringComparison.Ordinal)) || tag.Name.StartsWith("Local:", StringComparison.Ordinal) || tag.Name.StartsWith('_')))
        {
            AddRows(now, tag);
        }
        foreach (var (alias, target) in Scope.Aliases)
        {
            var place = Resolve(alias);
            now.Add(new TagRow(alias, "", alias, 0, target, place is { } p ? p.IsBoolean ? "BOOL" : p.Type.Name : "", false, false)
            {
                Value = place?.Format() ?? "",
            });
        }
        if (now.Count == rows.Count && now.Zip(rows).All(pair => pair.First.SameAs(pair.Second)))
        {
            foreach (var (from, to) in now.Zip(rows))
            {
                to.Value = from.Value;
                to.Description = from.Description;
            }
            ShowValue();
            return;
        }
        string? selected = Selected?.Key;
        refreshing = true;
        rows = now;
        list.ItemsSource = rows;
        list.SelectedIndex = null == selected ? -1 : rows.FindIndex(row => row.Key == selected);
        if (list.SelectedIndex >= 0)
        {
            list.ScrollIntoView(list.SelectedIndex);
        }
        refreshing = false;
        ShowSelected();
    }

    /// <summary>Selects a tag, or a member or element of one that is open.</summary>
    public void Select(string key)
    {
        int index = rows.FindIndex(row => string.Equals(row.Key, key, StringComparison.OrdinalIgnoreCase));
        list.SelectedIndex = index;
        if (index >= 0)
        {
            // Once the editor below has taken its space.
            Avalonia.Threading.Dispatcher.UIThread.Post(() => list.ScrollIntoView(index), Avalonia.Threading.DispatcherPriority.Background);
        }
    }

    /// <summary>Opens or closes a row's members, elements, or bits.</summary>
    public void Toggle(string key)
    {
        if (!open.Remove(key))
        {
            open.Add(key);
        }
        Refresh();
    }

    private void AddRows(List<TagRow> now, Tag tag)
    {
        bool isOpen = open.Contains(tag.Name);
        now.Add(new TagRow(tag.Name, "", tag.Name, 0, "", tag.TypeText, tag.IsArray || HasParts(tag.Ref), isOpen)
        {
            Value = tag.IsArray ? "{...}" : Summary(tag.Ref),
            Description = tag.Description.ReplaceLineEndings(" "),
        });
        if (!isOpen)
        {
            return;
        }
        if (tag.IsArray)
        {
            var index = new int[tag.Dimensions.Count];
            for (int i = 0; i < tag.Length; ++i)
            {
                string at = $"[{string.Join(',', index)}]";
                AddRow(now, tag.Name, at, tag.Name + at, tag.Element(i), 1);
                for (int d = index.Length - 1; d >= 0 && ++index[d] == tag.Dimensions[d]; --d)
                {
                    index[d] = 0; // the last dimension changes fastest
                }
            }
        }
        else
        {
            AddParts(now, tag.Name, "", tag.Name, tag.Ref, 1);
        }
    }

    private static bool HasParts(DataRef place) => place is { IsBit: false, Type: StructType or AtomicType { Bits: > 0 } };

    private void AddRow(List<TagRow> now, string tagName, string path, string label, DataRef place, int depth)
    {
        bool isOpen = open.Contains(tagName + path);
        now.Add(new TagRow(tagName, path, label, depth, "", place.IsBoolean ? "BOOL" : place.Type.Name, HasParts(place), isOpen) { Value = Summary(place) });
        if (isOpen)
        {
            AddParts(now, tagName, path, label, place, depth + 1);
        }
    }

    /// <summary>The members of a structure, or the bits of an integer.</summary>
    private void AddParts(List<TagRow> now, string tagName, string path, string label, DataRef place, int depth)
    {
        if (place.Type is AtomicType { Bits: var bits })
        {
            for (int i = 0; i < bits; ++i)
            {
                AddRow(now, tagName, $"{path}.{i}", $"{label}.{i}", place with { Bit = i }, depth);
            }
            return;
        }
        foreach (var part in ((StructType)place.Type).Members.Where(m => !m.Hidden))
        {
            string partPath = $"{path}.{part.Name}";
            string partLabel = $"{label}.{part.Name}";
            if (0 == part.Length)
            {
                AddRow(now, tagName, partPath, partLabel, place.Member(part), depth);
                continue;
            }
            bool isOpen = open.Contains(tagName + partPath);
            now.Add(new TagRow(tagName, partPath, partLabel, depth, "", $"{part.Type.Name}[{part.Length}]", true, isOpen) { Value = "{...}" });
            if (isOpen)
            {
                for (int i = 0; i < part.Length; ++i)
                {
                    AddRow(now, tagName, $"{partPath}[{i}]", $"{partLabel}[{i}]",
                        DataRef.ElementOf(place.Buffer, place.Offset + part.Offset, part.Type, part.Length, i), depth + 1);
                }
            }
        }
    }

    /// <summary>A value as the grid shows it. A closed timer, counter, control, or PID shows its main members, where
    /// Studio 5000 shows only {...}.</summary>
    private static string Summary(DataRef place)
    {
        if (place.IsBit || place.Type is AtomicType || place.IsString)
        {
            return place.Format();
        }
        long Integer(string part) => place.Member(part)!.Value.GetInteger();
        string Real(string part) => place.Member(part)!.Value.GetReal().ToString("G5", CultureInfo.InvariantCulture);
        return place.Type == StructType.Timer || place.Type == StructType.Counter ? $"PRE {Integer("PRE")} ACC {Integer("ACC")}"
            : place.Type == StructType.Control ? $"LEN {Integer("LEN")} POS {Integer("POS")}"
            : place.Type == StructType.Pid ? $"SP {Real("SP")} PV {Real("PV")} OUT {Real("OUT")}"
            : "{...}";
    }

    private Control Draw(TagRow row)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Background = Brushes.Transparent };
        TextBlock Cell(string text, int column, double left = 4)
        {
            var cell = new TextBlock { Text = text, Margin = new Thickness(left, 0, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
            return cell;
        }
        double indent = 14 * row.Depth;
        Cell(row.Label, 0, 24 + indent);
        if (row.CanOpen)
        {
            var arrow = new Border
            {
                Width = 20,
                Margin = new Thickness(2 + indent, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new TextBlock { Text = row.IsOpen ? "▾" : "▸", Foreground = Brushes.DimGray, HorizontalAlignment = HorizontalAlignment.Center },
            };
            arrow.PointerPressed += (_, e) =>
            {
                Toggle(row.Key);
                e.Handled = true;
            };
            grid.Children.Add(arrow);
        }
        var valueCell = Cell(row.Value, 1);
        valueCell.FontFamily = new FontFamily("Consolas, Menlo, monospace");
        Cell(row.AliasFor, 2);
        Cell(row.DataType, 3);
        var descriptionCell = Cell(row.Description, 4);
        void Update()
        {
            valueCell.Text = row.Value;
            descriptionCell.Text = row.Description;
        }
        grid.AttachedToVisualTree += (_, _) =>
        {
            row.Changed += Update;
            Update();
        };
        grid.DetachedFromVisualTree += (_, _) => row.Changed -= Update;
        return grid;
    }

    // The selected tag --------------------------------------------------------------------------------------------

    private void ShowSelected()
    {
        if (refreshing)
        {
            return;
        }
        var row = Selected;
        editor.IsVisible = null != row;
        if (row?.Key == shown)
        {
            return;
        }
        shown = row?.Key;
        if (null == row)
        {
            return;
        }
        var tag = Scope.Find(row.TagName);
        bool own = null == tag || !Scope.IsSystem(tag);
        name.Text = row.TagName;
        name.IsEnabled = own;
        change.IsEnabled = own;
        delete.IsEnabled = own;
        type.SelectedItem = null == tag ? null : OperandEditor.TypeNames(controller).FirstOrDefault(t => t == tag.Type.Name);
        type.IsEnabled = own && null != tag;
        length.Text = null == tag ? "" : string.Join(',', tag.Dimensions);
        length.IsEnabled = own && null != tag;
        description.Text = tag?.Description ?? "";
        description.IsEnabled = own && null != tag;
        setDescription.IsEnabled = own && null != tag;
        member.Text = row.Path;
        initial.Text = tag?.Initial ?? "";
        retained.IsChecked = tag?.IsRetained ?? false;
        microLine.IsEnabled = own && null != tag && !Core.Micro800.MicroTypes.IsInstance(tag.Type);
        if (value.IsFocused)
        {
            list.Focus();
        }
        ShowValue(forAnotherPlace: true);
    }

    private void EditValue()
    {
        if (null != SelectedPlace(out _))
        {
            value.Focus();
            value.SelectAll();
        }
    }

    private DataRef? Resolve(string text)
    {
        try
        {
            return Operand.Parse(text).Resolve(program?.Tags, controller!.Tags);
        }
        catch (OperandException)
        {
            return null;
        }
    }

    /// <summary>The place the selected tag and the member box name, or null with the reason.</summary>
    private DataRef? SelectedPlace(out string? problem)
    {
        problem = null;
        if (Selected is not { } row)
        {
            return null;
        }
        try
        {
            var place = Operand.Parse(row.TagName + (member.Text ?? "").Trim()).Resolve(program?.Tags, controller!.Tags);
            if (place.Type is AtomicType || place.IsString)
            {
                return place;
            }
            problem = $"A {place.Type.Name} has no single value: choose one of its members.";
        }
        catch (OperandException exception)
        {
            problem = exception.Message;
        }
        return null;
    }

    private string shownValue = "";

    /// <summary>Shows the value now in the Value box, unless one is being typed there.</summary>
    private void ShowValue(bool forAnotherPlace = false)
    {
        hasTypedValue &= !forAnotherPlace;
        if (hasTypedValue || (value.IsFocused && !forAnotherPlace))
        {
            return;
        }
        value.Text = shownValue = SelectedPlace(out _)?.Format() ?? "";
    }

    /// <summary>Sets a value, as Studio 5000's Monitor Tags view does, in either mode.</summary>
    private void SetValue()
    {
        if (Selected is not { } row)
        {
            return;
        }
        string place = row.TagName + (member.Text ?? "").Trim();
        CrashLog.Note($"set {place} to {value.Text}");
        var target = SelectedPlace(out string? problem);
        problem ??= target?.SetFromText(value.Text ?? "");
        if (null == problem)
        {
            hasTypedValue = false;
            ValueSet?.Invoke();
        }
        Message?.Invoke(problem ?? $"{place} is {target?.Format()}.", null == problem ? Green : Red);
        Refresh();
    }

    private void SetInitial()
    {
        if (Selected is { } row && Scope.Find(row.TagName) is { } tag && false != CheckProgramMode?.Invoke())
        {
            CrashLog.Note($"set the initial value of {tag.Name} to {initial.Text}");
            string? problem = tag.SetInitial(initial.Text ?? "");
            Message?.Invoke(problem ?? (0 == tag.Initial.Length ? $"{tag.Name} starts at 0." : $"{tag.Name} starts at {tag.Initial}, and has that value now."), null == problem ? Green : Red);
            Refresh();
        }
    }

    private void SetRetained()
    {
        if (!refreshing && Selected is { } row && Scope.Find(row.TagName) is { } tag && retained.IsChecked is { } keep && keep != tag.IsRetained)
        {
            tag.IsRetained = keep;
            Message?.Invoke($"{tag.Name} {(keep ? "keeps its value" : "goes back to its initial value")} when the power goes. {controller!.RetainedBytes} of {Controller.RetainedLimit} bytes are kept.", Green);
        }
    }

    private void SetDescription()
    {
        if (Selected is { } row && Scope.Find(row.TagName) is { } tag)
        {
            CrashLog.Note($"describe tag {tag.Name}");
            tag.Description = (description.Text ?? "").Trim();
            Refresh();
        }
    }

    /// <summary>Gives the selected tag the name, type, and number of elements entered. Rungs and alias tags follow a new
    /// name.</summary>
    private void ChangeTag()
    {
        if (Selected is not { } row || false == CheckProgramMode?.Invoke())
        {
            return;
        }
        string newTagName = (name.Text ?? "").Trim();
        CrashLog.Note($"change tag {row.TagName} to {newTagName} ({type.SelectedItem}, {length.Text})");
        if (!TryDimensions(length, out var dimensions))
        {
            return;
        }
        try
        {
            bool renamed = newTagName != row.TagName;
            if (renamed)
            {
                TagEdit.Rename(controller!, program, row.TagName, newTagName);
            }
            if (Scope.Find(newTagName) is { } tag && type.SelectedItem is string typeName && controller!.UserTypes.Find(typeName) is { } newType
                && (newType != tag.Type || !dimensions.SequenceEqual(tag.Dimensions)))
            {
                TagEdit.ChangeType(Scope, newTagName, newType, dimensions);
            }
            open.Clear();
            Refresh();
            Select(newTagName);
            Message?.Invoke(renamed ? $"{row.TagName} is now {newTagName}, in the rungs that use it too." : $"Changed {newTagName}.", Green);
            TagsChanged?.Invoke(renamed);
        }
        catch (ArgumentException exception)
        {
            Message?.Invoke(exception.Message, Red);
        }
    }

    private void DeleteTag()
    {
        if (Selected is not { } row || false == CheckProgramMode?.Invoke())
        {
            return;
        }
        CrashLog.Note($"delete tag {row.TagName}");
        Scope.Remove(row.TagName);
        Refresh();
        TagsChanged?.Invoke(false);
        Message?.Invoke($"Deleted {row.TagName}. Rungs that use it no longer verify until a tag of that name is created.", Green);
    }

    // Adding a tag ------------------------------------------------------------------------------------------------

    private bool TryDimensions(TextBox box, out int[] dimensions)
    {
        dimensions = OperandEditor.ParseDimensions(box.Text) ?? [];
        if (null != OperandEditor.ParseDimensions(box.Text))
        {
            return true;
        }
        Message?.Invoke("Array dimensions are one to three numbers, such as 10 or 4,5; leave them empty for a tag that is not an array.", Red);
        return false;
    }

    /// <summary>Adds a tag, or an alias tag when Alias for is filled in; its target must exist, as Studio 5000
    /// requires.</summary>
    private void AddTag()
    {
        string added = (newName.Text ?? "").Trim();
        string target = (newAliasFor.Text ?? "").Trim();
        CrashLog.Note($"add tag {added} ({newType.SelectedItem}, {newLength.Text}, alias for {target})");
        if (!TryDimensions(newLength, out var dimensions))
        {
            return;
        }
        try
        {
            if (target.Length > 0)
            {
                Operand.Parse(target).Resolve(program?.Tags, controller!.Tags);
                Scope.AddAlias(added, target);
            }
            else
            {
                Scope.Add(new Tag(added, controller!.UserTypes.Find((string)newType.SelectedItem!)!, dimensions));
            }
            newName.Text = "";
            newLength.Text = "";
            newAliasFor.Text = "";
            Refresh();
            Select(added);
            Message?.Invoke($"Added {added}.", Green);
            TagsChanged?.Invoke(false);
        }
        catch (Exception exception) when (exception is ArgumentException or OperandException)
        {
            Message?.Invoke(exception.Message, Red);
        }
    }

    private static void OnEnter(Control control, Action action) => control.KeyDown += (_, e) =>
    {
        if (Key.Enter == e.Key)
        {
            action();
            e.Handled = true;
        }
    };
}
