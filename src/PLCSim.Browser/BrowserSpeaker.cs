// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Runtime.InteropServices.JavaScript;
using PLCSim.App;

namespace PLCSim.Browser;

/// <summary>Plays the buzzer's tone with the browser's Web Audio (functions set up in main.js). A browser plays nothing until
/// the page has been clicked, which adding or wiring a buzzer has done.</summary>
internal sealed partial class BrowserSpeaker : ISpeaker
{
    public void Start() => StartTone();

    public void Stop() => StopTone();

    [JSImport("buzzer.start", "main.js")]
    private static partial void StartTone();

    [JSImport("buzzer.stop", "main.js")]
    private static partial void StopTone();
}
