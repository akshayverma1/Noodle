using System;
using System.Collections.Generic;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Entities;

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
