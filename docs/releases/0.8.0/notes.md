# Noodle 0.8.0

[Windows package](../../../builds/Noodle-0.8.0-Windows.zip) · [Play on the unlocked practice map](../../../Play-Development.cmd) · [Guide](../../../README.md) · [Checks and limitations](../../testing.md)

## Start with an existing road

**Move** now works like the Move prototype. Drag between two nodes to pull out a bend. Neighbouring sections follow the drag, with less change as the distance increases. Release to build. Turn up **Stiffness** for a more local change, then choose **Adjust move**. **Ctrl+Z** restores the shape from before the drag, including the original node count. **Ctrl+Y** brings it back. Shift-click a through node for a sharp corner. History and corner markers last for the session.

**Smooth** fits a string of clothoids to the route you select. It follows both the nodes and the bends between them, keeping the position and heading at each end. Increase **Smoothing length** to soften short wiggles. Set it to zero to pass through every node. The curvature graph and the pink comb on the map help you compare the two results.

![Smooth fitting through a series of existing bends](images/smooth.jpg)

**Parallel copy** is a setting under Smooth. It measures the gap from the edge, follows changing curvature and leaves the source in place. Choose the side and traffic direction separately. For a bend that’s too tight to fit the inside edge, try the outside of the bend or a smaller gap. The copy uses the source road or track type. [How the offset works](../../research/network-tools.md#parallel-copies)

## Shape the climb

- Set global maximum grades in **Advanced** or in Noodle’s game options. Roads start at **6%** and railway tracks at **1.5%**. Each limit can be changed or turned off. Anarchy leaves these limits in effect.
- Open **Road profile** for elevation, grade and curvature. Hover to match a point on the graph to the road. The two lines on a loop mark the crossing. Grade checks include the steepest points between nodes.
- In **Slope**, choose **Keep** to use existing node locations or **Slide** to position the crest and level run accurately. **Free end** keeps your typed sign when you change which end stays fixed.
- Try a **3%** climb with an **8.75 m** height limit. **Hold** levels off to the free end. **Return** comes back to B after the flat section. Allow room for the easing at both ends of the climb.

## Connect and build

**Loop** makes room for the climb when sizing an automatic loop. Resize individual approach bends or move their centres with the labelled handles. **Fit to 6%** uses your selected limit to recover from a steep manual edit. The profile marks both passes through the crossing and shows the steepest grades.

**Ramp** accepts a pick on a curved road. Aim near the middle of a one-way bend to use its outside edge. Try **Tangent** to leave the curve in a straight line. A negative gap brings the ramp inside the projected edge. Entrance and exit ramps each offer a choice of how the main road gains, keeps or loses lanes.

**Draw** can go straight from placing points to **Build**. Click the last point or press **Enter** to review, then **Extend** to add more. Lowering an elevated road keeps the surface view until the road reaches its tunnel depth. Use the underground view to connect to tunnel ends.

## Try it locally

The white loop opens Noodle. Use **? Help** for examples on the practice map. **Play-Development.cmd** includes the cached Development packages. **Play-Noodle.cmd** uses stock roads. A grey Anarchy icon means it didn’t load.

Close Cities II before changing versions. Keep only one build of the mod in the local Mods folder. The [installation guide](../../testing.md#update-the-installed-development-copy) covers the release package and the two practice launchers. Use a disposable city first, especially with custom roads and other network mods.

[Previous release](../0.7.0/notes.md) · [Panel review](panel-review.md)
