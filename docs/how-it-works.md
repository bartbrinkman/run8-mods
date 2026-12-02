# How Bart's Highball works

This document is for people who want to understand, check or change the mod. To install it, read the [README](../README.md).

## The parts

| File | What it is |
|---|---|
| `dxgi.dll` | A small native DLL. It loads `R8Hook.dll` into the game. |
| `R8Hook.dll` | The mod: a .NET Framework 4 library that runs inside the game. It holds the shaders, the fonts, a map of the game's names, and the places of each locomotive's radiators and stacks (Heat Shimmer). |
| `R8Hook.ini` | Your settings. |
| `run8hook.log` | The log. Both DLLs write each step to it. |

## How the game loads the mod

Run8 is a .NET program that draws with Direct3D 11. At start, it loads `dxgi.dll`. Windows looks for a DLL in the program's own folder first, so it finds our `dxgi.dll`. ReShade and many other mods use the same method.

Our `dxgi.dll` does two things:

1. It passes every call on to the real `dxgi.dll` in `C:\Windows\System32`. The game sees no difference.
2. It starts a thread, but only in `Run-8 Train Simulator V3.exe` and only when `R8Hook.dll` is next to it. That thread waits up to 2 minutes for the game's .NET runtime to start. Then it runs `R8Hook.Hook.Start` inside the game's own runtime (`ICLRRuntimeHost::ExecuteInDefaultAppDomain`).

In any other program, `dxgi.dll` only passes the calls on. The source is in `src/dxgi.c` and `src/hookload.h`.

## Inside the game

`R8Hook.dll` reads and changes the game's objects through .NET reflection. It does not patch the game's code, and it does not write the game's files.

The game's own objects must change on the game's thread. So the mod sends its work to the game's main window (`Form.BeginInvoke`). Each step is small, and the game keeps running smoothly.

### The menu items

The game builds its menus again for each session. Every 250 ms, the mod checks them. If an item is missing, the mod puts it back: **Bart's Highball** after **Vignette** in **Options > Graphics**, and **TSC-X** in **Controls**. A click calls the mod at once and writes the choice to `R8Hook.ini`.

### Supersampling

The game draws its scene into its own render targets. A last pass then draws the result into the window. The mod makes the game's render targets and depth buffer 2, 3 or 4 times the window's size. It also replaces the pixel shader of the last pass. The new shader averages each block of pixels, in linear light, into one window pixel. The game's own anti-aliasing is off while supersampling is on.

### Switches: Ballast Blend

Run8 draws the roadbed of a tile as a few meshes. At a switch, the beds of the legs overlap. The mod works on each loaded tile in three steps:

1. On the game's thread, it reads the vertices of the tile's beds once.
2. In the background, it finds the beds that lie on each other, also across a tile's edge with the loaded neighbor tiles. It marks each vertex with its partner bed and its side.
3. On the game's thread, it puts the new vertex buffers in place.

A replaced pixel shader reads the marks. Up to the frog, each bed keeps its own side. Past the frog, the two beds cross-fade. When you turn the item off, the mod puts the game's own buffers back.

### Switches: Points and Guard Rails

The game builds the moving rails and the guard rails of each switch as meshes in the tile's rail buffers. The mod rebuilds those few meshes:

- Over the point's length, it cuts each point along a plane to a thin tip against its stock rail.
- It bends the ends of the guard rails and the frog's wing rails away from the running rail, over their last 0.6 m.
- It makes the frog's wedge wider under the bent ends.

### Ground Texture Occlusion

The mod replaces the pixel shaders of the game's roadbed pass and terrain pass.

For the ballast, it makes a height map from the game's own bed texture. In this map, light stones are high, dark gaps are low, and the ties are flat on top. The shader marches the view's ray through this map and adds the stones' own shadow.

For the ground, the game switches between its terrain textures. The mod blends them smoothly by their weights instead.

### Heat Shimmer

The mod replaces the pixel shader of the game's haze pass, which reads the scene and its depth. Before the haze, each pixel's ray passes through the hot air over the nearby locomotives: at most 48 columns of air, within 1000 m. Where the ray passes through hot air, the shader reads the scene behind a little off, by noise that rises with the air. The strength of a column follows its engine's rpm. Things in front of the hot air do not move.

### Bart's UI Style

The game's menus and windows are Noesis XAML. At the start of Run8, the mod gives the game its own XAML for the styles and for some menus, through Noesis's XAML provider.

### TSC-X

The game reads a RailDriver through PI Engineering's library. The mod makes a RailDriver device of its own and reads the TSC-X through the Windows HID API. It feeds the game the RailDriver's report:

- Each lever, scaled onto the game's own calibration points.
- The headlights and the bail, from their functions.

A report goes to the game at each change, at most every 15 ms.

The other functions go through the game's own cab control device (`CabControlDevice_UDP`). The mod sends each function as that device's UDP message. If you turned the game's device on, the mod sends to it. If not, the mod starts a device of its own on port 18890.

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
| `tscx=1` | Use TSC-X. |
| `tscx.<lever>=<input>` | The TSC-X input of a lever. A `!` after the number inverts it. `none` means no lever. |
| `tscx.fn.<function>=<button>` | The TSC-X button of a function. `none` means no button. |
| `control=1` | Turn on the command port. See [the command API](api.md). Without this line, the port is off. |

For the items that are on by default, any other value, or no line, means on.
