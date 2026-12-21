// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia.Media;

namespace PLCSim.App;

/// <summary>PLCSim's own colors, in one place so that its panes, tabs, and ladder match.</summary>
internal static class Palette
{
    /// <summary>The strip behind the tabs, the panes' title bars, and the status bar.</summary>
    public static readonly IBrush Title = Rgb(0x24, 0x4B, 0x4A);
    /// <summary>The toolbar's background.</summary>
    public static readonly IBrush Toolbar = Rgb(0xF1, 0xF5, 0xF2);
    /// <summary>The tab in front.</summary>
    public static readonly IBrush ActiveTab = Rgb(0xFF, 0xFF, 0xFF);
    /// <summary>The other tabs, and the column titles of a grid.</summary>
    public static readonly IBrush Tab = Rgb(0xD3, 0xE1, 0xDC);
    /// <summary>A Toolbox category.</summary>
    public static readonly IBrush Category = Rgb(0xE0, 0xEB, 0xE6);
    /// <summary>A Toolbox entry under the pointer.</summary>
    public static readonly IBrush Hover = Rgb(0xF8, 0xE3, 0xC8);
    /// <summary>The margin with the rung or line numbers.</summary>
    public static readonly IBrush Gutter = Rgb(0xF1, 0xF5, 0xF2);
    /// <summary>An instruction's box.</summary>
    public static readonly IBrush Box = Rgb(0xF6, 0xF3, 0xEA);
    /// <summary>The name at the top of an instruction's box.</summary>
    public static readonly IBrush BoxHeader = Rgb(0xE6, 0xDE, 0xCA);
    /// <summary>The outline of an instruction's box.</summary>
    public static readonly IBrush BoxOutline = Rgb(0xB5, 0xAA, 0x90);
    /// <summary>A rung's comment.</summary>
    public static readonly IBrush Comment = Rgb(0xE9, 0xF1, 0xEE);
    /// <summary>What is selected, and where a drag would drop.</summary>
    public static readonly IBrush Selection = Rgb(0xC2, 0x5E, 0x0A);
    /// <summary>The background of a selected rung.</summary>
    public static readonly IBrush SelectedRung = new SolidColorBrush(Color.FromArgb(0x1C, 0xD9, 0x7A, 0x1A));
    /// <summary>An entry of the project tree that opens a tab.</summary>
    public static readonly IBrush OpensTab = Rgb(0x1B, 0x55, 0x52);

    private static SolidColorBrush Rgb(byte red, byte green, byte blue) => new(Color.FromRgb(red, green, blue));
}
