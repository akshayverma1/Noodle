using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Color = UnityEngine.Color;

namespace Noodle.Mod
{
    // A selection is a union of round-ended strokes in city coordinates.
    // It survives closing the panel. It never edits terrain or enters a save.
    internal sealed class SiteBrush
    {
        internal sealed class Stroke
        {
            internal float Radius;
            internal readonly List<float3> Points = new List<float3>();
        }
        internal readonly List<Stroke> Strokes = new List<Stroke>();
        internal float Radius = 80;
        internal bool Painting;
        internal bool Empty => Strokes.Count == 0;

        internal void Paint(float3 point, bool start)
        {
            if (start) Strokes.Add(new Stroke { Radius = Radius });
            if (Empty) return;
            var last = Strokes[Strokes.Count - 1];
            if (start || math.distance(point.xz, last.Points[last.Points.Count - 1].xz) >= math.max(1, last.Radius * .12f))
                last.Points.Add(point);
            Painting = true;
        }

        internal bool Back()
        {
            Painting = false;
            if (Empty) return false;
            Strokes.RemoveAt(Strokes.Count - 1);
            return true;
        }

        internal void Clear()
        {
            Strokes.Clear();
            Painting = false;
        }

        internal void Edit(string command)
        {
            if (command == "clearSite") Clear();
            else if (command == "undoStroke") Back();
            else if (command == "brushSize+") Radius += 5;
            else if (command == "brushSize-") Radius = math.max(1, Radius - 5);
            else if (DesignValue.Read(command, out var value, out double number) && value == "brushSize" && number >= 1)
                Radius = (float)number;
        }

        internal (float3 center, float radius) Bounds()
        {
            if (Empty) throw new InvalidOperationException("Paint a site with Noodle’s Site tool first.");
            var low = new float2(float.PositiveInfinity);
            var high = new float2(float.NegativeInfinity);
            foreach (var stroke in Strokes)
            foreach (var p in stroke.Points)
            {
                low = math.min(low, p.xz - stroke.Radius);
                high = math.max(high, p.xz + stroke.Radius);
            }
            var centre = (low + high) * .5f;
            return (new float3(centre.x, 0, centre.y), math.cmax(high - low) * .5f);
        }

        internal bool Contains(float2 p, float pad = 0)
        {
            foreach (var stroke in Strokes)
            {
                var a = stroke.Points[0].xz;
                float r = stroke.Radius + pad;
                foreach (var point in stroke.Points)
                {
                    var d = point.xz - a;
                    float t = math.saturate(math.dot(d, p - a) / math.max(.00001f, math.lengthsq(d)));
                    if (math.distancesq(p, a + d * t) <= r * r) return true;
                    a = point.xz;
                }
            }
            return false;
        }

        internal bool Touches(Bezier4x3 c, float width)
        {
            if (Empty) return false;
            int n = math.max(1, (int)math.ceil(MathUtils.Length(c.xz) / 2));
            for (int i = 0; i <= n; i++)
                if (Contains(MathUtils.Position(c, (float)i/n).xz, width * .5f)) return true;
            return false;
        }
    }

    public sealed partial class ConnectTool
    {
        private JObject SiteSelection()
        {
            var site = Design.Site;
            if (site.Empty) return null;
            var (center, radius) = site.Bounds();
            var strokes = new JArray();
            foreach (var stroke in site.Strokes)
                strokes.Add(new JObject { ["radius"] = stroke.Radius, ["points"] = new JArray(stroke.Points.ConvertAll(Position)) });
            return new JObject { ["center"] = Position(center), ["radius"] = radius, ["strokes"] = strokes };
        }

        private JobHandle UpdateSiteBrush(JobHandle deps)
        {
            deps = UpdatePlan(deps);
            var brush = Design.Site;
            var buffer = overlay.GetBuffer(out var writers);
            writers.Complete();
            var lift = new float3(0, .5f, 0);
            var fill = new Color(.14f, .77f, 1, .3f);
            if (OverMap && !Editing && GetRaycastResult(out Entity _, out RaycastHit hit))
            {
                var p = hit.m_HitPosition;
                if (pressed || brush.Painting && !released) brush.Paint(p, pressed);
                if (released) brush.Painting = false;
                buffer.DrawCircle(Color.white, new Color(.3f,.84f,1,.12f), 1.3f, 0, new float2(0,1),
                    p + lift, brush.Radius * 2);
                Hint = "Drag to mark the site. Right-click to undo a stroke.";
            }
            else { brush.Painting = false; Hint = ""; }
            foreach (var stroke in brush.Strokes)
            {
                var a = stroke.Points[0] + lift;
                buffer.DrawCircle(fill, fill, 1, 0, new float2(0,1), a, stroke.Radius * 2);
                for (int i = 1; i < stroke.Points.Count; i++)
                {
                    var b = stroke.Points[i]+lift;
                    buffer.DrawCurve(fill, new Bezier4x3(a, math.lerp(a,b,1f/3), math.lerp(a,b,2f/3), b), stroke.Radius * 2);
                    a = b;
                }
                if (stroke.Points.Count > 1) buffer.DrawCircle(fill, fill, 1, 0, new float2(0,1), a, stroke.Radius * 2);
            }
            return deps;
        }
    }
}
