# Noodle 0.4.0 for Cities: Skylines II

> This build predates the Noodle name. Its ZIP and test records retain the original internal names. Keep the extracted folder and filenames together as supplied. The launchers in this workspace use the [current version](../../../README.md).

Windows build · [Unlocked practice map](../../../Play-Noodle.cmd) · [Test results](verification.md)

Draw a ramp between two live roads, turn a straight into a loop, peel off exit lanes, separate opposing directions or move a junction. Each tool previews the road at its actual width. Noodle checks the game's proposed lane connections before you can build.

[Built merges on both sides](images/24-Merges-built.jpg) · [One-lane preview](images/16-Balanced-merge.jpg) · [Two-lane preview](images/23-Two-lane-balance.jpg) · [Road picker](images/22-Connector-options.jpg) · [Five-lane split](images/14-Five-lane-split.jpg) · [Automatic loop](images/19-Loop-auto.jpg)

**To check the added lane**, open **Examples → Balanced ramp** on the practice map. Look for **Merge into lane 4 of 4** at B. Follow the orange line past the junction to see the new lane. With **Balance** still selected, change the connector to a two-lane one-way highway. The guides now lead into lanes 4 and 5. [See the built one-lane merge](images/25-Merge-right.jpg) or [check the car trips after reload](verification.md#which-lanes-did-the-cars-use).

## Try a one-lane ramp

1. On this PC, close Cities II, leave Steam running and double-click [Play-Noodle.cmd](../../../Play-Noodle.cmd). The practice map opens paused, with all milestones and tiles unlocked. The first example has an exit at **A** and a merge at **B**.
2. Open the road picker in **Connect**. Filter by **Highways** or search for a name. Each choice shows the road width and lanes in each direction. Choose **One-Lane One-Way Highway**. The highlighted lanes are numbered from the driver's left.
3. Leave **Keep** selected at both joins to preserve the through lanes. Choose **Balance** to subtract the ramp’s lanes after the exit and add them after the merge. This follows your choice of connector. Click **Balance** again to keep both roads unchanged. Choosing **Add**, **Remove** or **Keep** at either join returns both controls to manual. Check the proposed road and the lane counts at each end.
4. Drag the middle handle to shape the curve. Click a value to type. Pause briefly to preview the new number, then click away to finish. Escape cancels an edit. **Grade %** holds the entry slope. **Height m** holds the midpoint's rise or drop relative to A. The grade buttons step to the next half percentage point in either direction. For example, from 2.13%, **+** gives 2.5% and **−** gives 2%.
5. Hover over **Build** to check what's blocking the road or review any turn warning. **Build** commits the preview and charges the city. Noodle has no undo for completed construction.

Right-click on the map or click **Back** to undo one pick. With two picks it clears B and keeps A. With no picks left, right-click exits. **Close** ends the tool. **Reset** restores the design settings while keeping your selections.

## Choose roads and lanes

Open **Noodle** at the top left. **Connect** accepts two picks in travel order, including two straight roads that face away from each other. At an open end pick the exit at A and the entrance at B. Along a road, pick the outside lane facing the connector. Drag a point to reposition it. Picks near a free end snap to that end.

**Same road as A** follows the source prefab. Click **Change** for a different connector. **Highways** and **Streets** include the compatible Road Builder designs loaded in the city. Look for the width and direction below each road name. Search accepts names, lane counts and widths such as `6 m`. Use the direction filter or **Next** to browse. If you have just created or unlocked a road, reopen the tool to refresh its list.

Lane changes apply to the section immediately downstream of the selected point. They stop at the next existing node. Each changed section has its own **Change** button for choosing a compatible replacement. On two-way roads the count in the opposite direction stays the same. At B the orange guide follows the receiving lane. If a right-hand merge takes the highway from three to four lanes, it targets the new fourth lane. Lane 1 is the outside lane for a left-hand merge. For a two-lane ramp, **Balance** shows the exit and merge ranges. Lanes keep their order even when the ramp exits on the left and joins on the right. Changing to a connector that would remove all through lanes turns off automatic balancing.

## Fit a curve or a loop

- **Clothoid** uses transition spirals. G2 describes the continuity of position, direction and curvature at a join. **Advanced → Eased** also matches the rate of change of curvature for G3. The game receives fitted cubic Bézier curves.
- **Straight** requires the road directions to line up. **Bend** shifts the middle of a curve. The tools keep both picks when a shape cannot reach them. Switch shapes without starting over.
- **Loop** works with perpendicular, opposing or parallel directions. A backward destination suggests a loop unless you picked a shape explicitly. **Auto fit** calculates a radius from the joins and the road width. It can try nearby radii against the game preview. A manual radius can include decimals or exceed the slider scale. The available geometry and buildable area still matter.
- **Fixed** keeps both contacts. **Allow slide** can move them along straight sections to fit the loop. This can shorten an open end. The panel shows the distance moved at each join.
- **Profile** shows curvature and elevation. Hover over the graphs to locate the same point on the road. **Comb** shows the direction and strength of each turn.

## Split, Divide and Move

| Tool | Where to start | What changes |
| --- | --- | --- |
| **Split** | An open exit or a point on a straight road with two or more lanes in the chosen direction | Choose the exit side, lane count and both road types. The through road keeps the opposite outer edge. The branch opens into a parallel straight run. |
| **Divide** | The open end of a two-way road | Separate the directions into two one-way roads. Each carriageway keeps its direction and lane count. |
| **Move** | A node between two sections of the same road | Drag to the new position, then release to preview. Adjust the longitudinal and sideways offsets and the height. The far ends stay in place. |

**Taper length** sets where the new roads become parallel. **Straight run** sets the length from there to the end. **Height m** sets the change from the fork to the end of the branch or carriageway.

**Road gap** and **Median gap** measure the free space between road edges. Both accept 0 m. If the game rejects [touching edges](images/28-Zero-gap.jpg), try a slightly wider gap or adjust the taper. The two-lane practice split built with just [1 m of free space](images/30-One-metre-built.jpg).

For a five-lane highway, choose **Split → Right** with one exit lane. The 24 m original road narrows to a 20 m through road. Its centreline moves 2 m to the left, keeping the left edge fixed. Lanes 1–4 continue straight and lane 5 feeds the ramp. A two-lane left exit instead takes lanes 1–2 and retains the right edge.

## Practice and installation

**Examples** includes **Balanced ramp**, **5 → 4 + 1**, **Loop**, **U-turn**, **Curved ends**, **Bridge**, **Split**, **Divide** and **Move**. **Road sizes** shows the stock one- through five-lane highways. Each visit clears your picks. The prepared roads lead nowhere so you can experiment without traffic.

Practice uses a fresh Plains map with unlimited money by default. It temporarily disables autosave, audio and the subscribed-mod database. Keep the launcher window open. Quit Cities II normally without saving when finished. The launcher returns the temporary mod files to this workspace. It needs the installed mod tools and an empty local Mods folder. Run these options in PowerShell from this folder.

| Scenario | Command |
| --- | --- |
| Ramp between existing roads | `.\Play-Noodle.ps1` |
| Fourteen cached development packages with a custom ramp | `.\Play-Noodle.ps1 -Development -CustomRamp` |
| Through connection | `.\Play-Noodle.ps1 -Through` |
| Loop between straights | `.\Play-Noodle.ps1 -Loop` |
| U-turn or return | `.\Play-Noodle.ps1 -Hairpin` or `.\Play-Noodle.ps1 -ReturnLoop -Slide` |
| Crossing | `.\Play-Noodle.ps1 -Flyover` or `.\Play-Noodle.ps1 -Underpass` |

You can add `-Finite`, `-Mirror`, `-Left`, `-Eased` or `-Development` as appropriate. Development stages temporary local copies of the enabled cached packages. It leaves the selected Skyve playset in place.

For regular play, close Cities II, extract the Windows build, and copy the enclosed folder into `$env:CSII_LOCALMODSPATH`. Keep one copy installed and try a disposable city first. Local mods can load across playsets. The release excludes the practice setup and automated builds. To remove it, close the game and move its folder outside Mods. Built roads use the game's network components. Keep the provider of any custom road enabled when you reload that city.

## Checks and limits

The game previews the proposed roads and junctions. Noodle overlays a pavement guide with lane markings so the width stays visible while dragging or waiting for the game. Blue shows where traffic leaves A. Orange follows the receiving lanes at B. The guide does not guarantee a valid build. The game evaluates the route, cost and collisions. Noodle checks for changes to unrelated buildings or roads, missing lane paths and invalid or folded geometry. An amber **Build** flags a required movement the game considers unsafe. Hover for details. Some owned, upgraded or attached roads cannot be replaced safely.

Run `.\tools\Test-Noodle.ps1` for the offline suites. Add `-Game -Development` for one combined game run. You can [recheck the saved road edges](verification.md#repeat-the-checks) without opening the game. See the [verification notes](verification.md) for results and remaining limits.

[Original prototype](../../../prototype/Noodle.html) · [Porting goals](../../research/porting.md) · [Network Tools comparison](../../research/network-tools.md) · [Previous release](../0.3.0/notes.md)
