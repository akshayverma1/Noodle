# Noodle 0.1.0 · Connect preview

> This build predates the Noodle name. Its ZIP and test records retain the original internal names. Keep the extracted folder and filenames together as supplied. The launchers in this workspace use the [current version](../../../README.md).

Windows build · [In-game screenshot](images/Plains-preview.jpg) · Test log · [Network Tools comparison](../../research/network-tools.md)

Noodle previews a connection between two directed lanes on one-way highway segments. It reads the game's lane curves and draws a temporary overlay. There is no Apply operation, network editing, save data or publishing step.

## Use the preview

Open **Noodle** in the upper left of the city view. Click a lane on the starting highway, then a lane on a different segment ahead. The cyan and orange marks show A and B. White arrows show the direction of travel along the green preview. An opposing pick leaves A selected.

- Use **−** and **+** beside either lane to move across that highway at the same position. Lane 1 is the driver's left. A pick within 8 m of a free end snaps to that end. Shared junctions are never moved.
- **G2 curve** matches the selected lanes' plan tangents and signed curvatures. **Bend** moves the middle in 2 m increments. Positive values bend right. **Comb** displays signed curvature. **Straight** uses the endpoint chord and can leave a kink.
- **Entry grade** changes by 0.5 percentage points. **Midpoint** changes by 1 m and recalculates the grade. Exit grade follows the two endpoint heights and the horizontal path length. This does not enforce road, grade or clearance limits.
- **Defaults** keeps the selections and resets the shape. **Reset picks** starts a new pair. **Cancel** or right-click in the city clears the overlay and returns to the default tool.

## Run locally

For a temporary run on this Steam installation, start Steam and close Cities II. Run these commands in PowerShell from the workspace. The script expects the local Mods folder to be empty and refuses to replace any contents.

```powershell
dotnet build Noodle.Mod -c Smoke
.\tools\Start-Smoke.ps1
```

The script stages only the test package, starts a **new, unsaved Plains map**, and skips the subscribed-mod database for this process. It leaves the Skyve selection alone. The test pauses the simulation, suspends autosave for this process, exercises the preview, then frames a real pair of highways for mouse checks. Wait for the camera to settle before interacting. The test exits **three minutes after map load**. Leave the script running until it returns the staged folder and log to a unique directory under `artifacts`. Use this session only for the disposable map.

For regular local use, the release ZIP contains a single folder. With the game closed, it can be placed under `$env:CSII_LOCALMODSPATH`. Local mods can load across playsets. Move the folder back outside Mods after testing. The release contains no test runner, camera positioning, autosave override or timed exit. The build does not install it automatically.

## Build and checks

```powershell
node test.cjs
node tools/test-panel.mjs
dotnet run --project Noodle.Tests -c Release
dotnet run --project Noodle.AdapterTests -c Release
dotnet build Noodle.Mod -c Release
```

The mod uses the installed `CSII_TOOLPATH` template properties, entity generators and postprocessor. The project overrides automatic deployment and disables publishing. Windows needs the two managed DLLs, `Noodle_win_x86_64.dll`, `Noodle.mjs` and `Noodle.css` from `Noodle.Mod/bin/Release/net48`. The UI uses the game's React and binding API directly. No npm install is needed.

| Project | Purpose |
| --- | --- |
| Noodle.Core | Double-precision clothoid fit, station sampling and vertical profile. Targets .NET Framework 4.8 and .NET Standard 2.1. |
| Noodle.Mod | Live lane queries, coordinate conversion, two retained selections, input, overlay and UI. |
| Noodle.Tests | .NET 8 console tests against the frozen reference poses and samples. |
| Noodle.AdapterTests | .NET Framework console tests of synthetic lane cubics using the installed math assemblies. |
| tools | Panel checks and an opt-in in-game test compiled only in Smoke builds. |

## Verification on 25 December 2026

The installed Windows game was **1.7.0f1 (1452.d68f) [6384.36357]**, Steam build **26983845**, Unity player **2022.3.71f1**. The local mod project uses Unity **2022.3.62f2**, Entities **1.3.10**, the **1.0.0** C# template, SDK **8.0.421**, C# 9 and cached .NET Framework 4.8 reference assemblies. The game postprocessor completed with zero build warnings or errors. Node **24.15.0** ran the reference suite. This checks installed files and a working build, not every indicator on the Options screen.

All 17 JavaScript baselines and the full prototype suite passed. The C# solver matched all 33 stations in each of six fixtures, including position, heading vector, signed curvature and elevation. The largest absolute difference was 1.42 × 10⁻¹³ at a 10⁻⁷ tolerance. The two starter lengths were **215.667392708 m** and **200.000000000 m**. The 23 adapter checks include the three-lane fixture edits A2 → A3, then B1 → B2. The panel test covers command dispatch and disabled states.

The final live test used right-hand traffic and two real two-lane highway sections on Plains. The game registered only Noodle and Noodle.Core as code mods. The on-disk Default Playset remained selected. The Development Playset was available but was not activated.

| In-game operation | A | B | Plan length |
| --- | --- | --- | --- |
| Pick both highways | 2 | 1 | 194.294 m |
| Change only A | 1 | 1 | 193.704 m |
| Change only B | 1 | 2 | 193.242 m |

After cancellation, the test compared both lane snapshots with the live game and counted the same 256 road edges. Manual mouse checks confirmed the toolbar, direct raycasts, rejection of an opposing lane, lane edits, arrows, straight mode, bend, midpoint, curvature comb, reset, Cancel and right-click. The [screenshot](images/Plains-preview.jpg) shows a second pair of mouse picks at slightly different stations. It also shows a former Escape hint. The automated Escape key did not dismiss the tool, so the packaged hint now recommends right-click. The final hint and reserved hover space were checked with the panel test after the live run.

An early launch with `--disablePdxSdk` failed in the game's editor initialization. The working launcher keeps the SDK available and uses `--disableModding --disableCodeModding-` in that order. Two early builds exited with an access violation on activation. After replacing the raw panel binding with a serialized value, two isolated runs exited normally, including one with the panel active throughout. The exact native crash cause was not established.

The test package was returned to the workspace. No saves were created or changed in the local save inventory. The playset configuration checksum stayed identical. The game rewrote settings files on exit. All sections of `Settings.coc` matched the original checksum when restored to their prior order in memory.

**Still to test** — physical keyboard shortcuts, live three-lane free ends, lane drops and lane regeneration, left-hand traffic, modded highways, and compatibility with Network Tools and the other Development Playset mods. The preview does not check terrain, collisions, junction routing, cost or whether the game can construct the curve. Native construction and save/reload checks belong to the next milestone in [PORTING.md](../../research/porting.md).
