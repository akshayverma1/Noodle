# Noodle 0.4.0 verification

> This build predates the Noodle name. Its ZIP and test records retain the original internal names. Keep the extracted folder and filenames together as supplied. The launchers in this workspace use the [current version](../../../README.md).

Tested locally on the installed Windows Steam build of Cities: Skylines II 1.7.0f1 (6384.36357). The release includes the regular tool and UI. The practice map, automated builds and independent reader use separate build configurations.

[Play on the unlocked practice map](../../../Play-Noodle.cmd) · [Install the regular build](notes.md#practice-and-installation) · [Check the five release files](checks/SHA256.txt)

## Which lane receives the ramp?

The preview now uses the **replacement road at B**. The location of its new outside lane comes from the road composition, including the shoulder. The through road shifts half the difference in width so that its far edge remains fixed. The orange line follows the game's generated turn and receiving lane. Lane numbers start at 1 on the driver's left.

| Construction | Verified movements in driving order | Physical check |
| --- | --- | --- |
| One-lane right merge, 3 → 4 | Ramp into lane 4. Through lanes 1–3 stayed in 1–3. | Lane 4 was 8 m right of the original centreline. |
| One-lane left merge, 3 → 4 | Ramp into lane 1. Through lanes 1–3 moved to 2–4. | Lane 1 was 8 m left of the original centreline. |
| Five-lane right split | Lanes 1–4 continued as 1–4. Lane 5 took the exit. | Through centre shifted 2 m left. |
| Five-lane left split | Lanes 1–2 took the two-lane exit. Lanes 3–5 continued as 1–3. | Through centre shifted 4 m right. |
| Five-lane interior split | Lane 1 exited. Lanes 2–5 continued as 1–4. | Through centre shifted 2 m right. |

The right-hand traffic run measured 0.0000 m of drift at the retained edge in all five cases. The one-lane ramps each had only the intended receiving lane, with no unsafe turn on those paths. The personal-car paths measured 319.64 m and 315.57 m including the adjoining road sections. The reverse direction had no route. The checks ran again after saving to a temporary database and reloading. See the right-hand traffic log.

The left-hand traffic run repeated the same checks. A second test used a **two-lane ramp** from the left of a four-lane highway to the right of a three-lane highway. Exit lanes 1 and 2 reached lanes 4 and 5 respectively. The two remaining lanes at A and the three original lanes at B continued in order. Both through roads shifted 4 m to retain their far edges, with 0.0000 m of measured drift. The car route measured 324.21 m. There was no reverse path or unsafe turn on this route. The same movements survived reload.

## What ran together

Both runs used a new, paused Plains map with all milestones and tiles unlocked, finite cash and isolated copies of the 14 enabled development packages. They included Road Builder, Anarchy, Network Tools, Move It and Node Controller. Loaded assembly versions

1. **Cancel and build.** Cancelling the connector preserved the 283 road edges, treasury and both lane snapshots. Building it charged the quoted 208. The route started in lane 1 and ended in lane 3. The tour checked 10 buildable previews and two camera views without committing any of them.
2. **Network tools.** Nine builds covered an end split, a divide, a node move, an interior split, a slip road, a loop, a U-turn, curved approaches and a bridge over another highway. The tests compared the permanent edge count and cost to the preview, checked lane directions and queried the personal-car pathfinder.
3. **Editing.** The left-hand run added ten builds, including the five-lane and ramp cases above, a large automatic loop, a city street, a 6 m Road Builder highway and a narrow median. The right-hand run covered nine of these before the two-lane test was added. The tests checked the built geometry, through lanes and approach nodes again after reloading the temporary copy.

### Fit of the built curves

The left-hand test accepted manual loop radii of 81.25 m and 85 m. It built the second one. The measurements below compare the generated centreline with the mathematical design at intervals no greater than 0.25 m.

| Road | Length | Pieces | Maximum horizontal error | Maximum heading error |
| --- | ---: | ---: | ---: | ---: |
| Ramp | 208.836 m | 5 | 0.10 mm | 0.00080° |
| Loop | 449.669 m | 12 | 1.59 mm | 0.03971° |
| U-turn | 231.489 m | 9 | 1.76 mm | 0.01129° |
| Curved approaches | 200.685 m | 4 | 4.49 mm | 0.01820° |

### Where the game still refused a build

Noodle accepted and submitted a **0 m gap** for a five-lane interior split and a two-way divide. With the current game and mod settings, tapers of 72, 32 and 20 m produced native overlap or shape errors. The tests explicitly retried with 6 m of free space and both built. The normal tool keeps the typed gap until you change it. Anarchy was loaded, and the tests left its settings alone.

### Do the edges stay aligned beyond the junction?

The [recorded centreline curves](checks/TestCity.routes) preserve the control points of the built roads. The [alignment check](../../../tools/check-junctions.mjs) compares each through road with the original straight axis and the stock highway widths. It checks every cubic control point and allows for the change in the normal direction. This bounds the lateral shift along each entire section, including between the nodes. It measures the road footprint. Painted markings within the junction mesh may differ.

Across eight changes covering 924 m, the calculated bound was under 0.031 mm. At the five-to-four right split the retained left edge stayed in place for the full 148 m. The three exits had 72 m tapers and 76 m straight tails. The two free ends had 6.25 m gaps. The interior split had a 6 m gap. The original through road carried on for another 12 m beyond that exit.

The one-lane right merge met the target to within 0.25 mm. At each end of the two-lane ramp the centreline met the middle of the selected lane pair to within 0.25 mm. Cars checked the individual lanes separately. As a negative test I moved the ramp one lane inward in a copy of the recorded curves. The check rejected it. It also caught a displaced far end, a bowed through section and a curved tail in three other copies.

## Which lanes did the cars use?

The independent reader loaded the saved left-hand city **without Noodle or Noodle.Core**. It verified 54 routes against the archived curves, regenerated lanes and personal-car paths. It then placed eight game-selected cars in their starting lanes and supplied the paths from the game's own route search. The simulation drove them. The test inspected the actual lane on each road in order.

| Exit or merge | Lane at A → first lane across the junction | Distance driven to that lane |
| --- | --- | ---: |
| One-lane merge on the right | 1 → 4 of 4 | 277.2 m |
| One-lane merge on the left | 1 → 1 of 4 | 278.1 m |
| Two-lane merge on the right | 1 → 4 of 5 and 2 → 5 of 5 | 285.2 m and 285.7 m |
| Five-lane right exit | 5 → 1 of 1 | 118 m |
| Five-lane interior left exit | 1 → 1 of 1 | 50.6 m |
| Two-lane left exit | 1 → 1 of 2 and 2 → 2 of 2 | 109.4 m and 112.3 m |

An initial check followed the car in the second exit lane all the way to the last road section. It reported the wrong lane because the car changed from lane 2 to lane 1 at 159.6 m, after entering the branch correctly at 112.3 m. The corrected check inspects the first lane after the junction and records later changes separately. The same behavior appeared on the repeat run. The [original trips](../../../tests/Noodle.AdapterTests/Data/DrivenLanes.txt) now run offline, alongside tests that require a wrong first turn, a merge into lane 3 instead of lane 4 and a skipped section to fail.

## Hands-on checks

These previews are from paused, unlocked Plains sessions at 2560 × 1440. The driving checks used the permanent roads after reload.

1. **Choose a connector.** The [road picker](images/22-Connector-options.jpg) listed 66 roads. Five came from custom assets. The 6 m one-lane custom highway appeared next to the 8 m stock highway. Both were in Highways. Streets and two-way layouts were available in the same picker.
2. **Change the merge.** Compare [Keep](images/09-Keep-ramp.jpg) with a [balanced one-lane ramp](images/16-Balanced-merge.jpg). With Balance on, changing the connector to two lanes kept both picks and displayed [exit lanes 1–2 and merge lanes 4–5](images/23-Two-lane-balance.jpg). The preview showed both receiving lanes in orange. Build was available at 1,208.
3. **Drag a node.** Dragging the [Move handle](images/10-Move-before.jpg) and releasing left a [buildable refit](images/11-Move-released.jpg). Right-click first cleared the proposed position, then the node. The tool stayed open. Dragging the [unselected node](images/12-Node-pick.jpg) also produced a [buildable move in one gesture](images/13-Node-drag.jpg).
4. **Adjust the fork.** Dragging the gap on the [five-lane split](images/14-Five-lane-split.jpg) changed it [from 9 m to 14 m](images/15-Gap-drag.jpg). The taper stayed at 72 m and the parallel run at 76 m. Neither road turned away after the run.
5. **Set the slope.** Typing [2% and clicking away](images/21-Numeric-grade.jpg) on the 208.8 m ramp produced a 1.92 m rise and a −2% exit. On a separate ramp, [2.5%](images/17-Grade.jpg) and [2.39 m](images/18-Height.jpg) described the same shape after switching units.
6. **Fit a loop.** [Auto fit](images/19-Loop-auto.jpg) produced 76 m on the small example. Changing the shape and returning to Auto kept both picks. On the larger example the minimum calculated from the road ends was 384.437 m. Auto chose and built 385 m without manual input. The original approach curves and editable end nodes survived the reload.

The hands-on checks used a keyboard and pointer. Controller navigation, screen readers and alternative UI scale settings remain untested.

## Direct release inspection

A separate installation check used only the five release files, the independent test reader and the staged development packages. The reader opened a disposable copy in memory and paused the simulation. It checked that Noodle and Noodle.Core loaded once each and that the practice system was absent. All 54 saved routes passed.

- On the [reloaded map](images/24-Merges-built.jpg), the ramp into Northgate Highway continued into the new fourth lane on the right. The ramp into Florence Highway entered the new first lane on the left. [Closer view of Northgate](images/25-Merge-right.jpg)
- Selecting the end of the two-lane highway produced a [buildable 9 m split](images/26-Release-split.jpg). Typing 3 m changed the [preview while typing](images/27-Release-live-edit.jpg). The branch changed from 150 m to 148.6 m.
- With the slider at [0 m](images/28-Zero-gap.jpg), the game flagged the overlap. Increasing the gap to [1 m](images/29-One-metre-split.jpg) enabled Build. The [finished roads](images/30-One-metre-built.jpg) ran parallel after the taper. The treasury fell from 6,214,208 to 6,213,912, matching the quoted 296 for four sections. The disconnected-end icons mark the ends of the practice roads.

This run exposed a stale number when dragging a slider immediately after typing. The panel now ends the edit at the start of the drag. The [offline panel test](../../../tests/ui/test-panel.mjs) repeats the 9 m → 3 m → 0 m sequence, including a preview update after typing and a delayed loss of focus after the drag. It checks the displayed number both before and after the focus event. The final handoff fix was verified offline only.

### Final packaged build

With the regular release loaded on the [right-hand map at 1728 × 1084](images/31-Right-hand-release.jpg), the reader repeated all 47 saved route checks. Six cars crossed the intended junctions. At the right merge the car entered lane 4 of 4 at 277.2 m. At the left merge it entered lane 1 of 4 at 278.1 m. Neither made a lane change. The other four cars checked the single and two-lane exits. The game exited normally.

All five files in the Windows ZIP matched the files loaded in this last session byte for byte. The [SHA-256 list](checks/SHA256.txt) covers each file and the ZIP.

### Local files after the tests

The save list, sizes and modification times matched the baseline. All 41 original reference files and 2,354 existing cached mod files matched their original hashes. The mod settings and selected playset were unchanged. The game rewrote two settings files with the same values in a different order. The local Mods folder was empty again and there was no pending runOnce file. No build was published or left installed.

## Offline coverage

The combined report contains four suites. The default command runs them without starting Cities II.

| Suite | What it checks |
| --- | --- |
| Reference | The original browser prototype and frozen fixture output, including the tight-loop grids. |
| Panel | Named roads and filtering, live input, cancellation, half-step changes, sliders, hover profiles, lane controls, tooltips, all four modes and Examples under a simulated game UI. |
| Core | Curves against the fixtures, 6,528 tight loops, 354 fixed-radius fits near an existing end, 1,920 parallel forks, 96 node moves and 129 checks for crossings and clearance. The fork tests measure the preserved outer edge, gap, rise and straight tail. |
| Adapter | Lane picking, open and interior joins, retained selections, loop fitting, grade and height editing, 3,060 junctions against the installed game math library, and replays of eight recorded car trips. Wrong turns and missed sections must fail. |

Replaying 12 earlier in-game builds against 20,806 sample points found a maximum horizontal difference of 14.2 mm and a maximum height difference of 0.13 mm. These are comparisons to recorded roads. The in-game test also checks which lanes the game actually connects.

The three-way junction test includes 307 points where cutting the same curve two ways gave slightly different floating-point positions. Both pieces and the ramp now reference a single junction coordinate. The visible mouth of the added lane can sit off the original axis without creating a disconnected node.

## Repeat the checks

Run from the project directory in PowerShell on the development PC. Steam needs to be open for the game checks.

| Scope | Command |
| --- | --- |
| All four offline suites | `.\tools\Test-Noodle.ps1` |
| Check the saved junctions offline | `node tools/check-junctions.mjs docs/releases/0.4.0/checks/TestCity.routes` |
| Right-hand game batch | `.\tools\Test-Noodle.ps1 -Game -Development` |
| Left-hand game batch with easing | `.\tools\Test-Noodle.ps1 -Game -Development -Left` |
| Compile regular release | `dotnet build Noodle.Mod -c Release` |
| Compile independent reader | `dotnet build Noodle.Mod -c SaveCheck` |

The game switch adds one launch only after all offline checks pass. The combined test runs the tour, construction, lane and price checks, and a save and reload in the same process. The launcher now also checks the exported curves after the game closes. The recorded runs here included a pause for manual checks and used standard clothoids on both maps. [Earlier eased and crossing checks](../0.3.0/verification.md) cover the previous release.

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

These are individual trips on a flat, mostly empty test site. Traffic capacity, congestion and existing complex interchanges remain untested. Road Builder support was exercised with one installed custom highway. Other widths, shoulders, asymmetric roads, upgrades and mod combinations can produce different junctions. Noodle keeps native construction checks and blocks a plan that cannot establish the selected lane path. There is no undo after Build.
