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
        internal bool OneWayMerge => Mode == WorkMode.Merge && Pick != null && EndPick != null &&
            !Pick.First.Rail && !Pick.First.Path && (Pick.Out > 0) == (EndPick.Out > 0);
        internal bool ReverseMerge => OneWayMerge && Pick.Out == 0;
        internal HighwayPick Inlet => OneWayMerge || Pick?.Out > 0 ? Pick : EndPick;
        internal HighwayPick Outlet => Inlet == Pick ? EndPick : Pick;
        internal int MergeForward => OneWayMerge ? Pick.Out + Pick.In + EndPick.Out + EndPick.In : Inlet?.Out ?? 0;
        internal int MergeBack => OneWayMerge ? 0 : Outlet?.In ?? 0;
        internal int StemPart;
        internal double Bearing;

        private string PrepareMerge(EntityManager em, TerrainSystem terrain, HighwayCatalog catalog, out RoadPlan plan)
        {
            plan = null;
            First = Incoming = Returning = null;
            bool track = Pick.First.Rail;
            bool path = Pick.First.Path;
            if (!Pick.First.SameNetwork(EndPick.First)) return Pick.First.NextHint;
            if (Pick.First.Id == EndPick.First.Id) return "Choose open ends on two different sections.";
            bool sharedPaths = path && Pick.Out > 0 && Pick.In > 0 && EndPick.Out > 0 && EndPick.In > 0;
            if (!track && !sharedPaths && !OneWayMerge && ((Pick.Out > 0) == (EndPick.Out > 0) || Inlet.In != 0 || Outlet.Out != 0))
                return "Choose one end that leads into the merge and another that leads away.";
            int f = MergeForward, b = MergeBack;
            Incoming = catalog.Find(Inlet.First.Type);
            Returning = catalog.Find(Outlet.First.Type);
            First = path ? catalog.PathVariant(Inlet.First.Type, FirstChoice, merge: true) :
                track ? catalog.MergeTrack(Incoming, Returning, FirstChoice) :
                OneWayMerge && FirstChoice != 0 ? catalog.At(FirstChoice) :
                catalog.Variant(Inlet.First.Type, f, b, FirstChoice);
            if (path && (First == null || Incoming == null || Returning == null || !HighwayCatalog.Available(em, First.Prefab)))
                return "Choose unlocked paths for both sides and a two-way path for the merge.";
            if (First == null || !HighwayCatalog.Available(em, First.Prefab, track))
                return track ? "Choose an unlocked two-way track of the same kind." :
                    OneWayMerge ? $"Choose an unlocked one-way road with {f} lanes." :
                    $"Choose an unlocked two-way road with {f} lanes one way and {b} the other.";
            if (Incoming == null || Returning == null || !track && !OneWayMerge && (Incoming.Lanes != f || Returning.Lanes != b))
                return track ? "Choose two available tracks." : "Choose two available one-way roads.";
            if (Run <= 0) return "Increase the length of the merged section.";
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
            bool pairedTracks = track && (Incoming.Back > 0 || Returning.Back > 0);
            bool sharedBed = pairedTracks && First.Offsets.Length < Incoming.Offsets.Length + Returning.Offsets.Length;
            if (sharedBed)
            {
                // Fewer lines than the two arms together. Let the game
                // form switches where the two centrelines meet.
                FirstOffset = SecondOffset = 0;
            }
            else if (OneWayMerge || pairedTracks)
            {
                // Assign the approaches to the two outside lane groups by
                // their physical order, independent of the click order.
                var right = MathUtils.Right(Inlet.Direction + Outlet.Direction);
                bool firstRight = math.dot(Inlet.Position.xz - Outlet.Position.xz, right) > 0;
                double Shift(HighwayCatalog.Entry arm, bool side, bool returning) => track ?
                    First.OuterTrack(side, First.Reverse) - arm.OuterTrack(side, arm.Reverse != returning) :
                    (ReverseMerge ? -1 : 1) *
                    (ParallelFork.OutsideLane(First.DrivingOffsets, side != ReverseMerge) -
                     ParallelFork.OutsideLane(arm.DrivingOffsets, side != ReverseMerge));
                FirstOffset = Shift(Incoming, firstRight, false);
                SecondOffset = Shift(Returning, !firstRight, true);
            }
            else
            {
                FirstOffset = Mean(First.DrivingOffsets) - Mean(Incoming.DrivingOffsets);
                SecondOffset = Mean(Returning.DrivingOffsets) -
                    Mean(First.Reverse ? First.ForwardOffsets : First.BackwardOffsets);
            }
            if (!MergeSolver.TryCreate(End(Inlet), End(Outlet), FirstOffset, SecondOffset, Taper, Run, Across,
                Bearing, Grade, ByHeight ? Rise : (double?)null, out var merge, Eased, clearJunction: !Anarchy || track || path,
                sharedTrack: path || sharedBed || track && First.Offsets.Length == 1))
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
                if (path.FoldsInsideEdge(road.Width))
                    return "The inside edge folds back. Lengthen the merge or reduce the side offset.";
                if (!NativeFit.TryFitWithFallback(path, out var fit, NativeFit.PreferredSpan(road.Width)))
                    return "Lengthen the merge to ease the bend.";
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
            string problem = Add(Path, Incoming, Inlet, ReverseMerge);
            if (problem != null) return problem;
            SecondPart = courses.Count;
            problem = Add(Other, Returning, Outlet, !OneWayMerge || ReverseMerge);
            if (problem != null) return problem;
            StemPart = courses.Count;
            problem = Add(Stem, First, null, ReverseMerge);
            if (problem != null) return problem;
            if (courses.Count > NativeFit.MaxSegments) return "Choose a shorter merge.";
            plan = new RoadPlan(First.Prefab, courses.ToArray(), types: types.ToArray())
                { Design = this, BuildType = First };
            return OneWayMerge ? "Checking both approaches…" : "Checking both directions…";
        }
    }
}
