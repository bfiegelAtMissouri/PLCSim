# Next visit: step by step

This guide assumes no experience with Studio 5000. Each step says what to click and what should happen. If something
else happens, take a photo of the whole screen and go to "If something goes wrong" at the end. Nothing in Part A touches
the station, so mistakes there cannot hurt anything.

| Part | What it settles | Needs |
| --- | --- | --- |
| A | Whether Studio 5000 stores the local (internal) tag values of an Add-On Instruction in the order its manual gives | A PC with Studio 5000 |
| B | Whether Studio 5000 opens files that PLCSim saved | The same PC, and a web browser |
| C | Eight small questions about how the controller behaves, and what it does after a power cut | The station |
| D | Optional extras | The station |

Part B matters most, and it needs the file that Part A makes. If the time is short, do A and B, which need no station.

## Before starting

1. On the lab PC, open the PLCSim page on GitHub in a browser. Click the green **Code** button, then **Download ZIP**.
2. Open the Downloads folder, right-click the ZIP file, and choose **Extract All**, then **Extract**.
3. In the extracted folder, open **tools**, then **LabChecks**. The files for this visit are there. Leave this window
   open. If the names do not end in .L5X, Windows is hiding the endings; that is fine.

## Part A: Add-On Instruction values (no controller needed)

The two layout files hold Add-On Instructions whose values are easy to recognize (1001, 2202, 5001, and so on). Studio
5000 reads them and saves them its own way, and the saved file shows where it puts each value. PLCSim already follows
the order in Rockwell's manual; this part confirms it, and shows how small values are packed, which the manual leaves
open.

### Make a new project

1. Start **Studio 5000**. On its opening screen click **New Project**. (If Logix Designer is already open: **File >
   New**.)
2. In the list of controllers find **1769-L16ER-BB1B** (typing 1769-L16 in the search box helps) and click it once.
3. In **Name** type `PLCSimLayout`. Click **Next**.
4. Set **Revision** to **38**. Leave everything else. Click **Finish**. The project opens after a short wait.

### Import the two files

5. At the left is the **Controller Organizer**. Under **Tasks**, open **MainTask**, then **MainProgram** (click the
   small arrows), and double-click **MainRoutine**. The ladder opens, with an empty rung or only (End).
6. Right-click on the **rung number** at the left of the ladder (or on **(End)**) and choose **Import Rungs...**.
   Do not use File > Open; it cannot read these files.
7. Go to the LabChecks folder, click **PLCSim-layout-1**, and click **Open** (or **Import**).
8. A window named **Import Configuration** opens. Change nothing and click **OK**.
9. Three new rungs appear, with boxes named Lay_Basic, Lay_Mixed, and Lay_Bits. At the left, **Add-On Instructions** now
   lists the same three names.
10. Do steps 6 to 8 again with **PLCSim-layout-2**. One more rung appears, with a box named Lay_Nest.

If the first file imports and the second does not, that is still a success: photograph the message and go on.

### Check one value, and save

11. At the left, double-click **Controller Tags**. At the bottom of the window that opens, click **Monitor Tags**.
12. Find **LayBasic** and click the **+** beside it. **LayBasic.InDint** should be 1001. Take a photo of the list.
13. Choose **File > Save As**. In **Save as type** choose the one that ends in **(\*.L5X)**. Name it
    `Layout-from-Studio` and save it to the Desktop. If a window with export options opens, leave it as it is and click
    **OK**.
14. Find the file on the Desktop. This is the file that matters most. Keep it for Part B.

### If neither file imports: make a small one by hand

1. At the left, right-click **Add-On Instructions** and choose **New Add-On Instruction...**. Name it `Lay_Hand`. Click
   **OK**.
2. In the window that opens, click the **Parameters** tab. In the first empty row type the name `InDint`, set **Usage**
   to **Input**, **Data Type** to **DINT**, and **Default** to `1001`. In the next row: `InBool`, Input, BOOL, `1`.
3. Click the **Local Tags** tab. Add `LocDint`, DINT, `1002`; then `LocReal`, REAL, `3.5`; then `LocBool`, BOOL, `1`.
   Click **OK**.
4. Double-click **Controller Tags**, and click **Edit Tags** at the bottom. In the empty row type the name `LayHand`,
   and in **Data Type** type `Lay_Hand`. Press Enter.
5. Go on from step 13 above.

## Part B: files from PLCSim (no controller needed)

1. In a web browser, open the PLCSim page (the browser version). Click **Save L5X...**. This saves PLCSim's example
   project. Name it `Example-from-PLCSim`.
2. In PLCSim click **Open L5X...** and open **Layout-from-Studio** from Part A. A list of what PLCSim does not support
   may show; photograph it and close it. Click **Save L5X...** and name the file `Layout-through-PLCSim`.
3. In Studio 5000 choose **File > Open**. Set the file type to **(\*.L5X)**, choose **Layout-through-PLCSim**, and click
   **Open**. Studio 5000 asks where to save the project it makes; click **Import**.
4. Photograph what happens: the project opening, or the error message. If it opens, look at **LayBasic.InDint** in
   Controller Tags as before; it should still be 1001.
5. Do steps 3 and 4 with **Example-from-PLCSim**. An error here is likely and useful: photograph all of its text.

## Part C: checks on the station

**Safety.** Downloading replaces the program in the controller and stops what it was doing. Make sure no one else is
using the station. Turn the motor panel's switch **Off** and keep hands clear of the disc. The check program turns on no
outputs.

### Load the program

1. In Studio 5000 make another new project as in Part A, steps 1 to 4, named `PLCSimChecks`.
2. At the left, right-click **MainProgram**, choose **Add**, then **Import Routine...**, choose **PLCSim-T22-routine**,
   and click **OK** in the next window. **T22_Sub** appears under MainProgram. (If the import is refused, see below.)
3. Open **MainRoutine**, and import the rungs of **PLCSim-visit-checks** as in Part A, steps 6 to 8. Eight rungs appear.
4. If an empty rung is left above or below them, click its number and press **Delete**. The rung with **TND** must be
   last.
5. Choose **Logic > Verify > Controller**. The **Errors** pane at the bottom should say 0 errors. If it lists an error,
   photograph it: for the TND and RET rungs, the error is the answer. Delete a rung with an error and go on.
6. On the front of the controller, set the small switch to **REM** (the middle).
7. Connect the USB cable. Choose **Communications > Who Active**. Open **USB** and click the controller (1769-L16ER).
   Click **Download**, and **Download** again in the warning. A warning about the time master or hazardous motion is
   normal.
8. If Studio 5000 asks whether to change to **Remote Run**, click **Yes**. Otherwise click the mode box at the top left
   (it says Rem Prog) and choose **Run Mode**. The box should say **Rem Run**.

### Read the answers

9. Double-click **Controller Tags** and click **Monitor Tags** at the bottom. The checks start with T21 to T28.
10. Click the **+** beside **T23_Ctl** to show its **.POS**. Photograph the names and values, in several photos if
    needed.

| Check | Tag | PLCSim gives | What it tells |
| --- | --- | --- | --- |
| T21 | T21_AfterTnd | 1 | 0 means a true TND ends its rung at once |
| T22 | T22_AfterRet | 1 | 0 means a true RET ends its rung at once |
| T23 | T23_Ctl.POS | 4 | 5 means a finished FAL leaves .POS at .LEN |
| T24 | T24_AddReal | -2.1474836e+009 | A positive value means ADD into a REAL is computed as REAL |
| T25 | T25_Big, T25_Small | '1E+10', '9.99999975E-06' | How RTOS writes very large and very small values |
| T26 | T26_Average | 20.0 | Another value means AVE starts at .POS |
| T27 | T27_LnNegative, T27_SinNegative | not a number, positive infinity | What is stored outside a function's range |
| T28 | T28_Starts | 1 | Used in the power check below |

The values do not need to match. A difference is what this visit is for.

### What a power cut does

11. Write down **T28_Starts**. The mode box must say **Rem Run**.
12. Turn the rocker switch on the analog panel **off**. The whole station goes dark. Studio 5000 says it lost the
    controller; click **OK**.
13. Wait 30 seconds, then turn it **on**. Wait until the controller's **OK** light is steady green, about a minute.
14. Look at the controller's **RUN** light and write down whether it is on.
15. In Studio 5000 choose **Communications > Go Online**. If it asks what to do, choose **Go Online**, not Download.
16. Write down the mode box (Rem Run, Rem Prog, or Faulted) and **T28_Starts**. Photograph the screen.

### If the T22 routine does not import

Right-click **MainProgram**, choose **Add > New Routine...**, name it `T22_Sub`, and click **OK**. Open it, click the
rung number, and press **Enter** (or double-click the number) to edit the rung as text. Type
`RET()MOVE(1,T22_AfterRet);` without spaces, and press Enter. Import the visit checks first in this case, since they
bring the tag.

## Part D: optional

- **Dragging.** Choose **Communications > Go Offline**. In MainRoutine, press the mouse on the **S:FS** contact (it
  looks like `] [`) and drag it onto a box in another rung. Write down where it lands. Choose **Edit > Undo**, and do it
  again holding **Ctrl**: does the first one stay?
- **Pushbutton lights.** With the station on, press DI 2 to DI 5 on the desk box. Does the button itself light up? Does
  it light with the controller in Program mode too?
- **Bay relays.** Which terminals do the wires from the three orange relays go to? Photos from close up are enough.

## What to bring back

- **Layout-from-Studio.L5X** (Part A). This one is needed.
- **Layout-through-PLCSim.L5X** and **Example-from-PLCSim.L5X** if Studio 5000 refused them.
- The photos, and the notes from the power check.

Email the files to yourself or use a USB stick. The .L5X files are needed, not the .ACD files.

## If something goes wrong

| What happens | What to do |
| --- | --- |
| "does not contain a Controller export" | File > Open was used. Use Import Rungs instead (Part A, step 6). |
| Import Rungs is gray | Studio 5000 is online. Choose **Communications > Go Offline**. |
| An import error with a list | Photograph all of it. Try the next file. |
| Run Mode is gray | The switch on the front of the controller is not at **REM**. |
| Most of the window is gray after a download | Normal: programs cannot be edited while online. |
| The controller is not in Who Active | Check that the station is on and the USB cable is in at both ends. Click the + beside USB. |
| The OK light flashes red | Photograph **Controller Properties > Major Faults**, then click **Clear Majors** there. |
