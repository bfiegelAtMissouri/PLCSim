# PLCSim

A simulator of two Allen-Bradley programmable logic controllers (PLCs), a CompactLogix with the lab trainer wired to
it and a Micro820 on a bench that students wire themselves, for teaching. Students use it for practice with ladder
logic before using Studio 5000 and the real controller in the lab; it does not replace either one. Written in C# (.NET
10) with Avalonia, for the desktop and the browser.

**PLCSim is not a Rockwell Automation product, and is not affiliated with or endorsed by Rockwell Automation.**

PLCSim was written in collaboration with the generative AI model Claude Opus 5.5 (Anthropic).

Students: start with the [student guide](docs/GUIDE.md). Instructors: there are [eight ready-made labs](docs/LABS.md), with
starter files and answer keys.

## Goal

A program that runs in PLCSim behaves as it would on the real controller. Rockwell does not publish the controller's
firmware or its compiled program format, so PLCSim models the controller as Rockwell documents it: the scan, the
I/O updates, the data types and their overflow, faults, and each instruction's behavior, including prescan. Where
the documentation leaves a question open, the behavior is measured on a lab controller. [GAPS.md](GAPS.md) lists what
is not yet simulated or not yet checked.

## Status

- Controller: the 1769-L16ER-BB1B (CompactLogix 5370 L1) with its 16 embedded inputs and 16 embedded outputs, and the
  lab station's two POINT I/O analog modules (a 1734-IE2V with two voltage inputs and a 1734-OE2V with two voltage
  outputs) in its expansion I/O.
- Modes: Program, Run, and Faulted. Going to Run verifies the project, prescans every routine, and sets S:FS for the
  first scan. A major fault stops the controller; minor faults (such as arithmetic overflow) are recorded.
- Time is simulated: the clock advances in microseconds, the continuous task scans at a set interval, and each I/O
  module exchanges data at its requested packet interval (RPI), apart from the scan, as Logix I/O does. The same
  inputs always give the same results, so tests can check exact timing.
- Tags: BOOL, SINT, INT, DINT, LINT, REAL, TIMER, COUNTER, CONTROL, PID, STRING, and user-defined types; arrays of up to
  three dimensions (with tags or expressions as indexes), bits of integers (`Word.3`), and members (`Timer1.DN`).
  Controller and program scope.
- Instructions, under the names Logix Designer uses from version 36 on: bit (XIC, XIO, OTE, OTL, OTU, ONS, OSR, OSF),
  timer and counter (TON, TOF, RTO, CTU, CTD, RES), compare (CMP, EQ, NE, LT, LE, GT, GE, LIMIT, MEQ), compute and math
  (CPT, ADD, SUB, MUL, DIV, MOD, ABS, NEG, SQRT), advanced math (LOG, LN, EXPT), trigonometry (SIN, COS, TAN, ASIN,
  ACOS, ATAN), move and logical (MOVE, MVM, BTD, CLR, AND, OR, XOR, NOT, SWPB), math conversion (DEG, RAD, TRUNC,
  TO_BCD, BCD_TO), file (COP, CPS, FLL, FAL, FSC, SIZE, AVE, STD, SRT), bit shift (BSL, BSR), FIFO and LIFO (FFL, FFU,
  LFL, LFU), sequencer (SQI, SQO, SQL), PID with its PID data type, alarms (ALMD, ALMA), changes and differences between
  bits (DTR, FBC, DDT), program control (JSR, SBR, RET, JMP, LBL, MCR, TND, UID, UIE, FOR, BRK, EVENT), system values
  (GSV, SSV), immediate output (IOT), ASCII strings (CONCAT, DELETE, FIND, INSERT, MID, DTOS, RTOS, STOD, STOR, UPPER,
  LOWER) with the STRING data type, NOP, and AFI. CPT and CMP take expressions with Logix's operators, functions, and
  order of operation. Rungs written with the earlier names (EQU, GRT, MOV, SQR, XPY, and the others) are read under the
  new names, as Studio 5000 converts them.
- A window arranged so that what students learn carries over to Studio 5000: a Controller Organizer (tags, tasks,
  programs, routines, and the I/O configuration) at the left, the open routines and tag lists as tabs in the middle, a
  Toolbox at the right, the controller's status lights and mode at the top, and a status bar with the rung position at
  the bottom. Clicking MainTask shows the task's last and maximum scan times.
- A graphical ladder editor. Rungs have their numbers in a margin, outputs against the right rail, alias tags with the
  I/O point they stand for in angle brackets, instruction boxes with their status bits (EN, DN) at the right, and an
  (End) marker. In Run, the rails turn green and each true instruction and status bit is marked with green bars. The
  Toolbox lists the instructions by category (Common, Advanced Math, Alarms, ASCII Conversion, ASCII String, Bit, Compare,
  Compute/Math, File/Misc., File/Shift, For/Break, Input/Output, Math Conversions, Move/Logical, Program Control,
  Sequencer, Special, Timer/Counter, Trigonometry) with a search box; click an instruction, a branch, or a place on a
  wire to select it, then click a Toolbox entry to insert there. Click an operand to type a tag name or number, or
  pick from the tags that fit; a new name creates the tag, and a new name with an index (`Bits[0]`) creates an array.
  Rungs with errors are marked "e". Delete (or Backspace) deletes the selection, Ctrl+R adds a rung, Ctrl+Z undoes,
  Ctrl+Y redoes (Cmd on a Mac). Shift with a click or an arrow key selects several rungs, or several instructions on
  one wire, to copy, cut, delete, or drag together. Drag the handles at a selected branch's ends to take in more
  instructions or fewer. New routines, for JSR and FOR to call, are added at the bottom of the Controller Organizer.
  In Run, Edit online edits a copy of the routine while the controller runs it, and Finalize edits puts the copy in
  the controller. Drag an instruction or a branch to a place on a wire to move it, or drag rungs by their numbers;
  hold Ctrl (Cmd) when dropping to copy instead.
- Tag grids for the controller and each program, where structures, arrays, and integers open to their members, elements,
  and bits: add tags and alias tags, delete them, rename them (the rungs that use them follow), change their type, give
  them descriptions, and set any value, member, or array element (a PID loop's setpoint and gains, for example), in
  Program or Run mode.
- Ladder logic is stored as Studio 5000's rung text (`[XIC(Start),XIC(Motor)]XIO(Stop)OTE(Motor);`), the same text
  Studio 5000's ASCII rung editor and L5X files use, and a selected rung can be edited as text too.
- Projects open and save as L5X files (Studio 5000's XML export), including alias tags, user-defined data types, Add-On
  Instructions, arrays of up to three dimensions, and tasks. A project exported from the lab opens even when it holds
  things PLCSim cannot run yet (Function Block Diagram and Sequential Function Chart routines, for example); they are
  listed when the file opens, and saving the project keeps them as they were.
- Structured text routines (assignments, IF, CASE, FOR, WHILE, REPEAT, and instructions, with TONR, TOFR, RTOR, CTUD,
  OSRI, OSFI, BTDT, and MVMT), which ladder can call and which can call ladder, with verify errors by line.
- Add-On Instructions: make one from its parameters and local tags, write its logic in ladder or structured text, and
  use it from the Toolbox. Each use keeps its own local tags, and the Prescan and EnableInFalse routines run as Rockwell
  documents.
- Continuous, periodic, and event tasks, user-defined data types (written as text, one member to a line), and fault
  routines: a program's fault routine, the Controller Fault Handler, and the Power-Up Handler run as Rockwell documents,
  and can clear a major fault so the controller goes on.
- The lab station, drawn below the ladder: the frame's panels (a DC relay with jacks, an indicator on a stand, the
  operator panel, the motor, the analog panel, and the controller bay with the controller's status and I/O LEDs) and
  the desk modules (a box of selector switches, pushbuttons, and lights, two modules of pushbuttons and lights, and a
  terminal strip). Press pushbuttons with the mouse, click selector and toggle switches, and turn knobs with the
  scroll wheel. Patch a lead by clicking one jack and then another; right-click a lead to remove it. Leads are saved
  with the project. The analog panel's rocker switch powers the whole station. The 24 V circuit is solved
  continuously: switches, lights, relay coils and contacts, and the controller's inputs and outputs, with a warning
  for a short circuit. The analog panel's Analog In knob sets an analog input channel (0 to 10 V), and its meter shows
  an analog output channel; the example project copies one to the other with MOVE. The analog modules use their
  default configuration: 0 to 10 V is 0 to 10,000 in the channel's data, the input is read every 100 ms and reports
  its alarm status bits, and the output goes to 0 V in Program mode. Some of the station's wiring, and the analog
  modules' slots and tag member names, are placeholders (GAPS.md).
- Add part, above the station, adds parts to the lab station or to an empty bench: Micro820 controllers; pushbuttons,
  an emergency stop, selector and limit switches; lights, a stack light, and a buzzer; a potentiometer and meters;
  relays and terminals, a time delay relay, a thumbwheel switch, and a digit display; inductive, capacitive,
  photoelectric, and distance sensors; motors, a motor with speed control, a motor starter, air cylinders, encoders, a
  stepper motor with a slide, a servo motor, a heater with a fan, a tank, and a sorting conveyor; counter modules for
  signals too fast for ordinary inputs, a 1734-IK for the CompactLogix and a 2080-MOT-HSC for a Micro820; and modules like the
  lab station's (pushbuttons and lights, a switch and light box, a relay panel). Drag a part to move it, and
  right-click it to remove it. A buzzer sounds on the computer's speaker; click it to mute it.
- Micro820 (2080-LC20-20QWB with relay outputs, or 2080-LC20-20QBB with transistor outputs, one of which can switch at up
  to 5 kHz with PWM): a second kind of controller, with its own programming language. Adding one asks for its
  program: an empty one, an example, or one from a file. Its screw terminals are wired by hand, and wrong wiring has
  its real effect: without +DC24 and -DC24 it has no power, a relay output needs its common, and inputs 0 to 3 work
  only as sinking inputs. Click a controller to open its programs in the editor; several controllers can run at once.
- Micro820 programs: ladder, structured text, and function block diagram (which can also be shown as structured text),
  several to a controller, run in order each cycle, in a timed interrupt, or on a fault, and edited in Program mode or
  while the controller runs; user-defined functions and function blocks; and variables with initial values, some
  retained without power. The instructions include contacts and coils with edge and reverse forms, the timers and
  counters, comparisons, arithmetic, trigonometry, bit operations, strings, conversions, the clock, SCALER, alarms,
  AVERAGE, DERIVATE, INTEGRAL, and IPIDCONTROLLER, with TIME values such as T#3s.
- Micro820 rungs are shown in the text of Connected Components Workbench's LD Text Input, so a program can be copied
  from one and pasted into the other. Variables that pasted rungs name are made with the types their use needs.
- New starts the lab station, an empty bench, a wired start/stop example, or a conveyor that sorts metal parts from
  plastic ones. A bench is saved with its parts, wires, and programs in a .plcsim file, which only PLCSim reads.
- New, Open, and closing the window ask first when the project has changes that are not saved.
- The browser version keeps the open project in the browser's storage as it changes, and opens it again on the next
  visit, so a reload or a closed tab does not lose work. Save L5X still makes a file to take to Studio 5000.
- An unexpected error does not close PLCSim: the controller goes to Program mode and a panel shows a report with the
  build and the commit it was built from, the platform, the error with its source file and line (release builds embed
  their debug information), and the last actions, with the user's home folder written as ~. The panel offers Report on
  GitHub (copies the report and opens a new issue with it), Copy report, and Open log folder. A crash that ends the
  app is shown the next time it starts; the browser version keeps that report in the browser's storage for the next
  visit. About has Report a problem, which opens a new issue with the build filled in. The desktop version also writes
  a session log, the crash report, and a copy of the open project (an L5X) to PLCSim/logs in the user's local
  application data folder (on Windows, %LOCALAPPDATA%\PLCSim\logs; on a Mac, ~/Library/Application Support/PLCSim/logs;
  on Linux, ~/.local/share/PLCSim/logs), keeping the newest 20 of each.

## Layout

| Folder | Contents |
| --- | --- |
| src/PLCSim.Core | The controller: tags, rung text, the scan, instructions, faults, I/O, and L5X files. No user interface. |
| src/PLCSim.App | The user interface (Avalonia), shared by the desktop and browser versions. |
| src/PLCSim.Desktop | The desktop app (Windows, macOS, Linux). |
| src/PLCSim.Browser | The browser version (WebAssembly). |
| tests/PLCSim.Tests | The test suite (xUnit v3). |

## Building

Open PLCSim.sln in Visual Studio 2022 or later (with the .NET 10 SDK) and run PLCSim.Desktop, or from the repository
folder:

```
dotnet run --project src/PLCSim.Desktop
dotnet test --project tests/PLCSim.Tests
```

The build's version is the date and time of the build (YYYY.MMDD.HHMM).

The browser version needs the WebAssembly build tools, installed once (with sudo on macOS and Linux):

```
dotnet workload install wasm-tools
dotnet publish src/PLCSim.Browser -c Release -o out/web
```

The site is the `out/web/wwwroot` folder, which any web server can host; to try it, serve that folder (for example
`python3 -m http.server` from inside it) and open the address it prints. Release builds are compiled ahead of time to
WebAssembly, which takes a few minutes.

## Releases

Releases are built by hand, so they use GitHub Actions minutes only when wanted: on GitHub, open Actions > Release >
Run workflow. It runs the tests (unless turned off), builds self-contained zips for Windows, macOS (Apple silicon and
Intel), and Linux with tools/make_release.sh, and publishes them as a release named for the date and time of the
build (a pre-release unless that box is cleared). The Windows and Linux builds are each one program file with .NET and
the libraries inside. The same script builds the zips on any computer with the .NET SDK:

```
tools/make_release.sh 2026.1214.0830 out
```

The browser version is published on GitHub Pages the same way: Actions > Web > Run workflow builds it and replaces
the site. Before the first run, set Settings > Pages > Build and deployment > Source to GitHub Actions.

## License

MIT; see [LICENSE](LICENSE). Allen-Bradley, CompactLogix, Logix, and Studio 5000 are trademarks of Rockwell
Automation, Inc. PLCSim is not affiliated with or endorsed by Rockwell Automation.
