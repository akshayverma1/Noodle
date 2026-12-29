# Noodle 0.9.9 beta

[Paradox Mods](https://mods.paradoxplaza.com/mods/174557/Windows) · [Tool guide](../../guide.md) · [Report an issue](https://github.com/akshayverma1/Noodle/issues)

## Move

- **Slide a junction** along a connected road. Choose Slide or hold Shift while dragging.
- **Match a height** with the eyedropper beside Height change. Pick a node, road, track, path or object. Buildings and props use their base height.
- The slider shows the selected node’s absolute height. With several nodes selected, the last one you selected matches the picked height. The others move by the same amount.
- Fixed cases where Undo failed after adding a node on a section with different heights on each side or moving several nodes at once.

## Smooth

- Turn on **Adjust branches** at a fork to line up both branches with their lanes on the main road. The far end of the other branch stays in place.
- **Smooth slope** replaces Heights. Choose No to smooth the bend while keeping the existing heights and slope.
- Fixed a case where Smooth asked you to choose a shorter stretch at a fork with approaches at different heights.

## Draw

- **Right-click once to pause.** Click either endpoint to continue from there. Right-click again while paused to remove the last point.
- When you follow terrain without snapping to a network or changing the height, the game fits the ground between nodes. Uneven hills no longer need a node for every small change in slope.

## Shortcuts and previews

- Press **Enter** to build or apply a preview. You can reassign Build or Apply, Undo and Redo in Settings. Undo and Redo briefly show which edit changed.
- All nine tools have configurable shortcuts. Hover over a toolbar button to see its available shortcut.
- **Give Noodle shortcuts priority** is off by default. The game and other mods keep shared shortcuts. Turn it on in Noodle’s keyboard settings to give Noodle those keys while its toolbar is open.
- Blue previews now follow the road through junctions. Toolbar tooltips stay next to the toolbar with a panel open.
- Road edits carry custom names over to rebuilt streets when the original street can be identified. Noodle leaves conflicting custom names alone.
