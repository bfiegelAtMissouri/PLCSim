# Lab checks

`PLCSim-lab-checks.L5X` holds rungs that settle questions GAPS.md lists, on a lab 1769-L16ER-BB1B with Studio 5000
Logix Designer 38. Each rung stores its answer in a tag whose name starts with its check number (T01_ to T20_), so the
tags sort together in the tag list. The file is a rung export (Import Rungs), so it brings its tags but no controller,
modules, or tasks. PLCSim opens the same file (Open L5X), and tests/PLCSim.Tests/LabCheckTests.cs checks that PLCSim
gives the values in the table below.

## At the lab PC

1. Open a project for the 1769-L16ER-BB1B that may be changed, or make a new one (File > New, 1769-L16ER-BB1B,
   version 38). Open its MainRoutine.
2. Right-click a rung (or the (End) rung) and choose Import Rungs. Pick `PLCSim-lab-checks.L5X`. Accept the tags it
   creates. If the import is refused, a screenshot of the message is the result.
3. Add two rungs by hand: select a rung, double-click its number (or right-click > Edit Rung) to type rung text, and
   enter each of these as its own rung. Screenshot any verify error; that is the answer.
   - `CMP(2 > 1 && 3 > 1)OTE(T19_LogicalAnd);` (are the logical operators of 1756-RM018 accepted?)
   - `SCP(5000,0,10000,0.0,100.0,T20_Scp);` (is SCP accepted for this controller?)
   If either is refused, delete that rung so the project verifies.
4. Verify the routine, download to the controller, and go to Run (Remote Run).
5. T09: in Controller Tags (Monitor Tags), set T09_Step to 1, then 0, then 1, then 0 (.POS of T09_Ctl is then 2).
   Go to Program, then back to Run, and read T09_Ctl.POS.
6. Screenshots:
   - Controller Tags, Monitor Tags, with the T01_ to T20_ tags showing their values. Expand T07_Pid, T08_PidDefaults,
     T09_Ctl, and T11_Count (several screenshots are fine).
   - The ladder with the PID rung (T07) and the FFL rung (T18) visible, to show how Studio 5000 draws those boxes.
   - Controller Properties > Minor Faults, which lists the minor faults the checks record.
7. Drag check, in the routine: drag an XIC onto another instruction in another rung and note where it lands; do it
   again holding Ctrl and note whether it copies.
8. Save the project as an L5X (File > Save As, type L5X) and copy it back. It answers questions on its own: the real
   tag structure of the embedded and POINT I/O modules, the default values of a new PID tag (T08_PidDefaults), and
   the attributes Studio 5000 writes.

## What to compare

| Check | Question | Tag(s) | PLCSim gives |
| --- | --- | --- | --- |
| T01 | Integer or REAL division for `7 / 2` in an expression | T01_Cpt7Div2, T01_CmpIsThree | 3, 1 |
| T02 | ADD(-1,1) sets S:C | T02_AddDint, T02_AddCarry | 0, 1 |
| T03 | SUB(18,25) sets S:C | T03_SubDint, T03_SubBorrow | -7, 1 |
| T04 | ADD(100,100) into a SINT | T04_AddSint, T04_Overflow, T04_Carry | -56, 1, 0 |
| T05 | TO_BCD(150) into a SINT | T05_BcdSint, T05_BcdOverflow | 16#50, 0 |
| T06 | OR(16#0F00,16#00FF) into a SINT | T06_OrSint, T06_OrOverflow, T06_OrNegative | 16#FF, 0, 1 |
| T07 | P-only PID: KP 1, SP 50, PV 40, spans 0 to 100 | T07_PidOut, T07_PidCV | 10, 10 |
| T08 | Default values of a new PID tag | T08_PidDefaults (all members) | PLCSim's own defaults |
| T09 | SQO keeps .POS from Program to Run | T09_Ctl.POS | kept (a lab controller keeps it too) |
| T10 | The rest of a rung runs after a true JMP | T10_AfterJump, T10_Skipped | 1, 0 |
| T11 | A CTU true from the first scan counts on that scan | T11_Count.ACC | 0 |
| T12 | REAL to DINT rounding of 2.5, 3.5, -2.5 | T12_Round2p5, T12_Round3p5, T12_RoundNeg2p5 | 2, 4, -2 |
| T13 | MUL(100000,100000) into a REAL | T13_MulReal | 1410065408 (computed as DINT) |
| T14 | Division by zero inside CPT | T14_CptDivZero | 5 |
| T15 | EXPT(2,-1) into a DINT | T15_ExptNeg | 0 |
| T16 | LN(0) into a REAL that holds 7.0 | T16_Ln0 | 7.0 |
| T17 | SIN(300000.0) into a REAL that holds 7.0 | T17_SinBig | 7.0 |
| T18 | How Studio 5000 draws an FFL box | (ladder screenshot) |  |
| T19 | CMP accepts && | T19_LogicalAnd | not accepted (PLCSim leaves && out) |
| T20 | SCP is accepted for this controller | T20_Scp | not accepted (PLCSim leaves SCP out) |
