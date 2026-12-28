# Noodle 0.3.0 for Cities: Skylines II

> This build predates the Noodle name. Its ZIP and test records retain the original internal names. Keep the extracted folder and filenames together as supplied. The launchers in this workspace use the [current version](../../../README.md).

Windows release · [Built ramp](images/Plains-Ramp-built-03.jpg) · [Loop](images/Plains-Release-Preview-03.jpg) · [Test results](verification.md)

Connect highways with a one-lane ramp, make a loop between straights, drop a lane, separate carriageways or move a highway node. Noodle previews ordinary game roads and checks the resulting lane connections before enabling **Build**.

![Noodle preview of a one-lane ramp between two three-lane highways on Plains](images/Plains-Ramp-03.jpg)

## Try the unlocked practice map

Close Cities II and leave Steam running. On this PC, double-click [Play-Noodle.cmd](../../../Play-Noodle.cmd) in File Explorer. You can also start practice in PowerShell from the Noodle folder.

```powershell
.\Play-Noodle.ps1
```

Wait for **PREVIEW**. The first exercise starts with two intact three-lane highways and a one-lane ramp ready to inspect. Toggle **Comb**, change **Entry grade** by one step or hover over a profile. Click **Build** to commit the preview. The open ends of the practice highways deliberately lead nowhere.

**Examples** opens eight additional previews and two camera views. Try **4 → 1 → 3 ramp**, **Loop**, **U-turn**, **Curved ends**, **Bridge**, **Split**, **Divide** and **Move**. **Highways 1–5** shows the stock road widths side by side. **Centre** returns to the starting area. A visit clears the current picks. Restart practice for fresh copies of roads you already built.

| To start with | Run |
| --- | --- |
| Three-lane through road | `.\Play-Noodle.ps1 -Through` |
| Loop between perpendicular straights | `.\Play-Noodle.ps1 -Loop` |
| Loop with sliding highway exits | `.\Play-Noodle.ps1 -Branch -Loop` |
| Mirrored left turn | `.\Play-Noodle.ps1 -Branch -Loop -Mirror` |
| Opposing parallel directions | `.\Play-Noodle.ps1 -Hairpin` |
| Same-direction return | `.\Play-Noodle.ps1 -ReturnLoop -Slide -Radius 80` |
| Elevated or underground crossing | `.\Play-Noodle.ps1 -Flyover` or `.\Play-Noodle.ps1 -Underpass` |
| Left-hand traffic with G3 easing | `.\Play-Noodle.ps1 -Left -Eased` |
| Cached Development Playset with a custom ramp | `.\Play-Noodle.ps1 -Development -CustomRamp` |

The launcher creates a fresh, paused Plains map with all milestones and tiles unlocked, unlimited money, a level test area and prepared highways. Add `-Finite` for a budget. It suspends autosave for the practice session and starts with audio and the subscription database off. Use only the practice map during this run. Quit Cities II normally without saving and keep PowerShell open until the temporary files return to the workspace. There is no timer unless you specify `-Seconds`.

Practice requires an empty local Mods folder and uses the installed CSII toolchain to build its separate Smoke configuration when needed. With `-Development` the launcher reads the cached Development Playset and stages disposable local copies of its enabled packages. The active Skyve selection stays in place.

For development, run `.\tools\Test-Noodle.ps1` from this folder. It checks the solver, the panel, the game adapters and twelve recorded Plains roads without starting or closing the game. Add `-Game -Development` when a set of changes is ready for a [single in-game batch](verification.md#test-a-set-of-changes).

## Build a ramp from scratch

1. Open **Noodle** in the upper left. In **Connect**, choose **1** under **Build with**. Buttons **1–5** select unlocked one-way highway widths. Compatible custom highways appear below them. You can change the road type at any time while editing.
2. Click an outside lane on highway A, on the side facing the gap. Follow the white arrows. Lane 1 is the driver's left in either traffic system. Cyan marks A and amber marks B.
3. Aim at the outside lane of highway B. A dashed guide shows a possible alignment. Click to request a native preview. For a ramp that leaves or joins a continuing highway, pick along the road and allow space on **both** sides of the pick. The tool reports the required distance from junctions.
4. Use **−** and **+** on either lane row to change it without picking the roads again. Inspect the green route, full road footprint, grade, price and any warnings. **Ready** means the requested route and the game checks passed. **Review turn** means the game permits construction but marks a required movement unsafe. Try another lane or a side ramp. Cities II generates the lane links and can allow additional movements.
5. Choose **Build**. This creates ordinary, paid roads. **Right-click** in the city or use **Back** to undo the most recent *pick* before building. B clears first, then A. With no picks left, another right-click exits. **Close** exits in one step. A completed build has no Noodle undo.

The keyboard bindings are **Ctrl+Shift+R** to toggle and **Escape** to close. They still need a physical keyboard check. The on-screen controls and right-click worked in the [release test](verification.md#windows-release).

For a full-width connection choose **Match A**, pick A's open exit and B's open entrance and match lane numbers. Picks within 8 m of a free end snap to it. Changing the preview lane does not force a lane change on the finished highway. Different widths at open ends can produce shared merges. For a dedicated slip road, start along the outer lanes of both highways and choose **1**.

## Shape the connection

- **Clothoid** uses transition spirals with linearly changing curvature. **G2** describes matching position, direction and signed curvature at a join. **Advanced → Eased** uses a cubic curvature law for a **G3** transition that also matches the rate of change of curvature. The native road is a fitted set of cubic Bézier curves.
- **Bend** offsets the middle by 2 m per step. **Straight** follows the chord and requires nearly aligned approaches to build.
- **Loop** can be selected **before picking B** to allow a destination behind you. Choose **Left** or **Right**. The tool distinguishes a loop, a U-turn between opposing directions and a return between parallel directions. The circular turn has an entry and exit spiral. Adjust their length under **Advanced**.
- **Fixed** preserves the contacts. **Slide on lanes** can move an eligible contact along its straight section. The panel reports the movement and available length at A and B. A free end can shorten. An interior pick moves along the road, keeping its far ends. Shared junctions stay in place.
- **Radius** covers 15–150 m. The geometric limit depends on the layout. **Find fit** tests whole metres in ascending order against the game preview. It stops at the first accepted radius and leaves **Build** to you. **Stop** restores your starting radius. If no fit works, Noodle shows the tested range and restores your picks and radius. Try changing the turn direction, moving a pick or choosing a narrower road.
- **Entry grade** changes in 0.5 percentage points and **Midpoint height** in metres. A central 16% transition blends the two grades. **Profiles** links elevation, signed curvature and a shared distance marker on the road. Pink comb teeth show the side and strength of each turn.

![Custom one-lane loop with sliding joins and curvature comb](images/Plains-Custom-Loop-03.jpg)

See the [built interchange](images/Plains-Custom-Loop-built-03.jpg) or compare the [fixed loop on two open ends](images/Plains-Loop-03.jpg).

## Split, Divide and Move

| Tool | First pick | Adjustments |
| --- | --- | --- |
| **Split** | Open exit of a one-way highway with two or more lanes, or a plain straight section with at least 40 m on either side | Drop the left or right lane onto a parallel ramp. Choose the gap, run, grade, forward and side reach. Hold the grade or flatten after the run. |
| **Divide** | Open end of a two-way highway | Separate the opposing directions onto one-way highways. The tool follows the traffic side and lane counts. Set the transition length, gap and grade. |
| **Move** | Join between two matching highway sections | Click a new position within 150 m. Fine-tune the offset and height. The two neighboring curves are refitted with the far ends held in place. **Back** returns to placement. |

![Split preview of a three-lane highway with a parallel climbing exit ramp](images/Plains-Split-03.jpg)

## Use the release

Close Cities II. Extract the release ZIP and copy the enclosed folder into `$env:CSII_LOCALMODSPATH`. Keep only one copy installed. Local mods can load across playsets. Start with a disposable city or a copy. To remove it, close the game and move the installed folder outside Mods. The release has no practice setup, automatic building, timer, unlock override or save checker.

Noodle targets ordinary highways. Connect accepts one-way roads. Some structures, upgrades, fixed roads, owned sections, complex junctions and lane drops are ineligible. Connect checks lengths of 32–1,500 m, grades within ±10%, a minimum radius of 15 m or 1.5 road widths, whichever is greater, the selected prefab's elevation range and at least 8 m of vertical separation at road and track centreline crossings. The game's validation must be enabled. Unsupported geometry, loss of a required lane, unwanted changes to other roads or buildings and insufficient funds block construction.

The [verification notes](verification.md) include the tested game build, exact commands, measured errors, driving tests, limits and save checks. Modded road types still need their own providers when loading a city.

[Original prototype](../../../prototype/Noodle.html) · [Porting goals](../../research/porting.md) · [Network Tools comparison](../../research/network-tools.md) · [0.2 release notes](../0.2.0/notes.md) · [0.1 preview](../0.1.0/notes.md)
