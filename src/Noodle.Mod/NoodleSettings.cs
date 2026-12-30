using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Colossal.Json;
using Game.Input;
using Game.Modding;
using Game.Settings;
using Game.UI;

namespace Noodle.Mod
{
    [FileLocation("Noodle")]
    [SettingsUIGroupOrder(Shortcuts, Geometry, Grades)]
    [SettingsUIShowGroupName(Shortcuts, Geometry, Grades)]
    [SettingsUIKeyboardAction(ToggleAction, ActionType.Button, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(nameof(BuildApply), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(Undo), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(Redo), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(SelectMove), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(SelectDraw), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(SelectConnect), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(SelectRamp), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(SelectDivide), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(SelectMerge), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(SelectSlope), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(SelectSmooth), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(SelectParallel), ActionType.Button, EditorUsage)]
    [SettingsUIKeyboardAction(nameof(SelectSuperNode), ActionType.Button, EditorUsage)]
    public sealed class NoodleSettings : ModSetting
    {
        internal const string General = "General", Grades = "GradeLimits", Geometry = "Geometry";
        internal const string Shortcuts = "Shortcuts", ToggleAction = nameof(ToggleToolbar);
        private const string EditorUsage = "Noodle.Editor";
        internal const float RoadDefault = 6, RailDefault = 1.5f;
        internal const float MaxPercent = 100;
        internal const double GradeStep = .1;

        public NoodleSettings(IMod mod) : base(mod) => SetDefaults();

        [SettingsUIHidden]
        public string FavouriteOverrides { get; set; } = "";

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.N, ToggleAction, ctrl: true, shift: true)]
        public ProxyBinding ToggleToolbar { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.Enter, nameof(BuildApply))]
        public ProxyBinding BuildApply { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.Z, nameof(Undo), ctrl: true)]
        public ProxyBinding Undo { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.Y, nameof(Redo), ctrl: true)]
        public ProxyBinding Redo { get; set; }

        [SettingsUISection(General, Shortcuts)]
        public bool PreferToolShortcuts { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.V, nameof(SelectMove))]
        public ProxyBinding SelectMove { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.P, nameof(SelectDraw))]
        public ProxyBinding SelectDraw { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.C, nameof(SelectConnect))]
        public ProxyBinding SelectConnect { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.R, nameof(SelectRamp))]
        public ProxyBinding SelectRamp { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.X, nameof(SelectDivide))]
        public ProxyBinding SelectDivide { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.M, nameof(SelectMerge))]
        public ProxyBinding SelectMerge { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.G, nameof(SelectSlope))]
        public ProxyBinding SelectSlope { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.S, nameof(SelectSmooth), shift: true)]
        public ProxyBinding SelectSmooth { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.P, nameof(SelectParallel), shift: true)]
        public ProxyBinding SelectParallel { get; set; }

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.J, nameof(SelectSuperNode), shift: true)]
        public ProxyBinding SelectSuperNode { get; set; }

        internal IEnumerable<(WorkMode Mode, string Action, ProxyBinding Binding)> ToolBindings()
        {
            yield return (WorkMode.Move, nameof(SelectMove), SelectMove);
            yield return (WorkMode.Draw, nameof(SelectDraw), SelectDraw);
            yield return (WorkMode.Connect, nameof(SelectConnect), SelectConnect);
            yield return (WorkMode.Split, nameof(SelectRamp), SelectRamp);
            yield return (WorkMode.Divide, nameof(SelectDivide), SelectDivide);
            yield return (WorkMode.Merge, nameof(SelectMerge), SelectMerge);
            yield return (WorkMode.Slope, nameof(SelectSlope), SelectSlope);
            yield return (WorkMode.Smooth, nameof(SelectSmooth), SelectSmooth);
            yield return (WorkMode.Parallel, nameof(SelectParallel), SelectParallel);
            yield return (WorkMode.SuperNode, nameof(SelectSuperNode), SelectSuperNode);
        }

        [SettingsUISection(General, Geometry)]
        public bool Bloss { get; set; }

        [SettingsUISection(General, Geometry)]
        [SettingsUISlider(min = .001f, max = 100, step = .001f, unit = Unit.kFloatTwoFractions, updateOnDragEnd = true)]
        public float DefaultStep { get; set; }

        // Keep old saves readable. Only the persisted MoveReach uses zero
        // for an unlimited stretch, never the editable distance control.
        private float manualReach;

        [Exclude]
        [SettingsUISection(General, Geometry)]
        public bool FullStretch { get; set; }

        [SettingsUISection(General, Geometry)]
        [SettingsUIHideByCondition(typeof(NoodleSettings), nameof(HideReach))]
        [SettingsUISlider(min = 1, max = 2000, step = 1, unit = Unit.kFloatTwoFractions, updateOnDragEnd = true)]
        public float MoveReach
        {
            get => FullStretch ? 0 : manualReach;
            set
            {
                FullStretch = value <= 0;
                if (!FullStretch) manualReach = value;
            }
        }

        private bool HideReach() => FullStretch;

        [SettingsUISection(General, Geometry)]
        public bool AutoAngle { get; set; }

        [SettingsUISection(General, Geometry)]
        [SettingsUIDisableByCondition(typeof(NoodleSettings), nameof(DisableManualAngle))]
        [SettingsUISlider(min = 0, max = (float)DesignValue.MaxAngle, step = (float)DesignValue.AngleStep,
            unit = Unit.kFloatTwoFractions, updateOnDragEnd = true)]
        public float RampAngle { get; set; }

        private bool DisableManualAngle() => AutoAngle;

        [SettingsUISection(General, Geometry)]
        [SettingsUIDisableByCondition(typeof(NoodleSettings), nameof(DisableRoadBuilder))]
        public bool AutoCreateRoads { get; set; }

        private bool DisableRoadBuilder() => !RoadBuilderBridge.Loaded;

        [SettingsUISection(General, Geometry)]
        [SettingsUISlider(min = DesignValue.MinTransition, max = DesignValue.MaxTransition, step = 1, unit = Unit.kInteger, updateOnDragEnd = true)]
        public int EndTransitions { get; set; }

        [SettingsUISection(General, Geometry)]
        [SettingsUISlider(min = DesignValue.MinSpiral, max = DesignValue.MaxSpiral, step = 1, unit = Unit.kInteger, updateOnDragEnd = true)]
        public int SpiralLength { get; set; }

        [SettingsUISection(General, Grades)]
        public bool UseGradeLimits { get; set; }

        [SettingsUISection(General, Grades)]
        public bool LimitRoads { get; set; }

        [SettingsUISection(General, Grades)]
        [SettingsUISlider(min = 0, max = MaxPercent, step = (float)GradeStep, unit = Unit.kFloatTwoFractions, updateOnDragEnd = true)]
        public float RoadGrade { get; set; }

        [SettingsUISection(General, Grades)]
        public bool LimitRail { get; set; }

        [SettingsUISection(General, Grades)]
        [SettingsUISlider(min = 0, max = MaxPercent, step = (float)GradeStep, unit = Unit.kFloatTwoFractions, updateOnDragEnd = true)]
        public float RailGrade { get; set; }

        public override void SetDefaults()
        {
            PreferToolShortcuts = false;
            ResetGeometry();
            ResetGrades();
        }

        internal void ResetGeometry()
        {
            AutoCreateRoads = false;
            Bloss = false;
            DefaultStep = 10;
            manualReach = DesignValue.DefaultReach;
            FullStretch = true;
            AutoAngle = true;
            RampAngle = DesignValue.DefaultAngle;
            EndTransitions = DesignValue.DefaultTransition;
            SpiralLength = DesignValue.DefaultSpiral;
        }

        internal void ResetGrades()
        {
            UseGradeLimits = false;
            LimitRoads = LimitRail = true;
            RoadGrade = RoadDefault;
            RailGrade = RailDefault;
        }
    }

    internal sealed class SettingsText : IDictionarySource
    {
        private readonly NoodleSettings settings;
        internal SettingsText(NoodleSettings settings) { this.settings = settings; }
        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors,
            Dictionary<string, int> indexCounts)
        {
            var text = new Dictionary<string, string>
            {
                { settings.GetSettingsLocaleID(), "Noodle" },
                { settings.GetOptionTabLocaleID(NoodleSettings.General), "General" },
                { settings.GetOptionGroupLocaleID(NoodleSettings.Shortcuts), "Keyboard shortcuts" },
                { settings.GetBindingMapLocaleID(), "Noodle" },
                { settings.GetBindingKeyLocaleID(NoodleSettings.ToggleAction), "Toggle Noodle toolbar" },
                { settings.GetBindingKeyHintLocaleID(NoodleSettings.ToggleAction), "Show or hide Noodle’s toolbar." },
                { settings.GetOptionGroupLocaleID(NoodleSettings.Grades), "Grade limits" },
                { settings.GetOptionGroupLocaleID(NoodleSettings.Geometry), "Tool settings" }
            };
            void Add(string key, string name, string description)
            {
                text[settings.GetOptionLabelLocaleID(key)] = name;
                text[settings.GetOptionDescLocaleID(key)] = description;
            }
            void Shortcut(string key, string name, string description)
            {
                Add(key, name, description);
                text[settings.GetBindingKeyLocaleID(key)] = name;
                text[settings.GetBindingKeyHintLocaleID(key)] = description;
            }
            Shortcut(nameof(settings.BuildApply), "Build or apply", "Build or apply the current preview.");
            Shortcut(nameof(settings.Undo), "Undo", "Undo the last Noodle edit.");
            Shortcut(nameof(settings.Redo), "Redo", "Redo the last undone Noodle edit.");
            Add(nameof(settings.PreferToolShortcuts), "Give Noodle shortcuts priority",
                "While Noodle is open, use its tool shortcuts even when the game or another mod uses the same keys. Leave off to keep those shortcuts available.");
            foreach (var tool in settings.ToolBindings())
            {
                string name = tool.Mode == WorkMode.Split ? "Ramp" : tool.Mode == WorkMode.SuperNode ? "Super Node" : tool.Mode.ToString();
                Shortcut(tool.Action, name, $"Switch to {name} while Noodle is open.");
            }
            Add(NoodleSettings.ToggleAction, "Toggle Noodle toolbar",
                "Choose a shortcut to show or hide Noodle. You can always click the bowl in the top left.");
            Add(nameof(settings.Bloss), "Use Bloss transitions",
                "Ease more gently into each bend in Draw, Connect, Merge and Smooth. Turn off to use clothoids.");
            Add(nameof(settings.FullStretch), "Move along the full stretch",
                "Let nearby nodes follow your drag along the full stretch. Turn this off to limit the distance.");
            Add(nameof(settings.MoveReach), "Move reach (m)",
                "Choose how far nearby nodes follow your drag in Elastic mode.");
            Add(nameof(settings.DefaultStep), "Default elevation step (m)",
                "Set the starting step for height and clearance. Type a precise value in Noodle’s settings panel.");
            Add(nameof(settings.AutoCreateRoads), "Automatically create roads with Road Builder",
                RoadBuilderBridge.Loaded ? "Create missing roads in Connect and Merge after picking A and B. Keep Road Builder enabled when loading cities that use them." :
                "Install Road Builder from Paradox Mods and enable it in your playset.");
            Add(nameof(settings.AutoAngle), "Automatic ramp angle",
                $"In Connect, let shared lanes fork at {DesignValue.DefaultAngle}° or more. With Anarchy on, a dedicated lane can continue straight into the ramp.");
            Add(nameof(settings.RampAngle), "Manual ramp angle (°)",
                "Choose how sharply the ramp leaves or joins the road in Connect. Set 0° to follow the lane before bending away.");
            Add(nameof(settings.EndTransitions), "Curve end transitions (%)",
                "In Connect, use more of each curve for a gentler start and finish.");
            Add(nameof(settings.SpiralLength), "Loop spiral length (%)",
                "Set how gently the loop tightens. At 50%, a 100 m loop radius gives a 50 m transition.");
            Add(nameof(settings.UseGradeLimits), "Enable grade limits",
                "Block builds that exceed your chosen road or rail grade. The game’s own checks still apply.");
            Add(nameof(settings.LimitRoads), "Limit road grades",
                "Apply the road limit in all Noodle tools, including ramps and loops, even when Anarchy is on.");
            Add(nameof(settings.RoadGrade), "Maximum road grade (%)",
                "Steepest climb or descent allowed on any part of the road. A 6% grade rises 6 metres over 100 horizontal metres.");
            Add(nameof(settings.LimitRail), "Limit rail grades",
                "Apply the rail limit when editing railway, subway and tram tracks with Noodle.");
            Add(nameof(settings.RailGrade), "Maximum rail grade (%)",
                "Steepest climb or descent allowed on any part of a track. A 1.5% grade rises 1.5 metres over 100 horizontal metres.");
            return text;
        }

        public void Unload() { }
    }
}
