# Noodle 0.5.0 verification

> This build predates the Noodle name. Its ZIP and test records retain the original internal names. Keep the extracted folder and filenames together as supplied. The launchers in this workspace use the [current version](../../../README.md).

Tested locally with the installed Windows Steam build of Cities: Skylines II 1.7.0f1 (6384.36357). The practice map and its tests are separate from the five files in the ordinary release.

[Practice map](../../../Play-Noodle.cmd) · [Development Playset](../../../Play-Development.cmd) · [How to use the tools](notes.md) · [Release checksums](checks/SHA256.txt) · [Repeat the tests](#repeat-the-checks)

## How straight are the surviving lanes?

The earlier 3 → 2 junction kept both roads centred. Traffic reached the intended lanes, but the two through lanes shifted sideways by 2 m. [Before the correction](images/36-Lane-change-built.jpg) · [Preview with alignment](images/38-Align.jpg) · [Built and reloaded](images/39-Aligned-lanes-built.jpg)

**Align A** and **Align B** use the actual car-lane positions on the two roads. They align the through lane opposite the ramp and account for an existing offset. The wider road stays put. On the test highways, the narrower one moved 2 m for a one-lane change and 4 m for two. With the far end connected, the near end moved 2 m and the far node, its tangent and the next road stayed put. The player can switch each correction off independently.

Three separate checks covered different failure modes.

- **Car paths through the junction.** The game rebuilt the edge and node lanes. The test followed the connected lane curves through the junction and measured lateral displacement at every Bézier control point. The largest displacement at the four ends of the two mirrored 3 ↔ 2 connections was **1.221 mm** on both maps. The same check covered both sections of the five-lane splits.
- **Saved road shapes.** A [separate reader](../../../tools/check-junctions.mjs) checked the geometry in both archives of 92 routes. [Right-hand roads](../../../tests/Noodle.AdapterTests/Data/Plains-0.5.routes) · [Left-hand roads](checks/Plains-left.routes). Across ten retained roads at existing lane changes, the largest difference from the target control positions was 0.7324 mm. Running that check on the earlier centred junction caught the 2 m jog. Nine new splits or lane changes covered 1,024 m with a maximum calculated edge deviation of 0.0305 mm. Right-hand measurements · Left-hand measurements
- **Traffic.** The independent reload checked which physical lanes the cars actually used. See [Driving the saved roads](#driving-the-saved-roads).

These measurements describe lane paths and road edges. Cities II draws the painted lines and the shoulder inside each junction.

## Draw

[Edited preview](images/37-Draw.jpg) · [Game construction tests](../../../tests/game/DrawSmoke.cs)

Draw uses the same points for the drawing guide, review and construction. Review checks the game's temporary road and price. Only **Build** commits it. The table compares samples along the full design against the game's permanent roads on the right-hand map.

| Road | Length | Built sections | Greatest sampled difference |
| --- | ---: | ---: | ---: |
| Four points, edited and eased, 1.2 m rise | 359.62 m | 7 | 6.291 mm |
| Snapped to two open ends | 302.58 m | 6 | 0.850 mm |
| Reversed one-way straight | 254.00 m | 3 | 0.748 mm |
| Two-way road with two lanes each way | 246.09 m | 4 | 0.745 mm |
| Custom one-lane Road Builder highway | 288.86 m | 4 | 0.850 mm |

The saved roads passed through the requested points in order. Both lanes continued in order on the snapped road. The two-way road had a personal-car route in each direction. The game flagged additional turns there as unsafe. Both tested through movements had safe paths.

## Loops

[Over](images/32-Loop-over.jpg) · [Under](images/35-Parallel-loop.jpg)

The route reader sampled the interiors of the saved connector curves, excluding both approaches. Each of the three loops crossed its own path once. The returning road passed **12 m above** the entry on the opposing straights, **12 m below** the entry on parallel straights and 12 m above it on the large automatic fit. The game produced distinct nodes on the two levels.

The first automatic fit at 95 m left 4.8 m of clearance at a neighbouring road. Noodle found an 85 m radius with the same two picks. The manual test also accepted 81.25 m. The check for an inside edge folding over depends on the width of the road.

## Construction on Plains

The right-hand run and left-hand run each used a fresh unlocked map with a limited treasury. The practice tour, edits, construction and first reload shared a single game process on each map. Both runs staged temporary copies of the same 14 cached development packages. Right-hand versions · Left-hand versions

- **Cancellation.** Back removed B, then A, keeping the tool and shape. Cancelling the preview left the same 291 road edges, both lane snapshots and the same balance. The practice tour tested 13 buildable examples and two camera views without placing roads.
- **Building.** Each batch set up the approaches in two operations and made 32 road edits. These included Move at zero cost, parallel splits from an end and from the middle, a divided road, ramps, loops, a bridge, a city road and a custom connector. Each of the 34 quotes matched the corresponding construction charge. From a starting balance of 6,250,000, each batch finished construction with 6,190,892. After reloading the temporary copy, the checks found the same routes and repeated the lane tests on the regenerated network.
- **Outside lanes.** The new right merge into a three-lane road used lane 4. Its mirror used lane 1. Both contacts were 8 m off the original axis. A two-lane ramp took lanes 1 and 2 from the left of four lanes and joined lanes 4 and 5 on the right. The five-lane splits retained four lanes on the left or three on the right. The outer edge stayed straight through the taper and the parallel run.
- **Zero gap.** Noodle kept the entered 0 m value. Cities II rejected the touching surfaces on the interior split and divided road at 72, 32 and 20 m tapers. The test then explicitly set 6 m so the other checks could continue. The player controls this value in normal use. There is no silent adjustment.
- **Mouse input.** I placed and reviewed a draft, clicked Extend, and edited the draft again. On the left-hand map, clicking the last point opened [Review](images/41-Draw-review.jpg), right-click took a three-point road back to two points, and double-clicking a new end opened Review with a new price. An automated Return keypress did not reach the tool in game. Use the mouse or **Finish**. The left-hand run included 16 successful lane picks from the grass. The final panel shortens the Eased label and describes the verified mouse gesture in the Finish tooltip.

## Driving the saved roads

[Compare all 38 trips](checks/Driving.csv) · Right-hand reload · Left-hand reload · [Junctions after reload](images/42-Reloaded-ramps.jpg)

The independent reader reopened two disposable cities in separate game processes. On the right-hand map it verified that the regular release and Core loaded once each. On the left-hand map it verified that both assemblies were absent. The same 14 cached packages, including Road Builder, supplied the custom roads in both runs.

All **92 routes per map** matched their saved curves, physical lane graph and car paths. The default three-lane split mirrored as intended. Its branch used A3 in right-hand traffic and A1 in left-hand traffic. The other two lanes continued in order. The reader then followed **19 simulated cars on each map**. For these 19 exercises, the starting and receiving lanes, number of road sections and lane-change counts agreed across the two runs.

| Movement | Observed result |
| --- | --- |
| Existing tapers | A1 → B3 and A3 → B1 on the mirrored ramps. A road ending at a shared far junction kept its neighbour and carried a car over all six sections. |
| New lanes | The single-lane ramps joined B4 and B1 on opposite sides. A two-lane exit from A1 and A2 reached B4 and B5 in order. |
| Two existing lanes ending | A1 → B3 and A2 → B4. Both cars followed all six sections. |
| Five-lane splits | The outer lane and each of the two exit lanes led to the intended branch. One car changed lanes later, after entering the correct branch lane. |
| Draw with snapped ends | A1 → B1 through eight sections including the existing roads, with no lane change. |
| Crossover loops | 25 sections in order over the entry and 26 under it. Neither car jumped between the crossing levels. |

The [offline traces](../../../tests/Noodle.AdapterTests/Data/DrivenLanes.txt) keep one recording for each of the 19 exercises. They include eight earlier trips with Noodle absent, nine from a previous left-hand reload, and two from this right-hand run. [Earlier results for 0.4](../0.4.0/verification.md) cover the original split and merge tests.

### Building with the release panel

After the right-hand drives, I selected **Draw** in the normal release, snapped to the aligned two-lane section and double-clicked a new end. The [91.1 m preview](images/40-Release-Draw.jpg) showed a price of 176. Clicking Build took the paused balance from 6,190,857 to 6,190,681. Draw returned to zero points. The [new section](images/43-Release-Draw-built.jpg) remained after [closing the panel](images/44-Release-extension.jpg). This last manual edit was confined to the temporary copy.

## Offline coverage

All five suites passed in 14.4 seconds without opening the game.

| Suite | What it checks |
| --- | --- |
| Reference | The frozen prototype, its interactions and all 17 reference projects. |
| Panel | Road filters, typed values and sliders, cancellation, grade steps, road choices, profiles, tooltips, all five tools and the practice examples. The panel harness checks controls and commands. It cannot establish which keys Unity delivers. |
| Saved geometry | The recorded edges, lane offsets, Draw points and deck order. In-memory copies with a centred 3 → 2 taper, a flat crossing or a displaced middle point must fail. |
| Core | 96 crossing loop fits, 1,920 parallel forks, 96 node moves and 129 checks for crossings, clearance or tangency. The old 6,528 tight-loop cases run against a test-only implementation. The game tool has no U-turn option. |
| Adapter | 480 snaps to lane changes, 1,440 approaches from outside the road, 640 alignment cases, 3,060 three-way cuts, direction, dragging, Back, grade and height edits, Draw and traffic. |

Replaying 11 earlier Plains roads at 20,000 stations gave a maximum horizontal difference of 14.161 mm and a maximum height difference of 0.125 mm. Separate tests verify that the first movement into the wrong lane fails even when a car corrects it later, as does a shortcut between loop levels or a lane swap at the far end of a drawn road.

## Release and local files

The Release, Smoke and SaveCheck configurations compiled with no warnings or errors. All five files in the Windows zip matched the copies used in the final release inspection byte for byte. The practice setup and independent reader stay outside the zip.

Both construction batches and the two independent checks exited normally. The launcher returned the temporary packages to the workspace and the local Mods folder was empty. There were no changes to the local saves list, file sizes or modification times, the selected playset, existing mod settings or the 41 reference files. Cities II rewrote Settings.coc and FallbackSettings.coc with the same setting groups in a different order. No permanent installation or publishing took place.

## Repeat the checks

Run from the project directory in PowerShell on the development PC. Steam needs to be open for the game checks.

| Scope | Command |
| --- | --- |
| All five offline suites | `.\tools\Test-Noodle.ps1` |
| Check the saved junctions offline | `node tools/check-junctions.mjs Noodle.AdapterTests/Data/Plains-0.5.routes --aligned --draw --tapers --crossings --regressions` |
| Right-hand game batch | `.\tools\Test-Noodle.ps1 -Game -Development` |
| Left-hand game batch with easing | `.\tools\Test-Noodle.ps1 -Game -Development -Left` |
| Compile regular release | `dotnet build Noodle.Mod -c Release` |
| Compile independent reader | `dotnet build Noodle.Mod -c SaveCheck` |

The development shortcut passed the correct flag to a local test substitute from a path containing spaces. The combined game runs used the development option directly.

The game switch adds one launch only after all offline checks pass. The combined test runs the tour, construction, lane and price checks, and a save and reload in the same process. The launcher checks the exported curves after the game closes. The right-hand run used standard clothoids by default. The left-hand run enabled easing for the initial connector. Both included a pause for manual checks.

An independent reload needs its own process to check which assemblies are present. Compile the independent reader first. The following selects the newest scratch copy from a completed development batch. Keep the adjacent `.routes` and `Development.json` files with that copy. Use the same development packages and versions.

```powershell
$copy = Get-ChildItem -Path '.\artifacts\sessions\NoodleSmoke-*\TestCity.bin' -File |
    Sort-Object LastWriteTimeUtc -Descending |
    Where-Object {
        $dir = $_.DirectoryName
        (Test-Path -LiteralPath "$dir\TestCity.routes") -and
        (Test-Path -LiteralPath "$dir\Development.json") -and
        (Select-String -LiteralPath "$dir\Noodle.log" -SimpleMatch 'PASS all editor exercises after reload' -Quiet)
    } | Select-Object -First 1 -ExpandProperty FullName
if (!$copy) { throw 'Run a combined development batch first.' }
```

Choose one check. Each command starts the game once. The second requires the Release build and leaves the city open briefly after checking the routes.

| Scope | Command |
| --- | --- |
| Reload and drive with both Noodle assemblies absent | `.\tools\Start-Smoke.ps1 -Development -CheckCopy $copy -DriveJunctions` |
| Reload and drive with the regular release | `.\tools\Start-Smoke.ps1 -Development -CheckCopy $copy -DriveJunctions -WithRelease -Seconds 180` |

The driving test spawns cars only after verifying the scratch copy. The launcher never writes back to that copy. Ordinary practice has no time limit.

## Limits

These are individual trips on a flat, mostly empty test site. Traffic capacity, congestion and existing complex interchanges remain untested. Road Builder support was exercised with one installed custom highway. Other widths, shoulders, asymmetric roads, upgrades and mod combinations can produce different junctions. Draw snaps to open ends. Use Connect for lane changes and mid-road branches. Noodle keeps native construction checks and blocks a plan that cannot establish the selected lane path. There is no undo after Build.
