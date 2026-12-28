# Noodle 0.3.0 verification

> This build predates the Noodle name. Its ZIP and test records retain the original internal names. Keep the extracted folder and filenames together as supplied. The launchers in this workspace use the [current version](../../../README.md).

Tested on Windows with Cities II **1.7.0f1 (1452.d68f) [6384.36357]**, Steam build 26983845, .NET SDK 8.0.421, .NET Framework 4.8 and the installed CSII postprocessor. All game tests used disposable Plains maps. Test copies went to a transient database and the workspace.

## Release and isolation

All five files in the Windows ZIP matched the files used in the [release inspection](#windows-release) byte for byte. The [SHA-256 list](checks/SHA256.txt) covers each file and the archive. The test assemblies are excluded.

After exit, the local Mods folder was empty and there was no pending launch instruction. The 38 local save files retained their paths, sizes and modification times. Checksums matched the original playset configuration, 13 mod settings files, all 2,354 recorded development package files and all 41 frozen project files. Cities II rewrote the order of sections in `Settings.coc` and `FallbackSettings.coc`. Comparing the sections independently found no changed values. Nothing was published or permanently installed.

## Results in the game

The right-hand run and left-hand run each built the main connection and nine additional exercises with a finite treasury. Noodle checked the road count and actual charge against the preview, followed individual lane links, queried the game's personal-car pathfinder and repeated the network checks after reload. All eight bookmarked previews and both camera views also passed without committing an edit.

The Development Playset batch ran on one launch with 14 packages. It started with a 208-cost ramp from A1 to B3 between two intact three-lane highways. Cancellation left all 283 initial road edges and the treasury unchanged. The same session then covered ten previews and views, nine more builds, the finite treasury and one in-process reload. The balance after all ten builds was 6,229,508, matching the sum of the quotes against the starting 6,236,664.

| Construction | RHT sections | RHT charge | Observed result |
| --- | ---: | ---: | --- |
| Three-lane S-curve | 5 | 624 | All three lanes continued in order. The LHT test used G3 easing and seven sections for 576. |
| Split | 15 | 1,356 | Three lanes became two through lanes and one exit. |
| Divide | 8 | 768 | Two lanes led out and two returned. |
| Move | 2 | 0 | Two edges were refitted, with both neighboring connections preserved. |
| Interior split | 14 | 760 | The original straight section became an entry, a narrower continuation and a descending ramp. |
| 4 → 1 → 3 | 5 | 208 | Both highways kept their through lanes. The slip road went from A1 to B3. |
| Loop | 10 | 384 | The 76 m turn joined two straight sections. |
| U-turn | 9 | 224 | The one-lane road joined opposing straights. Additional lanes shared the route. |
| Curved ends | 4 | 416 | Both lanes connected in order. |
| Bridge | 3 | 2,832 | A two-lane span crossed an existing highway. |

**Lane warnings matter.** The test U-turn and Divide layouts had other movements the game classified as unsafe. The panel reported them. Required movements had usable links. A full-width connection, a merge at an open end and a side ramp have different routing behavior. Noodle does not write permanent custom lane rules.

A separate process loaded the right-hand copy with **only the RoadCheck test reader**. It confirmed Noodle and Noodle.Core were absent and matched all **15 corridors** against the saved native curves, physical lane movements and car routes. The extra corridors include mainlines and both directions of Divide. This exercise covers the game's save stream and network regeneration. It does not exercise cloud sync, every third-party road type or a busy existing city.

## Driving checks

A test-only harness placed a real simulated personal car on the selected incoming lane, gave it a game route, ran the simulation and observed its current lane and distance. These are individual trips, with the approaches included in the distances.

| Layout | Measured trip | Result |
| --- | --- | --- |
| RHT side ramp | A1 → B3, 271.5 m, 229 frames | All six road edges in order |
| LHT sliding loop | A3 → B3, 690.9 m, 536 frames | All twelve road edges in order |

Neither test showed a reverse path, lost through lanes or unsafe junction movements. These tests do not measure traffic capacity, merging under load or congestion.

## Geometry

The table compares the regenerated centreline with the double-precision design at horizontal stations no more than 0.25 m apart. Values are sampled maxima. Controls are fitted in a small number of cubic Bézier segments. This approximates the design's continuity in game.

| Road | Length | Plan error | Height error | Heading error | Curvature error (m⁻¹) |
| --- | ---: | ---: | ---: | ---: | ---: |
| RHT clothoid | 213.751 m | 6.87 mm | 0.42 mm | 0.02625° | 0.0000539 |
| LHT eased | 214.584 m | 3.89 mm | 0.32 mm | 0.03140° | 0.0001268 |
| One-lane side ramp | 208.836 m | 0.10 mm | 0.00 mm | 0.00030° | 0.0000005 |
| Sliding right loop | 648.002 m | 1.60 mm | 0.01 mm | 0.00701° | 0.0000153 |
| Mirrored left loop | 648.002 m | 1.51 mm | 0.01 mm | 0.00717° | 0.0000153 |
| Eased right loop | 648.002 m | 9.42 mm | 0.01 mm | 0.05270° | 0.0001731 |
| Eased custom left loop | 648.002 m | 9.50 mm | 0.01 mm | 0.05279° | 0.0001731 |
| Same-direction return | 610.188 m | 14.98 mm | 0.06 mm | 0.07416° | 0.0002210 |

The two 127 m clothoid loops slid about 13.4 m on each approach. The right turn connected A3 to B3, and the mirrored left turn connected A1 to B1. Both retained all three through lanes on each mainline. The 80 m parallel return used about 21.6 m of movement at each end.

An early fit of the 127 m Eased turn placed the first intermediate node inside the mainline footprint. Cities II moved the joins in preview and Noodle blocked construction. The fit now reserves room for both road widths and adjusts the internal section lengths. The right turn used 12 sections and moved each pick by 13.7 m as shown in the panel. The built exit and merge matched the preview after reload.

With a narrower custom highway, Cities II also needed a minimum of 4 m on the ramp side of each junction. The mirrored Eased turn retained the custom one-lane road on all 12 sections, A1 to B1 and all three through lanes on both mainlines, with zero unsafe movements. The same checks passed after reload.

The 62 m loop with free ends moved each join 11.182 m. A had 26 m of available straight and B had 12 m. All eight sections, both shortened approaches and their opposite ends matched after reload. Maximum horizontal error was 2.22 mm across 316.346 m.

The Find fit exercise started on opposing parallel straights at 15 m. Stopping restored the starting radius. Exhausting the entire range at an invalid 11% grade preserved both picks and reported no fit. With the grade restored to zero, the first accepted U-turn used a 31 m radius and seven sections. The 201.100 m connection survived reload. The required A2 to B2 movement was clear of unsafe links.

## Crossing and lane warnings

A flyover and underpass used a 420 m connection with a road across its middle. The preview blocked the initial level crossing at 0 m. Changing the entry grade to +8% or −8% produced 15.46 m of vertical separation at the crossing. Cities II split the overpass into nine roads including five elevated sections. The underpass used eleven including three tunnel sections. The other highway stayed intact. Costs were 3,404 and 2,992. The structures and one-way car routes survived reload.

These two tests connected the open ends of two three-lane highways with one lane from A3 to B1. Cities II shared that road across all nine lane pairs. Only A2 to B2 had a path free of links marked unsafe. The panel correctly warned that a **required** turn was affected. Prefer a one-lane ramp along the facing edges of continuing highways to get a separate exit and merge.

## Selection and interface

### Windows release

The release check loaded the ordinary Noodle and Core assemblies alongside the independent test reader. It rejected test builds and verified the saved flyover's curves, directed lanes and personal-car route. The following manual checks took place in that same paused copy, with the normal release panel and no practice shortcuts.

1. I selected **1** and **Loop** before choosing two perpendicular straights. The [initial 51 m radius](images/Plains-Release-Limit-03.jpg) was too small for fixed ends.
2. **Find fit** found the [76 m loop](images/Plains-Release-Preview-03.jpg), 389.1 m long. [Right-click](images/Plains-Release-Back-03.jpg) removed B, leaving the tool, A, road type, turn and radius intact. Selecting B again restored the same preview.
3. **Build** produced [ten highway sections](images/Plains-Release-Built-03.jpg). The release log reports one Apply at the quoted 384. This copy had unlimited funds. The finite treasury tests are separate.
4. A 111.6 m merge from a three-lane open end onto that one-lane road showed [Review turn for A3](images/Plains-Release-Review-03.jpg). Clicking **−** on A changed the selected path to [Ready for A2](images/Plains-Release-Ready-03.jpg), with a warning about the *other* movements. **Close** discarded this second preview and left the loop intact.

The mouse controls worked. The test input driver could not demonstrate **Ctrl+Shift+R** or **Escape**. Both bindings registered in the test build, but simulated keyboard taps did not toggle the tool. Physical keyboard behavior remains unverified.

### Practice build

In hands-on practice, right-click removed B, then A, and left the one-lane road selected. I picked both outer lanes again, changed grade and tried a two-lane link that would cost a through lane. After the preview blocked that change I switched back to one lane without losing the picks and built the ramp. I also selected the loop example, inspected the comb and transition controls and built the loop. The unattended test independently checked that clearing the last pick and closing left no temporary roads, construction definitions, charge or changed highway snapshots.

- [Guide while aiming B](images/Plains-Guide-03.jpg)
- [One-lane preview](images/Plains-Ramp-03.jpg) and [finished ramp](images/Plains-Ramp-built-03.jpg)
- [Fixed loop](images/Plains-Loop-03.jpg) and [built turn](images/Plains-Loop-built-03.jpg)
- [Custom loop between continuing highways](images/Plains-Custom-Loop-03.jpg) and [the ten-section result](images/Plains-Custom-Loop-built-03.jpg) from the Development session
- [Split with a 4% climb and level exit](images/Plains-Split-03.jpg)

The Development Playset run used temporary copies of 14 enabled cached packages. Thirteen supplied code and the other supplied an asset. This included Network Tools 1.7.0, Road Builder 0.8.1, Move It 0.5.16, Anarchy 1.8.1, Skyve 1.4.1 and Unified Icon Library 1.0.15. I checked the custom road picker and Move controls in game. The custom one-lane highway yielded a five-section A1 to B3 slip road with a price of 208 and both mainlines intact on reload. Other mod interactions and custom prefabs can differ.

## Test a set of changes

Run [Test-Noodle.ps1](../../../tools/Test-Noodle.ps1) in PowerShell from the project root. It runs all four offline suites, records failures together and returns a failure code if any suite fails. The combined run took 11.8 s on this machine. It uses Node, .NET and the installed game assemblies. It works while Cities II is open and leaves the running game alone.

```powershell
.\tools\Test-Noodle.ps1
```

After a group of changes, use **one** of these options if the work needs a live check. Each runs the offline checks, builds Smoke, then starts Cities II once on a fresh unlocked map. Both the offline tests and build must succeed before launch. The in-game batch checks cancellation, a side ramp, all practice views, the other nine builds, costs, directed routes and one in-process reload. Steam must be running, Cities II closed and local Mods empty.

| Session | PowerShell |
| --- | --- |
| Stock | `.\tools\Test-Noodle.ps1 -Game` |
| Cached development packages | `.\tools\Test-Noodle.ps1 -Game -Development` |
| Left-hand traffic with easing | `.\tools\Test-Noodle.ps1 -Game -Left` |

For hands-on work, open [practice](../../../Play-Noodle.cmd) once and switch between **Examples** in the panel. Loaded C# assemblies stay in memory for the duration of that process. Group code changes before restarting. The separate driving, missing-mod and opposite traffic-side checks below are for changes that need those environments.

I checked the batch script with a stand-in for the game launcher. The default, invalid and failure cases invoked it zero times. The explicit development and left-hand cases invoked it once each. The combined development scenario itself ran in Cities II through `Start-Smoke.ps1`. I also checked the double-click wrapper's default and custom arguments with the stand-in. The interactive practice checks used the PowerShell launcher.

| Suite | Coverage |
| --- | --- |
| JavaScript | 6,528 tight-loop cases and 3,264 stress cases including 1,686 self-intersections |
| C# geometry | 16 reference designs, 561 stations including both sides of Divide, rejection of the self-crossing reference, 6,528 tight loops in the production solver, 600 mirrored turn checks, 96 node moves, 129 clearance cases and 12 Plains replays |
| Game adapters | 36 checks, including reversed roads, lane drops, curved lane halves, wrong direction, undoing picks, radius limits and hover isolation |
| UI | A simulated binding and React tree checks all four tools, road selection, controls, disabled states, plots and the shared cursor. The game checks cover rendering and pointer input. |

### Replaying game geometry offline

[Plains.json](../../../tests/Noodle.Tests/Plains.json) holds only the cubic control points of twelve constructed connectors. Each key matches a run in the verification logs. The source is the main route in `TestCity.routes`, with the two approach roads removed. Each row gives the four Bézier control points in metres along game X, negative game Z and height. Values are rounded to six decimal places. The original prototype fixtures are separate.

[PlainsReplay](../../../tests/Noodle.Tests/PlainsReplay.cs) solves the original layouts, applies the native cubic fitter and compares the result with the recorded roads at 20,806 stations. It approximates the flat pad's tiny height variations from the end handles. The comparison projects across the road at intervals up to 0.25 m and keeps the two ends fixed. Eleven cases matched within 0.6 mm horizontally. The earlier 610 m return had one 42 m entrance segment where the current fitter makes two. The new fit differed from the old road by up to 14.16 mm there. The replay checks that all fitted designs stay within 15 mm of their own reference and tests the undisturbed sections against a 2 mm replay limit. This comparison covers geometry only. It cannot certify the game's lane generation, vehicle behavior or construction costs.

### Individual diagnostics and earlier runs

The commands below record how specific results were obtained. Each `Start-Smoke` command starts another game process. Pick a single relevant case only when the combined checks leave a question open.

```powershell
dotnet build Noodle.Mod -c Smoke
dotnet build Noodle.Mod -c SaveCheck
dotnet build Noodle.Mod -c Release
```

| Diagnostic | Single launch |
| --- | --- |
| Right-hand through road and network suite | `.\tools\Start-Smoke.ps1 -Tour -Works -Finite -RoundTrip` |
| Left-hand through road and network suite | `.\tools\Start-Smoke.ps1 -Left -Eased -Tour -Works -Finite -RoundTrip` |
| Drive the side ramp | `.\tools\Start-Smoke.ps1 -Branch -Traffic -Flat` |
| Drive the loop in left-hand traffic | `.\tools\Start-Smoke.ps1 -Left -Branch -Slide -Radius 127 -Traffic -Flat` |
| Sliding right loop | `.\tools\Start-Smoke.ps1 -Branch -Slide -Radius 127 -Flat -RoundTrip` |
| Sliding left loop | `.\tools\Start-Smoke.ps1 -Branch -Slide -Radius 127 -Flat -Mirror -RoundTrip` |
| Eased loop | `.\tools\Start-Smoke.ps1 -Branch -Slide -Eased -Radius 127 -Examples -RoundTrip` |
| Same-direction return | `.\tools\Start-Smoke.ps1 -ReturnLoop -Slide -Ramp -Radius 80 -Flat -RoundTrip` |
| Find fit on a U-turn | `.\tools\Start-Smoke.ps1 -Hairpin -Ramp -Radius 15 -Scan -Examples -RoundTrip` |
| Flyover | `.\tools\Start-Smoke.ps1 -Flyover -Ramp -Examples -RoundTrip` |
| Underpass | `.\tools\Start-Smoke.ps1 -Underpass -Ramp -Examples -RoundTrip` |
| Slide on open ends | `.\tools\Start-Smoke.ps1 -Slide -Ramp -Radius 62 -Examples -RoundTrip` |
| Custom ramp | `.\tools\Start-Smoke.ps1 -Development -Branch -CustomRamp -Tour -RoundTrip` |
| Eased custom left loop | `.\tools\Start-Smoke.ps1 -Development -Branch -Slide -Eased -CustomRamp -Radius 127 -Flat -Mirror -RoundTrip` |
| Development suite | `.\tools\Start-Smoke.ps1 -Development -Branch -Tour -Works -Finite -RoundTrip` |

Each successful `-RoundTrip` creates a local `TestCity.bin` and `TestCity.routes` under the run directory printed by the launcher. The following commands refer to specific local copies made during verification. For a new test substitute the directory from your own matching run.

```powershell
.\tools\Start-Smoke.ps1 -CheckCopy .\artifacts\sessions\NoodleSmoke-4ffa9960c3014919b770cda14858a9e7\TestCity.bin
```

For the timed inspection of the release, use the flyover copy instead.

```powershell
.\tools\Start-Smoke.ps1 -WithRelease -Seconds 210 -CheckCopy .\artifacts\sessions\NoodleSmoke-f5564a95dbcb403e8e3962a04d3de8f1\TestCity.bin
```
