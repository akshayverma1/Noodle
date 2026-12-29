using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // Points are in placement order even when traffic runs in reverse.
    // A snapped point keeps the host section and either an open end or a
    // junction station so the tool can reject a stale preview.
    internal readonly struct DrawPoint
    {
        internal readonly float3 At;
        internal readonly HighwaySection Road;
        internal readonly bool AtEnd, LostSnap;
        internal readonly double Offset;
        internal double Elevation => At.y + Offset;
        internal readonly float? Station;
        private readonly int degree;
        internal bool Junction => Station.HasValue;
        internal DrawPoint Raised(double value) => new DrawPoint(At, Road, AtEnd, value, Station, LostSnap, degree);
        internal bool Attached => Road != null;
        internal bool Extension => Attached && !Junction;
        internal Entity Node => !Attached || Station > 0 && Station < 1 ? Entity.Null :
            AtEnd ? Road.Ends.m_End : Road.Ends.m_Start;

        internal DrawPoint(float3 at, HighwaySection road = null, bool atEnd = false, double offset = 0, float? station = null,
            bool lostSnap = false, int degree = 0)
        {
            At = at;
            Road = road;
            AtEnd = atEnd;
            Offset = road == null ? offset : 0;
            Station = station;
            this.degree = degree;
            LostSnap = lostSnap;
        }

        // Allow a small terrain sampling discrepancy, but leave deliberate
        // elevation steps, grazing touches and overlaps as independent roads.
        internal static bool CrossesAtGrade(Bezier4x3 drawn, Bezier4x3 host, out float2 hit) =>
            CrossesAtGrade(drawn, host, out hit, out _);

        internal static bool CrossesAtGrade(Bezier4x3 drawn, Bezier4x3 host, out float2 hit, out bool skipped,
            ConnectPath ground = null, double from = 0, double to = 0)
        {
            skipped = false;
            if (!MathUtils.Intersect(drawn.xz, host.xz, out hit, 8)) return false;
            // Refine the coarse Bézier intersection on long curved sections
            // before comparing the heights and requiring a common point.
            for (int i = 0; i < 4; ++i)
            {
                float2 d = MathUtils.Position(host.xz, hit.y) - MathUtils.Position(drawn.xz, hit.x);
                if (math.lengthsq(d) <= 1e-6f) break;
                var u = MathUtils.Tangent(drawn.xz, hit.x);
                var v = MathUtils.Tangent(host.xz, hit.y);
                float det = u.x * v.y - u.y * v.x;
                if (math.abs(det) < 1e-6f) break;
                hit = math.saturate(hit + new float2(d.x * v.y - d.y * v.x, d.x * u.y - d.y * u.x) / det);
            }
            var p = MathUtils.Position(drawn, hit.x);
            var q = MathUtils.Position(host, hit.y);
            if (ground != null)
                p.y = (float)ground.Vertical.Height(Project(ground, q, from + (to - from) * hit.x, from, to));
            if (math.abs(p.y - q.y) > .5f || math.distance(p.xz, q.xz) > .05f) return false;
            var a = math.normalizesafe(MathUtils.Tangent(drawn.xz, hit.x));
            var b = math.normalizesafe(MathUtils.Tangent(host.xz, hit.y));
            // Only a near-parallel contact is ambiguous. Let the native
            // preview decide whether a real shallow intersection fits.
            skipped = math.abs(a.x * b.y - a.y * b.x) < .01f;
            return !skipped;
        }

        internal static bool NearNode(Bezier4x3 axis, float3 at, bool end) =>
            math.distance(at.xz, (end ? axis.d : axis.a).xz) <=
            math.min(HighwayLanes.SnapMetres, .3f * math.distance(axis.a.xz, axis.d.xz));

        // A Bezier parameter is not a distance. Project the contact onto the
        // original drawing in placement order, including across a fit seam.
        internal static double Project(ConnectPath path, float3 point, double at, double from, double to)
        {
            for (int j = 0; j < 4; ++j)
            {
                var pose = path.At(at);
                double shift = (point.x - pose.X) * pose.Tx + (-point.z - pose.Y) * pose.Ty;
                at = Math.Min(to, Math.Max(from, at + shift));
            }
            return at;
        }

        // A shallow crossing can run right past a through node. The node
        // must already lie on the drawing, in both plan and elevation.
        internal static bool TryCrossingNode(ConnectPath path, float3 node, double crossing,
            double minSpan, out double at)
        {
            at = Project(path, node, crossing, Math.Max(0, crossing - HighwayLanes.SnapMetres),
                Math.Min(path.Length, crossing + HighwayLanes.SnapMetres));
            if (crossing <= 0 || crossing >= path.Length || at < minSpan || path.Length - at < minSpan) return false;
            var pose = path.At(at);
            double dx = pose.X - node.x, dy = pose.Y + node.z;
            return dx * dx + dy * dy <= NativeFit.PositionTolerance * NativeFit.PositionTolerance &&
                Math.Abs(pose.Z - node.y) <= NativeFit.HeightTolerance;
        }

        internal bool Current(EntityManager em) => !Attached || Road.Current(em) &&
            (Node == Entity.Null || HighwaySection.Degree(em, Node) == (Junction ? Math.Max(2, degree) : 1) &&
                em.GetComponentData<Game.Net.Node>(Node).m_Position.Equals(At));

        internal double ContactGrade(bool first)
        {
            if (!Extension) return 0;
            var c = Road.Axis;
            var v = AtEnd ? c.d - c.c : c.b - c.a;
            float run = math.length(v.xz);
            return run < .0001f ? 0 : (AtEnd == first ? 100 : -100) * v.y / run;
        }

        internal float2 Heading(bool first)
        {
            if (!Attached) return new float2(1, 0);
            if (Junction) return MathUtils.Right(math.normalizesafe(MathUtils.Tangent(Road.Axis.xz, Station.Value)));
            var axis = Road.Axis;
            var dir = AtEnd ? axis.d.xz - axis.c.xz : axis.b.xz - axis.a.xz;
            return math.normalizesafe(dir) * (AtEnd == first ? 1 : -1);
        }

        internal bool Allows(bool first, bool reverse) =>
            !Extension || (AtEnd == first != reverse ? Road.Forward : Road.Backward) > 0;

        internal bool Same(DrawPoint other) => other.Node == Node && other.Road?.Id == Road?.Id && math.distancesq(other.At, At) < .0001f;
    }

    internal sealed class DrawSession
    {
        private List<DrawPoint> points = new List<DrawPoint>();
        // Placement order, one choice per span including the closing edge.
        // Reshaping or raising a point never changes the neighbouring choices.
        private List<bool> straight = new List<bool>();
        internal bool LastStraight => straight.Count > 0 && straight[straight.Count - 1];
        internal int Count => points.Count;
        internal DrawPoint this[int index] => points[index];
        internal DrawPoint First => Count > 0 ? points[0] : default;
        internal DrawPoint Last => Count > 1 ? points[Count - 1] : default;
        internal bool Review { get; private set; }
        internal bool Closed { get; private set; }
        internal bool CanClose => !Review && Count >= 3 && !First.Attached && !Last.Attached;
        internal double Step = 10;
        internal bool Eased, Reverse, ByHeight, AutoGrade = true, Intersections = true;
        internal bool FollowTerrain = true;
        internal bool? QuayLeft;
        private bool manualDirection;
        internal double Grade, Rise, Height;
        internal ConnectPath Path { get; private set; }
        internal string Message = "";

        internal void Clear(string message = "")
        {
            points.Clear();
            straight.Clear();
            FollowTerrain = true;
            QuayLeft = null;
            Closed = Review = false;
            Path = null;
            Message = message;
        }

        internal void Defaults(bool keepIntersections = false)
        {
            Eased = false;
            ResetValues(keepIntersections);
        }

        private bool NeedsReverse => !First.Allows(true, false) || !Last.Allows(false, false);
        internal bool CanResetValues => !AutoGrade || Height != 0 || !Intersections || Reverse != NeedsReverse ||
            points.Exists(p => p.Offset != 0);

        internal void ResetValues(bool keepIntersections = false)
        {
            Reverse = ByHeight = manualDirection = false;
            AutoGrade = true;
            if (!keepIntersections) Intersections = true;
            Height = Rise = Grade = 0;
            for (int i = 0; i < Count; ++i) points[i] = points[i].Raised(0);
            Orient();
        }

        private void Orient()
        {
            if (manualDirection) return;
            if (NeedsReverse) Reverse = true;
            else if (!First.Allows(true, true) || !Last.Allows(false, true)) Reverse = false;
        }

        // Pause at a snapped end. If the player continues, keep the
        // selected contact as a required junction inside the drawing.
        internal bool Add(DrawPoint p, bool line = false)
        {
            if (Review || !math.all(math.isfinite(p.At)) ||
                Count > 0 && math.distancesq(points[Count - 1].At.xz, p.At.xz) < .01f ||
                p.Attached && First.Road?.Id == p.Road.Id) return false;
            if (p.Same(First) && CanClose) { Close(line); return true; }
            if (Count > 0) straight.Add(line);
            points.Add(p.Raised(Height));
            Review = Last.Attached;
            Orient();
            return true;
        }

        internal bool Move(int index, DrawPoint p)
        {
            if (index < 0 || index >= Count || !math.all(math.isfinite(p.At)) || points[index].Same(p) ||
                p.Attached && (Closed || index != 0 && index != Count - 1 || Count > 1 &&
                    p.Road.Id == (index == 0 ? Last : First).Road?.Id)) return false;
            points[index] = p.Raised(points[index].Attached ? Height : points[index].Offset);
            if (Last.Attached) Review = true;
            Orient();
            return true;
        }

        internal bool Back()
        {
            if (Count == 0) return false;
            if (straight.Count > 0) straight.RemoveAt(straight.Count - 1);
            if (Closed) Closed = false;
            else points.RemoveAt(Count - 1);
            if (Count != 0 && AutoGrade) Height = points[Count - 1].Offset;
            Path = null;
            Review = false;
            Message = "";
            Orient();
            return true;
        }

        // A tap on the last placed point and a drag start in exactly the
        // same place. Only decide on release, after measuring the movement.
        internal bool FinishOnRelease(int index, bool moved, bool overMap) =>
            !Review && Count >= 2 && index == Count - 1 && !moved && overMap;

        internal bool CloseOnRelease(int index, bool moved, bool overMap) =>
            CanClose && index == 0 && !moved && overMap;

        internal bool CanResume(int index) => Review && !Closed && Count >= 2 &&
            (index == 0 || index == Count - 1);

        internal bool Resume(int index)
        {
            if (!CanResume(index)) return false;
            if (index == 0)
            {
                // Keep traffic and the straight/curved choice on each physical span.
                double endHeight = Path?.At(Path.Length).Z ?? Last.Elevation;
                points.Reverse();
                straight.Reverse();
                Reverse = !Reverse;
                if (!AutoGrade)
                {
                    points[0] = First.Raised(endHeight - First.At.y);
                    Grade = -Grade;
                    Rise = Last.Elevation - endHeight;
                }
            }
            Height = AutoGrade ? Last.Offset : First.Offset;
            Review = false;
            return true;
        }

        private void Close(bool line = false)
        {
            if (!CanClose) return;
            straight.Add(line);
            Closed = Review = true;
        }

        internal DrawSession ClosingCandidate(bool line = false)
        {
            if (!CanClose) return null;
            var copy = PreviewCopy();
            copy.Close(line);
            return copy;
        }

        // The game's network tool selects the underground view independently
        // of its lowered / quay / tunnel composition decisions at each end.
        internal static bool TunnelView(double height, double limit, bool loweredIsTunnel) =>
            height < 0 && (loweredIsTunnel || height <= -3 * limit);

        private void Elevate(double value)
        {
            // During placement only the pending point moves. In review,
            // shift the entire free route without disturbing its profile.
            if (AutoGrade && Review)
                for (int i = 0; i < Count; ++i) points[i] = points[i].Raised(points[i].Offset + value - Height);
            if (!AutoGrade && Count > 0) points[0] = First.Raised(value);
            Height = value;
        }

        private DrawSession PreviewCopy()
        {
            var copy = (DrawSession)MemberwiseClone();
            copy.points = new List<DrawPoint>(points);
            copy.straight = new List<bool>(straight);
            return copy;
        }

        internal DrawSession Candidate(DrawPoint p, bool line = false)
        {
            var copy = PreviewCopy();
            return copy.Add(p, line) ? copy : null;
        }

        internal void Edit(string command, Func<float3, float> terrainHeight = null)
        {
            if (DesignValue.EditStep(command, "step", Step, out var step)) { Step = step; return; }
            if (DesignValue.Read(command, out var key, out double value))
            {
                switch (key)
                {
                    case "height" when AutoGrade || !First.Attached: Elevate(value); break;
                    case "grade": Grade = value; AutoGrade = ByHeight = false; break;
                    case "rise": Rise = value; AutoGrade = false; ByHeight = true; break;
                }
                return;
            }
            switch (command)
            {
                case "intersections-on": Intersections = true; break;
                case "intersections-off":
                    Intersections = false;
                    for (int i = 0; i < Count; ++i)
                    {
                        if (!points[i].Junction) continue;
                        Detach(i, terrainHeight);
                    }
                    break;
                case "finish": if (Count >= 2) Review = true; break;
                case "closeRoad": Close(); break;
                case "extend":
                    if (Closed) Back();
                    else Resume(Count - 1);
                    break;
                case "defaults": Defaults(); break;
                case "reset": Clear(); break;
                case "g3": case "g2": Eased = command == "g3"; break;
                case "forward": case "reverse": Reverse = command == "reverse"; manualDirection = true; break;
                case "height-": case "height+":
                    if (AutoGrade || !First.Attached) Elevate(DesignValue.Step(Height, command == "height+", Step));
                    break;
                case "autoGrade": AutoGrade = true; ByHeight = false; break;
                case "byHeight": case "byGrade": AutoGrade = false; ByHeight = command == "byHeight"; break;
                case "grade-": case "grade+":
                    Grade = DesignValue.Step(Grade, command == "grade+", .5);
                    AutoGrade = ByHeight = false;
                    break;
                case "rise-": case "rise+":
                    Rise = DesignValue.Step(Rise, command == "rise+", Step);
                    AutoGrade = false;
                    ByHeight = true;
                    break;
            }
        }

        internal bool Current(EntityManager em) => points.TrueForAll(p => p.Current(em));

        internal bool HasInternalContact
        {
            get
            {
                for (int i = 1; i < Count - 1; ++i) if (points[i].Attached) return true;
                return false;
            }
        }

        // A free point stores terrain plus an offset. Keep its world position
        // even if a deck or tunnel the player snapped to has changed.
        private void Detach(int index, Func<float3, float> terrainHeight, bool lostSnap = false)
        {
            var p = points[index].At;
            float y = p.y;
            p.y = terrainHeight?.Invoke(p) ?? p.y;
            points[index] = new DrawPoint(p, offset: y - p.y, lostSnap: lostSnap);
        }

        internal void ReleaseChangedEnds(EntityManager em, Func<float3, float> terrainHeight)
        {
            for (int i = 0; i < Count; ++i)
                if (!points[i].Current(em)) Detach(i, terrainHeight, true);
            Orient();
            Path = null;
        }

        // A short sideways capture distance prevents a distant line from
        // dragging the cursor around. Use a snapped heading, the previous
        // chord or the world axes for the first segment on empty ground.
        internal static float2 SnapToAxis(float2 at, float2 origin, float2 forward, out bool aligned)
        {
            float2 v = at - origin;
            float2 axis = math.normalizesafe(forward);
            var right = MathUtils.Right(axis);
            float along = math.dot(v, axis), across = math.dot(v, right);
            float offset = math.min(math.abs(along), math.abs(across));
            aligned = math.lengthsq(axis) > .99f && offset <= math.min(3f, math.length(v) * .06f);
            if (!aligned) return at;
            return origin + (math.abs(along) > math.abs(across) ? axis * along : right * across);
        }

        internal void Solve(Func<double, double, double> ground = null)
        {
            Path = null;
            Message = "";
            if (Count < 2) return;
            var knots = new LanePose[Count];
            double z = First.Elevation;
            for (int i = 0; i < Count; ++i)
            {
                var p = points[i];
                var d = p.Heading(i == 0);
                knots[i] = new LanePose(p.At.x, -p.At.z, z, d.x, -d.y);
            }
            if (!ThroughSolver.TrySolve(knots, out var curve, Eased, lockStart: First.Extension, lockEnd: Last.Extension,
                closed: Closed, straight: straight))
            {
                Message = "The curve doubles back or two points coincide. Drag a point to ease the turn.";
                return;
            }
            double length = curve.Length;
            double entry = First.ContactGrade(true), exit = Last.ContactGrade(false);
            if (AutoGrade)
            {
                var stations = new List<double> { 0 };
                var heights = new List<double> { z };
                for (int i = 0; i < curve.Pieces.Count; ++i)
                {
                    var a = points[i];
                    var b = points[(i + 1) % Count];
                    double from = stations[stations.Count - 1];
                    double to = curve.EndStation(i);
                    int steps = ground == null || !FollowTerrain ? 1 : (int)Math.Ceiling((to - from) / 12);
                    if (steps > 1)
                    {
                        // Carry the actual offset above the ground out of
                        // a snapped bridge or tunnel, even on steep terrain.
                        double h0 = a.Attached ? a.At.y - ground(a.At.x, a.At.z) : a.Offset;
                        double h1 = b.Attached ? b.At.y - ground(b.At.x, b.At.z) : b.Offset;
                        for (int j = 1; j < steps; ++j)
                        {
                            double t = (double)j / steps;
                            double s = from + (to - from) * t;
                            var p = curve.At(s);
                            stations.Add(s);
                            heights.Add(ground(p.X, -p.Y) + h0 + (h1 - h0) * t);
                        }
                    }
                    stations.Add(to);
                    heights.Add(b.Elevation);
                }
                var profile = VerticalCurve.Terrain(stations, heights, Closed, First.Attached, Last.Attached, entry, exit);
                curve = curve.WithVertical(profile);
                Rise = (Last.Attached || Closed ? profile.Height(length * .5) : profile.End) - z;
                Grade = 100 * (profile.End - z) / length;
            }
            else if (Last.Attached || Closed)
            {
                var profile = VerticalCurve.Crest(z, Closed ? z : Last.At.y, length, Grade,
                    ByHeight ? z + Rise : (double?)null, out Grade, entry: entry, exit: exit);
                curve = curve.WithVertical(profile);
                Rise = profile.Height(length * .5) - z;
            }
            else
            {
                if (ByHeight) Grade = (Rise * 100 / length - .125 * entry) / .75;
                else Rise = VerticalCurve.RiseForGrade(Grade, length, entry, 0, length * .25);
                curve = curve.WithVertical(VerticalCurve.Between(z, z + Rise, length, entry));
            }
            Path = curve;
        }

        // The dense terrain profile is for picking, crossings and the graph.
        // Let Cities fit ground heights between the horizontal curve's nodes.
        // Retain precision for manual offsets, bridges and tunnel approaches.
        internal bool GroundDrawing => FollowTerrain && AutoGrade && !points.Exists(p => p.Attached || p.Offset != 0);

        internal bool FitDrawing(double minSpan, out NativeFit fit, Func<LanePose, bool> clear = null,
            IReadOnlyList<double> required = null)
        {
            var guide = GroundDrawing && Path != null
                ? Path.WithVertical(VerticalCurve.Between(0, 0, Path.Length)) : Path;
            return NativeFit.TryFitDrawing(guide, out fit, minSpan, clear, required);
        }

        // A road can depress the terrain mesh by a few centimetres. Following
        // that depression would put several tiny segments inside the junction.
        // Keep the player's points, replace only terrain samples inside the
        // pavement, and make the crossing a required node of the native fit.
        internal bool FitJunctions(IReadOnlyList<(double at, double height, double radius)> contacts,
            double minSpan, out NativeFit fit)
        {
            fit = null;
            var required = new List<double>();
            var protectedNodes = new List<(LanePose centre, double radius)>();
            var controls = new HashSet<double>();
            for (int i = 0; i < Path.Pieces.Count; ++i) controls.Add(Path.EndStation(i));
            var samples = new SortedList<double, double>();
            var source = Path.Vertical;
            if (source.TerrainProfile)
            {
                // The middle knot of each pair is the easing between samples.
                for (int i = 0; i < source.Knots.Count; i += 2)
                {
                    var at = source.Knots[i];
                    samples.Add(at, source.Height(at));
                }
            }
            double last = -1;
            foreach (var contact in contacts)
            {
                double at = contact.at;
                if (!(at > last && at >= 0 && at <= Path.Length)) return false;
                protectedNodes.Add((Path.At(at), contact.radius));
                if (at > 0 && at < Path.Length) required.Add(at);
                if (source.TerrainProfile)
                {
                    for (int i = samples.Count - 2; i > 0; --i)
                    {
                        double s = samples.Keys[i];
                        if (s < at && s <= last) break;
                        double gap = Math.Abs(s - at);
                        if (gap < .05 || gap < contact.radius && !controls.Contains(s)) samples.RemoveAt(i);
                    }
                    if (at > 0 && at < Path.Length) samples[at] = contact.height;
                }
                last = at;
            }
            if (source.TerrainProfile)
            {
                if (Closed) samples[Path.Length] = samples[0d];
                var profile = VerticalCurve.Terrain(new List<double>(samples.Keys), new List<double>(samples.Values),
                    Closed, First.Attached, Last.Attached, First.ContactGrade(true), Last.ContactGrade(false));
                Path = Path.WithVertical(profile);
                Rise = (Last.Attached || Closed ? profile.Height(Path.Length * .5) : profile.End) - profile.Start;
            }
            bool Outside(LanePose point)
            {
                foreach (var contact in protectedNodes)
                {
                    double dx = point.X - contact.centre.X, dy = point.Y - contact.centre.Y;
                    if (dx * dx + dy * dy < contact.radius * contact.radius) return false;
                }
                return true;
            }
            return FitDrawing(minSpan, out fit, Outside, required);
        }

        internal float3 Position(int index)
        {
            if (Path == null)
            {
                var p = points[index];
                return p.At + new float3(0, (float)p.Offset, 0);
            }
            var v = Path.At(index == 0 ? 0 : Path.EndStation(index - 1));
            return new float3((float)v.X, (float)v.Z, -(float)v.Y);
        }
    }
}
