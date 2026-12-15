"""QA run through 3DFastCraft's MCP tools: every command, and a sample of the Library.

    python tools/qa/mcp_qa.py                     every command, 12 Library parts
    python tools/qa/mcp_qa.py --parts all         every Library part
    python tools/qa/mcp_qa.py --only split,texture --parts 0
    python tools/qa/mcp_qa.py --exe src/FastCraft3D/bin/Debug/.../3DFastCraft.exe

It starts 3DFastCraft.exe --mcp in a folder of its own and drives it as a model would. Each
command runs on a fresh scene of two overlapping parts, with what it needs selected; a command
that opens a panel is given a face when it asks for one, then applied, then put down if it is
still open. Each Library part is made with its defaults and again with its last preset.

After each step every object is checked: closed (watertight), standing on the plate, inside it.
What it reports is what a tester would: an error the tool threw, a part that came out broken or
off the plate, a panel that stayed open after Apply, a command that took too long, and a refusal
with the reason it gave - a refusal is not a failure, but one without a reason is.

Results go to build/qa/qa-<time>.json as each step ends, and a summary is printed at the end.
Needs the mcp package: python -m pip install mcp
"""

import argparse
import asyncio
import json
import os
import random
import tempfile
import time
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
BUILT = ROOT / "build" / "3DFastCraft.exe"

# What each command needs: (argument, selection, face to click if its panel asks for one, setup).
# Selection: "" none, "A" the cube, "AB" both - the cylinder last, the cutter of a subtraction.
# Setup is a command run first, for those that act on what another left: paste after copy.
A, AB = "A", "AB"
COMMANDS: dict[str, tuple[str, str, str, str]] = {
    "insert": ("Cube", "", "", ""),
    "custom": ("", "", "", ""),
    "text": ("", "", "", ""),
    "sketch": ("", "", "", ""),
    "hole": ("", A, "top", ""),
    "copy": ("", A, "", ""),
    "cut": ("", A, "", ""),
    "paste": ("", A, "", "copy"),
    "duplicate": ("", A, "", ""),
    "delete": ("", A, "", ""),
    "undo": ("", "", "", ""),
    "redo": ("", "", "", "undo"),
    "colour": ("#CC3333", A, "", ""),
    "group": ("", AB, "", ""),
    "ungroup": ("", AB, "", "group"),
    "selectall": ("", "", "", ""),
    "deselect": ("", A, "", ""),
    "invert": ("", A, "", ""),
    "plate": ("2", A, "", ""),
    "filament": ("2", A, "", ""),
    "simplify": ("", A, "", ""),
    "smooth": ("", A, "", ""),
    "round": ("", A, "", ""),
    "twist": ("", A, "", ""),
    "taper": ("", A, "", ""),
    "bend": ("", A, "", ""),
    "grow": ("", A, "", ""),
    "trim": ("", A, "top", ""),
    "hollow": ("", A, "", ""),
    "fillup": ("", A, "", ""),
    "repeat": ("", A, "", ""),
    "hull": ("", AB, "", ""),
    "repair": ("", A, "", ""),
    "rebuild": ("", A, "", ""),
    "mould": ("", A, "", ""),
    "voronoi": ("", A, "", ""),
    "sprue": ("", A, "top", ""),
    "cornertabs": ("", A, "", ""),
    "extrude": ("", A, "top", ""),
    "editpart": ("", A, "", ""),
    "boolean": ("Union", AB, "", ""),
    "subtract": ("", AB, "", ""),
    "split": ("", A, "top", ""),
    "splitconnect": ("", A, "top", ""),
    "connect": ("", AB, "top", ""),
    "fitcheck": ("", AB, "", ""),
    "emboss": ("", A, "front", ""),
    "texture": ("", A, "front", ""),
    "cladding": ("", A, "front", ""),
    "studs": ("", A, "top", ""),
    "keyhole": ("", A, "back", ""),
    "surface": ("", A, "", ""),
    "settle": ("", A, "", ""),
    "dropdown": ("", A, "", ""),
    "lay": ("", A, "front", ""),
    "bestface": ("", A, "", ""),
    "alignto": ("", AB, "front", ""),
    "alignface": ("", A, "front", ""),
    "centreface": ("", A, "top", ""),
    "fitbed": ("", A, "", ""),
    "distribute": ("", AB, "", ""),
    "align": ("X:Minimum", AB, "", ""),
    "mirror": ("X", A, "", ""),
    "toaxes": ("", A, "", ""),
    "pivot": ("", A, "top", ""),
    "pivotcentre": ("", A, "", ""),
    "measure": ("", A, "top", ""),
    "hideselection": ("", A, "", ""),
    "showonly": ("", A, "", ""),
    "showall": ("", "", "", "hideselection"),
    "hideall": ("", "", "", ""),
    "lockselection": ("", A, "", ""),
    "unlockall": ("", "", "", "lockselection"),
    "lockall": ("", "", "", ""),
    "swaphidden": ("", A, "", "hideselection"),
    "swaplocked": ("", A, "", "lockselection"),
    "assemble": ("", AB, "", ""),
    "leaveassembly": ("", AB, "", "assemble"),
    "reassemble": ("", AB, "", "assemble"),
    "updateassembly": ("", AB, "", "assemble"),
}

SLOW_SECONDS = 30

# Library parts left out of the run, and why. A set of drawers is a cabinet and its drawers, each
# about 100 mm square: more than one 200 mm plate holds, however they are packed, which make says.
SKIP_PARTS = {"organiser.drawers": "its parts are more than one 200 mm plate holds"}

# Panels that wait for more than a face - points, a second object, a pick from a list - and so stay
# open after Apply here. Left open is what they should do; anything else they do is still checked.
WAITS = {"sketch", "surface", "pivot", "measure", "centreface", "bestface"}

# Commands whose whole point may be to leave a part off the plate: an undo of a move, lining one
# part up with another. A part in the air after these is noted, not failed.
MOVES = {"undo", "redo", "alignto", "align", "distribute", "alignface"}


class Session:
    """The MCP session, with each answer as JSON or text and whether the tool threw."""

    def __init__(self, session: ClientSession):
        self.session = session

    async def __call__(self, tool: str, **args):
        result = await self.session.call_tool(tool, args)
        # is_error in the SDK's 2.x, isError before it.
        failed = bool(getattr(result, "is_error", None) or getattr(result, "isError", False))
        texts = [c.text for c in result.content if c.type == "text"]
        text = " ".join(texts)
        try:
            body = json.loads(texts[0]) if texts and not failed else text
        except (json.JSONDecodeError, IndexError):
            body = text
        return body, failed


async def fixture(call: Session) -> tuple[str, str]:
    """A fresh scene of a 20 mm cube and a cylinder standing half into it."""
    await call("open_scene", name="")
    body, _ = await call("run", command="insert", argument="Cube")
    a = body["selected"][0]
    await call("set_object", id=a, position=[0, 0, 10])
    body, _ = await call("run", command="insert", argument="Cylinder")
    b = body["selected"][0]
    await call("set_object", id=b, size=[14, 14, 30], position=[10, 0, 15])
    return a, b


async def inspect(call: Session, placed: bool = True) -> list[str]:
    """
    Whatever is wrong with the scene as it stands: broken parts, and - when <placed> - parts off or
    under the plate. A part in the air is only wrong when it is the only one: with others it may
    rest on them, as a window's glass rests in its frame.
    """
    wrong = []
    scene, _ = await call("get_scene")
    if not isinstance(scene, dict):
        return [f"get_scene failed: {scene}"]
    for o in scene["objects"]:
        if o.get("hidden"):
            continue
        check, failed = await call("check", id=o["id"])
        if failed or not isinstance(check, dict):
            wrong.append(f"check {o['name']} failed: {check}")
            continue
        if not check["watertight"]:
            wrong.append(f"{o['name']} is not closed: {check['verdict']}")
        elif "; but" in check["verdict"] and placed:
            why = check["verdict"].split("; but ", 1)[1]
            if "in the air" in why and len(scene["objects"]) > 1:
                continue
            # A cutter left to be subtracted runs past the part on purpose, so the cut is clean.
            if o["name"].startswith("Cutter"):
                continue
            wrong.append(f"{o['name']}: {why}")
    return wrong


def said(body) -> str:
    """What an answer says for itself: its notices, else its status."""
    if not isinstance(body, dict):
        return str(body)
    notices = body.get("notices") or ([body["notice"]] if body.get("notice") else [])
    return "; ".join(notices) or body.get("status") or ""


async def one_command(call: Session, name: str) -> dict:
    argument, selection, face, setup = COMMANDS[name]
    a, b = await fixture(call)
    ids = {"": [], A: [a], AB: [a, b]}[selection]
    await call("select", ids=ids)
    if setup:
        await call("run", command=setup)
        if setup in ("group", "assemble"):
            scene, _ = await call("get_scene")
            await call("select", ids=[o["id"] for o in scene["objects"]])

    trail, notes = [], []
    started = time.monotonic()
    body, failed = await call("run", command=name, argument=argument)
    trail.append(("run", failed, said(body)))

    if not failed and isinstance(body, dict) and body.get("tool"):
        tool, _ = await call("get_tool")
        if isinstance(tool, dict) and tool.get("picks") == "face" and face:
            body, failed = await call("click", id=a, face=face)
            trail.append(("click " + face, failed, said(body)))
        tool, _ = await call("get_tool")
        if isinstance(tool, dict) and tool.get("tool", True) is not None and tool.get("title"):
            body, failed = await call("run", command="apply")
            trail.append(("apply", failed, said(body)))
            tool, _ = await call("get_tool")
            if isinstance(tool, dict) and tool.get("title"):
                if name not in WAITS:
                    notes.append(f"panel stayed open after Apply: {tool.get('summary') or said(tool)}")
                await call("run", command="cancel")
    seconds = time.monotonic() - started

    wrong = [f"{step} threw: {text}" for step, threw, text in trail if threw]
    refused = [text for step, threw, text in trail
               if not threw and text.startswith(("That ", "The panel has nothing to apply", "Simplifying that far"))]
    # A panel left open because it said why - nothing to fill on a closed part - has refused, not failed.
    wrong += [n for n in notes if not refused]
    wrong += await inspect(call, placed=name not in MOVES)
    if seconds > SLOW_SECONDS:
        wrong.append(f"slow: {seconds:.0f} s")
    return {"what": name, "kind": "command", "ok": not wrong, "wrong": wrong, "refused": refused,
            "seconds": round(seconds, 1), "trail": trail}


async def one_part(call: Session, part: str, preset: str | None) -> dict:
    await call("open_scene", name="")
    settings = {"Preset": preset} if preset else {}
    started = time.monotonic()
    body, failed = await call("make", part=part, settings=settings)
    seconds = time.monotonic() - started
    wrong = [f"make threw: {body}"] if failed else []
    if not failed:
        if not body.get("watertight", True):
            wrong.append("not closed")
        if body.get("note"):
            wrong.append(body["note"])
        wrong += await inspect(call)
    if seconds > SLOW_SECONDS:
        wrong.append(f"slow: {seconds:.0f} s")
    return {"what": part + (f" [{preset}]" if preset else ""), "kind": "part", "ok": not wrong, "wrong": wrong,
            "size": body.get("size") if isinstance(body, dict) else None, "seconds": round(seconds, 1)}


async def save_as(call: Session) -> dict:
    """Save As under a second name leaves the first project where it was."""
    started = time.monotonic()
    await call("open_scene", name="")
    await call("run", command="insert", argument="Cube")
    await call("save_project", name="qa-first")
    await call("save_project", name="qa-second")
    listed, _ = await call("list_projects")
    names = [p["name"] for p in listed.get("projects", [])] if isinstance(listed, dict) else []
    wrong = [f"{n} is not among the projects after Save As" for n in ("qa-first", "qa-second") if n not in names]
    return {"what": "save_project as", "kind": "flow", "ok": not wrong, "wrong": wrong,
            "seconds": round(time.monotonic() - started, 1)}


async def main(args) -> None:
    folder = Path(tempfile.mkdtemp(prefix="fc3d-qa-"))
    # Whole, since Windows does not look for a relative command in the folder it was started from.
    server = StdioServerParameters(command=str(Path(args.exe).resolve()), args=["--mcp", f"--mcp-folder={folder}"])
    out_dir = ROOT / "build" / "qa"
    out_dir.mkdir(parents=True, exist_ok=True)
    out = Path(args.out or out_dir / f"qa-{time.strftime('%Y%m%d-%H%M%S')}.json")
    results: list[dict] = []

    def keep() -> None:
        out.write_text(json.dumps({"ok": sum(r["ok"] for r in results), "of": len(results), "results": results},
                                  indent=1, ensure_ascii=False), encoding="utf-8")

    def show(r: dict) -> None:
        mark = "ok  " if r["ok"] else "FAIL"
        extra = "; ".join(r["wrong"]) or ("refused: " + "; ".join(r.get("refused", [])) if r.get("refused") else "")
        print(f"{mark} {r['kind']:<7} {r['what']:<40} {r['seconds']:6.1f} s  {extra}", flush=True)

    commands = list(COMMANDS) if not args.only else [c for c in args.only.split(",") if c in COMMANDS]
    print(f"Results go to {out} as each step ends.", flush=True)

    async with stdio_client(server) as (read, write), ClientSession(read, write) as session:
        await session.initialize()
        call = Session(session)

        for name in commands:
            try:
                r = await one_command(call, name)
            except Exception as ex:  # one command's trouble is not the run's
                r = {"what": name, "kind": "command", "ok": False, "wrong": [f"{type(ex).__name__}: {ex}"], "seconds": 0}
            results.append(r)
            show(r)
            keep()

        if not args.only:
            r = await save_as(call)
            results.append(r)
            show(r)
            keep()

        if args.parts != "0":
            listed, _ = await call("library", search="")
            ids = [p["id"] for p in listed]
            if args.parts != "all":
                random.Random(args.seed).shuffle(ids)
                ids = sorted(ids[:int(args.parts)])
            ids = [i for i in ids if i not in SKIP_PARTS]
            for part in ids:
                settings, failed = await call("part_settings", part=part)
                if failed or not isinstance(settings, dict):
                    # A part made from a picture asks for a file, which there is no way to give here.
                    asks_file = "wants a file" in str(settings)
                    r = {"what": part, "kind": "part", "ok": asks_file, "seconds": 0,
                         "wrong": [] if asks_file else [f"part_settings threw: {settings}"],
                         "refused": ["it needs a file to work from"] if asks_file else []}
                    results.append(r)
                    show(r)
                    keep()
                    continue
                presets = next((s.get("choices", []) for s in settings.get("settings", []) if s["label"] == "Preset"), [])
                for preset in [None] + presets[-1:]:
                    try:
                        r = await one_part(call, part, preset)
                    except Exception as ex:
                        r = {"what": part, "kind": "part", "ok": False, "wrong": [f"{type(ex).__name__}: {ex}"], "seconds": 0}
                    results.append(r)
                    show(r)
                    keep()

    failed = [r for r in results if not r["ok"]]
    refused = [r for r in results if r["ok"] and r.get("refused")]
    print(f"\n{len(results) - len(failed)} of {len(results)} ok, {len(refused)} refused with a reason. Results: {out}")
    for r in failed:
        print(f"  FAIL {r['what']}: {'; '.join(r['wrong'])}")


if __name__ == "__main__":
    p = argparse.ArgumentParser(description="QA run of every command and a sample of the Library through MCP.")
    p.add_argument("--exe", default=os.environ.get("FASTCRAFT_EXE", str(BUILT)))
    p.add_argument("--only", help="commands to run, separated by commas")
    p.add_argument("--parts", default="12", help="how many Library parts to make: a number, all, or 0 (12)")
    p.add_argument("--seed", type=int, default=1, help="which parts a sample takes (1)")
    p.add_argument("--out", help="where to write the results")
    asyncio.run(main(p.parse_args()))
