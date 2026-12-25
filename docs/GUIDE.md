# PLCSim student guide

PLCSim lets you write, run, and test programs for a programmable logic controller (PLC) on your own computer. It is for
practice between lab sessions. It does not replace the lab's software or the real controllers, and it is not affiliated
with Rockwell Automation.

It simulates two controllers. Use the part of this guide for the one in your course:

| Controller | In PLCSim | The lab's software |
| --- | --- | --- |
| CompactLogix 1769-L16ER-BB1B | The lab station, already wired | Studio 5000 Logix Designer |
| Micro820 2080-LC20-20QWB or 20QBB | A bench that you wire yourself | Connected Components Workbench (CCW) |

## Start PLCSim

Download the zip file for your computer from the Releases page of PLCSim's GitHub repository, unzip it, and open PLCSim.
Nothing else needs to be installed.

- **Windows:** the file ending in `win-x64.zip`. If Windows warns about an unrecognized app, choose More info, then Run
  anyway.
- **Mac:** the file ending in `osx-arm64.zip` for Apple silicon (M1 and later), or `osx-x64.zip` for an Intel Mac. The
  first time, macOS refuses to open it. Go to System Settings > Privacy & Security, choose Open Anyway next to the
  message about PLCSim, and confirm.

## The window

![PLCSim running the example on the lab station](images/lab-station.png)

- **Top:** the Program and Run buttons, and the controller's mode and status lights.
- **Left:** the Controller Organizer, which lists the programs and the tags (called variables on a Micro820). Click an
  entry to open it.
- **Middle:** your program, a ladder of numbered rungs.
- **Right:** the Toolbox, which holds the instructions. Type in its search box to find one.
- **Below the program:** the station or bench. Hold the mouse button down to press a pushbutton, click a switch to turn
  it, and turn a knob with the scroll wheel.
- **Bottom:** the selected rung as text, with any errors under it.

A controller has two modes you choose. In **Program** mode you edit, and the outputs are off. In **Run** mode the
controller reads its inputs, works through the rungs from top to bottom, sets its outputs, and starts over, many times a
second. In Run, green bars mark the instructions that are true.

## Part 1: CompactLogix and the lab station

### Try the example

PLCSim opens with an example. The blue box below the program has the lights DO 0 to DO 8, the switches DI 0 and DI 1,
and the pushbuttons DI 2 to DI 5.

1. Click **Run**.
2. Press DI 2 and let go. Light DO 0 turns on and stays on. In rung 0 the Motor contact is beside the Start contact, so
   the rung keeps itself on. This is called a seal-in circuit.
3. Wait 3 seconds. A timer turns on DO 1.
4. Press DI 3. The motor stops, and both lights go off.
5. Press DI 4 five times. A counter turns on DO 5. DI 5 resets it.
6. Turn the Analog In knob with the scroll wheel. The Analog Out meter follows it.

### Write your first rung

1. Click **New**, then **CompactLogix lab station**. You get a program with one empty rung.
2. Click the rung to select it.
3. In the Toolbox, under Bit, click **XIC** (Examine On), and then **OTE** (Output Energize). Each shows a `?` where it
   needs a tag. The "e" beside the rung means that it has an error, because the tags are missing.
4. Click the `?` above XIC, type `Local:1:I.Data.2`, and press Enter. That is input 2, wired to pushbutton DI 2.
5. Click the `?` above OTE, type `Local:1:O.Data.0`, and press Enter. That is output 0, wired to light DO 0.
6. Click **Run**, and hold DI 2 down. DO 0 is lit while you hold it.

You can also type a rung as text at the bottom of the window. This is the same rung:

```logix
XIC(Local:1:I.Data.2)OTE(Local:1:O.Data.0);
```

### Add a timer

Click **Program** first. This makes light DO 1 flash: on for half a second and off for half a second.

1. In the Toolbox, under Common, click **Rung**.
2. Add **XIO** (Examine Off) and **TON** (Timer On Delay) to it.
3. Click the `?` beside Timer and type `Flash`. No tag has that name, so PLCSim offers to create it. Check that the type
   is TIMER, and press Enter.
4. Set the Preset to `1000`. Presets are in milliseconds.
5. Give XIO the tag `Flash.DN`, the timer's done bit. The timer now restarts itself each time it finishes.
6. Add one more rung with **GE** (Greater Than or Equal To) and **OTE**. Give GE `Flash.ACC` (the time so far) and
   `500`, and give OTE `Local:1:O.Data.1`.
7. Click **Run**.

The two rungs as text:

```logix
XIO(Flash.DN)TON(Flash,1000,0);
GE(Flash.ACC,500)OTE(Local:1:O.Data.1);
```

### Practice

Try each one before you look at the answer below it.

1. DO 2 is on only when switches DI 0 and DI 1 are both on.
2. DO 3 is on when either switch is on.
3. DO 4 turns on when you press DI 4, and stays on until you press DI 5.

<details>
<summary>Answers</summary>

```logix
XIC(Local:1:I.Data.0)XIC(Local:1:I.Data.1)OTE(Local:1:O.Data.2);
[XIC(Local:1:I.Data.0),XIC(Local:1:I.Data.1)]OTE(Local:1:O.Data.3);
[XIC(Local:1:I.Data.4),XIC(Local:1:O.Data.4)]XIO(Local:1:I.Data.5)OTE(Local:1:O.Data.4);
```

The square brackets make a branch: two paths side by side. To draw one, use Branch in the Toolbox.
</details>

### Count a fast encoder

An encoder on a motor makes pulses that a program can count to know how far the motor has turned. A fast one makes them
quicker than the controller reads its inputs. A counter module counts them by itself, and the program reads the count.

1. Click **New**, then **CompactLogix lab station**.
2. Click **Add part**, **Counter modules**, and **1734-IK, for the CompactLogix**. The module, CT4, goes in slot 4, so its tags
   are `Local:4:I` and `Local:4:O`.
3. Click **Add part**, **Encoders, stepper, and servo**, and **Motor with fast encoder**.
4. Click **Settings...** on CT4. Choose **Encoder X4** and the **5 kHz** filter, and click **OK**. The default filter, 50 Hz,
   would not let such fast pulses through.
5. Add these leads.

| From | To | Why |
| --- | --- | --- |
| Terminal strip 24 V | ME1, 24V | Power for the encoder |
| Terminal strip 0 V | ME1, 0V | Power for the encoder |
| ME1, A | CT4, A | The encoder's first signal |
| ME1, B | CT4, B | Its second, which tells the direction |
| ME1, 0V | CT4, Aret | The return of A |
| CT4, Aret | CT4, Bret | The return of B |
| Terminal strip 24 V | ME1, M+ | The motor runs |
| ME1, 0V | ME1, M- | The motor's return |

6. Enter these two rungs, and click **Run**. DI 4 sets the count to 0, and DO 0 comes on after 20 turns of 1000 counts.

```logix
GE(Local:4:I.PresentData,20000)OTE(Local:1:O.Data.0);
XIC(Local:1:I.Data.4)OTE(Local:4:O.Control.0);
```

Studio 5000 may have other names for the members `PresentData` and `Control`, which nobody has checked yet.

### Take your work to the lab

**Save L5X...** writes a file of the type that Studio 5000 imports and exports, and **Open...** reads one. Bringing a
PLCSim file into Studio 5000 has not been tested yet, so keep a copy of your rungs as text too.

## Part 2: Micro820 on a bench

### Try the example

1. Click **New**, then **Micro820 bench, wired example**, and then **Run**.
2. Press the green button and let go. The green light turns on and stays on, and the amber one follows 3 seconds later.
3. Press the red button. Both lights go off.

The red button is normally closed: its input is on until you press it. If its wire breaks, the motor stops, which is the
safe way for a stop button to fail.

### Wire a bench and write a program

![A pushbutton and a light wired to a Micro820](images/micro820-bench.png)

1. Click **New**, then **Empty bench**. The bench has only a 24 V supply.
2. Click **Add part**, then **Micro820 controller...**, and choose **Empty program**.
3. Click **Add part** again. Choose **Buttons and switches**, then **Pushbutton, normally open**. Then add a **Light, green**
   from **Lights and buzzer**. Drag a part to move it.
4. Add these leads. Click one jack and then the other. To remove a lead, right-click it.

| From | To | Why |
| --- | --- | --- |
| Supply +24 V | +DC24 | Power for the controller |
| Supply 0 V | -DC24, lower row | Power for the controller |
| Supply 0 V | COM0 | The return for the inputs |
| Supply +24 V | PB1, left jack | Power for the button |
| PB1, right jack | I-04 | Input 4 |
| Supply +24 V | CM0 | Power for output 0's relay contact |
| O-00 | LT1, red jack | Output 0 |
| LT1, black jack | Supply 0 V | The light's return |

5. Click the rung. In the Toolbox, click **Direct Contact** and then **Direct Coil**.
6. Click the `?` above the contact and enter `_IO_EM_DI_04`. Click the `?` above the coil and enter `_IO_EM_DO_00`.
   These are the controller's own names for input 4 and output 0.
7. Click **Run**, and hold the button down. The light is lit while you hold it.

The rung as text, in the form CCW uses:

```micro
XIC _IO_EM_DI_04 OTE _IO_EM_DO_00
```

When something stays dark, follow the current from +24 V, through the button or the relay contact, and back to 0 V. If
the number of an input lights on the controller, the wiring up to that input works, and the problem is in the program or
after it.

### End a program early

Return ends the program at its rung. The rungs below it do not run in that cycle, so what they control stays as it was.

1. Click **New**, then **Micro820 bench, wired example**, and click the first rung.
2. In the Toolbox, click **Rung**, **Reverse Contact**, and **Return**. Return is under Program Control.
3. Click the `?` above the contact and enter `Stop`.
4. Click **Run**, and press the green button. The green light turns on.
5. Press the red button and hold it. The first rung has turned the motor off, but the light stays on, because the rung
   that would turn it off is not running. Let go, and the light goes off.

The new rung as text:

```micro
XIO Stop RET
```

Be careful with Return for this reason: a rung that must turn something off has to run to do it.

### Copy data

This one is more advanced. Copy (COP) moves bytes as they are, without converting them. A REAL has four bytes and a UINT
has two, so one REAL fills two UINTs.

1. Click **Program**, and click the last rung. In the Toolbox, click **Rung**, **Direct Contact**, and **Copy**. Copy is
   under Data Manipulation.
2. Give the contact `Start`.
3. Fill in the Copy box from the top. PLCSim offers to create the names that are new.

| Input | Enter | Meaning |
| --- | --- | --- |
| Instance | `Copy1`, and keep the type COP | Where the block keeps its data |
| Src | `Speed`, with the type REAL | What to copy |
| SrcOffset | `0` | Start at its first element |
| Dest | `Words[0]`, with the type UINT and 2 elements | Where to copy to |
| DestOffset | `0` | Start at its first element |
| Length | `2` | How many elements of Dest to fill |
| Swap | `FALSE` | Keep the order of the bytes |

4. In the Controller Organizer, click **Global Variables**. Scroll down past the controller's own variables and
   click `Speed`. Type `1.5` in the Value box and click **Set value**.
5. Click **Run**, and press the green button.
6. Click the arrow beside `Words`. `Words[0]` is 0 and `Words[1]` is 16320: the two halves of 1.5 as a REAL stores it.
   To convert a number instead, use a block such as ANY_TO_UINT.

The new rung as text:

```micro
XIC Start COP Copy1 Speed 0 Words[0] 0 2 FALSE ?
```

### Move a slide with a stepper motor

A stepper motor turns by one small step each time its driver gets a pulse. The controller does not measure where the slide
is; it counts the steps. So it must first find a place it knows, called home.

1. Click **New**, then **Micro820 motion bench**, and then **Run**.
2. Click the **>** button on the encoder (EN1) about ten times, or turn its wheel with the scroll wheel. The program counts
   the encoder's pulses into the variable `Target`.
3. Press PB2, the go button. Nothing moves, because the slide has not been home.
4. Press PB1. The slide goes home, one step at a time, and stops when its home sensor comes on.
5. Press PB2 again. The slide goes to the place you set, and the servo's arm (SV1) shows how far it is.

Try this: change the two timers from `T#50ms` to `T#20ms`. The slide moves faster, and the count is still right. The outputs
of this Micro820 are relays, which would wear out if they stepped a real motor all day. Real machines use transistor outputs.

### Hold a motor's speed

1. Click **New**, then **Micro820 motor speed control**, and then **Run**.
2. Turn the switch SS1 on. The motor speeds up to what the knob asks for. Turn the knob with the scroll wheel, and the motor
   follows.
3. Click **Load off** on the motor to put a load on it. It slows down, and the program brings it back to its speed. The meter
   shows that it takes more voltage now.

Output 6 of this Micro820 switches on and off 1000 times each second. The longer it is on each time, the faster the motor turns.
This is called pulse width modulation (PWM). The module PLC1-1 is a high-speed counter that measures the speed from the
encoder.

### Go further

- **New** > **Micro820 sorting conveyor** opens a conveyor that sorts metal parts from plastic ones.
- **Add part** also has parts that move: motors, air cylinders, a heater, a tank, and sensors. Wire 24V and 0V
  first, since they do nothing without power. A buzzer uses the computer's speaker; click the buzzer to mute it.
- Programs can also be written as structured text or a function block diagram. Choose the language beside the **Add
  program** button.
- **Save bench...** keeps the parts, the wires, and the programs in a `.plcsim` file. Only PLCSim opens it; CCW cannot.
- **Copy program for CCW** copies the program so you can paste it into CCW. This has not been tested with CCW yet.

## When something goes wrong

| What you see | What to do |
| --- | --- |
| An "e" beside a rung, or Run does nothing | Click the rung and read the error at the bottom of the window. |
| You cannot edit | Click **Program**. |
| The mode says Faulted | The program did something the controller does not allow, such as using an array element that does not exist. Correct it, click **Clear faults**, and click **Run**. |
| A light turns on in the program but not on the bench | Check the output's wiring and its common (CM0 for O-00). |
| An output behaves strangely | Look for two OTE instructions (or coils) with the same output. The last one wins. |
| You made a mistake | Ctrl+Z undoes a change to a rung (Cmd+Z on a Mac). |
| PLCSim shows a crash report | Choose **Report on GitHub**, or copy the report and send it to your instructor. |

PLCSim asks before it closes or opens another project if you have changes that are not saved.

## How far to trust it

PLCSim follows Rockwell's published descriptions of the controllers, but not everything has been checked on real ones,
and some of the lab station's wiring is still a placeholder. [GAPS.md](../GAPS.md) lists what is missing or unchecked. If
PLCSim and a real controller disagree, believe the controller, and tell your instructor.

Never use PLCSim to decide whether real equipment is safe.
