using System;
using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Noodle.Core;
using Unity.Mathematics;
using UnityEngine;
using Buffer = Game.Rendering.OverlayRenderSystem.Buffer;

namespace Noodle.Mod
{
    internal static class PreviewOverlay
    {
        private static readonly Color Start = new Color(.12f, .78f, 1f);
        private static readonly Color Finish = new Color(1f, .66f, .18f);
        private static readonly Color Route = new Color(.22f, 1f, .63f);
        private static readonly Color Hover = new Color(1f, 1f, 1f, .92f);
        private static readonly Color Ink = new Color(.04f, .12f, .18f, 1);
        private static readonly Color Teeth = new Color(1f, .41f, .77f);
        private static readonly Color Tips = new Color(1f, .76f, .9f);
        private static readonly Color Upper = new Color(1f, .8f, .49f);

        // A small display offset keeps the centreline above the pavement.
        private static float3 World(LanePose p) => new float3((float)p.X, (float)p.Z + .4f, -(float)p.Y);
        private static float3 Travel(LanePose p) => new float3((float)p.Tx, 0, -(float)p.Ty);
        private static float3 Right(float3 v) => new float3(v.z, 0, -v.x);

        private static void Line(Buffer buffer, Color color, float3 a, float3 b, float width) =>
            buffer.DrawLine(color, new Line3.Segment(a, b), width);

        // The game's world overlay has no SVG renderer. Trace the 24px
        // Heroicons arrow-right and arrows-right-left outlines in road space
        // (Icons/heroicons-LICENSE.txt). Centre each row of the latter on
        // its own carriageway, including in left-hand traffic.
        private static void Arrow(Buffer buffer, LanePose pose, Color color, bool reverse = false,
            float offset = 0, float scale = 1, bool pair = false)
        {
            if (scale <= 0) return;
            float unit = (pair ? .5f : .36f) * scale;
            float3 dir = Travel(pose) * (reverse ? -unit : unit);
            float3 tip = World(pose) + Right(Travel(pose)) * offset + dir * 9;
            float head = pair ? 4.5f : 7.5f;
            float3 side = Right(dir) * head;
            float stroke = 1.5f * unit;
            void Stroke(float3 start) => buffer.DrawLine(color, color, 0, 0,
                new Line3.Segment(start, tip), stroke, new float2(1));
            Stroke(tip - dir * (pair ? 13.5f : 18f));
            Stroke(tip - dir * head - side);
            Stroke(tip - dir * head + side);
            // Three independent strips share a single round join.
            buffer.DrawCircle(color, tip, stroke);
        }

        private static void Directions(Buffer buffer, ConnectPath path, double station, Color color, PreviewArrows arrows)
        {
            if (arrows.Scale == 0) return;
            if (!arrows.Both)
            {
                Arrow(buffer, path.At(station), color, arrows.Reverse);
                return;
            }
            double stagger = Math.Min(arrows.Stagger, .55 * Math.Min(station, path.Length - station));
            float size = arrows.Stagger > 0 ? Math.Min(arrows.Scale, (float)stagger / 3) : arrows.Scale;
            Arrow(buffer, path.At(station + stagger), color, false, arrows.Outward, size, true);
            Arrow(buffer, path.At(station - stagger), color, true, arrows.Return, size, true);
        }

        internal static void NodeTargets(Buffer buffer, EntityManager em, Entity edge, HighwayLanes hover = null, Entity node = default)
        {
            if (!em.HasComponent<Edge>(edge)) return;
            var ends = em.GetComponentData<Edge>(edge);
            void Target(Entity node)
            {
                if (!em.HasComponent<Node>(node)) return;
                var point = em.GetComponentData<Node>(node).m_Position + new float3(0, .45f, 0);
                buffer.DrawCircle(new Color(.84f, .86f, .88f, .72f), new Color(.57f, .60f, .64f, .32f),
                    .45f, 0, new float2(0, 1), point, 6f);
            }
            Target(ends.m_Start);
            Target(ends.m_End);
            if (node != Entity.Null && em.HasBuffer<ConnectedEdge>(node))
                foreach (var link in em.GetBuffer<ConnectedEdge>(node, true))
                {
                    if (link.m_Edge == edge || !em.HasComponent<Edge>(link.m_Edge)) continue;
                    var other = em.GetComponentData<Edge>(link.m_Edge);
                    Target(other.m_Start == node ? other.m_End : other.m_Start);
                }
            if (hover?.Transition != null) Target(hover.Transition.Far);
        }

        private static void Lane(Buffer buffer, HighwayLanes road, int number, Color color, JoinPoint join = null)
        {
            var pose = road.Pose(number);
            // A switch or shared path has no single selected lane. Point
            // its arrow along the branch, including the player's flip.
            if (join?.TrackSwitch == true || join?.CanFlip == true && (road.Path || road.AtJunction)) pose = join.Pose;
            var lift = new float3(0, .4f, 0);
            void Highlight(Bezier4x3 c) =>
                buffer.DrawCurve(color, new Bezier4x3(c.a + lift, c.b + lift, c.c + lift, c.d + lift), 1.1f);
            if (join?.Contact is float3 at)
                pose = new LanePose(at.x, -at.z, at.y, pose.Tx, pose.Ty);
            if (road.Rail && join?.After != null)
            {
                // The original centreline spans both halves of a cut. Mark
                // just the arm that will actually narrow or widen.
                Highlight(join.ChangedTrack);
            }
            else if (join != null && join.Guides.Count > 0)
            {
                foreach (var guide in join.Guides) Highlight(guide);
            }
            else if (join?.Contact is float3 contact)
            {
                // Cover only the new mouth while waiting for its lanes.
                var dir = Travel(pose) * (join.Outgoing ? -1 : 1);
                Line(buffer, color, contact + lift, contact + lift + dir * 9, 1.1f);
            }
            else if (color != Hover)
            {
                var lane = road.Curve(number);
                Highlight(lane);
                if (road.Transition != null)
                {
                    var trimmed = road.Transition.Exit ? lane.d : lane.a;
                    Line(buffer, color, trimmed + lift, World(pose), 1.1f);
                }
            }
            if (road.Transition != null)
            {
                // Keep the node ring fixed even when the cursor switches
                // lanes. The arrow always represents the actual lane.
                var centre = road.Transition.Position + lift;
                var tint = color == Hover ? Route : color;
                var fill = tint;
                fill.a = .23f;
                buffer.DrawCircle(tint, fill, .85f, 0, new float2(0, 1), centre,
                    math.clamp(road.Transition.Wide.Width, 11, 19));
                if (color != Hover && math.distancesq(centre, World(pose)) > .01f)
                    Line(buffer, tint, centre, World(pose), .65f);
                buffer.DrawCircle(tint, color, .65f, 0, new float2(0, 1), World(pose), 8f);
            }
            buffer.DrawCircle(color, World(pose), 6f);
            Arrow(buffer, pose, color == Hover ? Ink : Color.white, scale: .76f);
        }

        // The game fits one plane to a 3D overlay curve. A vertical bend can
        // roll that plane almost upright on an otherwise straight road.
        // Follow the grade in short planar pieces, keeping the exact XZ curve.
        private static void SelectionStrip(Buffer buffer, Bezier4x3 curve, float width, Color outline, Color fill,
            bool first, bool last)
        {
            var chord = curve.d - curve.a;
            float spanSq = math.lengthsq(chord.xz);
            var grade = chord.xz * (chord.y / math.max(spanSq, .0001f));
            float b = curve.a.y + math.dot(curve.b.xz - curve.a.xz, grade);
            float c = curve.a.y + math.dot(curve.c.xz - curve.a.xz, grade);
            if (spanSq > 1 && math.max(math.abs(curve.b.y - b), math.abs(curve.c.y - c)) > NativeFit.HeightTolerance)
            {
                MathUtils.Divide(curve, out var left, out var right, .5f);
                SelectionStrip(buffer, left, width, outline, fill, first, false);
                SelectionStrip(buffer, right, width, outline, fill, false, last);
                return;
            }
            curve.b.y = b;
            curve.c.y = c;
            const float stroke = .65f;
            if (first && last)
            {
                buffer.DrawCurve(outline, fill, stroke, 0, curve, width);
                return;
            }

            // The built-in outline caps every piece. Only draw crossbars
            // at the ends of the whole selection.
            float side = (width - stroke) * .5f;
            var near = RoadPlan.OffsetAxis(curve, -side);
            var far = RoadPlan.OffsetAxis(curve, side);
            buffer.DrawCurve(fill, curve, width);
            buffer.DrawCurve(outline, near, stroke);
            buffer.DrawCurve(outline, far, stroke);
            if (first) Line(buffer, outline, near.a, far.a, stroke);
            if (last) Line(buffer, outline, near.d, far.d, stroke);
        }

        internal static void DrawSelection(Buffer buffer, NetworkDesign display, RoadPlan plan, HighwayPick hover,
            bool ghost, float comb, float cursor)
        {
            var lift = new float3(0, .5f, 0);
            void Ring(float3 position, Color tint, float width)
            {
                var fill = tint;
                fill.a = .45f;
                buffer.DrawCircle(tint, fill, .8f, 0, new float2(0, 1), position + lift,
                    math.clamp(width * .55f, 5, 17));
            }
            if (display.Pick == null)
            {
                if (hover != null) Ring(hover.Position, Color.white, hover.First.Width);
                return;
            }
            var chain = display.Chain;
            var start = display.Pick.Position;
            var end = display.EndPick?.Position ?? start;
            if (chain != null && display.EndPick != null)
            {
                var outline = ghost ? new Color(.35f, .87f, 1, .92f) : Start;
                var fill = outline;
                fill.a = ghost ? .13f : .22f;
                // Smooth highlights the original selection under the new guide.
                var proposal = display.Mode == WorkMode.Slope && plan?.Design == display ? plan : null;
                int count = proposal?.RunCuts?.Count ?? chain.Count;
                Bezier4x3 previous = default;
                float previousWidth = 0;
                for (int i = 0; i < count; i++)
                {
                    int source = proposal?.RunCuts?.Source(i) ?? i;
                    var c = proposal != null ? proposal.Courses[i].m_Curve : chain.Sections[i].Axis;
                    if (chain.Reverse[source]) c = MathUtils.Invert(c);
                    float width = chain.Sections[source].Width;
                    var lifted = new Bezier4x3(c.a + lift, c.b + lift, c.c + lift, c.d + lift);
                    // A junction can trim the neighbouring road axes back
                    // from their shared node. Span that space in the overlay
                    // only, following the two travel tangents through the join.
                    if (i > 0 && math.distancesq(previous.d.xz, lifted.a.xz) > .0001f)
                    {
                        var chord = lifted.a - previous.d;
                        float handle = math.length(chord) / 3;
                        var direction = math.normalize(chord);
                        var incoming = math.normalizesafe(previous.d - previous.c, direction);
                        var outgoing = math.normalizesafe(lifted.b - lifted.a, direction);
                        var join = new Bezier4x3(previous.d, previous.d + incoming * handle,
                            lifted.a - outgoing * handle, lifted.a);
                        // A lateral step between lane groups at the same station
                        // is already covered by the two adjoining strips.
                        if (math.dot(chord.xz, incoming.xz + outgoing.xz) > .02f)
                            SelectionStrip(buffer, join, math.min(previousWidth, width), outline, fill, false, false);
                    }
                    SelectionStrip(buffer, lifted, width, outline, fill, i == 0, i == count - 1);
                    previous = lifted;
                    previousWidth = width;
                    if (i == 0) start = c.a;
                    else Ring(c.a, outline, width * .7f);
                    end = c.d;
                }
                if (chain.Branches != null && plan?.Design == display)
                {
                    int branchStart = plan.RunCuts?.Count ?? chain.Count;
                    var branchTint = outline;
                    branchTint.a = .55f;
                    for (int i = 0; i < chain.Branches.Count; ++i)
                    {
                        bool smooth = display.Mode == WorkMode.Smooth;
                        if (smooth ? !chain.AdjustsBranch(chain.Branches[i].Id) : !chain.IsDirectBranch(chain.Branches[i])) continue;
                        var c = plan.Courses[branchStart + i].m_Curve;
                        buffer.DrawCurve(smooth ? Route : branchTint,
                            new Bezier4x3(c.a + lift, c.b + lift, c.c + lift, c.d + lift), 1.2f);
                    }
                }
                // Smooth changes an existing alignment. Keep the translucent
                // selection and trace the proposed centre without painting
                // another road surface or a uniform set of lanes over it.
                if (display.Mode == WorkMode.Smooth && display.SmoothGuide != null)
                    foreach (var c in display.SmoothGuide)
                        buffer.DrawCurve(Route, new Bezier4x3(c.a + lift, c.b + lift, c.c + lift, c.d + lift), 1.1f);
                if (display.Mode == WorkMode.Slope || display.Mode == WorkMode.Smooth)
                    Trace(buffer, display.Path, Route, Scale(comb, display.Path), cursor, default);
            }
            if (hover != null && hover.Node != display.Pick.Node && hover.Node != display.EndPick?.Node)
                Ring(hover.Position, Color.white, hover.First.Width);
            Ring(start, ghost && hover == display.Pick ? Color.white : Start, display.Pick.First.Width);
            if (display.EndPick != null) Ring(end, ghost && hover == display.EndPick ? Color.white : Finish, display.EndPick.First.Width);
        }

        private static void Shift(Buffer buffer, LanePose original, LanePose moved, Color color)
        {
            float3 first = World(original), last = World(moved);
            int n = math.clamp((int)math.ceil(math.distance(first, last) / 4), 1, 60);
            for (int i = 0; i < n; ++i)
                Line(buffer, color, math.lerp(first, last, i / (float)n), math.lerp(first, last, (i + .66f) / n), 1.6f);
            buffer.DrawCircle(color, last, 8f);
            Arrow(buffer, moved, Color.white);
        }

        internal static void Draw(Buffer buffer, ConnectSession session, HighwayLanes hover, float comb, float cursor,
            ConnectPath path, ConnectPath guide, HighwayCatalog.Entry type, HighwayCatalog.Entry guideType,
            float nativeBlend, RoadPlan plan, Repick replacing = Repick.None)
        {
            Pavement(buffer, path, type, Route, nativeBlend);
            Pavement(buffer, guide, guideType, Hover, nativeBlend);
            if (hover != null) Lane(buffer, hover, hover.NearestLane, Hover);
            if (session.A != null && replacing != (session.PickingSource ? Repick.B : Repick.A))
                Lane(buffer, session.A, session.LaneA, session.PickingSource ? Finish : Start, plan?.Start);
            if (session.B != null && replacing != Repick.B) Lane(buffer, session.B, session.LaneB, Finish, plan?.End);
            if (path != null && session.ShiftA > 0)
                Shift(buffer, session.A.Pose(session.LaneA), path.At(0), Start);
            if (path != null && session.ShiftB > 0)
                Shift(buffer, session.B.Pose(session.LaneB), path.At(path.Length), Finish);
            if (guide != null) Directions(buffer, guide, guide.Length * .5, Hover, new PreviewArrows(guideType));
            Trace(buffer, path, Route, Scale(comb, path), cursor, new PreviewArrows(type));
            var road = path ?? guide;
            var crossing = road?.Crossing;
            if (crossing != null)
            {
                double station = crossing.Over ? crossing.Second : crossing.First;
                var crossingType = path != null ? type : guideType;
                float half = crossingType?.Width * .5f ?? 4f;
                var before = road.At(station - crossing.DeckHalf);
                var after = road.At(station + crossing.DeckHalf);
                foreach (int direction in new[] { 1, -1 })
                    Line(buffer, Upper, World(before) + Right(Travel(before)) * (direction * half),
                        World(after) + Right(Travel(after)) * (direction * half), .58f);
                Directions(buffer, road, station, Upper, new PreviewArrows(crossingType));
            }
        }

        internal static void DrawSketch(Buffer buffer, DrawSession draft, HighwayCatalog.Entry type,
            float comb, float cursor, float nativeBlend)
        {
            if (draft.Path == null)
            {
                for (int i = 1; i < draft.Count; ++i)
                    buffer.DrawDashedLine(Finish, new Line3.Segment(draft.Position(i - 1), draft.Position(i)), .7f, 3, 2);
                return;
            }
            Pavement(buffer, draft.Path, type, Route, nativeBlend, draft.Reverse);
            Trace(buffer, draft.Path, Route, Scale(comb, draft.Path), cursor, new PreviewArrows(type, draft.Reverse), draft: draft);
        }

        internal static void DrawNetwork(Buffer buffer, NetworkDesign design, HighwayPick source,
            float comb, float cursor, HighwayCatalog catalog, float nativeBlend = 0, bool hovering = false,
            RoadPlan copy = null)
        {
            bool split = design.Mode == WorkMode.Split;
            bool merge = design.Mode == WorkMode.Merge;
            var run = design.Chain;
            var main = design.Mode == WorkMode.Move || design.EditingRun ?
                catalog.Find(run != null && run.Count > 0 ? run.Sections[0].Type : source.First.Type) :
                merge ? design.Incoming : split ? design.Second : design.First;
            var other = merge ? design.Returning : split ? design.First : design.Second;
            bool reverse = run != null && run.Count > 0 && main != null ?
                (run.Reverse[0] != main.Reverse) != (design.CopyBeside && design.FlipCopy) :
                merge ? design.ReverseMerge : design.Entry;
            bool otherReverse = merge ? !design.OneWayMerge || design.ReverseMerge : design.SecondInward;
            Pavement(buffer, design.Other, other, Finish, nativeBlend, otherReverse);
            if (design.CopyBeside && copy?.Design == design && copy.CopySources != null)
            {
                // A fitted copy can have more or fewer sections than its source.
                // Use the planned types so the sketch and outline change with it.
                var type = main;
                for (int i = 0; i < copy.Courses.Length; i++)
                {
                    if (type?.Prefab != copy.TypeAt(i)) type = catalog.Find(copy.TypeAt(i));
                    if (type != null)
                        Pavement(buffer, design.Path, type, Route, nativeBlend, design.CopyReverse[i] != type.Reverse, i);
                }
            }
            else if (design.Mode != WorkMode.Move) Pavement(buffer, design.Path, main, Route, nativeBlend, reverse);
            Pavement(buffer, design.Stem, design.First, Route, nativeBlend, design.ReverseMerge);
            if (design.EditingRun)
            {
                Trace(buffer, design.Path, Route, Scale(comb, design.Path), cursor, new PreviewArrows(main, reverse), design);
                return;
            }
            var color = hovering || design.Pick == null || design.Mode == WorkMode.Move && source != design.Pick ? Hover : Start;
            var lift = new float3(0, .4f, 0);
            var origin = source.Position + lift;
            void Highlight(Bezier4x3 c) => buffer.DrawCurve(color,
                new Bezier4x3(c.a + lift, c.b + lift, c.c + lift, c.d + lift), 1.2f);
            if (split && !hovering && design.RampGuides?.Count > 0)
            {
                if (design.Entry) color = Finish;
                foreach (var guide in design.RampGuides) Highlight(guide);
                origin = design.RampCentre + lift;
            }
            else if (color != Hover && design.Chain == null) Highlight(split && source.Interior ? MathUtils.Cut(source.First.Axis,
                source.FromEnd ? new float2(0, source.T) : new float2(source.T, 1)) : source.First.Axis);
            if (color != Hover && source.Second != null && design.Chain == null) Highlight(source.Second.Axis);
            if (design.EndPick != null)
            {
                if (merge)
                {
                    color = Finish;
                    Highlight(design.EndPick.First.Axis);
                    color = Start;
                }
                buffer.DrawCircle(Finish, design.EndPick.Position + lift, 8f);
            }
            void Square(float3 p, float r)
            {
                float3 x = new float3(r, 0, 0), z = new float3(0, 0, r);
                Line(buffer, Finish, p - x - z, p + x - z, 1);
                Line(buffer, Finish, p + x - z, p + x + z, 1);
                Line(buffer, Finish, p + x + z, p - x + z, 1);
                Line(buffer, Finish, p - x + z, p - x - z, 1);
            }
            if (design.Chain != null)
            {
                var originalMove = design.MoveSource?.Before;
                int count = originalMove?.Count ?? design.Chain.Count;
                for (int i = 0; i < count; ++i)
                {
                    var c = originalMove?.Axes[i] ?? design.Chain.Axis(i);
                    if (design.Mode == WorkMode.Move)
                        buffer.DrawDashedCurve(Hover, new Bezier4x3(c.a + lift, c.b + lift, c.c + lift, c.d + lift), .6f, 3, 2);
                    else if (nativeBlend == 0) Highlight(c);
                    if (i > 0 && i != design.Chain.Pivot && design.Mode != WorkMode.Move) buffer.DrawCircle(Hover, c.a + lift, 3f);
                }
                if (design.Mode == WorkMode.Move && design.Moved != null)
                    for (int i = 1; i < design.Moved.Count; ++i)
                    {
                        float3 point = design.Moved.Axes[i].a + lift;
                        if (design.Moved.Corner[i]) Square(point, 2f);
                        else if (i != design.Chain.Pivot) buffer.DrawCircle(Hover, point, 3f);
                    }
            }
            if (design.Mode == WorkMode.Move)
            {
                if (design.MovePreview != null)
                    for (int i = 0; i < design.MovePreview.Length; ++i)
                    {
                        var edit = design.MovePreview[i];
                        foreach (var c in edit.Target.Axes)
                            buffer.DrawCurve(Route, new Bezier4x3(c.a + lift, c.b + lift, c.c + lift, c.d + lift), 1.1f);
                        if (i == 0) continue;
                        foreach (var c in edit.Source.Axes)
                            buffer.DrawDashedCurve(Hover, new Bezier4x3(c.a + lift, c.b + lift, c.c + lift, c.d + lift), .6f, 3, 2);
                    }
                foreach (var selected in design.Selection)
                {
                    if (selected == source) continue;
                    var at = selected.Position + lift;
                    buffer.DrawCircle(Start, at, 8f);
                    if (!design.Placed) continue;
                    var moved = at + (design.Target - design.Pick.Position);
                    Line(buffer, Finish, at, moved, .7f);
                    buffer.DrawCircle(Finish, moved, 8f);
                }
            }
            if (design.Mode == WorkMode.Move && (source == design.Pick ? design.Sharp : design.Corners.Contains(source.Node)))
                Square(origin, 3.5f);
            else if (color == Hover)
                buffer.DrawCircle(Hover, new Color(1, 1, 1, .45f), .8f, 0, new float2(0, 1), origin,
                    math.clamp(source.First.Width * .55f, 5, 17));
            else buffer.DrawCircle(color, origin, split ? 6f : 8f);
            if (design.Mode == WorkMode.Move && design.Placed)
            {
                var point = design.Target + lift;
                Line(buffer, Finish, design.MoveSource?.Origin + lift ?? origin, point, .7f);
                if (!design.Sharp) buffer.DrawCircle(Finish, point, 8f);
            }
            comb = Scale(comb, design.Path, design.Other, design.Stem);
            Trace(buffer, design.Other, Finish, comb, -1, new PreviewArrows(other, otherReverse));
            Trace(buffer, design.Path, Route, comb, cursor, design.Mode == WorkMode.Move ? default : new PreviewArrows(main, reverse), design);
            Trace(buffer, design.Stem, Route, comb, -1, new PreviewArrows(design.First, design.ReverseMerge));
        }

        // The sketch covers gaps while the game generates its mesh. Once
        // ready, expose the actual sidewalks, shoulders, upgrades and rails.
        // Keep a thin outline even where terrain clips the temporary mesh.
        private static void Pavement(Buffer buffer, ConnectPath path, HighwayCatalog.Entry type, Color edge,
            float nativeBlend, bool inbound = false, int section = -1)
        {
            if (path == null || type == null) return;
            float sketch = 1 - nativeBlend;
            var surface = new Color(.115f, .16f, .205f, .91f * sketch);
            var stripe = new Color(.92f, .95f, 1f, .9f * sketch);
            edge = Color.Lerp(edge, new Color(Start.r, Start.g, Start.b, .74f), nativeBlend);
            float stroke = math.lerp(.38f, .19f, nativeBlend);
            float half = type.Width * .5f;
            var (from, to, last) = section < 0 ? (0d, path.Length, path.At(0)) : path.SurveySection(section);
            double length = to - from;
            int n = math.clamp((int)math.ceil((float)length / 14), 2, 500);
            float step = (float)(length / n);
            Bezier4x3 Span(LanePose start, LanePose end, float offset)
            {
                var u = Travel(start);
                var v = Travel(end);
                var a = World(start) + Right(u) * offset;
                var d = World(end) + Right(v) * offset;
                float before = step * (1 - offset * (float)start.Curvature) / 3;
                float after = step * (1 - offset * (float)end.Curvature) / 3;
                var b = a + u * before;
                var c = d - v * after;
                b.y = math.lerp(a.y, d.y, 1f / 3);
                c.y = math.lerp(d.y, a.y, 1f / 3);
                return new Bezier4x3(a, b, c, d);
            }
            for (int i = 1; i <= n; i++)
            {
                var next = path.At(i == n ? to : from + length * i / n);
                if (sketch > 0) buffer.DrawCurve(surface, Span(last, next, 0), type.Width);
                buffer.DrawCurve(edge, Span(last, next, half), stroke);
                buffer.DrawCurve(edge, Span(last, next, -half), stroke);
                if (sketch <= 0) { last = next; continue; }
                var lanes = type.Offsets;
                if (type.Rail)
                {
                    // The two directions of a shared track use one pair.
                    foreach (float lane in lanes)
                    {
                        float centre = type.Reverse != inbound ? -lane : lane;
                        buffer.DrawCurve(stripe, Span(last, next, centre - .72f), .2f);
                        buffer.DrawCurve(stripe, Span(last, next, centre + .72f), .2f);
                    }
                }
                else for (int j = 1; j < lanes.Length; ++j)
                {
                    float offset = (lanes[j] + lanes[j - 1]) * (type.Reverse != inbound ? -.5f : .5f);
                    if (math.abs(offset) < half)
                        buffer.DrawDashedCurve(stripe, Span(last, next, offset), .24f, 3, 4);
                }
                last = next;
            }
        }

        // The branches of a fork share one linear scale. A straight and a
        // constant-radius arc should stay visibly straight and constant.
        private static float Scale(float height, ConnectPath a, ConnectPath b = null, ConnectPath c = null)
        {
            if (height <= 0) return 0;
            double max = 0;
            void Peak(ConnectPath path)
            {
                if (path == null) return;
                for (int i = 0; i < path.Points.Count; i++)
                    max = Math.Max(max, Math.Abs(path.Points[i].Curvature));
            }
            Peak(a); Peak(b); Peak(c);
            return max < .00001 ? 0 : (float)(height / max);
        }

        private static void CurvatureComb(Buffer buffer, ConnectPath path, float scale)
        {
            // Draw on the outside. Inward teeth converge at the centre of
            // a tight arc and hide its profile. Sample the envelope more
            // densely than the teeth, including both actual endpoints.
            int teeth = Math.Min(320, Math.Max(12, (int)Math.Ceiling(path.Length / 6)));
            int count = teeth * 3;
            float3 last = default;
            float previous = 0;
            for (int i = 0; i <= count; ++i)
            {
                var p = path.At(path.Length * i / count);
                var foot = World(p) + new float3(0, .22f, 0);
                float offset = -(float)p.Curvature * scale;
                var tip = foot + Right(Travel(p)) * offset;
                if (i % 3 == 0 && math.abs(offset) > .15f)
                    Line(buffer, Teeth, foot, tip, .46f);
                if (i > 0 && (math.abs(previous) > .15f || math.abs(offset) > .15f))
                    Line(buffer, Tips, last, tip, .68f);
                last = tip;
                previous = offset;
            }
        }

        private static void Trace(Buffer buffer, ConnectPath path, Color color, float comb, float cursor, PreviewArrows directions,
            NetworkDesign design = null, DrawSession draft = null)
        {
            if (path == null) return;
            if (comb > 0) CurvatureComb(buffer, path, comb);
            int arrows = Math.Min(16, Math.Max(1, (int)(path.Length / 45)));
            // Keep the direction arrows clear of points the player can
            // grab. In a group the arrow at the midpoint can hide a node.
            bool ObscuresGrip(float2 at)
            {
                const float clearance = 8;
                bool Near(float3 point) => math.distancesq(at, point.xz) < clearance * clearance;
                if (draft != null)
                    for (int j = 0; j < draft.Count; ++j)
                        if (Near(draft.Position(j))) return true;
                if (design?.Mode != WorkMode.Move || !design.Placed || design.Pick == null) return false;
                if (Near(design.Target)) return true;
                var offset = design.Target - design.Pick.Position;
                foreach (var selected in design.Selection)
                    if (Near(selected.Position + offset)) return true;
                return false;
            }
            for (int i = 0; i < arrows; i++)
            {
                double station = path.Length * (i + .5) / arrows;
                if (!ObscuresGrip(World(path.At(station)).xz)) Directions(buffer, path, station, color, directions);
            }
            if (cursor >= 0 && cursor <= 1)
            {
                var pose = path.At(path.Length * cursor);
                var point = World(pose);
                var side = Right(Travel(pose)) * 9f;
                Line(buffer, Color.white, point - side, point + side, .7f);
                buffer.DrawCircle(Color.white, point, 4f);
            }
        }
    }
}
