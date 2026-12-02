# The command API

`R8Hook.dll` has a small command interface for tools and tests. With it, a program on the same PC can read the running game, move its camera, take screenshots, start sessions and drive trains.

The interface is **off by default**. The mod works without it.

## Turn it on

1. Close Run8.
2. Add this line to `R8Hook.ini` in the Run8 folder:

   ```
   control=1
   ```

3. Start Run8. The log `run8hook.log` now shows `listening on 8795`.

> **Warning:** While the port is on, any program on your PC can use it. Such a program can read and change the game, and the `cs` command runs C# code inside the game. Turn the port on only when you use it.

## How to talk to it

- Connect with TCP to `127.0.0.1`, port `8795`. The hook listens only on this local address, so nothing outside your PC can reach it.
- To use another port, set the environment variable `R8HOOK_PORT` before you start Run8. A second copy of Run8 can then run with its own port.
- Send one command per line, in ASCII, ended by a newline (`\n`).
- The hook answers each line with one line. A good answer starts with `ok`. An error starts with `err`.
- One connection can carry many commands. The hook handles one connection at a time.
- The hook writes each command and its answer to `run8hook.log`.

### Example in PowerShell

```powershell
$c = [Net.Sockets.TcpClient]::new('127.0.0.1', 8795)
$s = $c.GetStream()
$w = [IO.StreamWriter]::new($s); $w.NewLine = "`n"; $w.AutoFlush = $true
$r = [IO.StreamReader]::new($s)
$w.WriteLine('ping');  $r.ReadLine()     # ok R8Hook 1
$w.WriteLine('where'); $r.ReadLine()     # ok <tile x> <tile z> <x> <y> <z> <pitch> <yaw> <fov>
$c.Close()
```

### Example in Python

```python
import socket

def hook(*commands):
    with socket.create_connection(('127.0.0.1', 8795)) as s:
        f = s.makefile('rw', newline='\n')
        replies = []
        for c in commands:
            f.write(c + '\n'); f.flush()
            replies.append(f.readline().rstrip('\n'))
        return replies

print(hook('ping', 'trains'))
```

## Places in the world

Run8 divides each region into tiles. A place is a tile (`tx`, `tz`) and a position in that tile, in meters: `x` east, `y` up, `z` south. Angles are in degrees. A pitch of `-90` looks straight down, and a yaw of `0` looks north.

## Commands

The commands use the game's obfuscated names, such as `JDP` or `CVP`, the same names that the mod uses.

### General

| Command | Answer |
|---|---|
| `ping` | `ok R8Hook 1` |
| `loading` | `ok idle\|busy threads <n> near <n> distant <n> paused <bool>`: the game's tile loader. It is `idle` when all tiles are in. |
| `wx P\|L\|V\|G\|O` | Sets the weather mode: Auto, Sunny, Cloudy, Precipitation, Stormy. |
| `time <yyyy-mm-ddThh:mm:ss>` | Sets the game's clock. The game allows only the past or the present. |
| `stations` | The weather stations, nearest first, with today's weather. |
| `today <i\|near\|all> key=value ...` | Writes today's weather of one station or of all, for example `today near storm=true tsstart=0 tsend=24`. |

### Sessions

| Command | Answer |
|---|---|
| `start <region> [scenario]` | Starts a single-player session of the region with `Trains\<scenario>.info`. Without a scenario it uses the region's `Auto Save World`. Only when no session is open. |
| `spawn <train save>` | Places a train save from the region's `Trains` folder, as the Load/Save menu does. |
| `spawnai <train save>` | The same, as an AI train. |

### The camera and screenshots

| Command | Answer |
|---|---|
| `where` | `ok <tx> <tz> <x> <y> <z> <pitch> <yaw> <fov>`: the camera now. |
| `cam <tx> <tz> <x> <y> <z> <pitch> <yaw>` | Moves the free camera there. |
| `fov <degrees>` | Sets the vertical field of view. |
| `cab` | The engineer's view from the seat of the player's controlling unit. |
| `look <pitch> <yaw>` | Turns the view. In a seat, the angles are relative to the unit. |
| `headout fwd\|rev` | The head out of the cab window, looking ahead or back. |
| `shot [keep]` | Takes the game's own screenshot. The answer names the PNG in the game's `ScreenShots` folder. With `keep`, an open menu stays open. |

### Trains

| Command | Answer |
|---|---|
| `trains` | All trains: `id`, type, whether the player can take it, cars, lead unit, speed in mph. |
| `take <id>` | Makes that train the player's train, as a click on it does. |
| `consist` | The units of the player's train, in order. |
| `cars [<train id>]` | Each unit of the player's train (or another train): tons, load, brake pipe, brake cylinder, hand brake. |
| `engines [start\|run\|stop]` | The player's locomotives: their state, or start them, set them to run, or stop them. |
| `drive [<reverser -1/0/1> <notch 0-8> <train brake 0-1> <independent 0-1>]` | Sets the levers of the player's locomotive. The answer gives its state and speed. |
| `handbrakes on\|off` | All hand brakes of the player's train. |
| `uncouple <unit> <coupler 0\|1>` | Pulls the uncoupling lever on one coupler. |
| `cocks <unit> <coupler> closed\|open` | Both angle cocks of that joint. |
| `tmuplace` | The Train Maker-Upper: a copy of the player's train, ready to place. |
| `tmuat <tx> <tz> <x> <y> <z>` | After `tmuplace`: places that copy on the track at the given place. |

### Switches, dispatching and track work

| Command | Answer |
|---|---|
| `switches [n]` | The `n` (default 5) switches nearest the camera: `route\|id`, thrown, armed, distance in meters. |
| `switch <route\|id>` | One switch's state. |
| `throw <route\|id>` | Arms and throws a switch as a click does. If the state does not change, the game refused it. |
| `ds [<route name or id>]` | The dispatcher screens: the list, or one opened. |
| `mow <type>\|delete` | The MOW menu (F6): places an object at the camera, such as `YellowFlag`, or removes the nearest one. |

### The mod's parts

| Command | Answer |
|---|---|
| `beds` | Switches: Ballast Blend: on or off, and the number of tiles that it changed. |
| `beds on|off` | Turns it on or off, the same as the menu. |
| `blades [on|off]` | Switches: Points and Guard Rails: its state, or turns it on or off. |
| `relief [on|off]` | Ground Texture Occlusion: its state, or turns it on or off. |
| `ss [off|2|3|4]` | Supersampling: its state, or sets it. |
| `tscx` | TSC-X: on or off, the values of its levers, and the buttons that are pressed. |

### Any value in the game

These commands use a **path** to a field or property:

- `<Type>:<chain>`: a static field and the members after it, for example `A.JDP:LP.CV.GO`.
- `mine.<chain>`: the player's train, for example `mine.CV.GO`.
- `train<id>.<chain>`: a train by its id.
- `new.<chain>`: the first train that appears after the command.
- `[i]` picks an item of a list, for example `mine.CV.GZ[0].WP`.
- A method without arguments can end a chain, written `Name()`.

| Command | Answer |
|---|---|
| `get <path>` | `ok <value>` |
| `set <path> <value>` | Writes the value. It writes back through structs. A vector is written `x,y` or `x,y,z`. |
| `hold <path> <value>` | Sets the value again every 5 ms, for values that the game works out each frame. |
| `unhold [<path>]` | Stops one hold, or all. |
| `holds` | The values held now. |
| `watch <seconds> <path> ...` | Reads the paths every 5 ms for that time, and keeps a line for each change. It only reads. |
| `watchlog` | The lines of the last `watch`: time in seconds, path, value. |
| `call <type> <method>[:<return type>] [args]` | Calls a static method. The hook picks the overload that the arguments fit. `mine` or `train<id>` passes a train. |
| `statics <type>` | The static fields of a type, with their types and values. It only reads. |
| `fields <type> <static field>` | The instance fields of a static object. It only reads. |
| `peek <module> <0xRVA> <n>` | `n` doubles at an address in a loaded module. It only reads. |

### Run your own C# in the game

| Command | Answer |
|---|---|
| `cs <file.cs>` | Compiles the file inside the running game and calls its `R8Snippet.Run()`, which returns a string, on the game's thread. The path must not contain spaces. |

A snippet can reference the game's executable and the .NET Framework. It reaches the hook's helpers through `R8Hook.Hook`, by reflection. Here is a minimal snippet:

```csharp
using System;
using System.Reflection;

public static class R8Snippet {
  public static string Run() {
    var t = typeof(R8Hook.Hook).Assembly.GetName().Version;
    return "hello from the game, R8Hook " + t;
  }
}
```

The game's process does not see the environment of the program that sends the command. To pass values to a snippet, write them to a file, and let the snippet read the file.
