// Only compiled into Smoke. Start on a fresh map, never on a user's save.
using System;
using System.Threading.Tasks;
using Colossal.IO.AssetDatabase;
using Game.Prefabs;
using Road = Game.Net.Road;
using CarLane = Game.Net.CarLane;
using SubLane = Game.Net.SubLane;
using Curve = Game.Net.Curve;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Rendering;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest : GameSystemBase
    {
        private const string Plains = "--startGame=0de682325fee4145d8f6b476abc1b49f";
        private EntityQuery roads;
        private ConnectTool tool;
        private HighwayLanes a, b;
        private int frame, count;
        private double scanRadius;
        private bool running;
        private float quitAt;
        private RoadPlan pad, connector;
        private readonly RouteArchive archive = new RouteArchive();
        private float3 origin;
        private bool interactive, loop;
        private int? requestedSpiral;
        private TestAnarchy globalAnarchy;
        private bool markedSite;

        private void SetTestAnarchy(bool enabled)
        {
            if (globalAnarchy == null) return;
            globalAnarchy.Set(enabled);
            tool.RefreshAnarchy();
            if (tool.Anarchy.Enabled != enabled || tool.Session.Anarchy != enabled || tool.Design.Anarchy != enabled)
                throw new Exception("Noodle missed a change to global Anarchy.");
        }
        private bool Crossing => Has("Flyover") || Has("Underpass");
        private bool roundTrip, loadingTestCopy, plannerReloaded;
        private ILocalAssetDatabase scratch;
        private SaveGameData testCopy;
        private Task writing;
        private Task<bool> reloading;
        private int money;
        private int Cash => World.GetExistingSystemManaged<CitySystem>().moneyAmount;
        private bool unlimited, left, started;
        private static bool Has(string option) =>
            Array.IndexOf(Environment.GetCommandLineArgs(), "--noodle" + option) >= 0;

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            if (tool != null) { tool.Practice = null; tool.PreparingTestMap = false; }
            if (started || purpose != Purpose.NewGame || mode != GameMode.Game || !Requested()) return;
            started = true;
            unlimited = !Has("Finite");
            left = Has("Left");
            // Use the same per-city switches as New Game *before* the map
            // is deserialized. A subsequent load must use its own options.
            var options = World.GetOrCreateSystemManaged<Game.City.CityConfigurationSystem>();
            options.overrideLoadedOptions = true;
            options.overrideCityName = options.cityName = "Noodle";
            options.overrideLeftHandTraffic = options.leftHandTraffic = left;
            options.overrideUnlockAll = options.unlockAll = true;
            options.overrideUnlimitedMoney = options.unlimitedMoney = unlimited;
            options.overrideUnlockMapTiles = options.unlockMapTiles = true;
            Mod.Log.Info($"New practice city, unlock all, all tiles, unlimited {unlimited}, LHT {left}");
        }

        internal static bool Requested()
        {
            var args = Environment.GetCommandLineArgs();
            var config = GameManager.instance.configuration;
            return config.disableModding && !config.disableCodeModding &&
                Array.IndexOf(args, Plains) >= 0 && Array.IndexOf(args, "--noodleSmoke") >= 0;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            roads = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Road>(),
                ComponentType.ReadOnly<Curve>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            tool = World.GetOrCreateSystemManaged<ConnectTool>();
            Mod.Log.Info("Smoke test armed for a fresh Plains map, subscribed mods disabled");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (loadingTestCopy && purpose == Purpose.LoadGame && mode == GameMode.Game && Requested())
            {
                loadingTestCopy = false;
                World.GetExistingSystemManaged<AutoSaveSystem>().Enabled = false;
                World.GetExistingSystemManaged<SimulationSystem>().selectedSpeed = 0;
                Mod.Log.Info("Temporary test copy loaded");
                return;
            }
            running = frame == 0 && purpose == Purpose.NewGame && mode == GameMode.Game && Requested();
            if (!running) return;
            tool.PreparingTestMap = true;
            var options = World.GetExistingSystemManaged<Game.City.CityConfigurationSystem>();
            options.overrideLoadedOptions = options.overrideLeftHandTraffic = options.overrideUnlimitedMoney =
                options.overrideUnlockMapTiles = options.overrideUnlockAll = false;
            options.overrideCityName = null;
            interactive = Has("Interactive");
            loop = Has("Loop");
            roundTrip = !interactive && Has("Reload");
            World.GetExistingSystemManaged<AutoSaveSystem>().Enabled = false;
            World.GetExistingSystemManaged<SimulationSystem>().selectedSpeed = 0;
            quitAt = UnityEngine.Time.realtimeSinceStartup + 150;
            Mod.Log.Info("New game paused. Autosave suspended in this process only.");
        }

        protected override void OnUpdate()
        {
            var game = GameManager.instance;
            if (!running || game.isGameLoading || game.gameMode != GameMode.Game) return;
            if (tool.ContinueBatch != null && UnityEngine.Time.realtimeSinceStartup > inspectUntil) ResumeBatch();
            if (UnityEngine.Time.realtimeSinceStartup > quitAt)
            {
                running = false;
                if (globalAnarchy != null)
                {
                    globalAnarchy.Restore();
                    Mod.Log.Info($"Test driver restored global Anarchy to {globalAnarchy.Enabled}.");
                }
                GameManager.QuitGame();
                return;
            }
            try
            {
                // Hands-on practice has no frame limit. Once the initial
                // preview is ready, never dispatch another scripted action.
                if (frame == 500)
                {
                    if (Has("Planner"))
                    {
                        string stop = Environment.GetEnvironmentVariable("NOODLE_TEST_COPY");
                        bool paint = System.IO.File.Exists(stop + ".brush");
                        if (paint != markedSite)
                        {
                            markedSite = paint;
                            var site = tool.Design.Site;
                            site.Clear();
                            if (paint)
                            {
                                site.Paint(plannerSite + new float3(-155,0,80), true);
                                site.Paint(plannerSite + new float3(155,0,80), false);
                                site.Paint(plannerSite + new float3(0,0,500), true);
                                if (!site.Back() || !site.Contains(plannerSite.xz + new float2(0,80)) ||
                                    site.Contains(plannerSite.xz + new float2(0,500)))
                                    throw new Exception("Site selection or undo changed the wrong area.");
                            }
                        }
                        if (System.IO.File.Exists(stop)) quitAt = 0;
                        else if (!tool.Active && plannerReloaded && System.IO.File.Exists(stop + ".drive"))
                            CheckPlannerTraffic();
                        else if (!tool.Active && !plannerReloaded && System.IO.File.Exists(stop + ".reload"))
                        {
                            // Use the existing transient database only. No export,
                            // player save slot, autosave or last-save metadata.
                            tool.PreparingTestMap = true;
                            plannerReloaded = true;
                            frame = 364;
                        }
                        else if (globalAnarchy != null && !tool.Active)
                        {
                            bool enabled = !System.IO.File.Exists(stop + ".vanilla");
                            if (globalAnarchy.Enabled != enabled) SetTestAnarchy(enabled);
                        }
                    }
                    return;
                }
                if (Has("Logo")) { RunLogoPictures(); return; }
                if (Has("Gallery")) { RunGallery(); return; }
                if (Has("Junctions")) { RunJunctions(); return; }
                if (frame == 64 && globalAnarchy != null)
                {
                    if (!tool.Anarchy.Available || globalAnarchy.Initial != globalAnarchy.Enabled ||
                        tool.Session.Anarchy != globalAnarchy.Enabled)
                        throw new Exception("Opening Noodle changed or ignored global Anarchy.");
                    SetTestAnarchy(!globalAnarchy.Initial);
                    SetTestAnarchy(globalAnarchy.Initial);
                    SetTestAnarchy(true);
                    Mod.Log.Info($"PASS Noodle observed global Anarchy on and off. Initial state {globalAnarchy.Initial}.");
                }
                if (frame == 65 && Has("Planner"))
                {
                    plannerSite = PracticeGround.Level(World, roads, origin);
                    tool.Command("cancel");
                    tool.PreparingTestMap = false;
                    Mod.Log.Info($"Planner city ready {origin} {plannerSite}");
                    frame = 500;
                    quitAt = UnityEngine.Time.realtimeSinceStartup + 1800;
                    return;
                }
                if (frame == 65 && Has("Interactions")) { RunInteractions(); return; }
                if (frame == 65 && Has("Asymmetric")) { RunAsymmetric(); return; }
                if (frame == 65 && Has("Tracks")) { RunTracks(); return; }
                if (frame == 65 && Has("TrackForks")) { RunTrackForks(); return; }
                if (frame == 501) { ReviewBuiltRoads(); return; }
                if (frame == 600) { TrackTraffic(); return; }
                if (frame >= 9500 && !interactive && Has("Works")) { RunGrades(); return; }
                if (frame >= 9000 && !interactive && Has("Works")) { RunCopies(); return; }
                if (frame >= 8500 && !interactive && Has("Works")) { RunElastic(); return; }
                if (frame >= 8000 && !interactive && Has("Works")) { RunBends(); return; }
                if (frame >= 7000 && !interactive && Has("Works")) { RunRefinements(); return; }
                if (frame >= 6000 && !interactive && Has("Works")) { RunDesignSuite(); return; }
                if (frame >= 4000 && !interactive && Has("Works")) { RunEditorSuite(); return; }
                if (frame >= 2000 && !interactive && Has("Tour")) { RunPracticeTour(); return; }
                if (frame >= 1000 && !interactive && Has("Works")) { RunNetworkSuite(); return; }
                if (frame == 42 && (Has("Interactions") || Has("RecolorShortcuts")))
                {
                    if (toolShortcutStep < 48) { CheckToolShortcuts(); return; }
                    if (Has("RecolorShortcuts"))
                    {
                        Mod.Log.Info("PASS shortcut suite");
                        frame = 500;
                        quitAt = UnityEngine.Time.realtimeSinceStartup + 3;
                        return;
                    }
                }
                switch (++frame)
                {
                    case 6:
                        if (Has("Flat")) origin = PracticeGround.Level(World, roads);
                        break;
                    case 40:
                        if (!interactive && Has("Anarchy")) globalAnarchy = new TestAnarchy(World);
                        PreparePad();
                        tool.Command("open");
                        break;
                    case 43:
                        if (tool.Active || !tool.ToolbarOnly || tool.Pending != null)
                            throw new Exception("Opening Noodle started editing the map");
                        tool.Command("connect");
                        Mod.Log.Info("PASS toolbar opens without starting a tool");
                        break;
                    case 65:
                        if (!tool.Active) throw new Exception("Tool activation failed");
                        Mod.Log.Info($"Available construction types {tool.Highways.Names.Length - 1} roads");
                        foreach (var entry in tool.Highways.Entries)
                            Mod.Log.Info($"Road {entry.Index} {entry.Name} {entry.Lanes}+{entry.Back} {entry.Width}m highway " +
                                $"{entry.Highway} custom {entry.Custom} reverse {entry.Reverse} offsets {string.Join(",", entry.Offsets)}");
                        foreach (var index in tool.Highways.Standard)
                            if (index <= 0) throw new Exception("Missing unlocked standard highway");
                        Mod.Log.Info("PASS unlocked stock 1–5 lane highways");
                        if (interactive || Has("Examples"))
                            pad = PracticeGround.Examples(World, tool.Highways, pad, origin, left);
                        if (!Has("Planner") && !Has("Interactions") && !Has("Asymmetric") && !Has("Tracks") && !Has("TrackForks")) tool.TestPlan = pad;
                        break;
                    case 105:
                        Apply("two separate approaches");
                        break;
                    case 150:
                        PickEnds();
                        if (interactive) frame = 254;
                        break;
                    case 170:
                        tool.Command("a-");
                        break;
                    case 185:
                        if (tool.Session.LaneA != 1 || tool.Session.LaneB != 2 || !loop && tool.CanBuild)
                            throw new Exception("Mismatched lanes should stay in preview");
                        if (loop && (tool.Connector?.Lanes != 1 || tool.Pending != null &&
                            (tool.Pending.Start.Lane != 1 || tool.Pending.End.Lane != 2)))
                            throw new Exception("Loop did not follow both lane choices");
                        tool.Command("b-");
                        break;
                    case 205:
                        if (tool.Session.A != a || tool.Session.B != b || tool.Session.LaneB != 1)
                            throw new Exception("Retained selection failed");
                        Mod.Log.Info("Lane edits kept both picks. " + tool.BuildStatus);
                        tool.Command("back");
                        break;
                    case 214:
                        if (!tool.Active || tool.Session.A != a || tool.Session.LaneA != 1 ||
                            tool.Session.B != null || tool.Session.Path != null || tool.Pending != null || tool.CanBuild)
                            throw new Exception("Back did not clear just B");
                        tool.Command("back");
                        break;
                    case 221:
                        if (!tool.Active || tool.Session.A != null || tool.Session.Loop != loop ||
                            (loop && tool.Session.Radius != 76)) throw new Exception("Back lost the shape or failed to clear A");
                        Mod.Log.Info("PASS Back removes B, then A, retaining the tool and shape");
                        tool.Command("back");
                        break;
                    case 240:
                        if (tool.Active || !tool.ToolbarOnly || tool.Session.Path != null || count != roads.CalculateEntityCount() ||
                            !a.IsCurrent(EntityManager) || !b.IsCurrent(EntityManager) || Cash != money)
                            throw new Exception("Cancellation or road snapshot check failed");
                        using (var temp = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Temp>(),
                            ComponentType.ReadOnly<Road>(), ComponentType.Exclude<Deleted>()))
                        using (var defs = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<NetCourse>(),
                            ComponentType.ReadOnly<CreationDefinition>()))
                            if (!temp.IsEmptyIgnoreFilter || !defs.IsEmptyIgnoreFilter)
                                throw new Exception("Road preview remained after Cancel");
                        Mod.Log.Info($"PASS back to toolbar, {count} road edges, cash and both lane snapshots unchanged");
                        tool.Command("connect");
                        break;
                    case 255:
                        if (globalAnarchy != null && (!globalAnarchy.Enabled || !tool.Anarchy.Enabled)) throw new Exception("Reopening changed Anarchy");
                        SetShape();
                        if (loop && interactive && !Has("Ramp"))
                            tool.Command("road-" + tool.Highways.Standard[2]);
                        if (OpenSlide)
                        {
                            // The ordinary loop approaches face one another
                            // across the gap. Use the short parallel roads
                            // from Help so -Slide demonstrates a real change.
                            if (!HighwayLanes.TryPick(EntityManager, AtEnd(SlideA, false), SlideA, out a, out _) ||
                                !HighwayLanes.TryPick(EntityManager, AtEnd(SlideB, true), SlideB, out b, out _))
                                throw new Exception("Cannot find the slide example");
                            tool.Command("right");
                        }
                        if (Has("Eased")) tool.Command("g3");
                        if (Has("Slide")) tool.Command("slide");
                        foreach (string arg in Environment.GetCommandLineArgs())
                        {
                            if (arg.StartsWith("--noodleSpiral="))
                            {
                                if (!loop || !int.TryParse(arg.Substring(arg.IndexOf('=') + 1), out int percent) ||
                                    percent < 10 || percent > 125) throw new Exception("Loop spiral must be 10–125%.");
                                requestedSpiral = percent;
                                tool.Command("set-spiral:" + percent);
                            }
                            if (arg.StartsWith("--noodleRadius="))
                                tool.Command("set-radius:" + arg.Substring(arg.IndexOf('=') + 1));
                            if (arg.StartsWith("--noodleAngle="))
                                tool.Command("set-angle:" + arg.Substring(arg.IndexOf('=') + 1));
                        }
                        if (Has("Branch"))
                        {
                            var ac = pad.Courses[0].m_Curve;
                            var bc = pad.Courses[1].m_Curve;
                            if (!HighwayLanes.TryPick(EntityManager, a.Edge, MathUtils.Position(ac, .5f), out a, out _) ||
                                !HighwayLanes.TryPick(EntityManager, b.Edge, MathUtils.Position(bc, .5f), out b, out _))
                                throw new Exception("Cannot pick ramp positions");
                        }
                        tool.Session.Pick(a);
                        tool.Session.Pick(b);
                        if (Has("Branch")) tool.Command("keep");
                        if (Has("Ramp"))
                        {
                            int type = tool.Highways.Standard[0];
                            if (Has("Custom"))
                            {
                                type = CustomRoad()?.Index ?? 0;
                                if (type <= 0 || type == tool.Highways.Standard[0])
                                    throw new Exception("No custom one-lane highway available");
                                Mod.Log.Info("Testing custom one-lane highway " + tool.Highways.Names[type]);
                            }
                            tool.Command("road-" + type);
                            if (tool.Connector?.Lanes != 1) throw new Exception("Missing one-lane ramp");
                            // Mirroring swaps the facing outer lanes, with
                            // lane 1 always measured from the driver's left.
                            if (!loop)
                            {
                                bool fromLeft = Has("Branch") != Has("Mirror");
                                tool.Command(fromLeft ? "a-" : "a+");
                                tool.Command(fromLeft ? "b+" : "b-");
                            }
                            else if (Has("Branch"))
                            {
                                tool.Command(Has("Mirror") ? "a-" : "a+");
                                tool.Command(Has("Mirror") ? "b-" : "b+");
                            }
                        }
                        if (roundTrip && !loop && !Crossing) tool.Command("grade+");
                        break;
                    case 267:
                        if (Crossing)
                        {
                            if (tool.Pending == null || tool.NeedsReview || tool.CanBuild != tool.NativeAllowed)
                                throw new Exception("At-grade crossing disagreed with Cities II. " + tool.BuildStatus);
                            Mod.Log.Info($"PASS at-grade crossing, game {tool.NativeAllowed}, {tool.BuildStatus}");
                            for (int i = 0; i < 16; i++) tool.Command(Has("Flyover") ? "grade+" : "grade-");
                        }
                        break;
                    case 277:
                        if (Has("Scan"))
                        {
                            if (!loop || tool.Session.MinimumRadius <= 0) throw new Exception("Choose a loop first");
                            scanRadius = tool.Session.Radius;
                            tool.Command("set-radius:0.01");
                        }
                        break;
                    case 282:
                        if (Has("Scan"))
                        {
                            if (tool.Session.Radius != tool.Session.MinimumRadius || tool.Session.Path == null ||
                                tool.Session.A != a || tool.Session.B != b) throw new Exception("Loop limit lost a pick or path");
                            tool.Session.SetRadius(scanRadius);
                        }
                        break;
                    case 290:
                        if (!interactive && Has("Tour") && Has("Branch") && !Has("Anarchy") &&
                            roundTrip && !loop && !Has("Slide") && CheckStockJoin())
                        {
                            frame = 289;
                            break;
                        }
                        if (Has("Scan") && tool.Session.Radius != scanRadius)
                            throw new Exception("Loop radius changed during preview");
                        if (Has("Scan")) Mod.Log.Info("PASS loop radius stop");
                        if (requestedSpiral is int requested)
                        {
                            if (tool.Session.Spiral != requested)
                                throw new Exception($"Requested {requested}% spiral, got {tool.Session.Spiral}%.");
                            var path = tool.Pending?.Reference;
                            double length = MeasureRoad.CheckSpiral(path, requested);
                            Mod.Log.Info($"PASS exact {requested}% spiral, both transitions {length:F4} m at radius {path.Crossing.Radius:F2} m");
                        }
                        if (Has("Branch") || Has("Ramp") || loop || Crossing) TracePreview();
                        if (!inspected && Has("Inspect")) { InspectPanel(); break; }
                        if (interactive)
                        {
                            tool.PreparingTestMap = false;
                            tool.Practice = VisitExample;
                            FocusPractice();
                            Mod.Log.Info("Ready for manual interaction");
                            quitAt = float.PositiveInfinity;
                            foreach (string arg in Environment.GetCommandLineArgs())
                                if (arg.StartsWith("--noodleSeconds=") && int.TryParse(arg.Substring(arg.IndexOf('=') + 1),
                                    out int seconds) && seconds > 0 && seconds <= 1800)
                                    quitAt = UnityEngine.Time.realtimeSinceStartup + seconds;
                            frame = 500;
                            break;
                        }
                        connector = tool.Pending;
                        // Report the opening case as a failure, but run the
                        // rest of the independent practice checks in this city.
                        if (!tool.CanBuild && (Has("Works") || Has("Tour")))
                        {
                            Mod.Log.Warn("Primary exercise failed: " + tool.BuildStatus);
                            connector = null;
                            tool.Command("reset");
                        }
                        else Apply("through road");
                        break;
                    case 340:
                        if (connector != null) Verify();
                        if (Has("Traffic"))
                        {
                            StartTraffic();
                            break;
                        }
                        if (Has("Tour"))
                        {
                            tool.Practice = VisitExample;
                            frame = 2000;
                            quitAt = UnityEngine.Time.realtimeSinceStartup + 120;
                            break;
                        }
                        goto case 341;
                    case 341:
                        if (Has("Works"))
                        {
                            frame = 1000;
                            quitAt = UnityEngine.Time.realtimeSinceStartup + 140;
                            break;
                        }
                        if (!roundTrip) { frame = 500; break; }
                        tool.Command("cancel");
                        quitAt = UnityEngine.Time.realtimeSinceStartup + 120;
                        break;
                    case 365:
                        // A transient database is backed by a fresh temp directory.
                        // Never write a player save slot, last-save metadata or cloud data.
                        scratch = AssetDatabase.GetTransient(0);
                        testCopy = scratch.AddAsset<SaveGameData>(AssetDataPath.Create("NoodleTest"));
                        var writer = World.GetExistingSystemManaged<Game.Serialization.SaveGameSystem>();
                        writer.stream = testCopy.GetWriteStream();
                        writer.context = new Colossal.Serialization.Entities.Context(Purpose.SaveGame, Game.Version.current, testCopy.id.guid);
                        writing = writer.RunOnce();
                        Mod.Log.Info("Serializing isolated copy");
                        break;
                    case 366:
                        if (!writing.IsCompleted) { --frame; break; }
                        writing.GetAwaiter().GetResult();
                        if (testCopy.GetAsyncReadDescriptor() == AsyncReadDescriptor.Invalid)
                            throw new Exception("Temporary save has no read descriptor");
                        if (!Has("Planner")) ExportTestCopy();
                        loadingTestCopy = true;
                        reloading = game.Load(GameMode.Game, Purpose.LoadGame, testCopy);
                        break;
                    case 367:
                        if (!reloading.IsCompleted) { --frame; break; }
                        if (!reloading.GetAwaiter().GetResult() || loadingTestCopy)
                            throw new Exception("Temporary reload failed");
                        break;
                    case 440:
                        if (Has("Planner"))
                        {
                            scratch.Dispose();
                            scratch = null;
                            tool.PreparingTestMap = false;
                            Mod.Log.Info("PASS Planner temporary reload");
                            frame = 500;
                            break;
                        }
                        if (Has("Works")) { VerifySuite(); VerifyEditorSuite(); VerifyDesignSuite(); VerifyRefinements(); VerifyGrades();
                            for (int i = 0; i < elastic.Length; i++) VerifyElastic(i,true);
                            foreach (var test in offsets) VerifyCopy(test,true);
                            for (int i = 0; i < bends.Count; i++) if (!bends[i].Failed) VerifyBend(i); }
                        else if (!Has("Branch") && !Has("Slide"))
                        {
                            ReadApproaches(out int after);
                            if (after != count + connector.NativeCount || a == null || b == null)
                                throw new Exception("Missing roads after reload");
                        }
                        if (!Has("Works")) Verify();
                        Mod.Log.Info("PASS temporary save and reload");
                        scratch.Dispose();
                        scratch = null;
                        if (Has("ReviewRoads") || Has("ReviewGrades"))
                        {
                            frame = 501;
                            quitAt = UnityEngine.Time.realtimeSinceStartup + 230;
                            ReviewBuiltRoads();
                        }
                        else quitAt = UnityEngine.Time.realtimeSinceStartup + 4;
                        break;
                }
            }
            catch (Exception e)
            {
                if (trips != null)
                {
                    stoppedDriving = true;
                    World.GetExistingSystemManaged<SimulationSystem>().selectedSpeed = 0;
                }
                tool.PreparingTestMap = false;
                Mod.Log.Warn("Smoke failed: " + e);
                frame = 500;
                quitAt = UnityEngine.Time.realtimeSinceStartup + 12;
            }
        }

        // Exercise both flat and sloping landings in one stock game.
        // If a join fails, log the angle response for diagnosis in the same
        // session. Always restore Auto and fail the test on the original case.
        private int stockJoinFrame;
        private bool stockJoinFailed;
        private bool CheckStockJoin()
        {
            int step = stockJoinFrame++;
            if (step % 15 != 0) return true;
            quitAt = UnityEngine.Time.realtimeSinceStartup + 90;
            int sample = step / 15;
            bool eased = tool.Session.Eased;
            Mod.Log.Info($"Stock join {sample} at {tool.Session.Angle:F2} degrees, eased {eased}, " +
                $"grade {tool.Session.Grade:F2}, build {tool.CanBuild}. {tool.BuildStatus}");
            if (sample < 4 && !tool.CanBuild)
            {
                stockJoinFailed = true;
                TracePreview();
            }
            if (sample < 4 && tool.CanBuild)
            {
                var plan = tool.Pending;
                if (!tool.HasPreviewSurface) throw new Exception("No matching stock connector mesh for the preview");
                void CheckLanding(JoinPoint end, int i)
                {
                    if (end.LevelRun > 0 && math.cmax(math.abs(plan.Courses[i].m_Curve.y.abcd - end.Position.y)) > .001f)
                        throw new Exception("Connector grade extends into the section beside the main road");
                }
                int last = plan.Courses.Length - 1;
                CheckLanding(plan.Start, plan.BuildType.Reverse ? last : 0);
                CheckLanding(plan.End, plan.BuildType.Reverse ? 0 : last);
            }
            switch (sample)
            {
                case 0: tool.Command("set-grade:0"); break;
                case 1: tool.Command(eased ? "g2" : "g3"); break;
                case 2: tool.Command("set-grade:0.5"); break;
                case 3: tool.Command(eased ? "g2" : "g3"); break;
                default:
                    if (!stockJoinFailed)
                    {
                        Mod.Log.Info("PASS stock ramp previews with two grades and both curve styles");
                        return false;
                    }
                    if (sample == 4) Mod.Log.Warn("Primary exercise failed: stock ramp variants");
                    if (sample < 10) tool.Command("set-angle:" + (8 + 2 * (sample - 4)));
                    else if (sample == 10) tool.Command("angleAuto");
                    else return false;
                    break;
            }
            return true;
        }

        private void Apply(string title)
        {
            Mod.Log.Info($"{title}: {tool.BuildStatus} price {tool.BuildCost}, treasury {Cash}. {tool.RoutingNote}");
            if (!tool.CanBuild)
            {
                using (var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Edge>()))
                using (var list = query.ToEntityArray(Allocator.Temp))
                    foreach (var edge in list)
                    {
                        var curve = EntityManager.GetComponentData<Curve>(edge).m_Bezier;
                        Mod.Log.Info($"Temp {edge.Index} {EntityManager.GetComponentData<Temp>(edge).m_Flags} " +
                            $"from {curve.a} to {curve.d}, Error {EntityManager.HasComponent<Game.Tools.Error>(edge)}");
                    }
                using (var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Notifications.Icon>(), ComponentType.ReadOnly<PrefabRef>()))
                using (var list = query.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                    foreach (var item in list)
                        if (EntityManager.HasComponent<ToolErrorData>(item.m_Prefab))
                            Mod.Log.Warn("Tool error " + EntityManager.GetComponentData<ToolErrorData>(item.m_Prefab).m_Error);
                throw new Exception("No build: " + title);
            }
            money = Cash - (unlimited ? 0 : tool.BuildCost);
            tool.Command("build");
        }

        private void TracePreview()
        {
            Mod.Log.Info($"Preview {tool.BuildStatus} {tool.Session.Error} courses {tool.Pending?.Courses.Length}");
            if (tool.Pending?.Start != null)
            {
                Mod.Log.Info($"A {tool.Pending.Start.Trace}");
                Mod.Log.Info($"B {tool.Pending.End.Trace}");
            }
            if (tool.Pending != null && !tool.CanBuild)
            {
                using (var errors = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Notifications.Icon>(),
                    ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Deleted>()))
                using (var icons = errors.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                foreach (var icon in icons)
                {
                    if (EntityManager.HasComponent<ToolErrorData>(icon.m_Prefab))
                        Mod.Log.Info("Native tool error " + EntityManager.GetComponentData<ToolErrorData>(icon.m_Prefab).m_Error);
                }
                foreach (var item in tool.Pending.Courses)
                    Mod.Log.Info($"Planned {item.m_Curve.a}–{item.m_Curve.d}, logical {item.m_StartPosition.m_Position}–{item.m_EndPosition.m_Position}, handles {item.m_Curve.b} {item.m_Curve.c}");
            }
            Mod.Log.Info($"Fork angles A {tool.Session.AngleA:F2}°, B {tool.Session.AngleB:F2}°, " +
                $"lane changes {tool.Session.ChangeA}/{tool.Session.ChangeB}, Anarchy {tool.Session.Anarchy}");
            Mod.Log.Info($"Loop radius {tool.Session.Radius} m, minimum radius {tool.Session.MinimumRadius} m, shifts " +
                $"{tool.Session.ShiftA:F3} of {tool.Session.RoomA:F3}, {tool.Session.ShiftB:F3} of {tool.Session.RoomB:F3}");
            using (var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.Exclude<Deleted>()))
            using (var list = query.ToEntityArray(Allocator.Temp))
            foreach (var e in list)
            {
                if (!EntityManager.HasComponent<Edge>(e) && !EntityManager.HasComponent<Node>(e)) continue;
                var tmp = EntityManager.GetComponentData<Temp>(e);
                var label = $"#{e.Index} {tmp.m_Flags} original {tmp.m_Original.Index} t={tmp.m_CurvePosition:F3}";
                if (EntityManager.HasComponent<Edge>(e))
                {
                    var edge = EntityManager.GetComponentData<Edge>(e);
                    var curve = EntityManager.GetComponentData<Curve>(e).m_Bezier;
                    label += $" E {edge.m_Start.Index}–{edge.m_End.Index} {curve.a}–{curve.d}";
                    if (EntityManager.HasComponent<Game.Tools.Error>(e)) label += " rejected";
                    if (!tool.CanBuild) label += $" handles {curve.b} {curve.c}";
                }
                else label += $" N {EntityManager.GetComponentData<Node>(e).m_Position}";
                int cars = 0, caution = 0, road = 0;
                if (EntityManager.HasBuffer<SubLane>(e))
                foreach (var sub in EntityManager.GetBuffer<SubLane>(e, true))
                {
                    var lane = sub.m_SubLane;
                    if (!EntityManager.HasComponent<CarLane>(lane) || EntityManager.HasComponent<MasterLane>(lane)) continue;
                    ++cars;
                    if ((sub.m_PathMethods & Game.Pathfind.PathMethod.Road) != 0) ++road;
                    if ((EntityManager.GetComponentData<CarLane>(lane).m_Flags & CarLaneFlags.Unsafe) != 0) ++caution;
                    if (!tool.CanBuild && (tool.Design.Pick != null || tool.Session.ChangeA != 0 || tool.Session.ChangeB != 0 ||
                        tool.Session.A?.Transition != null || tool.Session.B?.Transition != null))
                    {
                        var c = EntityManager.GetComponentData<Curve>(lane).m_Bezier;
                        var link = EntityManager.GetComponentData<Lane>(lane);
                        Mod.Log.Info($"  Lane {link.m_StartNode.GetHashCode()} {c.a.xz} -> {link.m_EndNode.GetHashCode()} {c.d.xz}");
                    }
                }
                Mod.Log.Info($"{label} car {cars} roads {road} unsafe {caution}");
            }
        }

        private void ExportTestCopy()
        {
            var file = Environment.GetEnvironmentVariable("NOODLE_TEST_COPY");
            if (string.IsNullOrEmpty(file)) return;
            var info = new System.IO.FileInfo(file);
            const string prefix = "NoodleSmoke-";
            if (info.Name != "TestCity.bin" || info.Directory.Parent?.Name != "sessions" ||
                info.Directory.Parent.Parent?.Name != "artifacts" ||
                !info.Directory.Name.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(info.Directory.Name.Substring(prefix.Length), "N", out _))
                throw new Exception("Unexpected copy location");
            using (var stream = testCopy.GetReadStream())
            using (var output = info.Open(System.IO.FileMode.CreateNew, System.IO.FileAccess.Write))
                stream.CopyTo(output);
            archive.Write(info.FullName);
            Mod.Log.Info("Exported a disposable copy for the independent reader");
        }

        private void SetShape()
        {
            if (!loop) return;
            tool.Command("loop");
            tool.Command(Has("LoopUnder") ? "under" : "over");
            if (Has("Return")) tool.Command(Has("Mirror") ? "right" : "left");
            if (!interactive) for (int i = 0; i < 5; ++i) tool.Command("radius+5");
        }

        private void PreparePad()
        {
            var options = World.GetExistingSystemManaged<Game.City.CityConfigurationSystem>();
            Mod.Log.Info($"City {options.cityName} All {options.unlockAll}, Tiles {options.unlockMapTiles}, " +
                $"Unlimited {options.unlimitedMoney}, LHT {options.leftHandTraffic}");
            if (!options.unlockAll || !options.unlockMapTiles || options.unlimitedMoney != unlimited ||
                options.leftHandTraffic != left) throw new Exception("Practice city options failed");
            var system = World.GetExistingSystemManaged<PrefabSystem>();
            var prefab = Entity.Null;
            int ready = 0;
            using (var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<RoadData>(), ComponentType.ReadOnly<NetGeometryData>()))
            using (var list = query.ToEntityArray(Allocator.Temp))
            {
                foreach (var p in list)
                {
                    var name = system.GetPrefabName(p);
                    if (name.StartsWith("Highway One") || name.StartsWith("Highway Two"))
                    {
                        bool locked = EntityManager.HasComponent<Locked>(p) && EntityManager.IsComponentEnabled<Locked>(p);
                        if (!locked && name.StartsWith("Highway One")) ready++;
                        var flags = EntityManager.GetComponentData<RoadData>(p).m_Flags;
                        var width = EntityManager.GetComponentData<NetGeometryData>(p).m_DefaultWidth;
                        int compositions = EntityManager.HasBuffer<NetGeometryComposition>(p) ?
                            EntityManager.GetBuffer<NetGeometryComposition>(p, true).Length : -1;
                        Mod.Log.Info($"{name} Locked {locked}, {flags}, {width}m, compositions {compositions}");
                    }
                    if (name == "Highway Oneway - 3 lanes") prefab = p;
                }
            }
            if (prefab == Entity.Null) throw new Exception("No three-lane highway prefab");
            var geom = EntityManager.GetComponentData<NetGeometryData>(prefab);
            var placement = EntityManager.GetComponentData<PlaceableNetData>(prefab);
            Mod.Log.Info($"Highway shape {geom.m_Flags}, slope {geom.m_MaxSlopeSteepness}, " +
                $"elevation {geom.m_ElevationLimit}, deck {geom.m_ElevationLimit*2}, " +
                $"road top {geom.m_DefaultHeightRange.max}, deck base {geom.m_ElevatedHeightRange.min}, " +
                $"range {placement.m_ElevationRange.min}–{placement.m_ElevationRange.max}");
            if (ready < 5) throw new Exception($"Only {ready} one-way highway types available");

            if (Has("Flat"))
            {
                origin = PracticeGround.Check(World, origin);
                count = roads.CalculateEntityCount();
            }
            else FindOpenSite();
            SetApproaches(prefab);
        }

        private void FindOpenSite()
        {
            var tiles = World.GetExistingSystemManaged<Game.Areas.MapTileSystem>().GetStartTiles();
            var terrain = World.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
            float best = float.MaxValue;
            using (var curves = roads.ToComponentDataArray<Curve>(Allocator.Temp))
            {
                count = curves.Length;
                foreach (var tile in tiles)
                {
                    var nodes = EntityManager.GetBuffer<Game.Areas.Node>(tile, true);
                    float3 center = 0;
                    foreach (var node in nodes) center += node.m_Position;
                    center /= nodes.Length;
                    int range = loop ? 5 : 0;
                    for (int h = -range; h <= range; h++)
                    for (int j = -5; j <= 5; j++)
                    {
                        float3 p = new float3(center.x + 30 * h, 0, center.z + (loop ? 30 : 36) * j);
                        p.y = TerrainUtils.SampleHeight(ref terrain, p);
                        float score = 0;
                        foreach (var curve in curves)
                        {
                            if (MathUtils.Distance(curve.m_Bezier.xz, p.xz, out _) < (loop ? 145f : 235f))
                            { score = float.MaxValue; break; }
                        }
                        if (score >= best) continue;
                        int extent = loop ? 90 : 40, across = loop ? 90 : 200;
                        float low = p.y, high = p.y;
                        for (int i = -across; i <= across; i += 10)
                        for (int k = -extent; k <= extent; k += 10)
                        {
                            float y = TerrainUtils.SampleHeight(ref terrain, p + new float3(i, 0, k));
                            low = math.min(y, low);
                            high = math.max(y, high);
                        }
                        p.y = (low + high) * .5f;
                        score = (high - low) * .5f;
                        if (score < best) { best = score; origin = p; }
                    }
                }
            }
            Mod.Log.Info($"Tiles {tiles.Length}, {count} roads, test pad {origin}, deviation {best} m");
            if (best > 3.9f) throw new Exception("No level site in purchased starting tiles");
        }

        private void SetApproaches(Entity prefab)
        {
            var start = origin + new float3(-100, 0, -30);
            var end = origin + new float3(100, 0, 30);
            var offset = new float3(88, 0, 0);
            var exit = offset;
            if (Has("Branch"))
            {
                start += offset;
                end -= exit;
                offset *= 2;
                exit *= 2;
            }
            if (loop && !Has("Branch"))
            {
                start = origin + new float3(-125, 0, Has("Return") ? -42 : 118);
                end = origin + (Has("Return") ? new float3(125, 0, -42) : new float3(-125, 0, -36));
                offset = new float3(88, 0, 0);
                exit = Has("Return") ? offset : -offset;
            }
            if (loop && Has("Branch"))
            {
                float angle = math.PI / 10;
                offset = 68 * new float3(math.cos(angle), 0, math.sin(angle));
                exit = 68 * new float3(math.sin(angle), 0, math.cos(angle));
                start = origin + new float3(60, 0, 60) + offset;
                end = origin - new float3(60, 0, 60) - exit;
                offset *= 2;
                exit *= 2;
            }
            if (Crossing)
            {
                start = origin + new float3(-210, 0, 0);
                end = origin + new float3(210, 0, 0);
            }
            if (Has("Mirror"))
            {
                float mirror = loop && !Has("Branch") ? Has("Return") ? 124 : 82 : 0;
                start.z = 2 * origin.z + mirror - start.z;
                end.z = 2 * origin.z + mirror - end.z;
                offset.z *= -1;
                exit.z *= -1;
            }
            pad = new RoadPlan(prefab, new[] {
                RoadPlan.Course(NetUtils.StraightCurve(start - offset, start), Entity.Null, Entity.Null, 0, 1),
                RoadPlan.Course(NetUtils.StraightCurve(end, end + exit), Entity.Null, Entity.Null, 0, 1)
            });
            if (Crossing)
            {
                var side = new float3(0, 0, 90);
                pad = new RoadPlan(prefab, new[] { pad.Courses[0], pad.Courses[1],
                    RoadPlan.Course(NetUtils.StraightCurve(origin - side, origin + side), Entity.Null, Entity.Null, 0, 1) });
            }
            var camera = World.GetExistingSystemManaged<CameraUpdateSystem>().gamePlayController;
            camera.pivot = origin;
            camera.zoom = 350;
        }

        private void ReadApproaches(out int total)
        {
            a = b = null;
            using (var list = roads.ToEntityArray(Allocator.Temp))
            {
                foreach (var edge in list)
                {
                    var c = EntityManager.GetComponentData<Curve>(edge).m_Bezier;
                    if (math.distance(c.d.xz, pad.Courses[0].m_Curve.d.xz) < .1f)
                        HighwayLanes.TryPick(EntityManager, edge, c.d, out a, out _);
                    if (math.distance(c.a.xz, pad.Courses[1].m_Curve.a.xz) < .1f)
                        HighwayLanes.TryPick(EntityManager, edge, c.a, out b, out _);
                }
                total = list.Length;
            }
        }

        private void PickEnds()
        {
            ReadApproaches(out int total);
            if (total != count + pad.NativeCount || a == null || b == null) throw new Exception("Missing approaches");
            count = total;
            Mod.Log.Info($"A {a.Edge.Index} lane {a.NearestLane}/{a.Count} t={a.Station}, B {b.Edge.Index} lane {b.NearestLane}/{b.Count} t={b.Station}, cash {Cash} expected {money}");
            if (a.Count != 3 || b.Count != 3) throw new Exception("Expected three lanes");
            if (interactive) return;
            SetShape();
            tool.Session.Pick(a);
            tool.Session.Pick(b);
            if (tool.Connector != tool.Highways.Stock(3)) throw new Exception("Auto did not match the two highways");
            if (loop) tool.Command("road-" + tool.Highways.RampRecommendation.Index);
            if (tool.Session.Path == null && !loop) throw new Exception(tool.Session.Error);
            Mod.Log.Info($"A2 to B2 lane preview {tool.Session.Path?.Length:F3} m");
        }

        private void Verify()
        {
            int added = roads.CalculateEntityCount() - count;
            Mod.Log.Info($"Added {added} permanent edges, treasury {Cash} expected {money}");
            if (added != connector.NativeCount + (Has("Branch") ? 2 : 0) || Cash != money)
                throw new Exception("Count or cost mismatch");
            if (Has("Slide"))
            {
                var first = connector.Start.Centre;
                var last = connector.End.Centre;
                var approach = AtEnd(first.a, true);
                var departure = AtEnd(last.d, false);
                if (!JoinPoint.Same(EntityManager.GetComponentData<Curve>(approach).m_Bezier,
                    MathUtils.Cut(first, new float2(0, connector.Start.T))) ||
                    !JoinPoint.Same(EntityManager.GetComponentData<Curve>(departure).m_Bezier,
                    MathUtils.Cut(last, new float2(connector.End.T, 1)))) throw new Exception("Approach trim mismatch");
                HighwayLanes.TryPick(EntityManager, approach, first.a, out a, out _);
                HighwayLanes.TryPick(EntityManager, departure, last.d, out b, out _);
                Mod.Log.Info("PASS both approach trims and unchanged far ends");
            }
            if (Has("Branch"))
            {
                var first = pad.Courses[0].m_Curve;
                var last = pad.Courses[1].m_Curve;
                var start = AtEnd(first.a, true);
                var end = AtEnd(last.d, false);
                Through(start, AtEnd(first.d, false));
                Through(AtEnd(last.a, true), end);
                HighwayLanes.TryPick(EntityManager, start, first.a, out a, out _);
                HighwayLanes.TryPick(EntityManager, end, last.d, out b, out _);
            }
            string pair = null;
            if (Has("Ramp"))
                pair = loop ? (Has("Branch") ? (Has("Mirror") ? "A1->B1" : "A3->B3") : "A2->B2") :
                    Has("Branch") != Has("Mirror") ? "A1->B3" : "A3->B1";
            if (!RouteProbe.Check(EntityManager, a.Edge, b.Edge, out string report, pair))
                throw new Exception("No through route. " + report);
            Mod.Log.Info("PASS route " + report);
            if (Has("Custom"))
            {
                var chain = RouteProbe.Chain(EntityManager, a.Edge, b.Edge);
                for (int i = 2; i < chain.Count - 1; i += 2)
                {
                    var prefab = EntityManager.GetComponentData<PrefabRef>(chain[i]).m_Prefab;
                    if (tool.Highways.Find(prefab)?.Standard != false || tool.Highways.Find(prefab).Lanes != 1)
                        throw new Exception("Lost custom one-lane prefab");
                }
                Mod.Log.Info("PASS custom ramp prefab on the whole route");
            }
            if (Crossing)
            {
                var cross = pad.Courses[2].m_Curve;
                var crossEdge = AtEnd(cross.a, true);
                if (!JoinPoint.Same(cross, EntityManager.GetComponentData<Curve>(crossEdge).m_Bezier))
                    throw new Exception("The crossing highway was changed.");
                int structures = 0;
                var chain = RouteProbe.Chain(EntityManager, a.Edge, b.Edge);
                for (int i = 2; i < chain.Count - 1; i += 2)
                {
                    var comp = EntityManager.GetComponentData<Composition>(chain[i]);
                    var shape = EntityManager.GetComponentData<NetCompositionData>(comp.m_Edge);
                    var flags = shape.m_Flags.m_General;
                    var wanted = Has("Flyover") ? CompositionFlags.General.Elevated : CompositionFlags.General.Tunnel;
                    if ((flags & wanted) != 0) ++structures;
                }
                float separation = GapBetween(connector, cross);
                if (structures < 1 || !math.isfinite(separation) || ElevationProfile.Low(separation))
                    throw new Exception("No native bridge or tunnel at crossing");
                Mod.Log.Info($"PASS {structures} native structure sections, {separation:F2} m separation, unchanged cross road");
            }
            if (loop && !Has("Branch")) VerifyCrossing(connector, a.Edge, b.Edge, !Has("LoopUnder"));
            Mod.Log.Info(MeasureRoad.Compare(EntityManager, a.Edge, b.Edge, connector));
            bool routed = PathProbe.Check(World, a.Edge, b.Edge, out var pathReport);
            Mod.Log.Info($"Pathfinder {routed}: {pathReport}");
            if (!routed) throw new Exception("Car pathfinder check failed");
            archive.RecordRoute(EntityManager, a.Edge, b.Edge, pair);
            Mod.Log.Info("Construction checks complete");
            quitAt = UnityEngine.Time.realtimeSinceStartup + 6;
        }

        private Entity AtEnd(float3 position, bool start)
        {
            using (var list = roads.ToEntityArray(Allocator.Temp))
            foreach (var entity in list)
            {
                var c = EntityManager.GetComponentData<Curve>(entity).m_Bezier;
                if (math.distance(start ? c.a : c.d, position) < .1f) return entity;
            }
            throw new InvalidOperationException("No road at " + position);
        }

        private void Through(Entity before, Entity after)
        {
            if (!RouteProbe.Check(EntityManager, before, after, out string lanes)) throw new Exception(lanes);
            if (!PathProbe.Check(World, before, after, out string route)) throw new Exception(route);
            archive.RecordRoute(EntityManager, before, after);
            Mod.Log.Info($"PASS through highway {lanes}, {route}");
        }

        protected override void OnDestroy()
        {
            scratch?.Dispose();
            base.OnDestroy();
        }
    }
}
