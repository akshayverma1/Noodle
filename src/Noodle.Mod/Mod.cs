using Colossal.Logging;
using Colossal.IO.AssetDatabase;
using Game;
using Game.Modding;
using Game.SceneFlow;
using System.IO;

namespace Noodle.Mod
{
    public sealed class Mod : IMod
    {
        internal static readonly ILog Log = LogManager.GetLogger("Noodle");

        internal static NoodleSettings Settings { get; private set; }
        private static NoodleSettings registered;
        internal static void SaveSettings()
        {
            // A disposable test can substitute a private set of preferences.
            if (Settings == registered) Settings?.ApplyAndSave();
        }

        private const string IconHost = "noodle-icons";
        private string icons;

        public void OnLoad(UpdateSystem updateSystem)
        {
            if (GameManager.instance.modManager.TryGetExecutableAsset(this, out var asset))
            {
                icons = Path.Combine(Path.GetDirectoryName(asset.path), "Icons");
                if (File.Exists(Path.Combine(icons, "logo.svg")))
                    GameManager.instance.userInterface.view.uiSystem.AddHostLocation(IconHost, icons, false);
                else { icons = null; Log.Warn("Noodle icon folder is missing."); }
            }
            var defaults = new NoodleSettings(this);
            Settings = new NoodleSettings(this);
            AssetDatabase.global.LoadSettings("Noodle", Settings, defaults);
            GameManager.instance.localizationManager.AddSource("en-US", new SettingsText(Settings));
            Settings.RegisterInOptionsUI();
            Settings.RegisterKeyBindings();
            registered = Settings;
            updateSystem.UpdateAt<ConnectTool>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateBefore<VerticalProfileSystem, Game.Tools.GenerateNodesSystem>(SystemUpdatePhase.Modification1);
            updateSystem.UpdateBefore<PreviewHeightSystem, Game.Tools.GenerateEdgesSystem>(SystemUpdatePhase.Modification2);
            updateSystem.UpdateBefore<PreviewAnchorSystem, Game.Tools.NodeReductionSystem>(SystemUpdatePhase.Modification2B);
            updateSystem.UpdateAfter<ReleasePreviewAnchorsSystem, Game.Tools.NodeReductionSystem>(SystemUpdatePhase.Modification2B);
            updateSystem.UpdateAfter<JunctionGradeSystem, Game.Net.GeometrySystem>(SystemUpdatePhase.Modification4);
            updateSystem.UpdateBefore<JunctionGradeSystem, Game.Net.LaneSystem>(SystemUpdatePhase.Modification4);
            updateSystem.UpdateAt<SupportPlacementSystem>(SystemUpdatePhase.Modification4B);
            updateSystem.UpdateAt<ConnectUISystem>(SystemUpdatePhase.UIUpdate);
#if NOODLE_SMOKE
            if (MapSmokeTest.Requested())
                updateSystem.UpdateAfter<MapSmokeTest, ConnectUISystem>(SystemUpdatePhase.UIUpdate);
            if (PlannerCopy.Requested())
                updateSystem.UpdateAfter<PlannerCopy, ConnectUISystem>(SystemUpdatePhase.UIUpdate);
#endif
            Log.Info("Loaded Noodle " + typeof(Mod).Assembly.GetName().Version.ToString(3));
        }

        public void OnDispose()
        {
            registered?.UnregisterInOptionsUI();
            Settings = registered = null;
            if (icons != null)
                GameManager.instance?.userInterface?.view?.uiSystem?.RemoveHostLocation(IconHost, icons);
            Log.Info("Unloaded Noodle");
        }
    }
}
