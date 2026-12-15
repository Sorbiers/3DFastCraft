"""
3DFastCraft as a tool for an AI model, over MCP. A sketch.

It speaks to the app's web interface - the same JSON over a WebSocket a browser uses - so
the app needs nothing new: start it with --web, give this the address and the password, and
the model works on a scene as a person in a browser would. It sees what the browser sees,
and is refused what a browser would be.

    FASTCRAFT_URL=http://127.0.0.1:8420  FASTCRAFT_PASSWORD=...  python fastcraft_mcp.py

A dozen tools rather than one for each command: every tool described to a model costs it
context on every turn, and a model does better choosing a command by name from a list it is
given than picking among a hundred tools. See README.md beside this.
"""

from __future__ import annotations

import asyncio
import json
import logging
import os
import struct
from pathlib import Path
from typing import Any

import httpx
import websockets

try:  # mcp 2.x
    from mcp.server import MCPServer as Server
    from mcp.server.mcpserver import Image
except ImportError:  # mcp 1.x called it FastMCP
    from mcp.server.fastmcp import FastMCP as Server, Image

URL = os.environ.get("FASTCRAFT_URL", "http://127.0.0.1:8420").rstrip("/")
PASSWORD = os.environ.get("FASTCRAFT_PASSWORD", "")

INSTRUCTIONS = """\
You are working in 3DFastCraft, a 3D modelling app for 3D printing, through its web interface.

Units are millimetres, Z is up, the plate lies at Z = 0 with its middle at X = 0, Y = 0.
Every object has an id; get_scene gives each one's size and its box (min, max) in the world.

How to work:
- open_scene first: "" for a new scene of your own, "window" for the scene in the app's window,
  or the name of a saved project.
- Look before and after: get_scene after every change, picture when the shape matters.
- Simple changes are one command: run("insert", "Cube"), run("duplicate"), run("delete"),
  run("mirror", "X"), run("boolean", "Union"), run("undo"). Commands work on the selection,
  so select(...) first.
- Size and place exactly with place(id, position=..., size=..., rotation=...). Position is the
  object's middle. Resting it on the plate: run("settle") with it selected.
- Tools with settings (split, subtract, hollow, emboss, text, round, the Library...) open a
  panel: run the command, read get_tool, set_field each setting, then run("apply"), or
  run("cancel") to put it down. One tool is open at a time. Some panels (Hollow, Round, Text, the
  Library...) carry their own buttons, listed among the fields as kind "button": press one with
  set_field(its label, "").
- A tool that asks for a face (Split along a face, Emboss, Keyhole, Studs, Place on face,
  Measure, Set pivot) is given one with click(id, point, normal): a point on the surface and
  the way the face looks, e.g. the top of a part is its (middle X, middle Y, max Z) with
  normal (0, 0, 1). Read get_tool's summary for what it wants next.
- Parts from the Library: library("gear") to find one, run("library", its id), then its panel.
- When something is refused, the reason is in the result's notices or status. Do not repeat
  the same call; change what it says is wrong, or undo.
- save_file writes STL, 3MF or OBJ where you are told to.
"""

COMMANDS = """\
Commands for run(command, argument). Most work on the selection.
Insert: insert (Cube, Cylinder, Cone, Sphere, Pyramid, Wedge, Torus, Hexagon, Tetrahedron),
  custom, text, sketch, hole, library (a part's id from library()).
Edit: copy, cut, paste, duplicate (argument InPlace keeps it where it is), delete, undo, redo,
  colour (#RRGGBB), group, ungroup, selectall, deselect, invert, plate (number), filament (number).
Shape: simplify, smooth, round, twist, taper, bend, grow, trim, hollow, fillup, repeat, hull,
  repair, rebuild, mould, voronoi, sprue, cornertabs, extrude, editpart.
Combine: boolean (Union or Intersect, two or more selected), subtract (opens a panel), split,
  splitconnect, connect, fitcheck.
Surface: emboss, texture, cladding, studs, keyhole, surface.
Align: settle (drop to plate), dropdown, lay (place on face), bestface, alignto, alignface,
  centreface, fitbed, distribute, align (X:Minimum, Y:Centre, Z:Maximum, X:Distribute...),
  mirror (X, Y or Z), toaxes, pivot, pivotcentre.
Look: measure, hideselection, showonly, showall, lockselection, unlockall.
With a panel open: apply, cancel.
"""

# The commands the app takes; anything else it ignores without a word, which a model would take for success.
KNOWN = {
    "insert", "custom", "text", "sketch", "hole", "library", "copy", "cut", "paste", "duplicate", "delete", "undo", "redo",
    "colour", "group", "ungroup", "selectall", "deselect", "invert", "plate", "filament", "simplify", "smooth", "round",
    "twist", "taper", "bend", "grow", "trim", "hollow", "fillup", "repeat", "hull", "repair", "rebuild", "mould", "voronoi",
    "sprue", "cornertabs", "extrude", "editpart", "boolean", "subtract", "split", "splitconnect", "connect", "fitcheck",
    "emboss", "texture", "cladding", "studs", "keyhole", "surface", "settle", "dropdown", "lay", "bestface", "alignto",
    "alignface", "centreface", "fitbed", "distribute", "align", "mirror", "toaxes", "pivot", "pivotcentre", "measure",
    "hideselection", "showonly", "showall", "hideall", "lockselection", "unlockall", "lockall", "swaphidden", "swaplocked",
    "assemble", "leaveassembly", "reassemble", "updateassembly", "apply", "cancel",
}

# Each request would be logged to the client's stderr otherwise.
logging.getLogger("httpx").setLevel(logging.WARNING)

server = Server("3dfastcraft", instructions=INSTRUCTIONS)


class Link:
    """One scene, as one browser in it."""

    def __init__(self) -> None:
        self.http: httpx.AsyncClient | None = None
        self.socket: Any = None
        self.reading: asyncio.Task | None = None
        self.scene: str | None = None
        self.me: str | None = None
        self.state: dict | None = None
        self.library: list[dict] = []
        self.notices: list[str] = []
        self.sent = 0
        self.changed = asyncio.Event()
        self.bounds: dict[str, tuple[list[float], list[float]]] = {}  # mesh name -> its own box

    async def sign_in(self) -> None:
        if self.http is not None:
            return
        self.http = httpx.AsyncClient(base_url=URL, timeout=120)
        answer = await self.http.post("/api/login", content=PASSWORD.encode())
        if answer.status_code != 200:
            self.http = None
            raise RuntimeError(f"The app refused the password: {answer.text or answer.status_code}. "
                               "Is it running with --web, and is FASTCRAFT_PASSWORD the one File > Web link shows?")

    async def scenes(self) -> list[dict]:
        await self.sign_in()
        return (await self.http.get("/api/scenes")).json()

    async def open(self, which: str) -> None:
        await self.sign_in()
        if which == "window":
            scene = next((s["id"] for s in await self.scenes() if s["window"]), None)
            if scene is None:
                raise RuntimeError("The app's window has no scene to share.")
        elif which in [s["id"] for s in await self.scenes()]:
            scene = which
        else:
            answer = await self.http.post("/api/session", params={"project": which} if which else None)
            if answer.status_code != 200:
                raise RuntimeError(answer.text or f"No scene: {answer.status_code}")
            scene = answer.json()["id"]

        await self.close()
        cookie = "; ".join(f"{name}={value}" for name, value in self.http.cookies.items())
        live = URL.replace("http", "ws", 1) + f"/api/live/{scene}"
        self.socket = await websockets.connect(live, additional_headers={"Cookie": cookie}, max_size=1 << 26)
        self.scene, self.state, self.sent = scene, None, 0
        self.reading = asyncio.create_task(self.read())
        while self.state is None:
            await self.wait(5)

    async def close(self) -> None:
        if self.reading:
            self.reading.cancel()
        if self.socket:
            await self.socket.close()
        self.socket = self.reading = None

    async def read(self) -> None:
        async for raw in self.socket:
            message = json.loads(raw)
            kind = message.get("t")
            if kind == "hello":
                self.me = message["me"]
                self.library = message.get("library", [])
            elif kind == "state":
                self.state = message
                self.changed.set()
            elif kind == "notice":
                self.notices.append(message["text"])
            elif kind == "versions":
                self.state = {**(self.state or {}), "versions": message}

    async def wait(self, seconds: float) -> bool:
        self.changed.clear()
        try:
            await asyncio.wait_for(self.changed.wait(), seconds)
            return True
        except asyncio.TimeoutError:
            return False

    async def ask(self, command: str, **more: Any) -> None:
        """Sends a request and waits until it has been dealt with and the scene has settled: a
        command that opens a panel, or a boolean that runs for a while, answers more than once."""
        if self.socket is None:
            raise RuntimeError("No scene is open: call open_scene first.")
        self.sent += 1
        number = self.sent
        await self.socket.send(json.dumps({"c": command, "n": number, **more}))
        for _ in range(600):  # five minutes at most, for a long boolean
            if not await self.wait(0.5) and self.state and self.state["done"] >= number and not self.state.get("busy"):
                return

    async def box(self, o: dict) -> tuple[list[float], list[float]]:
        """The object's box in the world: its own mesh's corners through its matrix."""
        mesh = o["mesh"]
        if mesh not in self.bounds:
            data = (await self.http.get(f"/api/mesh/{self.scene}/{mesh}")).content
            corners = struct.unpack_from("<i", data)[0]
            points = struct.unpack_from(f"<{corners * 3}f", data, 8)
            self.bounds[mesh] = ([min(points[i::3]) for i in range(3)], [max(points[i::3]) for i in range(3)])
        low, high = self.bounds[mesh]
        m = o["m"]  # sixteen numbers, translation in 12-14; a point is x*m0 + y*m4 + z*m8 + m12
        seen = [[x * m[0] + y * m[4] + z * m[8] + m[12], x * m[1] + y * m[5] + z * m[9] + m[13], x * m[2] + y * m[6] + z * m[10] + m[14]]
                for x in (low[0], high[0]) for y in (low[1], high[1]) for z in (low[2], high[2])]
        return [round(min(p[i] for p in seen), 3) for i in range(3)], [round(max(p[i] for p in seen), 3) for i in range(3)]

    def said(self) -> dict:
        """What the app has said since it was last asked: what the status bar and its notices would show."""
        out = {"status": self.state.get("status"), "notices": self.notices[:]}
        if self.state.get("held"):
            out["held"] = self.state["held"]
        self.notices.clear()
        return out


link = Link()


async def summary() -> dict:
    s = link.state
    tool = s.get("tool")
    return {
        **link.said(),
        "objects": len(s["objects"]),
        "selected": s["picks"],
        "tool": None if tool is None else {"title": tool["title"], "summary": tool["summary"], "ready": tool["ready"]},
        "undo": s.get("undo"),
    }


@server.tool()
async def list_scenes() -> list[dict]:
    """The scenes open in the app now: the window's first, then the web projects, with who is in each."""
    return await link.scenes()


@server.tool()
async def open_scene(which: str = "") -> dict:
    """Joins a scene. "" starts a new one of its own, "window" is the scene in the app's window
    (a person may be working on it), anything else is a saved project's name or a scene's id."""
    await link.open(which)
    return await summary()


@server.tool()
async def get_scene() -> dict:
    """Every object with its id, name, size and box in millimetres, where it is and how it is
    turned, its color, and whether it is selected, hidden or locked. Also what can be undone."""
    s = link.state
    objects = []
    for o in s["objects"]:
        low, high = await link.box(o)
        objects.append({
            "id": o["id"], "name": o["name"],
            "size": [round(high[i] - low[i], 3) for i in range(3)], "min": low, "max": high,
            "position": [round(v, 3) for v in o["p"]], "rotation": [round(v, 3) for v in o["r"]],
            "colour": o["colour"], "triangles": o["tris"], "selected": o["id"] in s["picks"],
            **{k: True for k in ("hidden", "locked") if o[k]},
            **({"assembly": o["assembly"]} if o.get("assembly") else {}),
        })
    # The summary's count of objects gives way to the objects themselves.
    return {**await summary(), "objects": objects, "plate": s["plate"], "redo": s.get("redo")}


@server.tool(description=COMMANDS)
async def run(command: str, argument: str = "") -> dict:
    if command not in KNOWN:
        return {"error": f"There is no command {command!r}. The tool's description lists them."}
    await link.ask("run", cmd=command, **({"arg": argument} if argument else {}))
    return await summary()


@server.tool()
async def select(ids: list[str]) -> dict:
    """Selects exactly these objects, by id; an empty list selects nothing."""
    await link.ask("pick", id=None)
    for one in ids:
        await link.ask("pick", id=one, add=True)
    return await summary()


@server.tool()
async def place(id: str, position: list[float] | None = None, rotation: list[float] | None = None,
                size: list[float] | None = None) -> dict:
    """Moves, turns or resizes one object exactly, as one step to undo. position is its middle
    [x, y, z] in mm, rotation [x, y, z] in degrees, size [width, depth, height] in mm. Leave out
    what is not to change."""
    o = next((o for o in link.state["objects"] if o["id"] == id), None)
    if o is None:
        return {"error": f"No object {id}."}
    scale = o["s"]
    if size is not None:
        low, high = await link.box(o)
        now = [high[i] - low[i] for i in range(3)]
        scale = [scale[i] * size[i] / now[i] if now[i] > 1e-6 else scale[i] for i in range(3)]
    label = "Resize" if size is not None else "Rotate" if rotation is not None else "Move"
    await link.ask("move", label=label, items=[{"id": id, "p": position or o["p"], "r": rotation or o["r"], "s": scale}])
    return await summary()


@server.tool()
async def get_tool() -> dict:
    """The panel of the tool that is open: what it says it wants, and each setting with its id,
    label, kind, value, unit and the choices it takes. Null when no tool is open."""
    tool = link.state.get("tool")
    if tool is None:
        return {"tool": None, **link.said()}
    fields = [{k: v for k, v in f.items() if v not in (None, False, 0, "") or k in ("value", "enabled")}
              for f in tool["fields"] if f["kind"] != "hidden"]
    return {"title": tool["title"], "summary": tool["summary"], "apply": tool["apply"], "ready": tool["ready"],
            "picks": tool.get("picks"), "fields": fields, **link.said()}


@server.tool()
async def set_field(field: str, value: str) -> dict:
    """Sets one setting of the open tool, by its id or its label. A tick takes "true" or "false",
    a choice the id of one of its choices, a button "" to press it."""
    tool = link.state.get("tool")
    if tool is None:
        return {"error": "No tool is open."}
    found = next((f for f in tool["fields"] if f["id"] == field), None) \
        or next((f for f in tool["fields"] if f["label"].lower() == field.lower() and f["kind"] != "note"), None)
    if found is None:
        return {"error": f"The tool has no setting {field!r}. Read get_tool."}
    await link.ask("field", id=found["id"], value=value)
    return await get_tool()


@server.tool()
async def click(id: str, point: list[float], normal: list[float]) -> dict:
    """Clicks a face, for a tool that asks for one: a point on the object's surface in mm and the
    way that face looks, as a unit vector."""
    await link.ask("face", id=id, point=point, normal=normal)
    return await get_tool()


@server.tool()
async def library(search: str = "") -> list[dict]:
    """Parts the Library makes to your numbers - gears, boxes, hinges, threads... - by id, title
    and what each is. Insert one with run("library", id), then set it in its panel."""
    words = search.lower().split()
    return [p for p in link.library if all(w in (p["title"] + " " + p["category"] + " " + p["about"]).lower() for w in words)]


@server.tool()
async def picture(selected_only: bool = False) -> Image:
    """A drawing of the parts: front, top and right views and an isometric, with the overall
    dimensions. The selection when asked, otherwise everything shown."""
    # Drawn for nobody in particular, nothing is selected, so everything shown is drawn.
    answer = await link.http.get(f"/api/blueprint/{link.scene}", params={
        "client": link.me if selected_only else "", "dpi": 72, "landscape": 1, "dims": 1, "hidden": 1, "iso": 1, "fill": 1})
    if answer.status_code != 200:
        raise RuntimeError("There is nothing on the plate to draw.")
    return Image(data=answer.content, format="png")


@server.tool()
async def save_file(path: str, selected_only: bool = False) -> dict:
    """Writes the parts to a file on this computer: .stl, .3mf or .obj by the path's ending.
    Everything shown, or only the selection."""
    target = Path(path)
    kind = target.suffix.lower()
    if kind not in (".stl", ".3mf", ".obj"):
        return {"error": "The path has to end in .stl, .3mf or .obj."}
    answer = await link.http.get(f"/api/export/{link.scene}/scene{kind}", params={"selected": link.me} if selected_only else None)
    if answer.status_code != 200:
        return {"error": "There is nothing to save."}
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(answer.content)
    return {"written": str(target), "bytes": len(answer.content)}


if __name__ == "__main__":
    server.run()
