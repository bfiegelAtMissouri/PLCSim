# Micro820 checks

What to try with a real Micro820 (2080-LC20-20QWB) and Connected Components Workbench (CCW), to settle what Rockwell's
manuals leave open. Each part stands alone; Parts A and B need only CCW, not a controller. For each check, write down what
happened or take a photo. A difference from PLCSim is what these checks are for.

## Part A: move a program from PLCSim to CCW

1. In PLCSim, choose **New > Micro820 bench, wired example**. At the lower left, click **Copy program for CCW**.
2. In CCW, make a new project for a 2080-LC20-20QWB. Right-click **Programs** and add a ladder diagram program. Open it.
3. Above the ladder, open **LD Text Input** (the small toggle at its edge). Click in the box beside rung 1 and paste.
4. Photograph the result. Three rungs should appear; warnings about variables that do not exist are expected.
5. Paste each of these lines as a rung, and note which ones CCW refuses or draws differently:

```
XIC A OTL B
XIC A OTU B
XIC A CTU Counter_1 Clear 5 ?
GRT Level 100 OTE High
XIC A ADD Level 1 Level
XIC A MOV Level Copy
XIC A R_TRIG Edge_1 OTE B
XIC A MOV 'Motor on' Message
```

6. Put a **pulse rising edge contact** and a **reverse coil** on a rung with the Toolbox. Photograph the text CCW shows for it:
   PLCSim's names for these (`P_CONTACT`, `REV_COIL`) are its own.

## Part B: files from CCW

1. In the same project, add a global variable of type TIME with an initial value and **Retained** checked, and one DINT array.
2. Right-click the controller in the Project Organizer, and choose **Export > Variables**. Keep the file.
3. In the global variables, look at the data type of `_IO_EM_AI_00` and `_IO_EM_AO_00`. PLCSim uses UINT.
4. In a structured text program, try `Wait(IN := Go, PT := T#3s);` and `Wait(Go, T#3s);`, and build. PLCSim takes the second only.

The exported file would let PLCSim write variable files that CCW imports.

## Part C: with the controller

Safety: nothing here needs an output wired. Leave the output terminals empty.

| Check | Program | PLCSim gives |
| --- | --- | --- |
| M1 | A CTU with PV 3, counted 5 times: its CV | 3 |
| M2 | `GT Level 100` on a rung whose contact is off: does the coil after it turn on? | No |
| M3 | A DINT divided by 0 | The controller stops with a message |
| M4 | A SINT of 127, plus 1 | -128 |
| M5 | ANY_TO_DINT of 2.9, and of -2.9 | 2 and -2 |
| M6 | A P contact on an input that is on before the controller goes to Run: is there a pulse at the first scan? | Yes |
| M7 | `__SYSVA_TCYCURRENT` with a small program | T#1ms |
| M8 | Turn the power off and on in Run: does it run again? Which variables kept their values? | It runs; only retained ones |
| M9 | A knob on input 0 and +DC10, turned slowly up: the voltage where `_IO_EM_DI_00` turns on | Only at 24 V |
| M10 | A TONOFF whose rung goes off halfway through PT: its ET | T#0s |
| M11 | `S := ANY_TO_STRING(T#1h2m3s4ms);` and `ANY_TO_STRING(2.5)` | `1h2m3s4` and `2.5` |
| M12 | `N := ANY_TO_DINT('abc');` | 0 |
| M13 | A program in STI0 every 20 ms that counts: after 10 s, its count | 500 |
| M14 | TND with an OTE after it on the rung: does the coil turn on? | Yes |
