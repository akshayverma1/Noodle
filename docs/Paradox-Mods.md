# Noodle | Road & Rail Tools (Beta)

Draw smooth roads freehand, build flowing interchanges and reshape roads and tracks in Cities: Skylines II.

I started modding _Cities: Skylines II_ to try out some ideas I had for a better urban design tool. One of the things I’ve always wanted to do in the game is build really smooth, flowing interchanges. And while it’s certainly possible, the process is incredibly fiddly.

Take something as simple as an off-ramp.

_I’d like this lane to peel off the highway, run parallel to it for a bit and then start climbing at, say, 4% so it can cross over the other carriageway._

Bézier curves are easy enough to manipulate individually. But I’d spend ages trying to get a whole bunch of them to look like one continuous sweep. I’d get one bit just right, move a node a little further down the road and have to go back and fix the first bit again.

I built **Noodle** because I wanted to be able to draw that ramp as easily as I could describe it.

## What you can do with Noodle

- **Connect any two points.** Pick two points anywhere along existing roads and connect them with a straight line, curve or loop. You don’t need to start or end at an existing node. You can even choose which lanes to connect at either end.
- **Build gentle on- and off-ramps.** Let a ramp peel away gently and run alongside the highway for a bit, or do the same in reverse for an on-ramp. If the ramp slopes up or down, the slope only starts after the second node. This keeps the junction flat and helps prevent texture tearing.
- **Build loops that fit.** Noodle fits a loop between the lanes you pick and checks the grade and clearance against surrounding roads. With **Balance** on, it even does the lane maths for you at both ends.
- **Split and merge highways.** Divide a two-way road into two parallel one-way roads, or bring the two back together.
- **Draw smooth curves freehand.** Sketch a sweeping bend or a series of S-curves. Noodle uses clothoids to ease the road into and out of each turn.
- **Lay train, subway and tram tracks.** All nine tools work on standalone tracks. Fill a gap with **Connect**, take a branch off the main line with **Ramp**, or split a double track into two one-way lines with **Divide**.
- **Draw a parallel road.** Choose **Parallel**, pick two nodes on an existing road or track and drag to set the gap. Pull the handle across the original to switch sides. Reverse the copy to make the other carriageway.
- **Draw at a fixed grade.** Set a 4% grade and the road climbs 4 metres for every 100 metres on the map once it eases into the slope. You don’t have to keep adjusting its elevation relative to the terrain.
- **Shape a flyover or an underpass.** Arch a road over a junction, dip it underneath or take it to a specific elevation and hold it there. Use parabolic curves to ease from one grade to the next, just as road designers do.
- **Move a road without losing the curve.** Drag a segment and the neighbouring curves adjust with it. Shift-click several nodes to move them together. No fiddling with node handles.
- **Smooth out existing roads.** Fix awkward bends along a stretch of road you’ve already built without having to redraw it.
- **Find the bit that looks off.** Use the curvature comb to see where a bend suddenly tightens, or inspect the curvature and elevation profiles along the road. Snapping helps you line things up as you draw.

## A little detour into clothoids

I’d never heard of a clothoid before I started working on Noodle.

Imagine driving along a straight road that leads directly into a circular bend. Even if the tangents line up perfectly, you’d have to turn the steering wheel by a fixed amount _instantly_ to follow the centreline exactly.

Road designers often use a **clothoid** to ease you into the bend. Its curvature changes by the same amount for every metre you travel.

You can actually see this in Noodle. Turn on the **curvature comb**. On a straight, the teeth disappear. On a circular arc, they’re all the same length. On the clothoid joining the two, they grow steadily longer.

## Trying the beta

I’d love to see the interchanges you build with Noodle. I’d be just as interested in seeing the ones you _couldn’t_ quite get right. If something still feels fiddly, [report a bug or share an idea on GitHub Issues](https://github.com/akshayverma1/Noodle/issues). A screenshot and a few steps to reproduce the problem help me see what went wrong. You can also find the [tool guide on the wiki](https://github.com/akshayverma1/Noodle/wiki).

## Thanks

A big thank you to **Luca Rager (LucaDevDesign)** for [Network Tools](https://github.com/lucarager/CS2-NetworkTools), which was the starting point for Noodle. Much of the groundwork that made this mod possible was already laid by Luca, and I'm incredibly grateful to him for making his work open source. And thanks to **macsergey** for [Network Multitool](https://steamcommunity.com/sharedfiles/filedetails/?id=2560782729) for the original _Cities: Skylines_.

## A note on AI

I used AI to code Noodle. I’ve built it with care, paying attention to how a curve feels when you drag it and testing whether cars can actually take the ramps you build.
