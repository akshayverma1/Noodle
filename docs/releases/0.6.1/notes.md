# Noodle 0.6.1 for Cities: Skylines II

> This build predates the Noodle name. Its ZIP and test records retain the original internal names. Keep the extracted folder and filenames together as supplied. The launchers in this workspace use the [current version](../../../README.md).

Windows build · [Unlocked practice map](../../../Play-Noodle.cmd) · [Practice with Road Builder](../../../Play-Development.cmd) · [Installation](#practice-and-installation) · [Game tests and measurements](verification.md)

Draw a road through points, connect lanes with a ramp or a loop, or reshape a stretch of existing road. Noodle previews the full road width and checks the lane connections Cities II proposes. Only **Build** changes the network.

With Anarchy installed, opening Noodle turns **Anarchy** on. Use its button in the title bar to switch it off for this session. Closing Noodle restores the previous setting. Anarchy allows tight or overlapping roads. Check the vertical clearance before building, since vehicles and road surfaces can clip through one another. The **Build** tooltip explains warnings.

To try it on this PC, leave Steam open, close Cities II and double-click [Play-Noodle.cmd](../../../Play-Noodle.cmd) for stock roads or [Play-Development.cmd](../../../Play-Development.cmd) for your Development Playset. Click the **Draw** tab to start a new road. For a prepared preview, choose **Examples → Draw** to edit a four-point curve or **Examples → Lane ends** to see an outer lane continue into a ramp. The practice city is disposable and starts unlocked.

[Shallow exit and merge](images/45-Shallow-ramp.jpg) · [On-ramp to lane 5](images/55-Guided-entry.jpg) · [Straight entry loop](images/46-Straight-entry.jpg) · [Built loop passing underneath](images/60-Release-loop-built.jpg) · [Radius at its limit](images/58-Release-radius-limit.jpg) · [Move five nodes](images/50-Move-together.jpg) · [Smooth](images/49-Smooth.jpg) · [Angled merge](images/52-Angled-merge.jpg) · [Draw](../0.5.0/images/41-Draw-review.jpg) · [Built ramps after traffic](images/57-Driven-ramps.jpg)

## Draw a road through points

1. Choose **Draw** and click **Change** to pick a road. The automatic option matches a snapped road. On empty ground it starts with a two-lane one-way highway when available.
2. Click on the map to add points. With **Snap** enabled, green rings mark open road ends within 8 m. The first straight section can snap to a map axis. Later points can line up with the previous section or turn a right angle. **Clothoid** and **Eased** let you change the curve while keeping your points.
3. Drag a handle and release to move it. Right-click removes one point. Choose **Reverse** to change which way traffic travels. The arrows show the result.
4. **Start height** is an offset from the ground. **Auto** sets a constant slope between the endpoint heights. Use **Grade %** for a slope or **Height m** for a fixed rise. When the last point snaps to a road, its height stays fixed and the height control sets the midpoint rise instead.
5. Double-click the final point, click the last point again, or choose **Finish** to [review the road and its cost](../0.5.0/images/41-Draw-review.jpg). Snapping the last point to an existing road finishes the draft automatically. You can still drag the points. Choose **Extend** to keep drawing from a free end or **Build** to place the road.

To extend a highway, click its open end and look for **Start snapped**. The start height then follows that road. [Preview a snapped extension](../0.5.0/images/40-Release-Draw.jpg) · [See the same extension after building](../0.5.0/images/44-Release-extension.jpg)

**Draw** snaps to open ends. To branch off the middle of a road or continue a lane that disappears at a width change, use **Connect**.

## Continue an ending lane as a ramp

1. Open **Connect** and leave **Snap** on. On the practice map, **Examples → Lane ends** already has both points selected. Right-click twice to pick them yourself.
2. At A, point near the outside of a three-lane road where it becomes two lanes. You can aim at the join itself or either section close to it. The highlighted lane and **Lane 1 ends** or **Lane 3 ends** confirm the pick. Use **Left** or **Right** to change the exit side without starting over.
3. At B, pick the beginning of an extra lane, an open entrance, or the side of a continuing road. If you pick a lane gain, check which lane **begins**. If B is on a continuing road, choose **Add** to create a receiving lane or **Keep** to merge into the existing road.
4. **Match the changing lanes** chooses a one-way connector for the number of lanes ending or beginning. If you already chose a road, Noodle keeps it. Use **Change** to choose a compatible connector. Check the blue exit and orange merge guides before building.

Snap reaches 8 m past the visible lane ends on both sides of the taper. It also picks up nearby open ends or lane changes when you approach from the grass. A direct road hit takes priority. Turn Snap off for close picks along a road. You can still select a junction directly.

An existing taper needs two road sections, a change in the lane count in the direction of travel and the same number of opposing lanes on both sides. On a centred taper the pointer normally chooses the outside lane. Use the side buttons to override it.

[**Align A** and **Align B**](../0.5.0/images/38-Align.jpg) shift the narrower road so its through lanes line up with the lanes on the wider road. Both are on by default. The panel shows the distance for each end. A centred three-to-two-lane highway typically needs 2 m. The wide road stays in place. A free far end moves with the narrower road. At a connected far end the road blends back to its original position and direction. Turn alignment off at either end to keep that section where it is.

## Try a one-lane ramp

1. Start with the practice map’s opening preview or choose **Examples → One-lane ramp**. It has an exit at **A** and a merge at **B**.
2. Open the road picker in **Connect**. Filter by **Highways** or search for a name. Each choice shows the road width and lanes in each direction. Choose **One-Lane One-Way Highway**. The highlighted lanes are numbered from the driver's left.
3. Leave **Keep** selected at both joins to preserve the through lanes. Choose **Balance** to subtract the ramp’s lanes after the exit and add them after the merge. This follows your choice of connector. Click **Balance** again to keep both roads unchanged. Choosing **Add**, **Remove** or **Keep** at either join returns both controls to manual. Check the proposed road and the lane counts at each end.
4. Drag the middle handle to shape the curve. Click a value to type. Pause briefly to preview the new number, then click away to finish. Escape cancels an edit. **Grade %** holds the entry slope. **Height m** holds the midpoint's rise or drop relative to A. The grade buttons step to the next half percentage point in either direction. For example, from 2.13%, **+** gives 2.5% and **−** gives 2%.
5. Hover over **Build** to check what's blocking the road or review any turn warning. **Build** commits the preview and charges the city. Noodle has no undo for completed construction.

Right-click on the map or click **Back** to undo one pick. With two picks it clears B and keeps A. With no picks left, right-click exits. **Close** ends the tool. **Reset** restores the design settings while keeping your selections.

## Choose roads and lanes

Open **Noodle** at the top left. **Connect** accepts two picks in travel order, including two straight roads that face away from each other. At an open end pick the exit at A and the entrance at B. Along a road, pick the outside lane facing the connector. Drag a point to reposition it. Picks near a free end snap to that end.

For ordinary picks, **Same road as A** uses the original road type. At a lane change the automatic choice follows the changing lanes. Click **Change** for a different connector. **Highways** and **Streets** include the compatible Road Builder designs loaded in the city. Look for the width and direction below each road name. Search accepts names, lane counts and widths such as `6 m`. Use the direction filter or **Next** to browse. If you have just created or unlocked a road, reopen the tool to refresh its list.

Lane changes apply to the section immediately downstream of the selected point. They stop at the next existing node. Each changed section has its own **Change** button for choosing a compatible replacement. On two-way roads the count in the opposite direction stays the same. At B the orange guide follows the receiving lane. If a right-hand merge takes the highway from three to four lanes, it targets the new fourth lane. Lane 1 is the outside lane for a left-hand merge. For a two-lane ramp, **Balance** shows the exit and merge ranges. Lanes keep their order even when the ramp exits on the left and joins on the right. Changing to a connector that would remove all through lanes turns off automatic balancing.

## Fit a curve or a loop

- **Clothoid** uses transition spirals. G2 describes the continuity of position, direction and curvature at a join. **Advanced → Eased** also matches the rate of change of curvature for G3. **Easing at each end** sets how much of the road gradually enters and leaves the bend. With 26% at each end, 48% remains in the middle. For an exit or merge on an existing road, **Advanced → Ramp angle** controls how far traffic turns as it joins. The default is [2° with Anarchy](images/45-Shallow-ramp.jpg) and 6° without it. Enter 0° to follow the lane tangent at the join. The game receives fitted cubic Bézier curves.
- **Straight** requires the road directions to line up. **Bend** shifts the middle of a curve. The tools keep both picks when a shape cannot reach them. Switch shapes without starting over.
- **Loop** crosses its own path exactly once. **Over** carries the return above the entry. **Under** puts the entry on top and brings the return underneath. Both can use an elevated deck. [This two-lane loop](images/60-Release-loop-built.jpg) returns under its own entry. **Level separation** measures the difference in road-surface height, initially 12 m. The profile marks both passes. **Grade %** and **Height m** control the lower pass relative to A for Over or to B for Under.
- You can pick both roads before choosing **Loop**. Try **Examples → Straight entry loop** to [see this from above](images/46-Straight-entry.jpg). When the two straight roads already point through a crossing with enough room for the deck, the approaches continue straight. Other layouts may need approach bends. For very close ends, Noodle can try both directions at the same radius. Selecting **Left** or **Right** fixes the direction.
- **Auto** calculates one starting radius from the distance between the picks and the road width. If both roads point through the same crossing, several loop sizes can use it. Drag the orange handle or the slider to resize the turn. You can also type a radius. The map handle, slider, typed value and step buttons stop together at the smallest turn that leaves room for the inside edge and the width of the crossing. That geometric limit is independent of traffic, other roads and the cost of construction. Changing roads or moving a pick recalculates the limit. With the road ends fixed, changing the height keeps the crossing in place. At a 90° crossing with the default spirals, the limit is [4.93 m for an 8 m road](images/54-Radius-stop.jpg) and [7.40 m for a 12 m road](images/48-Wider-loop.jpg). On [this angled crossing with a 12 m road](images/58-Release-radius-limit.jpg), the slider and map preview stop at 7.25 m. A very tight loop may still be too steep to build.
- **Other crossing** appears if another road comes closer to the loop than the two levels do to each other. For example, [this loop clears itself by 12 m but another road by only 0.5 m](images/53-Crossing-clearance.jpg). With Anarchy enabled, the warning lets you decide whether to build.
- **Keep fixed** holds the two picks. **Allow slide** can move them along straight sections to leave room for the climb. This can shorten an open end. The panel reports how far each pick moved. Existing junctions stay put.
- **Profile** shows curvature and elevation. Hover over the graphs to locate the same point on the road. **Comb** shows the direction and strength of each turn.

## Ramps, divided roads and curve editing

| Tool | Where to start | What changes |
| --- | --- | --- |
| **Ramp** | Pick the wider road at an open end or along a straight section | Choose **Off-ramp** for an exit or **On-ramp** for an entry. A free end determines the direction automatically. Choose the side, number of lanes and both road types. The through road keeps its opposite edge. |
| **Divide** | The open end of a two-way road | Separate the directions into two one-way roads. Each carriageway keeps its direction and lane count. |
| **Merge** | Pick the open ends of two one-way roads with opposite flows | Join the two approaches to a two-way road. Pick a matching road, then adjust the length, direction and lateral offset. The approaches can be parallel or angled. |
| **Move** | Drag a node between sections of the same road and release | **Together** moves nearby nodes by progressively less as you approach the edge of **Reach**. Junctions and changes of road type stop the move. **One node** holds all neighbors in place. |
| **Smooth** | Pick a start and end node along the same continuous road | Refit the curve while holding the ends and their directions. Adjust the bend, keep node heights or spread the elevation difference evenly. |

In **Ramp**, a blue guide follows each lane that leaves the wider road. The orange guides show which lanes receive an on-ramp. For example, on a five-lane highway a right-hand entry follows [lane 5](images/55-Guided-entry.jpg) or [lanes 4 and 5](images/56-Two-entry-lanes.jpg). Switching from **Off-ramp** to **On-ramp** at an interior point keeps that point fixed and puts the taper on the opposite side of it.

**Taper length** sets where the new roads become parallel. **Straight run** sets the length from there to the end. **Height m** sets the change from the fork to the end of the branch or carriageway.

**Road gap** and **Median gap** measure the free space between road edges. Both accept 0 m. The unlocked development map supports touching edges in both the five-lane ramp and the divided road examples. If the game objects to a particular junction, increasing the gap or lengthening the taper can help.

For a five-lane highway, choose **Ramp → Off-ramp → Right** with one exit lane. The 24 m original road narrows to a 20 m through road. Its centreline moves 2 m to the left, keeping the left edge fixed. Lanes 1–4 continue straight and lane 5 feeds the ramp. A two-lane left exit instead takes lanes 1–2 and retains the right edge.

## Practice and installation

The practice map opens paused with all milestones and tiles unlocked. **Examples** includes **Draw**, **Balanced ramp**, **5 → 4 + 1**, **Lane ends**, **Lane begins**, **Loop over**, **Loop under**, **Curved ends**, **Bridge**, **Straight entry loop**, **Off-ramp**, **On-ramp**, **Add a lane**, **Divide**, **Merge parallel**, **Merge angled**, **Move**, **Move together** and **Smooth**. **Road sizes** shows the stock one- through five-lane highways. Each visit replaces your current draft. The prepared roads lead nowhere so you can experiment without traffic.

Practice uses a fresh Plains map with unlimited money by default. It temporarily disables autosave, audio and the subscribed-mod database. Keep the launcher window open. Quit Cities II normally without saving when finished. The launcher returns the temporary mod files to this workspace. It needs the installed mod tools and an empty local Mods folder. Run these options in PowerShell from this folder.

| Scenario | Command |
| --- | --- |
| Ramp between existing roads | `.\Play-Noodle.ps1` |
| Fourteen cached development packages with a custom ramp | `.\Play-Noodle.ps1 -Development -CustomRamp` |
| Through connection | `.\Play-Noodle.ps1 -Through` |
| Loop between straights | `.\Play-Noodle.ps1 -Loop` |
| Return below the entry between two eastbound roads | `.\Play-Noodle.ps1 -ReturnLoop -LoopUnder` |
| Crossing | `.\Play-Noodle.ps1 -Flyover` or `.\Play-Noodle.ps1 -Underpass` |

You can add `-Finite`, `-Mirror`, `-Left`, `-Eased` or `-Development` as appropriate. [Play-Development.cmd](../../../Play-Development.cmd) is a shortcut for `-Development`. This stages temporary copies of the enabled cached packages and leaves the selected Skyve playset in place. To use a Road Builder design, click **Change** and search for its name among the highways or streets.

For regular play, close Cities II, extract the Windows build, and copy the enclosed folder into `$env:CSII_LOCALMODSPATH`. Keep one copy installed and try a disposable city first. Local mods can load across playsets. The release excludes the practice setup and automated builds. To remove it, close the game and move its folder outside Mods. Built roads use the game's network components. Keep the provider of any custom road enabled when you reload that city.

## Checks and limits

The game previews the proposed roads and junctions. Noodle overlays a pavement guide with lane markings so the width stays visible while dragging or waiting for the game. Blue shows where traffic leaves A. Orange follows the receiving lanes at B. The guide does not guarantee a valid build. The game evaluates the route, cost and collisions. Noodle checks for changes to unrelated buildings or roads, missing lane paths and invalid or folded geometry. An amber **Build** flags low clearance or a required turn the game considers unsafe. Hover for details. Some owned, upgraded or attached roads cannot be replaced safely.

Run `.\tools\Test-Noodle.ps1` for five offline suites, including a replay of the saved junctions, loops and Draw roads. Add `-Game -Development` for one combined game run. You can [recheck the saved road edges and deck heights](verification.md#repeat-the-checks) without opening the game. See the [verification notes](verification.md) for results and remaining limits.

[Original prototype](../../../prototype/Noodle.html) · [Porting goals](../../research/porting.md) · [Network Tools comparison](../../research/network-tools.md) · [Previous release](../0.5.0/notes.md)
