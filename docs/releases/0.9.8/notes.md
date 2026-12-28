# Noodle 0.9.8 beta

[Paradox Mods](https://mods.paradoxplaza.com/mods/174557/Windows) · [Tool guide](../../guide.md) · [Report an issue](https://github.com/akshayverma1/Noodle/issues)

## Fewer nodes on curves

- **Connect and Draw** use longer sections where they can follow the bend and slope. Connect can space nodes across both turns of an S-bend. Draw keeps your points and intersections.
- **Smooth** removes extra nodes by default. Choose **Nodes → Keep** to keep the same number.
- **Parallel** keeps lanes aligned where the road changes width and avoids splitting long straights. It lines up nodes by default for bridge supports. Choose **Nodes → Change** to use fewer nodes.
- **Slope** picks **Keep** or **Change** to fit the slope. Change can move, add or remove nodes. You can add a crest and a level run even on a single section.
- **Undo and Redo** restore nodes removed by Slope or Smooth and nodes added by Slope.

## Slopes and junctions

- **Ease in and Ease out** let you adjust each end of a slope separately. Both start at 20% and show the distance in metres.
- **Reset** keeps your Slope mode, selected points and held end.
- **Snap in Slope** brings the crest, dip and level run to nearby nodes when you drag or type a distance. Snap back to existing nodes to return to **Keep** unless you chose **Change** yourself.
- **Hold either end in Slope** and raise or lower the other, even at a junction. An automatic level change can use a nearby junction to avoid a very short section.
- **Slope through a tight fork.** The start of a nearby branch can follow the through road’s grade to reduce texture tearing. The highlight stops at the first branch node.
- **More room to climb or descend.** Connect leaves a short level section at the junction. Ramp stays level through the taper.

## Drawing and editing

- **Shift-click in Draw** for a straight section. Release Shift to bend again, all in one drawing.
- **Edit nodes in Move.** Use the new toolbar to add, remove or slide a node. In Move, Ctrl-click a section to add a node, Ctrl-click a node to remove it or Shift-drag to slide it along the network.
- **Change one point at a time.** Click A or B in Connect, Merge, Smooth, Slope or Parallel to pick a replacement. The other point stays put. Press Esc to cancel. In Connect and Slope, use **Switch** to swap A and B.
- **See more of the finished road.** Once the game renders the preview, sidewalks, shoulders and upgrades show through. The outline and handles stay visible.
- **Parallel previews** follow changes in road width. The blue highlight stays flat on slopes in Parallel, Smooth and Slope.
- **Draw through tighter crossings.** Curves can follow uneven ground through an intersection. Draw lets the game and Anarchy decide if there’s room, and you can fix one-way directions after building.
- **Reuse a crossing node.** With **Create intersections** and **Snap** on, Draw can reuse an existing node on your line.
- **Draw** skips port roads by default. You can still pick one or snap to a port road to continue it.
- **Smooth** lets you keep the existing alignment or line up the left, centre or right lanes where a road changes width.
- **Search and star your favourite roads, tracks and paths** in any network picker. Draw and Move highlight nearby nodes, and the handles in Ramp, Divide, Merge and Parallel turn with the camera.

## Connections and lane changes

- **Undo a connection.** Connect now shares Undo and Redo with Move, Smooth and Slope. Undo removes the connector and restores the sections it split or changed.
- **Choose how a curve joins.** Flip A and Flip B work independently on one-way branches. At a rounded stub, Connect follows the main road and lets you drag to choose a lane.
- **Balance lanes in Connect.** Add and Remove use the connector’s lane count at nodes and between them. With a two-lane connector, Balance takes two lanes off the road after the exit and adds two after the merge when matching roads are available.
- **Create missing roads automatically with Road Builder.** Turn this on in Settings for Connect and Merge. A pair of four-lane highways can merge to become a custom eight-lane one-way highway or a highway with four lanes each way.
- **Divide and Merge** now handle more layouts. Split a four-lane one-way road into 1 + 3, 2 + 2 or 3 + 1 lanes. Divide an asymmetric road by direction or merge two one-way roads travelling the same way.
- **Split or combine tracks** in Connect and Ramp. Merge can bring two double tracks onto four running lines when available, or onto a shared double track.

Road Builder is optional and automatic road creation is off by default. Cancelling a preview can leave a new road in Road Builder. Keep it enabled for saves that use those roads.
