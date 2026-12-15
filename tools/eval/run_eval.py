"""
How well a model makes what it is asked for in 3DFastCraft: each case in cases.json is a request
in plain words and what the result has to be - its size, how many parts, its volume, a file
saved - checked by the app itself, not by eye.

    python run_eval.py --reference                       # the cases' own answers: are the cases right?
    python run_eval.py --model qwen3-14b                 # a model in LM Studio, at its usual address
    python run_eval.py --model qwen3:14b --base-url http://localhost:11434/v1     # Ollama
    python run_eval.py --model ... --only pen-pot,jar --vision

It starts 3DFastCraft.exe --mcp, gives the model the app's tools and instructions as they are
given to any MCP client, and lets it work until it stops calling tools. Every run is written to
results-<time>.json with its whole conversation: the ones that pass are examples to train a
model on, the ones that fail say what to teach it - or which tool to make better.

Any server with the OpenAI chat completions interface will do: LM Studio, Ollama, llama.cpp,
vLLM, or a hosted one with --api-key. Needs: pip install mcp httpx
"""

from __future__ import annotations

import argparse
import asyncio
import json
import math
import os
import struct
import tempfile
import time
from pathlib import Path

import httpx
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

HERE = Path(__file__).resolve().parent
BUILT = HERE.parent.parent / "build" / "3DFastCraft.exe"
TOLERANCE = 1.0  # mm, on every size
VOLUME_TOLERANCE = 0.03  # of the volume


def text_of(answer) -> str:
    return "\n".join(c.text for c in answer.content if getattr(c, "type", "") == "text")


def failed(answer) -> bool:
    return bool(getattr(answer, "is_error", None) or getattr(answer, "isError", None))


def stl_triangles(path: Path) -> int:
    """How many triangles a binary STL says it holds, or 0 when it is not one."""
    data = path.read_bytes()
    if len(data) < 84:
        return 0
    count = struct.unpack_from("<I", data, 80)[0]
    return count if len(data) == 84 + 50 * count else 0


async def check(session: ClientSession, case: dict, folder: Path) -> list[str]:
    """What is wrong with the result, by the case's expectations; nothing when it passes."""
    wrong = []
    scene = json.loads(text_of(await session.call_tool("get_scene", {})))
    shown = [o for o in scene["objects"] if not o.get("hidden")]
    expect = case.get("expect", {})

    if not shown:
        return ["nothing was made"]
    if "parts" in expect and len(shown) < expect["parts"]:
        wrong.append(f"{len(shown)} part(s), not {expect['parts']}")

    size = expect.get("size")
    if size and any(v is not None for v in size):
        def fits(got: list[float]) -> bool:
            # Either way round on the plate: a part turned a quarter is still the part asked for.
            return any(all(want is None or abs(have - want) <= TOLERANCE for want, have in zip(size, order))
                       for order in (got, [got[1], got[0], got[2]]))
        low = [min(o["min"][i] for o in shown) for i in range(3)]
        high = [max(o["max"][i] for o in shown) for i in range(3)]
        whole = [high[i] - low[i] for i in range(3)]
        if not any(fits(o["size"]) for o in shown) and not fits(whole):
            wrong.append(f"no part is {size}: " + ", ".join(str(o["size"]) for o in shown))

    volume = 0.0
    for o in shown:
        part = json.loads(text_of(await session.call_tool("check", {"id": o["id"]})))
        volume += part["volumeCm3"]
        if not part["watertight"]:
            wrong.append(f"{o['name']} is not closed: {part['verdict']}")
    if "volume" in expect and abs(volume - expect["volume"]) > expect["volume"] * VOLUME_TOLERANCE:
        wrong.append(f"volume {volume:.3f} cm3, not {expect['volume']}")

    if case.get("file"):
        file = folder / case["file"]
        if not file.exists():
            wrong.append(f"{case['file']} was not saved")
        elif file.suffix.lower() == ".stl" and stl_triangles(file) == 0:
            wrong.append(f"{case['file']} is not a whole STL")
    return wrong


async def by_reference(session: ClientSession, case: dict, log: list) -> None:
    """The case's own answer, step by step; "$name" stands for an id kept from an earlier step."""
    kept: dict[str, str] = {}

    def fill(value):
        if isinstance(value, str) and value.startswith("$"):
            return kept[value[1:]]
        if isinstance(value, list):
            return [fill(v) for v in value]
        if isinstance(value, dict):
            return {k: fill(v) for k, v in value.items()}
        return value

    for step in case["reference"]:
        args = fill(step["args"])
        answer = await session.call_tool(step["tool"], args)
        text = text_of(answer)
        log.append({"tool": step["tool"], "args": args, "result": text, "error": failed(answer)})
        if failed(answer):
            raise RuntimeError(f"{step['tool']}: {text}")
        if "keep" in step:
            result = json.loads(text)
            kept[step["keep"]] = (result.get("made") or result["selected"])[0]


async def by_model(session: ClientSession, case: dict, args, tools: list[dict], instructions: str, log: list) -> None:
    """The model's own way: it is given the request and calls tools until it says it is done."""
    messages = [{"role": "system", "content": instructions},
                {"role": "user", "content": case["prompt"]}]
    headers = {"Authorization": f"Bearer {args.api_key}"} if args.api_key else {}
    async with httpx.AsyncClient(base_url=args.base_url.rstrip("/"), headers=headers, timeout=600) as http:
        for _ in range(args.max_steps):
            answer = await http.post("/chat/completions", json={
                "model": args.model, "messages": messages, "tools": tools, "temperature": args.temperature})
            answer.raise_for_status()
            said = answer.json()["choices"][0]["message"]
            messages.append({k: v for k, v in said.items() if k in ("role", "content", "tool_calls")})
            calls = said.get("tool_calls") or []
            if not calls:
                log.append({"said": said.get("content")})
                return
            for call in calls:
                name = call["function"]["name"]
                try:
                    arguments = json.loads(call["function"].get("arguments") or "{}")
                except json.JSONDecodeError as ex:
                    result, error, pictures = f"The arguments are not JSON: {ex}", True, []
                else:
                    reply = await session.call_tool(name, arguments)
                    result, error = text_of(reply), failed(reply)
                    pictures = [c for c in reply.content if getattr(c, "type", "") == "image"]
                    if pictures and not args.vision:
                        result += "\n[A drawing came back; this run does not show pictures to the model.]"
                log.append({"tool": name, "args": call["function"].get("arguments"), "result": result, "error": error})
                messages.append({"role": "tool", "tool_call_id": call["id"], "content": result})
                if pictures and args.vision:
                    messages.append({"role": "user", "content": [
                        {"type": "text", "text": f"The drawing {name} returned:"},
                        *({"type": "image_url", "image_url": {"url": f"data:{p.mimeType if hasattr(p, 'mimeType') else p.mime_type};base64,{p.data}"}}
                          for p in pictures)]})
        log.append({"said": f"stopped after {args.max_steps} steps"})


async def main(args) -> None:
    cases = json.loads(Path(args.cases).read_text(encoding="utf-8"))
    if args.only:
        wanted = set(args.only.split(","))
        cases = [c for c in cases if c["id"] in wanted]
    folder = Path(tempfile.mkdtemp(prefix="fc3d-eval-"))
    server = StdioServerParameters(command=args.exe, args=["--mcp", f"--mcp-folder={folder}"])

    results = []
    out = Path(args.out or HERE / f"results-{time.strftime('%Y%m%d-%H%M%S')}.json")
    model = None if args.reference else args.model

    def keep() -> None:
        # After every case, not once at the end: a run of a slow model takes hours, and one
        # stopped half way should still leave what it found.
        out.write_text(json.dumps({"model": model, "passed": sum(r["passed"] for r in results), "of": len(results),
                                   "results": results}, indent=1, ensure_ascii=False), encoding="utf-8")

    print(f"Results go to {out} as each case ends.", flush=True)
    async with stdio_client(server) as (read, write), ClientSession(read, write) as session:
        hello = await session.initialize()
        instructions = hello.instructions or ""
        listed = (await session.list_tools()).tools
        tools = [{"type": "function", "function": {
            "name": t.name, "description": t.description or "",
            "parameters": getattr(t, "input_schema", None) or getattr(t, "inputSchema", None) or {"type": "object"}}}
            for t in listed]

        for case in cases:
            await session.call_tool("open_scene", {"name": ""})
            log: list = []
            started = time.monotonic()
            trouble = None
            try:
                if args.reference:
                    await by_reference(session, case, log)
                else:
                    await by_model(session, case, args, tools, instructions, log)
                wrong = await check(session, case, folder)
            except Exception as ex:  # one case's trouble is not the run's
                trouble = f"{type(ex).__name__}: {ex}"
                wrong = [trouble]
            seconds = time.monotonic() - started
            steps = sum(1 for entry in log if "tool" in entry)
            errors = sum(1 for entry in log if entry.get("error"))
            results.append({"id": case["id"], "prompt": case["prompt"], "passed": not wrong, "wrong": wrong,
                            "steps": steps, "tool_errors": errors, "seconds": round(seconds, 1), "log": log})
            mark = "pass" if not wrong else "FAIL"
            print(f"{mark}  {case['id']:<22} {steps:>3} steps {errors:>2} errors {seconds:6.1f} s  {'; '.join(wrong)}", flush=True)
            keep()

    passed = sum(r["passed"] for r in results)
    print(f"\n{passed} of {len(results)} passed with {'the reference answers' if args.reference else args.model}.")
    print(f"Written to {out}; the files made are in {folder}.")


if __name__ == "__main__":
    p = argparse.ArgumentParser(description="Run the evaluation cases through 3DFastCraft's MCP tools.")
    p.add_argument("--model", help="the model's name on the server")
    p.add_argument("--reference", action="store_true", help="run each case's own answer instead of a model")
    p.add_argument("--base-url", default=os.environ.get("OPENAI_BASE_URL", "http://localhost:1234/v1"),
                   help="an OpenAI-compatible server (LM Studio's by default)")
    p.add_argument("--api-key", default=os.environ.get("OPENAI_API_KEY"))
    p.add_argument("--temperature", type=float, default=0)
    p.add_argument("--max-steps", type=int, default=40, help="tool calls a case may take (40)")
    p.add_argument("--vision", action="store_true", help="show the model the drawings picture returns")
    p.add_argument("--cases", default=str(HERE / "cases.json"))
    p.add_argument("--only", help="case ids, separated by commas")
    p.add_argument("--out", help="where to write the results (results-<time>.json here)")
    p.add_argument("--exe", default=os.environ.get("FASTCRAFT_EXE", str(BUILT)))
    a = p.parse_args()
    if not a.reference and not a.model:
        p.error("Give --model, or --reference to run the cases' own answers.")
    asyncio.run(main(a))
