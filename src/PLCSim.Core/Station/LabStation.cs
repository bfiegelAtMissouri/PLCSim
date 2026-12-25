// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.IO;

namespace PLCSim.Core.Station;

/// <summary>
/// The lab station: a 1769-L16ER-BB1B with its 24 V supply, the frame's panels (a DC relay with jacks, an indicator light on
/// a stand, the operator panel, the motor, the analog panel, and three relays in the controller bay), and the desk
/// modules (a box of selector switches, pushbuttons, and lights, two LabVolt 3201-00 Push Buttons and Lights modules,
/// and a LabVolt 3205-00 jack box). Which controller points the desk box and the 3205-00 are wired to is not known yet;
/// the wiring here is a placeholder listed in GAPS.md. The analog panel's knob drives channel 0 of the 1734-IE2V and its
/// meter shows channel 0 of the 1734-OE2V, also placeholders; its rocker switch powers the whole station.
/// </summary>
public static class LabStation
{
    public const int DeskInputs = 6;
    public const int DeskOutputs = 9;

    /// <summary>The slot of the 1734-IE2V (placeholder: the lab's I/O configuration lists two expansion modules).</summary>
    public const int AnalogInputSlot = 2;

    /// <summary>The slot of the 1734-OE2V (placeholder).</summary>
    public const int AnalogOutputSlot = 3;

    /// <summary>The slots a student can add POINT I/O modules in. The controller takes six such modules.</summary>
    public const int FirstFreeSlot = 4, LastSlot = 7;

    /// <summary>
    /// Adds the station's two POINT I/O analog modules to the controller's expansion I/O, unless it has them already:
    /// a 1734-IE2V and a 1734-OE2V with the default 50 ms RPI. Their slots and names are placeholders until an exported
    /// lab project shows them (GAPS.md).
    /// </summary>
    public static (AnalogInputModule Input, AnalogOutputModule Output) AddAnalogModules(Controller controller)
    {
        var input = controller.Modules.OfType<AnalogInputModule>().FirstOrDefault();
        if (null == input)
        {
            input = new AnalogInputModule("Analog_In", "1734-IE2V", AnalogInputSlot, 2, AnalogLayout.RpiMicroseconds);
            controller.AddModule(input);
        }
        var output = controller.Modules.OfType<AnalogOutputModule>().FirstOrDefault();
        if (null == output)
        {
            output = new AnalogOutputModule("Analog_Out", "1734-OE2V", AnalogOutputSlot, 2, AnalogLayout.RpiMicroseconds);
            controller.AddModule(output);
        }
        return (input, output);
    }

    public static Station Create(Controller controller)
    {
        var station = new Station { LogixController = controller };
        var inputModule = controller.Modules.OfType<DiscreteModule>().First(m => m.FieldInputs.Length > 0);
        var outputModule = controller.Modules.OfType<DiscreteModule>().First(m => m.FieldOutputs.Length > 0);
        var supply = station.Add(new Supply24("PS", "24 V DC supply"));
        var inputs = station.Add(new InputTerminals("IN", "DC inputs", inputModule));
        var outputs = station.Add(new OutputTerminals("OUT", "DC outputs", outputModule));

        // The desk box: DI 0 and DI 1 are selector switches, DI 2 to DI 5 pushbuttons, DO 0 to DO 8 lights.
        // Placeholder wiring: DI n from +24 V to input n; DO n from output n to 0 V.
        for (int i = 0; i < DeskInputs; ++i)
        {
            var kind = i < 2 ? SwitchKind.Selector : SwitchKind.Pushbutton;
            var device = station.Add(new Switch($"DI{i}", $"DI {i}", kind));
            station.Wire(supply.Plus, device.A);
            station.Wire(device.B, inputs.Point(i));
        }
        for (int i = 0; i < DeskOutputs; ++i)
        {
            var light = station.Add(new Light($"DO{i}", $"DO {i}", i < 5 ? LightColor.Green : LightColor.Red));
            station.Wire(outputs.Point(i), light.Plus);
            station.Wire(light.Minus, supply.Minus);
        }

        // Two LabVolt 3201-00 modules: pushbuttons 1 and 2 normally open, 3 normally closed, each between two yellow
        // jacks; lights L1 to L3 between a red (+) and a black (-) jack.
        foreach (string module in new[] { "LV1", "LV2" })
        {
            for (int i = 1; i <= 3; ++i)
            {
                station.Add(new Switch($"{module}_PB{i}", $"{i}", SwitchKind.Pushbutton, 3 == i, JackColor.Yellow));
            }
            var colors = new[] { LightColor.Red, LightColor.Amber, LightColor.Green };
            for (int i = 1; i <= 3; ++i)
            {
                station.Add(new Light($"{module}_L{i}", $"L{i}", colors[i - 1], JackColor.Red, JackColor.Black));
            }
        }

        // The DC relay panel: a two-pole relay with its coil and contacts on jacks, and a 24 V light on jacks.
        station.Add(new Relay("KR", "DC Relay", 2, JackColor.Red, jackContacts: true));
        station.Add(new Light("KR_LED", "24V LED", LightColor.Green, JackColor.Red, JackColor.Black));

        // The red indicator light on the stand, between a red (taken as +) and a blue (taken as -) jack.
        station.Add(new Light("STAND", "Indicator", LightColor.Red, JackColor.Red, JackColor.Blue));

        // The LabVolt 3205-00 jack box. Placeholder wiring: red is +24 V, black is 0 V, jacks 1 to 4 go to inputs 8 to
        // 11, and jacks 5 to 8 to outputs 12 to 15.
        var box = station.Add(new JackStrip("TB", "Terminal strip",
            Enumerable.Range(1, 8).Select(i => (i.ToString(System.Globalization.CultureInfo.InvariantCulture), JackColor.Yellow))
                .Concat([("24V", JackColor.Red), ("0V", JackColor.Black), ("BLUE", JackColor.Blue),
                    ("Y1", JackColor.Yellow), ("Y2", JackColor.Yellow), ("Y3", JackColor.Yellow), ("GND", JackColor.Green)])));
        station.Wire(box.Terminal("24V"), supply.Plus);
        station.Wire(box.Terminal("0V"), supply.Minus);
        for (int i = 1; i <= 4; ++i)
        {
            station.Wire(box.Terminal($"{i}"), inputs.Point(7 + i));
            station.Wire(box.Terminal($"{i + 4}"), outputs.Point(11 + i));
        }

        // The three relays in the controller bay (their wiring is not known yet, so they are not connected).
        for (int i = 1; i <= 3; ++i)
        {
            station.Add(new Relay($"K{i}", $"Relay {i}", 2));
        }

        // Panels drawn but not yet simulated.
        station.Add(new Fixture("HMI", "Operator panel"));
        station.Add(new Fixture("MOTOR", "Motor") { Knob = 0.5 });
        var (analogIn, analogOut) = AddAnalogModules(controller);
        station.Add(new AnalogPanel("ANALOG", "Analog panel", controller, supply, analogIn, 0, analogOut, 0) { Knob = 0.3 });
        station.Solve();
        return station;
    }
}
