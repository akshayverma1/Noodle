// Standalone RoadCheck.dll. Requires Noodle to be absent unless a release
// integration check is explicitly requested. Only the optional BuildLoop
// test creates roads, and only in the disposable in-memory copy.
using System;
using System.IO;
using System.Threading.Tasks;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Modding;
using Game.Net;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed class CheckMod : IMod
    {
        internal static readonly ILog Log = LogManager.GetLogger("RoadCheck");

        internal static bool Requested()
        {
            var args = Environment.GetCommandLineArgs();
            var config = GameManager.instance.configuration;
            return config.disableModding && !config.disableCodeModding
                && Array.IndexOf(args, "--startGame=0de682325fee4145d8f6b476abc1b49f") >= 0
                && Array.IndexOf(args, "--noodleCheck") >= 0;
        }

        public void OnLoad(UpdateSystem updates)
        {
            if (Requested()) updates.UpdateAt<SaveCheck>(SystemUpdatePhase.UIUpdate);
        }

        public void OnDispose() { }
    }

    public sealed partial class SaveCheck : GameSystemBase
    {
        private enum Stage { Idle, Fresh, Loading, Reloaded, Driving, Previewing, Reviewing, Inspecting, Finished }
        private JunctionTraffic traffic;
        private LoopPreviewCheck previews;
        private Stage stage;
        private bool verificationFailed, expectFittedTracks;
        private int frames;
        private float deadline;
        private ILocalAssetDatabase scratch;
        private Task<bool> loading;
        private static bool WithRelease =>
            Array.IndexOf(Environment.GetCommandLineArgs(), "--noodleWithRelease") >= 0;
        private static bool BuildLoop =>
            Array.IndexOf(Environment.GetCommandLineArgs(), "--noodleBuildLoop") >= 0;

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (mode != GameMode.Game || !CheckMod.Requested()) return;
            if (stage == Stage.Idle && purpose == Purpose.NewGame) stage = Stage.Fresh;
            else if (stage == Stage.Loading && purpose == Purpose.LoadGame) stage = Stage.Reloaded;
            else return;
            frames = 0;
            deadline = UnityEngine.Time.realtimeSinceStartup + 120;
            World.GetExistingSystemManaged<AutoSaveSystem>().Enabled = false;
            World.GetExistingSystemManaged<SimulationSystem>().selectedSpeed = 0;
            CheckMod.Log.Info($"Verifier paused the disposable map ({purpose}).");
        }

        protected override void OnUpdate()
        {
            if (stage == Stage.Idle || stage == Stage.Finished) return;
            try
            {
                if (stage == Stage.Inspecting)
                {
                    if (UnityEngine.Time.realtimeSinceStartup > deadline)
                        Finish(verificationFailed ? "Release inspection ended with failures" : "PASS release inspection completed");
                    return;
                }
                if (UnityEngine.Time.realtimeSinceStartup > deadline)
                    throw new TimeoutException("Timed out during " + stage);
                if (loading != null && loading.IsCompleted && !loading.GetAwaiter().GetResult())
                    throw new InvalidOperationException("The game rejected the temporary copy.");
                var game = GameManager.instance;
                if (game.isGameLoading || game.gameMode != GameMode.Game) return;
                if (stage == Stage.Reviewing)
                {
                    if (traffic.Review.Complete(World, s => CheckMod.Log.Info(s))) InspectRelease(!verificationFailed);
                    return;
                }
                if (stage == Stage.Previewing)
                {
                    if (previews.Step()) InspectRelease(!verificationFailed);
                    return;
                }
                if (stage == Stage.Driving)
                {
                    if (traffic.Sample()) CompleteChecks();
                    return;
                }
                if (stage == Stage.Fresh && ++frames >= 40)
                {
                    CheckAssemblies();
                    var copy = ImportCopy();
                    stage = Stage.Loading;
                    loading = game.Load(GameMode.Game, Purpose.LoadGame, copy);
                }
                else if (stage == Stage.Reloaded && loading != null && loading.IsCompleted && ++frames >= 75)
                {
                    CheckAssemblies();
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--noodleDriveJunctions") >= 0)
                        traffic = new JunctionTraffic(this);
                    Verify();
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--noodleCheckRail") >= 0)
                    {
                        // A failure here must not skip the driving and bridge checks.
                        try { RailPathCheck.Verify(World, expectFittedTracks); }
                        catch (Exception ex)
                        {
                            verificationFailed = true;
                            CheckMod.Log.Warn("Check failed: " + ex);
                        }
                    }
                    if (traffic == null) CompleteChecks();
                    else
                    {
                        stage = Stage.Driving;
                        deadline = UnityEngine.Time.realtimeSinceStartup + 240;
                        traffic.Start();
                    }
                }
            }
            catch (Exception ex)
            {
                // Keep the remaining independent checks in the same launch.
                // "Check failed" in the log still fails the overall run.
                if (stage == Stage.Driving && WithRelease)
                {
                    CheckMod.Log.Warn("Check failed: " + ex);
                    World.GetExistingSystemManaged<SimulationSystem>().selectedSpeed = 0;
                    verificationFailed = true;
                    if (traffic?.RampCentre == null) InspectRelease(false);
                    else
                    {
                        try { CompleteChecks(); }
                        catch (Exception next) { Finish("Check failed: " + next); }
                    }
                }
                else if (stage == Stage.Previewing && WithRelease)
                {
                    CheckMod.Log.Warn("Check failed: " + ex);
                    verificationFailed = true;
                    try { previews?.Cancel(); InspectRelease(false); }
                    catch (Exception next) { Finish("Check failed: " + next); }
                }
                else Finish("Check failed: " + ex);
            }
        }

        private void CompleteChecks()
        {
            if (!WithRelease) Finish("PASS standalone reload without Noodle or Noodle.Core");
            else if (Array.IndexOf(Environment.GetCommandLineArgs(), "--noodlePreviewLoops") >= 0)
            {
                stage = Stage.Previewing;
                deadline = UnityEngine.Time.realtimeSinceStartup + 180;
                previews = new LoopPreviewCheck(this, traffic.RampCentre ??
                    throw new InvalidOperationException("A combined test with a left exit is required."), BuildLoop);
            }
            else InspectRelease(!verificationFailed);
        }

        private static void CheckAssemblies()
        {
            int mods = 0, cores = 0;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = assembly.GetName().Name;
                if (string.Equals(name, "Noodle", StringComparison.OrdinalIgnoreCase))
                {
                    if (assembly.GetType("Noodle.Mod.MapSmokeTest") != null)
                        throw new InvalidOperationException("A test build was loaded instead of the release.");
                    ++mods;
                }
                if (string.Equals(name, "Noodle.Core", StringComparison.OrdinalIgnoreCase)) ++cores;
            }
            int expected = WithRelease ? 1 : 0;
            if (mods != expected || cores != expected)
                throw new InvalidOperationException($"Expected {expected} Noodle pair, found {mods} mods and {cores} cores");
        }

        private void InspectRelease(bool verified = true)
        {
            if (stage != Stage.Reviewing && traffic != null &&
                Array.IndexOf(Environment.GetCommandLineArgs(), "--noodleReviewRoads") >= 0)
            {
                stage = Stage.Reviewing;
                deadline = UnityEngine.Time.realtimeSinceStartup + 150;
                return;
            }
            if (verified) CheckMod.Log.Info("PASS release reload with the normal Noodle and Core pair");
            int seconds = 0;
            foreach (var arg in Environment.GetCommandLineArgs())
                if (arg.StartsWith("--noodleSeconds=", StringComparison.Ordinal))
                    int.TryParse(arg.Substring(arg.IndexOf('=') + 1), out seconds);
            if (seconds <= 0 || seconds > 1800)
            {
                Finish(verified ? "PASS release inspection completed" : "Release inspection ended with failures");
                return;
            }
            // Inspect the actual lane continuation with all guides off.
            // Older test maps used the 92 m approach at the lane gain.
            var cameras = World.GetExistingSystemManaged<Game.Rendering.CameraUpdateSystem>();
            var camera = cameras.gamePlayController;
            void Focus(float3 aim, float zoom)
            {
                if (cameras.activeCamera != null)
                {
                    var forward = cameras.activeCamera.transform.forward;
                    aim -= math.normalizesafe(new float3(forward.x, 0, forward.z)) * (.14f * zoom);
                }
                camera.pivot = aim;
                camera.zoom = zoom;
            }
            if (traffic?.RampCentre is float3 ramp)
            {
                if (BuildLoop) Focus(ramp + new float3(50, 0, 70), 392);
                else Focus(ramp, 268);
            }
            else
            {
                using (var roads = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Edge>(),
                    ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Curve>(),
                    ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>()))
                using (var curves = roads.ToComponentDataArray<Curve>(Allocator.Temp))
                foreach (var road in curves)
                {
                    var c = road.m_Bezier;
                    if (math.distance(c.d - c.a, new float3(92, 0, 0)) > .02f) continue;
                    Focus(c.d + new float3(145, 0, 55), 238);
                    break;
                }
            }
            stage = Stage.Inspecting;
            deadline = UnityEngine.Time.realtimeSinceStartup + seconds;
            CheckMod.Log.Info("Ready to inspect the release in the scratch city");
        }

        private SaveGameData ImportCopy()
        {
            const string prefix = "NoodleSmoke-";
            string path = Environment.GetEnvironmentVariable("NOODLE_TEST_COPY");
            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)
                || Path.GetFileName(path) != "TestCity.bin")
                throw new InvalidOperationException("Missing absolute TestCity.bin path.");
            var file = new FileInfo(path);
            string directory = file.Directory.Name;
            if (!directory.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParse(directory.Substring(prefix.Length), out _) || !file.Exists || file.Length == 0)
                throw new InvalidOperationException("Expected a NoodleSmoke test copy.");

            scratch = AssetDatabase.GetTransient(0);
            var copy = scratch.AddAsset<SaveGameData>(AssetDataPath.Create("RoadCheckTest"));
            using (var source = file.OpenRead())
            using (var target = copy.GetWriteStream())
                source.CopyTo(target);
            if (copy.GetAsyncReadDescriptor() == AsyncReadDescriptor.Invalid)
                throw new InvalidOperationException("Transient copy has no read descriptor.");
            CheckMod.Log.Info($"Imported {file.Length} bytes into a transient database.");
            return copy;
        }

        private void Verify()
        {
            if (RouteArchive.Verify(Environment.GetEnvironmentVariable("NOODLE_TEST_COPY"),
                World, message => CheckMod.Log.Info(message),
                (first, last, pair, twoWay, scenario, chain) =>
                {
                    if (scenario == "spiral-source" || scenario == "spiral-copy") expectFittedTracks = true;
                    traffic?.Consider(first, last, pair, twoWay, scenario, chain);
                })) return;
            // Older, pre-archive scratch copies used a single fixed layout.
            var exitA = new float3(-100, 443.734f, -1456.609f);
            var entryB = new float3(100, 443.734f, -1396.609f);
            Entity a = Entity.Null, b = Entity.Null;
            using (var roads = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Edge>(),
                ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Curve>(),
                ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>()))
            using (var edges = roads.ToEntityArray(Allocator.Temp))
            {
                foreach (var edge in edges)
                {
                    var c = EntityManager.GetComponentData<Curve>(edge).m_Bezier;
                    if (math.distance(c.d, exitA) <= .25f) a = edge;
                    if (math.distance(c.a, entryB) <= .25f) b = edge;
                }
            }
            if (a == Entity.Null || b == Entity.Null)
                throw new InvalidOperationException("Cannot find the two test approaches.");
            var chain = RouteProbe.Chain(EntityManager, a, b);
            if (chain.Count != 13) // Seven roads alternating with six junction nodes.
                throw new InvalidOperationException($"Expected five connector pieces, got {(chain.Count + 1) / 2 - 2}.");
            for (int i = 0; i < chain.Count; i += 2)
            {
                int starts = 0, ends = 0;
                foreach (var sub in EntityManager.GetBuffer<SubLane>(chain[i], true))
                {
                    Entity e = sub.m_SubLane;
                    if (!EntityManager.HasComponent<EdgeLane>(e) || !EntityManager.HasComponent<CarLane>(e)
                        || EntityManager.HasComponent<MasterLane>(e) || EntityManager.HasComponent<SecondaryLane>(e)
                        || (sub.m_PathMethods & Game.Pathfind.PathMethod.Road) == 0
                        || (EntityManager.GetComponentData<CarLane>(e).m_Flags & CarLaneFlags.SideConnection) != 0)
                        continue;
                    var d = EntityManager.GetComponentData<EdgeLane>(e).m_EdgeDelta;
                    if (math.any(d == 0f)) ++starts;
                    if (math.any(d == 1f)) ++ends;
                }
                if (starts != 3 || ends != 3)
                    throw new InvalidOperationException($"Edge {chain[i].Index} has {starts}/{ends} car lanes.");
            }
            if (!RouteProbe.Check(EntityManager, a, b, out string route))
                throw new InvalidOperationException(route);
            CheckMod.Log.Info(route);
            if (!PathProbe.Check(World, a, b, out string path))
                throw new InvalidOperationException(path);
            CheckMod.Log.Info(path);
        }

        private void Finish(string message)
        {
            stage = Stage.Finished;
            if (message.StartsWith("PASS ", StringComparison.Ordinal)) CheckMod.Log.Info(message);
            else CheckMod.Log.Warn(message);
            // Keep the backing storage alive until any in-flight load has finished.
            if (loading == null || loading.IsCompleted)
            {
                scratch?.Dispose();
                scratch = null;
            }
            GameManager.QuitGame();
        }

        protected override void OnDestroy()
        {
            scratch?.Dispose();
            base.OnDestroy();
        }
    }
}
