# How the mods work

This document is for people who want to understand, check or change the mods. To install them, read the [README](../README.md).

## The parts

| File | What it is |
|---|---|
| `dxgi.dll` | A small native DLL. It loads `R8Hook.dll` into the game. |
| `R8Hook.dll` | The mods. A .NET Framework 4 library that runs inside the game. It holds the name map (see [Names](#names)), the shaders and the fonts. |
| `R8Hook.ini` | Your settings. |
| `R8Hookheat.txt` | Where the radiators, fans and exhaust stacks are on each locomotive body (Heat Shimmer). |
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

Every 250 ms, the mods check the game's menus. The game builds them again for each session. If an item is missing, the mods put it in again: **Bart's Highball** after **Vignette** in **Options > Graphics**, and **TSC-X** in **Controls**. A click calls the mod at once and writes the choice to `R8Hook.ini`.

### Supersampling

The game draws its scene into its own render targets and then into the window in a last pass. The mod makes the game's render targets and depth buffer 2, 3 or 4 times the window's size and replaces the pixel shader of that last pass: it averages each block of pixels (in linear light) into one window pixel. The game's own anti-aliasing is off meanwhile.

### Switches: Ballast Blend

Run8 draws the roadbed of a tile as a few meshes. At a switch, the beds of the legs overlap. For each loaded tile, the mod reads the beds' vertices once on the game's thread. In the background, it finds the beds that lie on each other (also across a tile's edge, with the loaded neighbor tiles) and marks each vertex with its partner bed and its side. The game's thread then puts the new vertex buffers in place. A replaced pixel shader reads the marks: up to the frog each bed keeps its own side, past the frog the two beds cross-fade. When you turn it off, the mod puts the game's own buffers back.

### Switches: Points and Guard Rails

The game builds each switch's moving rails and its guard rails as meshes in the tile's rail buffers. The mod rebuilds those few meshes: over the point's length, each point is cut along a plane to a thin tip against its stock rail. The ends of the guard rails and the frog's wing rails are bent away from the running rail over their last 0.6 m, and the frog's wedge is made wider under them.

### Ground Texture Occlusion

The mod replaces the pixel shaders of the game's roadbed and terrain passes. For the ballast, it makes a height map from the game's own bed texture (light stones high, dark gaps low, the ties flat on top) and marches the view's ray through it, with the stones' own shadow. For the ground, it blends the terrain's textures by their weights smoothly, where the game switches between them.

### Heat Shimmer

The mod replaces the pixel shader of the game's haze pass, which reads the scene and its depth. Before the haze, each pixel's ray goes through the hot air over the nearby locomotives (at most 48 columns, within 1000 m) and the scene behind is read a little off, by noise that rises with the air. A column's strength follows its engine's rpm. Things in front of the hot air do not move.

### Bart's UI Style

The game's menus and windows are Noesis XAML. The mod gives the game its own XAML for the styles and some menus, through Noesis's XAML provider, at the start of Run8.

### TSC-X

The game reads a RailDriver through PI Engineering's library. The mod makes a RailDriver device of its own, reads the TSC-X through Windows' HID API, and feeds the game the RailDriver's report: each lever scaled onto the game's own calibration points, the headlights and the bail from their functions. A report goes to the game at each change, at most every 15 ms. The other functions go through the game's own cab control device (`CabControlDevice_UDP`): the mod sends each one as that device's UDP message. If you turned the game's device on, the mod sends to it; else it starts one of its own on port 18890.

## Names

Run8's code is obfuscated: its classes and members have short random names, such as `XNP` or `VYP`. A new build of Run8 can give them other names.

The mods use the names of one older build. A map in `R8Hook.dll` turns those names into the names in Run8 3.6. At start, the log shows how many names it mapped, for example `names: 613 classes renamed`.

## Settings

`R8Hook.ini` holds one setting per line:

| Line | Meaning |
|---|---|
| `beds=0` | Switches: Ballast Blend off. |
| `blades=0` | Switches: Points and Guard Rails off. |
| `relief=0` | Ground Texture Occlusion off. |
| `heat=0` | Heat Shimmer off. |
| `uistyle=0` | Bart's UI Style off, from the next start. |
| `ss=1` to `ss=4` | Supersampling: off, 2x, 3x or 4x. |
| `tscx=1` | Use TSC-X. `tscx.<lever>=<input>` maps a lever (`!` after the number: inverted; `none`: no lever). `tscx.fn.<function>=<button>` gives a function a button (`none`: no button). |
| `control=1` | Turn on the command port. See [the command API](api.md). It is off without this line. |

For the items that are on by default, any other value, or no line, means on.
