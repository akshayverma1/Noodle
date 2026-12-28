# Noodle panel review

The goal is to keep the road visible while editing a junction. These are the actual panel components rendered in a separate window with sample game data, a plain background and the installed Overpass font. The viewport measured about 1,254 × 1,006 pixels. The strip along the bottom belongs to the test page. The figures below exclude that strip from the measured panel dimensions.

## First pass

1. [Ramp](images/01-before-ramp.jpg) is crowded. The 382 × 809 panel occupies 80% of the available height. The side buttons sit beside a count that does not explain what left and right refer to. The two road summaries take more space than the choice of which lanes to keep. Show the direction, side and effect on the main road together. Give each map handle the same icon as its field.
2. [Loop](images/02-before-loop.jpg) needs clearer priorities. The name of a mathematical curve and the curvature comb compete with the main shape. The two lane steppers duplicate a map gesture. Give the shape, radius, crossing order and centre controls priority. Explain the lower limit and retain numeric input.
3. [Draw](images/03-before-draw.jpg) has room for a clearer elevation control. Auto could mean several different things. Name the terrain option and show both the elevation and its step. Put the spiral choice in Advanced. Keep the explicit Finish action.
4. [Connect](images/04-before-connect.jpg) repeats the endpoints. The 382 × 817 panel uses blue for unrelated selected states and the small Snap button is easy to miss. Retain the lane counts and road picker, show one line per change, and make the automatic choice clear.

## Noodle revision

The first pass kept a cost summary. The native preview already shows the price on the map. The primary action now stands alone, with a secondary drawing action only when relevant. Undo uses right-click. Close preserves the draft. Restore defaults lives in Advanced and leaves the selection in place.

I tested these screen layouts with the same game typeface at about 1,055 px of view height. The rail takes an extra 78 UI units of width and has room for eight tools without shrinking their labels. The open editor is 356 UI units wide. The trial Ramp panel took about 600 pixels vertically, or 57% of the view. Most of the map remains clear down the middle.

- [Ramp](images/36-noodle-ramp.jpg) gives the two lane counts a dedicated heading. The traffic order matters. A 5 → 4 exit in one direction reads as 4 → 5 for an entry. Icons above a slider and its left endpoint now start on the same line. Units and editable figures share a type size and line height.
- [Connect](images/38-noodle-connect.jpg) keeps the road selector and lane policy together. [Loop](images/39-noodle-loop.jpg) uses the centre of the crossing as part of its icon. Merge and Divide were too similar when both had forked arrows. Merge now points to one destination. Move uses four arrows.
- [Slope](images/37-noodle-slope.jpg) keeps a small side view because changing vertical shape is hard to judge from overhead. The other tools leave both graphs under Advanced. The graph in this mockup uses example data.
- [Help](images/40-noodle-help.jpg) collects shortcuts and practice examples. The example buttons appear only on the practice map. In [Draw](images/41-noodle-draw.jpg) I found that the close-road button interrupted the sequence from road type to traffic direction. I subsequently moved it next to Finish and renamed it Join ends.

The HTML editor uses a local fallback for the launcher and Anarchy emblem. The game supplies its floating button and the installed Anarchy SVG. The layouts in this section are for comparing spacing and readability. They cannot verify map interactions, game rendering or screen reader support.

## In the game

At 1,728 × 1,088 the [Connect panel](images/46-game-noodle.jpg) occupied 321 × 469 pixels. The tool list alongside it was 63 pixels wide. The native floating button picked up the HUD’s background, size and selected state. The icon sits among the other mods. Their order changed across launches, so the launcher has its own N-shaped road with blue and orange ends.

The player can follow the lane count from left to right. The unit now sits beside the value in the same type size, and the left edge of the slider lines up with its label. The game displayed ₡216 next to the pointer without a second cost on the button. A long road name still needs a tooltip. The best place to inspect a junction is near the centre of the screen, as an approach at the far left can be partly covered by the editor.

[Practice Help](images/47-game-help.jpg) includes examples. [Release Help](images/58-release-help.jpg) uses the same space for the current tool and its shortcuts. Both leave the central preview visible. In [Slope](images/55-slope-grades.jpg), a single average grade hid the steeper descent. Showing both grades exposed a 6.47% climb and a 9.56% descent in this example.

The launch button, Help, close and return to a draft responded to mouse input. The automated keyboard did not trigger the game menu with Noodle closed, or the toggle and Escape with Noodle in use. This leaves physical keyboard behavior unconfirmed.
