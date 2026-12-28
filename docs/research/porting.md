# Noodle porting notes

The Windows mod is now playable. Start with the [player guide](../../README.md) and [verification report](../testing.md). The following notes describe the design of the original 2D prototype and the sequence used to port it.

## Check the Windows environment first

1. Record the installed game build, mod versions and playset. Check the [official modding toolchain](https://www.paradoxinteractive.com/games/cities-skylines-ii/modding/dev-diary-3-code-modding) under Options → Modding. Inspect local assemblies and the current template before choosing APIs or target frameworks.
2. Compare [Network Tools](https://github.com/lucarager/CS2-NetworkTools) against the installed release. Upstream lists node-based Connect with a loop option. Verify what works locally, especially lane picking, preview, validation and construction. Record the revision you evaluated. Reuse its infrastructure if it makes the port simpler. A local checkout is sufficient.
3. If using upstream, read [CONTRIBUTING.md](https://github.com/lucarager/CS2-NetworkTools/blob/main/CONTRIBUTING.md), fetch submodules, check CSII_TOOLPATH, SDK, targeting pack, UI and Unified Icon Library dependencies. Inspect deployment targets before building the solution. Isolate local output to avoid overwriting or loading two copies. Preserve [the MIT notice](https://github.com/lucarager/CS2-NetworkTools/blob/main/LICENSE.txt) with reused code and check dependency licenses separately. Keep publishing disabled.

## What to preserve

- **Connect** picks a directed lane on each road. Both lane choices remain editable after the second pick. Keep straight and curved modes, bend control, midpoint elevation, grade in percent, direction arrows and cancel. Check wrong-way picks and lane drops.
- **Curves** default to G2 clothoids. Match tangent and signed curvature at joins. Keep eased G3 under Advanced if useful. Its cubic curvature law also matches curvature rate and looks very similar. Preserve the signed curvature comb, curvature plot and elevation profile with a shared distance cursor.
- **Loops** turn either way. Use a transition spiral, a constant-radius arc and an exit spiral. Scale spiral length with radius. Slide eligible attachment points along their chosen lanes when space is tight. Show any movement or radius limit before applying. Preserve fixed ends when locked. Never silently alter a shared junction.
- **Split** drops one outer lane, follows the main road in parallel while climbing or descending, then peels away. Allow flattening after the parallel run. **Divide** separates opposing carriageways into two one-way highways. **Move** refits neighboring curves as a node moves.

## Geometry reference

Keep the solver in a game-independent C# library using double precision. Put game coordinates, road prefab data, tool state, rendering and construction in adapters.

| Source in prototype/ | Responsibility |
| --- | --- |
| model.js | scene presets, compute order, trims, splits, divides and vertical profiles |
| lanes.js | signed lane selection, offset pose, available slide and resolveLoop |
| euler.js, loops.js | endpoint fits, curvature transitions and directed loops |
| geometry.js, through.js | sampling, offsets, fallbacks and editable through-points |
| app.js, instruments.js | interactions, project files, undo and plots |

Plan coordinates are metres, x right and y down. Elevation z increases upward. Positive turns go right, angles are radians and curvature is in inverse metres. Convert handedness once at the game boundary. Station d measures horizontal distance along the sampled path. ta and tb are fractions along parent roads. Lane numbers start at 1 from the driver's left, positive along the reference direction and negative against it. Read actual lane positions, direction and traffic handedness from the game. Prototype lane width 4.1 m, verge 1.1 m and median 3 m are illustrative.

Connect uses a central 16% grade blend. Exit grade in percent equals `200 * (z1 - z0) / L - entryGrade`. Check both limits, parent slopes, road width, bridge clearance and terrain separately. The prototype only targets endpoint heights. Its terminal trimming is visual.

## Verifying the port

Each project in fixtures/ has a matching key in expected.json. The selected road has 33 evenly spaced station samples with position, unit tangent, signed curvature and elevation. Divide uses the right branch plus leftSamples for the other branch in plan. A and B provide standalone pose inputs for testing connectors before porting parent roads. Piece start and end values are curvatures. Use tolerances and compare the fitted game road separately from the mathematical solution.

- **first-connect** goes from (0, 0) to (200, −64.1) with eastward tangents and zero endpoint curvature. Length is about 215.667 m. **first-straight** is 200 m. **connect-lanes** exercises reselection on curved roads.
- **loop-40** goes from lane 2 to lane 1. The contacts slide 8.587 m upstream and 8.537 m downstream. Two 15.6 m spirals flank a 247.655° arc at radius 40 m. Total plan length is about 204.092 m. **loop-fixed** needs 51 m for this layout. The limit depends on the geometry.
- **loop-crossing** deliberately crosses itself. The 6,528 tight-loop checks require clean simple loops. A separate 3,264-case stress test checks that crossings are detected, including 1,686 self-intersections in the reference run. Block unsafe or unverified crossings. Inspect spiral and easeFallback flags before labeling continuity.

## Milestones after preview

1. Prove one native Apply operation on a disposable map. Use a shared plan for preview and construction. Fit a small number of native segments with measured position, heading and curvature errors. Avoid turning every display sample into a node. Verify actual lane paths, cost, cancellation and failure cleanup. Check save and reload with the mod enabled and then disabled on a copy.
2. Add the tight-loop and reverse-side cases, grade controls, plots, collision checks and visible limits. Test the built result after network regeneration.
3. Add Split, Divide and Move with correct lane counts and smooth neighboring roads. Validate both traffic sides and undo behavior before using a valued city.

The JavaScript interaction harness stubs browser drawing. Its results cover prototype logic. Game rendering, routing, native curve fidelity and save compatibility require Windows tests.
