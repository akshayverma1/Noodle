# Noodle 0.7.0 for Cities: Skylines II

> These notes cover an earlier release. See the [current Noodle guide](../../../README.md) and [latest tests](../../testing.md).

[Play with the Development playset](../../../Play-Development.cmd) · [Play with stock roads](../../../Play-Noodle.cmd) · Windows build · [Test report](verification.md) · [Panel review](panel-review.md)

Pick a lane, draw a road or reshape a stretch of existing road or railway. Noodle shows the proposed network in Cities II. Only **Build** changes the network.

![The Noodle toolbar with a one-lane ramp between two highways](images/46-game-noodle.jpg)

## Try it on an unlocked map

With Steam running and Cities II closed, open **Play-Development.cmd**. The launcher uses temporary local copies of the cached Development packages, including Anarchy and Road Builder. **Play-Noodle.cmd** opens the stock version. Both open a fresh, paused Plains map with all milestones and tiles unlocked. Keep the launcher open until you quit the game. Use the practice launcher before installing a copy in the game’s local Mods folder.

1. Open **? Help** and choose **Lane ends**. Follow the outside lane of the three-lane highway. It continues into a one-lane ramp while the other two stay on the main road.
2. Drag a coloured handle, change a number or pick a different road. Hover over a control to see how it works. The game shows its construction cost near the pointer.
3. **Right-click** to undo one pick. Close with **×** to put the draft away. Click the **N** road icon at the top left or press **Ctrl + Shift + R** to resume it in the same city.
4. Choose **Build** to commit the preview. Save before major edits in a real city. Right-click only affects an unfinished draft, and Noodle has no undo after construction.

The [practice examples](images/47-game-help.jpg) replace your draft. The camera shortcuts **Road sizes** and **Centre** also clear the selection. A regular installation has context help without the practice map controls.

## Controls

- **Road picker** shows the road name, width and lane directions. Search by name, width or lane count. Road Builder roads appear beside stock roads with the same use. A change in lane count needs a compatible unlocked road.
- **Snap** controls the available kinds of snapping for the current tool. Drag A or B on the map to change a lane or move a join. The coloured badges follow the selected lanes.
- **Elevation step** uses 10, 5, 2.5 or 1.25 m. Choose **Grade %** to keep a slope as the length changes or **Height m** to specify the vertical change. Grade buttons snap in half-percent steps. Type exact values directly, including negative numbers. Enter confirms a field and Escape cancels the edit.
- **Underground** shows tunnels and lets you pick buried roads and tracks. Switch it off to work on the surface.
- **Anarchy** starts on when available. Click its symbol to toggle it. Closing Noodle restores Anarchy’s prior state. An amber Build button carries a warning. Hover before committing, especially at low crossings. Anarchy can allow overlapping geometry.
- **Advanced** contains detailed curve controls, profile graphs, the curvature comb and **Restore defaults**. Restoring settings keeps your picks. In Slope the vertical profile is always in view.

## Connect and Loop

Select a lane at A and a destination at B, then choose **Curve**, **Straight** or **Loop**. You can change shape without losing the picks. The **Connector road** dropdown lets a one-lane ramp connect two wider roads. At a three-to-two lane change, aim for the lane that disappears. At a two-to-three lane change, aim for the new lane.

**Main road lanes** shows each change in the direction of travel. **Balance** assigns the connector’s lane count to the exit and merge when suitable road variants are available. A one-lane exit can change 5 → 4 at A. Its matching entrance can change 2 → 3 at B. To share a lane, choose **Keep**. Adjust either end independently with **Remove**, **Keep** or **Add**. For an existing lane change, use **Align** to move the narrower section sideways if its retained lanes are off-centre.

**Loop** makes one crossing. **Over** puts the return above the entry. **Under** puts the entry above the return. **Auto** fits the radius. Drag the rim or enter a value to resize the loop. The handle, slider and number stop at the calculated lower limit for the current fit. Drag the centre to move the circle or use **Recenter loop** to restore the balanced location.

**Fixed** keeps both picks. **Allow slide** can shift joins along straight approaches to give a climb more room. If two short approaches meet too close to a pick for the full bridge width, try **Allow slide**. The panel shows how far each end moved. Review any shortening before building.

The stock highway default is **8.75 m** between the two surfaces. This is the first 1.25 m increment at or above the stock 8 m elevated threshold. The selected elevation step governs subsequent button adjustments. A crossing involving a railway also needs at least **8.75 m** for a warning-free design. If the game fills in the crossing with a wall instead of a bridge, raise the clearance. The 7.5 m test crossing produced a wall. Custom roads and uneven terrain can need more. Check the actual deck and any pillars, especially with Anarchy on.

### Advanced curve settings

- **Clothoid** changes curvature at a constant rate along a transition. **Bloss** eases that rate at both ends. On a straight-to-arc transition it uses a cubic curvature profile. At an existing curve the profile also matches the rate of change at the join. G2 means matching position, direction and curvature at a join. A clothoid is one way to do that.
- **End transitions** applies to each end of a Curve. At 25%, the first and last quarters transition into and out of the bend. **Spiral length** on a Loop is relative to its radius.
- **Ramp angle** controls how sharply a branch leaves or joins the selected lane. **Auto** uses a shallower join with Anarchy. A zero angle follows the lane tangent.
- The **curvature comb** draws longer lines where the bend is tighter. Move across a profile graph to find the corresponding place on the route.

## Ramp, Divide and Merge

**Ramp** brings an exit or entrance alongside a main road. Pick a straight stretch, select **Off-ramp** or **On-ramp** and choose the side as seen by a driver. At an open road end the traffic direction determines the choice. Pick the actual road types for the branch and main road.

| Main road lanes | At an exit | At an entrance |
| --- | --- | --- |
| Auto | Use existing lanes first, otherwise widen or share | Use a compatible narrower approach, otherwise widen or share |
| Add | Widen before the exit | Widen after the merge |
| Keep | Share the outer lane | Merge into the outer lane |
| Remove | Narrow the road after the exit | Narrow the road before the merge |

The number on **Add** or **Remove** is the ramp lane count. The arrow above the buttons shows the result. The opposite edge stays aligned when the main road changes width.

Drag **Road gap**, **Taper length** and **Straight run** on the map, or type a distance. A gap of 0 m makes the edges touch. The taper stays level through the first node and the grade eases in along the straight run. Extending that run makes a gentler rise possible. An off-ramp ends parallel to the main road.

**Divide** takes an open two-way end and gives each direction its own road. **Median gap** is measured edge to edge. **Merge** continues two opposing one-way ends as one two-way road. They can be parallel or angled. Use a compatible two-way road with the correct lane count in each direction. Adjust the side offset and turn to position it.

[Five-lane exit](images/33-built-five-lanes.jpg) · [Widened entry](images/31-built-widened-entry.jpg) · [Graded ramp](images/32-built-graded-exit.jpg)

## Draw, Move and Smooth

**Draw** follows terrain by default. Click to place points and drag them to reshape the path. Press **[** or **]** to lower or raise the next point by the chosen step. Click the first point again to [close the road](images/35-built-ring.jpg). Click the last point, choose **Finish** or press Enter to review an open road. **Extend** returns to placing points. One-way roads can be reversed.

**Move** lets you drag an existing node and release it to review the change. **Together** spreads the change to nearby nodes, with less movement farther away. Set the reach or choose a single node. **Smooth** fits a continuous curve between two existing nodes without changing the ends. Choose whether to preserve intermediate heights or even out the slope.

## Slope for roads and railway tracks

Pick the first and last nodes of one continuous run. The height changes along the existing bends. The horizontal route, node count and type stay the same. Work between junctions on a consistent road or track type.

![In-game slope preview with the two grades, a level section and two orange handles](images/55-slope-grades.jpg)

| Shape | What you control |
| --- | --- |
| Fixed ends | Keep A and B where they are and smooth the climb or descent between them. |
| Crest or dip | Pick a height relative to A or the approach grade. Drag the orange handle to an interior node. Add a **Level run** towards B for a bridge or tunnel, then drag its end. |
| Free end | Hold one end in place and move the other. A positive rise lifts the open end. The graph always reads from A to B. |

**Ease length** sets the distance over which the grade changes. **Auto** uses a quarter of the run at each end. With a crest or dip, it uses a quarter of the shorter approach. Zero gives a constant grade on each leg. The target profile uses parabolic vertical transitions. Cities II draws cubic sections through the original nodes, so very sparse runs have less room to reproduce the easing.

To try a bridge, open **Help → Slope up** on the practice map and add one **Level run** step. Drag the two orange markers to choose the start and end of the flat section. Watch the two percentages in the side view. If the descent gets too steep, move the second marker towards A or pick a more distant B. A longer flat deck leaves less room for the approaches.

For a railway crossing, a rise of 8.75 m from A gives that much clearance only if A and the crossing track are level. Check the [open span over the tracks](images/57-clear-rail-bridge.jpg). A negative value creates a dip. Choose enough depth for tunnel portals and use **Underground** to inspect the result.

## Practice and installation

Practice uses a fresh Plains map with unlimited money by default. It temporarily disables autosave, audio and the subscribed-mod database. Keep the launcher window open. Quit Cities II normally without saving when finished. The launcher returns the temporary mod files to this workspace. It needs the installed mod tools and an empty local Mods folder. Run these options in PowerShell from this folder.

| Scenario | Command |
| --- | --- |
| Ramp between existing roads | `.\Play-Noodle.ps1` |
| Fourteen cached development packages with a custom ramp | `.\Play-Noodle.ps1 -Development -CustomRamp` |
| Through connection | `.\Play-Noodle.ps1 -Through` |
| Loop between straights | `.\Play-Noodle.ps1 -Loop` |
| Return below the entry between two eastbound roads | `.\Play-Noodle.ps1 -ReturnLoop -LoopUnder` |
| Crossing | `.\Play-Noodle.ps1 -Flyover` or `.\Play-Noodle.ps1 -Underpass` |

You can add `-Finite`, `-Mirror`, `-Left`, `-Eased` or `-Development` as appropriate. [Play-Development.cmd](../../../Play-Development.cmd) is a shortcut for `-Development`. This stages temporary copies of the enabled cached packages and leaves the selected Skyve playset in place. To use a Road Builder design, click the road picker and search for its name among the highways or streets.

For regular play, close Cities II, extract the Windows build and copy the **Noodle** folder into `$env:CSII_LOCALMODSPATH`. Keep a single copy installed. Move older builds out of Mods first. Try it on a disposable city. Local mods can load across playsets. The release excludes the practice setup and automated tests. To remove it, close the game and move the folder outside Mods. Built roads use the game’s network components. Keep the provider of any custom road enabled when you reload that city.

## Before building

While the game prepares the network, Noodle draws a guide with the road width and markings. The game’s junctions, surfaces and supports can differ. Check the full preview. Noodle checks for displaced roads, missing lane paths and changes to unrelated buildings or roads. Upgrades, buildings or other attachments can prevent some changes. Cities II may leave short gaps or crossing lines in the paint at a split even when traffic follows the correct lanes.

Run `.\tools\Test-Noodle.ps1` for six offline suites, including a replay of the saved junctions, loops and drawings. See the [test report](verification.md) for game results, reproduction steps and limits. The [original 2D prototype](../../../prototype/Noodle.html) and fixtures remain available for comparison.
