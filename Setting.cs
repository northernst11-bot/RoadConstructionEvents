using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;
using Game.UI;

namespace RoadConstructionEvents
{
    [FileLocation(Mod.kModName)]
    [SettingsUIGroupOrder(kMainGroup, kClosureGroup, kTrafficGroup, kVisualGroup, kAdvancedGroup)]
    [SettingsUIShowGroupName(kMainGroup, kClosureGroup, kTrafficGroup, kVisualGroup, kAdvancedGroup)]
    public class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kMainGroup = "Main";
        public const string kClosureGroup = "ClosureSchedule";
        public const string kTrafficGroup = "TrafficRules";
        public const string kVisualGroup = "Visuals";
        public const string kAdvancedGroup = "Advanced";

        public Setting(IMod mod) : base(mod)
        {
        }

        [SettingsUISection(kSection, kMainGroup)]
        public bool Enabled { get; set; } = true;

        [SettingsUISection(kSection, kClosureGroup)]
        [SettingsUISlider(min = 0f, max = 8f, step = 1f)]
        public float ActiveClosureCount { get; set; } = 3f;

        [SettingsUISection(kSection, kClosureGroup)]
        [SettingsUISlider(min = 15f, max = 1800f, step = 15f, unit = "s")]
        public float ClosureDurationSeconds { get; set; } = 240f;

        [SettingsUISection(kSection, kClosureGroup)]
        [SettingsUISlider(min = 5f, max = 900f, step = 5f, unit = "s")]
        public float TimeBetweenStartsSeconds { get; set; } = 60f;

        [SettingsUISection(kSection, kClosureGroup)]
        [SettingsUISlider(min = 0f, max = 1800f, step = 15f, unit = "s")]
        public float ReopenCooldownSeconds { get; set; } = 300f;

        [SettingsUISection(kSection, kClosureGroup)]
        public bool UseRoadConditionSelection { get; set; } = true;

        [SettingsUISection(kSection, kClosureGroup)]
        public bool ConditionDrivenClosureCount { get; set; } = false;

        [SettingsUISection(kSection, kClosureGroup)]
        [SettingsUISlider(min = 0f, max = 2f, step = 0.05f)]
        public float RoadConditionClosureThreshold { get; set; } = 0.3f;

        [SettingsUISection(kSection, kClosureGroup)]
        public bool MergeNearbyConstructionSites { get; set; } = true;

        [SettingsUISection(kSection, kClosureGroup)]
        [SettingsUISlider(min = 40f, max = 300f, step = 10f, unit = "m")]
        public float ConstructionMergeRadiusMeters { get; set; } = 120f;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool SingleLaneOnly { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool RequireMultipleCarLanes { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool HardLaneClosure { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool BlockLaneConnections { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool AvoidParkingAndAccessRoads { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool AvoidMiddleLaneClosures { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool AvoidBikeLanes { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool UseForbiddenPathCost { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool UseFullLaneBlockage { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool UsePhysicalLaneBlockers { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool WaitForSupportBeforeTrafficControl { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool TemporaryAlternatingSignals { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        [SettingsUISlider(min = 30f, max = 300f, step = 15f, unit = "s")]
        public float SupportArrivalTimeoutSeconds { get; set; } = 150f;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool AllowHighwayClosures { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        public bool AvoidOutsideConnections { get; set; } = true;

        [SettingsUISection(kSection, kTrafficGroup)]
        [SettingsUISlider(min = 10f, max = 500f, step = 10f, unit = "m")]
        public float MinimumRoadLengthMeters { get; set; } = 60f;

        public bool EmergencyCorridorEnabled { get; set; } = false;

        public float EmergencyCorridorRadiusMeters { get; set; } = 70f;

        public float EmergencyCorridorSideNudge { get; set; } = 0.42f;

        public float EmergencyCorridorYieldSpeedKmh { get; set; } = 12f;

        [SettingsUISection(kSection, kVisualGroup)]
        public bool ShowClosureIcons { get; set; } = true;

        [SettingsUISection(kSection, kVisualGroup)]
        public bool UseBottleneckIcon { get; set; } = false;

        [SettingsUISection(kSection, kVisualGroup)]
        public bool ShowConstructionProps { get; set; } = true;

        [SettingsUISection(kSection, kVisualGroup)]
        public bool UseGeneratedConstructionProps { get; set; } = true;

        [SettingsUISection(kSection, kVisualGroup)]
        [SettingsUISlider(min = 0f, max = 24f, step = 1f)]
        public float ConstructionPropCount { get; set; } = 8f;

        [SettingsUISection(kSection, kVisualGroup)]
        public bool FullSegmentWorkZones { get; set; } = true;

        [SettingsUISection(kSection, kVisualGroup)]
        public bool ShowRoadDamageVisuals { get; set; } = true;

        [SettingsUISection(kSection, kVisualGroup)]
        public bool IncludeEquipmentProps { get; set; } = true;

        [SettingsUISection(kSection, kVisualGroup)]
        public bool ShowConstructionSupportVehicle { get; set; } = true;

        [SettingsUISection(kSection, kVisualGroup)]
        public bool ShowPoliceSupportVehicle { get; set; } = true;

        [SettingsUISection(kSection, kAdvancedGroup)]
        [SettingsUISlider(min = 32f, max = 4096f, step = 32f)]
        public float CandidateScanLimit { get; set; } = 512f;

        [SettingsUISection(kSection, kAdvancedGroup)]
        [SettingsUISlider(min = 1f, max = 999999f, step = 1f)]
        public float RandomSeed { get; set; } = 92731f;

        [SettingsUISection(kSection, kAdvancedGroup)]
        public bool RestoreWhenDisabled { get; set; } = true;

        [SettingsUISection(kSection, kAdvancedGroup)]
        public bool CleanupOrphanedClosuresOnLoad { get; set; } = true;

        public override void SetDefaults()
        {
            Enabled = true;
            ActiveClosureCount = 3f;
            ClosureDurationSeconds = 240f;
            TimeBetweenStartsSeconds = 60f;
            ReopenCooldownSeconds = 300f;
            UseRoadConditionSelection = true;
            ConditionDrivenClosureCount = false;
            RoadConditionClosureThreshold = 0.3f;
            MergeNearbyConstructionSites = true;
            ConstructionMergeRadiusMeters = 120f;
            SingleLaneOnly = true;
            RequireMultipleCarLanes = true;
            HardLaneClosure = true;
            BlockLaneConnections = true;
            AvoidParkingAndAccessRoads = true;
            AvoidMiddleLaneClosures = true;
            AvoidBikeLanes = true;
            UseForbiddenPathCost = true;
            UseFullLaneBlockage = true;
            UsePhysicalLaneBlockers = true;
            WaitForSupportBeforeTrafficControl = true;
            TemporaryAlternatingSignals = true;
            SupportArrivalTimeoutSeconds = 150f;
            AllowHighwayClosures = true;
            AvoidOutsideConnections = true;
            MinimumRoadLengthMeters = 60f;
            EmergencyCorridorEnabled = false;
            EmergencyCorridorRadiusMeters = 70f;
            EmergencyCorridorSideNudge = 0.42f;
            EmergencyCorridorYieldSpeedKmh = 12f;
            ShowClosureIcons = true;
            UseBottleneckIcon = false;
            ShowConstructionProps = true;
            UseGeneratedConstructionProps = true;
            ConstructionPropCount = 8f;
            FullSegmentWorkZones = true;
            ShowRoadDamageVisuals = true;
            IncludeEquipmentProps = true;
            ShowConstructionSupportVehicle = true;
            ShowPoliceSupportVehicle = true;
            CandidateScanLimit = 512f;
            RandomSeed = 92731f;
            RestoreWhenDisabled = true;
            CleanupOrphanedClosuresOnLoad = true;
        }
    }

    public class Locale : IDictionarySource
    {
        private readonly Setting m_Setting;

        public Locale(Setting setting, Dictionary<string, string> translations)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "Road Construction Events" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "Road Construction" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kMainGroup), "Main" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kClosureGroup), "Closure Schedule" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kTrafficGroup), "Traffic Rules" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kVisualGroup), "Visuals" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kAdvancedGroup), "Advanced" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Enabled)), "Enable Road Construction" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Enabled)), "Randomly closes selected road segments and restores them after the construction timer ends." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ActiveClosureCount)), "Active Road Closures" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ActiveClosureCount)), "Maximum number of road segments under construction at the same time. Condition-driven selection still respects this limit." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ClosureDurationSeconds)), "Closure Duration" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ClosureDurationSeconds)), "How long each road segment stays under construction." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.TimeBetweenStartsSeconds)), "Time Between New Closures" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.TimeBetweenStartsSeconds)), "Minimum delay before another road segment can enter construction." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ReopenCooldownSeconds)), "Reopen Cooldown" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ReopenCooldownSeconds)), "Prevents the same road from being selected again immediately after reopening." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.UseRoadConditionSelection)), "Use Road Condition" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.UseRoadConditionSelection)), "Prioritizes worn or damaged roads when choosing new construction sites." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ConditionDrivenClosureCount)), "Condition Driven Count" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ConditionDrivenClosureCount)), "When enabled, road condition can fill the active closure limit faster. Leave off for old-build pacing with nearby-road clustering." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RoadConditionClosureThreshold)), "Bad Road Threshold" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RoadConditionClosureThreshold)), "Minimum road wear score needed for condition-driven work zones. Lower values create many more closures." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.MergeNearbyConstructionSites)), "Merge Nearby Sites" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.MergeNearbyConstructionSites)), "When one selected road is near another bad road or active work zone, starts nearby closures together so they feel like one larger construction project." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ConstructionMergeRadiusMeters)), "Merge Radius" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ConstructionMergeRadiusMeters)), "How close road work needs to be before it clusters into a larger construction site." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.SingleLaneOnly)), "Single Lane Closures" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.SingleLaneOnly)), "Closes one car lane on each selected road instead of every lane on the road." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RequireMultipleCarLanes)), "Avoid One-Lane Roads" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RequireMultipleCarLanes)), "Skips roads where closing one lane would effectively close the whole road." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.HardLaneClosure)), "Hard Lane Closure" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.HardLaneClosure)), "Marks the closed lane as restricted so traffic should route around it instead of crawling through it." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.BlockLaneConnections)), "Block Lane Entry Paths" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.BlockLaneConnections)), "Also blocks turn and merge connections that lead into the closed lane." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AvoidParkingAndAccessRoads)), "Avoid Lots And Driveways" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AvoidParkingAndAccessRoads)), "Skips parking-lot, garage, building-owned, and driveway access lanes." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AvoidMiddleLaneClosures)), "Avoid Middle Lanes" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AvoidMiddleLaneClosures)), "Prefers the outside lane for construction so closures do not appear in the middle of the road." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AvoidBikeLanes)), "Avoid Bike Lanes" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AvoidBikeLanes)), "Skips dedicated bike lanes and avoids edge car lanes beside bike lanes when another car lane is available." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.UseForbiddenPathCost)), "Force Detours" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.UseForbiddenPathCost)), "Adds the game's forbidden lane cost so new routes strongly avoid closed roads." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.UseFullLaneBlockage)), "Full Lane Blockage" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.UseFullLaneBlockage)), "Marks the entire lane as blocked, making cars treat it like a real obstruction." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.UsePhysicalLaneBlockers)), "Physical Lane Blockers" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.UsePhysicalLaneBlockers)), "Adds invisible lane blockers to the closed lane so the game treats the work zone more like stopped vehicles or accident blockers." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.WaitForSupportBeforeTrafficControl)), "Wait For Support Vehicles" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.WaitForSupportBeforeTrafficControl)), "Keeps cones and hard lane blockers hidden until dispatched police or maintenance vehicles arrive, when those services are available." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.TemporaryAlternatingSignals)), "Temporary Alternating Signals" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.TemporaryAlternatingSignals)), "Tests a hidden one-lane work-zone layout with temporary lights so traffic can use the open lane in alternating directions." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.SupportArrivalTimeoutSeconds)), "Support Wait Timeout" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.SupportArrivalTimeoutSeconds)), "Maximum time a work zone waits for dispatched support before it starts anyway." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AllowHighwayClosures)), "Allow Highway Closures" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AllowHighwayClosures)), "Includes highway lanes in smart repair selection. Highways that report perfect condition still get a fallback repair score so they can be selected." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AvoidOutsideConnections)), "Avoid Outside Connections" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AvoidOutsideConnections)), "Avoids roads and lanes that connect directly to the outside world." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.MinimumRoadLengthMeters)), "Minimum Road Length" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.MinimumRoadLengthMeters)), "Shorter road pieces are ignored so tiny junction stubs are not constantly selected." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ShowClosureIcons)), "Show Closure Icons" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ShowClosureIcons)), "Places a warning icon over each road segment under construction." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.UseBottleneckIcon)), "Use Bottleneck Icon" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.UseBottleneckIcon)), "Uses the traffic bottleneck warning icon instead of the road connection warning icon." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ShowConstructionProps)), "Show Construction Props" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ShowConstructionProps)), "Places cones, barriers, signs, and equipment assets on closed lanes when matching built-in prefabs are available." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.UseGeneratedConstructionProps)), "Use Generated Props" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.UseGeneratedConstructionProps)), "Creates visible runtime cones, barricades, and small maintenance vehicles when built-in construction assets are unavailable or invisible." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ConstructionPropCount)), "Cone Line Density" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ConstructionPropCount)), "Controls how many cones are placed in the lane closure taper and along the closed lane edge." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.FullSegmentWorkZones)), "Full Segment Work Zones" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.FullSegmentWorkZones)), "Extends construction visuals from near one junction to near the next instead of keeping the work zone short." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ShowRoadDamageVisuals)), "Road Damage Visuals" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ShowRoadDamageVisuals)), "Adds darker repair patches, cut marks, and crack details inside the closed lane." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.IncludeEquipmentProps)), "Include Equipment Props" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.IncludeEquipmentProps)), "Adds one larger construction or maintenance asset to the work zone when the game exposes a suitable static prefab." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ShowConstructionSupportVehicle)), "Dispatch Construction Vehicle" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ShowConstructionSupportVehicle)), "Requests a real maintenance vehicle for closures only when the city has available road maintenance capacity." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ShowPoliceSupportVehicle)), "Dispatch Police Vehicle" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ShowPoliceSupportVehicle)), "Requests a real police support vehicle for closures only when the city has an available patrol car." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.CandidateScanLimit)), "Candidate Scan Limit" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.CandidateScanLimit)), "Caps how many random roads are checked when looking for the next closure." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RandomSeed)), "Random Seed" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RandomSeed)), "Change this to get a different construction pattern." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RestoreWhenDisabled)), "Restore Roads When Disabled" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RestoreWhenDisabled)), "Immediately reopens any roads this mod closed when the mod is turned off." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.CleanupOrphanedClosuresOnLoad)), "Cleanup Old Stuck Closures" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.CleanupOrphanedClosuresOnLoad)), "On load, repairs lane data left behind by older test builds so roads do not stay permanently closed." },
            };
        }

        public void Unload()
        {
        }
    }

    public static class Locales
    {
        public static Dictionary<string, string> EN => new Dictionary<string, string>();
        public static Dictionary<string, string> ZH => EN;
        public static Dictionary<string, string> FR => EN;
        public static Dictionary<string, string> DE => EN;
        public static Dictionary<string, string> IT => EN;
        public static Dictionary<string, string> JA => EN;
        public static Dictionary<string, string> KO => EN;
        public static Dictionary<string, string> PL => EN;
        public static Dictionary<string, string> RU => EN;
        public static Dictionary<string, string> PT_BR => EN;
        public static Dictionary<string, string> ES => EN;
    }
}
