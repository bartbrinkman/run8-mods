# Bart's Highball, a Run8 mod

Bart's Highball is a mod for Run8 Train Simulator V3. It adds a **Bart's Highball** menu to the game's **Options > Graphics** menu, a **TSC-X** menu to **Controls**, and a new look for the game's menus.

Run8 is made to run well on modest PCs, so it leaves some quality on the table. If your PC is not a potato, it has power to spare for a better-looking game. That is mostly what this mod is about: smooth edges, switches that look like real switches, ballast with depth, and hot air over the locomotives. Each improvement is its own item, which you can turn on or off. You choose how much of your PC's power goes to them.

The mod does not change any of Run8's own files. It works in memory while the game runs. To remove it, you delete the files you added.

## What you need

- Run8 Train Simulator V3, version 3.6. The mod is tested with 3.6.9585.24252.
- Windows, 64-bit.

## Install

1. Close Run8.
2. Open the [latest release](https://github.com/bartbrinkman/run8-mods/releases/latest).
3. Download `run8-mods-<version>.zip`.
4. Before you open the zip, right-click it, select **Properties**, check **Unblock** and select **OK**. If you do not, Windows can block the DLL files.
5. Find the Run8 folder. It holds `Run-8 Train Simulator V3.exe`. The default folder is `C:\Run8Studios\Run8 Train Simulator V3`.
6. Extract the zip into the Run8 folder. You now have these files next to the game's exe:
   - `dxgi.dll`
   - `R8Hook.dll`
   - `R8Hook.ini`
7. Start Run8 and start a session.
8. Open **Options > Graphics > Bart's Highball**.

If you installed an older version: delete `R8Hook.names` and the `R8Hook` folder. This version does not use them.

## Uninstall

1. Close Run8.
2. Delete `dxgi.dll`, `R8Hook.dll` and `R8Hook.ini` from the Run8 folder.
3. Delete the log file `run8hook.log`, and the `R8Hook` folder if an older version made it.

## What is in Bart's Highball

| Item | What it does | Default |
|---|---|---|
| Supersampling | Draws the scene at 2, 3 or 4 times the window's size, then scales it down, for smooth edges. The game's own anti-aliasing is off meanwhile. | 2x |
| Switches: Ballast Blend | Blends the two roadbeds of a switch into one. | On |
| Switches: Points and Guard Rails | Gives the switch points a tip, and the guard rails and frog rails flared ends. | On |
| Ground Texture Occlusion | Gives the ballast depth, and blends the ground's textures smoothly. | On |
| Heat Shimmer | Shows the hot air over the locomotives' radiators and exhaust stacks. | On |
| Bart's UI Style | Gives the game's menus, windows and messages a dark, flat look. | On |

A change shows at once, except **Bart's UI Style**, which changes at the next start of Run8. The game keeps your choices in `R8Hook.ini`.

In each picture, the left half is Run8 without the mod. The right half is with the mod.

## Supersampling

Thin lines such as fences, towers and grilles break up and flicker in Run8. Supersampling keeps edges smooth and thin lines whole.

![Supersampling, without and with](screenshots/supersampling.jpg)

## Switches: Ballast Blend

Run8 lays one roadbed under each leg of a switch. Through the switch, the two beds lie on top of each other. You see the edge of the top bed, and the ties of the two beds cross. The mod lets each bed keep its own side and fades the two beds into each other past the frog.

![A switch, without and with Ballast Blend](screenshots/switch-ballast-blend.jpg)

## Switches: Points and Guard Rails

In Run8, the switch points are full rails with a square end. The mod tapers each point to a thin tip against its stock rail, as on a real switch.

![Switch points, without and with the mod](screenshots/switch-points.jpg)

At the frog, Run8's guard rails and wing rails are straight with square ends. The mod bends their ends away from the running rail, so the flangeway opens at each end, as on a real switch.

## Ground Texture Occlusion

Run8 draws the ballast as a flat picture. The mod gives it depth: the stones stand up, the gaps between them are dark, and the ties sit on top. You see this up to about 65 m from the camera.

![Ballast, without and with Ground Texture Occlusion](screenshots/ground-occlusion-ballast.jpg)

## Heat Shimmer

Run8 shows no hot air. The mod makes the air over a locomotive's radiators and exhaust stacks waver, so the scene behind it moves a little. You see it on locomotives within 1000 m of the camera.

- It starts when the engine starts, at the same time as the exhaust smoke.
- It is stronger and rises faster when the engine works harder.
- The air from the exhaust stacks starts at the top of the stack.

## Bart's UI Style

The mod gives Run8's menus, windows and messages a dark, flat look with the Sofia Sans font. It also changes some menus:

- The keyboard shortcuts are on the right of each item.
- **Views > Railcar Tags** and **Views > In-Game Text** are submenus, each with an **Off** item.
- **About > View Change-Log** says that it opens in a new window.
- The sliders in **Controls > Mouse and View** fit inside the menu.
- The colored dots of the messages have more contrast.

To see the game's own look, turn **Bart's UI Style** off and start Run8 again.

![The Graphics menu, without and with Bart's UI Style](screenshots/ui-style.jpg)

## TSC-X

The TSC-X is a desk controller with cab levers and buttons. The mod lets Run8 use it. Open **Controls > TSC-X**:

- **Use TSC-X** turns it on. It is off by default.
- **Configure...** opens the TSC-X window. It has two tabs.

**Levers**: for each cab lever, select the TSC-X lever that moves it, and select **Invert** if it works the other way. By default, X is the throttle, Y the train brake and Z the independent brake, all inverted. Each lever covers the game's whole range: at rest it gives release, idle or neutral; moved all the way, it gives emergency, full independent or full throttle. The ends come from the game's RailDriver calibration (**Controls > RailDriver > Calibrate**). The throttle and the dynamic brake can each have their own TSC-X lever.

**Functions**: for each cab function, select the TSC-X button that does it. By default, button 1 is the alerter, button 2 the horn and button 3 the bell. The list holds the cab, lights, engine and electrical, DPU and radio functions. A push button, such as the horn, works while you hold it. A switch, such as a breaker or the wipers, moves one step on each press.

While the TSC-X window is open, the TSC-X does nothing in the game.

![The TSC-X window: the Levers and Functions tabs](screenshots/tscx-dialog.jpg)

## If something goes wrong

- Look in `run8hook.log` in the Run8 folder. The mod writes each step there.
- Only one `dxgi.dll` can be in the Run8 folder. Other mods that use `dxgi.dll`, for example ReShade, cannot be installed at the same time.
- If the game runs slowly, set **Supersampling** lower or turn it off first.
- A different Run8 build can rename the game's code. The log then shows what the mod could not find. Please open an issue with the log.

## More documents

- [How the mod works](docs/how-it-works.md): how the game loads it, and what each part changes.
- [The command API](docs/api.md): an optional local interface to read and control the running game, for tools and tests. It is off by default.

## Build from source

You need Visual Studio 2022 with the C++ tools, the .NET Framework 4 compiler (it is part of Windows) and Run8 itself: the mod compiles against the game's own SharpDX and Noesis DLLs, which cannot be in this repository. Set `RUN8_DIR` if Run8 is not in the default folder.

```
build.cmd
```

The build writes `out\dxgi.dll` and `out\R8Hook.dll`. For a release, the files are built this way and attached to the release by hand.

## About the data

`src\heat.txt` lists where the radiators, fans and exhaust stacks are on each locomotive body. The build puts it inside `R8Hook.dll`. It is measured from Run8's own models and is useful only with a licensed copy of Run8.

The Sofia Sans fonts in `src\fonts` are by the Sofia Sans Project Authors, under the SIL Open Font License 1.1 (`src\fonts\OFL.txt`).

This mod is not made by Run8 Studios and is not supported by them.

## License

MIT. See [LICENSE](LICENSE).
