# PLCSim: notes for Claude

Read this first, then `CLAUDE.local.md` when it exists (private context, not in git), `README.md` (what the app does),
and `GAPS.md` (what is not simulated or not yet verified). The private file is imported here when it exists:

@CLAUDE.local.md

This repository is public. Keep private details, and the names of people other than the author, out of every committed
file; they belong in the private file.

## What PLCSim is

A C# (.NET 10, Avalonia 12.2) simulator of an Allen-Bradley CompactLogix 1769-L16ER-BB1B controller, the Micro820
2080-LC20-20QWB that a second course uses, and the lab
trainer station wired to it, so students can write, run, and test ladder logic between lab sessions, on their own
computers. PLCSim's own editor is the one they have there, so it must be complete, not a viewer. PLCSim is a teaching
aid for practice before using Studio 5000 and real controllers, not a replacement for them. The arrangement of the
window and Rockwell's terms carry over to Studio 5000 so that students find their way there; the colors are PLCSim's
own, and the station is drawn without manufacturers' names. Keep it so, and keep the notice that PLCSim is not
affiliated with Rockwell (README, status bar, About).

## Principles (decided; do not revisit without asking)

1. **Fidelity: documented behavior, exact.** Rockwell does not publish the controller's firmware or compiled program
   format, so PLCSim models the controller as Rockwell documents it (Logix 5000 instruction help, 1756-RM003 and its
   successor 1756-RM018, 1756-PM publications, 1734-UM001 and 1734-UM006 for the POINT I/O modules): the scan, asynchronous I/O
   updates at each module's RPI, data types and overflow, prescan, faults, each instruction's behavior. Where
   documentation is silent, record the question in GAPS.md and ask for a measurement on a real controller. Never fill
   a gap with a guess presented as fact.
2. **Two controller families, kept apart.** Logix and Micro800 have different languages, scans, types, and faults.
   Micro800 behavior lives in Core/Micro800 and follows 2080-RM001, 2080-UM005, and 2080-UM004 (plug-ins); do not bend a Logix instruction to
   serve it, or the other way round. A Micro820 is a part added to a station or an empty bench, with a program of its
   own. Its projects are PLCSim's .plcsim files: Rockwell does not document CCW's, so do not take those apart. The lab
   station's controllers are CompactLogix 5370 L1 (1769-L16ER-BB1B) programmed in Studio 5000 Logix Designer.
   Instructions follow Logix semantics (TIMER structures with .EN/.TT/.DN/.PRE/.ACC), not IEC function blocks.
3. **Both editing paths.** Students edit in PLCSim (graphical ladder editor plus rung text),
   and projects open and save as L5X so work moves to and from Studio 5000 on the lab PCs.
4. **Desktop and browser** builds from one shared Avalonia app project.
5. **Public repository:** MIT license. The station is described generically ("the lab station").
6. **The whole Logix instruction set is the eventual goal.** Order of work comes from the labs (see Roadmap).
7. **The station is modular hardware on a bench** that students add parts to: fixed frame panels plus desk modules,
   wired by students with banana-jack patch leads. The GUI mirrors that, like placing modules on a board.

## Conventions

Code:
- Name identifiers for their purpose, not their appearance (`PlayerOne`, not `Red`).
- Constant first in comparisons: `null == x`, `ControllerMode.Run == mode`, `0 == count`.
- Prefix increment and decrement when the result is unused: `++i`, never `i++`.
- Every source file starts with `// SPDX-License-Identifier: MIT` and `// Copyright (c) 2026 Brian Fiegel.`
- XML doc comments on public types and members say what the thing models and why, citing the Rockwell behavior.
- Build version is automatic from the build's date and time (Directory.Build.props): `YYYY.MMDD.HHMM`.
- Tests: xUnit v3 in tests/PLCSim.Tests. New behavior gets tests; instruction behavior gets tests named for the rule.

Writing (README, GAPS.md, comments, UI text, commit messages):
- American spelling. Precise, plain language; vague is better than slightly wrong.
- Do not use em dashes in place of commas. Prefer "must" over "has to".
- Never quote or closely copy Rockwell's manuals, in docs, comments, UI text, or commit messages. State the behavior in
  your own words and cite the publication number.
- Do not leave change-history footprints (dates, "revised", who changed what) in docs or UI text.
- Every gap, placeholder, or unverified assumption goes in GAPS.md, worded as what would close it.

Git:
- Commit only when asked. The human developer pushes; never push or force-push.
- Never put session links (for example `Claude-Session:` URLs) or other session metadata in commit messages.
- Suggest a one-line commit message in the style of the existing log when work is ready.
- If a write to a protected location is refused, hand over the file and the commands rather than working around the
  protection.

## Layout

| Path | Contents |
| --- | --- |
| src/PLCSim.Core/Data | `UserTypeBuilder` and `UserTypes` (user-defined types: layout, text form), `DataType` (atomic and structure types, TIMER, COUNTER, CONTROL, PID, and STRING layouts, with per-type defaults), `Tag` (byte-backed values, `DataRef` for a place in a tag, little-endian, bit access, values typed in the tag list), `Operand` (parse and resolve tag references, arrays with tag indexes, bits, members, module tags like `Local:1:I.Data.0`, alias tags), `TagScope` |
| src/PLCSim.Core/Ladder | `Rung` and elements (`InstructionElement`, `BranchElement` with legs), `RungText` (Studio 5000 neutral rung text parser and formatter), `LadderEdit` and `LadderCursor` (editing operations the GUI uses, including moving and copying instructions and rungs), `TagEdit` (rename a tag with its uses, change its type), `OnlineEdit` (pending edits to a running routine) |
| src/PLCSim.Core/Instructions | `Instruction` base (Execute with rung-condition-in, Prescan, pseudo-operands such as a timer's Preset or a sequencer's Position, extra operand checks), `ScanContext` (resolve, store with overflow and S:N/S:Z/S:V/S:C, bit-pattern stores, faults, per-instruction hidden state), bit, timer/counter, compare, math, advanced math, trigonometry, move/logical (with SWPB), math conversion, file (COP, CPS, FLL), array loops (FAL, FSC), file/misc (SIZE, AVE, STD, SRT), FOR and BRK, system values (GSV and SSV, with `SystemObjects`), ASCII strings, `FunctionInstructions` (TONR and the other structured text timers, counters, and one-shots), `AddOnInstruction` (definitions, their types, and their execution), bit shift, FIFO and LIFO, sequencer, PID, alarms (ALMD, ALMA), DTR, FBC, DDT, and program control (JSR/SBR/RET, JMP/LBL, MCR, TND, UID/UIE) instructions, `Expression` (CPT and CMP expressions: parse, order of operation, evaluate), `InstructionSet` (version 36 mnemonics, with the earlier names converted), `Verifier` (Studio 5000-style verify) |
| src/PLCSim.Core/Controller.cs | `Controller` (modes Program/Run/Faulted, prescan, continuous task, simulated microsecond clock with `Advance`, I/O module updates at RPI between scans, major/minor faults, status flags S:FS etc., power off and on, wall clock), `Program` (Scheduled flag, its task and fault routine), `Routine` |
| src/PLCSim.Core/Tasks.cs | `ControllerTask`: a continuous, periodic, or event task, its period, priority, and scan times |
| src/PLCSim.Core/StructuredText | `Parser` (text to statements, with line numbers), `CompiledText` (checks types and runs; instructions run as ladder `InstructionElement`s with a true rung) |
| src/PLCSim.Core/ControllerModel.cs | `ControllerModel.L16ER` and its embedded modules |
| src/PLCSim.Core/IO | `IoModule`, `DiscreteModule` (field bits to and from module tags; placeholder tag layout), `AnalogInputModule` and `AnalogOutputModule` (1734-IE2V and 1734-OE2V with 1734-UM001's data maps and default configuration: scaling, sampling, alarm and clamp status bits), `Pulses.cs` (`PulseTrain`, a repeating signal over one step with every edge in it; `PulseInputs`, the filtered A, B, and Z inputs of a counter), `CounterModule` and `CounterSettings` (1734-IK, 1734-UM006), `HighSpeedCounter` (2080-MOT-HSC, 2080-UM004) |
| src/PLCSim.Core/Station | 24 V circuit model: `Station` (parts, wires, patch leads, union-find nets, potentials +24/0/floating/short, iterate while relays change), parts (`Supply24`, `Switch`, `Light`, `Relay`, `InputTerminals`, `OutputTerminals`, `JackStrip`, `Fixture`, `AnalogPanel`), `LabStation` (the lab station preset with placeholder wiring; adds the POINT I/O analog modules to the controller) |
| src/PLCSim.Core/Station (added parts) | `PartKind` and `AddedPart` (what Add part offers, for the lab station and a bench), `Potentiometer`, `Voltmeter`, `Conveyor` (moves in `Part.Advance`), `Devices.cs` (switches, stack light, buzzer, joined jacks, and `DeviceModule`, whose `Part.Inside` parts come and go with it), `Machines.cs` (`PoweredPart`: sensors, motors, cylinders, heater, tank, digit display), `Motion.cs` (encoders, stepper, servo; `Part.HasPulses` makes `Station.Run` take 1 ms steps), `Micro820Terminals` (its screw terminals, power, and relay contacts, and the `Controller` behind them), `Bench` (an empty bench), `CounterParts.cs` (terminals of the counter modules; a part's `NextName`, `WhyNot`, `Attach`, `Detach`, and `Settings` tie it to a controller and save its choices). `Part.Voltages` gives voltages between the rails; `Part.Pulses`, `Station.PulsesAt`, and `Station.ShareOn` carry signals faster than a step |
| src/PLCSim.Core/Micro800 | `MicroTypes` (TIME text, function block types), `MicroInstructions` (contacts, coils, blocks with the rung as EN or first input, `MicroInstructionSet`), `MicroFunctions` (string, choice, clock, and interrupt functions, whose inputs have types of their own), `MicroText` (its structured text: strictly typed, compiled to delegates), `MicroDiagram` (function block diagrams, which run as the structured text they stand for), `MicroBlocks` (user-defined functions and function blocks), `MicroRungText` (CCW's rung text, and variables for pasted rungs), `Micro820Io` (I/O and system variables, read and written with the scan), `MicroProjects` (empty and example programs) |
| src/PLCSim.Core/L5X | `L5xFile` also saves a bench, with each added controller's program inside; load (tolerant: skips unsupported items with warnings; aliases; task schedule) and save; the station's patch leads as processing instructions; `SourceFile` writes back what an opened file had that PLCSim does not hold; `L5kText` and `DecoratedData` read and write values |
| src/PLCSim.App | Avalonia UI: `Palette` (PLCSim's own colors; add new ones there), `MainView` (toolbar and online bar, document tabs for routines and tag lists, online edits, station, rung text editor, status bar, overlay for About and notes, task properties panel with scan times, error reporting), `TagsView` (the tag grid and its editor), `ProjectPanels` (task properties, data types, Add-On definitions), `StructuredTextView` (the text editor), `ControllerOrganizer` (project tree, add and delete routines), `CrashLog` (session log, crash reports with the build's commit and the home folder as ~, recovery L5X, stop on a repeating failure, a crash that ended the last run shown at the next start, GitHub issue address), `CrashReportPanel` (shows a report; Report on GitHub, Copy report, Open log folder), `IWorkStore`/`WorkKeeping` (the browser keeps the open project between visits; set by the host before Avalonia starts), `Toolbox` (searchable instruction categories), `LadderView` (drawing: outputs at the right rail, alias lines, true-instruction bars, (End); hit-testing; Shift range selection of rungs and instructions; dragging instructions, rungs, and branch ends; marks on pending edits), `OperandEditor` (popup with tag candidates and tag creation), `StationView` (draws the lab station or bench and its added parts, interaction, patch leads), `DiagramView` (the function block diagram editor), `MicroProgramPanel` (asks for a Micro820's program; also `MicroBlockPanel`). The editor works on one controller at a time (`MainView.Activate`); every controller runs, `ExampleProject` |
| src/PLCSim.Desktop, src/PLCSim.Browser | Hosts; each starts `CrashLog` and gives `Sounder` its `ISpeaker` for the buzzer, and the browser sets a local-storage `IWorkStore`. Touching a class with static Avalonia objects (such as `MainView`) before Avalonia starts stops the browser version from running. Every browser build needs the wasm-tools workload; Release is compiled ahead of time (a few minutes) |
| tests/PLCSim.Tests | Controller, ladder edit, station, and L5X tests |
| docs/LABS.md | Eight labs for instructors. tools/MakeLabs writes their starter files and keys to docs/labs, and `LabTests` runs each key: change a lab in all three |
| docs/GUIDE.md | The student guide for both controllers. `GuideTests` runs its rungs and wiring; its pictures are from tools/Screenshot (3-running and 38-first-micro820-program) |
| art/PLCSim-icon.png | The app icon's master image (1024 by 1024, transparent corners); `tools/make_icons.sh` makes the window icon, Windows .ico, macOS .icns, and the browser's favicon from it, and the results are committed |
| tools/make_release.sh | Self-contained zips for win-x64, osx-arm64, osx-x64 (app bundle), linux-x64 |
| tools/LabChecks | `VISIT.md`, a click-by-click guide for the next visit to a Studio 5000 PC and station, with its import files (Add-On Instruction layout, checks T21 to T28), and the checks already measured; `MICRO820.md`, the same for a Micro820 and CCW; each settles a GAPS.md question (checked by `LabCheckTests`) |
| tools/Screenshot | Headless Avalonia harness that renders the window to PNG files for checking UI changes |
| .github/workflows/release.yml | Hand-started release (Actions > Release > Run workflow): tests, build, pre-release |
| .github/workflows/web.yml | Hand-started GitHub Pages deploy of the browser version (Actions > Web > Run workflow) |

Execution model worth knowing before touching the core:
- A rung runs every element in series even after the condition goes false (outputs on false rungs are written
  false, timers reset). A branch gives each leg the condition at its start and passes on the OR of the legs. Empty legs
  pass power through.
- Timers keep a microsecond remainder per instruction (hidden state in `Controller.InstructionState`), so short scans
  do not lose time. Whether the real controller does this is in GAPS.md.
- A false MCR toggles `ScanContext.McrOverride`; while it is on, each rung starts with its condition false. Each
  routine starts with it off and gives the caller back its own when it ends.
- JSR runs the subroutine inside the calling rung (`Controller.RunSubroutine`); a true JMP ends its rung at once
  (`ScanContext.PendingJump`), and a true RET or TND ends the routine after its rung finishes (`Returning`; see
  GAPS.md). A scan stops with a watchdog fault (type 6, code 1) after `RungLimitPerScan` rungs or `CallDepthLimit`
  nested calls, so a runaway loop cannot hang the app.
- An instruction's `MajorFaultException` is caught in `Controller.RunSeries`, which offers it to the fault routines
  (`TryClear`) and skips the instruction when one clears it. Array faults in prescan are ignored, as on a controller.
- An Add-On Instruction runs its logic with `Context.Program` set to its body, whose tags are bindings
  (`TagScope.Bind`) to one use's tag and InOut arguments; `ScanContext.State` keeps hidden state for each use. Look
  instructions up with `Controller.FindInstruction`, not `InstructionSet.Find`, so Add-On Instructions are found.
- A major fault is caught at one place (the filters in `RunSeries` and `CompiledText.Run`): rethrowing it at every
  nested call overflows the stack.
- Checking a program uses `Operand.ResolveToCheck`, where an index held in a tag may have any value; running it uses
  `ScanContext.Resolve`, which turns an index out of range into a major fault. A loop in an instruction whose length is not
  bounded by an array must call `Controller.CountRung`.
- Undo, copying, online edits, and files rebuild rungs from their text: an operand that does not read back
  (`LadderEdit.MayHold`) must not get into a rung.
- Array elements come from `DataRef.ElementOf` (a BOOL array's are bits of DINTs) and know where their array ends
  (`DataRef.End`); do not compute element offsets by hand.
- Pseudo-operands (a timer's preset and accumulator in the rung) are copied into the tag only when entered in the
  editor (`ApplyRungValues`, `ApplyInstructionValues`), not on every verify or run.
- The GUI runs controllers and station on the UI thread: each frame calls `Station.Run` with the real elapsed time (capped at
  100 ms), which solves the station (inputs in), advances the controllers, solves again (outputs out), and moves the parts;
  with parts that make or count pulses, in steps of 1 ms.

## Build, test, check the UI, release

```
dotnet build PLCSim.sln
dotnet test --project tests/PLCSim.Tests
dotnet run --project src/PLCSim.Desktop
dotnet run --project tools/Screenshot -- /tmp/plcsim-shots   # renders PNGs of the window offscreen
# "walk" follows docs/GUIDE.md with clicks and typing, "mistakes" does what students get wrong, "monkey 7" clicks at random
# (seed 7); each exits with the number of things that went wrong. Run them after any change to the editor or the guide.
# "walk" takes 1/3, 2/3, or 3/3 after it to share its parts among three runs at once.
# "logix", "micro", "micro2", or "parts" after the folder renders one part: build tools/Screenshot, then run them at once
tools/make_release.sh 2026.1214.0830 out                     # the four release zips
dotnet publish src/PLCSim.Browser -c Release -o out/web      # the browser site, in out/web/wwwroot
```

Avalonia's build telemetry host may be unreachable in sandboxes; the resulting warnings are harmless. Use the
Screenshot harness (and look at the PNGs) after any visual change: the app cannot otherwise be seen from a terminal.

## Roadmap (in order unless the maintainer says otherwise)

1. Replace station placeholders (see GAPS.md "Lab setup"): there is no wiring list, so the wiring must be traced at a
   station; real module tag names, slots, and the analog modules' member names and configuration come from an
   exported lab project.
2. More instructions in the order the labs use them. The Toolbox categories first open in the lab photos (Bit, Compare,
   Compute/Math, Advanced Math, Timer/Counter, Trigonometry), PID, the FIFO and LIFO, array
   loop, FOR, GSV/SSV, and string instructions are simulated;
   the rest of version 38's Toolbox for the L16ER (listed in GAPS.md) follows.
3. Editor: compare selection, branch handles, online edits, and the tag grid with Studio 5000's (GAPS.md, User
   interface), and close the differences that matter to the labs.
4. Test a PLCSim-written L5X importing into Studio 5000, with and without patch leads.
5. Possibly: Function Block Diagram editor and engine (if the course uses FBD), operator panel (PanelView 800)
   simulation, scan-by-scan stepping for teaching.
