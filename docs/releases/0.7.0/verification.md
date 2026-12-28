# Noodle 0.7.0 verification

> These notes cover an earlier release. See the [current Noodle guide](../../../README.md) and [latest tests](../../testing.md).

Windows build · [Player guide](../../../README.md) · [Interface review](panel-review.md) · [Selected game results](checks/Checks.txt)

Tested on the installed Steam version of Cities: Skylines II for Windows, 1.7.0f1 (6384.36357). The final practice batch used a fresh Plains map with right-hand traffic, milestones and tiles unlocked, and a finite budget. Both tests used local copies of the 14 cached Development packages, including Anarchy 1.8.1, Road Builder 0.8.1 and Network Tools 1.7.0. The release check opened the saved map with a separate verifier and the regular Noodle assemblies.

| Test | Observed result |
| --- | --- |
| Practice tour | 22 buildable examples and two camera views. Cancellation left the city and funds intact. All five stock one-way highway sizes unlocked. |
| [Construction and pricing](checks/Quotes.csv) | 61 operations including the test site, each charged the quoted amount. Total ₡113,098. |
| Reload | All 140 archived road checks matched the saved curves, lane connections and game routes. |
| [Driven routes](checks/Drives.csv) | 40 of 40 cars reached the intended lanes in the required order. |
| [Train paths](checks/TrainPaths.csv) | Both directions passed on all four rail alignments after reload. |
| [Loop changes](checks/LoopPreviews.csv) | 27 buildable previews, one deliberate rejection of a filled crossing. Returning to 8.75 m restored the open span. |
| Independent build | Under at 53 m radius. All 24 sections and the ₡3,720 charge matched the preview. The existing 749 roads retained their curves. |
| Slope | Five layouts, 49 sections. The original horizontal curves and section counts survived preview, build and reload. |

## Slope, bridges and tunnels

The grade tests compare the original and edited road curves. They also check for persistent preview markers, verify track continuity at each joint and inspect the game’s actual bridge and tunnel components.

- [Fixed ends](images/56-slope-fixed-ends.jpg) kept both end positions and the bends of a 12-section highway. The road in the background is the uneven approach. The foreground shows the crossing test.
- [Highway over double track](images/57-clear-rail-bridge.jpg) tested a level bridge at 8.75 m. The deliberately obstructed starting layout had a support intruding 7.50 m into the railway corridor. The edited layout had an open span. The nearest support was 40.50 m clear in preview, after building and after reloading. The margin uses the post’s oriented bounds and the width of the lower section. It is a horizontal measurement.
- At 8.50 m above the track, Noodle blocked construction without Anarchy and displayed a rail-specific warning with Anarchy. At 8.75 m the warning cleared. For a crest or dip, rise is relative to the start. An 8.75 m rise does not always give 8.75 m over the railway.
- [Road tunnel under the railway](images/52-built-road-tunnel.jpg) and [rail tunnel under a road](images/54-built-rail-tunnel.jpg) both had 17.50 m of separation. Both could be selected underground. The figure is a test depth.
- [Open rail grade](images/53-built-rail-slope.jpg) used a 2.5% grade with the picks reversed and B held. A separate check used the game’s track-only pathfinder through the grade, into and out of the tunnel, under the road bridge and over the road tunnel. Each route had to visit every section in order. No rolling stock was spawned.

## What changed at the crossing

The installed highway prefab reports a 4 m elevation limit and an 8 m deck threshold. Rounding up to the smallest supported step of 1.25 m gives **8.75 m**. A hand-entered 8.25 m also produced an open bridge in the 53 m test. The distinction matters because the user can enter a value between steps. The mod checks the actual crossing and can reject a solid wall even when Anarchy is enabled.

1. The 7.50 m preview of the two-lane Under loop produced raised sides at the crossing. Build was unavailable. Sending a build request left the balance unchanged.
2. The same picks gave an elevated section with no raised sides at 8.75 m. In both the preview and the finished road the closest support was 9.44 m outside the edge of the lower loop section.
3. The test changed the radius, direction, deck order, clearance, rise and slide setting. At the calculated limit, a second decrease kept the radius and the preview. Stepping back removed B, then A. Dismissal preserved the treasury and all 749 original curves.
4. The [finished Under loop](images/59-release-under.jpg) crossed itself once. The entry was 8.750 m above the return. Four of its 24 sections were elevated. Both lanes routed through and there was no return route against traffic.

The last test deliberately ran across other roads with Anarchy enabled. A separate crossing with an existing road had 0 m clearance. The picture shows the resulting overlap. The deck height measures the loop’s crossing with itself. It does not lift every incidental crossing along the rest of the route.

The five practice loops also passed after reload. Over, Under, the large loop, the straight-entry loop and the sliding loop each crossed once, with 8.75 m of separation. Each crossing had an elevated upper span without raised sides. The smallest measured horizontal pillar margin was 8.50 m.

## Junctions and editing

- The right on-ramp reached lane 5 of 5. The left on-ramp reached lane 1 of 3. The [lane drop](images/29-built-lane-drop.jpg) and [lane gain](images/30-built-lane-gain.jpg) continued the disappearing or new lanes. The one recorded lateral change in 40 drives occurred after the car took the correct lane at a two-lane exit.
- The saved [5 → 4 split](images/33-built-five-lanes.jpg) kept the opposite edge aligned. Across nine checks covering 1,024 m the largest measured outer-edge deviation was 0.0305 mm. The ten retained roads at existing lane transitions had at most 0.7324 mm of control-point drift.
- The ten tested exit and entry tangents were within 2° of the main road. The eight ramp configurations included a flat mouth, a straight run and an eased change in height. [The paint on a shared exit](images/32-built-graded-exit.jpg) still has a small crossing of shoulder lines. Other splits have short blank line ends. The measured lane positions describe vehicle paths. The game generates the paint separately.
- Move Together and Smooth each preserved eight sections, with maximum tangent changes at the joins of 0.0007° and 0.0004° respectively. Both parallel and angled merges passed the shared-end alignment checks. Cars drove in both directions.
- Draw covered edited waypoints, snapped ends, a reversed one-way road, two-way traffic, a custom one-lane highway and a [closed ten-section drawing](images/35-built-ring.jpg). The game also built a connector with the custom highway.

## Loop fit and radius limits

The loop first checks the intersection of the directions of the two picks. Where that gives a usable crossing, both legs can meet it without an extra turn. Two parallel roads have no such intersection. The solver then compares approach directions and lengths, prioritizing balanced bends, room for the two decks and manageable grades. There is no single radius dictated by the picks. Auto starts with one computed from the road width and span. A drag keeps the same crossing and changes the round part of the loop.

The lower stop depends on the inside edge of the chosen road and the projected width of the road beneath it at the crossing angle. The offline sweep used **12 m** separation for continuity with the earlier stress test. On 38,000 starting layouts it fitted 37,982. All 455,784 changes towards the lower stop kept a crossing, sufficient deck width and a fit to game curves. The short sweep fitted 5,997 of 6,000 with 35,982 successful changes.

In the 18 missed layouts, the ends were at most 23.85 m apart. Thirteen were closer than a road width. In each case, the two directions met too close to at least one end to fit the whole width of a straight crossing. The tested alternatives could not fit either. Other curve families may handle some of these layouts.

I replayed these same 18 layouts in the adapter with **Allow slide** at 8.75 m and 12 m. I supplied up to 60 m on each straight approach and zero on curved approaches. All 36 fitted and retained the joins at the lower radius stop. This checks the geometry and fit to game curves offline. How much room is available to slide in a city depends on the actual roads.

## Coverage and limits

- The [six offline suites and both sweeps](checks/Offline.txt) cover the prototype, panel, two saved geometry sets, C# geometry and the game adapter. Cases include 17 original projects, 6,528 tight loops, 1,920 parallel forks, 4,540 Slope checks, moving nearby nodes, reshaping existing streets and deliberate misrouting and clearance errors. The saved curves and lane samples are in [Plains-0.7.routes](../../../tests/Noodle.AdapterTests/Data/Plains-0.7.routes) and [DrivenLanes-0.7.txt](../../../tests/Noodle.AdapterTests/Data/DrivenLanes-0.7.txt).
- The [panel review](panel-review.md) shows the progression from HTML to the game. Clicking the launcher, changing tools, adding a level run, closing and reopening a draft, and opening Help worked in game. Automated Escape and Ctrl + Shift + R did not trigger their actions. Escape also failed to open the game menu with Noodle closed. The keyboard shortcuts, bracket keys and text-entry shortcuts still need a physical keyboard check.
- The car checks used individual trips on a mostly flat test site. They do not measure capacity or traffic at busy interchanges. Rail coverage used double train tracks. Subway, tram and running passenger or freight services remain untested. This build’s final batch used right-hand traffic. It tested left and right ramps, one custom highway and the installed development packages.
- Anarchy was enabled automatically and its original state returned on close. Anarchy can permit unwanted overlaps. Some vehicles may clip. Construction has no undo in Noodle. Save before large changes.
- No personal city, mod setting or playset changed. The launcher returned the temporary local mods to the workspace. Cities II rewrote its Settings and FallbackSettings files. Their lines matched the originals after ignoring order and trailing commas. All 41 reference files matched their original hashes.

## Repeat the checks

Run these commands from the project directory. The first three work offline. The long sweeps are optional. Steam and the matching cached Development packages are needed for the game tests.

| Scope | PowerShell command |
| --- | --- |
| Six offline suites | `.\tools\Test-Noodle.ps1` |
| 6,000 loop layouts | `dotnet run --project Noodle.Tests -c Release -- --loop-sweep` |
| 38,000 loop layouts | `dotnet run --project Noodle.Tests -c Release -- --loop-sweep-full` |
| Offline suites and one combined in-game construction, pricing and reload batch | `.\tools\Test-Noodle.ps1 -Game -Development` |
| Compile regular release | `dotnet build Noodle.Mod -c Release` |
| Compile independent verifier | `dotnet build Noodle.Mod -c SaveCheck` |

The following separate release test needs the latest completed right-hand batch, matching mod versions and both builds. It starts the game once. It tests a disposable copy without writing changes to the source. The original batch keeps its route data and package list alongside its scratch city.

```powershell
$copy = Get-ChildItem -Path '.\artifacts\sessions\NoodleSmoke-*\TestCity.bin' -File |
    Sort-Object LastWriteTimeUtc -Descending |
    Where-Object {
        $dir = $_.DirectoryName
        (Test-Path -LiteralPath "$dir\TestCity.routes") -and
        (Test-Path -LiteralPath "$dir\Development.json") -and
        (Select-String -LiteralPath "$dir\Noodle.log" -SimpleMatch 'PASS Slope, railway and tunnel reload' -Quiet)
    } | Select-Object -First 1 -ExpandProperty FullName
if (!$copy) { throw 'Run the combined Noodle development batch first.' }
.\tools\Start-Smoke.ps1 -Development -CheckCopy $copy -WithRelease -DriveJunctions -CheckRail -PreviewLoops -BuildLoop
```

## Package

The Windows ZIP contains a single Noodle folder with 48 files. Every entry matched the release build, and all 48 files matched the copy loaded with the independent verifier. The ZIP excludes the map, test assemblies, development packages and game files. Publishing is disabled.

SHA-256 `D9CA071596B2122F26F4508F475925513DDF08C93F368367CEEFC75899489601`

[Previous version](../0.6.1/verification.md) · [Installation](../../testing.md#update-the-installed-development-copy)
