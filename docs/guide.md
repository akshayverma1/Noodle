# Noodle tool guide

[Online guide](https://github.com/akshayverma1/Noodle/wiki) · [What can I select?](#what-can-i-select) · [Move](#move) · [Draw](#draw) · [Connect](#connect) · [Paths](#paths) · [Tracks](#tracks) · [Loop](#loop) · [Ramp](#ramp) · [Divide and Merge](#divide-and-merge) · [Slope](#slope) · [Smooth](#smooth) · [Parallel](#parallel) · [Settings](#settings)

Click the bowl at the top left or press **Ctrl + Shift + N** to show the toolbar. The launcher animates once when you first open the toolbar. The bowl in the panel stays still. Use the same button or shortcut to put Noodle away. Change the shortcut in **Options → Noodle → Keyboard shortcuts**.

Hover over a tool to see what to pick. Click the bowl beside the tool name to open **About Noodle** for the installed version, documentation, feedback, credits and a link to support the project.

**Esc** closes the tool and leaves the toolbar visible, just like **×** or clicking the active tool. It cancels a field edit, a pending move or a history review first. In About, Esc closes that panel. Choose the same tool to resume your draft. **Right-click** steps back one pick or returns to the toolbar when there are no picks left. Switching tools usually starts a fresh draft.

**Reset** appears when you change a tool value. It restores the defaults for the current draft and keeps the points you picked, the connection shape and your edit history. For example, you can return to automatic grades and lane choices without picking A and B again. Draw keeps your points and clears their elevation offsets. Move discards the pending displacement. Your saved settings and view options stay as they are.

Use **Anarchy**’s own button or shortcut to change its settings. Noodle follows your choice, including when you switch tools or close the panel. Cities II decides whether a collision, steep grade or low crossing prevents construction.

## What can I select?

In **Connect**, **Merge**, **Slope**, **Smooth** and **Parallel**, click a selected **A** or **B** in the panel to pick a new point. The other point stays put. Click the same letter again, right-click or press **Esc** to keep the original selection.

In **Slope**, **Smooth** and **Parallel**, click A to see which nodes can be B. Grey circles mark available ends. Hover to see the route and click to keep it outlined. Pick B on the arm you want. Noodle measures the shortest route in metres. Hover over a segment to include that approach, or click directly on a node. To extend or shorten the route, click another grey node. A stays put. Right-click to go back one step.

| Tool | What determines the selection |
| --- | --- |
| Slope | Follow the connected network through road changes and junctions. A road passing overhead has no shared node. Point at a segment to choose that approach when routes tie. |
| Smooth | Leave at least one node between the ends. Follow the through route across lane changes, tram stops and changes of structure. At a fork, pick B beyond the junction on the desired arm. |
| Parallel | A single segment is enough. Follow a continuous road, track or path. Each section needs an available type for the copy. |
| Move | Select a node at a junction or lane change, an open end or a point along a section. A selected junction moves its connected approaches together. A building connection can prevent inserting a new node. |
| Connect | Pick a point on a compatible road, track or path, an existing junction or an open end. The two picks need separate sections. |
| Draw | Use Auto to cross a road at its height. Keep crossings at least 3 m apart and cross a given section once per build. Start a new stretch for a second crossing. |
| Ramp | Start at a compatible open end, along a road or at a through node. Adding or removing lanes needs a suitable unlocked road. Use Keep to share a lane. |
| Divide and Merge | Divide starts at an open road, two-way track or path end. Merge starts with two open ends on one-way roads, compatible tracks or paths. |

If **Build** is unavailable, hover over it to see why. Noodle checks whether the chosen roads join and whether traffic can use the connection. If the game highlights an overlap, you can adjust the shape or use your usual Anarchy settings.

Noodle carries upgrades over when it can. Removing a node joins both sections into one, so a feature such as a quay can extend across the whole result. A missing upgrade won’t block the edit. Noodle still flags demolition and changes to roads outside the selection.

- **Orange** marks a building the game would demolish or a section or node outside your selection that would change. A new junction, for example, could absorb a short section next to it. Choose **Confirm changes** to include those edits.
- **Yellow** marks a junction where traffic can get through, but the game flags a turn as unsafe. You can build immediately.
- **Red and blue** appear together if the preview connects to a different node. Blue marks your pick and red marks the game’s choice. Adjust the end until they agree.

An individual Move or Smooth stretch can include up to 128 sections. Parallel can use up to 128 source and fitted sections. On a long route, work in stretches. Fixed or building-owned networks are excluded from editing.

## Move

Use the second toolbar to switch between **Move**, **Add**, **Remove** and **Slide** on roads, tracks and paths. You can also use the shortcuts below while in Move.

| Tool | Gesture | Shortcut in Move |
| --- | --- | --- |
| Add | Click a section to insert a node on its curve. | Ctrl-click between nodes |
| Remove | Click a node to join its two sections. | Ctrl-click a node |
| Slide | Drag a node or junction along a connected section. | Shift-drag a node |

Release over the map to apply. Use **Ctrl + Z** to undo. When two curves came from a single section, Slide and Remove can reuse the original bend and grade. For other curves, Noodle fits the new span to the old alignment. This can change the shape slightly.

Click a node, then **Shift-click** more nodes to add them. Shift-click a selected node to remove it. The panel counts the selection. Drag any selected node and the others travel by the same distance in the same direction. This also works across separate roads. Use **Clear** to drop the selection.

- **Elastic** lets neighbouring nodes follow the drag. Higher stiffness moves fewer neighbours. Change **Settings → Reach** to limit how far the pull spreads. Select **Full stretch** (∞) to let the pull fade over the full stretch. Type a distance to set a limit again. On a loop, the pull follows the road around the bend. Passing over another part of the loop doesn’t pull that part along with you.
- **One node** becomes **Selection** when you select a group. Only the selected nodes change position.
- **Whole road** translates an isolated stretch without changing its shape. For a road attached to a junction, try Elastic.
- **Alt-click** a through node to switch between a sharp corner and a smooth bend in Elastic or One node mode. You can also use **Corner** in the panel. Noodle remembers marked corners in the current city session.

The dashed line marks the original alignment. The green line follows the proposed centre of each section. At a lane change the approaches keep their own widths and offsets.

A sideways drag keeps the original heights, including crests and dips between nodes. The grade can change when you stretch a section. Ground roads shape the terrain as they move. The height beside **Height change** shows the new absolute height. Click the eyedropper and pick a node, road, track, path or object to match its height. For buildings and props, Move uses the base. With several nodes selected, the last one you selected matches the target and the others move by the same amount.

In **Move** mode, a plain click between two nodes leaves the road alone. An elastic drag there adds a node. Release over the map to commit a valid drag. If you type an offset instead, review the preview and click **Move**.

### Undo a stiffness change

1. Drag a node and release. The selection stays visible.
2. Change **Stiffness** to preview the same pull with a different amount of movement at neighbouring nodes. **Cancel** keeps your last applied shape.
3. Click **Apply stiffness**. Press **Ctrl + Z** once to restore the first drag and again to undo the drag itself. **Ctrl + Y** redoes one edit at a time.

**Connect**, **Move**, **Slope** and **Smooth** share one undo history for the current city session. Use the **Undo** or **Redo** arrows at the top right. Noodle switches to the tool that made the edit and brings the affected area into view. If the replay would affect other objects, review the orange highlights. **Cancel** keeps your position in the history. **Ctrl + Shift + Z** also redoes an edit. A new recorded edit clears the redo list. If the route or its connections have changed, Noodle can decline to replay the edit. History covers network geometry. It can’t restore demolished buildings.

## Draw

Choose a road, track or path. **Draw** follows terrain by default. Click to place points and drag them to reshape the curve. Use **[** and **]** to change the next point’s elevation. Click the first point to close a ring. Right-click or click the last point to pause. Click either endpoint to continue from there. Right-click again while paused to remove the last point. Choose **Build** or press **Enter** to place the drawing.

**Shift-click** to draw a straight section from the last point. Release Shift to draw a bend, then Shift-click to go straight again. The straight sections stay straight as you drag their ends. Two straight sections can meet at a sharp corner. Hold Shift as you click the first point to close with a straight section.

**Auto** continues the network you snap to. If you start on open ground, Auto skips port roads when picking a default. To draw a port road anywhere, choose it in the picker.

### Make an intersection

Check **Create intersections** in Draw to join roads at the same height. This also works on bridges and in tunnels. For example, to join a tunnel 17.5 m below flat ground, set the new road’s elevation to −17.5 m. A road passing overhead stays separate.

- For a **T-junction**, start or finish on the road you want to join. Aim at a node to reuse it or pick a point between nodes.
- For a **four-way intersection**, place points on opposite sides of an existing road so your line crosses it at the same height. Look for the green circle at the crossing. With snapping on, Draw can reuse a nearby node if it lies on your line at the right height.
- To **cross without joining**, uncheck **Create intersections**. You can still snap to open road ends. Choose an elevated section for an overpass. Raising a ground road with **Slope** keeps its ground treatment.

Create intersections starts on when a city loads. Draw remembers your choice when you clear a draft or switch tools.

Snap to an existing junction or a node where the lane count changes. With **Create intersections** on, place a point directly on a compatible track to make a switch. Tracks that just cross stay separate. If a road or path crosses another at a nearly parallel angle, check the preview and snap an explicit point to join them. If the route crosses the same section twice, build one crossing at a time.

Once you place two points, **Build** checks the road between the points you’ve placed. The extra line to your cursor stays out of the build. You can build directly without clicking **Finish** first.

## Connect

Choose the lane where traffic should leave at A and the lane it should reach at B. The lane numbers count from the driver’s left. **Curve**, **Straight** and **Loop** keep the two picks when you switch shape. With snapping on, aim near a through node to reuse it. Drag A or B in either direction along the road, including past a through node, or across lanes. The handle stops at a branch.

You can select two open one-way ends in either order on roads, tracks and cycle paths. Traffic always goes from A to B. If you pick B first, the panel asks for A. Right-click once to undo the last pick.

The row below the quick controls shows which point to pick next. Once both are selected, **Switch** between A and B swaps the starting point and destination. Existing one-way traffic keeps its direction, so swapping two open one-way ends can leave the connector facing the wrong way. Click **Switch** again to swap them back.

After building, **Undo** removes the connector and restores the approaches, including sections it split or changed. **Redo** rebuilds the recorded connection. Other construction elsewhere stays in place.

**Read the marker.** A green ring means you’ve snapped to a node. The dark arrow inside the white marker shows the lane direction. At A, the incoming lane carries traffic to the connector. At B, the outgoing lane carries it away. You can snap where a two-lane highway widens to three lanes or where three lanes narrow to two. If there’s no spare lane for the turn, traffic shares the outside lane.

**Read the arrows.** The green arrows show the directions available on the connector. A one-way ramp has one direction even between two-way roads. A two-way connection shows opposing arrows, one on each side. On a shared single track they sit a little way apart along the rails. The white arrow at each pick follows the particular lane you selected.

**Round a corner.** If the two roads point into a corner, **Curve** uses the longer approach as a straight run before or after the turn. Between parallel roads running the same way you’ll get an S-curve. For opposing one-way ends, **Curve** makes a U-turn if there’s room. **Straight** draws a direct link with angled joins. Drag **Bend** to move the middle sideways, or set it to 0 to restore the automatic shape.

**Choose the approach.** When branching off a one-way or two-way road, select **Curve**, then try **Flip A** or **Flip B** to bring the curve in from the other side of that point. Each button changes one end independently. The arrows show the approach, and the existing network keeps its traffic directions. An open end already has a fixed approach. Use **Straight** for a direct connection.

**Make a U-turn.** On parallel two-way paths or tracks, pick A and B across the gap from each other. **Curve** turns back towards the second line. Flip both ends to mirror the U. If B is farther along the line, Curve starts with an S-shaped crossover. Flip one end for a return bend. On one-way lines the arrows determine the available approaches.

**Connect again.** After building, look for the instruction to pick A. Once A is selected, the panel asks for B even if A is off screen. To draw inside an existing road curve, pick the incoming road at its junction and the outgoing road at the other junction. With an automatic ramp angle, a one-way connection uses the space between those approaches and the direct line.

**Set the grade.** Choose **Auto** beside Entry grade or Exit grade to recalculate it from A and B. Drag either handle to fine-tune the same connection with your manual grade. Picking a new pair or going back to pick B again restores Auto. In **Height m**, **Elevation step** sets the increment for **Midpoint rise**. Loops also use this step for **Clearance**. When a connector branches off a road, Noodle keeps a short section level at the junction so the rest of the connection has room to climb or descend.

**Wrap a ramp around an overpass.** Pick A just after the bridge and B on the outside lane approaching the bridge below. With perpendicular roads, **Curve** can make the whole 270° turn in one connection. The ramp follows the lane directions at both ends. Choose **Loop** when the new road itself needs to cross over or under its entry.

Open **Connector road**. **Recommended** shows the road types at A and B. A shared road type appears once, marked **A + B**.

Use the star at the right of any road, path or track to add it to **Favourites**. Click again to remove it. The one-lane highway, the 8 m pavement path and single two-way tracks start starred when available. Noodle remembers your choices across cities. **All** includes every compatible network, including your favourites.

- **Auto** matches A until you pick B. Between one-way and two-way roads it looks for a one-way connector with the smaller lane count in the selected direction. Four lanes one way meeting two each way gives a two-lane connector. Between roads of the same direction type, Auto picks the smaller total lane count. A wins a tie. At an existing lane change, Auto matches the lanes that end or begin.
- **Choose a road** to use it again on the next connection. For example, pick a one-lane highway for an exit between two three-lane highways. Noodle will keep using it on highways in this city session. Streets have their own choice.
- **Select Auto** to resume matching for that road family. Before you pick A, Auto clears both choices.

**Connect two lanes to four.** At the open ends of two one-way highways, use **Auto** or choose a two-lane connector. Pick either lane on the two-lane highway. On the four-lane highway, pick lane 1 for lanes 1–2 or lane 4 for lanes 3–4. Hover over **Connector road** to check the pair.

Under **Lane maths**, **Balance** removes the connector’s lane count after the exit at A and adds it after the merge at B. You can also choose **Add** at A to widen the approach before the exit or **Remove** at B to narrow the approach before the merge. The buttons use the connector’s lane count and leave at least one through lane. **Keep** leaves the road unchanged.

These controls work on a segment or at a node where the lane layout continues. If Balance can’t find an unlocked road for one end, that end keeps its lanes. For a lane that ends at a junction, aim at the disappearing lane. Use **Align** to line up the narrower section where the surviving lanes are offset.

**Optional custom roads.** Install [Road Builder from Paradox Mods](https://mods.paradoxplaza.com/mods/87190/Windows), enable it in your playset, then turn on **Settings → Connect and Merge → Automatically create roads with Road Builder**. The setting starts off. After you pick both points, Noodle looks for an existing layout first. If a two-lane ramp joins a highway with two lanes each way, for example, it can ask Road Builder to make a four-plus-two highway from a copy of the original.

In **Merge**, leave the output on **Auto**. Two four-lane one-way highways can become an eight-lane one-way highway or a highway with four lanes each way, depending on their directions.

Road Builder can retain a design even if you cancel the preview. Keep it enabled when loading a save that uses these roads.

Noodle checks that the chosen lanes at A and B connect. The game may also allow turns from other lanes. If a turn is marked unsafe, try another lane at A or B or keep the route as it is.

## Paths

Open **Draw → Road, track or path → Paths** to choose a path. In **Connect**, click along a path to add a branch, or use an existing node or end. The new junction appears when you build. **Curve** uses the directions of the paths at the joins to shape the approaches. **Straight** takes the direct line between your picks. Noodle checks existing walking and cycling connections separately. **Ramp** adds a branch, **Divide** forks an open path and **Merge** joins two paths into one. The arms of a pedestrian fork carry walkers both ways.

Choose **Move**, **Slope**, **Smooth** or **Parallel** to edit or copy standalone paths. A sidewalk built into a street belongs to that street. Fixed and building-owned paths stay outside the selection.

## Tracks

**Draw** a new line by opening **Road, track or path → Tracks**. Search for train, subway or tram. To extend an existing line, choose **Match a snapped end** and click an open end. Lower the next point’s elevation to draw underground.

In **Connect**, pick A and B on compatible tracks. You can use an open end, an existing node or a point between nodes. **Connector track** offers matching tracks and **Auto** continues the track at A. On one-way lines, pick the end traffic runs towards at A and the end it runs away from at B. Double track can meet a single two-way track. Switch to underground view to pick a tunnel.

A rail junction can serve a turn in both directions and still need another branch for trains approaching from the opposite side. Try **Flip A** or **Flip B** to change which approach the curve serves. Noodle tries to keep new nodes clear of the original tracks and lets Cities II check tighter placements. If it cannot verify a turn onto the new branch, the panel shows a warning. Check your train routes after building.

In **Ramp**, pick a point on a plain track or an open end. Choose **Branch off** to leave the line or **Join** to feed into it. **Branch track** lets you choose a one-way or two-way branch. **Track gap** sets the space between the edges. Increase **Taper length** for a gentler bend.

**Keep** shares the existing main line. **Split** gives running lines to the branch and narrows the main line. **Combine** widens the common section. These choices appear when a compatible track exists. For example, a double train track can split into two single tracks that each carry trains in both directions. In Connect, choose the layout separately at A and B, either along a track or at a node between two track sections. The panel names the replacement track under each change.

**Divide** splits an open double track or single two-way track into two one-way lines.

**Merge** joins two open track ends of the same kind. **Auto** brings a pair of opposing one-way tracks onto a double track. For two double tracks, it uses four running lines when available. Otherwise, both approaches can share a double track. Open **Two-way track** to choose a different layout.

**Move**, **Smooth**, **Slope** and **Parallel** work on continuous stretches of standalone track. For a tight bend, try a smaller move or give Elastic more room. Pick the outgoing arm at a fork. Fixed station infrastructure stays in place. A street with tram rails is still a street.

## Loop

Start with **Connect → Loop**. To make a single-lane loop between wide highways, choose the one-lane highway under **Favourites** or **All**. Use **Lane at A** and **Lane at B** to move the mouths to the intended lanes. The game may allow traffic from other lanes as well.

The return defaults to **Under**. Choose **Over** to put it above the entry. Compare the grades in the profile to see which fits the two heights better. Drag the rim to change the radius or drag the centre to move the loop. If a fit needs extra bends, you can adjust those radii individually. **Recenter loop** restores the balanced layout.

If Cities II reports a collision between bridge supports, **Auto** can try a larger radius. It keeps the clearance you chose. Setting a radius yourself or moving the loop centre keeps that shape fixed during this check.

### How high is the loop?

**Over** puts the first pass on the lower deck. Its height starts from A. **Under** puts the return on the lower deck and starts from B. The upper deck sits one **Clearance** above the lower one. Both decks are level at the crossing. The loop doesn’t follow terrain between your picks.

**Clearance** sets the distance between the two passes. The suggested value depends on the network. You can try a smaller positive value. Check the preview from the side to see whether the game added an open span or raised the ground.

On level roads, a 0% grade keeps the lower deck at the height of that end. Use **Height m** for an exact rise from A or B. **Grade %** sets the slope between the transitions. For example, an **Exit grade** of −5% descends from the lower deck and eases into the slope of the road at B. It reaches 0% there if B is level.

### When road ends slide

**Fixed** keeps the points you picked. **Allow slide** gives Noodle permission to shorten straight approaches to make room for the climb. It only tries when the two joins are closer than 18 times the clearance. At the default 8.75 m clearance that is 157.5 m.

To try it on the [practice map](practice.md), choose **Help → Slide road ends** and switch between **Fixed** and **Allow slide**. Two one-lane approaches run east. The second starts 70 m east and 40 m to the side of the first road’s end. The first straight is 50 m long and the second 187 m. In the base game and with Anarchy, the preview moved A back 41.90 m and B forward 46.64 m. The panel reports the distances before you build.

There may be no movement if the ends are already far enough apart, the available direction would not give the climb more room, or the join is fixed at an existing junction. Curves, fixed ends and underground approaches can also limit movement. Straight elevated approaches can slide. If Cities II rejects a shortened approach, Noodle tries the original ends and tells you when it keeps them.

## Ramp

Pick an open end, a point along a road or a lane transition. You can also split a bridge span or use a node on an elevated highway with Anarchy on or off. The through road keeps its height. Choose the side from the driver’s perspective. On a bend, **Tangent** carries the ramp straight ahead as the main road turns away.

Use **Branch angle** or drag the rotate handle to turn the straight section outwards, from 0° for a parallel ramp to 90° for a right angle. The same control works on tracks and paths. Where two different road types carry the same number of through lanes, Ramp shares a lane and keeps both types.

| Main road lanes | Off-ramp | On-ramp |
| --- | --- | --- |
| Add | Widen before the exit | Widen after the merge |
| Keep | Share the outer lane | Join the outer lane |
| Remove | Narrow after the exit | Narrow before the merge |

**Auto** looks for compatible road types. On streets it skips special roads such as port gates and angled parking. If there’s no suitable standard road for a lane change, it uses **Keep**. Check the lane counts above the buttons. When the width changes, the whole section can shift sideways to line up the median on a two-way road or the opposite edge on a one-way road. Straight roads stay straight right up to the next node.

If you plan to bulldoze just the branch later, choose **Keep**. The game can combine sections when you remove the ramp, so the nodes may change. If you added or removed lanes, use the game’s road upgrade tool to restore the original road type on the changed section. Check the median alignment in the upgrade preview.

With **Keep**, Ramp gives the shared lane its usual 5° fork and space for the junction, even with Anarchy on. If the ramp gets a lane of its own, Anarchy lets it start or end at 0°, in line with that lane.

Adjust **Road gap**, **Taper length** and **Straight run** on the map or in the panel. A zero gap brings the pavement edges together. The taper stays level. For a gentler grade, lengthen the straight run.

## Divide and Merge

**Divide a one-way road.** Pick either open end. Look away from that end along the preview. Use **Left lanes** to assign lanes to the left road. The right road gets the rest. For example, a four-lane highway can split 1 + 3, 2 + 2 or 3 + 1. If you start with a single lane, both arms share it.

**Divide a two-way road.** Each direction gets its own road, including on asymmetric streets. A street with two lanes out and one back becomes a two-lane road and a one-lane road running in opposite directions.

**Merge two one-way roads.** Pick their open ends in either order. If both carry traffic towards the join or both carry it away, **Auto** adds their lane counts. You can choose a different one-way or asymmetric road under **Merged road**. With an asymmetric road, the smaller carriageway has no onward route through the two one-way arms. If the two ends carry opposing traffic, Noodle looks for a two-way road with the matching lane count in each direction.

Use **Turn** or drag the curved arrow to rotate the new section. Use **Side offset** or drag the double chevron to shift it sideways. Positive values go right as you look away from the junction. Divide moves both arms together, keeping their starting points and the gap between the straight runs.

In Divide, the taper, straight run and turn handles sit midway between the inner edges of the two roads. In both Divide and Merge, the arrows turn with the centreline as you rotate the camera.

## Slope

Look for the grey nodes on the map. Choose A, then hover over a connected road, path or track to see the stretch you’ll edit. The route can pass through junctions and changes of road type. Hover over a segment to include it through the far node, or point directly at the node you want. Click B to keep the outline visible as you adjust the slope. The profile reads from A to B.

Each label shows **current grade → proposed grade**. A positive number climbs towards B. The average for each section uses the height change divided by the horizontal distance along the curve. Zoom in if the labels crowd together.

Slope keeps the original road type, elevated spans, tunnels, quays and retaining walls. Ground sections still shape the terrain. Choose **Apply slope** to commit the preview.

| Shape | Use it to |
| --- | --- |
| Fixed ends | Smooth the climb while keeping the heights at A and B. |
| Crest or dip | Raise a bridge or lower a tunnel. Drag **Position** to move the high or low point and **Level run** to extend the flat section. |
| Free end | Hold A or B and raise or lower the other end, even at a junction. Connected sections follow the moving end. A positive grade climbs away from the held end. |

Use **Switch** to swap A and B. Both handles stay visible when **Level run** is zero. If a grade and height limit set the position automatically, dragging **Position** switches to height control and keeps the height you reached.

**Ease in** and **Ease out** control how gradually the grade changes at each end. Both start at 20%. On a 200 m slope, that gives you 40 m to ease in, 120 m at a steady grade and 40 m to ease out. With **Free end**, the slope starts at the held end.

For a crest or dip, the percentages apply to each side separately and exclude the level run. **Ease in** shapes the ends near A and B. **Ease out** shapes the top or bottom. If the distances differ, the panel shows the A side first, then the B side.

The two percentages can add up to 100%. Double-click a label to reset that slider to 20% or the remaining percentage, whichever is smaller. **Reset** restores the defaults for the current shape and keeps both picks and the held end.

**Nodes** starts on **Keep** if the existing nodes can follow the slope. Otherwise Noodle selects **Change**. You can choose either setting when the shape allows it.

- **Keep** leaves nodes in place on the map and changes their heights. For a crest or dip, it snaps the handles to nearby nodes between A and B. With just one node between the ends, the level run shrinks to a point.
- **Change** can move, add or remove nodes. Dragging **Position** or **Level run** between nodes selects Change. Typing a distance between nodes works too. You can even add a crest and a flat section between two adjacent nodes.

**Snap** starts off. Turn it on to catch nearby nodes when you drag the crest, dip or end of the level run or type a distance. Turn it off to enter an exact distance. When both handles sit on existing nodes, Slope returns to **Keep** unless you chose **Change** yourself. The step buttons still let you move a metre at a time. Slope remembers its own Snap setting.

Junctions, changes of road type and sharp corners keep their positions on the map. An automatic level change can use a junction within 8 m to avoid a very short section. A crest or dip you position yourself stays where you put it in **Change**.

At a tight fork, the road you selected follows the slope you set. If the branch runs close alongside it, Noodle can adjust the start of the branch and the height of its first node to help prevent texture tearing. The highlight stops there. The next section eases back to the second node, which keeps its height and direction. Undo and Redo include these adjustments.

A height relative to A only equals the clearance over a crossing when A and the crossing are level. Check the actual span, terrain and pillars. Use **Underground** to inspect tunnels.

## Smooth

Pick two endpoints with at least one node between them. Select the desired branch by clicking beyond the junction. The blue outline marks the selection and the green line shows the proposed curve. Choose **Apply smoothing** to commit it.

**Nodes → Change** is the default. Smooth removes extra nodes where a longer section can follow the same bend and grade. Choose **Nodes → Keep** to keep the node count while smoothing the curve.

When road widths change, **Align lanes** defaults to **Keep**, which preserves the existing sideways offsets. **Left** and **Right** line up the outermost lane centers as you look from A to B. **Center** lines up the midpoint between the outer lanes.

Smooth carries the ends of side roads with the junction. At a fork, turn on **Adjust branches** to line up both branches with their lanes on the main road. Turn it off to keep the angle and offset of the other branch. Its far end stays in place. At a four-track split, each double track follows its own pair of rails.

Choose **Smooth slope → No** to keep the existing heights and slope. Choose **Yes** to ease into a steady grade.

**Smoothing length** removes smaller bends while keeping the larger ones. **Bend** moves the middle of the fit. Choose **Nodes → Keep** and set both distances to 0 m to pass through every node in plan. The end positions and directions stay fixed.

Try the same stretch at 0 m and 160 m. Compare the minimum radius in both previews. The curvature comb rescales as you change the smoothing length.

## Parallel

Choose **Parallel** and select two nodes on a continuous road, track or path. Drag the orange handle to set the gap between the edges. Enter a negative **Edge gap** to overlap them. Cross the original centreline to switch sides and drag back to switch again. The side buttons use the view looking from A to B. **Same** and **Opposite** control traffic direction independently. At a sharp corner, Noodle trims the inside edges to their meeting point. On the outside, the copy follows a short arc around the corner, or meets at a point if there’s too little room for an arc. If the gap uses up a whole section on the inside, reduce it or switch sides.

**Nodes → Keep** is the default. It lines up the copy’s nodes with the original, which helps line up bridge supports. Choose **Change** to use fewer nodes where the copy can follow the same bend and slope. This only affects the copy. At a lane drop, Parallel keeps the original alignment, even when the road narrows on just one side.

Each piece follows the source section’s type and structure. A new arc around a corner takes its type from the preceding section in A-to-B order. If widths vary, the gap applies at the widest section. Narrower sections leave more space. Each bend is checked using its own width.

With **Anarchy** on, you can build a track copy even if Noodle can’t verify every train route through a new join. Check the section numbers in the warning before running trains. Breaking an existing connection still blocks the edit.

## Settings

To change the toolbar shortcut, open the game’s **Options → Noodle → Keyboard shortcuts** and select **Toggle Noodle toolbar**. The default is **Ctrl + Shift + N**. The bowl tooltip and Help show your current shortcut. The bowl still works if you clear the shortcut.

Press **Enter** to build or apply. You can change this shortcut, Undo, Redo and all nine tool shortcuts in the same settings. Hover over a tool to see its available shortcut.

**Give Noodle shortcuts priority** is off by default. The game and other mods keep shared keys. Turn it on to use Noodle tool shortcuts while its toolbar is open.

Open the sliders button from any editor. You can change all the shared preferences in one place, including settings for tools you have yet to open.

| Setting | Effect |
| --- | --- |
| Default step | Sets the starting elevation and clearance step. Type a value in metres to three decimal places. The **−** and **+** buttons cycle through 1.25, 2.5, 5 and 10 m. Change **Elevation step** in the tool to override it for this session. |
| Reach | Sets the spread of an elastic move along each side of the selection. |
| Transition | **Clothoid** changes curvature at a constant rate. **Bloss** eases the rate at the ends. |
| Ramp angle | In Connect, **Auto** starts a shared fork at 6° and a shared-lane U-turn at 12°. At an existing junction a one-way curve starts halfway between the selected lane and the direct line. Auto can widen the angle for a tight fork or bridge supports. With Anarchy, a dedicated lane can leave or join at 0°. A manual angle applies to both road branches. |
| End transitions | Sets the share of the bend used by each transition. A straight approach is outside that length. |
| Spiral length | Sets a loop’s transition length as a percentage of its radius. |

At **0°** the exit starts in the exact direction of the lane. This works well when the lane ends. With **Keep**, the lane continues straight ahead, so the ramp needs room to separate. Noodle leaves room for that fork even when Anarchy is on. If the two ends use different angles, Settings shows both values. [See how we tested the fork](testing.md#test-the-fork-angle).

**Enable grade limits** starts unchecked. Turn it on to use the road and rail switches. Their starting values are 6% and 1.5%. Limits apply to new road and rail grades in both directions, including with Anarchy active. Paths are exempt. An existing section already above the limit can keep or reduce its peak grade. You can undo and redo recorded edits after changing the limits. Cities II can reject a build for construction or clearance errors even when you turn off Noodle’s grade limits.

Open **Road profile** or **Track profile** to find the steep parts. **Min** and **Max** cover the entire section, including the approaches to a loop. Positive grades climb and negative grades descend in the direction shown on the graph. A loop can be level at both ends and still have a minimum of −5% and a maximum of +7%. Hover over either value to locate it on the map and all three graphs. While you inspect a point, its grade replaces Min and Max. Move off the graphs to see the range again.

Grade limits also check the fitted game segments. A short segment can be slightly steeper than the design. If a loop exceeds an enabled limit, try **Fit to** with the displayed percentage. It restores a level lower approach and fits the bends again.

[Try these tools on a practice map](practice.md) · [Back to Noodle](../README.md)
