# 3DFastCraft

A lightweight Windows app for 3D printing: shapes at exact sizes, cut and combine, a library of
parts made to your numbers, watertight STL and 3MF. Ask an AI model for a part and it builds it
here, through MCP; open the app in any browser on your network.

**Website: [3dfastcraft.com](https://3dfastcraft.com/)** · [Download the latest release](https://github.com/Sorbiers/3DFastCraft/releases/latest)

> **In active testing.** Tools marked **beta** are new and still being proved in real prints -
> check what they give you before a long print. Releases come often.

![3DFastCraft](docs/screenshot.jpg)

## The idea

It began as a replacement for **Microsoft 3D Builder**, which Microsoft retired: the same short
path from a shape on the plate to a printable part, with almost nothing to learn first. It then
grew well past it - a parts library, working mechanisms, molds, patterns, lithophanes.

Three modes, asked for at the first start and changed at any time with the switch at the top right.
**Classic** is laid out as 3D Builder was: its tabs and buttons, a menu behind the three lines, each
tool's settings in a bar across the top, and an endless table with the distances written on it.
**Beginner** has the tools 3D Builder had, on this app's own tabs. **Advanced** (the default) has
every tool. Only buttons differ - every key works in all three, and a project opens the same.
The **Custom** tab at the end of the Beginner and Advanced ribbon holds the buttons you use most:
right-click any button, even a greyed one, and choose *Add to Custom tab*, or press **Add** there -
the tools in **More tools** and parts from the Library too (right-click a part in the Library).
Right-click one there to move or remove it.

Almost all of it is written by [Claude Code](https://claude.com/claude-code) from prompts.

## Features

### Insert

- **Shapes** - cube, cylinder, cone, sphere, pyramid, wedge, torus, hexagon, tetrahedron, landing
  on the plate at a sensible size.
- **Custom shape** - a primitive with its segments and roundness chosen before it is made.
- **Text** - lettering as an object: flat, round a circle or round a cylinder, any installed font.
- **Sketch** - lines, arcs, curves, freehand or an SVG on the plate, extruded or revolved. The
  pointer's X and Y are read off the axes, and the line, rectangle or circle being drawn - or the
  sides of a corner being dragged - carries its length. Right-click finishes the line; **Esc**
  drops what is half drawn, then leaves the sketch and puts the camera back.
- **Import** - STL, OBJ, 3MF, SVG as a solid; another project *joins* the plate. **GLB / glTF**
  from a text-to-3D service (Meshy, Tripo, Hunyuan3D, TRELLIS) comes in in millimetres, Z up - then
  **Make printable**. A **LiDAR point cloud** (`.las`) comes in as a solid tile of ground: its width,
  detail, height scale and base chosen first, and the trees, or the buildings too, left out when
  the survey has its points classified. Also in the Library under *Maps and terrain*.
- **Library** (Ctrl+L) - parts made to your numbers, previewed as you type, remade later with
  **Edit settings**: boxes and Gridfinity, organizers, hinges, clips, threads, washers, knobs,
  gears and mechanisms, stairs, windows, doors, roofs with dormers, lithophanes and lamps,
  calibration prints. The plate stays workable while the Library is open.
  - **Working model** - any mechanism as a set to print and turn by hand: base, D-shafts,
    crank or handwheel, guides that print without supports. **Turn it** plays the motion first
    and stops at a jam.
  - **A set of parts is an assembly** - laid out for printing or put down together, it goes in
    as an assembly: picked, moved and copied by its name, each part still its own object.
    Windows, doors and dormers come with their glass as a part of its own, and the glass can
    be one clear sheet across the back, as thick as the frame is deep. Doors can be arched;
    **Windows** begin with a **Type** - fixed (with its shapes), single hung, sliding or casement,
    the sashes at two depths so the meeting rail shows, divided into lights by muntins - and any
    square one can have an **architrave** (plain, with a lintel, pedimented) and false **shutters**
    (louvered, paneled, planked), each a part of its own: on the wall when it stands, and laid
    beside the window on its back when printed flat, so the facade prints up with nothing to support;
    stairs can have a porch; roofs can make their dormers separate parts, each standing in a
    hole cut to its footprint. While the panel is open the whole set is held, with Move,
    Rotate and Scale on it.
  - **Resizing the preview** on the plate - the size boxes or the handles - changes the part's
    own size settings and remakes it rather than stretching it: a roof made longer keeps its tiles.
- **Lithophane** - a photo as a plate lit from behind; flat, curved, or a lamp of 3-12 sides on
  an E26/E27 socket base.

### Edit

- **Undo, copy, paste** - paste lands where the copy came from, also between two app windows.
- **Duplicate** - beside, or in place. A whole assembly copied or duplicated comes out as an
  assembly of its own, set aside as one block; a part taken alone comes out loose.
- **Set pivot** - turn and measure about a point you click (a shaft hole, a hinge line). Resizing
  grows a part away from its pivot, so the arrow on a face that lies on the pivot is left out
  (**One way only** keeps every arrow).
- **Round edges**, **Twist / Taper / Bend**, **Simplify**, **Smooth**, **Hollow**.
- **Hollow** keeps the outside exactly as it was by default and cuts only the cavity; **Shrink**
  offsets every face inward for an exact inside too and refuses a part too thin for it; **Grid**
  rebuilds both surfaces, as before.
- **Grow / Shrink** - every face moved out or in by the same distance, not a scale: walls get
  thicker or thinner and gaps narrower or wider, corners stay sharp. Untick **Z** to keep the
  height. More than a part is wide would fold it through itself and is refused.
- **Trim** - cuts a part back round its outer edge only, along the axes you pick: the outline seen
  from above is drawn in by the amount (Z takes it off the top and bottom), and partitions and
  floors inside the edge keep their thickness. For an insert that has to fit inside other walls.
- **Repeat** - along a line, round a circle (with a rise, for spiral stairs) or in a grid. The
  circle turns about Z, or about X or Y for a ring standing up - the hour marks of a clock face.
- **Extrude down** - a flat base under a scan, a relief or a tilted part.
- **Fill up** (in **More tools**) - fills what the part would hold if liquid were poured in from above, to a level:
  the inside of a cup or a box, a recess, a sealed hollow; a pocket open to the side fills only up
  to its opening, and with *The plate is a floor* a tube or walls standing on the plate fill too.
  Solid, or as a part of its own that fits the inside exactly (a second filament, or a cavity's volume).
- **Color, filament and plate** - per object, and typed once for the whole selection (the box is
  empty while the selected parts differ); a picked assembly's plate takes its hidden and locked
  parts along. 3MF carries color and filament; the plate is the project's own - **Export** can
  write a file for each. The filament is picked from a list of 16; **...** beside it gives each a
  color and a name, kept with the project.

### Align

- **Drop to plate** - sets the selection on Z = 0. With **Each** off, an assembly goes down as
  one block and keeps its parts' places; loose parts, and every part with Each on, go down alone.
- **Drop down** (End) - moves the selection straight down until it rests on whatever is under it,
  or on the plate. It goes by the shapes, not their boxes, so crossed ridges stop where they
  meet. With **Ctrl** or **Shift** (or **Ctrl+End**) it sinks 0.2 mm into the part below, so
  **Merge** joins them as one solid instead of two touching faces.
- **Place on face** / **Best face down** - tip a part onto a face you click, or pick from every
  way up ranked for printing.
- **Align to face** - click a face on *any* object; then for X, Y and Z choose a place on that
  face (near edge, middle, far edge) and the point of the selection that goes there. Near to
  near sits it flush; near to far stands it beside. Red marks the place, blue the point. Click the
  wall of a **hole** - round, or with flat sides such as a window's opening - and it is taken
  whole: the selection goes to the hole's middle across its axis and keeps its depth.
- **Center face to face** - click a face on the selection, then one on another object: their
  middles meet on the axes you tick. Click the **side of a pin** or the **wall of a hole** and
  the round surface is taken whole, by its axis - Apply puts the pin on the hole's axis
  (turning it parallel first, if asked) and the panel reads both diameters and the gap. A hole
  with flat sides is taken whole too, so a window frame can be put on the middle of its opening.
- **Align, Distribute, Fit, Mirror** - line up on X, Y or Z, spread evenly, fit to the plate.
  **Mirror** reflects a selection of several parts as one, so they change sides (each part in its
  own place with **Each** on), along the plate's axes however a part is turned.
  **Distribute** can also lay each part on its **best face** and **drop** it to the plate, to
  arrange a print in one go.

### Tools

Tools for one job each sit in **More tools** at the end of the tab, so the tab reads at a glance:
Fill up, Convex hull, Voronoi, Cladding, Studs, Make printable, Fuse, Mold, Kit sprue and Corner tabs.

- **Subtract / Intersect / Merge** (Ctrl+- / Ctrl+=) - with **Subtract**, the cutter is the last
  one picked; a **tolerance** takes it out that much wider, so printed parts fit.
- **Split** - with a plane you drag or type; keep either half or both.
- **Mold** - a silicone mold that comes apart: split at the widest section, keyed, with pour
  hole and vents.
- **Kit sprue** - small parts bound into a model kit's frame: laid out in rows inside a frame of
  runners, each held by thin gates low at its foot, to snip off after printing. **Gates at the
  corners** holds down the corners that lift first.
- **Corner tabs** - the corners of a part that lift held down where it stands: tabs on its sharp
  corners, at any angle, each held by a thin gate low at its foot to snip off after printing - two
  off the sides of a corner or one out of its point, run out to a frame round the part or ended in
  pads. Corners are found, or picked by clicking them in the view.
- **Repair** - mend an open mesh. What it cannot close it offers to **Fuse**, each part on its own.
- **Fuse** - one closed solid from what is *inside* the parts, by their winding number rather than
  by cutting triangles: holes, overlaps and faces through each other do not stop it, where Merge
  tears. The surface is fitted back onto the parts' own, so a curve stays a curve; detail finer
  than the setting is lost. The status bar says how far the result strays from the parts.
- **Make printable** - for a model from an AI or a scan: scaled to a height, made one closed solid
  as Fuse makes it, a flat base cut and stood on the plate.
- **Rebuild** - **Keep the shape**: only the corners stay - points in the middle of flat faces
  and along straight edges go - and every flat face is filled again from its outline, so the web
  of slivers a boolean leaves is gone and nothing moves. **Merge faces** within 0.01 mm takes walls
  joined from parts as one; **Even triangles** cuts the result to about one size, for Smooth,
  Deform or a texture. **From scratch** remakes the surface on a voxel grid and mends anything.
- **Convex hull** - wrap parts in one skin (two cylinders into a slot).
- **Voronoi** - cut a part into a web of struts; watertight by construction.
- **Split with connectors** - halves that go back together one way: pins, pegs, a **screw** or
  brick studs. The screw is one threaded stud in the middle of the cut and its threaded hole in the
  other half, made from the same helix, so the halves screw home standing as they were cut; a cut
  with nothing solid in its middle gets none.
- **Connect objects** - pins or pegs through the face two resting parts share; **Manual placement**
  draws that face and snaps each connector where it fits, up to 24.
- **Hole** - plain, countersunk or counterbored, nut pocket, heat-set insert; one, a row or a bolt
  circle. With several parts selected it drills them all, lined up; *All the way through*
  goes through the whole stack.
- **Edit hole** - a hole already in the part, an imported one too: click its wall, then drag it
  along the face or type how far. Slots, keyholes, countersinks, counterbores and pockets are taken
  whole; a plain round hole takes a new diameter. **Remove hole** closes it up.
- **Keyhole** - slots to hang a part on a wall, with printed studs and a drilling template.
- **Emboss** - lettering, an SVG or a picture (PNG, JPEG) raised or cut into a face, flat or
  wrapped, or a texture over it. On the face: the circle moves it freely, the **arrows** across or
  up only, the knob turns it (15 degree steps; **Alt** turns freely, or type **Turn**), and the
  **corner squares** resize it along the surface - a texture's corners resize the *area* it covers,
  so a corner brick can meet the corner of the face. Raised work keeps off windows and doorways
  already cut in the face. **Keep as its own part** prints it in a second filament.
  - **Rubble, Coursed stone, Bark and Grain** are 3D textures: stones of every size in mortar, uneven
    courses of squared stone, fissured plates, flowing wood grain with knots. Round a barrel they
    go the whole way round as one closed ring, no seam; **Perimeter** takes the walls of a box,
    a house or any upright part with flat sides as one strip that goes round the corners.
  - **Cylindrical** wraps round the round part clicked, even one joined to others: a tower of a
    castle merged into its walls takes its stone round the tower, not round the castle.
- **Cladding** - walls built the way a mason builds them, round a house or any upright part:
  bricks in a bond with corner bricks, logs, siding, rubble or coursed stone with cornerstones.
  Texture and Cladding show each pattern flat and in 3D - for log walls, a corner of the wall. Siding,
  rubble, coursed stone and bark can have no groove at all.
- **Engrave** - brick, tile, plank, grain and more, cut or raised, laid *around* openings.
- **Surface** - point at a face to light it, click to read its middle, direction, size, area and
  triangles. **Rebuild face** lays that one face again from its outline. **Clone** adds it as a
  thin solid standing on it - its thickness set, its outline grown or shrunk (a frame round an
  opening, a gasket).
- **Fit check** - how far two parts overlap, or the gap between them.
- **Measure** - snaps to the corner or edge under the pointer nearest you, never one hidden behind
  a face; the tape follows the pointer to the next point. **Several points** joins each click to
  the last with the total read off (right click or Esc ends the run); **Legs and angles** reads
  each stretch as its right triangle on the plate; earlier measurements stay until **Clear**.
  **Shift** drags a point already down, **Ctrl** turns and pans the view over a part.

### File

- **Start page** - comes up when the app starts with nothing to open: a new project, a file to
  open, your **pinned** projects (**Pin** on the File tab; each pulls out with its pin) and the last
  three others, each with its picture. **Recent** shows the pictures too, and ends with **Clear**.
- **Project** - a summary of what the project holds, and **notes** kept in the project file.
- **Printer profile** - printer profiles, one per printer and filament: nozzle, layer, and the fits the
  tools start from - sliding clearance (lids, hinges), hole clearance (Hole), press fit (the pins of
  Split and Connect), brick fit and thread clearance. **Printer profile test** in the Library prints
  every fit at once, a few samples either side of the profile's number or up from nought.
- **Projects** are `.3mf` files: the plate as any slicer and Explorer see it, with the editable
  project and its **versions** inside (**Ctrl+Alt+S** saves one, with a small picture of the plate;
  double-click a version to restore it); restore is an undo step. A `.3dfc` from before 4.3 is
  imported, without its versions.
- **Project file** (`.3dfp`) - kept beside the `.3mf`, asked for at New or the first save: the
  project, its versions and the view, where a slicer saving over the `.3mf` cannot reach them.
  Opening a `.3mf` a slicer has saved over offers the project back. Explorer draws it as it draws
  a 3MF.
- **History** (Advanced) - every step, undo and redo kept in the `.3dfp` as you work: the plate
  after any step, and a way back to it. With one object selected, only the steps that changed it,
  and that object alone restored. Unsaved work is kept there too and offered back after a crash.
- **Export** STL (binary or ASCII), OBJ or 3MF - everything or just the selection; reports
  triangles, volume and whether it is watertight before writing. An export never replaces the
  project that is open.
  **One file per plate** writes each plate in use to a file of its own - Bambu Studio
  reads plates only from its own projects, so they reach it a file at a time.
- **Blueprint** (Ctrl+P) - front, top, side and isometric views with dimensions and a title
  block; print, PDF or PNG, plus a parts list.
- **Export session / Record** - every undo step as a file, or a screenshot after every action.

### View

- Axis views, **Orthographic** (no perspective; every part's edges drawn dark, so a plan from the
  top reads), **Wireframe**, **X-ray** (X), **Outline**, **Overhangs** (faces that will need
  support), **Filament color** (every part in its filament's color), **Grid**. The window comes back where it was, maximised if it was. A selected part of more than 200,000 triangles has no outline - tracing it
  would cost more than it is worth - so its color deepens instead.
- **Scene** - the grid, and in Advanced mode the **light**: presets, your own among them, a slider
  for each lamp, and the key light placed on a sun disc or with **Alt**+right-drag, following the
  view or staying put.
- **Units** - mm, cm, m, in or ft; every box and tool panel reads in them. Models are always
  stored and exported in millimeters.
- **Model scale** - set 1:87 and a second set of boxes reads real size beside the model's.

## AI models (MCP)

`3DFastCraft.exe --mcp` makes the app a tool for an AI model, with no window: ChatGPT (its app and
Codex), Claude, LM Studio, Cursor and any other client that speaks the
[Model Context Protocol](https://modelcontextprotocol.io/). Describe the part - a sentence is
enough, sizes if they matter - and the model builds it from shapes, booleans, textures and Library
parts, checks that it is closed and on the plate, and saves the STL or 3MF. Nineteen tools reach
every command and the whole Library. **add_shapes** puts many shapes in at once, sized and placed,
in one step to undo. **view** renders the parts in colour from any side, so a model that reads
pictures can see what it made, and keeps a copy in the projects folder for the person to open; **import_model** brings in a model from an https address
or a file - a figure from a text-to-3D service - for `printable` to finish. `--mcp-http[=port]` serves the same over HTTP for clients
that only take an address. **File > AI link** lets a model work in the scene open in the app's
window instead, so each step shows there as it is taken. How to connect each client is in [tools/mcp](tools/mcp/README.md); an
example, a castle from one sentence, is on [the website](https://3dfastcraft.com/mcp/).

`tools/qa/mcp_qa.py` drives every command and every Library part through MCP, as a model would,
and reports what comes out broken, off the plate or with no reason given.

## Web interface

> [!WARNING]
> **Not for public networks.** The web interface is for a home or office network you trust, or
> reached through your own VPN. It has no encryption and one password for everybody: never open
> its port to the internet or use it on public Wi-Fi.

Started with `--web`, the app serves itself to browsers on the network: laptops, tablets, Macs and
Linux work on its scenes, alone or together, with nothing installed. **File > Web link** shows the
address and the password. Other switches: `--web-port=`, `--web-password=` (8 characters or more),
`--web-folder=`, `--web-no-browser`. More on [the website](https://3dfastcraft.com/web-ui/).

**The first step towards Linux and macOS.** Today one Windows PC does the work and every other
computer only needs a browser. Next, the engine behind it learns to run without Windows, so the
computer in the middle can be a Linux box - and after that, the app itself on Linux and on the Mac.
Linux users: a port is on its way.

## Working with it

- **Selection** - *Sticky* (default, as 3D Builder): a click toggles one object. Off: Explorer
  rules - Ctrl+click adds, Shift+click takes a range, clicking empty space clears. A click on a
  part of an assembly picks the whole assembly; **Alt**+click picks the one part. The objects
  list can be dragged taller by its bottom edge, and scrolls to a part as it is added or picked
  in the view.
- **Handles** - **M** move, **R** rotate, **S** resize; **Snap** to 1 or 5 mm. **O** resizes one
  way only, the opposite face staying put. The resize strip reads mm or %; the box corners,
  dragged, resize in proportion. With several parts selected they move, turn and resize as one
  object; the **Each** button gives every part its own centre and axes instead. Leaving **R**
  works the turn into the part's shape where it stands, so its angles read 0 again; a generated
  part keeps its angles, so its settings can still be edited.
- **Right-click** an object, in the view or the list, for what is done to it most - duplicate,
  rename, hide, lock, color, plate and filament, assembly, its own history, export. On the empty
  plate: paste, select all, insert. A right-drag still pans.
- **The objects list's menu** (top right) shows, hides and locks everything at once, folds every
  assembly, and filters the list by plate or filament - a dot on the button and a strip over the
  list say a filter is on, and what is added goes onto the plate it shows.
- **Lock move** (side panel) - a part's body drags it only in Move mode, so a click to select
  never shifts one.
- **Stop on contact** (**C**) - a dragged part stops where its *shape* meets another, not its
  box. Parts that already overlap move freely.
- **Number boxes** - every one, in every panel - take `+=5`, `-=5`, `*=1.5`, `/=2`; the wheel and
  arrows nudge (Shift ×10, Ctrl ×0.1), and a count stays whole. **Enter** applies, **Esc** takes
  back what was typed, and a box left holding something that is not a number goes back.
- **Slow jobs say so** - opening or saving a big project, undo, redo and restoring a version put
  "Opening...", "Saving...", "Undoing..." over the window while they run, and a second click or
  key meanwhile is ignored.
- **A tool in hand has the plate to itself** - only the selection is drawn until it is put down;
  **X-ray** shows the rest. Tools that pick a face on anything (align to face, center face to
  face, surface, measure) keep everything.
- **Enter** applies the tool in hand, **Esc** puts it down, **Ctrl+Space** runs the last tool
  again. **H** / **L** hide or lock the selection. **F1** lists every key.

## Formats

| Format | |
|---|---|
| `.stl` | Binary (default) or ASCII. One triangle soup - no separate parts. |
| `.obj` | Named, separate objects, colors in a `.mtl` sidecar. |
| `.3mf` | The project: parts, names, colors, units and filaments with a thumbnail, as any slicer reads them, and the editable project with its versions in `3DFastCraft/project.json`. Any 3MF imports. |
| `.3dfp` | The project file beside the `.3mf`: project, versions, view and History. A 3MF package itself, so Explorer draws its picture. |
| `.3dfc` | The project before 4.3. Import only: its parts come in as they were, its versions do not. |
| `.glb` `.gltf` | Import only: the shape, in metres with Y up turned to millimetres with Z up. Draco- or meshopt-compressed files are refused with a way out. |
| `.las` | Import only: a LiDAR point cloud made into a solid tile of ground. `.laz` is refused - unpack it with `las2las` or CloudCompare. |

## Requirements

- Windows 10/11, 64-bit.
- **Direct3D 11** graphics (feature level 11_0) - any integrated GPU since about 2010. Without it
  the app says so and stops: a VM without a display driver, some remote desktops, or a fresh
  Windows still on the Basic Display Adapter.

No installer. To remove everything the app keeps (settings, recent files, recovery copies, the
`.3dfp` association), run `3DFastCraft.exe --uninstall`, then delete the exe. `--yes` skips the
question, for a script.

## Building

```bash
build.bat
```

A self-contained `build\3DFastCraft.exe` (~200 MB), no .NET needed. `run.bat` starts it, or runs
from source if nothing is built. If it ever fails, the full error is in
`%LOCALAPPDATA%\3DFastCraft\crash.log`. From a shell:

```bash
dotnet run --project src/FastCraft3D
```

```bash
dotnet test
```

Needs the .NET 10 SDK (`global.json` pins it). `PublishTrimmed` is deliberately off: WPF resolves XAML types by
reflection, and trimming breaks the app at runtime.

## How it works

- **Layers.** `FastCraft3D.Geometry` and the app's `Model/` and `Io/` know nothing of the
  renderer; only `Render/` touches Direct3D (HelixToolkit.SharpDX). Generators live in their own
  project and reach the app only through a small contract.
- **Booleans** go to [Manifold](https://github.com/elalish/manifold) first and fall back to a
  BSP engine (`Csg/`) when it will not load or a solid is not closed. The BSP runs in double
  precision on a 256 MB-stack thread, in parallel above 512 polygons with output identical to
  the serial path. Its results are repaired and **T-junctions stitched**, or a closed surface
  reads as broken.
- **Watertight or refused.** Anything built on a boolean checks the result and refuses rather than
  ship a broken model. Aggressive healing was tried and made things worse.
- **Split by a plane** does not use the boolean: `PlaneClip` cuts the triangles and fills the
  opening - 214k triangles in 1/25 s, where the boolean took 20 s and tore.
- **Lettering is laid out flat**; an `IPlacementSurface` says where a flat point lands - a face,
  a barrel, a ball - and only steps that stray from the surface are split.
- **Handles are 2D**, drawn on a canvas by projecting the selection's box, so they stay
  clickable at any zoom and are testable without a GPU (`IScreenProjector`).
- **Z is up** in two places that must agree: the camera and the viewport's `ModelUpDirection`.
- **The object list** does not bind `ListBoxItem.IsSelected`: fresh containers would push
  `false` back and undo selections made in code. `SelectionListSync` mirrors it by hand.
- **Mirroring flips winding** once, in `MeshTransform.Transformed`, or exports come out inside
  out.

## Known limits

- Booleans on imports above ~200k triangles can be slow; **Abort** stops one and leaves the
  model as it was.
- Patterns and wrapped lettering with counters (O, B, A) can be refused on a face already cut
  about or on a barrel - refused, never left torn. **Raised instead of cut** avoids the boolean.
- A face with a round hole cannot take a pattern; pattern before merging a boss onto it.
- A set put down assembled is an assembly, not one solid - lay it out to print it.
- Plates are the project's own: a 3MF carries none a slicer reads. **One file per plate** is the
  way to a slicer's plates.
- A kit sprue, and corner tabs, are an object of their own beside the parts: a slicer's *Arrange*
  would pull them apart.
- Corner tabs are read from the first layer: a tab that would run into the part itself is left
  off, and a corner gentler than 20 degrees cannot be picked.
- History tells objects apart from 4.8 on; steps kept before it are not tied to one object.
- A fine groove on a 3D texture means a fine mesh: a few hundred thousand triangles on a big
  wall, a minute or two to apply. A coarser pitch or groove is much quicker.
- Undo keeps about a gigabyte of history; the oldest steps go beyond that, with an offer to
  save a version.
- A model working through MCP has one scene at a time, shared by every client connected to the
  same app; with `--mcp-http`, anyone who has the address with its token can use it.
- Edit hole takes what opens on flat faces and goes straight in: not a hole in a curved face, nor one
  that comes out of two sides at a corner. Only a plain round hole changes its diameter.
- Fuse and Make printable cost detail finer than their setting, and a sharp edge rounds off a little.
- A LiDAR file is read whole; a survey of a few hundred megabytes takes a while and the memory to match.
- SharpDX 4.2 is unmaintained upstream - the renderer-agnostic core is the insurance.

## Layout

```
src/FastCraft3D.Geometry/     meshes, primitives, transforms, repair, CSG, plane split, gears,
                              threads, Engraving/, Sketches/, Drawings/, Moulding/
src/FastCraft3D.Generators/   the Library: contract, generators, their panel, motion
src/FastCraft3D/
  Model/      scene, objects, bed placement, Commands/ (undo)
  Io/         STL, OBJ, 3MF (projects too), SVG, GLB, LiDAR, pictures, recovery, settings
  Render/     the only Direct3D layer, and the on-screen handles
  View/       tool panels, dialogs, keys, object list
  ViewModels/ commands and state
  Web/        the web interface: the scene and its tool panels for a browser
  Mcp/        the MCP server, built on the web interface's session
tests/FastCraft3D.Tests/      geometry, CSG, IO, generators, tool flows, handles
tools/                        checking exports by measurement; tools/ui drives the running app;
                              mcp/ connecting AI clients, eval/ measuring a model, qa/ the QA run,
                              turntable.py a turning video of a 3MF
```

## Licence

**BSD 3-Clause with the Commons Clause** - use, change and pass it on freely, in a business too;
selling the software itself needs a commercial licence, so ask. Models you make are your own.
See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Contributing

Bug reports, models that break something, and patches are welcome - see
[CONTRIBUTING.md](CONTRIBUTING.md).
