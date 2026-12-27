<p align="center">
  <img src="assets/Paradox-Mods/Gallery.jpg" width="100%" alt="Noodle Road & Rail Tools — highways winding from a bowl of noodles across the countryside">
</p>

# Noodle | Road & Rail Tools (Beta)

##### Build Sweeping Curves and Complex Interchanges with Ease.

Noodle is based on Luca Rager’s [Network Tools](https://github.com/lucarager/CS2-NetworkTools), but with a different approach to drawing roads and tracks in Cities: Skylines II.

[Get Noodle on Paradox Mods](https://mods.paradoxplaza.com/mods/174557/Windows) · [Screenshots](docs/gallery.md) · [Tool guide](https://github.com/akshayverma1/Noodle/wiki) · [Practice map](docs/practice.md) · [How it works](#how-it-works) · [Build from source](#build-from-source)

I started modding _Cities: Skylines II_ to try out some ideas I had for a better urban design tool. One of the things I’d always wanted to do in the game is build smooth, flowing interchanges.

Take something as simple as an off-ramp.

“I’d like this lane to peel off the highway, run parallel to it for a bit and then start climbing at, say, 4% so it can cross over the other carriageway.”

Bézier curves are easy enough to manipulate individually. But I’d spend ages trying to get a whole bunch of them to look like one continuous sweep. I’d get one bit just right, move a node a little further down the road and have to go back and fix the first bit again.

I built Noodle because I wanted to be able to draw that ramp as easily as I could describe it.

[![Loops — a ramp wrapping around the overpass](assets/Paradox-Mods/Screenshots/07-Best-Fit-Loop.jpg)](assets/Paradox-Mods/Screenshots/07-Best-Fit-Loop.jpg)

## What You Can Do with Noodle

- **Connect any two points.** Pick two points along a road, track or path and join them with a straight line, curve or loop. Pick an existing junction or start halfway along a section. On roads you can even choose which lanes to connect.
- **Ramps.** Let a lane peel off the highway, choose the angle and set how far it runs before curving away. Any climb or descent starts after the second node, keeping the junction flat and helping prevent texture tearing.
- **Build loops that fit.** Noodle automatically finds the best fit for a loop, taking the grade and surrounding roads into account. It even does the lane maths for you at both ends.
- **Split and merge highways.** Divide a two-way road into two parallel one-way roads, or bring the two back together. Drag the handles to turn the new section or shift it sideways.
- **Draw smooth curves freehand.** Sketch a sweeping bend or a series of S-curves. Noodle uses clothoids to ease the road into and out of each turn.
- **Lay train, subway and tram tracks.** All nine tools work on standalone tracks. Fill a gap with **Connect**, take a branch off the main line with **Ramp**, or split a double track into two one-way lines with **Divide**.
- **Build walking and cycling paths.** All nine tools work on standalone paths too. Add a branch halfway along a path or draw a return bend between two parallel paths.
- **Draw parallel networks.** Pick two nodes and drag to set the gap. The copy follows the bends and keeps the type and structure of each section, even where a quay becomes a bridge.
- **Draw at a fixed grade.** Set a 4% grade and the road climbs 4 metres for every 100 metres on the map. You don’t have to keep adjusting its elevation relative to the terrain.
- **Shape a flyover or an underpass.** Arch a road over a junction, dip it underneath or take it to a specific elevation and hold it there. Use parabolic curves to ease from one grade to the next, just as road designers do.
- **Move a road without losing the curve.** Drag a segment or a junction and the neighbouring curves adjust with it. A sideways move keeps the original heights.
- **Smooth out existing roads.** Pick a stretch that runs through junctions, tram stops or a change in lane count. Noodle keeps the median aligned as the road widens.
- **Undo an edit.** Move, Slope and Smooth share one history. Undo brings you back to the tool and the selection you were working on.
- **Find the bit that looks off.** Use the curvature comb to see where a bend suddenly tightens, or inspect the curvature and elevation profiles along the road. Snapping helps you line things up as you draw.

<p align="center">
  <a href="assets/Paradox-Mods/Screenshots/08-Move.jpg"><img src="assets/Paradox-Mods/Screenshots/08-Move.jpg" width="49%" alt="Move — reshape the adjoining curves with a single drag"></a>
  <a href="assets/Paradox-Mods/Screenshots/03-Connect.jpg"><img src="assets/Paradox-Mods/Screenshots/03-Connect.jpg" width="49%" alt="Connect — fit an S-curve between two highways"></a>
</p>

<p align="center">
  <a href="assets/Paradox-Mods/Screenshots/02-Freehand.jpg"><img src="assets/Paradox-Mods/Screenshots/02-Freehand.jpg" width="49%" alt="Draw Freehand — a highway through a series of bends"></a>
  <a href="assets/Paradox-Mods/Screenshots/01b-Charlotte-Overhead.jpg"><img src="assets/Paradox-Mods/Screenshots/01b-Charlotte-Overhead.jpg" width="49%" alt="Build Complex Interchanges — overhead view of the Charlotte-inspired turbine"></a>
</p>

## A Little Detour into Clothoids

I’d never heard of a clothoid before I started working on Noodle.

You can join a straight road to a perfectly circular bend, get the tangents to line up exactly and still end up with a road that looks a bit off.

Imagine driving along the centre of that road. To follow it exactly, you’d have to hold the steering wheel straight until you reached the bend, then turn it by a fixed amount _instantly_. The direction of the road is continuous. Its curvature jumps from zero to a fixed value.

One way road designers get around this is to put a **clothoid** between the straight and the circular arc. Its curvature changes linearly with distance along the curve. In other words, for every metre you travel, the bend tightens by the same amount. Go the other way and it gradually unwinds.

Say you’re going from a straight into a bend with a radius of 100 metres. Halfway along the clothoid, the curvature is half that of the bend, so the radius at that point is _200 metres_.

You can actually see this in Noodle. Turn on the **curvature comb** and look at the teeth. The tighter the bend, the longer the teeth. On a straight, they disappear. On a circular arc, they’re all the same length. On the clothoid joining the two, they grow steadily from zero to the length of the teeth on the arc.

[Two 90° bends with a 100 m minimum radius. The yellow curvature comb shows how clothoids ease the road into and out of the turn.](assets/Paradox-Mods/Screenshots/10-Clothoids.png)

## Trying the Beta

Open [Noodle on Paradox Mods](https://mods.paradoxplaza.com/mods/174557/Windows) and choose **Add to playsets**. Select the playset you use to launch the game.

[Noodle 0.9.7](docs/releases/0.9.7/notes.md) works with the base game. You don’t need to install Network Tools or Anarchy. If you use Anarchy, Noodle follows its global setting.

Click the bowl or press **Ctrl + Shift + N** to open the toolbar. You can change the shortcut in **Options → Noodle**. The [wiki](https://github.com/akshayverma1/Noodle/wiki) walks you through each tool. There’s also an [offline guide](docs/guide.md) in the source folder.

Start with the [practice map](docs/practice.md) for examples, or try Noodle in your own city. Save a copy of your city before trying a large edit.

I’d love to see the interchanges you build with Noodle. I’d be just as interested in seeing the ones you _couldn’t_ quite get right. If something still feels fiddly, [file a bug report or share an idea on GitHub Issues](https://github.com/akshayverma1/Noodle/issues). A screenshot and a few steps to reproduce the problem are especially helpful. For bugs, please include your game and Noodle versions and whether Anarchy was on. [How to contribute](CONTRIBUTING.md) includes a sample report and instructions for testing a change.

## How It Works

Cities: Skylines II stores a road as a series of cubic Bézier curves. Noodle first works out the shape of the whole road, then fits the pieces the game needs.

- **Fitting the bends.** [ThroughSolver](src/Noodle.Core/ThroughSolver.cs) solves for the direction at each point so neighbouring spans meet with the same direction and curvature. A clothoid changes curvature at a constant rate. The optional Bloss transition eases that rate at both ends.
- **Rounding a corner.** [Connect](src/Noodle.Core/ConnectSolver.cs) and [Loop](src/Noodle.Core/LoopSolver.cs) use the directions of both roads to find where they would meet. For a right angle with 220 m on one side and 60 m on the other, Curve leaves 160 m straight and uses the remaining 60 m on each side to round the corner.
- **Splitting a curve into road segments.** [NativeFit](src/Noodle.Core/NativeFit.cs) compares each proposed Bézier with the design at points along the route. It subdivides where needed. At those samples the fit must be within 3 cm in plan, 4 cm in height and 0.15° in heading. These checks happen before the game rebuilds the road and its junctions.
- **Connecting the lanes.** With **Create intersections** checked, [Draw](src/Noodle.Mod/DrawIntersections.cs) joins roads that meet at the same height, including on bridges. Clear the checkbox to keep crossings separate. You can still snap to an open end. Before you build a junction, [PreviewLinks](src/Noodle.Mod/PreviewLinks.cs) checks that traffic can go straight and turn between the roads.
- **Keeping the highway straight.** On a five-lane highway the median sits off centre. When a ramp adds or removes a lane, Noodle [uses the lane positions](src/Noodle.Mod/HighwayCatalog.cs) to line up the median and [shifts the whole section](src/Noodle.Mod/RoadPlan.Courses.cs) while keeping its direction at both ends. On a one-way road it lines up the edge opposite the ramp.
- **Moving several nodes.** [Elastic Move](src/Noodle.Core/ElasticMove.cs) measures distance along the road. On a hairpin, the opposite side can be close to the pointer but a long way along the road. Each selected node gets the full drag. A neighbour follows the strongest pull it receives, so the pulls from two nearby nodes never add up. [Move history](src/Noodle.Mod/MoveHistory.cs) stores the previous and applied curves for each edit. A stiffness adjustment starts from the original drag and has its own undo step.
- **Joining a sloping road.** A [loop](src/Noodle.Core/LoopCrossing.cs) uses the lower approach to set the crossing height, then adds the chosen clearance for the upper deck. At either end, the road eases into the grade of the adjoining road. A −5% exit can meet a level road at 0%.
- **Checking the grade.** The [profile](src/Noodle.Core/ConnectPath.cs) includes the exact points where a loop changes grade. Hover over **Min** or **Max** to find them on the map. [GradeExtrema](src/Noodle.Core/GradeExtrema.cs) checks both ends of a cubic and solves for the points in between where the grade can peak. Grade limits are off by default. Turn them on in Settings to start with 6% for roads and 1.5% for rail.
- **Checking track connections.** [TrackGeometry](src/Noodle.Mod/TrackGeometry.cs) reads the game’s track lanes and follows the links through each new join. A single two-way track carries both directions on the same rails. A double track has a separate path in each direction.
- **Building the result.** [Noodle.Mod](src/Noodle.Mod) sends the preview through the game’s network tools. The game creates the final lanes and decides which turns vehicles can use. Selecting a lane places the end of a loop there. It doesn’t restrict traffic to that lane.

## Build from Source

The Windows build uses the Cities: Skylines II modding toolchain, .NET SDK 8 and the .NET Framework 4.8 targeting pack. Run these commands from the repository root in PowerShell.

```powershell
dotnet build src/Noodle.Mod -c Release
.\tools\Package-Local.ps1
```

The ZIP in `artifacts` contains the mod, its geometry library, the Windows native library and the interface assets. See [installation and verification](docs/testing.md) for the local Mods folder, the offline tests and the in-game checks. To run just the geometry tests, use `dotnet run --project tests/Noodle.Tests -c Release`.

## A Note on AI

I used AI to code Noodle. I’ve built it with care, paying attention to how a curve feels when you drag it and testing whether cars can actually take the ramps you build.

## Thanks

A big thank you to **Luca Rager (LucaDevDesign)** for making [Network Tools](https://github.com/lucarager/CS2-NetworkTools) open source. Noodle’s **Slope** tool adapts Luca’s work on showing nodes, finding a route between them and adjusting the adjoining roads. Thanks also to **macsergey** for [Network Multitool](https://steamcommunity.com/sharedfiles/filedetails/?id=2560782729) for the original _Cities: Skylines_.

Some icons come from [Heroicons](src/Noodle.Mod/Icons/heroicons-LICENSE.txt). The [bowl and wordmark](assets/Logo/Colour), [toolbar icons](assets/Toolbar) and [cover art](assets/Paradox-Mods) are included here.

## License

Noodle is available under the [MIT License](LICENSE). See the [Network Tools notice](src/Noodle.Mod/NOTICE.txt) and [Heroicons license](src/Noodle.Mod/Icons/heroicons-LICENSE.txt) for the third-party credits.

---

[![Buy me a bowl of noodles](assets/buy-me-a-bowl.svg)](https://buymeacoffee.com/akshayverma)
