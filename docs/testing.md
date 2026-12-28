# Building and testing Noodle

[Tool guide](https://github.com/akshayverma1/Noodle/wiki) · [Practice map](practice.md) · [Source map](#source-map)

## Build a Windows copy

Use a Windows checkout, a local installation of Cities: Skylines II and the game's modding toolchain. The projects use the .NET 8 SDK and the .NET Framework 4.8 targeting pack. Open a fresh PowerShell window after installing the toolchain so it picks up the `CSII_*` environment variables.

From the repository root, run

```powershell
dotnet build src/Noodle.Mod -c Release
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Package-Local.ps1
```

The first command runs the game’s postprocessor without deploying the mod. The second checks the version, rejects debug paths and test code, and compares every ZIP entry with the build by SHA-256. It writes a versioned folder and ZIP in `artifacts`. Move both aside before packaging the same version again.

### Update the installed development copy

After the game tests finish, close Cities II and run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Update-DevMod.ps1`. This builds Release, verifies the files, backs up the installed `Mods\Noodle` under `.cache\local-mod-backups` and verifies the replacement. Use `-UseExistingBuild` immediately after packaging to install the same binaries you just tested. The updater leaves playsets and subscriptions alone. Disable the published Noodle entry in the active playset to avoid loading two copies.

1. Close Cities II. Extract the ZIP and copy the **Noodle** folder to `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods`. Use the game's own user data path if you changed it.
2. Check that the folder contains `Noodle.dll`, `Noodle.Core.dll`, `Noodle_win_x86_64.dll`, `Noodle.mjs`, `Noodle.css` and `Icons`. Keep only one copy of Noodle active.
3. Start a city, click the bowl near the top left and hover over the nine tools. Choose **Move** to try the [selection and undo exercise](guide.md#undo-a-stiffness-change).

If you prefer a [practice session](practice.md), run it before installing. Its launcher requires an empty local Mods folder. To remove the local installation, close the game and move just the Noodle folder out of Mods.

### Check the animated bowl

After a Smoke build, run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Logo` with the game closed and the local Mods folder empty. This opens a fresh Plains map. Compare the eight screenshots in the session’s `Logo` folder. The launcher should animate in shots 1–3. The tool header should always show the static SVG. Both should show the still logo in shots 7–8 after reopening.

## Stage a Paradox Mods release

Use [Noodle’s existing listing](https://mods.paradoxplaza.com/mods/174557/Windows) (mod ID `174557`) for future updates. In ModPublisher, use `Update` for listing changes and `NewVersion` for a new build. Use `Listing/Square.png` for the thumbnail so the whole wordmark fits on the mod page.

Keep the first heading of `Listing/Paradox-Mods.md` in `LongDescription` as well as setting `DisplayName`. The feature list in the README uses the same wording and order as the listing.

Build Release first. From the repository root, run

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Stage-Paradox.ps1
```

The new `artifacts/Noodle-<version>-Paradox` folder holds the Windows ZIP, the expanded mod, a `Listing` folder with the description, artwork, captions and release notes, and a numbered `Gallery`. Only the contents of the expanded `Noodle` folder belong in the mod itself. The script leaves existing packages alone and stops if the staging folder already exists. It never uploads files.

### Recapture the gallery

The [approved images](gallery.md) ship in the repository. Recapturing them requires the local art kit with `assets/Screenshots/Source/shot-plans.json` and `assets/Screenshots/Diagram/Noodle-Clothoids.png`. With Steam running, Cities II closed and the local Mods folder empty, use a 16∶9 game resolution and run

```powershell
dotnet build src/Noodle.Mod -c Smoke
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Gallery -Development
```

This creates a paused, unsaved Plains city. For the gallery, `-Development` loads temporary copies of Anarchy and Unified Icon Library from the installed Development Playset. The harness enables Anarchy for the zero-gap ramps in 01 and 06 and restores its original setting on exit. Without Anarchy, Cities II can reject the touching shoulders.

The test build places stock highways and trees, frames each scene and uses Noodle to preview the edits. It hides the base game interface in the temporary copy. The originals stay under `artifacts/sessions` along with the log and test build. Run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Review-Gallery.ps1` to compare all the captures, including unsuccessful trials, in `artifacts/Gallery-Review/index.html`. For a completed run, replace the session name below with the one printed by the launcher.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Export-Gallery.ps1 -Session .\artifacts\sessions\NoodleSmoke-<id>
```

The headings and paragraphs in [gallery.md](gallery.md) set the display order and caption text. The exporter keeps the complete caption on each image, records it in `gallery.json` and stops if it cannot fit the full text. The turbine uses the overhead view (`01-plan.png`).

Review the full frames in the new `Exports` folder before copying the approved images to `assets/Paradox-Mods/Screenshots`. Check each label, the join at each ramp, the selected lanes, the build button and both Smooth alignments. The diagram is copied from the kit without changes. Staging writes the nine ordered screenshot entries to `Listing/Screenshots.xml.inc` for use in the publisher configuration.

The numbers in filenames and test logs below identify the original capture sites. They stay the same when the display order changes.

The harness calls the Ramp, Curve, Smooth, Divide and Merge solvers to construct the interchange and highway scenes. It checks the lane counts and directions at all 16 turbine junctions, both ends of the divided road and both ramp junctions. Shot 01 uses 108 m tapers and 80 m parallel runs. Shot 06 uses 120 m and 48 m respectively. The harness checks the shoulder gap on each parallel run and checks for overlapping one-lane ramps beyond the first 32 m of each turbine fork.

For shot 07 the game must suggest Curve on hover, pick the third lane at the existing gain and build a connected route to it. Compare `Gallery/07.png` with `Gallery/07-built.png` and check the logged lane offsets before and after construction. The cars in the stills are stationary.

## Checks without opening the game

The [geometry tests](../tests/Noodle.Tests) run independently of Cities II.

```powershell
dotnet run --project tests/Noodle.Tests -c Release
```

For all nine offline suites, also install Node.js 22 or later and the game toolchain. The adapter tests look for the installed assemblies under `CSII_MANAGEDPATH`.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Test-Noodle.ps1
```

This runs the reference solver, artwork checks, interface tests, four recorded sets of junction geometry, the C# geometry tests and the adapter tests. No game launch occurs without `-Game`.

The [Move tests](../tests/Noodle.Tests/EditingTests.cs) exercise [TryElastic](../src/Noodle.Core/ElasticMove.cs) with free and attached ends. The [curved-parent fork fixtures](../tests/Noodle.Tests/PrototypeFork.cs) replay historical Split and Divide designs. The game uses [ParallelFork](../src/Noodle.Core/ParallelFork.cs) for the current junction geometry.

If you reference `Noodle.Core.dll` directly, check for calls to the retired `ThroughSolver.TryMove` and `TryMoveChain`, `ForkSolver.Along`, `TrySplit` and `TryCarriageway`, `ConnectPath.WithGrade`, `LevelAt` and `LevelBlend`, or the three-argument `NativeSegment` constructor. Code using these members needs updating before it can use the new DLL.

The [corner tests](../tests/Noodle.Tests/ConnectTurnTests.cs) check left and right turns with the extra straight on either side. They measure every Bézier control against both tangent lines, then exercise the Bend handle down to a 1 cm edit. The [profile tests](../tests/Noodle.Tests/SlopeTests.cs) cover both signs of grade, peaks between samples and a change in slope at a shared node.

The [curve fitting tests](../tests/Noodle.Tests/Program.cs) check a highway S-bend on level ground and with a 1.5 m rise. Both versions must keep the level sections at the two junctions and use at most four nodes between them. A longer S-bend with a 12 m rise uses at most six intermediate nodes at the central test offset and at most eight at either neighbouring offset. These counts apply to the test layouts. The [Slope tests](../tests/Noodle.Tests/SlopeTests.cs) cover unequal easing, switching direction, height limits and off-centre crests and dips. The [Draw tests](../tests/Noodle.AdapterTests/DrawTests.cs) check when a crossing can reuse a node. The [road picker tests](../tests/Noodle.AdapterTests/SessionTests.cs) cover missing highway defaults, a port gate listed before an ordinary street and explicit port road choices.

The [0.9 test data](../tests/Noodle.AdapterTests/Data/Plains-0.9.routes) contains the curves, lane pairs and test labels for 155 routes on a disposable map. The [geometry check](../tools/check-junctions.mjs) measures the direction of each branch where it joins the road. It changes copies of the curves in memory to confirm it catches both the previous 2° approach and a through section bending back to the next node.

### Audit unused code and duplicated rules

Run the [audit](../tools/Audit-Noodle.ps1) from the repository root with the same prerequisites as the offline suites. It builds a local analysis tool using the SDK's Roslyn assemblies and runs the panel tests. It never launches the game, deploys a mod or changes source files.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Audit-Noodle.ps1
```

Use `node tests/ui/test-panel.mjs --audit` for just the panel. Findings are advisory. A failed build, unresolved C# code or failing panel test stops the audit.

* **Check who calls a member.** MSBuild supplies the file lists and conditional symbols for Release, Smoke, SaveCheck and both offline test projects. The [scanner](../tools/Noodle.Audit/Program.cs) binds Core alongside each consumer that uses it. It counts writes, delegate references and `nameof`. It also follows references from callbacks and initializers to find isolated groups of helpers. Inspect reflection, settings, serialization, generated code and external consumers before deleting anything. For example, [the independent reader](../tests/game/LoopPreviewCheck.cs) accesses private members by name.
* **Check why similar code exists.** Repeated calls and conditions of 15 or more tokens are grouped across source files even when local names differ. Calls to an existing shared helper are usually fine. Keep independent geometry measurements and historical fixtures. A reference solver used only by tests can still catch a regression in the current solver.
* **Check the panel contract.** The [panel probe](../tests/ui/audit-panel.mjs) compares the C# payload with property reads, bindings, command keys, icons and CSS classes exercised by the mocked panel. Expand the test if a feature is missing from coverage. A matching command string alone cannot prove that the right tool handles it.

Keep geometry and fitting rules in Core. The game adapter owns prefab eligibility, lane selection and settings. The panel receives resolved values and limits. When changing a release, update the shared [version](../src/Directory.Build.props) and check the [Windows file list](../tools/NoodleFiles.ps1) used by packaging and the two launchers.

Run the offline suites after each related change. Batch game checks after the code settles. Preserve the order of the [game systems](../src/Noodle.Mod/Mod.cs) and check live placement, cancellation and reload separately from the offline solver. A new assembly reference may also be needed by the game postprocessor even if the scanner finds no direct use.

### Optional panel layout check

With Chrome installed, run the following commands from the project root. Set `NOODLE_CHROME` to the browser executable if it’s outside the standard Windows installation folder.

```powershell
npm install --prefix artifacts/panel-lab --no-save --ignore-scripts react@18.3.1 react-dom@18.3.1
node tools/panel-lab.mjs --check-layout
```

The [layout check](../tests/ui/test-layout.mjs) uses a temporary browser profile and the real panel with sample data. At 720p, 1080p and 1440p, it checks the first visible row, divider spacing, checkbox alignment, automatic values, toolbar edges and padding inside segmented controls. It checks About, the spacing and colours of Reset and Build, and the width of Draw’s three-button footer. It also checks that unchanged empty states have no action bar and that selecting a node leaves Stiffness in place. It scrolls a list of 120 roads, checks that Recommended stays visible and tries the track pickers. On a loop with unevenly spaced grade samples, it checks that a point reading replaces Min and Max on hover and that all three graphs match the distance sent to the map. Review the in-game controls separately. The layout check also verifies that **Nodes → Keep / Change** fits in Slope, Smooth and Parallel.

The launcher uses the packaged `Icons/logo-animation.png` texture. To refresh it after an artwork change, place the original `Noodle-Micro-White-Once.gif` in `assets/Logo/Single-Colour` and run `.\tools\Export-LogoAnimation.ps1`. The exporter checks the 120 frames and 20 ms timing. Check the first launch and reopen in the same session. Click the bowl next to a tool name and compare the version in About to the loaded assembly. The panel test checks the three link actions without opening external sites.

## Checks in Cities II

Start Steam, close Cities II and leave the local Mods folder empty. The launcher uses a new, paused Plains city with autosave, audio and subscribed mods disabled. It stages a temporary mod, waits for the game to exit and returns the test files and logs to a new folder under `artifacts/sessions`. Run one session at a time.

```powershell
dotnet build src/Noodle.Mod -c Smoke
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Loop -Spiral 53
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Interactions
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Interactions -Left
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Asymmetric
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Asymmetric -Left
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Tracks
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Tracks -Left
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -TrackForks
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -TrackForks -Left
```

**Spiral** takes a whole percentage from 10 to 125. The test sets the requested value directly, checks it against the session, then measures both transition lengths between the crossing points. For a 100 m radius, 53% gives two 53 m spirals unless the crossing angle requires shorter transitions.

To check Move, Connect, Ramp, Parallel, Smooth, Slope and Draw in a single load, run **Interactions** once. Add `-Development` to test the global Anarchy setting, build two overlapping streets before raising one with Slope and copy a mixed single and double track across an existing railway. The rail check verifies that the warning identifies the unconfirmed join and that the original route still works.

The interaction suite queues short left and right Shift and Alt clicks with Unity input devices. It supplies known map picks, moves nodes on two roads, undoes and redoes a separate stiffness edit, moves an offset join, checks a ramp with a fixed far junction and builds a loop from a specific lane. It also tests the shortcut, road selection across highways and streets, and dragging a Parallel handle across the original in both directions. It rebinds the toolbar in memory, checks that the old shortcut no longer fires and restores the original binding. The batch also covers junction and lane-change moves, mixed-width routes, branch selection, rotated ramps, path and track connections, and shared history under a stricter grade limit.

The highway cases pick the destination first, preview the left pair of four lanes and build into the right pair. The lane graph must contain A1 → B3 and A2 → B4. Divide previews a 2 + 2 split at the upstream end, then builds 1 + 3 at the downstream end. Smooth checks the unselected arm’s offset and angle. Merge previews an asymmetric street for the two arms, then combines them into a four-lane highway. A separate asymmetric street exercises both directions. The route checks use the game’s pathfinder.

In Connect, Merge, Smooth, Slope and Parallel, click a selected A or B in the panel and replace it on the map. Check that the other point stays put, that the route still runs from A to B and that cancelling with Esc restores the original preview. In Connect, also try the rounded node left after bulldozing the main road beyond a return ramp.

Undo the highway connection after those forks have been built. The fork must remain connected and Redo must restore the same two highway lane links. A second case restores both original through roads after a U-turn cut them, then redoes the connection. Smooth checks Keep, Left, Center and Right on a mixed-width route selected in reverse.

On the rail fixture, Ramp previews a split from double track to two single lines. Connect swaps the picks twice, then splits off a two-way single track and combines it with another single track. Check both directions on the connection and both through lines before undoing the changes.

Connect builds a U-turn between path interiors and checks that picking B again restores automatic grade. For a double-track crossover and a U-turn, it checks both directions across the new link and each through line. It also builds a road U-turn with Keep, reselects both junctions and compares Curve with Straight. Divide and Merge exercise the Turn and Side offset map handles. The [adapter tests](../tests/Noodle.AdapterTests/SessionTests.cs) exercise Flip A and Flip B independently on streets, paths and rail.

Smooth checks both branches of a highway fork against the live lane positions and directions. With the development playset it also builds, undoes and redoes the edit on a zero-degree split. The [offline alignment tests](../tests/Noodle.AdapterTests/TransitionTests.cs) model four tracks splitting into two pairs, including the reverse merge. These are controlled input and geometry tests. Use [the practice launcher](practice.md) to review pointer targeting, scale and tooltips by hand.

For Draw, the suite previews a T-junction in a tunnel and builds four-way intersections at street, bridge and tunnel level. It queries the game’s pathfinding graph for through traffic and turns. It also checks that disabling intersection creation leaves crossing roads independent. Ramp checks include a curved two-lane highway with lighting, removing the exit, restoring the road and building the exit again. Slope checks include picking in either direction across an existing grade change. Move checks include an elastic drag on a loop that crosses itself and an undo.

For Slope, Smooth and Parallel, it checks that disconnected nodes disappear from the available endpoints after A, then moves B further along the road and back without losing the tool settings. Parallel builds on both sides of a 90° corner and checks the routes along the copies.

On a road split into two sections, compare **Nodes → Keep** and **Change**. Parallel starts on Keep and Smooth starts on Change. Check the copy separately from the source. In Slope, move the crest and the end of the level run between nodes, then choose Keep to snap back. Apply a crest on a single section and check that Undo removes the new nodes and Redo restores them.

With Anarchy in the development playset, the [fork test](../tests/game/EditingChecks.cs) slopes the through road past a 12° fork and a 60° branch, then checks both branches after building, undoing and redoing. The [offline tests](../tests/Noodle.AdapterTests/JunctionGradeTests.cs) also cover road widths, node spacing and the direction of the slope.

Connect checks the changed side of the road at existing nodes and between nodes. Add at A and Remove at B must edit the approach. Balance must edit the departure. With Road Builder loaded, the batch requests a 4+2 highway for Connect and both 8+0 and 4+4 for Merge. These are preview checks. Road Builder may retain generated networks even after the preview closes.

For rail, the batch checks both ends of a U-shaped connector. Split narrows the arms next to the branch. Combine widens the opposite arms and shifts their entire curves. Merge uses two double tracks and looks for a four-line track, falling back to a shared double when none is installed.

To include an installed track asset pack in the same run, pass `-TrackPack "path\to\pack.cok"` to `Start-Smoke.ps1 -Interactions -Development`. The script stages a temporary copy with the development mods. The log names the track used for each Combine preview.

The same **Interactions** run includes the shared undo history. It raises a ground road, drags the crest sideways, smooths the road, then undoes and redoes all three edits. It compares the original and applied curves and checks that the tool and selection return. Inserting and undoing a grip exercises the older history entries after the game assigns new section IDs.

The run also checks Smooth at a lane change, a four-way junction and a transition from a one-sided quay to a bridge. Parallel previews include mixed widths and reversed traffic. The path checks use a stock pavement path for the nine tools and check one-way travel on a bicycle path. They run in the same city to avoid another game load.

For Connect, native raycasts test both picks on continuous roads and at both ends of a lane change. The suite checks a one-lane connection from a two-to-three-lane transition to a three-to-two-lane transition, including both through routes. It moves A and B past a node in both directions and tests Straight and Curve between opposing one-way roads. It previews connections partway along the roads and checks the routes between open ends after building. It measures the grade at 10,001 distances along the loop, checks each map probe and compares the actual slope of a −5% exit with the road at B after building. It also edits and resets an 87° corner, builds it, checks routing and measures the rebuilt road against both approach lines. The street and track tests check the directions and positions passed to the preview overlay.

The asymmetric suite builds 24 ramps. Twelve use Auto on the **Five-Lane Asymmetric Highway**, four keep all five lanes and eight widen the four-lane highway to five. It tests exits and entries on both sides, with open ends, attached ends and existing nodes. It checks all four control points on each through section and its neighbours, measures the gap between the edges at the junction cut and verifies routes in both directions. Add `-Development` to exercise the 0° dedicated ramp with Anarchy.

The test also reads the pavement boundaries and car lanes the game creates. Finally, it asks the game to remove the four **Keep** branches. The game may join neighbouring sections. The test checks that all four highways still have their original endpoints, five lanes and routes in both directions.

The track suite checks the eight standard train, tram and subway track types. It connects two ends, extends one end with Draw, moves a node, smooths the line, makes a parallel copy and changes the grade. It also draws one-way tracks in reverse and joins double track to a shared two-way track. Subway sections must stay in their tunnels 20 m underground.

After each build the test checks physical joins and asks the game for a track-only path, including a return trip on two-way lines. It tries a wrong-way pick, incompatible track types, mixing one-way and two-way ends, and an excessive grade.

The track fork suite branches off each track type and joins it again on a separate stretch. It checks the through routes as well as the branch. For each two-way type it also divides and rejoins both directions, including single shared tracks. The subway tests check that every new section remains in a tunnel. Add `-Development` to either track suite for Anarchy.

For the full construction and reload run, use

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Test-Noodle.ps1 -Game
```

Add `-Development` to exercise temporary copies of locally cached packages from **Development Playset**. Add `-Left` for left-hand traffic and eased transitions. The script stops before launching if any offline check fails.

### Inspect texture tearing at forks

Run one capture set at a time on a fresh practice map. For example, run the following command after building Smoke.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Development -Junctions Spacing
```

The [fork layouts](../tests/game/GalleryJunctions.cs) use a one-lane branch beside two-lane and five-lane highways. Replace `Spacing` with another set to compare the following cases.

| Set | What to compare |
| --- | --- |
| `Grade` | Level roads, a 6% through grade and a branch that follows the grade. |
| `Steep` | A 25% climb or descent on the branch and a 25% climb on the through road. |
| `Deck` | The steep cases on elevated roads. |
| `Spacing` | First nodes 40, 60 and 80 m from the fork at different angles. |
| `Boundary` | One-degree steps near the observed transitions, with the grade on the branch, the through road or both. |

Inspect the PNGs in the session’s `Junctions` folder. Look for gaps in the road surface where the branch separates. Overlapping lane markings alone are fine. A passing capture run verifies the geometry and image files. It still takes a visual check to spot tearing.

### Verify the saved roads

A construction run exports a disposable `TestCity.bin`. Build the independent reader and pass it a copy from the same checkout. The following example selects the newest complete export from a Development run. Check the path printed before starting the last command.

```powershell
dotnet build src/Noodle.Mod -c SaveCheck
dotnet build src/Noodle.Mod -c Release
$copy = Get-ChildItem .\artifacts\sessions\NoodleSmoke-*\TestCity.bin |
    Where-Object { Test-Path (Join-Path $_.DirectoryName 'Development.json') } |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1
if (!$copy) { throw 'Run the construction test with -Development first.' }
$copy.FullName
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -CheckCopy $copy.FullName -WithRelease -Development -DriveJunctions -PreviewLoops -BuildLoop -CheckRail
```

This reads a copy in memory, drives test cars, requests train paths in both directions and checks loop previews, cancellation, grade limits and an underpass. The reader can also run without Noodle. Use `-CheckCopy $copy.FullName -Development` alone for the same Development export. For a stock export, select its `TestCity.bin` and omit `-Development`. The reader refuses ordinary city saves.

### Crossing checks in the current source

On the Plains test map, a 2.5 m overlap in Parallel and a same-height Draw crossing with **Create intersections** off followed the game’s decision. Both were blocked in the base game and allowed with Anarchy enabled. After building the Draw crossing, the test raised one street by 12.5 m with Slope and checked routes in both directions. The other street kept its original geometry and stayed separate.

With Anarchy off, a straight highway crossing first produced an elevated span at 7.5 m on the 1.25 m test grid. This held for one, three and five lanes over a three-lane highway. Cities II rejected a separate 8.5 m crossing over rail with Anarchy off and accepted it with Anarchy on. Span type and clearance depend on the network and the shape of the approaches.

The release build allowed all 31 loop previews on the reloaded city. On the same 53 m radius loop, the game filled the crossing at 7.5 m and left it open at 8.75 m. Cancelling left the city’s roads and budget unchanged. The independent reader also checked 155 saved routes, followed 46 simulated cars to their destinations and found paths both ways on six rail alignments.

## What we checked in 0.9.0

[Read the 0.9.0 beta notes](releases/0.9.0/notes.md) for the changes you can try in this build.

These results are from disposable Plains cities on the Windows Steam build of Cities: Skylines II 1.7.0f1. We tested the base game and a local development playset that included Anarchy 1.8.1, Network Tools and Road Builder.

| Check | Result |
| --- | --- |
| Interaction | Left and right Shift selected and deselected nodes. Three selected nodes moved across two roads. Undo and redo treated the drag and stiffness change as two edits. |
| Offset node | Two road ends at one shared node differed by 2 m sideways and 0.125 m vertically. A drag moved both ends together. Undo restored both original curves. |
| Ramp alignment | The through section shifted sideways along its full length. The next section stayed in place. The five-lane checks measured at least 0.49 m between the ramp edge and main road at the junction cut. |
| Removing a ramp | After removing all four Keep branches, each highway remained straight for its full 297 m. Cars could still travel both ways. |
| Loop placement | Selecting different lanes moved the preview in 4 m steps on the test highway. The lane graph connected the chosen third lanes after construction. |
| Loop grade | The graph covered the full range from −9.56% to +3.55%. All 73 probes mapped to the expected distance on the road. |
| Corner | With 220 m on one approach and 60 m on the other, Curve left 160 m straight. After a 2 m Bend edit and reset, the game built five segments. Their centreline stayed within 6 mm of the design at the measured points. |
| Direction markers | The two arrows on an asymmetric street changed sides with traffic handedness. All eight stock track types showed the expected direction count. Shared tracks used a pair of arrows spaced along the rails. |
| Connect road picker | Auto matched equal highways and chose the smaller lane count in either pick order. Manual choices on highways and streets survived a switch between the two. Auto restored each independently. |
| Track tools | The game found 91 paths after building and editing all eight stock track types, including connections between single and double tracks underground. |
| Track switches | The game found 62 paths through branches, splits and merges. Both directions ran through double and shared tracks. |
| Asymmetric street | Auto connected **Four-Lane Road** to **Three-Lane Asymmetric Road** with one lane toward B and two coming back. The game found a route in each direction, and both return lanes connected. |
| Parallel | Dragging the handle across a straight road and back moved the preview to the expected side and gap. Starting a new drag on the left also worked. The copy kept its opposite traffic direction. |
| Straight forks | Shared lanes measured 6° in Connect and 5° in Ramp with Anarchy off and on. Dedicated lanes used the same angles in the base game and 0° with Anarchy on. |
| Fork angle | On the 101 m loop with Keep, Auto reached 8° at both ends with Anarchy off and on. All 34 recorded preview node positions and lane counts matched. A simulated car drove from lane 3 to lane 3 across 31 road edges in both runs. With a lane drop and gain, the Anarchy preview used 0° at both ends. |
| Save and reload | 46 cars completed their routes. The game found train paths in both directions on six rail alignments. |
| Loop clearance | 30 of 31 previews could be built. In 0.9.0 Noodle blocked the 7.5 m loop because the game filled the opening. Cancelling preserved the road geometry and budget. The 53 m radius underpass then built with 8.75 m of separation. |

The tests cover specific road types, junctions and mod versions. They cannot guarantee the same outcome with every custom road or playset.

## Test the fork angle

With the game closed, use the Smoke build to compare the same pair of three-lane highways on a fresh practice map. Run each command separately. Both use Keep and the automatic angle. The first runs with the base game. The second uses the development playset with Anarchy. Compare the fork angles, lane counts and node positions in the two logs.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Branch -Loop -Finite -Radius 101 -Traffic
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Start-Smoke.ps1 -Branch -Loop -Finite -Radius 101 -Traffic -Development
```

To compare manual angles, append `-Angle 0` or `-Angle 2` to the second command. In earlier tests both angles carried traffic with Anarchy, but the game drew crossing white lines at the shared junctions.

The test checks the lane graph, asks the game for a path and tracks a simulated car. A short lane can fall between samples of the car’s current lane. In that case the check requires navigation evidence and a recorded crossing of the lane midpoint in the direction of travel. The route alone cannot pass the test.

## Source map

| Path | Contents |
| --- | --- |
| [Noodle.Core](../src/Noodle.Core) | C# geometry, curves, grades and fitting to Bézier segments. |
| [Noodle.Mod](../src/Noodle.Mod) | Game systems, road and track selection, preview validation, move history and settings. |
| [Noodle.mjs](../src/Noodle.Mod/Noodle.mjs) and [Noodle.css](../src/Noodle.Mod/Noodle.css) | Toolbar, controls, tooltips and profile charts. |
| [Noodle.Tests](../tests/Noodle.Tests) and [Noodle.AdapterTests](../tests/Noodle.AdapterTests) | Reference geometry, game-facing tests and measured lane data. |
| [Game tests](../tests/game) | Practice map, in-game checks, vehicle routes and save verification. |
| [UI tests](../tests/ui) and [prototype tests](../tests/prototype) | Toolbar, artwork, road picker and reference geometry checks. |
| [tools](../tools) | Windows launchers, local packaging, road geometry checks and the panel preview. |
| [Noodle.html](../prototype/Noodle.html) and [prototype](../prototype) | The original browser experiments. Open the HTML file from a local checkout. |
| [assets](../assets) | Finished logos, toolbar artwork and cover art. |

[Back to Noodle](../README.md)
