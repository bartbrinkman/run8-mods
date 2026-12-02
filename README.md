# Bart's Highball, a Run8 mod

Bart's Highball is a mod for Run8 Train Simulator V3. It adds a **Bart's Highball** menu to **Options > Graphics** and a **TSC-X** menu to **Controls**. It also gives the game's menus a new look.

Run8 is made to run well on modest PCs, so it leaves some quality on the table. If your PC is not a potato, it has power to spare for a better-looking game. That is mostly what this mod is about: smooth edges, switches that look like real switches, ballast with depth, and hot air over the locomotives. Each improvement is its own item, and you can turn each one on or off.

The mod does not change any of Run8's own files. It works in memory while the game runs. To remove it, delete the files you added.

## What you need

- Run8 Train Simulator V3, version 3.6. The mod is tested with 3.6.9585.24252.
- Windows, 64-bit.

## Install

1. Close Run8.
2. Open the [latest release](https://github.com/bartbrinkman/run8-mods/releases/latest).
3. Download `run8-mods-<version>.zip`.
4. Right-click the zip, select **Properties**, check **Unblock** and select **OK**. If you skip this step, Windows can block the DLL files.
5. Find the Run8 folder. It holds `Run-8 Train Simulator V3.exe`. The default folder is `C:\Run8Studios\Run8 Train Simulator V3`.
6. Extract the zip into the Run8 folder. These files are now next to the game's exe:
   - `dxgi.dll`
   - `R8Hook.dll`
   - `R8Hook.ini`
7. Start Run8 and start a session.
8. Open **Options > Graphics > Bart's Highball**.

If you installed an older version, delete `R8Hook.names` and the `R8Hook` folder. This version does not use them.

## Uninstall

1. Close Run8.
2. Delete `dxgi.dll`, `R8Hook.dll` and `R8Hook.ini` from the Run8 folder.
3. Delete the log file `run8hook.log`. If an older version made an `R8Hook` folder, delete it too.

## What is in Bart's Highball

| Item | What it does | Default |
|---|---|---|
| Supersampling | Draws the scene at 2, 3 or 4 times the window's size, then scales it down. Edges become smooth. The game's own anti-aliasing is off while it is on. | 2x |
| Switches: Ballast Blend | Blends the two roadbeds of a switch into one. | On |
| Switches: Points and Guard Rails | Tapers the switch points to a tip. Bends the ends of the guard rails and frog rails outward. | On |
| Ground Texture Occlusion | Gives the ballast depth and blends the ground's textures smoothly. | On |
| Heat Shimmer | Shows the hot air over the locomotives' radiators and exhaust stacks. | On |
| Bart's UI Style | Gives the game's menus, windows and messages a dark, flat look. | On |

A change shows at once. **Bart's UI Style** is the exception: it changes at the next start of Run8. The game keeps your choices in `R8Hook.ini`.

In each picture, the top half is Run8 without the mod and the bottom half is with the mod.

## Switches: Ballast Blend

Run8 lays one roadbed under each leg of a switch. Through the switch, the two beds lie on top of each other. You see the edge of the top bed, and the ties of the two beds cross. The mod lets each bed keep its own side. Past the frog, it fades the two beds into each other.

![A switch, without and with Ballast Blend](screenshots/switch-ballast-blend-v2.jpg)

## Switches: Points and Guard Rails

In Run8, the switch points are full rails with a square end. The mod tapers each point to a thin tip against its stock rail, as on a real switch.

![Switch points, without and with the mod](screenshots/switch-points-v2.jpg)

At the frog, Run8's guard rails and wing rails are straight and end square. The mod bends their ends away from the running rail, so the flangeway opens at each end, as on a real switch.

## Ground Texture Occlusion

Run8 draws the ballast as a flat picture. The mod gives it depth: the stones stand up, the gaps between them are dark, and the ties sit on top. You see this up to about 65 m from the camera.

![Ballast, without and with Ground Texture Occlusion](screenshots/ground-occlusion-ballast-v2.jpg)

## Bart's UI Style

The mod gives Run8's menus, windows and messages a dark, flat look with the Sofia Sans font. It also changes some menus:

- The keyboard shortcuts are on the right of each item.
- **Views > Railcar Tags** and **Views > In-Game Text** are submenus, each with an **Off** item.
- **About > View Change-Log** says that it opens in a new window.
- The sliders in **Controls > Mouse and View** fit inside the menu.
- The colored dots of the messages have more contrast.

To see the game's own look, turn **Bart's UI Style** off and start Run8 again.

![The Graphics menu in Bart's UI Style](screenshots/ui-style-v3.jpg)

## TSC-X

The TSC-X is a desk controller with cab levers and buttons. The mod lets Run8 use it. Open **Controls > TSC-X**:

- **Use TSC-X** turns it on. It is off by default.
- **Configure...** opens the TSC-X window. The window has two tabs.

On the **Levers** tab, select the TSC-X lever for each cab lever. If a lever works the wrong way, select **Invert**. By default, X is the throttle, Y the train brake and Z the independent brake, all inverted. The throttle and the dynamic brake can each have their own TSC-X lever.

Each lever covers the game's whole range. At rest, it gives release, idle or neutral. Moved all the way, it gives emergency, full independent or full throttle. The game's RailDriver calibration sets these end points (**Controls > RailDriver > Calibrate**).

On the **Functions** tab, select the TSC-X button for each cab function. The list holds the cab, lights, engine and electrical, DPU and radio functions. A push button, such as the horn, works while you hold it. A switch, such as a breaker or the wipers, moves one step on each press.

While the TSC-X window is open, the TSC-X does nothing in the game.

![The TSC-X window: the Levers and Functions tabs](screenshots/tscx-dialog.jpg)

## If something goes wrong

- Look in `run8hook.log` in the Run8 folder. The mod writes each step there.
- The Run8 folder can hold only one `dxgi.dll`. You cannot install this mod together with other mods that use `dxgi.dll`, for example ReShade.
- If the game runs slowly, set **Supersampling** lower or turn it off first.
- A different Run8 build can rename the game's code. The log then shows what the mod could not find. Please open an issue with the log.

## More documents

- [How the mod works](docs/how-it-works.md): how the game loads the mod, and what each part changes.
- [The command API](docs/api.md): an optional local interface that reads and controls the running game, for tools and tests. It is off by default.

## Build from source

You need three things:

- Visual Studio 2022 with the C++ tools.
- The .NET Framework 4 compiler. It is part of Windows.
- Run8 itself. The mod compiles against the game's own SharpDX and Noesis DLLs, and this repository cannot hold them. If Run8 is not in the default folder, set `RUN8_DIR`.

```
build.cmd
```

The build writes `out\dxgi.dll` and `out\R8Hook.dll`. For a release, I build the files this way and attach them to the release by hand.

## About the data

`src\heat.txt` lists where the radiators, fans and exhaust stacks are on each locomotive body. The build puts it inside `R8Hook.dll`. The data is measured from Run8's own models and is useful only with a licensed copy of Run8.

The Sofia Sans fonts in `src\fonts` are by the Sofia Sans Project Authors, under the SIL Open Font License 1.1 (`src\fonts\OFL.txt`).

Run8 Studios did not make this mod and does not support it.

## License

MIT. See [LICENSE](LICENSE).
