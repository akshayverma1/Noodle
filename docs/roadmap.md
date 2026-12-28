# Roadmap

## Planned

- MCP server so that AI can build complex interchanges quickly and precisely.
- Demo video
  - Storyboard demo video.
  - An an empty/semi-empty Asterholm map, create impressive interchanges. Record build timelapses showcasing different tools
  - Edit and add graphical overlays, motion graphics and sound.

## Done

- **Road Builder integration for Lane maths.** Opt-in prototype for Connect. Test a 2+2 to 4+2 highway with Road Builder 0.8.2, reuse on a second connection, Undo and save/reload. Check that disabling Road Builder disables the setting and shows installation instructions.
- **Defer custom road creation until Build.** Reuse existing roads for full previews. For missing Connect and Merge layouts, keep the configuration in memory and draw the proposed width and lanes while editing. On Build, register the road with Road Builder, wait for the game's preview and apply that same selection. Verify that cancelling before Build leaves no new road. Road Builder 0.8.2 needs a registered road for a native preview, so a failed build may still leave an unused road.
- [Bug] Unable to connect a 2 lane one way highway to the outer 2 lanes of a 4 way one way highway.
- [Bug] Smooth ruins the alignment of any connecting ramps which are closer than 0 gap at junctions it encounters. It should leave them alone, but I'm not sure if this is possible.
- [Improvement] For one way networks selected at their ends, let the user select A and B in any order.
- **Divide** unidirectional and asymmetric roads. For unidirectional roads, the user should be able to decide how to distribute the available lanes.
- **Merge** unidirectional roads into larger unidirectional or asymmetric roads.
- [Improvement] Show "align lanes" options for smooth when the selected roads have different widths: left, center, right. It would great if we could have a fourth (default) option called keep, which retains the current alignment.
- [Improvement] Add button to flip A and B.
- **Lane mathematics for tracks.** Let Connect and Ramp divide or combine tracks at a branch. Match the running lines to the appropriate incoming and outgoing tracks, preserve through traffic and verify reachable routes in both directions.
- **Undo and redo for Connect.** Add completed connections to the shared Move, Smooth and Slope history. Restore the selected approaches, including any split or changed sections, and check that undo preserves existing traffic and later unrelated edits.
- Add the ability to favourite networks.
- Hold shift to draw straight segments

### Node editing

Focus on three [Network Tools](https://github.com/lucarager/CS2-NetworkTools#tools) operations for this release.

| Tool        | What the player can do                                                        | First check                                                                                        |
| ----------- | ----------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------- |
| Add Node    | Click a point on a segment to split it without having to drag it.             | Insert a node on a sloping bend. The curve, grade and traffic direction should stay the same.      |
| Remove Node | Remove the node between two segments and join them.                           | Add a node, then remove it. Compare the resulting road and its lane connections with the original. |
| Slide Node  | Drag a node along the road while keeping the alignment and elevation profile. | Slide along an S-bend and check that the road stays put as the two segment lengths change.         |

Network Tools lists Slide Node as upcoming. Check for an implementation before porting it. If it’s still unavailable, use the behaviour above as the design brief. Keep the [upstream notice](../src/Noodle.Mod/NOTICE.txt) with any adapted code and update the list of components it covers.

## Deferred — Super Node creation and separation

- **Create** would combine nearby nodes into one intersection, such as two staggered T-junctions.
- **Separate** would split an existing intersection into connected junctions by moving one or more approaches. This includes vanilla intersections.

Roads often meet at angles other than 90°. On curved or multi-arm junctions, it can be unclear which approaches should stay together and how to reconnect them. Revisit both tools together with examples that cover approach geometry, lane connections and turning routes.
