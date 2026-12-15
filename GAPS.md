# Gaps

What PLCSim does not yet simulate, or simulates without having been checked on a controller. Each item says what
would close it. "Measure" means running a test program on a lab 1769-L16ER-BB1B; "export" means a project exported
from Studio 5000 as L5X.

## Lab setup (waiting on the station's wiring list and an exported project)

The station view draws the lab station from photos. These parts of it are placeholders until the wiring is known:

- The desk box: DI 0 to DI 5 are wired from +24 V to inputs 0 to 5, and DO 0 to DO 8 from outputs 0 to 8 to 0 V.
- The LabVolt 3205-00: its red jack is +24 V, its black jack 0 V, jacks 1 to 4 go to inputs 8 to 11, and jacks 5 to 8
  to outputs 12 to 15. Its blue jack, three other yellow jacks, and green jack are not connected.
- The pushbutton on the stand is taken to be normally open.
- The three relays in the controller bay are drawn but not connected.
- Controller inputs are taken to be on at +24 V with their common at 0 V; outputs put +24 V on their terminal when
  on. The input and output commons and the supply terminals of the controller are not modeled.
- The circuit is modeled as 24 V DC logic: each net is at +24 V, at 0 V, floating, or shorted. Currents, voltage
  drops, relay pickup and dropout times, and contact bounce are not modeled.
- The operator panel (PanelView 800 2711R-T4T) is drawn but not simulated; its screens are designed in Connected
  Components Workbench, not Studio 5000.
- The motor panel's switch and speed knob turn the disc on the screen; the motor's wiring to the controller, if any,
  is not known, and the PWM speed controller is not modeled.
- The analog panel: its Analog In knob is wired to channel 0 of the 1734-IE2V and gives 0 to 10 V across its turn while
  the panel's switch is on (0 V while it is off), and its 0 to 10 V meter shows channel 0 of the 1734-OE2V. The
  panel's wiring, what its switch powers, and the knob's voltage range are not known.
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

Each instruction follows the Logix 5000 instruction help (Studio 5000 Logix Designer online help and publication
1756-RM003). The compare, compute, advanced math, trigonometry, move/logical, math conversion, and file instructions
follow the 2008 edition of 1756-RM003 (RM003K); the bit shift and sequencer instructions follow its successor,
1756-RM018 (November 2026), whose flow charts are clearer. 1756-RM018 no longer lists CompactLogix 5370 controllers
among those it covers, so where the two editions differ, PLCSim assumes the 1769-L16ER behaves as the newer one says;
checking the other instructions against 1756-RM018 is still to do. These details are not yet confirmed and need the
manual's flow charts or a measurement:

- TON and RTO: whether .ACC stops at the value it reached (PLCSim) or is limited to .PRE when the timer finishes.
- Timers: PLCSim keeps the fraction of a millisecond left over at each execution, so timers do not lose time with
  short scans. Measure a TON with a 1000 ms preset at a sub-millisecond scan time.
- TOF prescan: .ACC set to .PRE and the status bits cleared.
- RTO prescan: .EN and .TT cleared, .ACC and .DN kept.
- CTU and CTD: prescan sets .CU (.CD) so a true rung does not count on the first scan; .OV and .UN on wrapping.
- ONS, OSR, and OSF prescan values of the storage and output bits.
- REAL to integer conversion rounds to the nearest integer with ties to even.
- DIV and MOD into a REAL destination: the reference's DIV example gives a REAL quotient from integer sources, and
  PLCSim does this for DIV and SQRT; whether MOD, ADD, SUB, and MUL do the same is not stated.
- CMP order of operation: the 2008 reference ranks comparisons above + and - (so A + B > C would compare B with C
  first), while the version 37 help's CMP table has AND at seventh place, which suggests comparisons moved. PLCSim
  evaluates + and - before comparisons and comparisons before AND. The version 38 help's CMP table would settle it.
- CPT and CMP data types: PLCSim computes the whole expression as REAL when any operand is a REAL or a REAL-only
  function (SIN, COS, TAN, ASN, ACS, ATN, LN, LOG) appears, and otherwise as DINT, wrapping each result to 32 bits and
  setting S:V on overflow. Not confirmed: whether the type is chosen per operation instead, how AND, OR, XOR, and NOT
  treat REAL values (PLCSim rounds them to DINT), what a division by zero inside an expression gives (PLCSim uses the
  dividend, as DIV does), and how DEG and RAD round with integers (PLCSim truncates).
- A source outside the valid range of LN or LOG (0 or less), ASIN or ACOS (outside -1 to 1), or SIN, COS, or TAN
  (beyond 205887.4): the reference says only that the source must be in range (and for LN and LOG that S:V is set).
  PLCSim sets S:V and leaves the destination unchanged. EXPT with a negative X and a fractional Y is a minor fault;
  PLCSim also leaves the destination unchanged.
- EXPT with integer operands: PLCSim computes with integers and truncates a fractional result (2 ** -1 gives 0), and
  wraps a result outside the DINT range with S:V set.
- ABS and NEG of -2147483648: PLCSim wraps (the result stays -2147483648) and sets S:V.
- A REAL result with no finite value stored in an integer: the reference gives -1 for a positive result and 0 for a
  negative one for DIV and MOD by zero; PLCSim applies this to every instruction, and stores 0 for 0.0 / 0.
- ADD, SUB, MUL, DIV: whether integer results are computed as DINT and then stored (PLCSim) or in the destination's
  type, and the S:N, S:Z, S:V, and S:C flags after each.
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
- TO_BCD with a Source above 99,999,999: the reference's flow chart sets S:V; PLCSim also records minor fault type 4,
  code 4 and leaves Dest unchanged. BCD_TO with a digit above 9 (16#00A0): the reference does not say; PLCSim counts
  the digit at its value (16#00A0 gives 100). The same goes for the CPT functions TOD and FRD.
- SCP is in neither 1756-RM003 (2008) nor 1756-RM018. PLCSim uses the straight-line formula that descriptions of SCP
  give, Output = (Input - Input Min) x (Scaled Max - Scaled Min) / (Input Max - Input Min) + Scaled Min, without
  limiting the Output, computed as REAL and rounded into an integer Output. With Input Min equal to Input Max it sets
  S:V and leaves Output unchanged. The version 38 help for SCP would confirm the formula, the data types, and that case.
- COP and FLL: a Length of 0 or less copies nothing; COP with a REAL Length rounds it. When COP's Source ends before
  the copy does, the reference calls the rest "unpredictable"; PLCSim stops at the end of the Source tag. FLL converts a
  REAL Source to an integer by rounding, ties to even, as other instructions store.
- The CONTROL's bit numbers (.EN 31, .EU 30, .DN 29, .EM 28, .ER 27, .UL 26, .IN 25, .FD 24) are not in either
  reference; they matter only when a CONTROL is copied with COP or read as a whole in an L5X file.
- SQO and SQL follow 1756-RM018's flow charts. The 2008 reference's SQO text says it clears .POS on each change from
  Program to Run, which neither manual's prescan table lists (PLCSim keeps .POS). Check with an SQO on a controller.
- SQL's example in 1756-RM018 shows a value loaded at array_dint[5] by an SQL with Position 5, while its flow chart
  steps .POS before loading Array[.POS] (array_dint[6]); PLCSim follows the flow chart.
- SQO with .POS past the end of the array: the flow chart's check (setting .ER) applies to ControlLogix 5580
  controllers only, and the manual does not say what a CompactLogix 5370 does; PLCSim gives major fault type 4, code
  20, as an array index out of range is. SQI with .POS equal to the array's size (one past its end) is not covered by
  the flow chart's ".POS > size of array" check; PLCSim gives the same major fault.
- Instructions not yet simulated: all others, including the FIFO and LIFO instructions (FFL, FFU, LFL, LFU), FAL,
  FSC, CPS, SWPB, MSG, GSV/SSV, TND, MCR, JXR, PID, and the string instructions. CMP does not compare strings yet.

## Data

- Data types: STRING, user-defined types, multidimensional arrays, and produced and consumed tags are not
  supported; an L5X file with them opens without those tags. Alias tags are supported, but an alias cannot be
  indexed (Alias[2]), and aliases cannot be created or changed in PLCSim's tag list yet.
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
- Ladder editor: instructions cannot yet be dragged to move or copy them (cut and paste instead). Pasted rungs go above
  the selected rung and pasted instructions after the selected one; check that Studio 5000 places them the same way.
  Only one instruction, branch, or rung is copied at a time. Branches are added around one instruction or as an empty
  branch; extending a branch over more instructions, as Studio 5000's branch handles do, is not supported.
- Undo covers rung edits only, not tags created or deleted.
- The tags tabs (Controller Tags, and each program's Parameters and Local Tags) list tags and add new ones; they cannot
  yet edit or delete tags, set descriptions, or show program parameters. Module tags (Local:1:I, Local:2:I) are not
  listed.
- The Toolbox categories File/Misc., File/Shift, Math Conversion, and Sequencer, and SCP's place under Compute/Math,
  are not in the lab photos; compare them with Studio 5000 version 38's Toolbox.
- The BSL, BSR, SQO, and SQL boxes show .EN and .DN at their right; compare with Studio 5000's boxes.
- JSR, SBR, and RET parameters are added and removed in the rung text; the instruction box shows them but cannot add
  one. The box shows the input count as a row; compare with Studio 5000's JSR box, which may not show it.
- The browser version has been run in Chrome only (load the example, Run, press a pushbutton). Try it in Safari,
  Firefox, and Edge, including Open L5X and Save L5X, which use the browser's file dialogs.

## Programming languages

- Only ladder logic (RLL) is supported. Function Block Diagram (FBD), Structured Text (ST), and Sequential Function
  Chart (SFC) routines are not, and an L5X file with them does not open.
