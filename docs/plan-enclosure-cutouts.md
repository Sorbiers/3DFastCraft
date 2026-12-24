# Plan - openings in the electronics enclosure

The Library's electronics enclosure has standoffs and a lid, and no way in for a cable: its own note says
to cut the openings with Subtract. Once cut that way they are lost each time a setting is changed. Here
they become settings, so the box can be made larger, or its walls thicker, and every opening stays where
its socket is.

Built on 24 December 2026, all three parts. No box has been printed yet, so the sockets' places are the
drawings' and unproven.

## What is added

### 1. The board's own sockets

One setting, **Board's sockets**: none, or all of them. With a board from the list the enclosure knows
where each socket is, and cuts every opening in the right place.

- **"Raspberry Pi 4 or 5" becomes two entries.** Their holes are the same and their sockets are not: Ethernet
  and USB changed places, and the 5 has no headphone jack. An enclosure already saved with the old entry
  stays a Pi 4, and is the same box.
- Also the Pi Zero and the Arduino Uno, which are in the list now.
- A slot for the memory card, for the boards that have one.

### 2. Openings of your own

Up to **six**, for a custom board or whatever else is in the box:

| Setting | |
|---|---|
| Opening 1 | none, USB-C, micro-USB, USB-A, HDMI, Ethernet, power jack, headphone jack, round hole, rectangle |
| Side | front, back, left or right |
| Along | how far from the middle of that side |
| Height | of its middle, above the floor inside |
| Size | for a round hole or a rectangle only; the others have theirs |

Only the first is shown to begin with. The next one appears when the one before it is used, so a box with
none has one more row and not thirty.

### 3. Vents

**Vents**: none, in the lid, in the sides, or both. **Pattern**: slots or honeycomb. The number follows from the
room there is. They keep clear of the corners, the screw posts and the openings, and slots in a wall run
upright, so nothing needs support.

## What makes an opening right

- **It is the size of the plug and not of the socket.** The socket is behind the wall, 3 mm back as the box is
  now and 6 mm with a screwed lid. An opening the size of a USB-C socket would stop the cable's plastic body
  at the wall before it was in. USB-A and Ethernet stand out past the board's edge, and theirs are the size
  of the socket.
- **Two settings for the fit**: extra room round every opening, from the printer's own clearance, and a bevel on
  the outside edge that leads the plug in.
- **The lift-off lid has a lip** that hangs 4 mm down inside the wall. An opening that reached it would be
  half closed by it.

What cannot be made is refused with the reason, as everywhere in the Library: two openings that run into
each other, one that reaches the lip, a post, the floor or a rounded corner, or one wider than its side.

## How it fits the Library

- **A part's settings are a fixed list**, and openings are a list of any length. Six numbered ones need nothing new:
  the panel, the browser, MCP, saved recipes and changing a part later all work as they are. That comes to about
  50 settings, against 37 for the gear, which has the most now, and nearly all of them hidden. A real list would
  mean a new kind of setting in every one of those places, for the one part that needs it.
- **Everything new starts as none.** A box made before opens and comes out exactly as it was.
- **Over MCP** a model asks for it in words. `make` had to learn to take a setting that is there only once
  another is chosen, and `part_settings` to list those: `"Opening 1": "USB-C", "Opening 1 side": "Back"`.

## Where the numbers come from

Every socket's place and size is taken from the maker's drawing, and the drawing is named beside it in the
code. Two things a drawing does not give in figures: the Uno's sockets, measured off its drawing, which is to
scale, and the place of the Pi 4's memory card, taken to be the 5's. The plugs vary by make, so theirs are the largest their standard allows, where it says.

Drawings can be misread, and no test here would know. **One printed box for each board anybody has** is
the only proof, and until then the enclosure keeps its Beta mark.

## Steps

1. **Openings of your own**, with their refusals. Useful by itself, for any board.
2. **The boards' sockets**, and the Pi 4 and 5 apart.
3. **Vents.**
4. **The rest**: the panel's summary and notes, three starting points (Pi 4, Pi 5 and Arduino with their sockets and
   vents), a case for the MCP evaluation, and the guide's page when phase 3 comes to it.

Tests: each opening goes right through and is where it was asked for; nothing else is cut; a changed wall or size
keeps it at its socket; each refusal; an enclosure saved before is the same to the last triangle; and the
Library's sweep over the settings' ends and mixes, which holds every part to being watertight.

## Not in this

- **Clicking on the box to place an opening.** Numbers first. It would suit other parts too, and is a piece of work
  of its own.
- **More boards**: ESP32, Pico, Nano. Each needs its drawing, and is best done for one somebody has.
- Lettering by the sockets, which Emboss does, and buttons, light guides, gaskets and snap-in panels.

## To decide

1. **Which boards there are to print a test for.** They go first.
2. **Six openings**, or another number.
