# Web interface and a backend for any system

The aim: one backend that runs on Windows, Linux and macOS, and clients that only draw. The web
interface is the first of them. This page says what there is, what it showed, and the order the rest
would go in if it is worth going on.

For now it is a remote terminal for the app: on the local network, or over a VPN into it. It is not for
the open internet.

## What there is (branch `web-ui`)

The current app, started with a switch, serves a web interface to any number of browsers on the
network. Without the switch nothing listens and nothing is different.

```
3DFastCraft.exe --web
```

| Switch | What it does |
|---|---|
| `--web` | Serves the web interface and opens it in this computer's browser |
| `--web-port=8420` | Another port |
| `--web-password=...` | A password of your own, 8 characters or more. Without it one is made up at each start. File > Web link shows it (`--web-key` is the same, from before) |
| `--web-no-browser` | Does not open a browser |
| `--web-folder=...` | The folder the browser sees and keeps projects in, with the folders in it; `web` beside the app without it, or `Documents\3DFastCraft web projects` where that cannot be written in |

- **A password is asked for** once on each computer, on a page of its own, and is never part of a link. Five
  wrong ones and an address has to wait.
- **The scenes that are open are listed** above the projects, with who is in them, the app's window among them.
- **Each scene is a session** with a view model, an undo history and a thread of its own. Opening the
  address without a scene in it lists the projects.
- **Projects are kept on the server**, as ordinary `.3mf` projects the app opens too. A scene saves itself
  five seconds after a change, when its last browser leaves and when the app closes. A project open
  already is joined, not opened twice. One changed in the app meanwhile is not written over: the browser's
  goes beside it as "House 2". An emptied plate does not replace what was saved.
- **Several people can be in one scene**, by its link. Each has their own selection, sees the others'
  in their colors, and sees their drags as they happen. One tool is open at a time.
- **The scene in the app's window is a session too**: the browser and the window show the same plate.
- **The folder is browsed**: its folders, its projects, and the STL and OBJ files in it, which start a
  project when they are opened. Nothing above it can be reached. What is deleted goes to this computer's
  recycle bin; on a drive that has none, nothing is deleted.
- **Two layouts**, Classic and Advanced, each browser's own choice.
- In the browser: every tool but Blueprint, versions, the session recorder, placing connectors by hand, the
  filament table, and adding an SVG as a part, which asks about its size.

### How it is put together

```
src/FastCraft3D/Web/
  WebServer.cs    Kestrel: the key, the pages, meshes, files, the live connection
  WebSession.cs   one scene, its clients and their selections
  WebClient.cs    one browser
  WebTool.cs      a tool's panel as data, for those written into the app's window
  WebPanel.cs     the same for every panel of its own, read off the panel itself
  WebProjects.cs  the folder
  site/sketch.js  drawing on the table: it says where the pointer is, and shows what comes back
  site/           the page: plain JavaScript modules and three.js, inside the exe
```

- **Requests and state are JSON over a WebSocket**; a mesh is fetched once, as raw numbers, under a
  name that changes when it does.
- **The whole state is sent each time.** Meshes are not in it, so it is small, and a client that missed
  a message is put right by the next.
- **A tool's panel is described, not drawn**: the server sends its fields, their kinds and values. The
  page does not know what a texture is. This is what keeps three clients from meaning three times the
  work.
- **Most panels are not described by hand.** The app's own panel is opened in a window that is never shown,
  and its boxes, ticks and words are read off it. A setting added to one is in the browser the same day.

### What it does not do

- **No encryption.** The password and the models cross the network in the clear. It is for a network that is
  trusted; over the internet it needs a proxy with HTTPS in front.
- **One password for everybody.** There are no accounts: whoever has it can open any scene and any project.
- **Undo is not kept.** A scene nobody has looked at for 15 minutes is closed; the project is opened again
  without its history.
- **Projects are everybody's**: whoever has the password sees the whole folder and can delete from it.
- A question the app would ask in a box is shown and answered No. SVG is not taken, because it asks.
- It still needs Windows: the view model is WPF's, and the app's window opens with it.

## Is it worth it? What to look at

1. Does it feel like the app: turning the view, picking, dragging, the handles?
2. A heavy model: how long it takes to arrive, and whether the view stays smooth.
3. A tool with a preview: Texture, Siding, on a wall.
4. Two computers in one scene.
5. Ubuntu's own browser, on an ordinary graphics card.

If 1 or 2 is wrong, stop here: the rest is only more of it.

## If it is: the order

Days are working days at this project's pace, and rough.

### 1. The view model off WPF (8-12 days)

The step everything waits for, and worth having by itself. No change to be seen in the app.

| Now | Instead |
|---|---|
| `FastCraft3D.Geometry` targets Windows for one file, `WindowsRepair` | Target `net10.0`; the Windows repair engine goes behind an interface the app supplies |
| `Model/`, `Io/` and `ViewModels/` are in the app's project | `FastCraft3D.Core`, `net10.0`, which the app refers to |
| Commands ask `CommandManager` whether they can run | Our own `CanExecuteChanged`, raised when the selection, the tool or the history changes |
| 24 places open a dialog from the view model | `IAsk`: choose a file, ask yes or no, fill in a form. WPF answers with the dialogs there are |
| `DispatcherTimer`, `Dispatcher` | `SynchronizationContext` and a timer behind an interface |
| Fonts through WPF (`GlyphTypeface`) | HarfBuzz or SkiaSharp, checked against today's outlines letter by letter |
| Pictures through WPF and Windows | SkiaSharp |
| `Palette`, panel pictures, `Visibility` | Plain values |

Done when the tests for `Geometry`, `Generators` and `Core` pass on Ubuntu.

### 2. The backend on its own (4-6 days)

`FastCraft3D.Server`, `net10.0`: what is in `Web/` now, without the window. Limits on memory
and time for each session, a log. Passes the tests that are there now.

### 3. Every tool described as data (10-15 days)

What `WebTool.cs` does for two tools, for all of them, with the generators' own contract as the model
(`docs/plan-generators.md`). The kinds of field it needs besides today's: a point, a face, several
faces, a plane, a font, a list, a picture. The app's own panels can move to it one at a time.

### 4. The web interface whole (15-22 days)

Beginner, Classic and Advanced; the Library; sketching; measuring; Blueprint as PDF; the keyboard.
TypeScript from here on: the page is past the size plain JavaScript is comfortable at.

### 5. Ubuntu, then macOS (5-8 days each)

The backend and the page in one window, in Electron, as `.deb` and `.dmg`. macOS needs a Mac to build and
sign on, and Apple's yearly fee.

### Later, only if asked for

- **A native Linux client.** Cheap only after step 3.
- **On the open internet**: accounts, quotas, HTTPS, a policy on what is kept and for how long.
- **The backend inside the browser** (WebAssembly), for small models with no server at all.

Steps 1 to 4 with Ubuntu come to **42-63 days**. Steps 1 and 2 alone, 12-18, leave the app better off
whatever is decided after.

## Risks

- **Two interfaces meanwhile.** Until step 4 is done every new tool is work twice. Better few new ones.
- **Lettering.** The outlines must not change by more than a rounding, or old projects come out
  different when they are edited.
- **Memory.** Sixteen scenes of a million triangles, each with its history, are tens of gigabytes. A
  public server needs real limits, not the number of scenes alone.
