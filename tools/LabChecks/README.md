# Lab checks

`PLCSim-lab-checks.L5X` holds rungs that settle questions GAPS.md lists, on a lab 1769-L16ER-BB1B with Studio 5000
Logix Designer 38. Each rung stores its answer in a tag whose name starts with its check number (T01_ to T22_), so the
tags sort together in the tag list. The file is a rung export (Import Rungs), so it brings its tags but no controller,
modules, or tasks. PLCSim opens the same file (Open L5X), and tests/PLCSim.Tests/LabCheckTests.cs checks that PLCSim
gives the values in the tables below.

## At the lab PC

1. Open a project for the 1769-L16ER-BB1B that may be changed, or make a new one (File > New, 1769-L16ER-BB1B,
   version 38). Open its MainRoutine.
2. Right-click a rung (or the (End) rung) and choose Import Rungs. Pick `PLCSim-lab-checks.L5X`. Accept the tags it
   creates.
3. For T22, add a ladder routine named `T22_Sub` to the program, with one rung: `RET()MOVE(1,T22_AfterRet);`. Then add
   the rung `JSR(T22_Sub,0);` at the top of MainRoutine. The T21 rung must stay the last rung of MainRoutine, because
   nothing below a true TND runs. To type a rung as text, select it and double-click its number; leave out spaces.
4. Verify the routine, download to the controller, and go to Run (Remote Run). If Verify reports an error on the T21 or
   T22 rungs, a photo of the message is the answer.
5. In Controller Tags (Monitor Tags), read the tags of the checks still to measure.
6. Drag check, offline: drag an XIC onto another instruction in another rung and note where it lands; do it again
   holding Ctrl and note whether it copies.

## Still to measure

| Check | Question | Tag(s) | PLCSim gives |
| --- | --- | --- | --- |
| T21 | The rest of a rung runs after a true TND | T21_AfterTnd | 1 |
| T22 | The rest of a rung runs after a true RET | T22_AfterRet | 1 |

## Measured on a lab controller

PLCSim gives the same values.

| Check | Question | Tag(s) | The controller gives |
| --- | --- | --- | --- |
| T01 | Integer or REAL division for `7 / 2` in an expression | T01_Cpt7Div2, T01_CmpIsThree | 3, 1 |
| T02 | ADD(-1,1) sets S:C | T02_AddDint, T02_AddCarry | 0, 1 |
| T03 | SUB(18,25) sets S:C | T03_SubDint, T03_SubBorrow | -7, 1 |
| T04 | ADD(100,100) into a SINT | T04_AddSint, T04_Overflow, T04_Carry | -56, 1, 0 |
| T05 | TO_BCD(150) into a SINT | T05_BcdSint, T05_BcdOverflow | 16#50, 1 |
| T06 | OR(16#0F00,16#00FF) into a SINT | T06_OrSint, T06_OrOverflow, T06_OrNegative | 16#FF, 0, 1 |
| T07 | P-only PID: KP 1, SP 50, PV 40, spans 0 to 100 | T07_PidOut | 10 |
| T08 | Default values of a new PID tag | T08_PidDefaults (all members) | all 0 |
| T09 | SQO keeps .POS from Program to Run (toggle T09_Step, then go to Program and back to Run) | T09_Ctl.POS | kept |
| T10 | The rest of a rung runs after a true JMP | T10_AfterJump, T10_Skipped | 0, 0 |
| T11 | A CTU true from the first scan counts on that scan | T11_Count.ACC | 0 |
| T12 | REAL to DINT rounding of 2.5, 3.5, -2.5 | T12_Round2p5, T12_Round3p5, T12_RoundNeg2p5 | 2, 4, -2 |
| T13 | MUL(100000,100000) into a REAL | T13_MulReal | 1.0e10 |
| T14 | Division by zero inside CPT | T14_CptDivZero | 5 |
| T15 | EXPT(2,-1) into a DINT | T15_ExptNeg | 0 |
| T16 | LN(0) into a REAL that holds 7.0 | T16_Ln0 | negative infinity, minor fault |
| T17 | SIN(300000.0) into a REAL that holds 7.0 | T17_SinBig | positive infinity, minor fault |
| T18 | How Studio 5000 draws an FFL box | (ladder screenshot) |  |
| T19 | CMP accepts && (typed in: `CMP(2>1&&3>1)`) | (Verify) | refused: logical operators are not supported |
| T20 | SCP is accepted for this controller (typed in) | (rung editor) | refused: unrecognized instruction |
