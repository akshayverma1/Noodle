using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed partial class NetworkDesign
    {
        internal ConnectPath Stem;
        internal HighwayCatalog.Entry Incoming, Returning;
        internal HighwayPick Inlet => Pick?.Out > 0 ? Pick : EndPick;
        internal HighwayPick Outlet => Pick?.Out > 0 ? EndPick : Pick;
        internal int StemPart;
        internal double Bearing;

        private string PrepareMerge(EntityManager em, TerrainSystem terrain, HighwayCatalog catalog, out RoadPlan plan)
        {
            plan = null;
            First = Incoming = Returning = null;
            bool track = Pick.First.Rail;
            if (Pick.First.Track != EndPick.First.Track) return "Choose two one-way roads or two matching one-way tracks.";
            if (Pick.First.Id == EndPick.First.Id || (Pick.Out > 0) == (EndPick.Out > 0) ||
                Inlet.In != 0 || Outlet.Out != 0)
                return "Choose one end that leads into the merge and another that leads away.";
            int f = Inlet.Out, b = Outlet.In;
            First = track ? catalog.TrackVariant(Inlet.First.Track, true, FirstChoice) :
                catalog.Variant(Inlet.First.Type, f, b, FirstChoice);
            Incoming = catalog.Find(Inlet.First.Type);
            Returning = catalog.Find(Outlet.First.Type);
            if (First == null || !HighwayCatalog.Available(em, First.Prefab, track))
                return track ? "Choose an unlocked two-way track of the same kind." :
                    $"Choose an unlocked two-way road with {f} lanes one way and {b} the other.";
            if (Incoming == null || Returning == null || Incoming.Lanes != f || Returning.Lanes != b)
                return track ? "Choose two available one-way tracks." : "Choose two available one-way roads.";
            if (Run <= 0) return "Increase the length of the new two-way section.";
            LanePose End(HighwayPick p) => new LanePose(p.Position.x, -p.Position.z, p.Position.y,
                p.Direction.x, -p.Direction.y, HighwayLanes.Straight(p.First.Axis) ? 0 :
                    (p.FromEnd ? -1 : 1) * MathUtils.Curvature(p.First.Axis.xz, p.T));
            double Mean(float[] values)
            {
                double total = 0;
                foreach (var x in values) total += x;
                return total / values.Length;
            }
            // Match actual lane centres, including reverse-built roads and
            // shoulders or medians that are not symmetric in a custom asset.
            FirstOffset = Mean(First.DrivingOffsets) - Mean(Incoming.DrivingOffsets);
            SecondOffset = Mean(Returning.DrivingOffsets) -
                Mean(First.Reverse ? First.ForwardOffsets : First.BackwardOffsets);
            if (!MergeSolver.TryCreate(End(Inlet), End(Outlet), FirstOffset, SecondOffset, Taper, Run, Across,
                Bearing, Grade, ByHeight ? Rise : (double?)null, out var merge, Eased, clearJunction: !Anarchy || track,
                sharedTrack: track && First.Offsets.Length == 1))
                return "The bend is too tight. Lengthen the merge or change the direction.";
            Path = merge.Approach;
            Other = merge.Return;
            Stem = merge.Stem;
            Grade = merge.Grade;
            Rise = merge.Rise;
            var node = new float3((float)merge.Junction.X, (float)merge.Junction.Z, -(float)merge.Junction.Y);
            var heights = terrain.GetHeightData(true);
            var courses = new List<NetCourse>();
            var types = new List<Entity>();
            string Add(ConnectPath path, HighwayCatalog.Entry road, HighwayPick source, bool reverse)
            {
                var range = em.GetComponentData<PlaceableNetData>(road.Prefab).m_ElevationRange;
                foreach (var p in path.Points)
                {
                    if (Math.Abs(p.Curvature) * road.Width * .5 >= 1)
                        return "The inside edge folds back. Lengthen the merge or reduce the side offset.";
                    var world = new float3((float)p.X, (float)p.Z, -(float)p.Y);
                    float above = world.y - TerrainUtils.SampleHeight(ref heights, world);
                    if (!Anarchy && (above < range.min - .05f || above > range.max + .05f))
                        return "The new section is too far from the ground. Adjust the slope.";
                }
                if (!NativeFit.TryFit(path, out var fit, Math.Min(20, Math.Max(5, road.Width * .625))) &&
                    !NativeFit.TryFit(path, out fit, 3)) return "Lengthen the merge to ease the bend.";
                bool flip = road.Reverse != reverse;
                var arm = RoadPlan.Fitted(em, ref heights, road.Prefab, path, fit, flip);
                if (source != null)
                {
                    if (flip) arm[arm.Length - 1].m_EndPosition.m_Entity = source.Node;
                    else arm[0].m_StartPosition.m_Entity = source.Node;
                }
                // All three mouths share one logical node, while each
                // physical centreline meets its own lane group.
                if (flip == (source != null)) arm[0].m_StartPosition.m_Position = node;
                else arm[arm.Length - 1].m_EndPosition.m_Position = node;
                courses.AddRange(arm);
                foreach (var _ in arm) types.Add(road.Prefab);
                return null;
            }
            FirstPart = 0;
            string problem = Add(Path, Incoming, Inlet, false);
            if (problem != null) return problem;
            SecondPart = courses.Count;
            problem = Add(Other, Returning, Outlet, true);
            if (problem != null) return problem;
            StemPart = courses.Count;
            problem = Add(Stem, First, null, false);
            if (problem != null) return problem;
            if (courses.Count > NativeFit.MaxSegments) return "Choose a shorter merge.";
            plan = new RoadPlan(First.Prefab, courses.ToArray(), types: types.ToArray())
                { Design = this, BuildType = First };
            problem = ElevationProfile.Check(em, terrain, plan, out plan.Separation, Anarchy);
            if (problem != null) { plan = null; return problem; }
            return "Checking both directions…";
        }
    }
}
