# Noodle tool guide

[Move](#move) · [Draw](#draw) · [Connect](#connect) · [Tracks](#tracks) · [Loop](#loop) · [Ramp](#ramp) · [Divide and Merge](#divide-and-merge) · [Slope](#slope) · [Smooth](#smooth) · [Parallel](#parallel) · [Settings](#settings)

Click the bowl or press **Ctrl + Shift + N** to show the toolbar. Hover over a button to see its name and what to pick. Click **×** in the tool panel or click the active tool again to close the panel and leave the toolbar visible. Choose the same tool to resume your draft. Click the bowl again to put Noodle away.

**Right-click** steps back one pick. **Esc** cancels a numeric edit or a pending move first. Otherwise it closes Noodle. Switching tools usually starts a fresh draft.

If **Anarchy** is available, Noodle turns it on when you open a tool. You can switch it off from the tool panel. Closing the panel restores the previous setting. Simply opening the toolbar leaves Anarchy alone.

## Move

Click a node, then **Shift-click** more nodes to add them. Shift-click a selected node to remove it. The panel counts the selection. Drag any selected node and the others travel by the same distance in the same direction. This also works across separate roads. Use **Clear** to drop the selection.

- **Elastic** lets neighbouring nodes follow the drag. Higher stiffness moves fewer neighbours. Change **Settings → Reach** to limit how far the pull spreads. A reach of 0 lets the pull fade over the full stretch. On a loop, the pull follows the road around the bend. Passing over another part of the loop doesn’t pull that part along with you.
- **One node** becomes **Selection** when you select a group. Only the selected nodes change position.
- **Whole road** translates an isolated stretch without changing its shape. For a road attached to a junction, try Elastic.
- **Alt-click** a through node to switch between a sharp corner and a smooth bend in Elastic or One node mode. You can also use **Corner** in the panel. Noodle remembers marked corners in the current city session.

A click between two nodes leaves the road alone. An elastic drag there adds a node. Release over the map to commit a valid drag. If you type an offset instead, review the preview and click **Move**.

### Undo a stiffness change

1. Drag a node and release. The selection stays visible.
2. Change **Stiffness** to preview the same pull with a different amount of movement at neighbouring nodes. **Cancel** keeps your last applied shape.
3. Click **Apply stiffness**. Press **Ctrl + Z** once to restore the first drag and again to undo the drag itself. **Ctrl + Y** redoes one edit at a time.

Move history lasts for the current city session. If the game changes a road or its connections, Noodle can decline to replay an old edit. Other tools commit with **Build** and have no Move history.

## Draw

Choose a road or track. **Draw** follows terrain by default. Click to place points and drag them to reshape the curve. Use **[** and **]** to change the next point’s elevation. Click the first point to close a ring. Press **Enter** or click the last point to review. Choose **Extend** to continue or **Build** to place it.

### Make an intersection

Leave **Intersections** on **Auto** and use a road at ground level.

- For a **T-junction**, start or finish on the road you want to join. Aim at a node to reuse it or pick a point between nodes.
- For a **four-way intersection**, place points on opposite sides of an existing road so your line crosses it at the same height. Look for the green circle at the crossing.
- For a **bridge or tunnel**, give the crossing enough vertical clearance. Choose **Off** if you want to prevent a junction while adjusting heights.

Use open ends to extend roads or tracks. Intersections work on roads. Leave space between a new junction and an existing junction or lane change. If the route crosses the same section twice, build one crossing at a time.

Once you place two points, **Build** checks the road between the points you’ve placed. The extra line to your cursor stays out of the build. If the button turns yellow, read the warning before clicking it. You can build directly without clicking **Finish** first.

## Connect

Choose the lane where traffic should leave at A and the lane it should reach at B. The lane numbers count from the driver’s left. **Curve**, **Straight** and **Loop** keep the two picks when you switch shape. With snapping on, aim near a through node to reuse it. Drag A or B in either direction along the road, including past a through node, or across lanes. The handle stops at a branch.

**Read the arrows.** The green arrows show the directions available on the connector. A one-way ramp has one direction even between two-way roads. A two-way connection shows opposing arrows, one on each side. On a shared single track they sit a little way apart along the rails. The white arrow at each pick follows the particular lane you selected.

**Round a corner.** If the two roads point into a corner, **Curve** uses the longer approach as a straight run before or after the turn. Between parallel roads running the same way you’ll get an S-curve. For opposing one-way ends, **Curve** makes a U-turn if there’s room. **Straight** draws a direct link with angled joins. Use **Loop** for a crossing with separate levels. Drag **Bend** to move the middle sideways, or set it to 0 to restore the automatic shape.

Open **Connector road**. **Recommended** starts with the one-lane one-way highway when it’s unlocked. As you pick A and B, their road types appear here too. A shared road type appears once, marked **A + B**.

- **Auto** matches A until you pick B. If the types differ, it uses the road with fewer lanes across both directions. A wins a tie. If one open end is one-way and the other road is two-way, Auto uses the one-way road even in a tie. If the narrower street has one lane in your direction and two coming back, the connector follows that split. At an existing lane change, Auto matches the lanes that end or begin.
- **Choose a road** to use it again on the next connection. For example, pick a one-lane highway for an exit between two three-lane highways. Noodle will keep using it on highways in this city session. Streets have their own choice.
- **Select Auto** to resume matching for that road family. Before you pick A, Auto clears both choices.

**Balance** subtracts the connector’s lane count at an exit and adds it at a merge where compatible unlocked roads are available. **Keep** shares a lane. For a lane that ends at a junction, aim at the disappearing lane. Use **Align** to line up the narrower section where the surviving lanes are offset.

When a road narrows, the game can flag a particular lane movement as unsafe even if a route exists. Hover over the warning on **Build** for details. Try dragging A to another lane or choosing a different connector.

## Tracks

**Draw** a new line by opening **Road or track → Tracks**. Search for train, subway or tram. To extend an existing line, choose **Match a snapped end** and click an open end. Lower the next point’s elevation to draw underground.

**Connect** two open ends of the same kind. Pick A first. **Connector track** offers matching tracks and **Auto** continues the track at A. On one-way lines, pick the end traffic runs towards at A and the end it runs away from at B. Double track can meet a single two-way track. The preview checks the return trip too. Switch to underground view to pick a tunnel.

**Ramp** makes a one-way branch. Pick a point on a plain track or an open end. Choose **Branch off** to leave the line or **Join** to feed into it. **Track gap** sets the space between the edges. Increase **Taper length** for a gentler bend. The main track keeps its type and position.

**Divide** splits an open double track or single two-way track into two one-way lines. **Merge** takes an incoming and an outgoing one-way track of the same kind. Auto prefers double track. Where available, choose a shared two-way track if you want both directions to use the same rails.

**Move**, **Smooth**, **Slope** and **Parallel** work on continuous stretches of standalone track. For a tight bend, try a smaller move or give Elastic more room. Stop before junctions, stations or crossings. A street with tram rails is still a street.

## Loop

Start with **Connect → Loop**. To make a single-lane loop between wide highways, choose the one-lane highway under **Recommended**. Use **Lane at A** and **Lane at B** to move the mouths to the intended lanes. The game may allow traffic from other lanes as well.

Choose **Over** to put the return above the entry or **Under** for the reverse. Drag the rim to change the radius or drag the centre to move the loop. If a fit needs extra bends, you can adjust those radii individually. **Recenter loop** restores the balanced layout.

### How high is the loop?

**Over** puts the first pass on the lower deck. Its height starts from A. **Under** puts the return on the lower deck and starts from B. The upper deck sits one **Clearance** above the lower one. Both decks are level at the crossing. The loop doesn’t follow terrain between your picks.

On level roads, a 0% grade keeps the lower deck at the height of that end. Use **Height m** for an exact rise from A or B. **Grade %** sets the slope between the transitions. For example, an **Exit grade** of −5% descends from the lower deck and eases into the slope of the road at B. It reaches 0% there if B is level.

### When road ends slide

**Fixed** keeps the points you picked. **Allow slide** gives Noodle permission to shorten straight approaches to make room for the climb. It only tries when the two joins are closer than 18 times the clearance. At the default 8.75 m clearance that is 157.5 m.

To try it on the [practice map](practice.md), choose **Help → Slide road ends** and switch between **Fixed** and **Allow slide**. Two one-lane approaches run east. The second starts 70 m east and 40 m to the side of the first road’s end. The first straight is 50 m long and the second 187 m. In the base game and with Anarchy, the preview moved A back 41.90 m and B forward 46.64 m. The panel reports the distances before you build.

There may be no movement if the ends are already far enough apart, the available direction would not give the climb more room, or the join is fixed at an existing junction. Curves and fixed or elevated ends can also limit movement. If Cities II rejects a shortened approach, Noodle tries the original ends and tells you when it keeps them.

## Ramp

Pick an open end, a point along a road or a lane transition. Choose the side from the driver’s perspective. On a bend, **Tangent** carries the ramp straight ahead as the main road turns away.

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

**Divide** turns an open two-way end into two separate one-way roads. Set the median gap between their edges. **Merge** takes two opposing one-way ends and continues them as a two-way road. Choose a road with enough lanes in each direction. Use **Turn** and **Side offset** to line up the result.

## Slope

Look for the grey nodes on the map. Choose A, then hover along the same road or track to see the stretch you’ll edit. Hover over a segment to include it through the far node, or point directly at the node you want. Click B to keep the outline visible as you adjust the slope. The profile reads from A to B.

| Shape | Use it to |
| --- | --- |
| Fixed ends | Smooth the climb while keeping the heights at A and B. |
| Crest or dip | Raise a bridge or lower a tunnel. Drag the marker to set the approach length and add a level section. |
| Free end | Hold one end still and adjust the other. A positive grade climbs away from the held end. |

**Interior nodes → Keep** uses existing node positions. **Slide** redistributes the same nodes along the alignment. A sharp corner needs its own node. If every node marks a corner, use Keep or smooth the road first.

A height relative to A only equals the clearance over a crossing when A and the crossing are level. Check the actual span, terrain and pillars. Use **Underground** to inspect tunnels.

## Smooth

Pick two endpoints with at least one node between them. Stay on a continuous road or track with no intermediate junctions or changes of type. **Smoothing length** removes smaller bends while keeping the larger ones. **Bend** moves the middle of the fit. Set both to 0 m to pass through every node in plan. The end positions and directions stay fixed.

Try the same stretch at 0 m and 160 m. Compare the minimum radius in both previews. The curvature comb rescales as you change the smoothing length.

## Parallel

Choose **Parallel** and select two nodes on a continuous road or track. Drag the orange handle to set the gap between the edges. Cross the original centreline to switch sides and drag back to switch again. The side buttons use the view looking from A to B. **Same** and **Opposite** control traffic direction independently. If a tight bend folds the copy over itself, reduce the gap or choose the outside of the bend.

## Settings

Open the sliders button from any editor. You can change all the shared preferences in one place, including settings for tools you have yet to open.

| Setting | Effect |
| --- | --- |
| Reach | Sets the spread of an elastic move along each side of the selection. |
| Transition | **Clothoid** changes curvature at a constant rate. **Bloss** eases the rate at the ends. |
| Ramp angle | **Auto** starts a shared fork at 6° and can try 8° or 10° for a tight loop. With Anarchy, a lane that ends or begins uses 0°. A manual angle applies to both ends. |
| End transitions | Sets the share of the bend used by each transition. A straight approach is outside that length. |
| Spiral length | Sets a loop’s transition length as a percentage of its radius. |

At **0°** the exit starts in the exact direction of the lane. This works well when the lane ends. With **Keep**, the lane continues straight ahead, so the ramp needs room to separate. Noodle uses the normal fork and clearance checks at that end even when Anarchy is on. If the two ends use different angles, Settings shows both values. [See how we tested the fork](testing.md#test-the-fork-angle).

**Enable grade limits** starts unchecked. Turn it on to use the road and rail switches. Their starting values are 6% and 1.5%. Limits apply in both directions, including with Anarchy active. The game’s construction and clearance checks still apply when Noodle’s limits are off.

Open **Road profile** or **Track profile** to find the steep parts. **Min** and **Max** cover the entire section, including the approaches to a loop. Positive grades climb and negative grades descend in the direction shown on the graph. A loop can be level at both ends and still have a minimum of −5% and a maximum of +7%. Hover over either value to locate it on the map and all three graphs.

Grade limits also check the fitted game segments. A short segment can be slightly steeper than the design. If a loop exceeds an enabled limit, try **Fit to** with the displayed percentage. It restores a level lower approach and fits the bends again.

[Try these tools on a practice map](practice.md) · [Back to Noodle](../README.md)
