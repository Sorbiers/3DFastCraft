# 3DFastCraft 5.1.0: changes since 5.0.1, for testing

- **Compared:** release `v5.0.1` (27 December 2026) with branch `dev-roadmap`, commit `a170210` (29 December 2026)
- **Not released.** The next release is after 8 January 2027. Do not publish builds, pictures or this list.
- **Version number:** the app has to say **5.1.0**, in About. If it says 5.0.1, the build is an old one: run `build.bat` again.
- **Build:** close the app, run `build.bat`, start `build\3DFastCraft.exe`. Keep the `Languages` and `Step` folders beside it.
- **Automated tests:** all pass on the commit before the last (3,572). The last commit adds the two MCP tools; its own tests and
  the MCP, browser, language and house tests pass, but the whole suite has not been run on it.
- **Not checked by hand:** most of what is new since 28 December has only been seen in pictures made by the tests. Please look at
  it in the running app: the mouse, dragging, the dark theme, 125 % and 150 % screen scaling.

Priority: **A** new and large, test first. **B** changed behavior. **C** quick look.

---

## A1. House from a plan (new)

*Library > Buildings > House from a plan.* A picture of a floor plan becomes a house with doors and windows.
Have ready: a plan with thick black walls, one with gray walls or colored floors, one with double-line walls, a small thumbnail, a photo.

| # | Do | Expect |
|---|---|---|
| 1 | Open a plan with thick black walls | Walls dark, doors orange, windows blue, on the right places. No furniture or lettering taken for walls |
| 2 | Click an opening several times | Door, window, open passage, wall, door again; the counts change |
| 3 | Wheel, and drag with the right button | Zooms about the pointer, moves the plan |
| 4 | Measure on the plan: click both ends of a printed dimension, type `7.2 m`, then `23' 6"` | Size changes at once; the "guessed" note goes away |
| 5 | Scale that makes it larger than the plate | A note says which scale would fit |
| 6 | Windows..., Outside doors..., Inside doors... | The Library's settings open with a drawing from the front. After Apply the small picture changes. Outside and inside doors differ |
| 7 | Choose arched or round windows, press Add | The wall follows the shape: no open corners |
| 8 | Doors and windows: standing in their places / laid flat / openings only | In place: none sticks into a wall. Flat: on the next build plate, not over each other |
| 9 | Move Thinnest wall and Darkness | Walls are found again; openings you changed by hand keep their type |
| 10 | A plan with double-line walls, or a photo | Few or no walls, and the Tips open by themselves. No crash |
| 11 | Add, then Undo | One Undo takes the whole house away |
| 12 | Use it twice | Library > Recently used shows it. Heights and types are remembered until the app is closed |
| 13 | Save the project, open it again | House, doors, windows, their settings and the scale are as they were |

**Known limits, not bugs:** double-line and hatched walls are not found; an opening that was missed cannot be added; the guessed size is
some 10 % off; not in the browser version.

## A2. Doors and windows changed in place (new and changed)

| # | Do | Expect |
|---|---|---|
| 1 | Right-click one door of a finished house > Edit settings | The settings of **that** door, not of another |
| 2 | Choose the preset French doors, Apply | Same width and height as before; still in its opening and in the house's assembly |
| 3 | The same with a window, and with Type instead of Preset | Same |
| 4 | Library > Door > preset French doors, for a **new** door | Here the preset does set the size: 18 x 25 mm |
| 5 | Library > Window and Door: change numbers | The front drawing follows, also with Lay flat to print on |
| 6 | Select the whole house | No Edit settings for the house as a whole |

**Known limit:** the wall is not changed afterwards. A square window made arched later leaves its corners open.

## A3. Importing pictures (new)

*Import, or drop a file on the window.* PNG, JPG, WebP, BMP, GIF, TIFF.

| # | Do | Expect |
|---|---|---|
| 1 | Drop a logo on the empty plate | A window shows in blue what becomes solid. Import puts it on the plate, lying flat |
| 2 | A portrait or drawing with a transparent background | Its dark parts, not a black silhouette. **Shape only** gives the silhouette |
| 3 | A white logo on a transparent background | The logo, not nothing |
| 4 | Base plate: rectangle, round, following the outline | One printable piece; letters standing apart are joined by the outline one |
| 5 | One object per shape, with a base | Base and shapes are separate objects |
| 6 | A detailed photo | Refused with a message, window stays usable |
| 7 | Draw over it / Lithophane / House from a plan | Opens that tool with the same picture |
| 8 | Drop a picture while Sketch is open, then while Emboss is open | It goes into the open tool |
| 9 | Drop an STL, a project, several files | As in 5.0.1 |

## A4. Sketch: a picture underneath, and Trace (new)

| # | Do | Expect |
|---|---|---|
| 1 | Sketch > Load picture; change Opacity; Move the picture | Lies under the drawing, moves only while the button is on |
| 2 | Set the size: two clicks, a length, a scale, Apply | The picture and what was traced from it change size together |
| 3 | Trace, Straight and Curved, on a plan and on a logo | Straight: sharp corners. Curved: round stays round |
| 4 | Drag a traced point, then move a slider | Your correction stays; a message says to press Trace again |
| 5 | Extrude what was traced | A closed solid |
| 6 | Escape while setting the size or moving | Ends that only, not the sketch |

## A5. Melt, and Rebuild with three ways (new, replaces Smooth, Fuse, Make printable)

| # | Do | Expect |
|---|---|---|
| 1 | Two overlapping parts > Melt | They flow into each other at the joint; the rest of each part keeps its shape |
| 2 | One part, and Melt everything | Softened all over; no spikes, no change of height |
| 3 | Preview off and on; move the slider quickly | No freezing; a bar while the preview is built |
| 4 | Rebuild: keep the shape / from scratch / make printable | Each comes out closed. Make printable starts from the model's own height |
| 5 | Ctrl+K: type fuse, smooth, make printable | Finds the new places |

## A6. Pull, Push and Sketch on a face (new, in Surface)

Pull and Push a flat face, with and without **Grow outline**; Sketch on a face, move and turn it, extrude up and into the part.
Expect a closed part, and the view back where it was after leaving the sketch.

## A7. Languages (new)

Settings > Language: French and Russian. Look for English left over, cut-off words, buttons too narrow, on every tab and in Settings, Library
and Blueprint. Change back to English. Also in the browser version.

## A8. New file types (new)

| Type | Look at |
|---|---|
| STEP (`.step`, `.stp`) | Parts, names, colors, size; a large file can be stopped; what is said if the `Step` folder is missing |
| LAZ | Terrain, as from LAS |
| PLY | Models from scanners; a model in meters is not a speck |

## A9. MCP: read_plan and make_house (new)

With an AI client: "read this plan" with a file, correct one opening by its number, build at 1:50 with sliding windows. Then wrong
input: a file that is not there, a height without a unit, a setting that does not exist. Expect a clear reason and nothing on the plate.
Not offered in the app's own AI chat: that is meant.

---

## B. Changed behavior

| What | Look at |
|---|---|
| **Three settings are now off**: size labels, operation confirmations, tool guides | After an update from 5.0.1 and on a new installation. Each can be turned on in Settings, and stays so |
| **Messages** in the top left corner: green, orange, red | They stack, close, go after ten seconds and when another tool is taken up |
| **Merge and Subtract** | Parts that all but touch, or stop a hair short of a face; parts that do not touch are said not to, with the gap |
| **Repair** | Offers a rebuild from scratch for what it cannot mend |
| **Black view** after locking Windows and somebody else using the PC | The view comes back by itself within a few seconds. If not, send `render.log` |
| **Right-click menu** | The plate no longer moves with the pointer after it closes |
| **Print check, overhangs** | Letters lying on a part are not said to need support |
| **3MF from other programs** | Come in to the middle of the plate, parts as far apart as they were |
| **Surface and Sketch panels** | New layout; everything reachable in a narrow panel |

## C. Quick look

- **Shape...** (Insert): 20 ready shapes, among them wavy ribbon, spinning top, die. Add to collection from the right-click menu; remove one.
- **Library**: spring and tool handle.
- **Stretch** (Edit > More): longer and shorter; corners and holes keep their shape.
- **Blueprint**: GOST (ESKD) sheet; editing the text on a sheet; printing and PDF.
- **Lithophane** and terrain from a point cloud now appear in Recently used.

## Please check again: old things near the new ones

Opening and saving projects from 5.0.1 · Undo and Redo after each new tool · Emboss with text, SVG and pictures · Import of STL, OBJ, 3MF, GLB, SVG ·
Sketch without a picture · Library parts other than doors and windows, inserting and Edit settings · Export to 3MF and Open in slicer ·
Beginner, Advanced and Classic modes · dark theme in every new window.

## Reporting

One report for each problem: the version from About (5.1.0), Windows version and screen scaling, the steps, what you expected and what happened,
a screenshot or short video, and the file used if it may be shared. Mark it:

- **1** lost work, a crash, or a part that is not closed
- **2** a wrong result
- **3** looks, wording, translation
