// Optional tests of the ordinary release on a reloaded, disposable city.
// Keep the reader independent of the mod so it can also check a city when
// both Noodle assemblies are absent. An explicit BuildLoop test runs
// after all preview and cancellation checks, on the transient copy only.
using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed class LoopPreviewCheck
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly SaveCheck check;
        private EntityManager Manager => check.EntityManager;
        private readonly object tool, session;
        private readonly MethodInfo command, pick, resolve;
        private readonly float3 centre;
        private readonly Dictionary<Entity, Curve> originals = new Dictionary<Entity, Curve>();
        private readonly int balance;
        private readonly bool construct;
        private Entity from, to;
        private int price, count;
        private int frame, row, ready;
        private bool traced, filledSpan, recoveredDeck;
        private readonly TestAnarchy globalAnarchy;
        private readonly PropertyInfo settingSlot;
        private readonly object playerSettings, limits;
        private int gradeStep;
        private double radiusA, radiusB;

        // Hold the same two picks while changing radius and deck order. An
        // unrelated highway runs under one approach in the saved example.
        private static readonly string[] Edits = {
            "loop over", "set-radius:0", "radius-", "autoRadius",
            "under", "set-clearance:7.5", "set-clearance:8.25", "set-clearance:8.75", "set-clearance:10", "set-clearance:14", "set-clearance:16",
            "set-clearance:12 set-radius:0", "set-radius:25", "set-radius:40", "set-radius:53",
            "set-radius:65", "set-radius:80", "autoRadius set-rise:1", "set-rise:2", "set-rise:4",
            "set-rise:8", "set-grade:0 slide", "fixed", "set-grade:0 left", "over", "right", "under", "over",
            "approachA+", "approachB+", "centreAuto"
        };

        private static T Read<T>(object target, string name) =>
            (T)target.GetType().GetProperty(name, Instance).GetValue(target);
        private int Money => Manager.GetComponentData<Game.City.PlayerMoney>(
            check.World.GetExistingSystemManaged<CitySystem>().City).money;

        internal LoopPreviewCheck(SaveCheck owner, float3 rampCentre, bool build)
        {
            check = owner;
            construct = build;
            centre = rampCentre;
            balance = Money;
            using (var query = Manager.CreateEntityQuery(ComponentType.ReadOnly<Road>(),
                ComponentType.ReadOnly<Curve>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>()))
            using (var list = query.ToEntityArray(Allocator.Temp))
                foreach (var e in list) originals.Add(e, Manager.GetComponentData<Curve>(e));
            foreach (var candidate in check.World.Systems)
                if (candidate.GetType().FullName == "Noodle.Mod.ConnectTool") tool = candidate;
            if (tool == null) throw new InvalidOperationException("Release Connect tool is missing.");
            var type = tool.GetType();
            session = type.GetField("Session", Instance).GetValue(tool);
            command = type.GetMethod("Command", Instance);
            pick = session.GetType().GetMethod("Pick", Instance);
            resolve = type.Assembly.GetType("Noodle.Mod.HighwayLanes", true)
                .GetMethod("TryPick", BindingFlags.Static | BindingFlags.NonPublic);
            // The stress cases intentionally exceed road design grades.
            // Replace only the tool's settings reference for this test.
            // The asset database retains the player's untouched instance.
            settingSlot = type.Assembly.GetType("Noodle.Mod.Mod", true).GetProperty("Settings",
                BindingFlags.Static | BindingFlags.NonPublic);
            playerSettings = settingSlot.GetValue(null);
            limits = typeof(object).GetMethod("MemberwiseClone", Instance).Invoke(playerSettings, null);
            limits.GetType().GetMethod("SetDefaults", Instance).Invoke(limits, null);
            if (Read<bool>(limits, "UseGradeLimits") || !Read<bool>(limits, "LimitRoads") || !Read<bool>(limits, "LimitRail") ||
                Read<float>(limits, "RoadGrade") != 6f || Read<float>(limits, "RailGrade") != 1.5f)
                throw new InvalidOperationException("Missing road or rail defaults.");
            settingSlot.SetValue(null, limits);
            globalAnarchy = new TestAnarchy(check.World);
            globalAnarchy.Set(true);
            Send("open");
            if (Read<bool>(tool, "Active") || !Read<bool>(tool, "ToolbarOnly"))
                throw new InvalidOperationException("The toolbar started a map tool.");
            Send("move");
            Send("spiral+");
            Send("set-angle:89.5");
            Send("angle+");
            if (Read<int>(session, "Spiral") != 40 || Read<int>(limits, "SpiralLength") != 40 ||
                Read<double>(session, "Angle") != 89.99 || Read<float>(limits, "RampAngle") != 89.99f)
                throw new InvalidOperationException("Spiral or ramp angle step differs from the session controls.");
            Send("spiral-");
            Send("angle-");
            if (Read<int>(session, "Spiral") != 35 || Read<double>(session, "Angle") != 89.5)
                throw new InvalidOperationException("Reverse setting step missed its grid.");
            CheckMod.Log.Info("PASS settings spiral 39 to 40 to 35 and angle 89.5 to 89.99 to 89.5");
            Send("set-angle:4.5");
            Send("set-transition:31");
            Send("set-spiral:53");
            Send("g3");
            Send("parallel");
            Send("set-reach:135");
            Send("reach+");
            if (Read<float>(limits, "MoveReach") != 140) throw new InvalidOperationException("Move reach missed the 10 m grid.");
            Send("set-reach:0");
            if (Read<bool>(limits, "FullStretch")) throw new InvalidOperationException("Zero selected full stretch.");
            Send("reachFull");
            if (!Read<bool>(limits, "FullStretch") || Read<float>(limits, "MoveReach") != 0)
                throw new InvalidOperationException("Missing full stretch setting.");
            Send("reach-");
            if (Read<bool>(limits, "FullStretch") || Read<float>(limits, "MoveReach") != 140)
                throw new InvalidOperationException("Leaving full stretch lost the previous manual reach.");
            Send("gradeLimits");
            Send("connect");
            var design = type.GetField("Design", Instance).GetValue(tool);
            if (!Read<bool>(limits, "UseGradeLimits") || !Read<bool>(session, "Eased") ||
                Read<double>(session, "Angle") != 4.5 || Read<int>(session, "Transition") != 31 ||
                Read<int>(session, "Spiral") != 53 || (double)design.GetType().GetField("Reach", Instance).GetValue(design) != 140)
                throw new InvalidOperationException("Lost global settings across tools.");
            Send("settingsDefaults");
            if (Read<bool>(session, "Eased") || !Read<bool>(limits, "UseGradeLimits") ||
                Read<int>(session, "Transition") != 26 || Read<int>(session, "Spiral") != 39)
                throw new InvalidOperationException("Tool defaults changed grade settings or left an old preference.");
            CheckMod.Log.Info("PASS passive toolbar, global settings across tools and opt-in grade limits");
        }

        private void Send(string text) => command.Invoke(tool, new object[] { text });
        internal void Cancel()
        {
            RestoreSettings();
            if (Read<bool>(tool, "Active")) Send("cancel");
        }

        private void RestoreSettings()
        {
            globalAnarchy?.Restore();
            if (settingSlot.GetValue(null) != limits) return;
            tool.GetType().GetMethod("FlushSettings", Instance).Invoke(tool, null);
            settingSlot.SetValue(null, playerSettings);
        }

        private bool CheckLimit()
        {
            if (gradeStep++ == 0)
            {
                StartPreview();
                Send("set-maxRoad:4.5");
                Send("loop");
                Send("over");
                Send("set-grade:9");
                return false;
            }
            if (gradeStep == 2)
            {
                string status = Read<string>(tool, "BuildStatus");
                if (Read<bool>(tool, "CanBuild") || !Read<bool>(session, "Anarchy") ||
                    !Read<bool>(tool, "ExceedsGrade") || Read<double>(tool, "Steepest") < 8.9 ||
                    Read<float>(limits, "RailGrade") != 1.5f || !status.Contains("4.5%"))
                    throw new InvalidOperationException("Road limit ignored with Anarchy. " + status);
                CheckMod.Log.Info("Grade limit under Anarchy. " + status);
                Send("build");
                return false;
            }
            if (Money != balance || Read<object>(session, "B") == null ||
                Read<bool>(tool, "CanBuild") || !Read<bool>(tool, "ExceedsGrade"))
                throw new InvalidOperationException("Blocked grade consumed the picks or cost money.");
            CheckMod.Log.Info("PASS 4.5% road limit with Anarchy and separate 1.5% rail limit");
            Send("gradeLimits");
            Send("set-grade:0");
            return false;
        }

        private void Select(bool start)
        {
            var target = centre + (start ? new float3(-10, 0, -34) : new float3(10, 0, 34));
            foreach (var kv in originals)
            {
                var curve = kv.Value.m_Bezier;
                if (math.distance(start ? curve.d : curve.a, target) > .05f) continue;
                var args = new object[] { Manager, kv.Key, target, null, null, start, false, true };
                if (!(bool)resolve.Invoke(null, args)) throw new InvalidOperationException((string)args[4]);
                if (start) from = kv.Key;
                else to = kv.Key;
                pick.Invoke(session, new[] { args[3] });
                Send(start ? "set-a:2" : "set-b:2");
                return;
            }
            throw new InvalidOperationException("Missing open highway end at " + target);
        }

        private void Trace()
        {
            var em = Manager;
            var prefabs = check.World.GetExistingSystemManaged<PrefabSystem>();
            using (var query = em.CreateEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.Exclude<Deleted>()))
            using (var list = query.ToEntityArray(Allocator.Temp))
            foreach (var e in list)
            {
                var t = em.GetComponentData<Temp>(e);
                if (!em.HasComponent<Edge>(e) && !em.HasComponent<Node>(e)) continue;
                if ((t.m_Flags & (TempFlags.Delete | TempFlags.Replace | TempFlags.Combine | TempFlags.Cancel)) == 0 &&
                    (traced || !em.HasComponent<Edge>(e) && t.m_Original == Entity.Null)) continue;
                var label = em.HasComponent<PrefabRef>(e) ?
                    prefabs.GetPrefabName(em.GetComponentData<PrefabRef>(e).m_Prefab) : "Network";
                string at;
                if (em.HasComponent<Edge>(e))
                {
                    var ends = em.GetComponentData<Edge>(e);
                    var c = em.GetComponentData<Curve>(e).m_Bezier;
                    at = $"edge {ends.m_Start.Index} to {ends.m_End.Index}, {c.a} to {c.d}";
                }
                else at = "node " + em.GetComponentData<Node>(e).m_Position;
                CheckMod.Log.Info($"{label} {e.Index}, original {t.m_Original.Index}, {t.m_Flags}, {at}");
            }
            traced = true;
        }

        private void VerifyView(int index)
        {
            var show = Edits[index];
            var radius = Read<double>(session, "Radius");
            var low = Read<double>(session, "MinimumRadius");
            bool build = Read<bool>(tool, "CanBuild");
            string status = Read<string>(tool, "BuildStatus");
            CheckMod.Log.Info($"Loop preview {index + 1} [{show}], radius {radius:F2} m, limit {low:F2} m, " +
                $"build {build}, {status}");
            var path = Read<object>(session, "Path");
            var crossing = path == null ? null : Read<object>(path, "Crossing");
            var clearance = Read<double>(session, "Clearance");
            if (crossing == null)
                throw new InvalidOperationException($"Missing preview on {show}. Focus {UnityEngine.Application.isFocused}, " +
                    $"active {Read<bool>(tool, "Active")}, A {Read<object>(session, "A") != null}, " +
                    $"B {Read<object>(session, "B") != null}, {Read<string>(session, "Error")} {status}");
            if (index == 0 && clearance != 8.75 ||
                Math.Abs(Read<double>(crossing, "SecondLevel") - Read<double>(crossing, "FirstLevel") -
                    (Read<bool>(session, "Over") ? clearance : -clearance)) > .001)
                throw new InvalidOperationException($"Wrong deck levels on {show}. Expected {clearance}, " +
                    $"got {Read<double>(crossing, "FirstLevel")} and {Read<double>(crossing, "SecondLevel")}");
            if (index >= Edits.Length - 4)
            {
                double Bend(bool a) => (double)crossing.GetType().GetMethod("BendRadius", Instance)
                    .Invoke(crossing, new object[] { a });
                double a = Bend(true), b = Bend(false);
                if (index == Edits.Length - 4) { radiusA = a; radiusB = b; }
                if (a <= 0 || b <= 0 || Math.Abs(a - radiusA - (show.StartsWith("approach") ? 1 : 0)) > .001 ||
                    Math.Abs(b - radiusB - (show == "approachB+" ? 1 : 0)) > .001)
                    throw new InvalidOperationException($"Unexpected side bends after {show}. A {a}, B {b}.");
                CheckMod.Log.Info($"Outside bends after {show}. A {a:F2} m, B {b:F2} m");
            }
            if (show == "set-clearance:7.5")
            {
                if (!build || clearance != 7.5 || Read<bool>(tool, "NeedsReview"))
                    throw new InvalidOperationException("A filled preview must stay editable and buildable. " + status);
                CheckPreviewSpan(clearance, false);
                filledSpan = true;
                ++ready;
            }
            else if (build)
            {
                ++ready;
                if (show == "set-clearance:8.75")
                {
                    if (!filledSpan || clearance != 8.75 || Money != balance)
                        throw new InvalidOperationException("Lost the earlier preview or charged for it.");
                    CheckPreviewSpan(clearance, true);
                    recoveredDeck = true;
                }
            }
            else Trace();
            if (Read<object>(session, "Path") == null || Read<object>(tool, "Submitted") == null ||
                !Read<bool>(session, "Anarchy") ||
                Read<object>(session, "A") == null || Read<object>(session, "B") == null)
                throw new InvalidOperationException("Lost a pick or loop preview on " + show);
            if (!(low > 6 && radius >= low) ||
                index < 21 && Math.Abs(low - 7.01) > .001 ||
                (show.Contains("set-radius:0") || show == "radius-") && radius != low ||
                Read<bool>(session, "AutoRadius") && radius != 53)
                throw new InvalidOperationException($"Unexpected loop radius after {show}. Radius {radius:F2}, floor {low:F2}.");
        }

        private void StartPreview()
        {
            Send("curve");
            Select(true);
            Select(false);
            // Auto should match the narrower highway even for a loop.
            // The deck fixtures below use the 12 m wide two-lane highway.
            Send("road-0");
            Send("loop");
            var auto = Read<object>(tool, "Connector");
            int fewer = Math.Min(Read<int>(Read<object>(session, "A"), "Count"), Read<int>(Read<object>(session, "B"), "Count"));
            if (auto == null || (int)auto.GetType().GetField("Lanes", Instance).GetValue(auto) != fewer)
                throw new InvalidOperationException("Automatic loop did not match the narrower highway.");
            var roads = tool.GetType().GetField("Highways", Instance).GetValue(tool);
            Send("road-" + Read<int[]>(roads, "Standard")[1]);
        }

        internal bool Step()
        {
            if (++frame < 14) return false;
            frame = 0;
            if (gradeStep < 3) return CheckLimit();
            if (row > Edits.Length + 1) return BuildStep(row++ - Edits.Length - 2);
            if (row > 0 && row <= Edits.Length) VerifyView(row - 1);
            if (row < Edits.Length)
            {
                foreach (var edit in Edits[row++].Split(' ')) Send(edit);
                return false;
            }
            if (row++ == Edits.Length)
            {
                Send("back");
                if (Read<object>(session, "A") == null || Read<object>(session, "B") != null)
                    throw new InvalidOperationException("Back lost both picks.");
                Send("back");
                if (!Read<bool>(tool, "Active") || Read<object>(session, "A") != null)
                    throw new InvalidOperationException("Back closed the tool.");
                Send("cancel");
                return false;
            }
            if (!filledSpan || !recoveredDeck || ready != Edits.Length)
                throw new InvalidOperationException($"Expected {Edits.Length} buildable previews with a filled span and a bridge, got {ready}.");
            if (Read<bool>(tool, "Active") || Money != balance)
                throw new InvalidOperationException("Cancellation changed the balance or left the tool open.");
            using (var query = Manager.CreateEntityQuery(ComponentType.ReadOnly<Road>(),
                ComponentType.ReadOnly<Curve>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>()))
            using (var list = query.ToEntityArray(Allocator.Temp))
            {
                if (list.Length != originals.Count) throw new InvalidOperationException("Road count changed.");
                foreach (var e in list)
                    if (!originals.TryGetValue(e, out var before) ||
                        !Manager.GetComponentData<Curve>(e).m_Bezier.Equals(before.m_Bezier))
                        throw new InvalidOperationException("A road changed during a preview.");
            }
            CheckMod.Log.Info($"PASS {Edits.Length} release loop previews with both decks, {ready} buildable, including an embankment, " +
                $"back and cancel preserved {originals.Count} roads and balance {balance}");
            if (!construct) { RestoreSettings(); return true; }
            Send("open");
            Send("connect");
            return false;
        }

        private bool BuildStep(int step)
        {
            if (step == 0)
            {
                StartPreview();
                Send("loop");
                Send("set-clearance:8.75");
                Send("under");
                return false;
            }
            if (step == 1)
            {
                if (!Read<bool>(tool, "CanBuild") || Read<double>(session, "Radius") != 53 ||
                    Read<bool>(session, "Over") || !Read<bool>(session, "Anarchy") ||
                    Read<double>(session, "Clearance") != 8.75)
                    throw new InvalidOperationException("Under is unavailable at 53 m. " + Read<string>(tool, "BuildStatus"));
                price = Read<int>(tool, "BuildCost");
                var plan = Read<object>(tool, "Submitted");
                count = (int)plan.GetType().GetField("NativeCount", Instance).GetValue(plan);
                if (price <= 0 || count <= 0) throw new InvalidOperationException("Missing quote or section count.");
                CheckMod.Log.Info($"Testing Under at 53 m, {count} sections, quoted {price}");
                Send("build");
                return false;
            }
            if (step == 2) { Send("cancel"); return false; }
            if (step < 5) return false;
            VerifyBuild();
            RestoreSettings();
            return true;
        }

        private void CheckPreviewSpan(double expected, bool open)
        {
            var geometry = tool.GetType().GetField("geometry", Instance).GetValue(tool);
            var roads = (Entity[])geometry.GetType().GetField("Roads", Instance).GetValue(geometry);
            var spans = new ArraySegment<Entity>(roads, 0, Read<int>(geometry, "Count"));
            double height = MeasureSpan(spans, expected, open, true);
            CheckMod.Log.Info($"PASS {height:F2} m preview at crossing, open bridge {open}, {spans.Count} sections");
        }

        // Measure the actual new splines, excluding the two existing
        // approaches. An incidental crossing with another road has its
        // own separation in the UI. It cannot count as a loop.
        private double MeasureSpan(IReadOnlyList<Entity> spans, double expected, bool open, bool preview)
        {
            var points = new List<double3>();
            for (int i = 0; i < spans.Count; ++i)
            {
                var c = Manager.GetComponentData<Curve>(spans[i]).m_Bezier;
                for (int j = i == 0 ? 0 : 1; j <= 32; ++j)
                {
                    double t = j / 32.0, u = 1 - t;
                    points.Add((double3)c.a * (u * u * u) + (double3)c.b * (3 * u * u * t) +
                        (double3)c.c * (3 * u * t * t) + (double3)c.d * (t * t * t));
                }
            }
            double Cross(double2 a, double2 b) => a.x * b.y - a.y * b.x;
            int hits = 0;
            double gap = 0;
            for (int i = 1; i < points.Count; ++i)
            for (int j = i + 2; j < points.Count; ++j)
            {
                var a = points[i - 1];
                var b = points[j - 1];
                var d = points[i] - a;
                var e = points[j] - b;
                double det = Cross(d.xz, e.xz);
                if (Math.Abs(det) < 1e-10) continue;
                double u = Cross(b.xz - a.xz, e.xz) / det;
                double v = Cross(b.xz - a.xz, d.xz) / det;
                if (u < 0 || u >= 1 || v < 0 || v >= 1) continue;
                ++hits;
                gap = a.y + d.y * u - b.y - e.y * v;
                var upper = spans[(i - 1) / 32];
                var span = Manager.GetComponentData<Composition>(upper).m_Edge;
                var flags = Manager.GetComponentData<NetCompositionData>(span).m_Flags;
                bool elevated = (flags.m_General & CompositionFlags.General.Elevated) != 0;
                bool raised = ((flags.m_Left | flags.m_Right) & CompositionFlags.Side.Raised) != 0;
                if (open ? !elevated || raised : !raised || elevated)
                    throw new InvalidOperationException($"Wrong crossing, elevated {elevated}, raised {raised}, expected open {open}.");
                if (open) SupportProbe.Check(Manager, spans[(j - 1) / 32], (float3)(a + d * u),
                    preview, message => CheckMod.Log.Info(message));
            }
            if (hits != 1 || Math.Abs(gap - expected) > .01)
                throw new InvalidOperationException($"Expected one {expected} m underpass, found {hits}, separation {gap}");
            return gap;
        }

        private void VerifyBuild()
        {
            if (Money != balance - price) throw new InvalidOperationException($"Price mismatch {balance - Money} != {price}");
            var em = Manager;
            // Follow the new directed road. A shorter existing ramp connects
            // the opposite ends of the picks and wins an undirected BFS.
            var chain = new List<Entity> { from };
            var seen = new HashSet<Entity>();
            var link = from;
            int elevated = 0;
            for (int i = 0; i <= count; ++i)
            {
                var node = em.GetComponentData<Edge>(link).m_End;
                if (!seen.Add(node) || em.HasComponent<Fixed>(node))
                    throw new InvalidOperationException("Shared crossing node or persistent marker.");
                var edges = em.GetBuffer<ConnectedEdge>(node, true);
                if (edges.Length != 2) throw new InvalidOperationException("Unexpected junction on the new road.");
                link = edges[0].m_Edge == link ? edges[1].m_Edge : edges[0].m_Edge;
                if (em.GetComponentData<Edge>(link).m_Start != node || originals.ContainsKey(link) != (i == count))
                    throw new InvalidOperationException("Unexpected end on a loop section.");
                if (i < count)
                {
                    var part = em.GetComponentData<Composition>(link).m_Edge;
                    var flags = em.GetComponentData<NetCompositionData>(part).m_Flags.m_General;
                    if ((flags & CompositionFlags.General.Elevated) != 0) ++elevated;
                }
                chain.Add(node);
                chain.Add(link);
            }
            if (elevated == 0) throw new InvalidOperationException("Built a raised road without a bridge.");
            if (link != to) throw new InvalidOperationException("Loop did not reach the chosen road.");
            foreach (var kv in originals)
                if (!em.HasComponent<Curve>(kv.Key) || em.HasComponent<Deleted>(kv.Key) ||
                    !em.GetComponentData<Curve>(kv.Key).m_Bezier.Equals(kv.Value.m_Bezier))
                    throw new InvalidOperationException("The loop changed an existing road at " + kv.Value.m_Bezier.a);
            if (!RouteProbe.Check(em, from, to, out var lanes, corridor: chain))
                throw new InvalidOperationException(lanes);
            if (!PathProbe.Check(check.World, from, to, out var route, corridor: chain))
                throw new InvalidOperationException(route);
            var spans = new List<Entity>(count);
            for (int i = 2; i < chain.Count - 1; i += 2) spans.Add(chain[i]);
            double separation = MeasureSpan(spans, 8.75, true, false);
            CheckMod.Log.Info($"PASS built Under at 53 m, {separation:F3} m separation, {elevated} elevated, {count} new sections for {price}, " +
                $"preserved {originals.Count} original roads. {lanes} {route}");
        }
    }
}
