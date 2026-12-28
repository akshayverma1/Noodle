# Network Tools and Noodle

## Coverage in 0.8

Noodle covers directed connections, ramps, self-crossing loops, Draw, Divide, Merge, Move, Smooth and Slope. Network Tools remains useful for **Add Node**, **Remove Node**, **Super Node** and **Generate** for grids, circles and ovals, alongside its network filters and view controls. The [Network Tools list](https://github.com/lucarager/CS2-NetworkTools#tools) also lists Slide Node as upcoming. Noodle's **Move** can insert a node while dragging. **Slope** can redistribute nodes to place a height transition. Both operate within their specific editing tasks.

## Parallel copies

[Smooth → Advanced → Parallel copy](../guide.md#smooth) makes a same-type companion to the selected run. It uses the existing curves directly, preserves the source and applies the edge gap on the chosen side looking from A towards B. Select the traffic direction separately. For general parallel construction with other network types, use Network Tools.

For a path of signed curvature `k`, let `d` be the signed distance to the copy’s centreline, positive towards the right in Noodle’s plan coordinates. Differentiating `p(s) + d n(s)` along the source multiplies the tangent by `1 − d k(s)`. The offset curvature is `k / (1 − d k)`. Even when the original curvature varies linearly with distance, the copy generally does not have that property. Inside a sharp bend the scale can reach zero. At that point the offset folds back on itself.

The installed Network Tools 1.7.0 parallel implementation shifts cubic endpoints and scales the handles using a length ratio. In a separate numerical model of that construction, a 12 m offset of an 80 m reversing transition from −1/90 to +1/90 per metre drifted by about 29 cm. The figure describes that cubic model only. The in-game measurements below cover Noodle.

[ParallelFit](../../src/Noodle.Core/ParallelFit.cs) evaluates the actual normals and adjusts grade to preserve the corresponding heights. It fits native cubics, subdivides as needed and checks for folds at the inside edge. The [offset tests](../../tests/Noodle.Tests/ParallelTests.cs) measure spacing by independently intersecting the fitted sections with the original normals. A discontinuous corner needs smoothing first. This is why the option lives alongside Smooth.

## Earlier integration decision

**Decision, 25 December 2026.** Use a standalone Noodle tool with a separate double-precision solver. Connect in Network Tools would require replacing its node selection, endpoint state and curve generators to support editing two directed lanes. Noodle reads the physical lanes and draws a temporary guide while picking. Once both picks are in place, a single road plan supplies the game's temporary preview and Apply operation.

**Coexistence.** The 0.6 development build and 0.6.1 release loaded alongside Network Tools 1.7.0, Road Builder 0.8.1 and Anarchy 1.8.1. Both Connect and Draw built roads with the same 6 m custom highway. The saved roads passed the independent reload. The [test results](../testing.md) include the lane mappings and traffic checks. The Network Tools comparison below describes the installed code. The construction tests exercise Noodle.

## Versions checked

- The original **Default Playset** in `playset_config.json` enables [Network Tools](https://mods.paradoxplaza.com/mods/133736/Windows) and [Unified Icon Library](https://mods.paradoxplaza.com/mods/74417/Windows). The local cache lists Network Tools **1.7.0** (`133736_56`) and the UIL assembly reports **1.0.15** (`74417_18`). Older Network Tools folders also exist. The 10 December `Logs/NetworkTools.log` records loading 1.7.0.0.
- Inspected `133736_56/NetworkTools.dll` with ILSpy. Its SHA-256 is `5754AB300A9E1FBFC2498B8BCA6DF0707EC11A6B1837BCDA74DAF4ED7C0F47DA`. The packaged PDB points to [5a4c8df](https://github.com/lucarager/CS2-NetworkTools/commit/5a4c8dfef850bb76bfa5c3baf75e9c07f6b3679a). The [public main revision checked](https://github.com/lucarager/CS2-NetworkTools/commit/2ec9cb94166d1d7d153a400c6d8b02f88223917b) is `2ec9cb94166d1d7d153a400c6d8b02f88223917b` from 18 December. Its [project](https://github.com/lucarager/CS2-NetworkTools/blob/2ec9cb94166d1d7d153a400c6d8b02f88223917b/NetworkTools.Mod/NetworkTools.csproj) declares **1.6.0**.
- The five [Connect system files](https://github.com/lucarager/CS2-NetworkTools/tree/2ec9cb94166d1d7d153a400c6d8b02f88223917b/NetworkTools.Mod/Systems/Tools/Connect) covering parameters, lifecycle, update, jobs and job methods, plus all three generators, matched between those revisions. Their SHA-256 digests were present in the installed PDB after allowing for line endings. This checks those files only. The comparison below is based on code inspection. The construction and traffic checks below concern Noodle only.

## Why an existing curve can already look smooth

The installed Network Tools 1.7.0 Connect generators use cubic Béziers and circular arcs. The separate `CurveSmoothTransform` in that build has empty processing methods. I found no clothoid fitter in either code path. A pair of curves that share a tangent can already look smooth from above. At the join the rate of turning can still jump. On a clothoid, curvature changes at a constant rate per metre. Try Noodle’s curvature comb to see how the turn develops along the road.

## How Connect works

| Concern | Network Tools 1.7.0 | Noodle 0.6.1 |
| --- | --- | --- |
| Selection | [Node raycast](https://github.com/lucarager/CS2-NetworkTools/blob/2ec9cb94166d1d7d153a400c6d8b02f88223917b/NetworkTools.Mod/Systems/Tools/Connect/ConnectToolSystem.Update.cs) accepts two distinct nodes. Right-click removes the last one or exits. A lane prefab in the job describes the output type. It carries no pair of selected traffic lanes. | Keep both picks and edit either lane. Snap to lanes at an existing width change. Align the through lanes independently at each end. At a merge, target the new outer lanes on the replacement road. |
| Shape | [Generators](https://github.com/lucarager/CS2-NetworkTools/tree/2ec9cb94166d1d7d153a400c6d8b02f88223917b/NetworkTools.Mod/Systems/Tools/Connect/Generators) use one cubic Bézier, two cubics with a shared midpoint, or an arc approximated by cubics with optional straights. Handles edit the shape. | Fit from lane poses, including signed endpoint curvature. Calculate the loop radius and its lower limit from the road geometry. Keep both approaches straight when their directions meet. Draw accepts a sequence of points and open ends. Smooth refits a chain of existing sections between two nodes. |
| Validation | [UI Apply state](https://github.com/lucarager/CS2-NetworkTools/blob/2ec9cb94166d1d7d153a400c6d8b02f88223917b/NetworkTools.Mod/Systems/UI/UISystem.Update.cs) checks node count, readiness, mode and the [game error query](https://github.com/lucarager/CS2-NetworkTools/blob/2ec9cb94166d1d7d153a400c6d8b02f88223917b/NetworkTools.Mod/Systems/Tools/Base/BaseToolSystem.cs). Anarchy can disable vanilla validation. These checks do not establish directed lane routing. | Check the proposed roads, selected lanes, through movements, cost and unintended changes. With Anarchy enabled, warn about low clearance at other crossings and keep the loop’s own levels distinct. |
| Output | [Preview and manual Apply](https://github.com/lucarager/CS2-NetworkTools/blob/2ec9cb94166d1d7d153a400c6d8b02f88223917b/NetworkTools.Mod/Systems/Tools/Connect/ConnectToolSystem.JobMethods.cs) schedule the [same definition job](https://github.com/lucarager/CS2-NetworkTools/blob/2ec9cb94166d1d7d153a400c6d8b02f88223917b/NetworkTools.Mod/Systems/Tools/Connect/ConnectToolSystem.Jobs.cs). Apply sets the game's apply mode and resets the tool. | Use the validated temporary roads for a single manual Apply. Back rewinds one pick and Close clears the preview. |

## Build implications

The [development guide](https://github.com/lucarager/CS2-NetworkTools/blob/2ec9cb94166d1d7d153a400c6d8b02f88223917b/README.md#development) and [contribution guide](https://github.com/lucarager/CS2-NetworkTools/blob/2ec9cb94166d1d7d153a400c6d8b02f88223917b/CONTRIBUTING.md) describe a solution build with a common submodule, generated bindings, Node and a React/TypeScript UI. The machine has `CSII_TOOLPATH`, SDK 8.0.421, Node 24.15.0 and cached .NET Framework 4.8 reference assemblies (NuGet 1.0.3). The conventional Windows 4.8 targeting-pack path was absent.

The local `Mod.targets` runs `DeployWIP` after build and removes the target mod directory before copying output. A default upstream build could introduce a second Network Tools installation. No upstream solution was built, installed or published for this comparison. No upstream code was incorporated. Future reuse must retain the [Network Tools MIT notice](https://github.com/lucarager/CS2-NetworkTools/blob/2ec9cb94166d1d7d153a400c6d8b02f88223917b/LICENSE.txt) and, if applicable, the [common library's separate MIT notice](https://github.com/lucarager/CS2-LucaModsCommon/blob/d5e28d757defd44d05b9ff157754f31655550d56/LICENSE), with other dependencies reviewed individually.
