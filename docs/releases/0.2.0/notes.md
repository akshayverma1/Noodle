# Noodle 0.2.0 for Cities: Skylines II

> This build predates the Noodle name. Its ZIP and test records retain the original internal names. Keep the extracted folder and filenames together as supplied. The launchers in this workspace use the [current version](../../../README.md).

Windows release · [Graded road](images/Plains-Connect-built.jpg) · [Loop](images/Plains-loop.jpg) · [Test results](#verification)

Noodle connects two open ends of the same one-way highway. Pick the lane to inspect, shape the connection, and check the game's full-width preview and price before building. The game owns the completed road and its traffic lanes.

![Noodle showing two three-lane highways, the curvature comb and a shared distance cursor](images/Plains-Connect-UI.jpg)

## Play the practice map

On this Windows Steam installation, start Steam, close Cities II, then run one command in PowerShell from this folder.

```powershell
.\Play-Noodle.ps1
```

For a fixed-end right turn, run `.\Play-Noodle.ps1 -Loop` instead. Wait for the camera to settle and the green **Ready** message. Try **Entry grade +** once, enable **Comb**, and move the mouse across either chart. Press **Build** to connect the gap. The outer ends of the two practice roads deliberately lead nowhere. Their dead-end warnings are expected.

The launcher uses the separate Smoke build, starts a fresh Plains map, pauses the simulation, suspends autosave for that process and unlocks the three-lane highway in that city. It creates the two approaches, tests cancellation and leaves the final connection to you. The interactive session has no timer once ready. Subscribed mods and audio are off for this run. Use only the practice city during the session. Quit Cities II normally and keep PowerShell open until the staged files return to the workspace. The script requires an empty local Mods folder and refuses to overwrite anything. It needs the installed CSII toolchain if the Smoke build is missing.

## Use the release in another city

1. Close the game. Extract the ZIP and copy its single folder into `$env:CSII_LOCALMODSPATH`. Keep only one Noodle version installed.
2. Start with a disposable city or a copy. A local mod may load across playsets. To remove it, close the game and move the installed folder outside Mods. The release has no test runner, automatic construction, unlock event, save override, timer or camera controls.
3. Open **Noodle** in the upper left. Pick the outgoing end of highway A, then the entrance to highway B. Picks within 8 m of a free end snap to the end. Cyan marks A, amber marks B and white arrows show travel direction.
4. Change either lane with **−** or **+**. Lane 1 is on the driver's left. You can study different lanes and mid-road picks without building. **Build connects the full highway, with matching lane numbers at both ends.** It does not create a dedicated lane change, taper or merge.
5. Choose **G2 curve**, **Straight** or **Loop**. The green trace and charts describe the selected lane. The outlined temporary road shows the full native footprint. Inspect the price and any warnings before clicking **Build**.
6. **Defaults** keeps the roads. **Reset picks** clears both selections. **Cancel** or a right-click in the city discards the preview. A completed build is a normal, paid road. There is no custom undo.

### Shape controls

- **G2 curve** matches plan heading and signed curvature at the two contacts. Bend shifts the middle in 2 m steps. Positive bends go right. **Straight** draws the chord and permits construction only on nearly aligned approaches.
- **Loop** keeps both ends fixed. Choose the side, then change the radius in 1 m or 5 m steps. The circular core has a transition spiral on either side. The minimum button shows the geometric lower bound for the lane. The full-width road can need more room. No junction moves automatically. Turns outside 209–330°, self-crossings and fits that exceed the error limits are blocked.
- **Entry grade** changes in half percentage points. **Midpoint height** changes in metres. A central 16% transition blends the two grades. Hover over either chart to see the same station on the road, its signed turn direction, radius and height. Pink comb teeth show which way the road curves.

### Construction limits

Build requires the same unlocked, ground-level, one-way highway prefab and direction at both free ends. Noodle checks for stale lanes, changes to existing roads and buildings, disconnected sections, invalid game previews, disabled validation and insufficient funds. It uses conservative limits of 32–1,500 m of centreline, ±10% grade, at most 4 m of centreline deviation from terrain, and a minimum turn radius of the greater of 24 m and 1.5 road widths. These are Noodle limits. The game's construction checks still apply.

This version supports through roads. Mid-edge junctions, changing lane counts, sliding contacts, bridges and tunnels, G3 easing, Split, Divide and Move are outside the release. Left-hand traffic, modded highway types, busy cities and compatibility with the Development Playset remain unverified. Construction tests used the stock three-lane highway with right-hand traffic.

## Verification

Tested locally on Windows with Cities II **1.7.0f1 (1452.d68f) [6384.36357]**, Steam build 26983845. The tests used fresh Plains maps with subscribed mods disabled. The selected Skyve playset stayed unchanged.

| Built road | Length | Sections | Quoted and paid | Max plan error | Max height error |
| --- | ---: | ---: | ---: | ---: | ---: |
| S-curve with +0.50% entry grade | 213.751 m | 5 | 624 | 6.88 mm | 0.42 mm |
| Right loop with 76 m radius | 388.139 m | 10 | 1,152 | 2.04 mm | 0.00 mm |

The table compares regenerated road centrelines to their double-precision designs at intervals of at most 0.25 m. These are sampled maxima. Both roads had zero measured gaps at joins. The largest sampled heading errors were 0.02607° and 0.01471°. Signed curvature errors were 0.0000538/m and 0.0000767/m. A first pass let terrain reshape the vertical handles. The final tool restores the proposed heights on its own intact temporary courses before the game generates and validates the network.

The lane graph showed **A1 → B1, A2 → B2 and A3 → B3**, no opposing pieces or unsafe junction movements and no reverse link. A separate query of the game's personal-car pathfinder traversed every road in order and rejected the reverse trip. That query uses the game's routing graph. The lane test independently reads actual individual lane links. These checks ran while paused. Traffic volume and moving vehicle behavior were not tested.

A temporary game-data save and reload repeated the geometry and route checks. The independent reader also loaded a copy of the graded road in a second process without Noodle or Noodle.Core, verified all seven road edges including both approaches and repeated both routing checks. This test uses a transient game database instead of a normal launcher save slot. Manual testing covered the panel, grade adjustment, comb, shared cursor and Build. Cancellation left 258 permanent road edges, both lane snapshots and the treasury unchanged, with no temporary roads or definitions remaining.

### Reproduce the checks

```powershell
node test.cjs
node tools/test-panel.mjs
dotnet run --project Noodle.Tests -c Release
dotnet run --project Noodle.AdapterTests -c Release
dotnet build Noodle.Mod -c Release
dotnet build Noodle.Mod -c Smoke
.\tools\Start-Smoke.ps1 -RoundTrip
.\tools\Start-Smoke.ps1 -Loop -RoundTrip
```

The first automated run exports a test copy under its unique directory in `artifacts`. For an independent read, build with `dotnet build Noodle.Mod -c SaveCheck` and pass that run's `TestCity.bin` path to `.\tools\Start-Smoke.ps1 -CheckCopy`. The checker stages only RoadCheck. Automated runs quit after verification. For release packaging, `.\tools\Package-Local.ps1` bundles the five Windows files and refuses to overwrite an existing release.

The core suite matches 363 stations in 11 fixtures and exercises 200 mirrored loop cases, curved contacts and crossing rejection. Ten fixtures pass the native cubic fit. The 15 m loop has 5.85 m spirals and stays preview-only. Ordinary pieces have a 20 m minimum, with a 15 m fallback at loop boundaries. 28 adapter checks cover directed lane geometry, invalid picks, changing lanes and loop limits. The original 17 JavaScript baselines and the full prototype suite passed.

The installed toolchain uses .NET SDK 8.0.421, .NET Framework 4.8, C# 9 and the official CSII postprocessor. Build targets disable automatic deployment and publishing. The standalone panel uses the game's React and binding APIs. No extra mod or npm dependency is required.

[Original prototype](../../../prototype/Noodle.html) · [Porting goals](../../research/porting.md) · [Earlier preview](../0.1.0/notes.md) · [Network Tools comparison](../../research/network-tools.md)
