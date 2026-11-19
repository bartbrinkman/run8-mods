# How the mods work

This document is for people who want to understand, check or change the mods. To install them, read the [README](../README.md).

## The parts

| File | What it is |
|---|---|
| `dxgi.dll` | A small native DLL. It loads `R8Hook.dll` into the game. |
| `R8Hook.dll` | The mods. A .NET Framework 4 library that runs inside the game. |
| `R8Hook.names` | A map of the game's class and member names (see [Names](#names)). |
| `R8Hook.ini` | Your settings. |
| `R8Hook\beds\<Region>\*.bin` | The turnout beds, one file per tile. |
| `R8Hook\wires\<Region>\` | The wires, as Run8 models (`.rn8`) and one texture (`wire.tx8`). |
| `run8hook.log` | The log. Both DLLs write each step to it. |

## How the game loads the mods

Run8 is a .NET program that draws with Direct3D 11. At start, it loads `dxgi.dll`. Windows looks for a DLL in the program's own folder first, so it finds our `dxgi.dll`. ReShade and many other mods use the same method.

Our `dxgi.dll` does two things:

1. It passes every call on to the real `dxgi.dll` in `C:\Windows\System32`. The game sees no difference.
2. In `Run-8 Train Simulator V3.exe` only, and only when `R8Hook.dll` is next to it, it starts a thread. That thread waits until the game's .NET runtime has started (up to 2 minutes). Then it runs `R8Hook.Hook.Start` inside the game's own runtime (`ICLRRuntimeHost::ExecuteInDefaultAppDomain`).

In any other program, `dxgi.dll` only passes the calls on. The source is in `src/dxgi.c` and `src/hookload.h`.

## Inside the game

`R8Hook.dll` reads and changes the game's objects through .NET reflection. It does not patch the game's code and it does not write the game's files.

The game's own objects must be changed on the game's thread. The mods therefore send their work to the game's main window (`Form.BeginInvoke`). Each step is small, so the game keeps running smoothly.

### The menu items

Every 250 ms, each mod checks the game's **Options > Graphics** menu. The game builds that menu again for each session. If the item is missing, the mod puts it in, after **Vignette**. A click turns the mod on or off and writes the choice to `R8Hook.ini`.

### Turnout Beds

Run8 draws the roadbed of a tile as a few meshes. Each mesh has one vertex buffer and one index buffer on the graphics card.

For each loaded tile that has a file in `R8Hook\beds\<Region>`, the mod:

1. Reads the tile's file.
2. Finds the game's bed triangles that lie inside our beds. A triangle counts when its middle lies inside one of our triangles, seen from above, and within 1 m in height.
3. Removes those triangles and adds ours to the mesh that lost the most.
4. Makes new vertex and index buffers on the game's graphics device and puts them in place of the old ones. It keeps the old buffers.

The mod does one tile per step, because one tile takes about 0.1 to 0.5 seconds. When you turn it off, it puts the old buffers back.

The region's name comes from the game. A region without a folder in `R8Hook\beds` stays as it is.

### Power Lines

Each wire span is a Run8 model (`.rn8`), in chunks of 100 m. The mod adds them to each loaded tile through the game's own call for scenery models. The game then culls, lights and shadows the wires the same way as all other scenery.

The mod adds at most 24 chunks every 250 ms. When you turn it off, it takes the chunks out of the tiles' scenery lists.

## The data files

The data comes from the game's track and scenery data. A separate tool, not in this repository, makes it.

### A beds file

`R8Hook\beds\<Region>\<tile x>_<tile z>.bin` is little-endian. It holds a list of track sections, one after the other. Each section is:

| Field | Type |
|---|---|
| Length of the route name | int32 |
| Route name | UTF-8 bytes |
| Section id | int32 |
| Vertex count | int32 |
| Index count | int32 |
| Vertices: x, y, z, nx, ny, nz, u, v | 8 × float32 each |
| Indices, three per triangle | int32 each |

Positions are in the tile's frame, in the game's meters: x east, y up, z south. The mod makes the tangent and binormal from the uv.

### The wires

`R8Hook\wires\<Region>\` holds the spans as Run8 models in the game's `.rn8` format and the wire texture `wire.tx8`. Each wire sags 2% of its length, has 8 pieces and is 2 cm wide. It is made of two crossed strips, so you can see it from any side.

## Names

Run8's code is obfuscated: its classes and members have short random names, such as `XNP` or `VYP`. A new build of Run8 can give them other names.

The mods use the names of one older build. `R8Hook.names` maps those names to the names in Run8 3.6. At start, the log shows how many names it mapped, for example `names: 613 classes renamed`. Without the file, the mods use the names as they are.

## Settings

`R8Hook.ini` holds one setting per line:

| Line | Meaning |
|---|---|
| `beds=0` | Turnout Beds off. Any other value, or no line, means on. |
| `wires=0` | Power Lines off. Any other value, or no line, means on. |
| `control=1` | Turn on the command port. See [the command API](api.md). It is off without this line. |
