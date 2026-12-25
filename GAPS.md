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
- The LabVolt 3201-00 (pushbuttons and lights) and 3205-00 (terminal strip) modules were not wired at the traced
  station (no patch leads). PLCSim's placeholder for the 3205-00: its red jack is +24 V, its black jack 0 V, jacks 1
  to 4 go to inputs 8 to 11, and jacks 5 to 8 to outputs 12 to 15. Its blue jack, three other yellow jacks, and green
  jack are not connected.
- The red part on the stand is an indicator light, not a pushbutton. It is not wired at the traced station; PLCSim
  takes its red jack as + and its blue jack as -, which a meter across the jacks, or the light's marking, would
  confirm.
- The three relays in the controller bay are drawn but not connected.
- Controller inputs are taken to be on at +24 V with their common at 0 V; outputs put +24 V on their terminal when
  on. The input and output commons and the supply terminals of the CompactLogix are not modeled.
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
  rocker switch turns the whole station off (the controller and the 24 V supply), as a trace at a lab station showed.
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
- The 1734-IK counter module follows 1734-UM006, which is written for DeviceNet configuration software. Not known: the names
  of its tag members in Studio 5000 (PLCSim has PresentData, StoredData, and Status in its input tag, and Control in its output
  tag, with the bits where the manual puts them), its configuration tag, and the choices of its properties window. Exporting
  a project with a 1734-IK in it would show them all. A program written for PLCSim's names must be changed to run on a real
  controller until then.
- Also open for the 1734-IK: whether a control bit acts once or for as long as it is on (PLCSim: as long), whether the status
  bits of the inputs are taken before the filters (PLCSim: before), whether new settings clear the count (PLCSim: they do),
  and whether the stored count of rate measurement is that of the last sample or a running total (PLCSim: the last sample).
  Its Period/Rate mode, the attenuator, safe-state control bits, and error codes are not simulated.
- The 1734-OE2V: 1734-UM001 gives the default clamps as -32,768 counts (0 V in 0 to 10 V mode) and +32,767 counts
  (+10 V), so PLCSim holds the output between 0 and 10 V and sets a clamp status bit only when the data equals -32,768
  or +32,767. Measure the output with data of 12,000 and of -500, and read the channel status, to confirm; whether the
  low clamp status bit is set in Program mode is also not known (PLCSim clears it).
- The embedded I/O's tags (Local:1:I with a Fault DINT and a Data INT, Local:1:O with a Data INT) and its 20 ms RPI
  come from a project exported from a lab controller. Its configuration tag (Local:1:C, with the input filter times and
  the outputs' fault and program modes) is not modeled. The names, slots, and tags of the two POINT I/O modules wait on
  an export of a lab project that has them.
- Patch leads are saved in the project's L5X file as XML processing instructions (`<?PLCSim-lead ...?>`), which a
  program that does not know them must skip. Importing such a file into Studio 5000 would confirm that it does; a
  project with no leads has none. The positions of switches and knobs are not saved.

## Controller behavior

- Scan time: each scan of the continuous task is taken to last 1 ms. Measure the scan time of typical lab
  programs (the task's scan times in Studio 5000) and the system overhead time slice, and model the time per
  instruction. The task properties panel shows this assumed 1 ms as the last and maximum scan time.
- Instruction timing within a scan: every instruction in a scan sees the time the scan started. I/O updates happen
  between scans, so an input never changes in the middle of a scan as it can on the controller.
- Input filter delays of the embedded inputs are not modeled.
- Power cycle: PLCSim keeps the tag values, and a controller that was in Run goes back to Run (with a prescan and S:FS
  set) when power returns. That follows from 1756-PM014, which describes the optional power-up handler as the way to
  keep a controller from returning to Run, but it is not stated for a CompactLogix 5370 with its keyswitch in REM. Turn
  a station off and on in Remote Run and read the mode, a tag's value, and any fault. PLCSim also clears a major fault
  at power-up, and starts at once; the real start-up time, the power-up handler, and the keyswitch are not modeled.
- Online editing: PLCSim edits a copy of a routine while the controller runs the original, and Finalize edits puts the
  copy in the controller between two scans. Studio 5000's separate steps (accept, test, untest, assemble) and its marks
  for original and replacement rungs are not there, and in the copy a box without status bits does not show whether it
  is true. A rung that did not change keeps its instructions' state; an instruction in a changed rung starts without a
  prescan, and what the controller does then (a timer or one-shot added online on a true rung) has not been checked.
- The wall clock starts from the computer's clock and time zone when a project opens, and stops while the station's
  power is off, where a real controller's clock goes on. The controller's clock is not saved.
- Tasks: a periodic task runs between scans, never in the middle of one, and is taken to add no time to the continuous
  task, so periodic tasks never overlap. A periodic task first runs one period after the controller goes to Run; when a
  real one first runs has not been checked. The task watchdog is kept but not used.
- Event tasks: an EVENT instruction runs one, in the middle of a task of lower priority or after one of higher priority,
  and so does its timeout. The other triggers (an I/O module's data, a consumed tag, motion) do not happen in PLCSim. A
  trigger while the task waits to run counts as an overlap, as one while it runs does; 1756-RM018 describes only the
  second.
- Faults: the fault log does not have Studio 5000's format.
- Fault routines follow 1756-PM014: a program's fault routine runs for a major fault in one of its instructions, then
  the Controller Fault Handler if it was not cleared; clearing it (type and code 0 in MajorFaultRecord) skips the
  instruction and goes on with the next. PLCSim goes on with the rung condition the skipped instruction had, which the
  manual does not state. A watchdog fault is not offered to the Controller Fault Handler, because PLCSim's stands for a
  loop with no end. The Info values of a fault record are 0. Fault routines are not prescanned unless a JSR calls them;
  whether the controller prescans them has not been checked. I/O faults do not occur.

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
- CTD: prescan sets .CD so a true rung does not count on the first scan, as prescan sets .CU for a CTU (a lab
  1769-L16ER confirmed the CTU, lab check T11); .OV and .UN set on wrapping are not confirmed.
- MOD, ADD, and SUB into a REAL destination from integer sources: PLCSim computes them as DINT. DIV (the reference's
  example) and MUL (a lab 1769-L16ER, lab check T13) compute as REAL, so these may too. Lab check T24 measures ADD.
- CPT and CMP data types: as 1756-RM018 says, PLCSim computes the whole expression as REAL when any operand is a REAL,
  when the expression uses SIN, COS, TAN, ASIN, ACOS, ATAN, LN, LOG, DEG, or RAD, or (CPT) when the Dest is a REAL;
  otherwise as DINT, wrapping each result to 32 bits and setting S:V on overflow. Not confirmed: how AND, OR, XOR, and
  NOT treat REAL values (PLCSim rounds them to DINT).
- Math functions outside their range: a lab 1769-L16ER stores negative infinity for LN(0) and positive infinity for
  SIN(300000.0), each with a minor fault (lab checks T16 and T17), and PLCSim does the same for LOG, COS, and TAN. Not
  confirmed: LN and LOG of a negative number (PLCSim stores NaN), SIN, COS, and TAN of a large negative number (PLCSim
  stores positive infinity), and exactly where their range ends (PLCSim uses 1756-RM003's -205887.4 to 205887.4;
  1756-RM018 gives no limit). ASIN or ACOS of a source outside -1 to 1 stores NaN, as 1756-RM018 says; PLCSim also
  sets S:V. EXPT with a negative X and a fractional Y is a minor fault; PLCSim also leaves the destination unchanged.
- EXPT with integer operands: PLCSim wraps a result outside the DINT range with S:V set. (A fractional result
  truncates: a lab 1769-L16ER gives 0 for EXPT(2,-1), lab check T15.)
- ABS and NEG of -2147483648: PLCSim wraps (the result stays -2147483648) and sets S:V.
- A REAL result with no finite value stored in an integer: the reference gives -1 for a positive result and 0 for a
  negative one for DIV and MOD by zero; PLCSim applies this to every instruction, and stores 0 for 0.0 / 0.
- ADD, SUB, MUL, DIV: whether integer results are computed as DINT and then stored (PLCSim) or in the destination's
  type. PLCSim's S:C for ADD and SUB matches a lab 1769-L16ER for ADD(-1,1), SUB(18,25), and ADD(100,100) into a SINT
  (lab checks T02 to T04); other destination types are not checked.
- RET and TND: PLCSim finishes the rung that holds a true RET or TND (instructions after it on the same rung still
  run) before ending the routine. The reference says only that the rest of the routine is not scanned. A true JMP ends
  its rung at once on a lab 1769-L16ER (lab check T10), so RET and TND may too; lab checks T21 and T22 measure it.
- A runaway JMP loop or JSR recursion: a controller's task watchdog (500 ms by default) ends it with major fault type
  6, code 1. PLCSim does not time instructions, so it gives the same fault after 1,000,000 rungs or passes of a loop
  (FOR, FAL, FSC, FBC, DDT) in one scan or 200 nested subroutine calls. What a controller does when nested calls exhaust
  its memory has not been checked.
- A subroutine with no RET, called by a JSR with return parameters: PLCSim leaves the return parameters unchanged.
  The reference faults a RET with too few return parameters but does not say what happens with no RET at all.
- JSR, SBR, and RET parameters of different types: Rockwell does not say what they give.
  PLCSim converts between numbers (as an instruction stores a result, setting S:N, S:Z, and S:V), copies a structure
  to a structure of the same type, and copies nothing otherwise. Whole arrays are not passed (a tag with no index
  passes its first element).
- Verify does not check that a JMP's label exists (the reference gives major fault type 4, code 42 when it runs), or
  that a JSR's parameters match the subroutine's SBR and RET.
- AND, XOR, NOT, and MVM into a SINT or INT keep the low bits of the 32-bit result without an overflow, and set S:N
  and S:Z from the value stored (S:V and S:C cleared), as OR into a SINT does on a lab 1769-L16ER (lab check T06).
- MCR: PLCSim checks that an MCR is the last instruction of its rung (counting a branch at the end as the last
  instruction, so an MCR inside one is reported). A JSR is never true inside a disabled zone, so a subroutine always
  starts with the override off; the reference's note that the override is reset when a subroutine returns is followed
  by giving the caller back its own override.
- UID and UIE change nothing. PLCSim interrupts a task only for an EVENT instruction in it; whether UID holds that event
  task off until UIE, as on a controller, is not simulated.
- CPS behaves as COP: PLCSim updates I/O only between scans, so nothing can change the data during a copy.
- SWPB of an INT into a DINT sign extends the swapped INT (1756-RM018); SWPB into an INT Dest from a DINT Source is
  refused by Verify, as the reference allows only a DINT Dest for a DINT Source.
- AVE, STD, and SRT with a Length past the end of the Dimension to Vary go on through the array as a block of memory, as
  1756-RM018 warns; only the end of the whole array is an error.
- Arrays that are members of a structure: PLCSim's file, FIFO, and sequencer instructions stop at the end of the member
  array. COP, CPS, and FLL do not accept an element of a BOOL array. Check COP into a member array with a Length past
  its end on a controller.
- FAL and FSC follow 1756-RM018's flow charts, which do not agree with its text everywhere. The charts leave .POS at the
  last element worked on (.LEN - 1) when .DN is set, and PLCSim does the same; the text says .POS = .LEN then. PLCSim
  goes on from the element after .POS when .IN is cleared or at the next scan or rising rung, as the 2008 reference's
  charts and FSC's example show. Lab check T23 measures it. A FAL overflow stores the
  wrapped value and records minor fault type 4, code 4, as other instructions do; the reference says only that .ER is
  set.
- Add-On Instructions follow 1756-PM010 (the 2009 edition). The order of the values in an instruction's tag, local
  tags included, follows 1756-RM084 (revision V, 2016). PLCSim uses a file's values only when the parameters read this
  way agree with the ones the file lists by name; otherwise the local tags start at their first values, the list shown
  when the file opens names the tag, and the file's own data is written back until the tag changes. That check cannot
  see a mistake among the local tags alone. The manual says that a SINT or INT local tag may move ahead to fill a gap,
  but not which one; PLCSim does not read the local tags of an instruction where that can happen, and keeps their
  values in an XML processing instruction (`<?PLCSim-values ...?>`) that only PLCSim reads, so Studio 5000 would start
  them over. An export from version 38 with known local values would confirm the order and show how the gaps are
  filled (tools/LabChecks/VISIT.md, Part A). An InOut parameter of several dimensions, protected source, the Postscan
  routine, and logic in Function Block Diagram are not supported. How long the EnableIn and EnableOut parameters keep
  their values between uses, and what prescan passes for a parameter whose argument is out of range, have not been
  checked.
- Structured text follows 1756-RM018's chapter on it. Each operation is done with REAL values when either side is a
  REAL, and otherwise with DINT values; whether the controller instead decides for the whole expression, as CPT does, is
  not stated. Check RealTag := 7 / 2 * 1.0 on a controller (PLCSim gives 3.0). The order of operations (comparisons
  before AND, NOT after negation) is Rockwell's published table for structured text. The math status flags do not
  change. These instructions have a structured text form: COP, CPS, SIZE, SRT, JSR, SBR, RET, TND, EVENT, GSV, SSV, IOT,
  UID, UIE, PID, SWPB, the ASCII string instructions, TONR, TOFR, RTOR, CTUD, OSRI, OSFI, BTDT, MVMT, ALMD, ALMA, and
  Add-On Instructions; the others that Studio 5000 has (such as MSG and the process control instructions) are not
  simulated.
- TOFR: PLCSim times only after TimerEnable has been set and cleared. 1756-RM018 says .ACC is not changed on the first
  scan but not whether the timer then runs. The layout of FBD_TIMER, FBD_COUNTER, FBD_ONESHOT, FBD_BIT_FIELD_DISTRIBUTE,
  and FBD_MASKED_MOVE is PLCSim's. BTDT with a bit number or a length out of range copies only Target, which has not
  been checked.
- ALMD and ALMA follow 1756-RM018. The layout of ALARM_DIGITAL and ALARM_ANALOG and the members PLCSim hides in them are
  PLCSim's. 1756-RM018 gives the count of the rising rate alarm two names; PLCSim uses ROCPosAlarmCount. To check on a
  controller: which bits of Status an ALMA sets for limits that are equal, whether an alarm that is unshelved when its
  time runs out changes UnshelveTime, and what the first scan after prescan does with a ProgAck that is already set
  (PLCSim waits for it to go off and on). Alarm messages, classes, the alarm log, and the alarm properties window are
  not simulated.
- An alarm tag of an opened file: PLCSim reads the settings whose names it knows and saves the file's own alarm data with
  those settings as they are now, times excepted. An alarm tag made in PLCSim is saved in a form only PLCSim reads,
  since no Studio 5000 export of one has been seen. Export a project with an ALMD and an ALMA to settle it.
- SIZE with an index out of range (`Values[Index]`) gives major fault type 4, code 20, as other instructions do, though the
  size does not depend on the index. Check it on a controller.
- FBC and DDT follow the flow charts of 1756-RM018, with one fault more: a Length past the end of the Source or
  Reference array gives major fault type 4, code 20. Check on a controller what a Length past the array does.
- FOR and BRK: PLCSim finishes the rung that holds a true BRK before leaving the routine, as for RET and TND. A Step
  Size of 0 never ends, and gives the watchdog fault.
- GSV and SSV reach these objects and attributes: CST (CurrentValue), FaultLog (MajorEvents, MajorFaultBits,
  MinorEvents, MinorFaultBits), Program (DisableFlag, LastScanTime, MajorFaultRecord, MaxScanTime, MinorFaultRecord,
  Name), Task (EnableTimeOut, InhibitTask, LastScanTime, MaxScanTime, Name, OverlapCount, Priority, Rate, StartTime,
  Status, Watchdog), and WallClockTime (ApplyDST, CSTOffset, CurrentValue, DateTime, DSTAdjustment, LocalDateTime). The
  others (Module, Controller, ControllerDevice, Routine, Message, and the rest of the Task and Program attributes) are
  not simulated, and an instruction with one does not verify. A program's scan times are its equal share of the task's
  assumed scan time. The 15 second limit on setting the clock is not modeled.
- ASCII string instructions: 1756-RM018 gives the fault codes, but only CONCAT's flow chart shows what Dest holds after
  one (the characters that fit). PLCSim does the same for INSERT and the others (code 52), leaves Dest unchanged for a
  Start or Quantity that is not valid (code 56), and stores 0 for a number STOD or STOR cannot fit (code 53). Storing a
  result clears the rest of .DATA. RTOS writes nine significant digits, from the reference's one example; how it writes
  values such as 1.0e10 and 0.00001 is not known (PLCSim gives 1E+10 and 9.99999975E-06). Lab check T25 measures it.
- AVE and STD follow FAL's older All-mode flow chart: they use the .LEN elements that start at the Array operand,
  whatever .POS holds when the rung goes true, and leave .POS equal to .LEN. Whether a nonzero .POS at that moment
  changes which elements are used is not documented. Reading past the end of the array sets .ER and leaves .POS at the
  number of elements available; the reference says only that .ER is set and the instruction stops. An overflow storing
  the result sets S:V and minor fault type 4, code 4, as other instructions do, and .ER. STD of a single element (N - 1
  = 0) sets .ER. Check AVE with .POS 2 and with Length one past the array on a controller.
- SRT: what .POS holds after a sort is not documented; PLCSim leaves it unchanged.
- COP and FLL: a Length of 0 or less copies nothing. When COP's Source ends before
  the copy does, the reference does not define the rest; PLCSim stops at the end of the Source tag. FLL converts a
  REAL Source to an integer by rounding, ties to even, as other instructions store.
- The CONTROL's bit numbers (.EN 31, .EU 30, .DN 29, .EM 28, .ER 27, .UL 26, .IN 25, .FD 24) are not in either
  reference. An export from a lab controller confirms .DN and .EM; the others matter only when a CONTROL is copied with
  COP or read as a whole in an L5X file.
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
  .MINCV and .MAXCV. A lab 1769-L16ER agrees for a P-only loop on a 0 to 100 span (lab check T07); the integral and
  derivative terms, and spans other than 0 to 100, are not checked.
- PID details that the reference leaves open, with what PLCSim does:
  - The derivative smoothing filter (.NDF clear) is not modeled; the derivative is always unfiltered.
  - Anti-reset windup: the integral grows only until the output reaches .MAXO or .MINO. .OLH and .OLL report an
    output the equation asked for beyond a limit, before the integral was held back.
  - Both manual modes also limit the output to .MINO to .MAXO.
  - Within the deadband the output holds its last value; an integer CV is not forced to 0 there.
  - The negative deviation alarm (.DVNA) sets when PV - SP is below .DVN, so .DVN is a negative number (default
    -100); 1756-RM018 does not give its sign.
  - The order of the PID tag's members is the one an export from a lab controller shows; .CTL's bit numbers come from
    1756-RM018.
  - PLCSim's PID box shows the Setpoint, Process Variable, and Output % below the operands; compare with Studio 5000's
    PID box.
- Instructions not yet simulated: all others; the User interface section lists those Studio 5000 offers for this
  controller.

## Micro820

PLCSim follows 2080-RM001B (2014) for the instructions, 2080-UM005G (2023) for the controller, and 9328-QR001B (2018)
for rung text. tools/LabChecks/MICRO820.md has the steps that would settle most of these with Connected Components
Workbench (CCW) and a controller.

- A current edition of 2080-RM001 has not been compared; the instructions may have changed since 2014.
- CTU stops counting at PV, and CTD at 0. The manual says that they count to a given value, not what a further count does.
- With EN off, a comparison passes no power. The manual says only that there is no comparison.
- An integer result too large for its type keeps the bits that fit. An ANY_TO block drops a REAL's fraction, which the
  manual states for ANY_TO_TIME only.
- Division by zero, and a SCALER with equal input limits, stop PLCSim's controller with a message. What a real one
  does is not documented.
- Edge contacts and R_TRIG see a contact that is already on at the first scan as an edge.
- TONOFF starts its ET again from 0 when the rung goes back before a delay is over.
- LIM_ALRM turns an alarm on at its limit and off half of EPS inside it. The manual's text says that half of EPS is used,
  but its timing diagram labels the lines with all of it. Running one past a limit and back would show which.
- With an up count and a down count in the same scan, CTUD's CV stays as it is, at PV and 0 too; the manual does not say.
- AVERAGE keeps the N it started with until RUN goes off. The manual says that a new N needs that, not what happens without.
- COP: a BOOL counts as one byte, 1 when it is on. Between two types of more than one byte, Swap reverses the bytes of each
  element of Dest. A copy that would run past Src or Dest changes nothing. Strings going to USINTs follow one another until
  Length is used up or the strings end; one that does not fit is cut short, and Sts is then 3 (2 when bytes are left over,
  which keep their values). Sts 10 is never given. The manual gives the list of Sts values, not these cases.
- TAN gives 1E+38 for the REAL nearest to PI/2 or another odd multiple of it, up to 1000 radians. A REAL cannot hold those
  angles exactly, and which values the controller takes for them is not documented.
- Blocks stand on a rung as with CCW's EN/ENO setting off: EN and ENO are there only where a block has no BOOL to join the
  rung. That setting, and ADD, MUL, AND, and OR with more than two inputs in ladder, are not offered.
- A number for a REAL input must be written with a decimal point, and values are never converted. Compare CCW's messages.
- The analog variables are taken to be UINT, with 0 to 4095 for 0 to 10 V in both directions; the manual gives 4095
  for the inputs. The digital side of inputs 0 to 3 turns on only at 24 V. Input filters, latches, and calibration are
  not modeled.
- Every cycle takes 1 ms. The real cycle time depends on the program, and is not measured.
- After a power cut the controller goes back to the mode it was in; the setting for that is not modeled. Setting an
  initial value in PLCSim also gives the variable that value at once.
- IPIDCONTROLLER follows the manual's block diagram, with its times taken as seconds, and its output is not limited.
  How often a real one samples, and its automatic tuning, are not described well enough to simulate.
- Rung text: Rockwell's published examples show BST, NXB, BND, XIC, XIO, OTE, TON, and ATN. The other names PLCSim
  writes (OTL, OTU, EQU, GRT, MOV, and the rest under the names Logix had before version 36, and P_CONTACT, N_CONTACT,
  REV_COIL, P_COIL, and N_COIL, which are PLCSim's own, and RET for the Return element) have not been pasted into CCW. Rung comments, aliases, and
  variables are not in the text.
- Variables cannot be moved between PLCSim and CCW: the file CCW exports is not documented. An exported file would
  show it.
- Structured text: the order of operations is not in the manual; PLCSim's has the comparisons before AND, XOR, and OR.
  Inputs of a block are given in order only, since a user of CCW reports that it refuses them by name.
- User-defined blocks: whether a body can use global variables is not stated; PLCSim lets it. Their parameters are single
  values.
- Arrays start at element 0; in CCW they start where the project says.
- Function block diagrams: the order in which CCW runs blocks that do not wait for each other is not in the manual;
  PLCSim takes the upper one first, then the one to the left. A diagram is copied to CCW as structured text, since
  CCW's diagrams have no text form that Rockwell describes. Jumps, returns, and labels in a diagram are not simulated.
- STRING variables hold 80 characters, and more are left out; in CCW a project chooses the size of each. The manual
  shows ANY_TO_STRING of a short time only (0s13 for 13 ms); PLCSim writes longer ones the same way, as 1m2s3, and a
  REAL with at least one decimal place. A string that is not a number converts to 0. Whether CCW's rung text takes
  characters in quotes is not known.
- The clock starts at the computer's time. DOY includes its Off day, TOW ends at its Off time, and Sunday is day 0;
  the manual gives only the ranges. TDF of times in the wrong order wraps around. TND lets its rung or statement
  finish, and SUS lets the cycle write its outputs before the controller stops.
- Timed interrupts: PLCSim runs them between cycles, not in the middle of one, and does not count lost ones, so UIC
  and UIF are left out. The numbers behind IRQ_STI0 and IRQ_STI1 are PLCSim's; the manual says to use the words. The
  user fault routine runs once, and cannot clear the fault.
- Edits while running (CCW's Run Mode Change): PLCSim goes from pending to running in one step, without Test Logic and
  Accept, and has no limit on their size.
- Not simulated: forces, input and high-speed counter interrupts, the DATE, LREAL, BYTE, WORD, DWORD, ULINT, and LWORD
  types, the remaining instructions of 2080-RM001 (SYS_INFO, and the serial port, communication, high-speed
  counter, recipe, and data log ones), plug-in modules other than the 2080-MOT-HSC, the microSD card, and communication. Names follow Logix's
  limit of 40 characters, not CCW's 128.
- Of the other Micro820 models, those with sinking transistor outputs or AC inputs, and the 2080-L20E that replaces this
  one, are not offered.
- PWM of the 2080-LC20-20QBB: 2080-RM001 gives Freq the type USINT, which cannot hold its range of 1 to 5000, and DutyCycle
  the type String. PLCSim has UINT for both; CCW's block shows the real ones. The manual does not say what output 6 does
  with its own variable while PWM is on (PLCSim: PWM wins) or when the controller leaves Run (PLCSim: PWM ends).
- The 2080-MOT-HSC is used through RA_HSCPlugIn, a block that Rockwell publishes as a sample to import into a CCW project,
  since 2080-UM004 describes no other way that PLCSim could follow. PLCSim has it built in, by the description in the manual:
  its code has not been seen. To be compared with the real block: that Rate is in counts each second, what Initialized does
  with a mode or filter that does not exist (PLCSim: it stays off), how long setting up takes, and what the count does at the
  ends of its range. The modes with an external reset and hold (the odd ones), presets, the module's output, its interrupts,
  the RA_EncoderFDBK and RA_ServoFDBK blocks, and the counter instructions of later CCW versions are not simulated.
- Voltages are ideal: a potentiometer's middle keeps its voltage whatever is connected to it, and a second supply
  cannot be added.
- The added motors, motor starter, air cylinders, heater, tank, displays, and sensors are PLCSim's, not models of
  products: their speeds, their connections, and the 0 to 10 V signals of the motor, heater, tank, and distance
  sensor. Sensors have PNP outputs only. The motor with speed control does not copy the lab station's motor panel,
  whose wiring is not known. Data sheets of the devices a course uses would let them be copied. The buzzer's sound has
  been tested on a Mac only; on Windows and in a browser it must be heard once to confirm it, and on Linux it is
  silent. The lab station's operator panel cannot be added.
- The stepper motor and the servo work at speeds that ordinary outputs can follow. 2080-UM005 says that no Micro820 has pulse
  train outputs, so fast steps are not simulated.
- With a part that makes or counts pulses, the station and its controllers run together in steps of 1 ms (longer on a slow
  computer), so a controller's ordinary inputs can miss a pulse shorter than that. The counter modules get every edge. The
  filters of the controllers' own inputs are not simulated.
- The noise filters of the counter modules pass a change once it has lasted half of a cycle of the filter's frequency. The
  tolerances in 1734-UM006 are not simulated, and 2080-UM004 does not say how the filters of the 2080-MOT-HSC work.
- A relay output of a real 2080-LC20-20QWB would wear out if it stepped a motor for long. PLCSim does not show that.
- The added switch and light box is like the lab station's desk box but has jacks; how it is wired inside is PLCSim's.
- The sorting conveyor's layout, speed, and connections are PLCSim's, not those of a product. A real trainer's wiring
  list and dimensions would let it be copied.

## Data

- Data types: module-defined types and produced and consumed tags are not supported; those tags cannot be used, but stay
  in the file. An existing alias cannot be pointed somewhere else (delete it and add it again).
- User-defined types: the layout (alignment, BOOLs packed into hidden SINTs, sizes
  rounded up to 4 bytes) follows Rockwell's description of Logix structures. A type with a LINT is taken to align it to
  8 bytes. COP between a type and an array of another type shows the layout; compare one on a controller. The names of
  the hidden SINTs are PLCSim's in a type made in PLCSim.
- Values in an L5X file are read and written in the L5K form, those of Add-On Instructions in both the L5K and
  Decorated forms, and those of structured text's timers, counters, and one-shots in the Decorated form. How Studio
  5000 writes a BOOL array in the L5K form (PLCSim writes 2#0 and 2#1 for each element) needs an export of a project
  with one.
- STRING tags are written to L5X in the L5K and String forms, from what is known of Studio 5000's exports; opening an
  export of a project with a STRING tag, and an array of them, would confirm the form.
- Tag names may be up to 40 characters (letters, digits, and single underscores).

## Files

- L5X: PLCSim holds a project's tags, data types, Add-On Instructions, tasks, fault handlers, and its programs' ladder
  and structured text routines. Everything else in a file it opened (the I/O configuration, Function Block Diagram and
  Sequential Function Chart routines, tags of types it does not have, how values are displayed, comments on members,
  and the rest) is written back as it was when the project is saved. A tag or routine renamed in PLCSim loses the
  parts of its own that PLCSim does not hold. The Decorated form of other values is left out where the L5K form is
  written. Whether Studio 5000 imports a file PLCSim wrote has not been tried, for a project made in PLCSim or for one
  it opened.
- The controller type and revisions of an opened file are kept, though PLCSim runs every project as a 1769-L16ER-BB1B.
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
- Task properties: PLCSim shows a task's type, period, priority, and scan times in one panel. Studio 5000's dialog has
  tabs with more; it has not been compared with the real one. Data types and the parameters of Add-On Instructions are
  edited as text, one to a line, where Studio 5000 has grids, and an event task's timeout and trigger cannot be edited.
- The structured text editor has line numbers and verify errors. It does not color the text, complete names, show values
  while the controller runs, or edit while it runs. In an Add-On Instruction's logic, the ladder shows the first values
  of the parameters, not those of one use of the instruction.
- The controller's clock (Studio 5000's Date/Time tab in Controller Properties) is not shown; a GSV of WallClockTime
  reads it.
- A CPT or CMP expression too long for the instruction's box is cut off in the ladder view (the rung text editor shows
  it whole); how Studio 5000 draws a long expression has not been compared.
- The online bar's status lights are simulated: Controller OK goes red on a major fault; Energy Storage OK and I/O OK
  stay on. The mode reads Rem Run or Rem Prog because PLCSim changes mode from the software, which a real controller
  allows only with its keyswitch in REM; the keyswitch is not modeled.
- Ladder editor: pasted rungs go above the selected rung and pasted instructions after the selected one; dragged
  rungs go above the rung they are dropped on, and dragged instructions at the place on the wire, or after the
  instruction, they are dropped on. Check that Studio 5000 places them the same way, and that Ctrl copies when
  dragging. Shift with a click selects several instructions, but only on one wire (a rung, or one leg of a branch). A
  selected branch's end handles move along the wire beside it and along its top leg; compare with Studio 5000's.
- Routines are added and deleted in the Controller Organizer, but not renamed. A program is added only with a periodic
  or event task or a fault handler, and programs cannot be moved between tasks, renamed, or deleted.
- Undo covers rung edits only, not tags created, deleted, described, changed, or set, and renaming a tag clears it.
- The tags tabs show a grid with Studio 5000's Name, Value, Alias For, Data Type, and Description columns, and open
  structures, arrays, and integers' bits. Values, names, and types are entered in the fields below the grid, not in it.
  The Style, Force Mask, External Access, and Constant columns, sorting, filtering, and program parameters are not
  there. Changing a tag's type keeps the values that fit, which has not been compared with Studio 5000.
- PLCSim's Toolbox lists its instructions in the categories, order, and names of Studio 5000 version 38's Toolbox for
  the 1769-L16ER (lab photos). Version 38 also offers these, which PLCSim leaves out: HMI (HMIBC), which needs
  an operator panel of a kind the lab station does not have; Input/Output (MSG), which needs a second controller on a
  network; Program Control (EOT, SFP, SFR), which serve sequential function charts, a language PLCSim lacks; and the
  Equipment Phase, Equipment Sequence, and Motion categories, which need equipment phases or motion axes the lab
  station does not have. In the photo of Move/Logical a tooltip hides most of XOR's name; PLCSim shows "Bitwise
  Exclusive OR". A tooltip hides part of FSC's name in the photo of File/Misc.; PLCSim shows "File Search and Compare".
- The AVE, STD, and SRT boxes show .EN, .DN, and .ER at their right, and their second row reads "Dim. To Vary", as
  does SIZE's; MCR, TND, UID, and UIE are drawn as boxes with no operands. Compare with Studio 5000's boxes.
- The BSL, BSR, SQO, and SQL boxes show .EN and .DN at their right; FFL and LFL show .EN, .DN, and .EM, and FFU and
  LFU .EU, .DN, and .EM. FBC and DDT show .EN, .DN, .FD, .IN, and .ER, ALMD .InAlarm and .Acked, and ALMA its four levels.
  Compare with Studio 5000's boxes.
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

- Ladder logic (RLL) and Structured Text (ST) are supported. Function Block Diagram (FBD) and Sequential Function Chart
  (SFC) routines are kept in the file but do not run, and a JSR to one does not verify.
