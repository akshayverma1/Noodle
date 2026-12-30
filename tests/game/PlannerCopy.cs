// Compiled only for the local Smoke configuration. Load a detached data
// stream after a fresh map, pause it, and export only to create-new files
// in the disposable session. No in-game save slots or last-save metadata.
using System;
using System.IO;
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
        private enum Phase { Idle, Start, Loading, Ready, Writing, Finished }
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
            var source = scratch.AddAsset<SaveGameData>(AssetDataPath.Create("Copy"+Guid.NewGuid().ToString("N")));
            using (var input = File.OpenRead(FileAt(name+".bin")))
            using (var output = source.GetWriteStream()) input.CopyTo(output);
            phase = Phase.Loading;
            loading = GameManager.instance.Load(GameMode.Game, Purpose.LoadGame, source);
        }

        private void Finish()
        {
            phase = Phase.Finished;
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
                if (tool.Active || !File.Exists(FileAt("command"))) return;
                string[] command = File.ReadAllText(FileAt("command")).Trim().Split(' ');
                if (command.Length != 2) return;
                label = command[1];
                if (label.Length == 0 || label.Length>64 || !Array.TrueForAll(label.ToCharArray(), c=>char.IsLetterOrDigit(c) || c=='-'))
                    throw new Exception("Invalid copy name.");
                File.Delete(FileAt("command"));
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
