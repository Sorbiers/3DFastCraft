"""
A house to your numbers, built in 3DFastCraft through its MCP tools: what house.py does over the
web interface, done with the tools a model is given. Read it as a model's session written out.

    python house_mcp.py --width 60 --depth 40 --height 30 --save house.stl
    python house_mcp.py --width 80 --depth 50 --height 35 --roof 25 --windows 2 --cladding Siding --save house.3mf

It starts 3DFastCraft.exe --mcp, which opens no window, and talks to it as an MCP client would.
The house is kept as a project among the web projects, to be opened in the app afterwards.
Needs: pip install mcp
"""

from __future__ import annotations

import argparse
import asyncio
import json
import math
import os
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

HERE = Path(__file__).resolve().parent
# Where build.bat leaves the app, beside this repository's tools.
BUILT = HERE.parent.parent / "build" / "3DFastCraft.exe"


class Tools:
    """The app's MCP tools, called by name, their answers read as JSON."""

    def __init__(self, session: ClientSession) -> None:
        self.session = session

    async def __call__(self, tool: str, **arguments) -> dict | list:
        answer = await self.session.call_tool(tool, arguments)
        text = answer.content[0].text if answer.content else "{}"
        if getattr(answer, "is_error", None) or getattr(answer, "isError", None):
            raise RuntimeError(f"{tool}: {text}")
        result = json.loads(text)
        if isinstance(result, dict):
            for said in result.get("notices", []):
                print("  the app says:", said)
        return result

    async def objects(self) -> list[dict]:
        return (await self("get_scene"))["objects"]

    async def box(self, ids: list[str]) -> tuple[list[float], list[float]]:
        chosen = [o for o in await self.objects() if o["id"] in ids]
        return [min(o["min"][i] for o in chosen) for i in range(3)], [max(o["max"][i] for o in chosen) for i in range(3)]

    async def insert(self, shape: str, low: list[float], high: list[float], name: str) -> str:
        """A shape filling exactly the box from low to high, named; its id."""
        id = (await self("run", command="insert", argument=shape))["selected"][0]
        await self("set_object", id=id, name=name, size=[high[i] - low[i] for i in range(3)],
                   position=[(low[i] + high[i]) / 2 for i in range(3)])
        return id

    async def from_library(self, part: str, settings: dict[str, str]) -> list[str]:
        """A Library part to these settings, by their labels on its panel; the ids of what it put on the plate."""
        await self("run", command="library", argument=part)
        # The panel opens once the part's first preview is made, which can take a moment.
        for _ in range(100):
            if (await self("get_tool")).get("title"):
                break
            await asyncio.sleep(0.1)
        for label, value in [*settings.items(), ("Insert", "")]:
            await self("set_field", field=label, value=value)
        return [o["id"] for o in await self.objects() if o["selected"]]

    async def shift(self, ids: list[str], by: list[float]) -> None:
        for o in await self.objects():
            if o["id"] in ids:
                await self("set_object", id=o["id"], position=[(o["min"][i] + o["max"][i]) / 2 + by[i] for i in range(3)])

    async def turn(self, ids: list[str], degrees: float) -> None:
        """A quarter or half turn together about the upright through the middle of their box."""
        lo, hi = await self.box(ids)
        cx, cy = (lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2
        c, s = round(math.cos(math.radians(degrees))), round(math.sin(math.radians(degrees)))
        for o in await self.objects():
            if o["id"] in ids:
                x, y, z = [(o["min"][i] + o["max"][i]) / 2 for i in range(3)]
                x, y = x - cx, y - cy
                r = o["rotation"]
                await self("set_object", id=o["id"], rotation=[r[0], r[1], r[2] + degrees],
                           position=[cx + x * c - y * s, cy + x * s + y * c, z])


async def build(args: argparse.Namespace) -> None:
    exe = Path(args.exe)
    if not exe.exists():
        raise SystemExit(f"3DFastCraft is not at {exe}. Give its path with --exe.")
    server = StdioServerParameters(command=str(exe), args=["--mcp"])
    async with stdio_client(server) as (read, write), ClientSession(read, write) as session:
        await session.initialize()
        app = Tools(session)

        w, d, h = args.width, args.depth, args.height
        roof = args.roof if args.roof else h * 0.6
        print(f"Building a house {w:g} x {d:g} mm, walls {h:g} mm high, roof {roof:.1f} mm.")

        walls = await app.insert("Cube", [-w / 2, -d / 2, 0], [w / 2, d / 2, h], "Walls")

        # Hipped and tiled; its slopes fall along X as it is made, so it is made across the depth and turned.
        pitch = min(75.0, max(5.0, math.degrees(math.atan2(roof, d / 2))))
        top = await app.from_library("building.roof", {"Shape": "1", "Across": f"{d:g}", "Along": f"{w:g}",
                                                       "Pitch": f"{pitch:.1f}", "Eaves overhang": f"{args.eaves:g}"})
        await app.turn(top, 90)
        lo, hi = await app.box(top)
        await app.shift(top, [-(lo[0] + hi[0]) / 2, -(lo[1] + hi[1]) / 2, h - lo[2]])
        _, roof_top = await app.box(top)

        cw = min(w, d) * 0.1
        chimney = await app.insert("Cube", [w * 0.2, -cw / 2, h + (roof_top[2] - h) * 0.3],
                                   [w * 0.2 + cw, cw / 2, roof_top[2] + cw * 0.6], "Chimney")

        # A door and windows, each set into an opening as deep as its frame, facing -Y as the
        # Library makes them; the back's are turned round. Window tops level with the door's.
        depth = 1.6
        door_w, door_h = min(w * 0.18, h * 0.45), h * 0.62
        n = args.windows
        span = w / 2 - door_w / 2
        win_w = min(h * 0.32, span / max(n, 1) * 0.55)
        win_h = min(win_w * 1.2, door_h * 0.6)
        sill = door_h - win_h
        front = [side * (door_w / 2 + span * (j + 0.5) / n) for side in (-1, 1) for j in range(n)] if n else []
        back = [-w / 2 + w * (j + 0.5) / (2 * n) for j in range(2 * n)]

        openings, fittings = [], []

        async def fit(ids: list[str], x: float, on_back: bool) -> None:
            if on_back:
                await app.turn(ids, 180)
            lo, hi = await app.box(ids)
            y = d / 2 - depth - lo[1] if on_back else -d / 2 + depth - hi[1]
            await app.shift(ids, [x - (lo[0] + hi[0]) / 2, y, door_h - hi[2]])
            fittings.extend(ids)

        door = await app.from_library("building.door", {"Width": f"{door_w:.2f}", "Height": f"{door_h:.2f}", "Depth": f"{depth:g}"})
        await fit(door, 0, False)
        openings.append(await app.insert("Cube", [-door_w / 2, -d / 2 - 1, -1], [door_w / 2, -d / 2 + depth, door_h], "Door opening"))

        for x, on_back in [(x, False) for x in front] + [(x, True) for x in back]:
            window = await app.from_library("building.window", {"Width": f"{win_w:.2f}", "Height": f"{win_h:.2f}", "Depth": f"{depth:g}"})
            await fit(window, x, on_back)
            y0, y1 = (d / 2 - depth, d / 2 + 1) if on_back else (-d / 2 - 1, -d / 2 + depth)
            openings.append(await app.insert("Cube", [x - win_w / 2, y0, sill], [x + win_w / 2, y1, door_h], "Window opening"))

        if len(openings) > 1:
            await app("select", ids=openings)
            cutter = (await app("run", command="boolean", argument="Union"))["selected"][0]
        else:
            cutter = openings[0]
        await app("select", ids=[walls, cutter])
        await app("run", command="subtract")
        walls = (await app("run", command="apply"))["selected"][0]

        # Brick round all four walls: the front, then each wall after it added as Ctrl+click adds
        # it, so the courses carry round the corners. Faces by name - the one standing out furthest
        # that way, the wall itself rather than the back of the door's opening.
        if args.cladding != "none":
            await app("select", ids=[walls])
            await app("run", command="cladding")
            await app("set_field", field="texture", value=args.cladding)
            for i, side in enumerate(["front", "right", "back", "left"]):
                await app("click", id=walls, face=side, add=i > 0)
            walls = (await app("run", command="apply"))["selected"][0]
            closed = await app("check", id=walls)
            print(f"  walls: {closed['verdict']}")

        parts = [walls, *top, chimney, *fittings]
        await app("select", ids=parts)
        await app("run", command="assemble")
        lo, hi = await app.box(parts)
        print(f"Done: {len(parts)} parts, {hi[0] - lo[0]:.1f} x {hi[1] - lo[1]:.1f} x {hi[2] - lo[2]:.1f} mm in all.")
        project = (await app("save_project", name=args.name))["project"]
        print(f"Kept as the project {project}.")
        if args.save:
            written = await app("save_file", path=str(Path(args.save).resolve()))
            print(f"Saved {written['written']}.")


def main() -> None:
    p = argparse.ArgumentParser(description="Build a house in 3DFastCraft through its MCP tools, to the numbers given in millimetres.")
    p.add_argument("--width", type=float, default=60, help="along X, mm (60)")
    p.add_argument("--depth", type=float, default=40, help="along Y, mm (40)")
    p.add_argument("--height", type=float, default=30, help="of the walls, mm (30)")
    p.add_argument("--roof", type=float, default=0, help="height of the roof, mm (0.6 of the walls)")
    p.add_argument("--eaves", type=float, default=3, help="how far the roof stands out past the walls, mm (3)")
    p.add_argument("--windows", type=int, default=1, help="windows either side of the door; the back has twice as many (1)")
    p.add_argument("--cladding", default="Brick", choices=["Brick", "Rubble", "CoursedStone", "Siding", "Logs", "none"],
                   help="what the walls are clad in (Brick)")
    p.add_argument("--name", default="House", help="the project it is kept as (House)")
    p.add_argument("--save", help="also write the house to this .stl, .3mf or .obj")
    p.add_argument("--exe", default=os.environ.get("FASTCRAFT_EXE", str(BUILT)), help="3DFastCraft.exe")
    args = p.parse_args()
    if min(args.width, args.depth, args.height) <= 0 or args.windows < 0:
        p.error("Sizes are above nought, and windows not below it.")
    asyncio.run(build(args))


if __name__ == "__main__":
    main()
