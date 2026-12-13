# Gaps

What PLCSim does not yet simulate, or simulates without having been checked on a controller. Each item says what
would close it. "Measure" means running a test program on a lab 1769-L16ER-BB1B; "export" means a project exported
from Studio 5000 as L5X.

## Lab setup (waiting on photos and an exported project)

- The trainer: the window shows a generic switch per input and light per output. The lab's trainer (its switches,
  pushbuttons, lights, sensors, and any motors or other devices, and how they are wired to which points) is not
  modeled yet.
- Embedded I/O tags: the slot numbers (Local:1 for inputs, Local:2 for outputs) and the tag layout (a Fault DINT and a
  Data DINT whose bits are the points) are placeholders. An export of a lab project gives the real module names,
  slots, tag structure, and RPI.
- POINT I/O (1734) modules on the controller, if the lab uses any.
- The Studio 5000 version the lab uses (the L5X SoftwareRevision), and the controller firmware revision.

## Controller behavior

- Scan time: each scan of the continuous task is taken to last 1 ms. Measure the scan time of typical lab
  programs (the task's scan times in Studio 5000) and the system overhead time slice, and model the time per
  instruction.
- Instruction timing within a scan: every instruction in a scan sees the time the scan started. I/O updates happen
  between scans, so an input never changes in the middle of a scan as it can on the controller.
- Input filter delays of the embedded inputs are not modeled.
- Power cycle: the controller comes back in Program mode with tag values kept. What a power-up does with the
  keyswitch in RUN or REM, and the controller's power-up handler, are not modeled.
- Online editing (changing rungs in Run) is not supported.
- Tasks: one continuous task runs every program's main routine. Periodic and event tasks, JSR, and subroutines are
  not supported.
- Minor faults are recorded with type and code, but the fault log does not have Studio 5000's format, and
  GSV/SSV cannot read it.

## Instructions

Each instruction follows the Logix 5000 instruction help (Studio 5000 Logix Designer online help and publication
1756-RM003). These details are not yet confirmed and need the manual's flow charts or a measurement:

- TON and RTO: whether .ACC stops at the value it reached (PLCSim) or is limited to .PRE when the timer finishes.
- Timers: PLCSim keeps the fraction of a millisecond left over at each execution, so timers do not lose time with
  short scans. Measure a TON with a 1000 ms preset at a sub-millisecond scan time.
- TOF prescan: .ACC set to .PRE and the status bits cleared.
- RTO prescan: .EN and .TT cleared, .ACC and .DN kept.
- CTU and CTD: prescan sets .CU (.CD) so a true rung does not count on the first scan; .OV and .UN on wrapping.
- ONS, OSR, and OSF prescan values of the storage and output bits.
- REAL to integer conversion rounds to the nearest integer with ties to even.
- DIV by zero with integer operands: PLCSim stores -1 and records an overflow minor fault. Check the destination's
  value and the fault code.
- ADD, SUB, MUL, DIV: whether integer results are computed as DINT and then stored (PLCSim) or in the destination's
  type, and the S:N, S:Z, S:V, and S:C flags after each.
- Instructions not yet simulated: all others, including CPT, the bit shifts, file instructions (COP, FLL, FAL),
  MSG, GSV/SSV, JSR/RET, JMP/LBL, MCR, PID, and the string instructions.

## Data

- Data types: STRING, CONTROL, user-defined types, multidimensional arrays, alias tags, and produced and consumed
  tags are not supported.
- Tag names may be up to 40 characters (letters, digits, and single underscores).

## Files

- L5X: PLCSim reads and writes the controller's tags, its programs' ladder routines and tags, and the continuous
  task. It does not read the I/O configuration, data types, or other routine languages. Whether Studio 5000 imports
  an L5X file that PLCSim wrote has not been tried.

## User interface

- The ladder view draws instructions in order along the rung; Studio 5000 places outputs at the right rail.
- Rungs are edited as text. A graphical editor (drag instructions onto a rung, as in Studio 5000) is planned.
- The browser version builds but has not been run.
