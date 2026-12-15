"""
A house to your numbers, built in 3DFastCraft from a script: an example of driving the app.

    python house.py --width 60 --depth 40 --height 30
    python house.py --width 80 --depth 50 --height 35 --roof 25 --windows 2 --cladding Siding --save house.stl

It starts 3DFastCraft with its web interface if it is not running already, and builds in the
scene of the app's window, so the house goes up before your eyes, a step at a time, each one
there to undo. Brick walls, and from the Library a tiled hip roof, a panelled door and sash
windows, set into openings cut in the walls; a chimney; all of it one assembly.

It speaks to the app as a browser does - the JSON over a WebSocket that the web interface uses -
so anything a person can do in a browser, a script can. Needs: pip install httpx websockets
"""

from __future__ import annotations

import argparse
import asyncio
import json
import math
import os
import secrets
import subprocess
import sys
import time
from pathlib import Path

import httpx
import websockets

HERE = Path(__file__).resolve().parent
# Where build.bat leaves the app, beside this repository's tools.
BUILT = HERE.parent.parent / "build" / "3DFastCraft.exe"


class App:
    """One scene in the app, as one browser in it."""

    def __init__(self, url: str, password: str) -> None:
        self.url, self.password = url.rstrip("/"), password
        self.http = httpx.AsyncClient(base_url=self.url, timeout=300)
        self.state: dict = {}
        self.notices: list[str] = []
        self.sent = 0
        self.changed = asyncio.Event()

    async def sign_in(self) -> bool:
        try:
            return (await self.http.post("/api/login", content=self.password.encode())).status_code == 200
        except httpx.TransportError:
            return False

    async def open(self, which: str) -> None:
        if which == "window":
            scenes = (await self.http.get("/api/scenes")).json()
            scene = next(s["id"] for s in scenes if s["window"])
        else:
            scene = (await self.http.post("/api/session", params={"project": which} if which else None)).json()["id"]
        self.scene = scene
        cookie = "; ".join(f"{k}={v}" for k, v in self.http.cookies.items())
        self.socket = await websockets.connect(self.url.replace("http", "ws", 1) + f"/api/live/{scene}",
                                               additional_headers={"Cookie": cookie}, max_size=1 << 26)
        asyncio.create_task(self.read())
        while not self.state:
            await self.wait(5)

    async def read(self) -> None:
        async for raw in self.socket:
            m = json.loads(raw)
            if m["t"] == "state":
                self.state = m
                self.changed.set()
            elif m["t"] == "notice":
                self.notices.append(m["text"])

    async def wait(self, seconds: float) -> bool:
        self.changed.clear()
        try:
            await asyncio.wait_for(self.changed.wait(), seconds)
            return True
        except asyncio.TimeoutError:
            return False

    async def ask(self, command: str, **more) -> None:
        """Sends a request and waits for the scene to settle: a boolean answers more than once."""
        self.sent += 1
        number = self.sent
        await self.socket.send(json.dumps({"c": command, "n": number, **more}))
        while not (not await self.wait(0.4) and self.state["done"] >= number and not self.state.get("busy")):
            pass
        if self.notices:
            print("  the app says:", " / ".join(self.notices))
            self.notices.clear()

    async def run(self, command: str, argument: str | None = None) -> None:
        await self.ask("run", cmd=command, **({"arg": argument} if argument else {}))

    def find(self, id: str) -> dict:
        return next(o for o in self.state["objects"] if o["id"] == id)

    async def box(self, id: str) -> tuple[list[float], list[float]]:
        """Where the object reaches in the world: the box the app sends with each object."""
        b = self.find(id)["box"]
        return b[:3], b[3:]

    async def insert(self, shape: str, low: list[float], high: list[float], name: str) -> str:
        """A shape filling exactly the box from low to high, named; its id."""
        await self.run("insert", shape)
        id = self.state["picks"][0]
        await self.ask("set", id=id, name=name, size=[high[i] - low[i] for i in range(3)])
        now, _ = await self.box(id)
        p = self.find(id)["p"]
        await self.ask("set", id=id, position=[p[i] + low[i] - now[i] for i in range(3)])
        return id

    async def from_library(self, part: str, settings: dict[str, str]) -> list[str]:
        """A part of the Library's, made to these settings by their labels on its panel; the ids of
        what it put on the plate. Labels rather than the panel's own ids: those follow where a box
        stands, and move when a setting above it shows or hides another."""
        await self.run("library", part)
        # The panel opens once the part's first preview is made, which can take a moment.
        for _ in range(30):
            if self.state.get("tool"):
                break
            await self.wait(0.5)
        if not self.state.get("tool"):
            raise RuntimeError(f"The Library's {part} did not open.")
        for label, value in [*settings.items(), ("Insert", "")]:
            field = next((f for f in self.state["tool"]["fields"] if f["label"] == label and f["kind"] != "note"), None)
            if field is None:
                raise RuntimeError(f"The {part} panel has no {label!r}.")
            await self.ask("field", id=field["id"], value=value)
        return list(self.state["picks"])

    async def group_box(self, ids: list[str]) -> tuple[list[float], list[float]]:
        boxes = [await self.box(id) for id in ids]
        return [min(b[0][i] for b in boxes) for i in range(3)], [max(b[1][i] for b in boxes) for i in range(3)]

    async def shift(self, ids: list[str], by: list[float]) -> None:
        """Moves them together, as one step."""
        items = []
        for id in ids:
            o = self.find(id)
            items.append({"id": id, "p": [o["p"][i] + by[i] for i in range(3)], "r": o["r"], "s": o["s"]})
        await self.ask("move", label="Move", items=items)

    async def turn(self, ids: list[str], degrees: float) -> None:
        """Turns them together about the upright through the middle of their box."""
        lo, hi = await self.group_box(ids)
        cx, cy = (lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2
        c, s = math.cos(math.radians(degrees)), math.sin(math.radians(degrees))
        items = []
        for id in ids:
            o = self.find(id)
            x, y = o["p"][0] - cx, o["p"][1] - cy
            items.append({"id": id, "p": [cx + x * c - y * s, cy + x * s + y * c, o["p"][2]],
                          "r": [o["r"][0], o["r"][1], o["r"][2] + degrees], "s": o["s"]})
        await self.ask("move", label="Rotate", items=items)

    async def select(self, ids: list[str]) -> None:
        """Exactly these, in this order: the last is the cutter of a subtraction."""
        await self.ask("select", ids=ids)

    async def union(self, ids: list[str]) -> str:
        await self.select(ids)
        await self.run("boolean", "Union")
        return self.state["picks"][0]

    async def subtract(self, target: str, cutter: str) -> str:
        await self.select([target, cutter])
        await self.run("subtract")
        await self.run("apply")
        return self.state["picks"][0]


def start_app(exe: Path, password: str, port: int) -> None:
    if not exe.exists():
        sys.exit(f"3DFastCraft is not at {exe}. Give its path with --exe.")
    # Said, so that the scene can be joined from a browser too, and the script run again on it.
    print(f"Starting {exe.name} with its web interface, password {password}")
    # --no-start-page: the start page and the first run's question would hold up every request.
    subprocess.Popen([str(exe), "--web", f"--web-port={port}", f"--web-password={password}", "--web-no-browser", "--no-start-page"],
                     creationflags=getattr(subprocess, "DETACHED_PROCESS", 0))


async def build(args: argparse.Namespace) -> None:
    app = App(args.url, args.password)
    if not await app.sign_in():
        try:
            await app.http.get("/api/scenes")
            running = True
        except httpx.TransportError:
            running = False
        # Started again, a second app could not listen where the first does, and would only wait.
        if running:
            sys.exit("The app did not take the password. Is it running with --web, and is the password the one File > Web link shows? "
                     "Give it with --password or FASTCRAFT_PASSWORD.")
        start_app(Path(args.exe), args.password, int(args.url.rsplit(":", 1)[1]))
        for _ in range(120):
            if await app.sign_in():
                break
            time.sleep(1)
        else:
            sys.exit("The app did not answer within two minutes.")
        # A moment for the window to finish coming up.
        time.sleep(2)

    await app.open(args.scene)
    w, d, h = args.width, args.depth, args.height
    roof = args.roof if args.roof else h * 0.6
    print(f"Building a house {w:g} x {d:g} mm, walls {h:g} mm high, roof {roof:.1f} mm, in the {args.scene or 'new'} scene.")

    # The walls: a block, with the openings for the door and the windows cut into it below.
    walls = await app.insert("Cube", [-w / 2, -d / 2, 0], [w / 2, d / 2, h], "Walls")

    # The roof from the Library: hipped, tiled, hollow underneath, the ridge along the house.
    # Its Across is the way its slopes fall, along X as it is made, so it is made across the
    # depth and turned a quarter round.
    pitch = min(75.0, max(5.0, math.degrees(math.atan2(roof, d / 2))))
    top = await app.from_library("building.roof", {"Shape": "1", "Across": f"{d:g}", "Along": f"{w:g}", "Pitch": f"{pitch:.1f}",
                                                   "Eaves overhang": f"{args.eaves:g}"})
    await app.turn(top, 90)
    lo, hi = await app.group_box(top)
    await app.shift(top, [-(lo[0] + hi[0]) / 2, -(lo[1] + hi[1]) / 2, h - lo[2]])
    roof_lo, roof_hi = await app.group_box(top)

    cw = min(w, d) * 0.1
    chimney = await app.insert("Cube", [w * 0.2, -cw / 2, h + (roof_hi[2] - h) * 0.3], [w * 0.2 + cw, cw / 2, roof_hi[2] + cw * 0.6], "Chimney")

    # A door and windows from the Library, each set into an opening cut as deep as its frame, its
    # face towards minus Y as the Library makes them: the front. The back's are turned round.
    depth = 1.6
    door_w, door_h = min(w * 0.18, h * 0.45), h * 0.62
    # As many windows either side of the door, each in the middle of its share of the wall, their
    # tops level with the door's. The back wall, with no door, has twice as many spread along it.
    n = args.windows
    span = w / 2 - door_w / 2
    win_w = min(h * 0.32, span / max(n, 1) * 0.55)
    win_h = min(win_w * 1.2, door_h * 0.6)
    sill = door_h - win_h
    front = [side * (door_w / 2 + span * (j + 0.5) / n) for side in (-1, 1) for j in range(n)] if n else []
    back = [-w / 2 + w * (j + 0.5) / (2 * n) for j in range(2 * n)]

    openings, fittings = [], []

    async def fit(ids: list[str], x: float, top_z: float, back: bool) -> None:
        """Into the wall: the frame's back as deep in as its depth, its top at top_z, centred on x."""
        if back:
            await app.turn(ids, 180)
        lo, hi = await app.group_box(ids)
        y = d / 2 - depth - lo[1] if back else -d / 2 + depth - hi[1]
        await app.shift(ids, [x - (lo[0] + hi[0]) / 2, y, top_z - hi[2]])
        fittings.extend(ids)

    door = await app.from_library("building.door", {"Width": f"{door_w:.2f}", "Height": f"{door_h:.2f}", "Depth": f"{depth:g}"})
    await fit(door, 0, door_h, back=False)
    openings.append(await app.insert("Cube", [-door_w / 2, -d / 2 - 1, -1], [door_w / 2, -d / 2 + depth, door_h], "Door opening"))

    for x, on_back in [(x, False) for x in front] + [(x, True) for x in back]:
        window = await app.from_library("building.window", {"Width": f"{win_w:.2f}", "Height": f"{win_h:.2f}", "Depth": f"{depth:g}"})
        await fit(window, x, door_h, on_back)
        y0, y1 = (d / 2 - depth, d / 2 + 1) if on_back else (-d / 2 - 1, -d / 2 + depth)
        openings.append(await app.insert("Cube", [x - win_w / 2, y0, sill], [x + win_w / 2, y1, door_h], "Window opening"))

    cutter = await app.union(openings) if len(openings) > 1 else openings[0]
    walls = await app.subtract(walls, cutter)

    # Brick on the walls, with Cladding: a click on the front, and Ctrl+click on each wall after it
    # round the house, so the courses carry round the corners. Clicked high up, clear of the openings.
    if args.cladding != "none":
        await app.select([walls])
        await app.run("cladding")
        await app.ask("field", id="texture", value=args.cladding)
        up = h * 0.88
        for i, (point, normal) in enumerate([([w * 0.3, -d / 2, up], [0, -1, 0]), ([w / 2, 0, up], [1, 0, 0]),
                                              ([-w * 0.3, d / 2, up], [0, 1, 0]), ([-w / 2, 0, up], [-1, 0, 0])]):
            await app.ask("face", id=walls, point=point, normal=normal, add=i > 0)
        await app.run("apply")
        walls = app.state["picks"][0]

    # One assembly, so the house moves as one; each part keeps its own filament - the glass clear.
    parts = [walls, *top, chimney, *fittings]
    await app.select(parts)
    await app.run("assemble")
    lo, hi = await app.group_box(parts)
    print(f"Done: {len(parts)} parts, {hi[0] - lo[0]:.1f} x {hi[1] - lo[1]:.1f} x {hi[2] - lo[2]:.1f} mm in all.")
    if args.save:
        target = Path(args.save).resolve()
        answer = await app.http.get(f"/api/export/{app.scene}/scene{target.suffix.lower() or '.stl'}")
        target.write_bytes(answer.content)
        print(f"Saved {target}.")


def main() -> None:
    p = argparse.ArgumentParser(description="Build a house in 3DFastCraft to the numbers given, in millimetres.")
    p.add_argument("--width", type=float, default=60, help="along X, mm (60)")
    p.add_argument("--depth", type=float, default=40, help="along Y, mm (40)")
    p.add_argument("--height", type=float, default=30, help="of the walls, mm (30)")
    p.add_argument("--roof", type=float, default=0, help="height of the roof, mm (0.6 of the walls)")
    p.add_argument("--eaves", type=float, default=3, help="how far the roof stands out past the walls, mm (3)")
    p.add_argument("--windows", type=int, default=1, help="windows either side of the door; the back has twice as many (1)")
    p.add_argument("--cladding", default="Brick", choices=["Brick", "Rubble", "CoursedStone", "Siding", "Logs", "none"],
                   help="what the walls are clad in (Brick)")
    p.add_argument("--save", help="also write the house to this .stl, .3mf or .obj")
    p.add_argument("--scene", default="window", help='"window" for the app\'s window (default), "" for a new web project, or a project\'s name')
    p.add_argument("--url", default=os.environ.get("FASTCRAFT_URL", "http://127.0.0.1:8420"))
    p.add_argument("--password", default=os.environ.get("FASTCRAFT_PASSWORD"),
                   help="the web interface's; made up when this script starts the app itself")
    p.add_argument("--exe", default=os.environ.get("FASTCRAFT_EXE", str(BUILT)), help="3DFastCraft.exe, to start it if it is not running")
    args = p.parse_args()
    if min(args.width, args.depth, args.height) <= 0 or args.windows < 0:
        p.error("Sizes are above nought, and windows not below it.")
    if args.password is None:
        args.password = secrets.token_urlsafe(12)
    asyncio.run(build(args))


if __name__ == "__main__":
    main()
