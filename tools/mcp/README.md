# 3DFastCraft for an AI model (MCP) - a sketch

`fastcraft_mcp.py` lets a model work in 3DFastCraft through the
[Model Context Protocol](https://modelcontextprotocol.io/): insert and size parts, run any tool,
fill in its settings, click a face, see a drawing of the result and save an STL.

It speaks to the app's **web interface**, the same way a browser does, so the app itself needs
nothing new. The model gets what a person in a browser gets, and is refused what they would be.

> [!WARNING]
> **Not for public networks.** The web interface has no encryption and one password for everybody.
> Run the app and this server on the same computer, or on a network you trust.

## For the user: setting it up

1. **Python 3.10 or later**, and the three packages it needs:

   ```
   pip install mcp websockets httpx
   ```

2. **Start 3DFastCraft with the web interface**, with a password of your own so it stays the same
   between starts (8 characters or more):

   ```
   3DFastCraft.exe --web --web-password=choose-a-password --web-no-browser
   ```

3. **Tell your MCP client about it.** Most clients take the same block - Claude Desktop in
   `claude_desktop_config.json`, LM Studio in `mcp.json`, Cursor in `.cursor/mcp.json`:

   ```json
   {
     "mcpServers": {
       "3dfastcraft": {
         "command": "python",
         "args": ["F:/3DFastCraft/tools/mcp/fastcraft_mcp.py"],
         "env": {
           "FASTCRAFT_URL": "http://127.0.0.1:8420",
           "FASTCRAFT_PASSWORD": "choose-a-password"
         }
       }
     }
   }
   ```

   Claude Code: `claude mcp add 3dfastcraft -e FASTCRAFT_URL=http://127.0.0.1:8420 -e FASTCRAFT_PASSWORD=choose-a-password -- python F:/3DFastCraft/tools/mcp/fastcraft_mcp.py`

4. **Ask for something**: *"Make a 60 x 40 x 20 mm box with 2 mm walls and save it as box.stl."*

To **watch** the model work, let it join the scene in the app's window - ask it to
`open_scene("window")` - or open the scene in a browser: File > Web link in the app lists them.

**Which local model.** It has to call tools well: Qwen 2.5 or 3, Llama 3.1 or later, Mistral Small
and the like, 14B or larger, 30B and up for anything with several steps. One that can see images
gets much more from `picture`. No training is needed to start: the server tells the model how to
work (below) when it connects.

| Setting | Default |
|---|---|
| `FASTCRAFT_URL` | `http://127.0.0.1:8420`; another computer's address works too, on a network you trust |
| `FASTCRAFT_PASSWORD` | the one given with `--web-password`, or shown in File > Web link |

## For the model: how to work

The server sends this to the model when it connects; it is here to be read and improved.

- Units are **millimetres**, **Z is up**, the plate lies at Z = 0 with its middle at X = 0, Y = 0.
- **`open_scene` first**: `""` for a new scene, `"window"` for the app's window, or a project's name.
- **Look before and after**: `get_scene` after every change - each object's id, size and box -
  and `picture` when the shape matters.
- **Simple changes are one command**, on the selection: `select([...])`, then
  `run("duplicate")`, `run("mirror", "X")`, `run("boolean", "Union")`, `run("undo")`...
  `run`'s description lists every command.
- **Exact size, place and the rest**, by id and without selecting:
  `set_object(id, size=[w, d, h], position=[x, y, z], rotation=[x, y, z], name=..., colour="#RRGGBB")`.
  Position is where the middle of its box goes. `run("settle")` rests the selection on the plate.
- **`select([ids])` selects exactly those**, in that order: the last is a subtraction's cutter.
- **Tools with settings** open a panel: `run("split")`, read `get_tool`, `set_field` each setting
  by its label or id, then `run("apply")` - or `run("cancel")`. One tool is open at a time.
  Some panels (Hollow, Round, Text, the Library...) carry their own buttons, listed among the
  fields as kind `button`: press one with `set_field(its label, "")`.
- **A tool that wants a face** gets one from `click(id, point, normal)`: a point on the surface and
  the way the face looks. The top of a part is (its middle X, middle Y, max Z) with normal (0, 0, 1).
- **The Library**: `library("gear")` finds parts, `run("library", id)` inserts one with its panel.
- **When something is refused**, the reason is in `notices` or `status`. Change what it says is
  wrong, or undo - do not repeat the same call.
- **`save_file(path)`** writes .stl, .3mf or .obj.

### A worked example

```
open_scene("")
run("insert", "Cube")                         -> selected: [cube]
set_object(cube, size=[60, 40, 20], position=[0, 0, 10])
run("split"); get_tool()                       -> fields: Across, At, Keep, ...
set_field("At", "12"); run("apply")            -> two parts, cut 12 mm up
picture()                                      -> look at it
save_file("C:/Users/me/box.stl")
```

## What it is, and what it is not yet

- **Twelve tools**, not one per command: every tool described costs the model context on every
  turn, and choosing a command by name from a list works better than choosing among a hundred tools.
- **Faces are given as coordinates.** A model is poor at that; naming them - "the top face of the
  Cube" - is the next thing worth adding.
- **No watertightness or volume** in `get_scene` yet; the app knows them, the web interface does
  not send them.
- **`picture` is the Blueprint**: front, top, right and isometric with dimensions, not a shaded view.
- If MCP is ever replaced, only this file changes: underneath it is the web interface's own protocol.
