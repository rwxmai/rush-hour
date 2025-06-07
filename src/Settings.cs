namespace RealTime.Config {
    using SkyTools.Configuration;
    using SkyTools.Tools;
    using SkyTools.UI;

    public sealed class RealTimeConfig : IConfiguration {
        public const string StorageId = "RushHourConfiguration";
        [ConfigItem("1General", "1Other", 6), ConfigItemCheckBox]
        public bool AutomaticLanes { get; set; }
        const int LatestVersion = 3;

        public RealTimeConfig() => ResetToDefaults();

        public RealTimeConfig(bool latestVersion)
            : this() {
            if (latestVersion) {
                Version = LatestVersion;
            }
        }
        public int Version { get; set; }
        [ConfigItem("1General", "0Time", 2), ConfigItemSlider(1, 6, ValueType = SliderValueType.Default)]
        public uint DayTimeSpeed { get; set; }
        [ConfigItem("1General", "0Time", 3), ConfigItemSlider(1, 6, ValueType = SliderValueType.Default)]
        public uint NightTimeSpeed { get; set; }
        [ConfigItem("1General", "0Time", 4), ConfigItemCheckBox]
        public bool IsDynamicDayLengthEnabled { get; set; }
        [ConfigItem("1General", "0Time", 5), ConfigItemCheckBox]
        public bool IsWeekendEnabled { get; set; }
        [ConfigItem("1General", "1Other", 0), ConfigItemComboBox]
        public VirtualCitizensLevel VirtualCitizens { get; set; }
        [ConfigItem("1General", "1Other", 1), ConfigItemCheckBox]
        public bool UseSlowAging { get; set; }
        [ConfigItem("1General", "1Other", 2), ConfigItemCheckBox]
        public bool StopConstructionAtNight { get; set; }
        [ConfigItem("1General", "1Other", 3), ConfigItemSlider(1, 100)]
        public uint ConstructionSpeed { get; set; }
        [ConfigItem("1General", "1Other", 4), ConfigItemCheckBox]
        public bool SwitchOffLightsAtNight { get; set; }
        [ConfigItem("1General", "1Other", 4), ConfigItemSlider(0, 100f, 5f, ValueType = SliderValueType.Default)]
        public float SwitchOffLightsMaxHeight { get; set; }
        [ConfigItem("1General", "1Other", 5), ConfigItemCheckBox]
        public bool CanAbandonJourney { get; set; }
        [ConfigItem("2Quotas", 0), ConfigItemSlider(1, 25)]
        public uint SecondShiftQuota { get; set; }
        [ConfigItem("2Quotas", 1), ConfigItemSlider(1, 25)]
        public uint NightShiftQuota { get; set; }
        [ConfigItem("2Quotas", 2), ConfigItemSlider(0, 100)]
        public uint LunchQuota { get; set; }
        [ConfigItem("2Quotas", 3), ConfigItemSlider(0, 100)]
        public uint LocalBuildingSearchQuota { get; set; }
        [ConfigItem("2Quotas", 4), ConfigItemSlider(0, 50)]
        public uint ShoppingForFunQuota { get; set; }
        [ConfigItem("2Quotas", 5), ConfigItemSlider(0, 100)]
        public uint OnTimeQuota { get; set; }
        [ConfigItem("3Events", 0), ConfigItemCheckBox]
        public bool AreEventsEnabled { get; set; }
        [ConfigItem("3Events", 1), ConfigItemSlider(0, 23.5f, 0.5f, ValueType = SliderValueType.Time)]
        public float EarliestHourEventStartWeekday { get; set; }
        [ConfigItem("3Events", 2), ConfigItemSlider(0, 23.5f, 0.5f, ValueType = SliderValueType.Time)]
        public float LatestHourEventStartWeekday { get; set; }
        [ConfigItem("3Events", 3), ConfigItemSlider(0, 23.5f, 0.5f, ValueType = SliderValueType.Time)]
        public float EarliestHourEventStartWeekend { get; set; }
        [ConfigItem("3Events", 4), ConfigItemSlider(0, 23.5f, 0.5f, ValueType = SliderValueType.Time)]
        public float LatestHourEventStartWeekend { get; set; }
        [ConfigItem("4Time", 0), ConfigItemSlider(4f, 8f, 0.25f, ValueType = SliderValueType.Time)]
        public float WakeUpHour { get; set; }
        [ConfigItem("4Time", 1), ConfigItemSlider(20f, 23.75f, 0.25f, ValueType = SliderValueType.Time)]
        public float GoToSleepHour { get; set; }
        [ConfigItem("4Time", 2), ConfigItemSlider(4, 11, 0.25f, ValueType = SliderValueType.Time)]
        public float WorkBegin { get; set; }
        [ConfigItem("4Time", 3), ConfigItemSlider(12, 20, 0.25f, ValueType = SliderValueType.Time)]
        public float WorkEnd { get; set; }
        [ConfigItem("4Time", 4), ConfigItemCheckBox]
        public bool IsLunchtimeEnabled { get; set; }
        [ConfigItem("4Time", 5), ConfigItemSlider(11, 13, 0.25f, ValueType = SliderValueType.Time)]
        public float LunchBegin { get; set; }
        [ConfigItem("4Time", 6), ConfigItemSlider(13, 15, 0.25f, ValueType = SliderValueType.Time)]
        public float LunchEnd { get; set; }
        [ConfigItem("4Time", 7), ConfigItemSlider(0, 4, 0.25f, ValueType = SliderValueType.Duration)]
        public float MaxOvertime { get; set; }
        [ConfigItem("4Time", 8), ConfigItemSlider(4, 10, 0.25f, ValueType = SliderValueType.Time)]
        public float SchoolBegin { get; set; }
        [ConfigItem("4Time", 9), ConfigItemSlider(11, 16, 0.25f, ValueType = SliderValueType.Time)]
        public float SchoolEnd { get; set; }
        [ConfigItem("4Time", 10), ConfigItemSlider(0, 7, ValueType = SliderValueType.Default)]
        public uint MaxVacationLength { get; set; }
        [ConfigItem("Tools", 0), ConfigItemCheckBox]
        public bool ShowIncompatibilityNotifications { get; set; }
        [ConfigItem("Tools", 1), ConfigItemCheckBox]
        public bool UseEnglishUSFormats { get; set; }

        public void MigrateWhenNecessary() {
            if (Version == 0) {
                SecondShiftQuota = (uint)(SecondShiftQuota * 3.125f);
                NightShiftQuota = (uint)(NightShiftQuota * 3.125f);
            }

            Version = LatestVersion;
        }

        public void Validate() {
            WakeUpHour = FastMath.Clamp(WakeUpHour, 4f, 8f);
            GoToSleepHour = FastMath.Clamp(GoToSleepHour, 20f, 23.75f);

            DayTimeSpeed = FastMath.Clamp(DayTimeSpeed, 1u, 6u);
            NightTimeSpeed = FastMath.Clamp(NightTimeSpeed, 1u, 6u);

            VirtualCitizens = (VirtualCitizensLevel)FastMath.Clamp((int)VirtualCitizens, (int)VirtualCitizensLevel.None, (int)VirtualCitizensLevel.Vanilla);
            ConstructionSpeed = FastMath.Clamp(ConstructionSpeed, 1u, 100u);

            SwitchOffLightsMaxHeight = FastMath.Clamp(SwitchOffLightsMaxHeight, 0f, 100f);

            SecondShiftQuota = FastMath.Clamp(SecondShiftQuota, 1u, 25u);
            NightShiftQuota = FastMath.Clamp(NightShiftQuota, 1u, 25u);
            LunchQuota = FastMath.Clamp(LunchQuota, 0u, 100u);
            LocalBuildingSearchQuota = FastMath.Clamp(LocalBuildingSearchQuota, 0u, 100u);
            ShoppingForFunQuota = FastMath.Clamp(ShoppingForFunQuota, 0u, 50u);
            OnTimeQuota = FastMath.Clamp(OnTimeQuota, 0u, 100u);

            EarliestHourEventStartWeekday = FastMath.Clamp(EarliestHourEventStartWeekday, 0f, 23.5f);
            LatestHourEventStartWeekday = FastMath.Clamp(LatestHourEventStartWeekday, 0f, 23.5f);
            if (LatestHourEventStartWeekday < EarliestHourEventStartWeekday) {
                LatestHourEventStartWeekday = EarliestHourEventStartWeekday;
            }

            EarliestHourEventStartWeekend = FastMath.Clamp(EarliestHourEventStartWeekend, 0f, 23.5f);
            LatestHourEventStartWeekend = FastMath.Clamp(LatestHourEventStartWeekend, 0f, 23.5f);
            if (LatestHourEventStartWeekend < EarliestHourEventStartWeekend) {
                LatestHourEventStartWeekend = EarliestHourEventStartWeekend;
            }

            WorkBegin = FastMath.Clamp(WorkBegin, 4f, 11f);
            WorkEnd = FastMath.Clamp(WorkEnd, 12f, 20f);
            LunchBegin = FastMath.Clamp(LunchBegin, 11f, 13f);
            LunchEnd = FastMath.Clamp(LunchEnd, 13f, 15f);
            SchoolBegin = FastMath.Clamp(SchoolBegin, 4f, 10f);
            SchoolEnd = FastMath.Clamp(SchoolEnd, 11f, 16f);
            MaxOvertime = FastMath.Clamp(MaxOvertime, 0f, 4f);
            MaxVacationLength = FastMath.Clamp(MaxVacationLength, 0u, 7u);
        }

        public void ResetToDefaults() {
            AutomaticLanes = false;
            WakeUpHour = 6f;
            GoToSleepHour = 22f;

            IsDynamicDayLengthEnabled = true;
            DayTimeSpeed = 4;
            NightTimeSpeed = 5;

            VirtualCitizens = VirtualCitizensLevel.Vanilla;
            UseSlowAging = true;
            IsWeekendEnabled = true;
            IsLunchtimeEnabled = true;

            StopConstructionAtNight = true;
            ConstructionSpeed = 50;
            SwitchOffLightsAtNight = true;
            SwitchOffLightsMaxHeight = 40f;
            CanAbandonJourney = true;

            SecondShiftQuota = 13;
            NightShiftQuota = 6;

            LunchQuota = 80;
            LocalBuildingSearchQuota = 60;
            ShoppingForFunQuota = 30;
            OnTimeQuota = 80;

            AreEventsEnabled = true;
            EarliestHourEventStartWeekday = 16f;
            LatestHourEventStartWeekday = 20f;
            EarliestHourEventStartWeekend = 8f;
            LatestHourEventStartWeekend = 22f;

            WorkBegin = 9f;
            WorkEnd = 18f;
            LunchBegin = 12f;
            LunchEnd = 13f;
            MaxOvertime = 2f;
            SchoolBegin = 8f;
            SchoolEnd = 14f;
            MaxVacationLength = 3u;

            ShowIncompatibilityNotifications = true;
        }
    }

    public enum VirtualCitizensLevel {
        None,
        Vanilla,
    }
}

namespace RealTime.UI {
    using RealTime.Config;
    using SkyTools.Configuration;
    using SkyTools.Localization;
    using SkyTools.UI;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using System;

    sealed class ConfigUI {
        const string ResetToDefaultsId = "ResetToDefaults";
        const string UseForNewGamesId = "UseForNewGames";
        const string ToolsId = "Tools";
        readonly ConfigurationProvider<RealTimeConfig> configProvider;
        readonly IEnumerable<IViewItem> viewItems;

        ConfigUI(ConfigurationProvider<RealTimeConfig> configProvider, IEnumerable<IViewItem> viewItems) {
            this.configProvider = configProvider;
            this.viewItems = viewItems;
            this.configProvider.Changed += ConfigProviderChanged;
        }

        public static ConfigUI Create(ConfigurationProvider<RealTimeConfig> configProvider, IViewItemFactory itemFactory) {
            if (configProvider == null) throw new ArgumentNullException(nameof(configProvider));

            if (itemFactory == null) throw new ArgumentNullException(nameof(itemFactory));

            if (configProvider.Configuration == null) {
                throw new InvalidOperationException("The configuration provider has no configuration yet");
            }

            var viewItems = new List<IViewItem>();
            CreateViewItems(configProvider, itemFactory, viewItems);

            var result = new ConfigUI(configProvider, viewItems);

            var toolsTab = viewItems.OfType<IContainerViewItem>().FirstOrDefault(i => i.Id == ToolsId);
            if (toolsTab == null) {
                toolsTab = itemFactory.CreateTabItem(ToolsId);
                viewItems.Add(toolsTab);
            }

            var resetButton = itemFactory.CreateButton(toolsTab, ResetToDefaultsId, result.ResetToDefaults);
            viewItems.Add(resetButton);
            var newGameConfigButton = itemFactory.CreateButton(toolsTab, UseForNewGamesId, result.UseForNewGames);
            viewItems.Add(newGameConfigButton);

            return result;
        }

        public void Close() => configProvider.Changed -= ConfigProviderChanged;

        public void Translate(ILocalizationProvider localizationProvider) {
            foreach (var item in viewItems) {
                item.Translate(localizationProvider);
            }
        }

        static void CreateViewItems(ConfigurationProvider<RealTimeConfig> configProvider, IViewItemFactory itemFactory, ICollection<IViewItem> viewItems) {
            var properties = configProvider.Configuration.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => new { Property = p, Attribute = GetCustomItemAttribute<ConfigItemAttribute>(p) })
                .Where(v => v.Attribute != null);

            foreach (var tab in properties.GroupBy(p => p.Attribute.TabId).OrderBy(p => p.Key)) {
                var tabItem = itemFactory.CreateTabItem(tab.Key);
                viewItems.Add(tabItem);

                foreach (var group in tab.GroupBy(p => p.Attribute.GroupId).OrderBy(p => p.Key)) {
                    IContainerViewItem containerItem;
                    if (string.IsNullOrEmpty(group.Key)) {
                        containerItem = tabItem;
                    } else {
                        containerItem = itemFactory.CreateGroup(tabItem, group.Key);
                        viewItems.Add(containerItem);
                    }

                    foreach (var item in group.OrderBy(i => i.Attribute.Order)) {
                        var viewItem = CreateViewItem(containerItem, item.Property, configProvider, itemFactory);
                        if (viewItem != null) {
                            viewItems.Add(viewItem);
                        }
                    }
                }
            }
        }

        static IViewItem CreateViewItem(
            IContainerViewItem container,
            PropertyInfo property,
            ConfigurationProvider<RealTimeConfig> configProvider,
            IViewItemFactory itemFactory) {
            object Config() => configProvider.Configuration;

            switch (GetCustomItemAttribute<ConfigItemUIBaseAttribute>(property)) {
                case ConfigItemSliderAttribute slider when property.PropertyType.IsPrimitive:
                    if (property.PropertyType == typeof(bool) || property.PropertyType == typeof(IntPtr)
                        || property.PropertyType == typeof(UIntPtr) || property.PropertyType == typeof(char)) {
                        goto default;
                    }

                    return itemFactory.CreateSlider(
                        container,
                        property.Name,
                        property,
                        Config,
                        slider.Min,
                        slider.Max,
                        slider.Step,
                        slider.ValueType,
                        slider.DisplayMultiplier);
                case ConfigItemCheckBoxAttribute _ when property.PropertyType == typeof(bool):
                    return itemFactory.CreateCheckBox(container, property.Name, property, Config);
                case ConfigItemComboBoxAttribute _ when property.PropertyType.IsEnum:
                    return itemFactory.CreateComboBox(container, property.Name, property, Config, Enum.GetNames(property.PropertyType));
                default:
                    return null;
            }
        }

        static T GetCustomItemAttribute<T>(PropertyInfo property, bool inherit = false)
            where T : Attribute
            => (T)property.GetCustomAttributes(typeof(T), inherit).FirstOrDefault();

        void ResetToDefaults() {
            configProvider.Configuration.ResetToDefaults();
            RefreshAllItems();
        }

        void UseForNewGames() => configProvider.SaveDefaultConfiguration();

        void ConfigProviderChanged(object sender, EventArgs e) => RefreshAllItems();

        void RefreshAllItems() {
            foreach (var item in viewItems.OfType<IValueViewItem>()) {
                item.Refresh();
            }
        }
    }
}

namespace RealTime.Localization {
    static class TranslationKeys {
        public const string Tooltip = "Tooltip";
        public const string Warning = "Warning";
        public const string RestrictedMode = "RestrictedModeMessage";
        public const string ModNotWorkingMessage = "ModNotWorkingMessage";
        public const string IncompatibleModsFoundMessage = "IncompatibleModsFoundMessage";
        public const string Minutes = "Minutes";
        public const string ScheduledAction = "ScheduledAction";
        public const string NextScheduledAction = "NextScheduledAction";
        public const string WorkShiftKey = "WorkShift";
        public const string WorkStatusOnVacation = "WorkStatus.OnVacation";
        public const string AcademicYearDaysLeft = "AcademicYear.DaysLeft";
        public const string AcademicYearHoursLeft = "AcademicYear.HoursLeft";
        public const string AcademicYearEndsSoon = "AcademicYear.EndsSoon";
    }
}
