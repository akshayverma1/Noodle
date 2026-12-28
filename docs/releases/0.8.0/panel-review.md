# Noodle 0.8 panel review

[Playtest guide](../../../README.md) · [0.7 comparison](../0.7.0/panel-review.md) · [In-game checks](../../testing.md)

Can you see both joins, tell which lanes connect and judge the slope with the construction controls open? The screenshots below come from the paused Cities II practice map. **Slope down**, **Parallel copy** and the three views under **Left-hand traffic** use stock roads without Anarchy. The other views use the Development playset. Select a view to inspect it at full size.

## Frame and controls

The original panel had more space at its sides than above the quick controls and below the action. [The panel styles](../../../src/Noodle.Mod/Noodle.css) now use the same 14 rem inset on all four sides of the body and action strip. The 356 rem editor and narrow tool column occupy about 23% of a 16∶9 view at the tested UI scale. The action stays visible when settings scroll. Numeric fields are 74 rem wide. Values and units share a 20 rem line box. The slider rail starts at the label edge.

The eight tools stay in a column. The launcher is a white loop with a crossing and a tail, with no coloured nodes. Snap controls, the height step, curvature, the profile, underground view and Anarchy share the top row. Snap options change with the active tool. Disabled Anarchy explains that the mod is missing. Extra controls open on the right to keep the active road visible in the middle.

## Read the road on the map

[![Loop with curvature comb, crossing and approaching grades](images/loop.jpg)](images/loop.jpg)

On the loop, the original short pink lines disappeared against dark asphalt. The revised comb points outwards on both left and right turns. The line through the tips shows where curvature changes. It is scaled within each selection, so the numeric radius in the profile is the comparison to use across selections. The graph marks both passes through the crossing. The small targets labelled A and B move the two approach bends. The larger solid A and B badges identify the road contacts.

[![Crest with seven sharp turns on the existing route](images/crest.jpg)](images/crest.jpg)

The crest example exposed a misleading graph. An alignment made of straight pieces had zero curvature within every piece, even with a visible turn at each join. The graph now marks those corners separately. The grade labels at the ends use the tangent of the first and last sections. In this example both are level. The grade reaches just over 4% between them.

## Edit the existing shape

| Practice view | What to check |
| --- | --- |
| [Slope down](images/dip.jpg) | On the neighbouring straight road, **Slide** places a 33.75 m level run between the old nodes. **Return** brings the slope back to B. |
| [Move](images/move.jpg) | A dashed trace marks the old road. The orange grip sits on the new alignment. Numeric changes offer **Move**. A drag applies on release. |
| [Move together](images/together.jpg) | As neighbouring points follow, the comb shows the two reversals. A short reach should leave more of the ends untouched. |
| [Smooth](images/smooth.jpg) | Compare with the same road in **Slope up**. The row of sharp vertices becomes a continuous curve that keeps the broad bends. |
| [Parallel copy](images/offset.jpg) | With the tool in copy mode, side, gap and direction replace the fitting controls. The original road stays visible beside the preview. |
| [Ramp on a bend](images/bend-exit.jpg) | Follow the outer lane as the main road curves away. Switch off **Tangent** to return to the editable gap. |
| [Loop under](images/under.jpg) | The entry climbs onto supports, then returns at ground level. The two approach controls are separate from the main radius. |
| [Straight entry loop](images/tangent.jpg) | The rim control is clear of the editor. The amber action warns about a separate low crossing when Anarchy permits the overlap. |

## Left-hand traffic

[![Two one-way approaches join their own lanes on the two-way road](images/merge.jpg)](images/merge.jpg)

Follow the green arrows on the upper arm and the orange arrows on the lower arm. The two approaches stay on their own sides as they enter the two-way road. The [angled approach](images/angled.jpg) uses the same traffic arrangement with different bearings.

In [Balance](images/balance.jpg), the picker shows which roads will carry the changed lane counts. A drops from four lanes to three. B gains a fourth lane. The subdued Anarchy control in the top row means that this session has no Anarchy loaded.

## Limits of the review

The camera presets leave more space on the left and above the bottom toolbar. Player rotation, zoom and display scale still influence what is visible. The game places its own price tag and traffic warnings. These can cover a handle briefly. The editor is scrollable on short displays. The automated [panel tests](../../../tests/ui/test-panel.mjs) cover the controls and commands. They do not establish legibility at every game resolution or scale.
