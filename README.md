# 3DFastCraft

Easy 3D modeling for 3D printing, on Windows. Shapes at exact sizes, cut and combined; a library of
parts made to your numbers; closed STL and 3MF out. One file, no installer, no account, no cloud.

**[Website](https://3dfastcraft.com/)** · **[Guides](https://3dfastcraft.com/#guides)** ·
**[Download](https://github.com/Sorbiers/3DFastCraft/releases/latest)**

> **In active testing.** What is marked **beta** is still being proved in real prints.

![3DFastCraft](docs/screenshot.jpg)

It began as a replacement for **Microsoft 3D Builder**, now retired, and grew past it. Almost all of
it is written by [Claude Code](https://claude.com/claude-code) from prompts.

## What it does

- **Three modes** - Beginner, Classic (laid out as 3D Builder was) and Advanced. Light or dark.
- **Model** - shapes, text, sketches; cut, join, split, hollow, round, bend, repeat; millimeters or inches.
- **Change an STL** - [move or remove a hole](https://3dfastcraft.com/edit-hole/),
  [repair](https://3dfastcraft.com/repair/), [split to fit the printer](https://3dfastcraft.com/split-to-fit/),
  [join with pins, screws or studs](https://3dfastcraft.com/connectors/).
- **[Library](https://3dfastcraft.com/#library)** - more than forty parts by their sizes: boxes, Gridfinity,
  hinges, threads, gears and working mechanisms, windows and roofs, lithophanes, calibration prints.
- **Surfaces** - [lettering and pictures](https://3dfastcraft.com/emboss/), [textures](https://3dfastcraft.com/texture/),
  [brick, stone, siding and logs](https://3dfastcraft.com/cladding/).
- **Special jobs** - [silicone molds](https://3dfastcraft.com/mold/), [Voronoi](https://3dfastcraft.com/voronoi/),
  [model kit sprues](https://3dfastcraft.com/kit-sprue/), [terrain from LiDAR](https://3dfastcraft.com/terrain/),
  [models from an AI made printable](https://3dfastcraft.com/ai-models/).
- **Print** - 85 printers to pick from, a check before printing, plates, and your slicer one click away.
- **[Versions and history](https://3dfastcraft.com/history/)** - kept with the project.
- **AI** - chat with a model about the open scene, or let ChatGPT, Claude, LM Studio and others build
  parts through [MCP](https://3dfastcraft.com/mcp/) ([setup](tools/mcp/README.md)).
- **[In a browser](https://3dfastcraft.com/web-ui/)** - start it with `--web` and other computers on your
  network work on its scenes. For a network you trust only: never open its port to the internet.

`Ctrl+K` finds a tool by what it does. `F1` lists every key.

## Files

| | |
|---|---|
| Opens and imports | 3MF, STL, OBJ, SVG, GLB / glTF, LAS |
| Exports | STL, 3MF, OBJ |
| Project | `.3mf`, which any slicer reads; `.3dfp` beside it keeps the history |

## Requirements

Windows 10 or 11, 64-bit, with Direct3D 11 graphics; integrated is fine. To remove everything the app
keeps, run `3DFastCraft.exe --uninstall`, then delete the exe.

## Building

`build.bat` makes `build\3DFastCraft.exe`. It needs the .NET 10 SDK.

```bash
dotnet run --project src/FastCraft3D
dotnet test
```

## Contributing

Bug reports, models that break something, and patches are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md).

## License

**BSD 3-Clause with the Commons Clause** - free to use, change and pass on, in a business too. Selling the
software itself needs a commercial license. The models you make are yours. See [LICENSE](LICENSE) and
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
