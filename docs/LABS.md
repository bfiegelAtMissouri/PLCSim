# Labs for instructors

Eight ready-made labs for PLCSim. Each has a goal, a starter file for students, an answer key that runs, and questions for
a report or a discussion. Labs 1 to 5 use the CompactLogix lab station, and labs 6 to 8 a Micro820 on a bench. They need no
hardware and no Rockwell software. Students who are new to PLCSim should do the part of the
[student guide](GUIDE.md) for their controller first.

| Lab | Controller | What it teaches | Time |
| --- | --- | --- | --- |
| [1. Forward and reverse](#1-forward-and-reverse) | CompactLogix | Seal-in circuits, interlocks | 45 min |
| [2. Warn before a start](#2-warn-before-a-start) | CompactLogix | Timers, a sequence | 60 min |
| [3. Count a batch](#3-count-a-batch) | CompactLogix | Counters, reset | 45 min |
| [4. A level alarm](#4-a-level-alarm) | CompactLogix | Analog input and output, scaling, a deadband | 60 min |
| [5. Turn by count](#5-turn-by-count) | CompactLogix | An encoder, a counter module, coasting | 90 min |
| [6. Wire a start/stop circuit](#6-wire-a-startstop-circuit) | Micro820 | Wiring, finding faults | 60 min |
| [7. Keep a tank's level](#7-keep-a-tanks-level) | Micro820 | Sensors, on/off control, detecting a fault | 60 min |
| [8. Hold a motor's speed](#8-hold-a-motors-speed) | Micro820 | Pulse width modulation, feedback | 90 min |

The times are estimates. No class has done these labs yet, so do each one yourself before you assign it.

## How to use them

1. Give students the starter file and the text of the lab. To download a file from GitHub, open it and click the download
   button (Download raw file).
2. Students click **Open...** in PLCSim and choose the file. The station is wired, except in lab 6, and the inputs and
   outputs have names, so students can type `StartButton` instead of an address.
3. Students save their work with **Save L5X...** or **Save bench...** and hand in that file. The parts and wires are in it.
4. To grade it, open the file, click **Run**, and do the steps under "Check it". The keys are one solution each, and others
   can be as good.

The answer keys are public, like the rest of PLCSim, and students can find them. If that matters, change the numbers in a
lab (the times, the size of the batch, the limits), or ask for an explanation of the program and not only the file.

PLCSim is for practice. A program that works in it must still be checked on real equipment by someone qualified, and
nothing here replaces a safety circuit.

## 1. Forward and reverse

**Files:** [starter](labs/1-forward-reverse-start.L5X), [answer key](labs/1-forward-reverse-key.L5X)

A motor turns forward or in reverse. If both of its outputs were on at once, a real motor's supply could be short-circuited.

Write a program so that:

- pressing DI 2 (`ForwardButton`) starts it forward, and pressing DI 3 (`ReverseButton`) starts it in reverse;
- it keeps running after the button is let go, until DI 4 (`StopButton`) is pressed;
- while it runs one way, the button for the other way does nothing.

DO 0 (`Forward`) and DO 1 (`Reverse`) stand for the motor's two outputs.

**Check it:** press DI 2, then DI 3: only DO 0 is lit. Press DI 4, then DI 3: only DO 1 is lit. Press DI 2: nothing changes.

**Questions:**

1. What would happen without the interlock if both buttons were pressed at once?
2. Real motor starters are also interlocked by wiring or by a mechanical part. Why is the program alone not enough?
3. The stop button here is read as on when it is pressed. What happens if its wire breaks? How should it be wired?

<details>
<summary>Answer</summary>

```logix
[XIC(ForwardButton),XIC(Forward)]XIO(StopButton)XIO(Reverse)OTE(Forward);
[XIC(ReverseButton),XIC(Reverse)]XIO(StopButton)XIO(Forward)OTE(Reverse);
```

1. Both outputs would be on.
2. A contact can weld shut, and an output can fail while it is on. The program would not see either one.
3. The stop button would no longer work, and nobody would notice until it was needed. A normally closed button keeps the
   input on, and a broken wire then stops the motor. The contact in the program becomes XIC.
</details>

## 2. Warn before a start

**Files:** [starter](labs/2-start-warning-start.L5X), [answer key](labs/2-start-warning-key.L5X)

A long conveyor must warn people before it moves.

Write a program so that:

- pressing DI 2 (`StartButton`) makes DO 5 (`WarningLight`) flash, half a second on and half a second off, for 5 seconds;
- then the light goes off and DO 0 (`Conveyor`) comes on;
- pressing DI 3 (`StopButton`) stops the conveyor, and during the warning it cancels the start.

**Check it:** press DI 2 and let go. Count the flashes. DO 0 comes on after 5 seconds. Stop it. Start again and press DI 3
during the warning: the conveyor must not start later.

**Questions:**

1. Why does the conveyor's rung need a contact of `Conveyor` itself?
2. What does your program do if the start button is held down the whole time?
3. How would you make the light flash twice as fast in the last 2 seconds?

<details>
<summary>Answer</summary>

```logix
[XIC(StartButton),XIC(Starting)]XIO(StopButton)XIO(Conveyor)OTE(Starting);
XIC(Starting)TON(Warning,5000,0);
[XIC(Warning.DN),XIC(Conveyor)]XIO(StopButton)OTE(Conveyor);
XIC(Starting)XIO(Flash.DN)TON(Flash,1000,0);
XIC(Starting)LT(Flash.ACC,500)OTE(WarningLight);
```

1. The timer is reset as soon as the warning ends, so its done bit is on for one scan only. The conveyor must seal itself in.
2. The same as with a short press.
3. One way: a branch on the last rung that also uses the accumulator of `Warning`, with a flash of 500 ms once it is over
   3000.
</details>

## 3. Count a batch

**Files:** [starter](labs/3-count-a-batch-start.L5X), [answer key](labs/3-count-a-batch-key.L5X)

Parts drop into a box, five to a box. DI 4 (`PartSensor`) stands for the sensor that sees each part.

Write a program so that:

- each press of DI 4 counts one part, however long it is held;
- the fifth part opens the gate, DO 2 (`Gate`), for 2 seconds;
- then the count starts again from 0;
- DI 5 (`ResetButton`) also sets the count to 0.

**Check it:** press DI 4 four times: nothing. A fifth time: DO 2 is lit for 2 seconds. Repeat it to see that the second
batch is right too. Press DI 4 once, then DI 5, then DI 4 four times: DO 2 must stay dark.

**Questions:**

1. Why does holding DI 4 count only once?
2. What does your program do with a part that arrives while the gate is open? What should it do?
3. Add a second counter for the number of full boxes.

<details>
<summary>Answer</summary>

```logix
XIC(PartSensor)CTU(Parts,5,0);
XIC(Parts.DN)OTE(Gate);
XIC(Parts.DN)TON(GateTime,2000,0);
[XIC(GateTime.DN),XIC(ResetButton)]RES(Parts);
```

1. CTU counts when its rung goes from false to true, not while it stays true.
2. This one counts it and then loses it when the count is reset. It is better to subtract 5 than to reset, or to stop the
   parts while the gate is open.
3. One rung before the reset: `XIC(GateTime.DN)CTU(Boxes,1000,0);`
</details>

## 4. A level alarm

**Files:** [starter](labs/4-level-alarm-start.L5X), [answer key](labs/4-level-alarm-key.L5X)

The Analog In knob stands for a level sensor that gives 0 to 10 V for an empty to a full tank. The input module turns it into
0 to 10,000 in the tag `LevelIn`.

Write a program so that:

- a REAL tag, `Level`, holds the level in percent;
- DO 5 (`HighAlarm`) comes on above 80 percent and goes off again only below 75 percent;
- DO 6 (`LowAlarm`) is on below 10 percent;
- the Analog Out meter follows the knob (`MeterOut` takes 0 to 10,000).

**Check it:** turn the knob with the scroll wheel, slowly, up past 80 percent and down again. Watch `Level` in Controller
Tags, or in the rung.

**Questions:**

1. What would the alarm do with a level that moves between 79.9 and 80.1 if it had one limit only?
2. The module reads the sensor every 100 ms. For which processes is that too slow?
3. How would you notice a broken sensor wire with a 0 to 10 V signal? Why do many sensors give 4 to 20 mA?

<details>
<summary>Answer</summary>

```logix
DIV(LevelIn,100.0,Level);
[GT(Level,80.0),XIC(HighAlarm)]GE(Level,75.0)OTE(HighAlarm);
LT(Level,10.0)OTE(LowAlarm);
MOVE(LevelIn,MeterOut);
```

1. It would go on and off again and again. The distance between the two limits is called a deadband.
2. For any that change much in a tenth of a second, such as a pressure surge or a machine's position.
3. A broken wire can look like an empty tank. With 4 to 20 mA, 0 mA is not a valid reading, so a break can be told from an
   empty tank.
</details>

## 5. Turn by count

**Files:** [starter](labs/5-turn-by-count-start.L5X), [answer key](labs/5-turn-by-count-key.L5X)

A motor (ME1) with an encoder makes 4 turns each second. The encoder gives 250 cycles a turn, which is too fast for the
controller's ordinary inputs. A counter module, a 1734-IK (CT4), counts them. It is set to count all four edges of each cycle,
so one turn is 1000 counts. The count is in `Count`, and turning `ClearCount` on sets it to 0.

Write a program so that:

- pressing DI 2 (`StartButton`) clears the count and starts the motor (`Motor`);
- the motor stops after 10 turns, to within a quarter of a turn;
- DI 3 (`StopButton`) stops it at once;
- a REAL tag, `Turns`, holds the turns made.

**Steps:** first turn the motor off at 10,000 counts, and write down where it really stops. Do it three times. Then correct
your program for the difference.

**Check it:** press DI 2 and read the count on CT4 when the motor stands still. It must be between 9,750 and 10,250. Press
DI 2 again: it must work a second time.

**Questions:**

1. How far does the motor coast? What part of that comes from the motor, and what part from the delay of the controller?
2. Click **Load off** on the motor, which puts a load on it. Is the program still right? Why?
3. In Program mode, click **Settings...** on CT4 and set the input filter to 50 Hz. What happens to the count? Why?
4. What would you add to a real machine to make it stop at the exact place?

<details>
<summary>Answer</summary>

```logix
MOVE(8700,StopAt);
XIC(StartButton)OTE(ClearCount);
[XIC(StartButton),XIC(Motor)LT(Count,StopAt)]XIO(StopButton)OTE(Motor);
DIV(Count,1000.0,Turns);
```

1. About 1300 counts, or 1.3 turns. About 1200 of them are the motor's, and the rest is the time for the count to reach the
   program and for the output to change.
2. No. The loaded motor runs slower, so it coasts less far and stops too soon.
3. It stops rising once the motor is up to speed. The pulses are shorter than the filter lets through, so the module does
   not see them.
4. A brake, a lower speed before the end, or a servo motor, which measures its place and corrects it.
</details>

## 6. Wire a start/stop circuit

**Files:** [starter](labs/6-wire-a-start-stop-start.plcsim), [answer key](labs/6-wire-a-start-stop-key.plcsim)

The bench has a 24 V supply, a Micro820, a green button (PB1, normally open), a red button (PB2, normally closed), a green light
(LT1), and an amber light (LT2). Nothing is wired, and the program is empty.

1. Draw the wiring on paper first: power for the controller, the buttons to inputs I-04 and I-05, and the lights to outputs
   O-00 and O-01.
2. Wire it. Click one jack and then the other.
3. Write a program so that PB1 turns LT1 on and it stays on, PB2 turns it off, and LT2 comes on 3 seconds after LT1.

**Check it:** press PB1, wait 3 seconds, and press PB2. Then remove the lead from PB2 to I-05 while LT1 is on: LT1 must go off.

**Questions:**

1. Inputs I-04 and I-05 need COM0 connected. Which way does the current go through the input?
2. Outputs O-00 and O-01 are relay contacts. What do CM0 and CM1 do?
3. Trade benches with someone who has removed one lead. Find it with the lights on the controller and a voltmeter
   (**Add part**, **Knob, meters, and digits**).

<details>
<summary>Answer</summary>

| From | To |
| --- | --- |
| Supply +24 V | +DC24 |
| Supply 0 V | -DC24, lower row |
| -DC24, lower row | COM0 |
| Supply +24 V | PB1, left jack |
| PB1, right jack | I-04 |
| PB1, left jack | PB2, left jack |
| PB2, right jack | I-05 |
| +DC24 | CM0 |
| CM0 | CM1 |
| O-00 | LT1, red jack |
| O-01 | LT2, red jack |
| Supply 0 V | LT1, black jack |
| LT1, black jack | LT2, black jack |

The program is in the key. The contact for PB2 is a direct one, since a normally closed button keeps its input on.

1. From +24 V through the button into the input, and out at COM0 to 0 V.
2. Each is the other side of the relay contact. The contact supplies nothing itself, so what is wired to CM0 comes out at O-00.
</details>

## 7. Keep a tank's level

**Files:** [starter](labs/7-keep-a-level-start.plcsim), [answer key](labs/7-keep-a-level-key.plcsim)

A tank (TK1) has a fill valve, a drain valve, and two sensors that are on while water covers them. The bench is wired.

Write a program so that:

- while the switch (`PumpSwitch`) is on, the tank begins to fill when the water is below `LowSensor`, and stops when it
  reaches `HighSensor`;
- between the two sensors it goes on doing what it was doing;
- `DrainButton` opens the drain while it is held;
- `SlowLight` comes on when the tank has been filling for more than 12 seconds without a stop, since a normal fill takes less
  than 10.

**Check it:** turn the switch on and wait for the tank to fill. Hold the button until the water is between the sensors: the
fill valve must stay closed. Hold it until the water is below the low sensor and keep holding it: the tank fills and drains at
once, and the light comes on.

**Questions:**

1. Why use two sensors and not one?
2. What happens if the high sensor's wire breaks? How would you change the wiring or the program?
3. Which other faults would `SlowLight` show?

<details>
<summary>Answer</summary>

```micro
XIC PumpSwitch BST XIO LowSensor NXB XIC Fill BND XIO HighSensor OTE Fill
XIC DrainButton OTE Drain
XIC Fill TON FillTime T#12s ? OTE SlowLight
```

1. With one sensor, the valve would open and close again and again at that level.
2. The tank would overflow, since the program never sees it full. A sensor that is off when the water reaches it would stop
   the filling when its wire breaks. A second, separate high sensor is safer still.
3. A leak, a stuck fill valve, no water supply, or a high sensor that has failed.
</details>

## 8. Hold a motor's speed

**Files:** [starter](labs/8-hold-a-speed-start.plcsim), [answer key](labs/8-hold-a-speed-key.plcsim)

This Micro820 has transistor outputs. One of them, O-06, can switch on and off thousands of times each second. The motor
cannot follow that and takes the average, so the share of the time the output is on, the duty cycle, sets its speed. This is
called pulse width modulation (PWM). A high-speed counter (PLC1-1) measures the speed from the motor's encoder, in `Speed`.

1. Click **Run**, and turn the switch (SS1) on. The motor turns at the speed of the knob. Compare `Speed` with `Target`.
2. Click **Load off** on the motor to put a load on it. Write down the speed now. The program does not notice.
3. Replace the rung with DIV. Every 20 ms, compare `Speed` with `Target`, and raise or lower `Duty` by a small part of the
   difference. Begin with one hundredth of it. Create the tags you need.
4. Keep `Duty` between 0 and 1000, and set it to 0 while the switch is off.

**Check it:** with the knob in the middle, `Speed` comes back near `Target` a few seconds after the load goes on, and again after
it comes off.

**Questions:**

1. Try a tenth and a thousandth of the difference in place of a hundredth. What changes?
2. Turn the knob all the way up with the load on. Why does the motor not reach the speed?
3. Why must `Duty` be kept between its limits, and not only what PWM gets?
4. This program adds up the error over time. Which part of a PID controller is that? What would the other two do?

<details>
<summary>Answer</summary>

These rungs take the place of the one with DIV, and the rest of the key keeps `Duty` within its limits:

```micro
XIO Tick.Q TON Tick T#20ms ?
XIC Tick.Q SUB Target Speed Error MUL Error 0.01 Change ADD Duty Change Duty
```

1. With a tenth, the speed swings above and below the target. With a thousandth, it takes much longer to get there.
2. The output is already on all of the time.
3. Otherwise `Duty` goes on growing while the motor cannot go faster, and takes a long time to come back when it should slow
   down. This is called windup.
4. The integral part. The proportional part answers the error at once, and the derivative part answers how fast it changes.
</details>

## Change a lab or write your own

A lab is an ordinary project. Open a starter file, change the parts, the wires, or the names, and save it under another name.
**New** has more to begin with: a sorting conveyor and a motion bench with a stepper motor and a servo.

The files here are written by the program in `tools/MakeLabs`, and a test runs every key. If you make a lab that others could use,
or find a mistake in one of these, please open an issue on GitHub.
