# 3DFastCraft for an AI model (MCP)

`3DFastCraft.exe --mcp` lets a model work in 3DFastCraft through the
[Model Context Protocol](https://modelcontextprotocol.io/): insert and size parts, run any tool,
fill in its settings, click a face, check that a part is closed, see a drawing of the result and
save an STL.

With `--mcp` the app opens **no window**. The model's client starts it and talks to it over
standard input and output, and it closes when the client does. Nothing else is needed: no Python,
no packages, no port and no password, and nobody else on the network can reach it.

## For the user: setting it up

1. **Tell your MCP client about the app.** Most clients take the same block - Claude Desktop in
   `claude_desktop_config.json`, LM Studio in `mcp.json`, Cursor in `.cursor/mcp.json`:

   ```json
   {
     "mcpServers": {
       "3dfastcraft": {
         "command": "C:/Tools/3DFastCraft.exe",
         "args": ["--mcp"]
       }
     }
   }
   ```

   Claude Code: `claude mcp add 3dfastcraft -- C:/Tools/3DFastCraft.exe --mcp`

   ChatGPT's app and Codex, in `%USERPROFILE%\.codex\config.toml`:

   ```toml
   [mcp_servers.3dfastcraft]
   command = "C:\\Tools\\3DFastCraft.exe"
   args = ["--mcp"]
   ```

2. **Ask for something**: *"Make a 60 x 40 x 20 mm box with 2 mm walls and save it as box.stl."*

**Where the work goes.** Each scene saves itself as a project in the same folder as the web
interface's projects: `web` beside the exe, or `Documents\3DFastCraft web projects` where that
folder cannot be written. Open one in the app afterwards to carry on by hand. `--mcp-folder=path`
puts them somewhere else. A file the model saves with a path that is not whole goes there too.

**Which local model.** It has to call tools well: Qwen 2.5 or 3, Llama 3.1 or later, Mistral Small
and the like, 14B or larger, 30B and up for anything with several steps. One that can see images
gets much more from `picture`. No training is needed to start: the app tells the model how to
work (below) when it connects.

### Over HTTP, for ChatGPT and other clients that only take an address

Some clients cannot start a program; they take a URL. ChatGPT's connectors are one. For them:

```powershell
.\3DFastCraft.exe --mcp-http | Out-Host
```

It still opens no window. It listens on **this computer only**, port 8765 (`--mcp-http=9000` for
another), and prints its address: `http://localhost:8765/<token>/mcp`. The token is the only
thing keeping others out, so treat the address as a password. It is kept in `mcp-token.txt` in
the projects folder, so the address stays the same from one run to the next; delete the file for
a new one, or give your own with `--mcp-token=...`. Ctrl+C stops it. Every client that connects
works in the same scene, one request at a time.

ChatGPT works in the cloud, so it needs a public `https` address that leads here. A tunnel gives
one, for example [cloudflared](https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/):

```powershell
cloudflared tunnel --url http://localhost:8765
```

Then, in ChatGPT, turn on developer mode (Settings, Apps & Connectors, Advanced) and create a
connector with the tunnel's address plus the path - `https://<name>.trycloudflare.com/<token>/mcp`
- and no authentication. The files it saves land on this computer, in the projects folder.

### Watching it work: File > AI link

With `--mcp` the model works with no window, and what it made is seen only when the project is
opened afterwards. To watch it instead, open 3DFastCraft as usual and click **AI link** on the File
tab: the app lets AI models into the scene open in **its window**, and every step shows there as it
is taken - you can turn the view, look closer, and step in.

The dialog gives the address, `http://localhost:8766/<token>/mcp` (the next port up if that one is
taken), an `mcp.json` entry with it and the Claude Code command. It reaches this computer only, and
the token is the one `--mcp-http` keeps. In LM Studio and Cursor the entry takes `"url"` instead of
`"command"`:

```json
{
  "mcpServers": {
    "3dfastcraft-window": { "url": "http://localhost:8766/<token>/mcp" }
  }
}
```

Sharing is off until **Start sharing** is pressed in that dialog, each time the app starts.
The model works in that scene as it is: `open_scene` is refused, since what is open is yours to
choose. A dialog the app puts up - Repair offering Rebuild, say - waits for you to answer it in the
window. **Stop sharing** in the same dialog, or closing the app, ends it.

## For the model: how to work

The app sends this to the model when it connects; it is here to be read and improved.

- Units are **millimetres**, **Z is up**, the plate lies at Z = 0 with its middle at X = 0, Y = 0.
- **A new scene is open from the start.** `open_scene(name)` opens a saved project instead;
  `list_projects` shows them. `save_project(name)` names the scene; it saves itself anyway.
- **Every change says what it did**: `created`, `changed` and `deleted`, by id, or
  `nothing_changed`. A cut or a boolean makes a new object, with a new id. Ids are short, as
  `oa3f9`; the whole ones work too.
- **Look as you go**: `get_scene` for each object's size and box, `picture` when the shape matters,
  `check(id)` after a boolean or a cut to see that the part is still closed (watertight) and how
  much plastic it takes, and `distance(a, b)` for the true gap or overlap of two parts.
- **What a part has on it**: `faces(id)` lists its flat faces, round ones and holes, each with where
  it is, its size and the point and normal to click it by, so no coordinate is worked out by hand.
- **Simple changes are one command**, on the selection: `select([...])`, then
  `run("duplicate")`, `run("mirror", "X")`, `run("boolean", "Union")`, `run("undo")`...
  `run`'s description lists every command.
- **Exact size, place and the rest**, by id and without selecting:
  `set_object(id, size=[w, d, h], position=[x, y, z], rotation=[x, y, z], name=..., colour="#RRGGBB")`.
  Position is where the middle of its box goes. `run("settle")` rests the selection on the plate.
- **`select([ids])` selects exactly those**, in that order: the last is a subtraction's cutter.
- **A tool with settings goes in one call**: `use_tool("hollow", {"Wall": "2"}, ids=[id])` selects,
  opens the panel, sets it, applies it and checks what came out. `faces=[{"id": id, "face": "top"}]`
  for one that wants a face clicked. When it is refused nothing has changed, and it says why.
- **Steps that belong together go in one `batch`**: a list of `{"tool": ..., "args": {...}}`. If one
  fails, those before it are taken back. `"$1"` stands for what step 1 made, `"$1.2"` for the second
  of several. In a shared window, what the person did meanwhile is never undone: then the steps stay,
  and the answer says so.
- **Step by step**, a tool opens a panel: `run("split")`, read `get_tool`, `set_field` each setting
  by its label or id, then `run("apply")` - or `run("cancel")`. One tool is open at a time.
  `set_field` answers with that setting and whatever else in the panel it altered, so `get_tool`
  need not be read again.
  Some panels (Hollow, Round, Text, the Library...) carry their own buttons, listed among the
  fields as kind `button`: press one with `set_field(its label, "")`.
- **A tool that wants a face** gets one from `click(id, face="top")`: top, bottom, front, back,
  left or right. Front faces -Y, as Library windows and doors do. It is the face standing out
  furthest that way: the top of a ring is the ring, not the hole, and the front of a house is its
  wall, not the back of the door's opening. Any other face:
  `click(id, point=[x, y, z], normal=[x, y, z])`. `add=true` adds a face, as Ctrl+click does.
- **Anything the Library makes** - boxes, gears, hinges, threads, clips, windows, roofs... - is not
  built from cubes: `library("box")` finds the part, `part_settings(id)` says what it takes, and
  `make(id, {"Width": "100", "Lid": "Sliding"}, "box.stl")` makes it, checks it and saves it in one
  call. Choices by name; what is left out keeps its value.
- **When something is refused**, the call fails and lists what is allowed, or the reason is in
  `notices` or `status`. Change what it says is wrong, or undo - do not repeat the same call. Work still running after two minutes answers with
  `running`: look again with `get_scene`.
- **`save_file(path)`** writes .stl, .3mf or .obj.

### A worked example

```
run("insert", "Cube")                          -> selected: [cube]
set_object(cube, size=[60, 40, 20], position=[0, 0, 10])
run("split"); click(cube, face="top")          -> the cut lies along the top
get_tool()                                     -> fields: At, Keep, ...
set_field("At", "12"); run("apply")            -> two parts, cut 12 mm up
check(part)                                    -> watertight, volume
picture()                                      -> look at it
save_file("box.stl")
```

A whole session written out: [`tools/examples/house_mcp.py`](../examples/house_mcp.py) starts the app
with `--mcp` and builds a house to your numbers - Library roof, door and windows, brick walls -
with these tools alone (`pip install mcp`). The test `McpTests` builds the same house.

## How well a model does: tools/eval

[`tools/eval/cases.json`](../eval/cases.json) holds requests in plain words - *"a pen pot 70 x 50 x
90 mm with 2 mm walls, save it as pen-pot.stl"* - each with what the result has to be: its size,
parts, volume, the file. [`run_eval.py`](../eval/run_eval.py) puts them to a model on any server with
the OpenAI chat interface (LM Studio, Ollama, llama.cpp, vLLM) and has the app check each result:

```
python tools/eval/run_eval.py --reference                 # the cases' own answers: all should pass
python tools/eval/run_eval.py --model qwen3-14b           # LM Studio at its usual address
python tools/eval/run_eval.py --model qwen3:14b --base-url http://localhost:11434/v1
```

Every run is written out with its whole conversation: what passes is an example to train on, what
fails says what to teach - or which tool to make simpler. Try a model on it before training one.

## What it is, and what it is not yet

- **Two dozen tools**, not one per command: every tool described costs the model context on every
  turn, and choosing a command by name from a list works better than choosing among a hundred tools.
- **It works as the web interface does.** Underneath, each request is one of the web interface's
  messages, so the model can do what a person in a browser can and is refused what they would be.
- **No window to watch it in.** Open the project in the app afterwards, or ask for `picture`.
- **`picture` is the Blueprint**: front, top, right and isometric with dimensions, not a shaded view.
- **A tool that asks for a file** - a picture to emboss, a model to import - cannot be given one.
