# Gaps

What PLCSim does not yet simulate, or simulates without having been checked on a controller. Each item says what
would close it. "Measure" means running a test program on a lab 1769-L16ER-BB1B; "export" means a project exported
from Studio 5000 as L5X. tools/LabChecks holds a program that measures many of these at once, with the steps to run
it and PLCSim's answers to compare.

## Lab setup (waiting on an exported project and a trace of the station's wiring)

The station view draws the lab station from photos. There is no wiring list for the station, so these parts of it
stay placeholders until the wiring is traced at a station (which terminal each lead goes to):

- The desk box: DI 0 to DI 5 reach inputs 0 to 5 and DO 0 to DO 8 are driven by outputs 0 to 8, as a trace at a lab
  station confirmed (each selector switch is off to the left and on to the right); every station is wired the same.
  How they are wired (from +24 V to the input, from the output to 0 V) is taken, not traced.
- The DI 2 to DI 5 pushbuttons are illuminated, but what lights them (the button itself while pressed, a controller
  output, or something else) is not known, so PLCSim does not light them. Watching one at a station with the
  controller in Program mode, pressed and released, would settle it.
- The LabVolt 3201-00 and 3205-00 modules were not wired at the traced station (no patch leads). PLCSim's placeholder
  for the 3205-00: its red jack is +24 V, its black jack 0 V, jacks 1 to 4 go to inputs 8 to 11, and jacks 5 to 8
  to outputs 12 to 15. Its blue jack, three other yellow jacks, and green jack are not connected.
- The red part on the stand is an indicator light, not a pushbutton. It is not wired at the traced station; PLCSim
  takes its red jack as + and its blue jack as -, which a meter across the jacks, or the light's marking, would
  confirm.
- The three relays in the controller bay are drawn but not connected.
- Controller inputs are taken to be on at +24 V with their common at 0 V; outputs put +24 V on their terminal when
  on. The input and output commons and the supply terminals of the controller are not modeled.
- The circuit is modeled as 24 V DC logic: each net is at +24 V, at 0 V, floating, or shorted. Currents, voltage
  drops, relay pickup and dropout times, and contact bounce are not modeled.
- The operator panel (PanelView 800 2711R-T4T) is drawn but not simulated; its screens are designed in Connected
  Components Workbench, not Studio 5000.
- The motor panel's switch and speed knob turn the disc on the screen. At the traced station the switch lights the
  panel's LED but the motor does not turn, so its wiring looks unfinished; no controller output was found to drive it.
  The panel's switch goes to the leftmost of the three relays in the controller bay. The PWM speed controller is not
  modeled.
- The analog panel: its Analog In knob is wired to channel 0 of the 1734-IE2V and gives 0 to 10 V across its turn, and
  its 0 to 10 V meter shows channel 0 of the 1734-OE2V. The knob's wiring and voltage range are not known. The panel's
  rocker switch turns the whole station off (the controller and the 24 V supply), as a trace at a lab station showed;
  PLCSim still treats it as the analog panel's own switch (0 V from the knob while it is off) and does not turn the
  station off with it.
- The POINT I/O analog modules follow 1734-UM001's data maps with each module's default configuration: 0 to 10 V
  mode, scalers 0 at 0 V and 10,000 at 10 V, default alarm limits, alarms unlatched, no digital filter, a 100 ms real
  time sample, a 50 ms RPI (the default for a direct connection), and the low clamp (0 V) in Program mode and on a
  fault. An export of a lab project gives what is still PLCSim's own: the slots (2 and 3), the module names
  ("Analog_In" and "Analog_Out"), the tag member names (Ch0Data, Ch1Data, Ch0Status, Ch1Status), the connection type
  and RPI, and any configuration the labs change from the defaults. Configuration tags are not modeled, so a program
  cannot change the scaling, alarms, or clamps.
- The 1734-IE2V's default notch filter is not stated in 1734-UM001; PLCSim takes the 100 ms real time sample as given
  and does not model the filter. When the module's first reading of a run happens relative to the RPI is not known:
  PLCSim reads at the first exchange and then at each exchange at least 100 ms after the last reading.
- The 1734-OE2V: 1734-UM001 gives the default clamps as -32,768 counts (0 V in 0 to 10 V mode) and +32,767 counts
  (+10 V), so PLCSim holds the output between 0 and 10 V and sets a clamp status bit only when the data equals -32,768
  or +32,767. Measure the output with data of 12,000 and of -500, and read the channel status, to confirm; whether the
  low clamp status bit is set in Program mode is also not known (PLCSim clears it).
- Embedded I/O tags: the embedded I/O is one module in slot 1 ("Embedded Discrete_IO"), with points at Local:1:I.Data.n
  and Local:1:O.Data.n, as the lab's Studio 5000 shows. The rest of the tag layout (PLCSim has a Fault DINT and a Data
  DINT in the input tag and a Data DINT in the output tag) and the RPI are placeholders. An export of a lab project
  gives the real tag structure and RPI, and the names, slots, and tags of the two POINT I/O modules.
- Patch leads are not saved with the project, and the browser version does not keep them between visits.
- The lab uses Studio 5000 Logix Designer 38.11. PLCSim does not yet write that SoftwareRevision into a saved L5X;
  an export of a lab project shows the attributes Studio 5000 expects. The controller firmware revision is not known.

## Controller behavior

- Scan time: each scan of the continuous task is taken to last 1 ms. Measure the scan time of typical lab
  programs (the task's scan times in Studio 5000) and the system overhead time slice, and model the time per
  instruction. The task properties panel shows this assumed 1 ms as the last and maximum scan time.
- Instruction timing within a scan: every instruction in a scan sees the time the scan started. I/O updates happen
  between scans, so an input never changes in the middle of a scan as it can on the controller.
- Input filter delays of the embedded inputs are not modeled.
- Power cycle: the controller comes back in Program mode with tag values kept. What a power-up does with the
  keyswitch in RUN or REM, and the controller's power-up handler, are not modeled.
- Online editing (changing rungs in Run) is not supported.
- Tasks: one continuous task runs every program's main routine, and the subroutines it calls with JSR. Periodic and
  event tasks are not supported.
- Minor faults are recorded with type and code, but the fault log does not have Studio 5000's format, and
  GSV/SSV cannot read it.

## Instructions

Each instruction follows the Logix 5000 General Instructions reference: the 2008 edition of 1756-RM003 (RM003K) and
its successor, 1756-RM018 (November 2026), whose flow charts are clearer. The timer, counter, bit shift, sequencer,
FIFO, LIFO, and PID instructions follow 1756-RM018; the others were written from 1756-RM003 and then checked against
1756-RM018. 1756-RM018 no longer lists CompactLogix 5370 controllers among those it covers, so where the two editions
differ, PLCSim assumes the 1769-L16ER behaves as the newer one says, except where the lab's Studio 5000 shows
otherwise (it does not offer the 1756-RM018 instructions ATAN2, IsINF, and IsNAN for the 1769-L16ER). These details
are not yet confirmed and need a measurement:

- Timers: PLCSim keeps the fraction of a millisecond left over at each execution, so timers do not lose time with
  short scans. 1756-RM018 says only that .ACC grows by the time since the last execution. Measure a TON with a 1000 ms
  preset at a sub-millisecond scan time.
- CTU and CTD: prescan sets .CU (.CD) so a true rung does not count on the first scan; .OV and .UN on wrapping.
- REAL to integer conversion rounds to the nearest integer with ties to even.
- DIV and MOD into a REAL destination: the reference's DIV example gives a REAL quotient from integer sources, and
  PLCSim does this for DIV and SQRT; whether MOD, ADD, SUB, and MUL do the same is not stated.
- CPT and CMP data types: as 1756-RM018 says, PLCSim computes the whole expression as REAL when any operand is a REAL,
  when the expression uses SIN, COS, TAN, ASIN, ACOS, ATAN, LN, LOG, DEG, or RAD, or (CPT) when the Dest is a REAL;
  otherwise as DINT, wrapping each result to 32 bits and setting S:V on overflow. Not confirmed: how AND, OR, XOR, and
  NOT treat REAL values (PLCSim rounds them to DINT), and what a division by zero inside an expression gives (PLCSim
  uses the dividend, as DIV does).
- Immediate values in expressions: 1756-RM018's data conversion notes say that for a 5x70 controller (the
  1769-L16ER is a CompactLogix 5370) Logix Designer interprets the literal 2 as a REAL, where a 5x80 controller takes
  it as a DINT. If that applies to CPT and CMP, CPT(DintTag, 7 / 2) on the lab controller gives 4 (3.5 rounded), not
  3 as PLCSim computes. Check it on a controller.
- CMP operators: 1756-RM018 adds &&, ||, ^^, and ! (logical AND, OR, XOR, and NOT) and the functions ATAN2, IsINF,
  and IsNAN to CMP expressions. The lab's Studio 5000 does not offer the ATAN2, IsINF, and IsNAN instructions for the
  1769-L16ER, so PLCSim leaves all of these out. Enter CMP(A > 1 && B > 1) in Studio 5000 version 38 with the lab
  controller to see whether the logical operators are accepted.
- ASIN or ACOS of a source outside -1 to 1 stores NaN in the destination, as 1756-RM018 says; PLCSim also sets S:V,
  as for any result with no finite value. LN or LOG of 0 or less is a minor fault (1756-RM018); PLCSim sets S:V and
  leaves the destination unchanged. SIN, COS, and TAN accept -205887.4 to 205887.4 in 1756-RM003; 1756-RM018 gives no
  limit. PLCSim keeps the limit, setting S:V and leaving the destination unchanged beyond it. EXPT with a negative X
  and a fractional Y is a minor fault; PLCSim also leaves the destination unchanged.
- EXPT with integer operands: PLCSim computes with integers and truncates a fractional result (2 ** -1 gives 0), and
  wraps a result outside the DINT range with S:V set.
- ABS and NEG of -2147483648: PLCSim wraps (the result stays -2147483648) and sets S:V.
- A REAL result with no finite value stored in an integer: the reference gives -1 for a positive result and 0 for a
  negative one for DIV and MOD by zero; PLCSim applies this to every instruction, and stores 0 for 0.0 / 0.
- ADD, SUB, MUL, DIV: whether integer results are computed as DINT and then stored (PLCSim) or in the destination's
  type. S:C: 1756-RM018 says only ADD and SUB with integers affect it, on "a carry or borrow that tries to use bits
  that are outside of the data type". PLCSim sets it for ADD when the two values added as unsigned 32-bit numbers
  exceed 32 bits, and for SUB when Source B, as an unsigned 32-bit number, is larger than Source A. Check ADD(-1,1,Dint)
  and SUB(18,25,Dint) on a controller, and ADD(100,100,SintTag) for the width.
- JMP and RET: PLCSim finishes the rung that holds a true JMP or RET (instructions after it on the same rung still
  run) before jumping or returning. The reference says only that execution jumps to the label's rung, and that the rest
  of the subroutine is not scanned after a RET; check a rung such as JMP(L) followed by OTE(X) on a controller.
- A runaway JMP loop or JSR recursion: a controller's task watchdog (500 ms by default) ends it with major fault type
  6, code 1. PLCSim does not time instructions, so it gives the same fault after 1,000,000 rungs in one scan or 200
  nested subroutine calls. What a controller does when nested calls exhaust its memory has not been checked.
- A subroutine with no RET, called by a JSR with return parameters: PLCSim leaves the return parameters unchanged.
  The reference faults a RET with too few return parameters but does not say what happens with no RET at all.
- JSR, SBR, and RET parameters of different types: Rockwell says only that they "may produce unexpected results".
  PLCSim converts between numbers (as an instruction stores a result, setting S:N, S:Z, and S:V), copies a structure
  to a structure of the same type, and copies nothing otherwise. Whole arrays are not passed (a tag with no index
  passes its first element).
- Verify does not check that a JMP's label exists (the reference gives major fault type 4, code 42 when it runs), or
  that a JSR's parameters match the subroutine's SBR and RET.
- AND, OR, XOR, NOT, MVM, and TO_BCD into a SINT or INT keep the low bits of the 32-bit result without an overflow,
  and set S:N and S:Z from the value stored (S:V and S:C cleared). The reference says only that the arithmetic status
  flags "are affected"; check AND(16#0F00,16#00FF,SintTag) on a controller.
- TO_BCD with a Source of 0 to 99,999,999 that has more digits than a SINT or INT Dest holds (TO_BCD(150,SintTag)):
  1756-RM018 gives 16#99 for a SINT only for a Source above 99,999,999. PLCSim keeps the low bits (16#50) without an
  overflow. Check it on a controller.
- SCP is in neither 1756-RM003 (2008) nor 1756-RM018, and the lab's Studio 5000 (version 38) does not list it in the
  Toolbox for the 1769-L16ER, so PLCSim leaves it out; a rung with SCP is reported as an unknown instruction. Typing
  SCP into a rung in version 38 for this controller would show whether it is accepted, and its help would give the
  formula to simulate.
- TND: PLCSim finishes the rung that holds a true TND before ending the routine, as it does for RET (see JMP and RET
  above); the reference says only that TND "acts as the end of the routine". Check TND() followed by OTE(X) on one
  rung on a controller.
- MCR: PLCSim checks that an MCR is the last instruction of its rung (counting a branch at the end as the last
  instruction, so an MCR inside one is reported). A JSR is never true inside a disabled zone, so a subroutine always
  starts with the override off; the reference's note that the override is reset when a subroutine returns is followed
  by giving the caller back its own override.
- UID and UIE change nothing: PLCSim runs one continuous task, so no other task can interrupt it.
- CPS behaves as COP: PLCSim updates I/O only between scans, so nothing can change the data during a copy.
- SWPB of an INT into a DINT sign extends the swapped INT (1756-RM018); SWPB into an INT Dest from a DINT Source is
  refused by Verify, as the reference allows only a DINT Dest for a DINT Source.
- SIZE, AVE, STD, and SRT: PLCSim's arrays have one dimension, so Dimension to Vary must be 0, and arrays of two or three
  dimensions (DINT[4,5]) cannot be made. SIZE of a BOOL array is not supported (BOOL arrays are not either).
- AVE and STD follow FAL's All-mode flow chart: they use the .LEN elements that start at the Array operand, whatever
  .POS holds when the rung goes true, and leave .POS equal to .LEN. Whether a nonzero .POS at that moment changes which
  elements are used is not documented. Reading past the end of the array sets .ER and leaves .POS at the number of
  elements available; the reference says only that .ER is set and the instruction stops. An overflow storing the
  result sets S:V and minor fault type 4, code 4, as other instructions do, and .ER. STD of a single element (N - 1 = 0)
  sets .ER. Check AVE with .POS 2 and with Length one past the array on a controller.
- SRT: what .POS holds after a sort is not documented; PLCSim leaves it unchanged.
- COP and FLL: a Length of 0 or less copies nothing. When COP's Source ends before
  the copy does, the reference calls the rest "unpredictable"; PLCSim stops at the end of the Source tag. FLL converts a
  REAL Source to an integer by rounding, ties to even, as other instructions store.
- The CONTROL's bit numbers (.EN 31, .EU 30, .DN 29, .EM 28, .ER 27, .UL 26, .IN 25, .FD 24) are not in either
  reference; they matter only when a CONTROL is copied with COP or read as a whole in an L5X file.
- SQO and SQL follow 1756-RM018's flow charts. SQO keeps .POS from Program to Run, as PLCSim does, which a lab
  1769-L16ER-BB1B confirmed (lab check T09); the 2008 reference's SQO text says it clears .POS.
- SQL's example in 1756-RM018 shows a value loaded at array_dint[5] by an SQL with Position 5, while its flow chart
  steps .POS before loading Array[.POS] (array_dint[6]); PLCSim follows the flow chart.
- SQO with .POS past the end of the array: the flow chart's check (setting .ER) applies to ControlLogix 5580
  controllers only, and the manual does not say what a CompactLogix 5370 does; PLCSim gives major fault type 4, code
  20, as an array index out of range is. SQI with .POS equal to the array's size (one past its end) is not covered by
  the flow chart's ".POS > size of array" check; PLCSim gives the same major fault.
- FFL, FFU, LFL, and LFU follow 1756-RM018's flow charts, which test for a .LEN of less than 0 in some places and of
  0 or less in others; PLCSim treats a .LEN of 0 or less, or a .POS below 0, as an empty and full stack (.EM and .DN
  set) and moves nothing. LFU's chart in 1756-RM018 adds 1 to .POS on an unload, which contradicts its own
  description; PLCSim follows the 2008 reference (subtract 1 from .POS, move Array[.POS] to Dest, clear that element).
  A Length longer than the array is major fault type 4, code 20, as for the sequencers.
- PID: 1756-RM018 gives the equations but not the units the controller computes in. PLCSim works in percent of the
  PV span (.MINS to .MAXS), so KP is in percent of output per percent of error, and scales .OUT to the CV through
  .MINCV and .MAXCV. Check with a P-only loop (KP 1, SP 50, PV 40 on a 0 to 100 span gives OUT 10).
- PID details that the reference leaves open, with what PLCSim does:
  - The derivative smoothing filter (.NDF clear) is not modeled; the derivative is always unfiltered.
  - Anti-reset windup: the integral grows only until the output reaches .MAXO or .MINO. .OLH and .OLL report an
    output the equation asked for beyond a limit, before the integral was held back.
  - Both manual modes also limit the output to .MINO to .MAXO.
  - Within the deadband the output holds its last value; an integer CV is not forced to 0 there.
  - The negative deviation alarm (.DVNA) sets when PV - SP is below .DVN, so .DVN is a negative number (default
    -100); 1756-RM018 does not give its sign.
  - The PID tag's byte layout, the order of its members, and the default values of a new tag (.MAXS, .MAXO, .MAXI,
    .MAXCV, .MAXTIE, .PVH, and .DVP 100; .DVN -100; .UPD 1; the rest 0) are PLCSim's own. An export of a lab project
    with a PID tag gives the real defaults. .CTL's bit numbers come from 1756-RM018.
  - PLCSim's PID box shows the Setpoint, Process Variable, and Output % below the operands; compare with Studio 5000's
    PID box.
- Instructions not yet simulated: all others, including FAL, FSC, CPS, SWPB, MSG, GSV/SSV, TND, MCR, JXR, and the
  string instructions. CMP does not compare strings yet.

## Data

- Data types: STRING, user-defined types, multidimensional arrays, and produced and consumed tags are not
  supported; an L5X file with them opens without those tags. Alias tags are supported, but an alias cannot be
  indexed (Alias[2]), and the tag list cannot point an existing alias somewhere else (delete it and add it again).
- Tag names may be up to 40 characters (letters, digits, and single underscores).

## Files

- L5X: PLCSim reads and writes the controller's tags (including aliases), its programs' ladder routines and tags,
  and the continuous task's schedule. It does not read the I/O configuration (Modules), data types, other routine
  languages, or periodic and event tasks; when a file has them, they are left out and listed. Saving writes only what
  PLCSim holds, so saving a project that opened with things left out loses them. Whether Studio 5000 imports an L5X
  file that PLCSim wrote has not been tried.
- Rungs are saved with the instruction names of Logix Designer version 36 and later (EQ, MOVE, SQRT, EXPT, and the
  others version 36 renamed). Studio 5000 version 35 or earlier would not recognize them; whether an earlier name in
  a CPT or CMP expression (SQR, ACS) is still accepted in version 38 has not been checked.

## User interface

- The ladder view puts the outputs that end a rung against the right rail. Studio 5000's exact rule (for example
  for a branch that mixes conditions and outputs) has not been compared rung by rung; screenshots of lab rungs would
  settle it.
- Online, PLCSim marks a contact as true from its bit, a coil from its bit, a box without status bits from its rung
  condition, and a timer or counter from its status bits. Compare these marks with Studio 5000 online for each
  instruction.
- Task properties: PLCSim shows only the Monitor tab's scan times, opened by clicking MainTask. Studio 5000's dialog
  (its tabs for type, priority, and watchdog, and how it is opened) has not been compared with the real one.
- The controller's clock (Studio 5000's Date/Time tab in Controller Properties) is not shown; it waits for the GSV
  instruction.
- A CPT or CMP expression too long for the instruction's box is cut off in the ladder view (the rung text editor shows
  it whole); how Studio 5000 draws a long expression has not been compared.
- The online bar's status lights are simulated: Controller OK goes red on a major fault; Energy Storage OK and I/O OK
  stay on. The mode reads Rem Run or Rem Prog because PLCSim changes mode from the software, which a real controller
  allows only with its keyswitch in REM; the keyswitch is not modeled.
- Ladder editor: pasted rungs go above the selected rung and pasted instructions after the selected one; dragged
  rungs go above the rung they are dropped on, and dragged instructions at the place on the wire, or after the
  instruction, they are dropped on. Check that Studio 5000 places them the same way, and that Ctrl copies when
  dragging. Several rungs can be selected (Shift with a click or an arrow key), but only one instruction or branch at
  a time. Branches are added around one instruction or as an empty branch; extending a branch over more
  instructions, as Studio 5000's branch handles do, is not supported.
- Undo covers rung edits only, not tags created, deleted, described, or set.
- The tags tabs (Controller Tags, and each program's Parameters and Local Tags) list tags, add tags and alias tags,
  delete them (in Program mode), set descriptions, and set any value, member, or element. They cannot rename a tag,
  change its type, or show program parameters, and module tags (Local:1:I, Local:2:I) are not listed. Studio 5000
  edits tags in a grid (Monitor Tags and Edit Tags); PLCSim uses a list with a row of fields below it.
- PLCSim's Toolbox lists its instructions in the categories, order, and names of Studio 5000 version 38's Toolbox for
  the 1769-L16ER (lab photos). Version 38 also offers these, which PLCSim does not simulate yet: Alarms (ALMA, ALMD),
  ASCII Conversion (DTOS, LOWER, RTOS, STOD, STOR, UPPER), ASCII String (DELETE, MID, FIND, INSERT, CONCAT),
  File/Misc. (FAL, FSC), For/Break (FOR, BRK), HMI (HMIBC), Input/Output (GSV, IOT, MSG, SSV), Program Control (EOT,
  SFP, SFR, EVENT), Special (DTR, DDT, FBC), and
  the Equipment Phase, Equipment Sequence, and Motion categories, which need equipment phases or motion axes the lab
  station does not have. The ASCII instructions also need the STRING data type. In the photo of Move/Logical a tooltip
  hides most of XOR's name; PLCSim shows "Bitwise Exclusive OR".
- The AVE, STD, and SRT boxes show .EN, .DN, and .ER at their right, and their second row reads "Dim. To Vary", as
  does SIZE's; MCR, TND, UID, and UIE are drawn as boxes with no operands. Compare with Studio 5000's boxes.
- The BSL, BSR, SQO, and SQL boxes show .EN and .DN at their right; FFL and LFL show .EN, .DN, and .EM, and FFU and
  LFU .EU, .DN, and .EM. Compare with Studio 5000's boxes.
- JSR, SBR, and RET parameters are added and removed in the rung text; the instruction box shows them but cannot add
  one. The box shows the input count as a row; compare with Studio 5000's JSR box, which may not show it.
- Crash reports: whether the browser version's report of a crash that ends the app reaches the browser's storage
  before .NET stops has not been tried (the handler stores it as the crash is reported). Raising an exception on a
  background thread in the browser version, reloading, and seeing the report would settle it. Report a problem opens
  GitHub's new-issue page with the build filled in on Windows; it has not been tried on a Mac or in a browser. Report on
  GitHub (from a crash report) has not been tried anywhere outside the tests, and a real crash in a Windows or Linux
  release build has not been seen: its report must name source files and line numbers, which come from the debug
  information inside the single program file.
- The browser version has been run in Chrome only (load the example, Run, press a pushbutton). Try it in Safari,
  Firefox, and Edge, including Open L5X and Save L5X, which use the browser's file dialogs.

## Programming languages

- Only ladder logic (RLL) is supported. Function Block Diagram (FBD), Structured Text (ST), and Sequential Function
  Chart (SFC) routines are not, and an L5X file with them does not open.
