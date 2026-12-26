# Noodle 0.9.0 beta

[Tool guide](../../guide.md) · [Practice map](../../practice.md) · [Build and test](../../testing.md) · [Noodle](../../../README.md)

## Open the toolbar

Click the bowl or press **Ctrl + Shift + N**. Hover over an icon for its name and instructions. Closing a tool leaves the toolbar open and keeps your draft. You can change any tool’s settings from the same panel. Grade limits start off.

## Choose a connector

**Auto** matches the roads you pick. If their lane counts differ, it picks the one with fewer lanes. Hover over **Auto** to see which road it will use and why. **Recommended** stays visible as you scroll and includes the one-lane one-way highway and both selected road types. Pick a road to use it again on the next connection. Noodle remembers highways and streets separately for the current city session.

**Keep** gives a shared lane room to fork, including with Anarchy on. A lane that ends or begins can join at 0° with Anarchy. **Loop** follows your lane picks. See [the 101 m loop test](../../testing.md#test-the-fork-angle).

## Check the shape before you build

- Green arrows follow traffic on the proposed connection. Two-way roads and tracks show both directions.
- **Curve** keeps the extra length straight on the longer side of a corner. Drag **Bend** for a different shape. Set it to 0 to restore the automatic turn.
- The grade graph shows **Min** and **Max** across the whole route. Hover over either value to find the spot, even when both ends of a loop are level.

## Lay tracks

Open **Draw → Road or track → Tracks** to lay train, subway or tram tracks. Choose **Connect** and pick two matching open ends to fill a gap. Use **Ramp** for a one-way branch and **Divide** or **Merge** to separate or combine the two directions. **Move**, **Parallel**, **Slope** and **Smooth** work on continuous stretches of standalone track. See [Tracks](../../guide.md#tracks).

## Move and copy roads

- **Move** lets you Shift-click nodes on one or more roads and drag them together. The selection stays visible after release. A stiffness adjustment has its own undo step.
- **Parallel** has its own toolbar button. Drag the copy across the original road or track to switch sides. The traffic direction stays as you set it.
- **Ramp** lines up the median when a two-way road changes width. The through section shifts sideways along its full length. On asymmetric highways the ramp separates sooner to keep road markings apart. With Anarchy on, shared lanes still fork at 5° and dedicated ramp lanes join at 0°.

Try these controls on a [fresh practice map](../../practice.md) before editing a favourite city.
