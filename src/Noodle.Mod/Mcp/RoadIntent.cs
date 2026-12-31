using System;
using System.Globalization;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // Translate gestures, not control handles. The live tools still choose lanes,
    // fit horizontal and vertical profiles, split hosts and preserve upgrades.
    public sealed partial class ConnectTool
    {
        private HighwayCatalog.Entry Network(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (name == "path" && Highways.PavementPath != null) return Highways.PavementPath;
            if (name.StartsWith("highway-") && int.TryParse(name.Substring(8), out var lanes) &&
                Highways.Stock(lanes) is HighwayCatalog.Entry stock) return stock;
            foreach (var r in Highways.Entries)
                if (r.PrefabName == name || r.Name == name) return r;
            throw new InvalidOperationException($"Network '{name}' is unavailable. Check the catalog.");
        }

        private (HighwaySection road, float t, float3 hit) LocateAnchor(JToken point)
        {
            if (point["edge"] != null)
            {
                var road = HighwaySection.Read(EntityManager, Resolve((string)point["edge"]), true);
                if (road == null) throw new InvalidOperationException("This is not an editable road, track or path.");
                float t = (float)point["t"];
                return (road, t, MathUtils.Position(road.Axis, t));
            }
            var at = Ground(point);
            at.y += (float?)point["offset"] ?? 0;
            var type = Network((string)point["on"]);
            float best = (float?)point["within"] ?? 12;
            HighwaySection nearest = null;
            float station = 0;
            using var ids = networks.ToEntityArray(Allocator.Temp);
            foreach (var id in ids)
            {
                if (type != null && EntityManager.GetComponentData<PrefabRef>(id).m_Prefab != type.Prefab) continue;
                var curve = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                if (MathUtils.Distance(curve.xz, at.xz, out float u) > best) continue;
                float distance = math.distance(at, MathUtils.Position(curve, u));
                if (distance > best) continue;
                var candidate = HighwaySection.Read(EntityManager, id, true);
                if (candidate == null) continue;
                nearest = candidate;
                station = u;
                best = distance;
            }
            if (nearest == null) throw new InvalidOperationException($"No matching network near {at.x:F1}, {at.z:F1}.");
            return (nearest, station, MathUtils.Position(nearest.Axis, station));
        }

        private static void AddStation(DrawSession draft, DrawPoint point, JToken station)
        {
            // Explicit elevations describe a profile through the supplied
            // stations. A level deck must not dip with the riverbed below it.
            if (draft.Review && draft.Last.Attached) draft.Resume(draft.Count - 1);
            if (station["y"] != null) draft.FollowTerrain = false;
            draft.Height = (double?)station["y"] - point.At.y ?? (double?)station["offset"] ?? 0;
            if (!draft.Add(point, (bool?)station["straight"] ?? false))
                throw new InvalidOperationException($"Draw could not place point {draft.Count + 1}.");
        }

        private static void SetDrawOptions(DrawSession draft, JObject op)
        {
            draft.FollowTerrain = (string)op["profile"] != "smooth";
            draft.QuayLeft = op["quay"] == null ? (bool?)null : (string)op["quay"] == "left";
        }

        private void ConfigureIntent(JObject op, JObject step)
        {
            string kind = (string)op["kind"];
            var mode = kind == "ramp" ? WorkMode.Split : ToolMode(kind) ?? WorkMode.Connect;
            ClearDraft(mode);
            if (kind == "supernode" || kind == "separate")
            {
                if (kind == "separate")
                {
                    ClearDraft(WorkMode.SuperNode);
                    Design.Junction.Separate = true;
                    Design.Junction.Nodes.Add(Resolve((string)op["node"]));
                    Design.Junction.Gap = (float?)op["gap"] ?? 12;
                    if (op["arms"] != null)
                        foreach (string edge in op["arms"]) Design.Junction.Arms.Add(Resolve(edge));
                }
                else
                {
                    Design.Junction.Separate = false;
                    Design.Junction.Level = (bool?)op["level"] == true;
                    foreach (string node in op["nodes"])
                    {
                        var id = Resolve(node);
                        if (!Design.Junction.Nodes.Contains(id)) Design.Junction.Nodes.Add(id);
                    }
                    if (Design.Junction.Nodes.Count < 2) throw new InvalidOperationException("Pick at least two distinct nodes.");
                }
                return;
            }
            if (kind == "remove" || kind == "model")
            {
                layout = kind == "model" ? PrepareModel(op, step) : PrepareRemoval(op, step);
                return;
            }
            if (kind == "bundle")
            {
                layout = MakeLayout(op, step);
                return;
            }
            var type = Network((string)op["network"]);
            if (Drawing)
            {
                drawChoice = type?.Prefab ?? Entity.Null;
                Draft.Intersections = (bool?)op["junctions"] ?? true;
                SetDrawOptions(Draft, op);
                foreach (var p in op["points"])
                {
                    DrawPoint point;
                    if (p["edge"] != null || p["on"] != null)
                    {
                        var (road, t, hit) = LocateAnchor(p);
                        bool end = t > .5f;
                        var node = end ? road.Ends.m_End : road.Ends.m_Start;
                        bool near = DrawPoint.NearNode(road.Axis, hit, end);
                        int degree = near ? HighwaySection.Degree(EntityManager, node) : 0;
                        if (near) hit = EntityManager.GetComponentData<Node>(node).m_Position;
                        point = new DrawPoint(hit, road, near && end, station: degree == 1 ? (float?)null :
                            near ? end ? 1 : 0 : t, degree: degree);
                    }
                    else point = new DrawPoint(Ground(p));
                    AddStation(Draft, point, p);
                }
                if ((bool?)op["closed"] == true)
                {
                    Draft.Edit("closeRoad");
                    if (!Draft.Closed) throw new InvalidOperationException("The route could not close.");
                }
                if (op["reverse"] != null) Draft.Edit((bool)op["reverse"] ? "reverse" : "forward");
                Draft.Edit("finish");
                return;
            }
            void Pick(JToken anchor, bool first)
            {
                var (road, _, hit) = LocateAnchor(anchor);
                if (mode == WorkMode.Connect)
                {
                    if (!HighwayLanes.TryPick(EntityManager, road.Id, hit, out var lanes, out var reason,
                        first, config.leftHandTraffic)) throw new InvalidOperationException(reason);
                    Session.Pick(lanes);
                }
                else
                {
                    if (!HighwayPick.TryPick(EntityManager, road.Id, hit, mode, config.leftHandTraffic,
                        out var pick, out var reason, Design.Entry)) throw new InvalidOperationException(reason);
                    PickNetwork(pick);
                }
            }
            if (mode == WorkMode.Split && (bool?)op["entry"] == true) Design.Edit("entry", Highways);
            Pick(op["from"], true);
            if (mode == WorkMode.Split && op["followTo"] != null)
            {
                Design.Edit("followRoad", Highways);
                var (guide, _, hit) = LocateAnchor(op["followTo"]);
                if (!Design.TryFollowPoint(EntityManager, guide.Id, hit, false, out var point, out var reason))
                    throw new InvalidOperationException(reason);
                PickNetwork(point);
            }
            else if (Design.Pair || mode == WorkMode.Connect) Pick(op["to"], false);
            void Values(Action<string> edit, params string[] keys)
            {
                foreach (string key in keys)
                    if (op[key] != null) edit("set-" + key + ":" +
                        ((double)op[key]).ToString("0.########", CultureInfo.InvariantCulture));
            }
            if (mode == WorkMode.Connect)
            {
                if (Session.B == null) throw new InvalidOperationException(FirstReason(Session.Error));
                if (type != null)
                {
                    ChooseConnector(type);
                    if (Connector?.Prefab != type.Prefab) throw new InvalidOperationException("Choose a matching connector type.");
                }
                if (kind == "loop")
                {
                    Session.Edit("loop");
                    if (op["side"] != null) Session.Edit((string)op["side"]);
                    if (op["crossing"] != null) Session.Edit((string)op["crossing"]);
                    if (op["slide"] != null) Session.Edit((bool)op["slide"] ? "slide" : "fixed");
                    if (op["center"] != null) Session.MoveCentre((double)op["center"]["x"], -(double)op["center"]["z"]);
                }
                else if (kind == "connect" && (op["shape"] != null || op["bend"] != null || op["bendAlong"] != null))
                    Session.Edit((string)op["shape"] ?? "curve");
                else if (kind != "connect") throw new InvalidOperationException("Unknown network intent.");
                if ((bool?)op["keepLanes"] == true) Session.Balance(0);
                Values(s => Session.Edit(s), "a", "b", "angle", "bend", "bendAlong", "rise", "grade", "clearance", "radius");
                // Resolve the default for both contacts before overriding
                // either one, just as when clicking one control in the UI.
                if ((op["balanceA"] != null || op["balanceB"] != null) && Connector?.Road == true)
                {
                    var build = Connector;
                    RoadPlan.BalanceLanes(EntityManager, Session, Highways, build);
                    void Adjust(string end, HighwayLanes source)
                    {
                        var action = (string)op["balance" + end];
                        if (action == null || action == "auto" || !source.CanChangeLanes) return;
                        int delta = action == "add" ? build.Lanes : action == "remove" ?
                            -Math.Min(source.Count - 1, build.Lanes) : 0;
                        Session.Edit("set-change" + end + ":" + delta);
                    }
                    Adjust("A", Session.A);
                    Adjust("B", Session.B);
                }
                return;
            }
            if (Design.Pick == null || Design.AwaitingEnd) throw new InvalidOperationException(FirstReason(Design.Message));
            void Edit(string command) => Design.Edit(command, Highways);
            if (op["side"] != null) Edit((string)op["side"]);
            if (op["balance"] != null) Edit("ramp-" + (string)op["balance"]);
            if (mode == WorkMode.Slope)
            {
                // The panel normally has a frame between picking B and setting
                // crest controls. Measure the selected run before applying them.
                string reason = Design.Prepare(EntityManager, terrain, Highways, out _);
                if (Design.Slope == null) throw new InvalidOperationException(reason);
                Edit("slope-" + (string)op["profile"]);
                Values(Edit, "peak", "deck", "easeIn", "easeOut");
            }
            if ((bool?)op["reverse"] == true) Edit("copyOpposite");
            Values(Edit, "lanes", "taper", "run", "gap", "rampAngle", "bend", "rise", "grade", "smoothing",
                "along", "across", "height", "stiffness", "reach", "refit");
            if (type != null) Edit("set-" + (mode == WorkMode.Split ? "secondRoad:" : "firstRoad:") + type.Index);
            if (mode == WorkMode.Split && !Design.Pick.First.Rail && !Design.Pick.First.Path &&
                (bool?)op["separateBarriers"] is bool separate)
            {
                Design.SeparateBarriers = separate;
                if (separate) step["fork"] = "Separated the deck edges as requested.";
            }
        }
    }
}
