# Noodle UI guidelines

Keep the map visible and put the next decision close to the selection. Use the existing controls in [Noodle.mjs](../src/Noodle.Mod/Noodle.mjs) and the shared rules in [Noodle.css](../src/Noodle.Mod/Noodle.css).

## Arrange a tool

1. Keep view and snap controls on the left of the top row and shared history on the right. A full-width rule separates this row from the editor.
2. Start with the choices that determine what the remaining controls mean. In Ramp, show direction, ramp and main-road pickers, ramp lanes, main-road policy, shape and elevation in that order.
3. Keep related choices together. Add an inset divider when the scope changes, such as between Move’s behaviour and the selected node’s offsets. Keep a network picker with the choices it controls.
4. Put the elevation step directly above the first distance it adjusts. Hide it when no visible control uses it.
5. Render the action bar only when it contains a message or an action. Put a compact Reset immediately before Build when the draft has changed. Keep Build green and let it fill the remaining width. Reserve amber for changes that need confirmation.
6. Keep route measurements in Profiles. Match the main panel background and leave 14rem on each side of the full-width rules between graphs. The bowl in the tool header opens About. Esc returns to the toolbar.

## Space and label controls

- Use `stack()` for rows. The content inset is 14rem. Consecutive rows get 8rem. A `noodle-block` divider has 10rem on each side. Give the first visible row no extra top margin.
- Keep top-row icon buttons 32rem square with 4rem gaps. Align groups with the content edges. Use `toggle()` for segmented controls. Allow 2rem inside both ends and check the longest label in both states.
- Reserve the same row height when a selection adds a Clear button.
- Give an empty tool one short, grey instruction. Say what to pick next. Acknowledge the first pick when it might be off screen. Remove the instruction when the selection is complete. Reserve filled backgrounds for interactive elements.
- Use plain language, sentence case, explicit units and accessible labels. Pair icons with tooltips. For a checkbox, highlight the outline and label on hover.
- Use the shared grey button fill for secondary actions, steppers and inactive view controls. Use blue for selected controls. Keep text actions such as Clear quiet.
- Show automatic values in muted text. Make manual entry and the way back to Auto obvious. Display an unlimited reach as ∞. Keep the value readable while editing.

## Verify changes

Run `node tests/ui/test-panel.mjs` and the [layout checks](testing.md#optional-panel-layout-check) at 720p, 1080p and 1440p. Check the empty, first pick, complete, error and undo states. Watch for jumps, blank footers and clipped text. Verify the affected interactions in Cities II together in one session where possible.
