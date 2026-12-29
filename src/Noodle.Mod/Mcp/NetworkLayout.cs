using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        // Free-standing routes share junction coordinates, a native preview, cost
        // and Apply. A geometric crossing alone doesn't request a junction.
        private RoadPlan MakeLayout(JObject op, JObject result)
        {
            var courses = new List<NetCourse>();
            var types = new List<Entity>();
            var data = terrain.GetHeightData(true);
            if ((string)op["kind"] == "charlotte")
            {
                foreach (int n in new[] { 1, 2, 4 })
                    if (Highways.Stock(n) == null) throw new InvalidOperationException($"Unlock the {n}-lane highway first.");
                var centre = Ground(op["center"]);
                var rotation = float2x2.Rotate(math.radians((float)op["yaw"]));
                float scale = (float)op["scale"], deck = (float)op["deck"];
                float3 Project(float3 p)
                {
                    var q = centre;
                    q.xz += math.mul(rotation, new float2(config.leftHandTraffic ? -p.x : p.x, p.z) * scale);
                    q.y = TerrainUtils.SampleHeight(ref data, q) + p.y * (deck / 11);
                    return q;
                }
                Turbine.Fit(float3.zero, Highways, (lanes, c, start, end) =>
                {
                    var type = Highways.Stock(lanes);
                    var curve = new Bezier4x3(Project(c.a), Project(c.b), Project(c.c), Project(c.d));
                    var course = RoadPlan.Course(curve, Entity.Null, Entity.Null, 0, 1);
                    ElevationProfile.SetOffsets(ref data, ref course,
                        EntityManager.GetComponentData<NetGeometryData>(type.Prefab).m_ElevationLimit);
                    RoadPlan.SetJunctions(ref course, Project(start), Project(end));
                    types.Add(type.Prefab);
                    courses.Add(course);
                }, reach: (double?)op["length"] / (2 * scale) ?? Turbine.Reach);
            }
            if (op["routes"] != null)
            {
                var routes = new List<(DrawSession draft, HighwayCatalog.Entry type)>();
                foreach (JObject part in op["routes"])
                {
                    var type = Network((string)part["network"]);
                    var draft = new DrawSession { Intersections = false, Eased = Draft.Eased };
                    SetDrawOptions(draft, part);
                    foreach (var p in part["points"])
                        AddStation(draft, new DrawPoint(Ground(p)), p);
                    routes.Add((draft, type));
                }
                if (op["connectWithin"] != null)
                    result["connections"] = JoinApproaches(routes, (float)op["connectWithin"]);
                foreach (var (draft, type) in routes)
                {
                    SolveDraw(draft);
                    string reason = DrawPlan.Prepare(EntityManager, terrain, draft, type, out var route);
                    if (route == null) throw new InvalidOperationException(reason);
                    foreach (var span in route.Courses)
                    {
                        var course = span;
                        RoadPlan.SetJunctions(ref course, span.m_Curve.a, span.m_Curve.d);
                        types.Add(type.Prefab);
                        courses.Add(course);
                    }
                }
            }
            result["courses"] = courses.Count;
            return new RoadPlan(types[0], courses.ToArray(), types: types.ToArray()) { Layout = true };
        }
    }
}
