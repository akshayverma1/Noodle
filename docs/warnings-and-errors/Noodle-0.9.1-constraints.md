# Noodle 0.9.1 | Remaining editing restrictions

Review of the [original workbook](Noodle-warning-audit.xlsx) against the local source on 27 December 2026. **W** is an Excel row in *Warnings*. **L** is a row in *Other limits*. The workbook describes public 0.9.0 at `2c917c0`. Its 290 warnings and 110 other limits include multiple causes for one message, historical rules and intentional safeguards. The 38 recorded decisions include items marked for discussion.

**Start with Move at lane changes, Draw at existing nodes and the width check in Parallel.** They affect ordinary edits on an established boulevard. A version bump is the only product change in this review. These proposals have not been applied.

## Where an edit can be refused unnecessarily

| Priority | Case and workbook rows | What happens in 0.9.1 | Recommended change and test |
|---|---|---|---|
| 1 | Move at a change of width or road type · L33–34, L99, W105 | Select the node between two and four lanes. Move demands identical road types and matching lane counts on both sides. Its history also assumes one type for the entire stretch. | Let an explicit grip move both approaches. Store each section’s type, width and direction, preserve its offset from the median, and verify both after undo and redo. Keep automatic movement across a junction opt-in. |
| 1 | Move on a transit street · L25, L103, W286 | A road with no eligible car lanes can fail the initial pick. A separate check rejects any stale child lane before determining whether it matters. A working bus lane alongside ordinary car lanes does not by itself trigger the first rule. | Pick existing geometry as Smooth does. Recheck actual live routes before applying. Keep stricter lane checks for a new car ramp. Test a transit-only stretch and a road with a deleted auxiliary lane separately. |
| 1 | Draw at a lane change · W114, L50 | Draw can attract the cursor to a two-arm node within 8 m, then reject that very node because the lane count changes. | Support a T-junction where through movements and required turns survive. Until then, prevent snapping to a point that the next step must reject. |
| 1 | Parallel on a road that narrows before a bend · W275–276, L95–96 | The widest section determines both spacing and the width used to check every bend. An earlier wide straight can make a valid narrow inside curve look folded. | Keep the constant offset. Test each curve against its own width and account for both approaches at joins. Use the preceding segment for new corner arcs. Reject genuine folds. |
| 1 | Grade limits on paths and earlier edits · W69, L108, L39 | With optional limits on, paths inherit the road limit. The check also measures every submitted section on undo, so restoring a previously steeper road can fail. It can flag a side road already above the limit. | Scope the road setting to roads. Compare old and proposed grades on existing sections. Let exact restoration proceed under native and structural checks. Test undoing a change from 8% to 5% with a 6% road limit. |
| 1 | Undo or redo requiring confirmation · L39, L41, W58–59 | A replay that would affect an additional object can be buildable yet require consent. The tool discards the replay before the player can decide. | Keep the affected objects highlighted. Offer Confirm and Cancel for that exact preview. Cancel must leave history unchanged. A changed list of objects needs fresh consent. |
| 2 | Ramp at a change of type · L7–8, W24 | At a two-arm node with different road types, Ramp looks for a lane drop. Two compatible lanes continuing into two lanes can fail even though Connect recognises them. | Offer a shared branch using Keep. Preserve both road types. Require an actual spare lane for a dedicated exit and verify through traffic. |
| 2 | Smooth and Parallel at a fork · L99, W264–265, W272–273 | Noodle requires the continuation to win from both directions, turn at most 60° and beat the next choice by at least 5°. It hides downstream targets when the choice is close. | Use those tests for automatic selection. Let the player click the intended outgoing segment or a waypoint. Highlight the entire route before applying. |
| 2 | Drawing a shallow crossing · L52, W112 | Even with Create intersections enabled, the angle test silently ignores some true crossings at the same height. | Mark skipped crossings in the preview. Offer an explicit junction when the game can fit one. Keep deliberate overpasses and near-parallel overlaps separate. |
| 2 | Draw with automatic type matching · L47, W119 | Auto can inherit the first snapped path while the next snap still considers nearby roads. The design then fails the network-family check. | Filter candidate ends using the other fixed end. Release that restriction when the original attachment is removed. |
| 2 | Decorative upgrades during Move or Parallel · W2, W4, W97 | On a new grip or copy, a missing tree, light or custom object can trigger the same refusal as a changed quay. Ordinary relocations can show an advisory instead. | Keep type, structure and functional upgrades protected. Name a missing decoration. Warn on a copy and request consent before losing an existing asset. Preserve unrelated changes when undoing a split. |
| 2 | Tram and track routing · L107, W285 | With two incoming lanes that both reach both exits, the first search consumes both destinations. The second can report a disconnection despite a valid pairing. This can also hide a pre-existing route from the comparison. | Compare directed movements before and after. Where distinct exits are required, find a valid pairing. Test the fully connected case and one genuinely disconnected lane. |

## Cases where changing the route or the explanation is safer

- **Slope and rings** · L86, L98. Slope chooses the fewest sections. A long two-section detour can beat three short sections along the boulevard. Clicking the final segment helps only at that end. Smooth can take the long way around a ring when the two picks are adjacent because the direct arm has no intermediate node. Offer a route choice or waypoint, and show the selected distance. Keep the intermediate node requirement for the current smoothing algorithm.
- **Long selections** · L21, L99, W102, W264. A 128-section traversal limit can appear as an attached end in Whole Move or an unavailable B in Smooth and Parallel. Show where and why traversal stopped. Keep the capacity limit until longer edits have been tested.
- **Misleading errors** · W55, W282–283. The error translator scans the city’s icons after Cities II refuses a build. It can report an unrelated reason. Restrict it to blocking errors for the current preview. A second message currently says sections were added even when the count went down. Show the expected and actual counts.
- **Shared paths need an additional check** · related to W285–286. A walking connection alone can satisfy the current walking-or-cycling check. Preserve cycling separately wherever a cycle route already existed. A walking-only branch should remain legal.

## Offline checks

These results exercise individual decisions in the current code. They do not establish that Cities II will accept the entire build. No city was opened or saved for this review.

| Test | Observed result |
|---|---|
| Two different one-way road types, two lanes each | Ramp’s lane-drop test failed. Shared detection succeeded. |
| Three lanes into two | The transition was found. The flag required by Draw for a continuous node was false. |
| Y-junction with turns of 20° and 23°, then 20° and 28° | Neither branch was selected in the first case. The 20° branch was selected in the second. |
| Same-height straight crossings at 10°, 14°, 15° and 90° | The intersection calculation found all four. The angle filter skipped 10° and 14° and accepted 15° and 90°. |
| Wide straight then narrow bend, 24 m inside offset | At source radii of 30 m and 32 m the solver refused a 12 m half-width and accepted 4 m. At 26 m both failed. At 40 m both passed. The test holds the centreline offset fixed. |

## Source references

Paths are relative to `src/Noodle.Mod` except where indicated. Line numbers refer to the 0.9.1 working copy.

| Area | Code |
|---|---|
| Move selection, replay and traffic | `HighwaySection.cs` 407–423 and 490–498, `HighwayLanes.cs` 259–295, `RoadRun.cs` 74–99, `MoveEdit.cs` 17–39, 93–99 and 233–238, `PreviewLinks.cs` 396–464 |
| Draw and Ramp | `DrawTool.cs` 31–36, 79–100 and 138–164, `DrawPlan.cs` 45–47, `DrawIntersections.cs` 77–85, `DrawSession.cs` 40–48, `HighwaySection.cs` 340–366, `LaneTransition.cs` 26 and 149–172 |
| Parallel width | `ParallelCopy.cs` 26–38 and 48–64, `src/Noodle.Core/ParallelFit.cs` 29–40 and 194–205 |
| Grade limits and replay | `GradeLimits.cs` 130–138 and 166–200, `ConnectTool.cs` 368–372, 431–435, 817, 1036, 1082–1090, 1153 and 1304, `Noodle.mjs` 275 |
| Route selection and length | `RoadRun.Alignment.cs` 15–42, `RoadRun.cs` 174–231, `SlopeOverlay.cs` 34–61, `SlopeRoute.cs` 25–86, `MoveGesture.cs` 42–45 and 87, `src/Noodle.Core/NativeFit.cs` 182 |
| Structures and decorations | `RoadPlan.cs` 59–77, `RoadAttachments.cs` 121–145, `PreviewGeometry.cs` 96–104, `PreviewImpact.cs` 86–91 |
| Track and path connectivity | `TrackGeometry.cs` 39–41 and 127–152, `PreviewLinks.cs` 344–385 |
| Error messages | `ConnectTool.cs` 149–150, 940–945, 1154–1157 and 1356–1408, `PreviewLinks.cs` 410 and 417 |

## What to keep

Keep checks for a real disconnection, a changed road type or structure, a folded inside edge, a stale selection, an unintended demolition and a native refusal to build. Noodle should continue to respect the user’s Anarchy setting. The old height and slope messages in W71–72 and the old blanket ban on smoothing through junctions in W265 are historical. They should not be counted again as outstanding fixes.
