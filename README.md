# Run8 mods

These mods are for Run8 Train Simulator V3. They add two options to the game's **Options > Graphics** menu:

- **Turnout Beds**: one clean roadbed through each turnout.
- **Power Lines**: wires between the poles and towers along the line.

The mods do not change any of Run8's own files. They work in memory while the game runs. To remove them, you delete the files you added.

## Turnout Beds

Run8 lays a roadbed under each leg of a turnout. Through the turnout, the two beds lie on top of each other and their ties cross. This mod replaces them with one bed that has long ties under all the rails. Plain track does not change.

In each picture, the left half is Run8 without the mod. The right half is with the mod.

Barstow, Southern California:

![Turnout at Barstow, without and with Turnout Beds](screenshots/turnout-beds-barstow.jpg)

A yard on the NS Pittsburgh Line, Pennsylvania:

![Turnout in Pennsylvania, without and with Turnout Beds](screenshots/turnout-beds-pennsylvania.jpg)

A turnout on the CSX A Line, from above:

![Turnout on the CSX A Line, without and with Turnout Beds](screenshots/turnout-beds-csx-a-line.jpg)

## Power Lines

Run8 places telegraph poles, power poles and steel towers, but it hangs no wires between them. This mod adds the wires. Each kind of pole connects only to its own kind.

Telegraph poles along the main line west of Bakersfield:

![Telegraph line, without and with Power Lines](screenshots/power-lines-telegraph.jpg)

Power poles along a road in Bakersfield:

![Power poles, without and with Power Lines](screenshots/power-lines-power.jpg)

Steel transmission towers east of Bakersfield:

![Steel towers, without and with Power Lines](screenshots/power-lines-towers.jpg)

Street poles behind houses:

![Street poles, without and with Power Lines](screenshots/power-lines-street.jpg)

A known limit: Run8 does not blend pixels. It either draws a pixel or drops it. Far away, a thin wire therefore breaks into short dashes. You can see this on the towers above.

## What you need

- Run8 Train Simulator V3, version 3.6. The mods are tested with 3.6.9585.24252.
- Windows, 64-bit.
- Disk space for the data of the regions that you use. All six regions together use about 2.7 GB.

## Install

1. Close Run8.
2. Open the [latest release](https://github.com/bartbrinkman/run8-mods/releases/latest).
3. Download `run8-mods-<version>.zip`.
4. Download one data zip for each region that you play, for example `run8-mods-data-SouthernCA.zip`.
5. Before you open a zip, right-click it, select **Properties**, check **Unblock** and select **OK**. If you do not, Windows can block the DLL files.
6. Find the Run8 folder. It holds `Run-8 Train Simulator V3.exe`. The default folder is `C:\Run8Studios\Run8 Train Simulator V3`.
7. Extract `run8-mods-<version>.zip` into the Run8 folder. You now have these files next to the game's exe:
   - `dxgi.dll`
   - `R8Hook.dll`
   - `R8Hook.names`
   - `R8Hook.ini`
8. Extract each data zip into the same Run8 folder. This makes the folders `R8Hook\beds\<Region>` and `R8Hook\wires\<Region>`.
9. Start Run8 and start a session.
10. Open **Options > Graphics**. You see **Turnout Beds** and **Power Lines**, and both are on.

The regions are `SouthernCA`, `NorthernCA`, `GulfCoast`, `HRS_Southeast`, `Pennsylvania` and `SelkirkRegion`. A region without its data zip simply shows no change.

## Turn a mod on or off

Click **Turnout Beds** or **Power Lines** in **Options > Graphics**. The change shows within a few seconds. The game keeps your choice in `R8Hook.ini` (`beds=0` or `wires=0` means off).

## Uninstall

1. Close Run8.
2. Delete `dxgi.dll`, `R8Hook.dll`, `R8Hook.names` and `R8Hook.ini` from the Run8 folder.
3. Delete the `R8Hook` folder and the log file `run8hook.log`.

## If something goes wrong

- Look in `run8hook.log` in the Run8 folder. The mods write each step there.
- Only one `dxgi.dll` can be in the Run8 folder. Other mods that use `dxgi.dll`, for example ReShade, cannot be installed at the same time.
- A different Run8 build can rename the game's code. The log then shows what the mods could not find. Please open an issue with the log.

## More documents

- [How the mods work](docs/how-it-works.md): how the game loads them, and what each mod changes.
- [The command API](docs/api.md): an optional local interface to read and control the running game, for tools and tests. It is off by default.

## Build from source

You need Visual Studio 2022 with the C++ tools and the .NET Framework 4 compiler (it is part of Windows).

```
build.cmd
```

The build writes `out\dxgi.dll` and `out\R8Hook.dll`. GitHub Actions builds the same files for each release (`.github/workflows/release.yml`).

## About the data

The data zips hold geometry made from Run8's own track and scenery: the turnout beds and the wire spans. They are useful only with a licensed copy of Run8.

These mods are not made by Run8 Studios and are not supported by them.

## License

MIT. See [LICENSE](LICENSE).
