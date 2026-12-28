# Noodle 0.6.1 verification

> This build predates the Noodle name. Its ZIP and test records retain the original internal names. Keep the extracted folder and filenames together as supplied. The launchers in this workspace use the [current version](../../../README.md).

Tested locally with the installed Windows Steam build of Cities: Skylines II 1.7.0f1 (6384.36357). The practice map and its tests are separate from the five files in the ordinary release.

[Practice map](../../../Play-Noodle.cmd) · [Development Playset](../../../Play-Development.cmd) · [How to use the tools](../../../README.md) · [Release checksums](checks/SHA256-0.6.1.txt) · [Repeat the tests](#repeat-the-checks)

The [0.6.1 release check](#version-061-in-the-game) and [offline tests](#offline-coverage) cover the latest patch. The construction, save and traffic results below also include the 0.6.0 runs.

## Results

| Check | Result |
| --- | --- |
| Construction and pricing | All 123 quotes matched across three maps. The final loop also matched its quoted cost of 5,340. |
| Overlapping loop on the reloaded city | [All 24 previews were buildable](checks/LoopPreviews.csv). [The finished loop](images/60-Release-loop-built.jpg) preserved all 614 existing road curves. |
| Independent reloads | 107 of 107 routes on each of the two maps |
| Simulated cars | 60 of 60 trips completed on the expected roads |
| Reducing the radius | 455,796 of 455,796 changes kept the preview on the 37,983 layouts with an initial fit |

## What changed in Loop

Noodle computes one initial radius before it asks Cities II for any temporary roads. For a distance `d` between the picks and a road width `w`, the default in metres is `ceil(sqrt(d² / 12 + 16 w²))`. It is a starting size. The two road directions alone do not determine the size of the turn.

The previous tool tried more radii when Cities II changed a preview, which made the number flicker. It also favoured approaches of similar length and could put a small bend in a straight entry. The [new solver](../../../src/Noodle.Core/CrossoverSolver.cs) first intersects the two directions exactly. When that gives usable approaches, both run straight through the crossing. For parallel or misaligned roads the solver compares approach shapes locally while holding the loop radius. The game supplies the final road shapes, lane paths, warnings and cost. The old warning about a road snapping away meant the temporary road differed from the submitted design. Noodle now protects the selected ends during preview and checks that any extra bridge sections follow the original curve.

- **Resizing.** The ring on the map, slider, number field and step buttons share the same limit. The solver keeps the crossing and both directions fixed. The inner edge must have a positive radius. Both level passes must cover the road width projected at the crossing angle. The controls round the larger requirement up to a centimetre. Other roads and vehicles do not set this limit.
- **In game.** The [straight entry](images/46-Straight-entry.jpg) started at 57 m. Dragging below the limit stopped an 8 m road at [4.93 m](images/54-Radius-stop.jpg). For a [12 m road](images/48-Wider-loop.jpg) the same crossing stopped at 7.40 m. Both picks stayed selected. A tight preview can still be too steep for construction.
- **Overlap.** The [other crossing](images/53-Crossing-clearance.jpg) was 0.5 m from a separate road. The loop cleared itself by 12 m. With Anarchy active the low clearance showed as a warning and the game built the loop. This example deliberately demonstrates clipping risk. The two crossings remain separate in the panel.
- **Reload.** The saved over, under, large and straight-entry loops each had exactly one self-crossing. Measured return heights relative to entry were +12, −12, +12 and +12 m respectively. Each route passed the test against a shortcut between the decks.

## Lane alignment and curve editing

- **Merging traffic.** The orange on-ramp guides follow [lane 5](images/55-Guided-entry.jpg) or [lanes 4 and 5](images/56-Two-entry-lanes.jpg) of the five-lane highway on the right. The left entry uses lane 1. The through lanes hold the opposite edge. On an existing taper the [alignment controls](../0.5.0/images/38-Align.jpg) shift the narrow road by the difference in actual lane positions. With a junction at the far end, the near end moves and the far end keeps its direction and position.
- **Shallow joins.** The [development preview](images/45-Shallow-ramp.jpg) uses a 2° angle. The saved roads measured at most 2.000° where the ramps join or leave, across ten tested contacts and the two entry ramps. This measures the road direction at the join. The tightest bend farther along the ramp depends on the available length, gap and road width.
- **Straight through lanes.** The test followed the actual car lanes on both sides of each junction, including the portions generated inside the node. The maximum lateral drift among the development checks was 1.709 mm. Across ten retained roads at existing lane changes, the largest deviation of a control point from its target was 0.7324 mm. Nine more junctions covering 1,024 m had an edge drift bound of 0.0305 mm. Cities II draws the shoulder and painted lines separately.
- **Move and Smooth.** [Move together](images/50-Move-together.jpg) moved five nodes with one drag. [Smooth](images/49-Smooth.jpg) held two endpoints and refit the intervening curve. In the saved eight-section stretches, the largest change of direction across a join was 0.0007° for Move and 0.0004° for Smooth. Matching directions alone does not prove exact curvature continuity in the game's cubic approximation.
- **Two-way roads.** The parallel and [angled](images/52-Angled-merge.jpg) merges matched the carriageway positions at the shared two-way road. Both flows were checked independently.
- **Draw.** The saved roads covered edited points with 1.2 m rise, snapping at both ends, reversing a one-way road, a two-way road and a 6 m Road Builder highway. The game built the roads and the exported curves passed the waypoint checks. [Draw review](../0.5.0/images/41-Draw-review.jpg) shows the earlier four-point example.

Right-hand geometry · Left-hand geometry · [Right-hand roads](../../../tests/Noodle.AdapterTests/Data/Plains-0.6.routes) · [Left-hand roads](checks/Plains-left.routes)

## Building on unlocked Plains

Each test used a fresh, paused map with a starting balance of 6,250,000. The tour, building, pricing and first save and reload shared one Cities II process per configuration. All three tours opened 20 buildable examples and two camera views without placing a road. Right-click removed B and then A. Cancelling left the balance, lane snapshots and original 313 stock or 314 development road edges unchanged.

| Configuration | Construction quotes matched | Total charged | Balance after construction | Save and reload |
| --- | ---: | ---: | ---: | --- |
| Development, right-hand | 41 of 41 | 69,320 | 6,180,680 | Passed |
| Development, left-hand | 41 of 41 | 69,304 | 6,180,696 | Passed |
| Stock, right-hand | 41 of 41 | 70,132 | 6,179,868 | Passed |

Each run had two setup operations and 39 builds or edits. Move and Smooth cost zero. The right and left development runs used local copies of 14 cached packages including Anarchy 1.8.1, Road Builder 0.8.1 and Network Tools 1.7.0. Both verified that Noodle enabled Anarchy, allowed a manual off/on toggle and restored the earlier setting on close. Connect and Draw used a custom one-way highway.

**Stock differences.** The [saved stock roads](checks/Plains-stock.routes) measured at most 6° across the ten exit and merge contacts. The two on-ramps joined at 5°. The stock game rejected 0 m between road edges on the interior ramp and the divided road at 72, 32 and 20 m tapers. The test then set the gap to 6 m. Noodle leaves that decision to the player. With Anarchy both development runs built both 0 m gaps at 72 m. Stock measurements

**What the runs cover.** The three construction runs used successive 0.6.0 builds. The development cities predate the final colour and lane placement of the Ramp guides, the separate stock taper and the move of the underpass example away from another test loop. The stock run included those changes. The adjustments to short, wide and full-length bridge spans have offline regression coverage. The final release check below also exercises the new protection for existing nodes, changes in deck height, and construction over the saved roads.

## Driving the saved roads

[Compare all trips](checks/Driving.csv) · Right-hand reload · Left-hand reload

An independent reader checked each saved test city in a separate game process. The right-hand test loaded exactly one copy each of the regular release and Core. The left-hand test confirmed that both were absent. Road Builder stayed enabled so the game could load the custom roads.

The reader compared each road's saved curves, the physical lane connections and a route from the game's car pathfinder. It then placed cars on the selected lanes and allowed the game to drive them. [Recorded left-hand trips](../../../tests/Noodle.AdapterTests/Data/DrivenLanes-0.6.txt) are included as offline regression cases.

| Movement | Verified path |
| --- | --- |
| Existing lane ends | Left exit A1 → B3, right exit A3 → B1. Both through lanes continue in order. |
| Added lanes | Right entry into lane 5, left entry into lane 1. A two-lane connector joins lanes 4 and 5. |
| Two existing lanes ending | A1 → B3 and A2 → B4. |
| Two-way merges | Travel both ways through parallel and angled examples. |
| Edited curves and Draw | Follow all eight sections of Move, Smooth and a snapped Draw road. |
| Loop | Traverse 25 sections over, 26 under and 18 for the straight-entry case, without a shortcut. |

All 107 route checks passed on each of the two independent reloads. The 30 cars on each map completed all 60 trips, a combined 17.49 km. The default exit mirrored from A3 in right-hand traffic to A1 in left-hand traffic. The inner car on the two-lane exit reached B2 in both runs and then moved to lane 1 farther along. No other trip needed a lane change.

The first right-hand driving pass flagged two incomplete observations. The observer now records navigation and motion as well as the current lane. When a short section falls between two navigation updates, the checker requires a matching queued or traversed junction lane and a measured forward crossing of that road lane's midpoint. On the repeat before the preview fix, the observer found the second parallel-merge section 55.2 m into the trip. On the two-lane exit the car entered lane 2 at 115.9 m. The game recorded a lane change from 2 to 1 starting on the next section and finishing at 161.7 m. Each check still fails for a wrong first turn, an unobserved lane jump or a missing section. Only the observer changed for that repeat. All trips were checked again after the preview fix.

## Regular release in the game

During the first [right-hand inspection](images/57-Driven-ramps.jpg), I opened Noodle on the reloaded practice city. With **Clothoid** still selected, I picked the open ends of Hyacinth Highway and Birchdale Highway and switched to **Loop**. Both picks stayed selected. **Auto** set the two-lane highway to 53 m. Dragging the slider past its left edge stopped the field, slider, tooltip and [road preview at 7.25 m](images/58-Release-radius-limit.jpg). Auto restored 53 m. The release log shows Anarchy turning on with Noodle and returning to its earlier state on exit.

The **Over** preview had 12 m between the two passes and 0 m at a separate road. The amber Build button was available. I did not commit that example. Before the final fix, switching to **Under** at 53 m left 4.47 m at that other road and [blocked construction](images/59-Angled-under-check.jpg).

The first replay identified the cause. Cities II tried to combine two sections of a neighbouring one-lane road during the bridge preview. It did this even when the separation was 12 m. Noodle now [holds existing road nodes in place](../../../src/Noodle.Mod/PreviewAnchorSystem.cs) during the game's node reduction step and removes the temporary markers immediately afterwards. It still checks for unexpected road changes before allowing construction.

In the 0.6.0 replay after the fix, **24 of 24 previews** were buildable, up from 12. [Compare the same 24 edits](checks/LoopPreviews.csv). The limit stayed at 7.25 m. Changing the separation from 8 m to 16 m held the crossing in place. Back removed one pick at a time and cancelling left all 614 road curves and the balance unchanged.

The 0.6.0 release [built the previously blocked Under loop](images/60-Release-loop-built.jpg) at a 53 m radius for the quoted 5,340. The resulting 25 sections connected A1 to B1 and A2 to B2. Both ends stayed distinct from the other crossings. The game found a 731.22 m forward car route including the approaches, and no reverse route. Every pre-existing road curve matched the snapshot taken immediately before the preview tests. This construction check used the transient copy and was discarded without saving. The 4.47 m warning still matters for vehicle clearance.

## Version 0.6.1 in the game

This patch changes how Noodle chooses approaches when the first set cannot make a crossing. It keeps both road ends fixed by default and preserves the calculated radius. The new close-end cases were verified offline. The screenshots and three construction tours above were taken with 0.6.0.

The 0.6.1 game check replayed the right-hand city using the release and Development packages in a single launch. All 107 saved routes matched, all 30 car trips passed again, and all 24 loop edits were buildable. All 24 logged results matched the 0.6.0 replay, including clearance to the neighbouring road and the number of road sections. At the 7.25 m limit the decrease button kept the same preview. Back and cancel left all 614 roads and the balance intact.

The release log shows Anarchy switching on when Noodle opened and returning to its earlier state on close. The test built the 53 m Under loop for 5,340. Both lanes connected in order, with all 614 existing road curves preserved. This repeat uses the same right-hand city and test trips as the earlier run. The totals above count each trip once.

## Offline coverage

All five suites passed without opening Cities II.

| Suite | What it checks |
| --- | --- |
| Reference | The frozen prototype, interaction tests and 17 reference projects. |
| Panel | Search, road types, lane groups, typed values, sliders, grade steps, Back, tooltips, profiles, all seven tools and the practice menu. The harness checks commands independently of Unity input. |
| Saved geometry | Saved edges, lane offsets, approach angles, Draw points and deck order. Copies with a centred 3 → 2 taper, a flat crossing or an altered waypoint must fail. |
| Core | 112 grade-separated loop fits, 112 initial limits, 448 resizes, 1,920 parallel forks, 144 shallow tapers, 48 group drags, 192 smooth stretches, 120 merges and 129 checks for clearance or contacts. The original 6,528 return-curve cases run against a separate test-only implementation. |
| Adapter | 480 snaps at lane changes, 1,440 approaches from outside the road, 640 alignment cases, 3,060 three-way cuts, lane guides, drag handling, Anarchy state, grade, height, Draw and traffic. |

Replaying eleven prior Plains roads at 20,000 stations gave a maximum plan difference of 14.161 mm and a maximum height difference of 0.125 mm. Separate negative checks reject an incorrect first lane even when a car later corrects it, a missing road section, a loop shortcut and a lane swap at the far end of a snapped road.

The extended radius test generated 38,000 pairs of road ends with different positions, directions, curvatures, heights, widths and transition lengths. The 0.6.0 solver fitted 37,926 pairs. Version 0.6.1 kept those fits and recovered 57 more by checking both turn directions and allowing unequal approach curves where needed. A separate test checks a [close pair and its mirror image](../../../tests/Noodle.AdapterTests/SessionTests.cs) through the same controls used in the game.

The remaining 17 had no initial fit in this test. The most distant of these ends were 23.85 m apart. For 13 of the 17, the distance was less than the width of the road. This result does not rule out another alignment.

Each of the 37,983 successful layouts underwent twelve reductions, including a request below its lower limit. All 455,796 changes retained the crossing position to within 1 mm, the same angle, enough level road to span the projected width, and a fitted set of cubic curves. This checks the [solver and road fitting](../../../tests/Noodle.Tests/CrossingTests.cs) independently of Cities II. The starting pairs use the same random seed in each run and up to six workers test separate pairs.

## Release and local files

The archive contains the mod, its geometry library, the compiled Windows library, JavaScript and CSS. All five files match the ones loaded for the ordinary release check by [SHA-256](checks/SHA256-0.6.1.txt). The package excludes the test tools and third-party packages. The earlier 0.6.0 build and its [checksums](checks/SHA256.txt) remain available.

I compared local save names, sizes and modification times to the baseline. All matched. The 41 frozen reference files, playset configuration and existing mod settings matched their original hashes. The game rewrote `Settings.coc` and `FallbackSettings.coc` with the same sections in a different order. The local Mods directory was empty again at the end of testing. There was no pending `runOnce.txt`. Nothing was installed permanently or published.

## Repeat the checks

Run from the project directory in PowerShell on the development PC. Steam needs to be open for the game checks.

| Scope | Command |
| --- | --- |
| All five offline suites | `.\tools\Test-Noodle.ps1` |
| Test 6,000 starting layouts and resize the successful ones | `dotnet run --project Noodle.Tests -c Release -- --loop-sweep` |
| Longer test of 38,000 layouts, twelve downward changes each | `dotnet run --project Noodle.Tests -c Release -- --loop-sweep-full` |
| Check the saved junctions offline | `node tools/check-junctions.mjs Noodle.AdapterTests/Data/Plains-0.6.routes --aligned --draw --tapers --crossings --designs --anarchy --regressions` |
| Right-hand game batch | `.\tools\Test-Noodle.ps1 -Game -Development` |
| Left-hand game batch with easing | `.\tools\Test-Noodle.ps1 -Game -Development -Left` |
| Compile regular release | `dotnet build Noodle.Mod -c Release` |
| Compile independent reader | `dotnet build Noodle.Mod -c SaveCheck` |

Omit `-Development` to test the stock game. The game switch adds one launch after all offline checks pass. The combined test runs the tour, construction, lane and price checks, and a save and reload in the same process. The launcher checks the exported curves after the game closes. The right-hand run used standard clothoids by default. The left-hand run enabled easing for the initial connector. Both included a pause for manual checks.

An independent reload needs its own process to check which assemblies are present. Compile the independent reader first. The following selects the newest scratch copy from a completed development batch. Keep the adjacent `.routes` and `Development.json` files with that copy. Use the same development packages and versions.

```powershell
$copy = Get-ChildItem -Path '.\artifacts\sessions\NoodleSmoke-*\TestCity.bin' -File |
    Sort-Object LastWriteTimeUtc -Descending |
    Where-Object {
        $dir = $_.DirectoryName
        (Test-Path -LiteralPath "$dir\TestCity.routes") -and
        (Test-Path -LiteralPath "$dir\Development.json") -and
        (Select-String -LiteralPath "$dir\Noodle.log" -SimpleMatch 'PASS all design exercises after reload' -Quiet)
    } | Select-Object -First 1 -ExpandProperty FullName
if (!$copy) { throw 'Run a combined development batch first.' }
```

Choose one check. Each command starts the game once. Both checks with Noodle require the Release build. You can include `-Seconds 180` for a short manual inspection after testing.

| Scope | Command |
| --- | --- |
| Reload and drive with both Noodle assemblies absent | `.\tools\Start-Smoke.ps1 -Development -CheckCopy $copy -DriveJunctions` |
| Reload and drive with the regular release | `.\tools\Start-Smoke.ps1 -Development -CheckCopy $copy -DriveJunctions -WithRelease` |
| Reload, drive and preview 24 loop edits in the same session | `.\tools\Start-Smoke.ps1 -Development -CheckCopy $copy -DriveJunctions -WithRelease -PreviewLoops` |

Add `-BuildLoop` to the last command to also construct the 53 m Under loop after verifying that the previews left all roads unchanged. The driving test spawns cars only after verifying the scratch copy. The launcher never writes back to that copy. Ordinary practice has no time limit.

## Limits

The traffic checks cover individual trips on a mostly flat test site. They do not measure congestion, capacity or the full range of existing interchanges. Cities II can still warn about other turns at the junction, particularly at the divided road and the merge examples. Anarchy can permit clipping. A valid loop in plan does not guarantee a useful grade or an acceptable game junction. Road Builder was exercised with one custom highway. Other widths, offset lanes, upgrades, attachments and mod combinations can yield different results. There is no undo after Build.

[Previous verification](../0.5.0/verification.md) · [Player guide](../../../README.md)
