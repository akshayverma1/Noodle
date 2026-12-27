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

## A Little Detour into Clothoids

I’d never heard of a clothoid before I started working on Noodle.

Imagine driving along a straight road that leads directly into a circular bend. Even if the tangents line up perfectly, you’d have to turn the steering wheel by a fixed amount _instantly_ to follow the centreline exactly.

Road designers often use a **clothoid** to ease you into the bend. Its curvature changes by the same amount for every metre you travel.

You can actually see this in Noodle. Turn on the **curvature comb**. On a straight, the teeth disappear. On a circular arc, they’re all the same length. On the [clothoid joining the two](https://github.com/akshayverma1/Noodle/blob/main/assets/Paradox-Mods/Screenshots/10-Clothoids.png), they grow steadily longer.

## Trying the Beta

Noodle works with the base game. You don’t need to install Network Tools or Anarchy. I used Anarchy in the turbine and ramp screenshots so the shoulders could touch with a gap of 0 m.

Save a copy of your city before a large edit. Click the bowl or press **Ctrl + Shift + N** to open the toolbar. The [tool guide](https://github.com/akshayverma1/Noodle/wiki) walks you through each tool.

I’d love to see the interchanges you build and the ones you _couldn’t_ quite get right. If something still feels fiddly, [share an idea or report a bug](https://github.com/akshayverma1/Noodle/issues). A screenshot and a few steps to reproduce the problem help me see what went wrong.

## A Note on AI

I used AI to code Noodle. I’ve built it with care, paying attention to how a curve feels when you drag it and testing whether cars can actually take the ramps you build.

## Thanks

A big thank you to **Luca Rager (LucaDevDesign)** for making [Network Tools](https://github.com/lucarager/CS2-NetworkTools) open source. Noodle’s **Slope** tool adapts Luca’s work on showing nodes, finding a route between them and adjusting the adjoining roads. Thanks also to **macsergey** for [Network Multitool](https://steamcommunity.com/sharedfiles/filedetails/?id=2560782729) for the original _Cities: Skylines_.

## Support

If you enjoy using Noodle, you can [buy me a bowl of noodles](https://buymeacoffee.com/akshayverma) 🍜
