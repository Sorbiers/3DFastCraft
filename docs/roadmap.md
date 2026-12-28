# Roadmap

What comes next, in order. Within a phase the order matters too: what later items build on comes
first. Tick an item when it is tested and committed.

The work goes on the branch `dev-roadmap`, from `main` at 4.15.1.

Drawn from two reviews of 4.15.1, the app's and the MCP service's. Their bug claims were checked
against the code by reading it; none has been reproduced by running it yet.

## 1. Now: fix what is wrong

None of it is urgent, so there is no release for the fixes alone: they go out with the first of the
new features in phase 2.

### Bugs, each with a test

- [x] **Fit check** measures between bounding boxes. Round parts 2.6 mm apart are said to touch, "a
      clearance fit". It wants the true distance between the two surfaces.
- [x] **Export dialog: volume** is measured before scaling. A 10 mm cube made 20 mm says 1 cm3, not 8.
- [x] **Export dialog: below the plate** is not mentioned. MCP's `check` already says it.
- [x] **Export per plate** can write over the open project, when that is named like "house - plate 1".
      The single-file export already refuses to.
- [x] **MCP `boolean`** does nothing, silently, for a name it does not know - and for `union` in lower case.
- [x] **Repeat** makes copies in exactly the same place when the step is nought. The dialog says so but allows it.
- [x] `tools/qa/mcp_qa.py` calls `alignto`, which is not a command any more.

### MCP: answers to be trusted, and shorter

- [x] **Look at competitors**: what other CAD programs' MCP servers offer and how their calls are
      shaped. First, because it may change the items below and in phase 2.
- [x] Refuse a bad argument and list what is allowed, for every command that takes one.
- [x] Say what was created, changed or deleted, and when nothing was.
- [x] `set_field` answers with that field and the status, not the whole panel each time.
- [x] Short ids for objects.
- [x] True distance between two parts, the same code as Fit check.

## 2. Then: easier to use, quicker to drive

- [x] **Finding tools**: `Ctrl+K`, searching in everyday words - "make a hole", "round corners".
- [x] **The Library in Beginner mode.** It was left out because Beginner is "the tools 3D Builder had",
      but it is the easiest way for a newcomer to make something useful. The mode's own description
      changes with it. Classic stays as it is.
- [x] **MCP speed**
  - [x] One call that opens a tool, sets its fields, applies it and checks the result, as `make`
        does for Library parts.
  - [x] A batch call that goes back to where it started if a step fails. In a shared window it must
        never undo what the person did meanwhile.
  - [x] List an object's faces and holes, so nobody works out coordinates by hand.
- [x] **Print check panel**: closed, on the plate, fits the printer, overhangs - all in one place. The
      checks are there already.
- [x] **Profile** (was Cross-section view): Split's plane to look inside with, the cut marked in a color,
      and a flat picture of it.
- [x] **Open in slicer**: export and open the result in the slicer installed here, in one step.
- [x] **User feedback**: an easy way to report a problem or ask for something, from inside the app.
      Before the videos of phase 5 bring new people in.
- [x] **Enclosure cutouts**: USB-C, jacks and vents as settings of the enclosure, so it stays editable.

## 3. Then: how it looks and feels

The guide is last because its pictures show everything above it.

- [x] **Dark theme**: light, dark, or as Windows has its apps
- [x] **Nested assemblies**: an assembly can stand in another
- [ ] **Every tool's panel revised**: friendlier, with a preview wherever there is none
- [ ] **The tools guide on the site** revised, the pages Codex added first
- [ ] **To think about: what a tool asks for, where it is seen.** "Click a face to put the plane on it" stands
      small and grey in the bottom right corner, far from the button just pressed and from the part to be
      clicked, so the button seems to do nothing. It could be said over the view, where failures are said
      already, or in the panel under the button, and by the pointer. Only what waits for the person: the
      rest of what the line says is well where it is.

## 4. Then: the Library, part by part

All 44 parts. First, a picture of the app's own window through MCP, for the screenshots.

For each part:

- [ ] a test model, made through MCP
- [ ] bugs looked for, and fixed
- [ ] its panel revised
- [ ] what it is for: a few real uses
- [ ] a guide, step by step with screenshots

Tested and written up by 24 December 2026; the panels are left for phase 3. Nothing has been printed yet.

Start with one category, to settle what a guide looks like before making 44 of them.

| Category | Parts | Done |
|---|---|---|
| Mechanisms | 9 | tested, guide written |
| Calibration | 9 | tested, guide written |
| Boxes | 7 | tested, guide written |
| Buildings | 5 | tested, guide written |
| Fasteners | 4 | tested, guide written |
| Organizers | 3 | tested, guide written |
| Clips | 2 | tested, guide written |
| Hinges | 2 | tested, guide written |
| Lithophanes | 2 | tested, guide written |
| Maps and terrain | 1 | tested, guide written |

## 5. Then: show it

- [ ] Demo videos
- [ ] Promo shorts
- [ ] **A launch post**, once the Store has the app, so that it installs without a warning. One thing made,
      not a list of features: an old toy asked of ChatGPT, printed, and hammering in the hand, with the short
      video, the files as a gift, and the app named last. For the 3D printing groups on Reddit and Facebook,
      each by its own rules on showing one's own work. The example is
      [Sculta](https://github.com/wrong-nebula/sculta), which one post with one plain sentence made known in
      December 2026.
- [ ] **Sign the app**, so that Windows no longer warns about an unknown publisher when it is first run.
      Microsoft's own service, Artifact Signing, takes individuals in the USA and Canada only. An OV
      certificate costs 150 to 300 dollars a year. Neither ends the warning at once: it goes as
      downloads add up, and stays gone for later versions signed by the same name.
      [Microsoft's table](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options).
- [ ] **Microsoft Store**, after 5.0.0, and for free. It is for trust and to be found: Microsoft signs what
      it gives out. Looked up on 25 December 2026 in
      [Microsoft's FAQ](https://learn.microsoft.com/en-us/windows/apps/publish/faq/get-started-with-the-microsoft-store)
      and [its policies](https://learn.microsoft.com/en-us/windows/apps/publish/store-policies).
  - [ ] **The account.** Registering is free. An individual's is for what is not one's business, and cannot
        be turned into a company's later. A free app needs no tax form and no payout details.
  - [ ] **An MSIX package.** Microsoft signs, hosts and updates it, so it needs no certificate, and copies
        from the Store should give no warning. An .exe or .msi would have to be signed and hosted by us.
  - [ ] **What the package changes for a portable app**: where settings, keys and recovery copies are kept,
        how an AI client starts `--mcp`, `--web` and the firewall, `--uninstall`, the file types.
  - [ ] **What the policies ask**: a privacy policy, which the site has; saying in the listing that AI chat
        makes its answers live, and a way to report a bad one, for which there is Feedback.
  - [ ] **The listing**: pictures and a description.
  - [ ] **Two editions to release**: the Store's beside the one on GitHub, from one build, with the same features.
- **Covering the costs** by sponsors, asked for on the site. No ads, no subscription, and nothing locked
  that is free today.
- **A paid edition in the Store**, the same app and the free one kept: only if there are a few thousand
  users one day.

The test models and guides of phase 4 are the material for the videos.

## 6. Then: look at Simply 3D

- [x] Go through its features and list the ones worth having here, for a decision on each. Done on
      24 December 2026 with [Simply3D](https://github.com/p3tr0s/Simply3D) 0.4.3, from its README and
      releases. It is GPL-3.0: its ideas may be used, its code may not.

For 5.0.0:

- [x] **Printer presets**: pick the printer, and the plate gets its size and height
- [x] **More threads**: inch sizes (UNC), trapezoidal, left-hand, and a 45 degree profile that prints
      without supports

To be decided:

- **Box selection**: drag a box round the parts to select them

Nice to have:

- [x] **Split to fit the printer**: a part too big for the plate cut into pieces that fit, joined by pins,
      each piece on a plate of its own. Several plates shown side by side would be a step of
      its own: there is one plate in the view now, and a part's plate is only a number
- [ ] **Print check: thin walls**, and places that start in mid-air
- [ ] **Sketch on a face**, then add to the part or cut into it

Not now: **paint on the model** with a brush or a fill, for printing in several filaments. Booleans,
repair and saving would all have to carry the paint, not only the view.

Left for later: live holes, support fins, gyroid, PLY files, springs, an update check. Not wanted:
sculpting, sums in number boxes.

## Future

Not decided, and not to be started without deciding.

- **A platform-neutral core.** [plan-web-ui.md](plan-web-ui.md) has the steps: the view model off WPF,
  then the backend on its own.
- **Linux and Mac**, which need that first.
- **Rust.** The question to answer before anything else is what it would give that .NET does not.
- **Scripts from a model.** Blender's MCP server lets a model run any Python in it, which reaches what
  no list of tools does. The question is safety: such code can do anything the person can, so it would
  need a language of our own or a sandbox, and the person's yes.
- **Checks that stay in the project.** "This wall is at least 2 mm", "the lid clears the box by 0.2":
  written down once, saved with the project, and measured again after every change, with a mark on the
  one that no longer holds. A person and a model working through MCP would trust the same list. From
  [3DCraft](https://github.com/johancoppens/3dcraft), which has them; the measuring is here already.
  Sculta goes a step further: a change that breaks such a rule is taken back, and the model is told by how
  much it missed. For steps sent together over MCP that would fit what is here, since they go back
  already when one fails.
- **A shorter MCP description.** Sculta gives a model 4 tools in under 4 kB; here there are 24, and all of it
  is read again with every step. A box with a lid and a word on it, in three requests, read 115,000 tokens.
  First measure where they go, then join or shorten what costs most, and see that small local models still
  find their way.
- **Opening STEP files**, the first thing to look at after 5.0.1: a motor, a bracket or a board as its maker
  gives it, to build a box round. Opening only. Saved from here a cylinder would go out as flat strips, since
  the parts are triangles, and a CAD program could do little with it.
  - First a test, before anything is built: ten real files, a motor, a fan, a Raspberry Pi among them. Does
    Open CASCADE read them well, how long does it take, and how big is it cut down to what this needs?
  - Then as an extra beside the app and not inside it, or inside if it is small. One ready-made package is 70 MB,
    but [Materializr](https://github.com/materializr-cad/materializr), a whole CAD program on the same library,
    installs from 19 MB. Its license, the LGPL, wants the library to be replaceable, which one packed exe is not. Offered for download the first time a STEP file is opened; in the Store it may have to come with
    the package.
  - Each part comes in as an object of its own at its true size, as fine as is asked for. To be seen: whether
    Edit hole finds the holes in it.
  - Until then a slicer does it: Bambu Studio, OrcaSlicer and PrusaSlicer open STEP and save STL.
- [ ] **To try: [Materializr](https://github.com/materializr-cad/materializr)**, free CAD for makers, begun in May 2026
  and downloaded some 23,000 times by December. Not to follow it into sketches and constraints, which are
  what people come here to avoid. An hour with it on the same small jobs, a box with a lid, a hook, a hole
  moved in a downloaded STL, to see:
  - what it makes easier than this app does, and what is easier here;
  - how it opens and saves STEP, and how long that takes;
  - how it greets somebody new: the choice of a layout with a preview, and the tour;
  - what brought people to it: tablets, the app stores, its Discord, saying plainly what it is not.

  To look at and not to copy from: its code is GPL, which does not go with the license here.
- **Notes pinned to the model.** "2 mm thicker here" left on a face; asked to, a model working through
  MCP goes through them, changes what they ask and answers on each. Also from 3DCraft. A note in a file
  can come from anybody, so it may ask for a change to the model and for nothing else.
- **Editing with Profile open.** Parts the plane does not touch could be moved and changed while the
  rest is cut open; those it cuts or hides stay locked. Profile would have to be a view that stays on,
  as Overhangs is, and no longer a tool, and close when Split opens.
- **Walk view.** Stand inside the model at its own scale - at 1:87 the eyes are about 20 mm above the
  floor - and look round with the mouse, walk with WASD, Esc to go back. For houses, rooms, scenery and
  terrain, and for the videos. Only a camera: no collisions, gravity or stairs at first. Its keys must
  not clash with the shortcuts.
- **Shapes out of a point cloud.** Find a simple algorithm that turns points into clean outlines and flat
  faces - a house as walls and a roof, rather than a grid of heights with ragged edges - and build it in.
  For LiDAR surveys first, scans of objects after. To look at: planes found by RANSAC or region growing,
  and building footprints traced and squared up. It has to be small, offline and free to ship.
- **VR headset (WebXR)**, in the browser version, after Walk view if at all. Headsets allow it only on a
  secure (https) page, which a link from one's own PC is not, and it needs a very high frame rate and a
  headset to test with.
