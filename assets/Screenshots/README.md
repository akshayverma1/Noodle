# Noodle · Road & Rail Tools

The nine 960 × 540 previews are composition studies. The roads are drawn from centreline geometry and the tool controls are illustrative. The kit contains no Cities Skylines II save or mod.

## Capture notes

| Shot | What the viewer should see |
| --- | --- |
| 01 · Turbine | A near-vertical view of four sweeping turns around two crossing highways. Use Charlotte’s I-85 / I-485 as a reference. The plan is a simplified interpretation. |
| 02 · Freehand | Draw one continuous winding road. Show the last few bends taking shape under the pointer. A short recording would help here. |
| 03 · Connect | Keep both existing roads visible beyond the two selected points. Hold on the S-shaped preview before committing. |
| 04 · Parallel | Follow the undulating section into the sharp corner. Keep both the original corner and the rounded outside offset in the crop. |
| 05 · Split and merge | Follow the two carriageways around the same small wooded island. Keep both ends of the split in frame. |
| 06 · Ramps | Leave room for the parallel run of each ramp. Mention **automatic lane maths** in the caption when the game capture shows the lane changes. |
| 07 · Best-fit loop | Keep the diagonal road close to the outside of the loop so the space constraint is visible. |
| 08 · Move | Lock the camera. Drag the curve and hold on both adjoining sections to show that the road stays smooth. This is the other strong candidate for a recording. |
| 09 · Smooth | Lock the camera and the endpoints. Compare the two states at identical scale. |

## Clothoids

The diagram is supplied as editable SVG and a 3600 × 1960 PNG. Both 400 m alignments turn through 90° with a 100 m minimum radius. The right-hand bend uses two 100 m clothoids joined by a 57.08 m circular arc. The yellow lines show curvature along each road.

## Reusing the geometry

Source/shot-plans.json contains simplified centrelines in screen pixels. Positive y points down. The two Smooth paths share a 960 × 267 frame. These are 2D layout references without elevations or game coordinates.

To rebuild the studies with Node.js 22, open Source, run `npm install`, then `npm run render`. The individual images and contact sheet appear in Source/out. To regenerate the diagram, use `npm run diagram`. The SVG uses Helvetica Neue with Arial and sans-serif fallbacks.
