// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.IO;

namespace PLCSim.App;

/// <summary>
/// A stand-in for the lab trainer: a switch for each embedded input and a light for each embedded output. It will
/// be replaced by a drawing of the lab's own trainer once its photos and wiring are in hand.
/// </summary>
public sealed class TrainerPanel : UserControl
{
    private static readonly IBrush LampOff = new SolidColorBrush(Color.FromRgb(0x50, 0x20, 0x20));
    private static readonly IBrush LampOn = new SolidColorBrush(Color.FromRgb(0xFF, 0x40, 0x30));
    private readonly List<(DiscreteModule Module, int Point, Border Lamp)> lamps = [];

    public void Show(Controller controller)
    {
        lamps.Clear();
        var stack = new StackPanel { Spacing = 10, Margin = new Thickness(8) };
        stack.Children.Add(new TextBlock { Text = controller.Model.Catalog, FontWeight = FontWeight.Bold });
        stack.Children.Add(new TextBlock { Text = controller.Model.Description, FontSize = 11, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap });
        foreach (var module in controller.Modules.OfType<DiscreteModule>())
        {
            if (module.FieldInputs.Length > 0)
            {
                stack.Children.Add(new TextBlock { Text = $"Inputs (Local:{module.Slot}:I.Data)", FontWeight = FontWeight.SemiBold });
                var grid = new UniformGrid { Columns = 4 };
                for (int i = 0; i < module.FieldInputs.Length; ++i)
                {
                    int point = i;
                    var toggle = new ToggleButton
                    {
                        Content = $"IN {i}",
                        FontSize = 11,
                        Margin = new Thickness(2),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                    };
                    toggle.IsCheckedChanged += (_, _) => module.FieldInputs[point] = true == toggle.IsChecked;
                    grid.Children.Add(toggle);
                }
                stack.Children.Add(grid);
            }
            if (module.FieldOutputs.Length > 0)
            {
                stack.Children.Add(new TextBlock { Text = $"Outputs (Local:{module.Slot}:O.Data)", FontWeight = FontWeight.SemiBold });
                var grid = new UniformGrid { Columns = 4 };
                for (int i = 0; i < module.FieldOutputs.Length; ++i)
                {
                    var lamp = new Border
                    {
                        Width = 22,
                        Height = 22,
                        CornerRadius = new CornerRadius(11),
                        Background = LampOff,
                        BorderBrush = Brushes.Black,
                        BorderThickness = new Thickness(1),
                    };
                    var cell = new StackPanel { Margin = new Thickness(2, 4), HorizontalAlignment = HorizontalAlignment.Center };
                    cell.Children.Add(lamp);
                    cell.Children.Add(new TextBlock { Text = $"OUT {i}", FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
                    grid.Children.Add(cell);
                    lamps.Add((module, i, lamp));
                }
                stack.Children.Add(grid);
            }
        }
        Content = new ScrollViewer { Content = stack };
    }

    /// <summary>Shows the outputs' present states.</summary>
    public void Refresh()
    {
        foreach (var (module, point, lamp) in lamps)
        {
            lamp.Background = module.FieldOutputs[point] ? LampOn : LampOff;
        }
    }
}
