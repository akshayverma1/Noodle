using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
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
    public sealed class NoodleSettings : ModSetting
    {
        internal const string General = "General", Grades = "GradeLimits", Geometry = "Geometry";
        internal const string Shortcuts = "Shortcuts", ToggleAction = nameof(ToggleToolbar);
        internal const float RoadDefault = 6, RailDefault = 1.5f;
        internal const float MaxPercent = 100;
        internal const double GradeStep = .1;

        public NoodleSettings(IMod mod) : base(mod) => SetDefaults();

        [SettingsUISection(General, Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.N, ToggleAction, ctrl: true, shift: true)]
        public ProxyBinding ToggleToolbar { get; set; }

        [SettingsUISection(General, Geometry)]
        public bool Bloss { get; set; }

        [SettingsUISection(General, Geometry)]
        [SettingsUISlider(min = 0, max = 2000, step = DesignValue.ReachStep, unit = Unit.kFloatTwoFractions, updateOnDragEnd = true)]
        public float MoveReach { get; set; }

        [SettingsUISection(General, Geometry)]
        public bool AutoAngle { get; set; }

        [SettingsUISection(General, Geometry)]
        [SettingsUISlider(min = 0, max = (float)DesignValue.MaxAngle, step = (float)DesignValue.AngleStep,
            unit = Unit.kFloatTwoFractions, updateOnDragEnd = true)]
        public float RampAngle { get; set; }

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
            ResetGeometry();
            ResetGrades();
        }

        internal void ResetGeometry()
        {
            Bloss = false;
            MoveReach = 0;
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
                { settings.GetOptionGroupLocaleID(NoodleSettings.Shortcuts), "Keyboard shortcut" },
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
            Add(NoodleSettings.ToggleAction, "Toggle Noodle toolbar",
                "Choose a shortcut to show or hide Noodle. You can always click the bowl in the top left.");
            Add(nameof(settings.Bloss), "Use Bloss transitions",
                "Ease more gently into each bend in Draw, Connect, Merge and Smooth. Turn off to use clothoids.");
            Add(nameof(settings.MoveReach), "Move reach (m)",
                "Choose how far nearby nodes follow your drag. Set 0 for the whole stretch.");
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
