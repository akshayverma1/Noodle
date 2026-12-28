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
- **Draw smooth curves freehand.** Sketch a sweeping bend or a series of S-curves. Noodle uses clothoids to ease the road into and out of each turn.
- **Lay train, subway and tram tracks.** All nine tools work on standalone tracks. Fill a gap with **Connect**, take a branch off the main line with **Ramp**, or split a double track into two one-way lines with **Divide**.
- **Build pedestrian and cycling paths.** All nine tools work on paths too. Build sweeping connections in your parks and greenways.
- **Draw parallel networks.** Pick two nodes and drag to set the gap. The copy follows the bends and keeps the type and structure of each section.
- **Draw at a fixed grade.** Set a 4% grade and the road climbs 4 metres for every 100 metres on the map. You don’t have to keep adjusting its elevation relative to the terrain.
- **Shape a flyover or an underpass.** Arch a road over a junction, dip it underneath or create flat sections. Use parabolic curves to adjust how gradually the slope starts and ends.
- **Move a road without losing the curve.** Drag a segment or a junction and the neighbouring curves adjust with it. A sideways move keeps the original heights.
- **Smooth out existing roads.** Pick a stretch that runs through junctions, transit stops or a change in lane count, and smooth out the entire stretch. Extra lanes remain perfectly aligned too.
- **Find the bit that looks off.** Use the curvature comb to see where a bend suddenly tightens, or inspect the grade and elevation profiles along the road. Snapping helps you line things up as you draw.

## A Little Detour into Clothoids

You can join a straight road to a perfectly circular bend, get the tangents to line up exactly and still end up with a road that looks a bit off.

Imagine driving along a straight road that leads directly into a circular bend. Even if the tangents line up perfectly, you’d have to turn the steering wheel by a fixed amount _instantly_ to follow the centreline exactly.

Road designers often use a **clothoid** to ease you into the bend. Its curvature changes by the same amount for every metre you travel.

You can actually see this in Noodle. Turn on the **curvature comb**. On a straight, the teeth disappear. On a circular arc, they’re all the same length. On the [clothoid joining the two](https://github.com/akshayverma1/Noodle/blob/main/assets/Paradox-Mods/Screenshots/10-Clothoids.png), they grow steadily longer.

## Trying the Beta

Noodle works with the base game. You don’t need to install Network Tools or Anarchy. I used Anarchy in the turbine and ramp screenshots so the shoulders could touch with a gap of 0 m.

Click the bowl icon in the top left corner or press **Ctrl + Shift + N** to open the toolbar. The [tool guide](https://github.com/akshayverma1/Noodle/wiki) walks you through each tool. There’s also help built right into the mod.

Save a copy of your city before trying a large edit.

I’d love to see the interchanges you build and the ones you _couldn’t_ quite get right. If something still feels fiddly, [share an idea or report a bug](https://github.com/akshayverma1/Noodle/issues). A screenshot and a few steps to reproduce the problem help me see what went wrong. For bugs, please include your game and Noodle versions and whether Anarchy was on. [How to contribute](https://github.com/akshayverma1/Noodle/blob/main/CONTRIBUTING.md) includes a sample report and instructions for testing a change.

## A Note on AI

I used AI to code Noodle. I’ve built it with care, with a lot of intentional design, attention to detail, and many hours of testing.

## Thanks

A big thank you to **Luca Rager (LucaDevDesign)** for making [Network Tools](https://github.com/lucarager/CS2-NetworkTools) open source, of which Noodle is a spiritual successor. Thanks also to **macsergey** for making [Network Multitool](https://steamcommunity.com/sharedfiles/filedetails/?id=2560782729) for the original _Cities: Skylines_.

## Support

If you enjoy using Noodle, you can [buy me a bowl of noodles](https://buymeacoffee.com/akshayverma) 🍜

---

# Metadata

## Mod ID

174557

## Mod Version

0.9.8

## Game

Cities: Skylines II

## Platform

Windows

## Game Version

1.7.*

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

New features and major refinements to all of the tools.

- Connect, Draw and Smooth use fewer nodes where longer sections can follow the curve and slope.
- Shift-click in Draw for a straight section. Release Shift to draw a bend, then go straight again in the same drawing.
- Slope can add, move or remove nodes. You can create a crest, dip or level run even between two adjacent nodes.
- Set Ease in and Ease out separately. Snap the crest, dip or level run to existing nodes. Reset keeps your selected mode and endpoints.
- Parallel keeps nodes aligned for bridge supports by default. Choose Change to use fewer nodes. Copies follow lane changes, and the blue preview stays flat on slopes.
- Smooth lets you choose which lanes line up when the road changes width. Use Keep to retain the existing node count.
- Ramp and Connect leave room for the slope while keeping the junction level. Slope adjusts nearby branches at tight forks to help prevent texture tearing.
- Move lets you add, remove and slide nodes. Connect now shares Undo and Redo with Move, Smooth and Slope.
- Click A or B to replace one endpoint. Search for roads, tracks and paths and star your favourites.
- Draw can reuse existing crossing nodes and leaves more placement decisions to the game and Anarchy. You can still choose port roads manually.
- Connect can balance lanes at exits and merges. Divide and Merge support more road layouts. Connect and Ramp support more track layouts.
- Connect and Merge can automatically create missing lane arrangements with Road Builder. This is optional and off by default.

Cancelling a preview can leave a new road in Road Builder. Keep Road Builder enabled for saves that use those roads.
