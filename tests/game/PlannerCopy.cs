// Compiled only for the local Smoke configuration. Load a detached stream
// or verify its newly installed copy. Export only to create-new files in
// the disposable session. Never invoke the game's save-slot writer.
using System;
using System.IO;
using System.Collections.Generic;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Newtonsoft.Json.Linq;
using System.Threading.Tasks;
using Colossal.IO.AssetDatabase;
using Colossal.Serialization.Entities;
using Game;
using Game.SceneFlow;
using Game.Simulation;

namespace Noodle.Mod
{
    public sealed partial class PlannerCopy : GameSystemBase
    {
        private enum Phase { Idle, Start, Loading, Ready, Writing, Watching, Finished }
        private Phase phase;
        private string root, label;
        private ILocalAssetDatabase scratch;
        private Task<bool> loading;
        private Task writing;
        private SaveGameData target;
        private int frames;
        private float next;
        private TestAnarchy anarchy;
        private ConnectTool tool;
        internal static bool Requested()
        {
            var args = Environment.GetCommandLineArgs();
            return Array.IndexOf(args, "--noodlePlannerCopy") >= 0 &&
                Array.IndexOf(args, "--startGame=0de682325fee4145d8f6b476abc1b49f") >= 0 &&
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOODLE_COPY_SESSION"));
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (mode != GameMode.Game || !Requested()) return;
            if (phase == Phase.Idle && purpose == Purpose.NewGame)
            {
                root = Path.GetFullPath(Environment.GetEnvironmentVariable("NOODLE_COPY_SESSION"));
                var directory = new DirectoryInfo(root);
                if (!directory.Exists || (directory.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    !directory.Name.StartsWith("NoodleCopy-") ||
                    !Guid.TryParseExact(directory.Name.Substring(11), "N", out _) ||
                    directory.Parent.Name != "sessions") throw new Exception("Expected an isolated Noodle copy session.");
                tool = World.GetOrCreateSystemManaged<ConnectTool>();
                tool.PreparingTestMap = true;
                phase = Phase.Start;
            }
            else if (phase != Phase.Loading || purpose != Purpose.LoadGame)
            {
                phase = Phase.Finished;
                return;
            }
            World.GetExistingSystemManaged<AutoSaveSystem>().Enabled = false;
            World.GetExistingSystemManaged<SimulationSystem>().selectedSpeed = 0;
            frames = 0;
            Mod.Log.Info($"Copy session paused ({purpose}). Autosave suspended for this process.");
        }

        private string FileAt(string name) => Path.Combine(root,name);
        private void LoadCopy(string name)
        {
            tool.PreparingTestMap = true;
            if (name == "input" && File.Exists(FileAt("verify.id")))
            {
                var id = Colossal.Hash128.Parse(File.ReadAllText(FileAt("verify.id")));
                if (!AssetDatabase.global.TryGetAsset(id, out var asset) || !(asset is Game.Assets.SaveGameMetadata))
                    throw new Exception("The game did not index the installed copy.");
                Mod.Log.Info("Loading the installed copy by its metadata.");
                phase = Phase.Loading;
                loading = GameManager.instance.Load(GameMode.Game, Purpose.LoadGame, asset);
                return;
            }
            var source = scratch.AddAsset<SaveGameData>(AssetDataPath.Create("Copy"+Guid.NewGuid().ToString("N")));
            using (var input = File.OpenRead(FileAt(name+".bin")))
            using (var output = source.GetWriteStream()) input.CopyTo(output);
            phase = Phase.Loading;
            loading = GameManager.instance.Load(GameMode.Game, Purpose.LoadGame, source);
        }

        private sealed class Trip
        {
            internal bool Rail;
            internal float3 Start;
            internal float Farthest;
            internal readonly List<Entity> Sections = new List<Entity>();
        }

        private readonly HashSet<Entity> observed = new HashSet<Entity>();
        private readonly Dictionary<Entity, Trip> trips = new Dictionary<Entity, Trip>();
        private EntityQuery cars, trains;
        private float stop;
        private uint firstFrame;
        private Game.UI.InGame.TimeUISystem clock;
        private bool clockEnabled;

        private Entity TestSection(string key)
        {
            var parts = key.Split('.');
            var edge = new Entity { Index=int.Parse(parts[0]), Version=int.Parse(parts[1]) };
            if (!EntityManager.HasComponent<Game.Net.Edge>(edge)) throw new Exception("Resurvey the test site.");
            return edge;
        }

        // Probe each specified track corridor with the game's actual path
        // search. With a four-track approach, the two outgoing lanes can
        // serve different branches. A path must use every section in order.
        private void CheckTrains()
        {
            var em = EntityManager;
            var graph = World.GetExistingSystemManaged<Game.Pathfind.PathfindQueueSystem>().GetDataContainer(out var writer);
            writer.Complete();
            if (!graph.IsCreated) throw new Exception("Wait for the routing graph.");
            var paths = new JArray();
            foreach (JObject test in JArray.Parse(File.ReadAllText(FileAt(label+".json"))))
            {
                var chain = new List<Entity>();
                foreach (string key in (JArray)test["edges"])
                {
                    var id = TestSection(key);
                    if (chain.Count > 0)
                    {
                        var prev = em.GetComponentData<Game.Net.Edge>(chain[chain.Count-1]);
                        var next = em.GetComponentData<Game.Net.Edge>(id);
                        bool Join(Entity n) => n == next.m_Start || n == next.m_End;
                        if (Join(prev.m_End)) chain.Add(prev.m_End);
                        else if (Join(prev.m_Start)) chain.Add(prev.m_Start);
                        else throw new Exception("The test track is discontinuous at "+key);
                    }
                    chain.Add(id);
                }
                if (chain.Count < 3) throw new Exception("Choose two or more track sections.");
                var first = chain[0];
                var last = chain[chain.Count-1];
                bool enter = em.GetComponentData<Game.Net.Edge>(first).m_End == chain[1];
                bool leave = em.GetComponentData<Game.Net.Edge>(last).m_Start == chain[chain.Count-2];
                string report = "Missing terminal track lane";
                bool found = false;
                for (int i=0; !found && PathProbe.TrackTarget(em, graph, first, enter, true, out var a,i); ++i)
                for (int j=0; !found && PathProbe.TrackTarget(em, graph, last, leave, false, out var b,j); ++j)
                    found = PathProbe.Query(em, graph, a, b, chain, out report, request: PathProbe.TrackSearch());
                paths.Add(new JObject { ["route"]=test["route"], ["matched"]=found,
                    ["sections"]=(chain.Count+1)/2, ["result"]=report });
            }
            using var file = new StreamWriter(File.Open(FileAt(label+"-paths.json"), FileMode.CreateNew, FileAccess.Write));
            file.Write(paths.ToString());
            Mod.Log.Info($"Checked {paths.Count} track paths.");
        }

        // Optional field test after reloading a checkpoint. No spawned or
        // redirected vehicles. Track only those using the nominated edges.
        private void Watch()
        {
            var file = FileAt(label+".json");
            if (File.Exists(FileAt(label+"-observed.json"))) throw new IOException("Use a fresh observation name.");
            var request = JObject.Parse(File.ReadAllText(file));
            observed.Clear();
            trips.Clear();
            foreach (string key in (JArray)request["edges"]) observed.Add(TestSection(key));
            if (observed.Count==0) throw new Exception("Select test edges.");
            cars = GetEntityQuery(ComponentType.ReadOnly<CarCurrentLane>(),ComponentType.ReadOnly<Game.Objects.Transform>(),
                ComponentType.Exclude<Game.Common.Deleted>());
            trains = GetEntityQuery(ComponentType.ReadOnly<TrainCurrentLane>(),ComponentType.ReadOnly<Game.Objects.Transform>(),
                ComponentType.Exclude<Game.Common.Deleted>());
            stop = UnityEngine.Time.realtimeSinceStartup + math.clamp((int?)request["seconds"] ?? 90, 5, 600);
            phase = Phase.Watching;
            // The hidden test window loses focus, so its UI would pause
            // the simulation each frame. Suspend only the time controls,
            // and only in this isolated process during observation.
            clock = World.GetExistingSystemManaged<Game.UI.InGame.TimeUISystem>();
            clockEnabled = clock.Enabled;
            clock.Enabled = false;
            var simulation = World.GetExistingSystemManaged<SimulationSystem>();
            firstFrame = simulation.frameIndex;
            simulation.selectedSpeed = 3;
            Mod.Log.Info($"Observing traffic on {observed.Count} test sections.");
        }

        private void EndObservation()
        {
            if (clock == null) return;
            var simulation = World.GetExistingSystemManaged<SimulationSystem>();
            simulation.selectedSpeed = 0;
            clock.Enabled = clockEnabled;
            clock = null;
            Mod.Log.Info($"Traffic test advanced {simulation.frameIndex-firstFrame} simulation frames.");
        }

        private void Observe(float time)
        {
            void Track(Entity id, Entity lane, bool rail)
            {
                if (!EntityManager.HasComponent<Game.Common.Owner>(lane)) return;
                var edge = EntityManager.GetComponentData<Game.Common.Owner>(lane).m_Owner;
                if (!observed.Contains(edge)) return;
                if (EntityManager.HasComponent<Controller>(id))
                {
                    var lead = EntityManager.GetComponentData<Controller>(id).m_Controller;
                    if (lead != Entity.Null && lead != id) return;
                }
                var at = EntityManager.GetComponentData<Game.Objects.Transform>(id).m_Position;
                if (!trips.TryGetValue(id,out var trip)) trips[id] = trip = new Trip { Rail=rail, Start=at };
                if (trip.Sections.Count == 0 || trip.Sections[trip.Sections.Count-1] != edge) trip.Sections.Add(edge);
                trip.Farthest = math.max(trip.Farthest,math.distance(trip.Start,at));
            }
            using (var ids = cars.ToEntityArray(Allocator.Temp))
                foreach (var id in ids) Track(id,EntityManager.GetComponentData<CarCurrentLane>(id).m_Lane,false);
            using (var ids = trains.ToEntityArray(Allocator.Temp))
                foreach (var id in ids) Track(id,EntityManager.GetComponentData<TrainCurrentLane>(id).m_Front.m_Lane,true);
            if (time<stop) return;
            EndObservation();
            var data = new JArray();
            foreach (var trip in trips.Values)
                data.Add(new JObject { ["mode"] = trip.Rail ? "rail" : "road", ["metresFromStart"] = trip.Farthest,
                    ["edges"] = new JArray(trip.Sections.ConvertAll(id=>id.Index+"."+id.Version)) });
            using (var file = new StreamWriter(File.Open(FileAt(label+"-observed.json"), FileMode.CreateNew, FileAccess.Write)))
                file.Write(data.ToString(Newtonsoft.Json.Formatting.None));
            phase = Phase.Ready;
            Mod.Log.Info($"Observed {trips.Count} vehicles. Paused the copy.");
        }

        private void Finish()
        {
            phase = Phase.Finished;
            EndObservation();
            anarchy?.Restore();
            Mod.Log.Info("Closing isolated copy. Restored Anarchy.");
            GameManager.QuitGame();
        }

        protected override void OnUpdate()
        {
            if (phase == Phase.Idle || phase == Phase.Finished || GameManager.instance.isGameLoading) return;
            try
            {
                if (phase == Phase.Start)
                {
                    if (++frames < 20) return;
                    scratch = AssetDatabase.GetTransient(0);
                    LoadCopy("input");
                    return;
                }
                if (phase == Phase.Loading)
                {
                    if (!loading.IsCompleted || ++frames < 60) return;
                    if (!loading.GetAwaiter().GetResult()) throw new Exception("Game declined to load the isolated data.");
                    anarchy ??= new TestAnarchy(World);
                    tool.Anarchy.Enter(World, tool.toolID);
                    anarchy.Set(true);
                    tool.RefreshAnarchy();
                    tool.PreparingTestMap = false;
                    phase = Phase.Ready;
                    Mod.Log.Info($"Planner copy ready. Anarchy {tool.Anarchy.Enabled}.");
                    return;
                }
                if (phase == Phase.Writing)
                {
                    if (!writing.IsCompleted) return;
                    writing.GetAwaiter().GetResult();
                    using (var stream = target.GetReadStream())
                    using (var dst = File.Open(FileAt(label+".bin"), FileMode.CreateNew, FileAccess.Write))
                        stream.CopyTo(dst);
                    using (var file = new StreamWriter(File.Open(FileAt(label+".cid"), FileMode.CreateNew, FileAccess.Write)))
                        file.Write(target.id.ToString());
                    Mod.Log.Info($"Planner exported {label}.");
                    tool.PreparingTestMap = false;
                    phase = Phase.Ready;
                    return;
                }
                float time = UnityEngine.Time.realtimeSinceStartup;
                if (time < next) return;
                next = time + .25f;
                if (File.Exists(FileAt("finish"))) { Finish(); return; }
                if (phase == Phase.Watching) { Observe(time); return; }
                if (tool.Active || !File.Exists(FileAt("command"))) return;
                string[] command;
                try
                {
                    // A writer or file indexer may still have the command open.
                    // Only act on it once it has been consumed successfully.
                    command = File.ReadAllText(FileAt("command")).Trim().Split(' ');
                    if (command.Length != 2) return;
                    File.Delete(FileAt("command"));
                }
                catch (IOException error) when ((error.HResult & 0xffff) == 32 || (error.HResult & 0xffff) == 33)
                {
                    return;
                }
                label = command[1];
                if (label.Length == 0 || label.Length>64 || !Array.TrueForAll(label.ToCharArray(), c=>char.IsLetterOrDigit(c) || c=='-'))
                    throw new Exception("Invalid copy name.");
                if (command[0] == "watch") { Watch(); return; }
                if (command[0] == "rail") { CheckTrains(); return; }
                if (command[0] == "load") { LoadCopy(label); return; }
                if (command[0] != "save" || File.Exists(FileAt(label+".bin")) || File.Exists(FileAt(label+".cid")))
                    throw new Exception("Choose a new copy name.");
                tool.PreparingTestMap = true;
                target = scratch.AddAsset<SaveGameData>(AssetDataPath.Create("Export"+Guid.NewGuid().ToString("N")));
                var writer = World.GetExistingSystemManaged<Game.Serialization.SaveGameSystem>();
                writer.stream = target.GetWriteStream();
                writer.context = new Colossal.Serialization.Entities.Context(Purpose.SaveGame, Game.Version.current, target.id.guid);
                writing = writer.RunOnce();
                phase = Phase.Writing;
            }
            catch (Exception e)
            {
                Mod.Log.Error(e,"Planner copy failed.");
                Finish();
            }
        }

        protected override void OnDestroy()
        {
            scratch?.Dispose();
            base.OnDestroy();
        }
    }
}
