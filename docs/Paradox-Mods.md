# Noodle | Road & Rail Tools (Beta)

##### Build Sweeping Curves and Complex Interchanges with Ease.

Noodle is based on Luca Rager’s Network Tools, but with a different approach to drawing roads and tracks in Cities: Skylines II.

I started modding Cities: Skylines II to try out some ideas I had for a better urban design tool. One of the things I’d always wanted to do in the game is build smooth, flowing interchanges.

Take something as simple as an off-ramp.

“I’d like this lane to peel off the highway, run parallel to it for a bit and then start climbing at, say, 4% so it can cross over the other carriageway.”

I’d spend ages trying to get a string of Bézier curves to look like one continuous sweep. I’d get one bit just right, move a node further down the road and have to go back and fix the first bit again.

I built Noodle because I wanted to be able to draw that ramp as easily as I could describe it.

## What You Can Do with Noodle

- **Connect any two points.** Pick two points along a road, track or path and join them with a straight line, curve or loop. Pick an existing junction or start halfway along a section. On roads you can even choose which lanes to connect.
- **Ramps.** Let a lane peel off the highway, choose the angle and set how far it runs before curving away. The ramp stays level through the taper to help prevent texture tearing at the junction.
- **Build loops that fit.** Noodle automatically finds the best fit for a loop, taking the grade and surrounding roads into account. It even does the lane maths for you at both ends.
- **Split and merge highways.** Divide a two-way road into two parallel one-way roads, or bring the two back together. Drag the handles to turn the new section or shift it sideways.
- **Draw smooth curves freehand.** Sketch a sweeping bend or a series of S-curves. Noodle uses clothoids to ease the road into and out of each turn. Right-click to pause and click either end to continue.
- **Lay train, subway and tram tracks.** All nine tools work on standalone tracks. Fill a gap with **Connect**, take a branch off the main line with **Ramp**, or split a double track into two one-way lines with **Divide**.
- **Build pedestrian and cycling paths.** All nine tools work on paths too. Build sweeping connections in your parks and greenways.
- **Draw parallel networks.** Pick two nodes and drag to set the gap. The copy follows the bends and keeps the type and structure of each section.
- **Draw at a fixed grade.** Set a 4% grade and the road climbs 4 metres for every 100 metres on the map. You don’t have to keep adjusting its elevation relative to the terrain.
- **Shape a flyover or an underpass.** Arch a road over a junction, dip it underneath or create flat sections. Use parabolic curves to adjust how gradually the slope starts and ends.
- **Move a road without losing the curve.** Drag a segment or a junction and the neighbouring curves adjust with it. A sideways move keeps the original heights. Slide a junction along a road or use the eyedropper to match the height of another node.
- **Smooth out existing roads.** Pick a stretch that runs through junctions, transit stops or a change in lane count, and smooth out the entire stretch. Line up both branches of a fork and choose whether to smooth the slope too.
- **Find the bit that looks off.** Use the curvature comb to see where a bend suddenly tightens, or inspect the grade and elevation profiles along the road. Snapping helps you line things up as you draw.

## A Little Detour into Clothoids

You can join a straight road to a perfectly circular bend, get the tangents to line up exactly and still end up with a road that looks a bit off.

Imagine driving along a straight road that leads directly into a circular bend. Even if the tangents line up perfectly, you’d have to turn the steering wheel by a fixed amount _instantly_ to follow the centreline exactly.

Road designers often use a **clothoid** to ease you into the bend. Its curvature changes by the same amount for every metre you travel.

You can actually see this in Noodle. Turn on the **curvature comb**. On a straight, the teeth disappear. On a circular arc, they’re all the same length. On the [clothoid joining the two](https://github.com/akshayverma1/Noodle/blob/main/assets/Paradox-Mods/Screenshots/10-Clothoids.png), they grow steadily longer.

## Trying the Beta

Noodle works with the base game. You don’t need to install Network Tools or Anarchy. I used Anarchy in the turbine and ramp screenshots so the shoulders could touch with a gap of 0 m.

Click the bowl icon in the top left corner or press **Ctrl + Shift + N** to open the toolbar. The [tool guide](https://github.com/akshayverma1/Noodle/wiki) walks you through each tool. There’s also help built right into the mod.

Save a copy of your city before trying a large edit. Uninstalling Noodle won’t break your saved games.

I’d love to see the interchanges you build and the ones you _couldn’t_ quite get right. If something still feels fiddly, [share an idea or report a bug](https://github.com/akshayverma1/Noodle/issues). A screenshot and a few steps to reproduce the problem help me see what went wrong. For bugs, please include your game and Noodle versions and whether Anarchy was on. [How to contribute](https://github.com/akshayverma1/Noodle/blob/main/CONTRIBUTING.md) includes a sample report and instructions for testing a change.

## A Note on AI

I used AI to code Noodle. I’ve built it with care, with a lot of intentional design, attention to detail, and many hours of testing.

## Thanks

A big thank you to **Luca Rager (LucaDevDesign)** for making [Network Tools](https://github.com/lucarager/CS2-NetworkTools) open source and providing the foundation for Noodle. Thanks also to **macsergey** for making [Network Multitool](https://steamcommunity.com/sharedfiles/filedetails/?id=2560782729) for the original _Cities: Skylines_.

## Support

If you enjoy using Noodle, you can [buy me a bowl of noodles](https://buymeacoffee.com/akshayverma) 🍜

---

# Metadata

## Mod ID

174557

## Mod Version

0.9.9

## Game

Cities: Skylines II

## Platform

Windows

## Game Version

1.7.\*

## Required Dependencies

None

## Short Description

Build Sweeping Curves and Complex Interchanges with Ease

## Tags

Code Mod, UIRoads, UIRoadsHighways, UIRoadsIntersections

## Forum Link

https://forum.paradoxplaza.com/forum/threads/mod-noodle-road-rail-tools-beta-discussion-feedback.1957463/

## External Links

https://github.com/akshayverma1/Noodle
https://buymeacoffee.com/akshayverma

## Thumbnail

[Square.png](../assets/Paradox-Mods/Square.png)

## Screenshots

[Gallery and captions](gallery.md) in upload order

1. 07-Best-Fit-Loop.jpg
2. 08-Move.jpg
3. 03-Connect.jpg
4. 02-Freehand.jpg
5. 04-Parallel.jpg
6. 05-Split-and-Merge.jpg
7. 06-Ramps.jpg
8. 09-Smooth.jpg
9. 01b-Charlotte-Overhead.jpg

## Changelog

- Slide entire junctions in Move. Use the eyedropper to match a node’s height to another node, road, track, path or object.
- Smooth both sides of a fork together with Adjust branches. Turn off Smooth slope to keep the existing heights.
- Right-click in Draw to pause. Click either end to continue, or right-click again to remove the last point.
- Draw uses fewer nodes on uneven ground when following terrain without snaps or height offsets.
- Press Enter to build or apply. Undo and Redo now show what changed.
- Set shortcuts for all nine tools. Turn on Give Noodle shortcuts priority in Settings to use shared keys while Noodle is open. It’s off by default.
- Fixed gaps in blue previews and improved Undo after adding nodes or moving several nodes together.
- Road edits now retain custom street names when the original road can be identified.
