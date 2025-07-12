namespace RealTime.Core {
    using ColossalFramework.Globalization;
    using ColossalFramework.Plugins;
    using ColossalFramework;
    using ICities;
    using RealTime.Config;
    using RealTime.CustomAI;
    using RealTime.Events.Storage;
    using RealTime.Events;
    using RealTime.GameConnection.Patches;
    using RealTime.GameConnection;
    using RealTime.Localization;
    using RealTime.Simulation;
    using RealTime.UI;
    using SkyTools.Configuration;
    using SkyTools.GameTools;
    using SkyTools.Localization;
    using SkyTools.Patching;
    using SkyTools.Storage;
    using SkyTools.Tools;
    using SkyTools.UI;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System;
    using static WorkshopMods;

    public sealed class RealTimeMod : LoadingExtensionBase, IUserMod {
        readonly string modVersion = typeof(RealTimeMod).Assembly.GetName().Version.ToString();
        string modPath;

        static string root() {
            var asm = typeof(RealTimeMod).Assembly;
            foreach (var mod in PluginManager.instance.GetPluginsInfo())
                if (mod.GetAssemblies()?.Contains(asm) == true) return mod.modPath;
            return Path.GetDirectoryName(asm.Location);
        }

        ConfigurationProvider<RealTimeConfig> configProvider;
        RealTimeCore core;
        ConfigUI configUI;
        LocalizationProvider localizationProvider;
        public string Name => "Rush Hour";
        public string Description => "Daily schedules and automatic turning lanes. Version " + modVersion;

        public void OnEnabled() {
            modPath = root();
            Log.SetupDebug(Name, LogCategory.Generic, LogCategory.Simulation);

            Log.Info("The 'Rush Hour' mod has been enabled, version: " + modVersion);
            configProvider = new ConfigurationProvider<RealTimeConfig>(RealTimeConfig.StorageId, Name, () => new RealTimeConfig(latestVersion: true));
            configProvider.LoadDefaultConfiguration();
            localizationProvider = new LocalizationProvider(Name, modPath);
        }

        public void OnDisabled() {
            CloseConfigUI();
            if (configProvider?.IsDefault == true) {
                configProvider.SaveDefaultConfiguration();
            }

            Log.Info("The 'Rush Hour' mod has been disabled.");
        }

        public void OnSettingsUI(UIHelperBase helper) {
            if (helper == null || configProvider == null) return;

            if (configProvider.Configuration == null) {
                Log.Warning("The 'Rush Hour' mod wants to display the configuration page, but the configuration is unexpectedly missing.");
                configProvider.LoadDefaultConfiguration();
            }

            IViewItemFactory itemFactory = new CitiesViewItemFactory(helper);
            CloseConfigUI();
            configUI = ConfigUI.Create(configProvider, itemFactory);
            ApplyLanguage();
        }

        public override void OnLevelLoaded(LoadMode mode) {
            switch (mode) {
                case LoadMode.LoadGame:
                case LoadMode.NewGame:
                case LoadMode.LoadScenario:
                case LoadMode.NewGameFromScenario:
                    break;
                default:
                    return;
            }

            Log.Info($"The 'Rush Hour' mod starts, game mode {mode}.");
            core?.Stop();
            core = null;

            var compatibility = Compatibility.Create(localizationProvider);

            if (compatibility.IsAnyModActive(1420955187UL, WorkshopMods.RealTimeOffline, WorkshopMods.RushHourII, 1637663252UL, 1309008951UL)) {
                MessageBox.Show(Name, "Disable Real Time, Rush Hour II and TM:PE before loading Rush Hour.");
                return;
            }

            bool isNewGame = mode == LoadMode.NewGame || mode == LoadMode.NewGameFromScenario;
            core = RealTimeCore.Run(configProvider, modPath, localizationProvider, isNewGame, compatibility);
            if (core == null) {
                Log.Warning("Showing a warning message to user because the mod isn't working");
                MessageBox.Show(
                    localizationProvider.Translate(TranslationKeys.Warning),
                    localizationProvider.Translate(TranslationKeys.ModNotWorkingMessage));
            } else {
                CheckCompatibility(compatibility);
            }
        }

        public override void OnLevelUnloading() {
            if (core != null) {
                Log.Info("The 'Rush Hour' mod stops.");
                core.Stop();
                core = null;
            }

            configProvider.LoadDefaultConfiguration();
        }

        void CheckCompatibility(Compatibility compatibility) {
            if (core == null) return;

            string message = null;
            bool incompatibilitiesDetected = configProvider.Configuration.ShowIncompatibilityNotifications
                && compatibility.AreAnyIncompatibleModsActive(out message);

            if (core.IsRestrictedMode) {
                message += localizationProvider.Translate(TranslationKeys.RestrictedMode);
            }

            if (incompatibilitiesDetected || core.IsRestrictedMode) {
                Notification.Notify(Name + " - " + localizationProvider.Translate(TranslationKeys.Warning), message);
            }
        }

        void ApplyLanguage() {
            if (!SingletonLite<LocaleManager>.exists) return;

            if (localizationProvider.LoadTranslation(LocaleManager.instance.language)) {
                localizationProvider.SetEnglishUSFormatsState(configProvider.Configuration.UseEnglishUSFormats);
                core?.Translate(localizationProvider);
            }

            configUI?.Translate(localizationProvider);
        }

        void CloseConfigUI() {
            if (configUI != null) {
                configUI.Close();
                configUI = null;
            }
        }
    }

    public sealed class RealTimeStorage : StorageBase {
    }

    sealed class RealTimeCore {
        const string HarmonyId = "local.rushhour.traffic";

        readonly List<IStorageData> storageData = new List<IStorageData>();
        readonly TimeAdjustment timeAdjustment;
        readonly CustomTimeBar timeBar;
        readonly CityEvents eventManager;
        readonly MethodPatcher patcher;
        readonly VanillaEvents vanillaEvents;

        bool isEnabled;

        RealTimeCore(
            TimeAdjustment timeAdjustment,
            CustomTimeBar timeBar,
            CityEvents eventManager,
            MethodPatcher patcher,
            VanillaEvents vanillaEvents) {
            this.timeAdjustment = timeAdjustment;
            this.timeBar = timeBar;
            this.eventManager = eventManager;
            this.patcher = patcher;
            this.vanillaEvents = vanillaEvents;
            isEnabled = true;
        }
        public bool IsRestrictedMode { get; private set; }

        public static RealTimeCore Run(
            ConfigurationProvider<RealTimeConfig> configProvider,
            string rootPath,
            ILocalizationProvider localizationProvider,
            bool setDefaultTime,
            Compatibility compatibility) {
            if (configProvider == null) throw new ArgumentNullException(nameof(configProvider));

            if (string.IsNullOrEmpty(rootPath)) {
                throw new ArgumentException("The root path cannot be null or empty string", nameof(rootPath));
            }

            if (localizationProvider == null) throw new ArgumentNullException(nameof(localizationProvider));

            if (compatibility == null) throw new ArgumentNullException(nameof(compatibility));

            var patches = GetMethodPatches(compatibility);
            var patcher = new MethodPatcher(HarmonyId, patches);

            var appliedPatches = patcher.Apply();
            if (!CheckRequiredMethodPatches(appliedPatches)) {
                Log.Error("The 'Rush Hour' mod failed to perform method redirections for required methods");
                patcher.Revert();
                return null;
            }

            if (StorageBase.CurrentLevelStorage != null) {
                LoadStorageData(new[] { configProvider }, StorageBase.CurrentLevelStorage);
            }

            localizationProvider.SetEnglishUSFormatsState(configProvider.Configuration.UseEnglishUSFormats);

            var timeInfo = new TimeInfo(configProvider.Configuration);
            var buildingManager = new BuildingManagerConnection();
            var randomizer = new GameRandomizer();

            var weatherInfo = new WeatherInfo(new WeatherManagerConnection(), randomizer);

            var gameConnections = new GameConnections(
                timeInfo,
                new CitizenManagerConnection(),
                buildingManager,
                randomizer,
                new TransferManagerConnection(),
                weatherInfo);

            var eventManager = new CityEvents(
                configProvider.Configuration,
                CityEventsLoader.Instance,
                new EventManagerConnection(),
                buildingManager,
                randomizer,
                timeInfo,
                Constants.MaxTravelTime);

            if (!SetupCustomAI(timeInfo, configProvider.Configuration, gameConnections, eventManager, compatibility)) {
                Log.Error("The 'Rush Hour' mod failed to setup the customized AI and will now be deactivated.");
                patcher.Revert();
                return null;
            }

            var timeAdjustment = new TimeAdjustment(configProvider.Configuration);
            var gameDate = timeAdjustment.Enable(setDefaultTime);
            SimulationHandler.CitizenCycle.UpdateFrameDuration();

            CityEventsLoader.Instance.ReloadEvents(rootPath);

            var customTimeBar = new CustomTimeBar();
            customTimeBar.Enable(gameDate);
            customTimeBar.CityEventClick += CustomTimeBarCityEventClick;

            var vanillaEvents = VanillaEvents.Customize();

            var result = new RealTimeCore(timeAdjustment, customTimeBar, eventManager, patcher, vanillaEvents);
            eventManager.EventsChanged += result.CityEventsChanged;

            var statistics = new Statistics(timeInfo, localizationProvider);
            if (statistics.Initialize()) {
                statistics.RefreshUnits();
            } else {
                statistics = null;
            }

            SimulationHandler.NewDay += result.CityEventsChanged;

            SimulationHandler.TimeAdjustment = timeAdjustment;
            SimulationHandler.DayTimeSimulation = new DayTimeSimulation(configProvider.Configuration);
            SimulationHandler.EventManager = eventManager;
            SimulationHandler.WeatherInfo = weatherInfo;
            SimulationHandler.Buildings = BuildingAIPatch.RealTimeAI;
            SimulationHandler.Buildings.UpdateFrameDuration();

            if (appliedPatches.Contains(CitizenManagerPatch.CreateCitizenPatch1)) {
                CitizenManagerPatch.NewCitizenBehavior = new NewCitizenBehavior(randomizer, configProvider.Configuration);
            }

            if (appliedPatches.Contains(BuildingAIPatch.GetColor)) {
                SimulationHandler.Buildings.InitializeLightState();
            }

            SimulationHandler.Statistics = statistics;

            if (appliedPatches.Contains(WorldInfoPanelPatch.UpdateBindings)) {
                WorldInfoPanelPatch.CitizenInfoPanel = CustomCitizenInfoPanel.Enable(ResidentAIPatch.RealTimeAI, localizationProvider);
                WorldInfoPanelPatch.VehicleInfoPanel = CustomVehicleInfoPanel.Enable(ResidentAIPatch.RealTimeAI, localizationProvider);
                WorldInfoPanelPatch.CampusWorldInfoPanel = CustomCampusWorldInfoPanel.Enable(localizationProvider);
            }

            AwakeSleepSimulation.Install(configProvider.Configuration);

            result.storageData.Add(ResidentAIPatch.RealTimeAI.storage());
            result.storageData.Add(eventManager);
            if (StorageBase.CurrentLevelStorage != null) {
                StorageBase.CurrentLevelStorage.GameSaving += result.GameSaving;
                LoadStorageData(result.storageData, StorageBase.CurrentLevelStorage);
            }

            result.storageData.Add(configProvider);
            result.Translate(localizationProvider);
            Traffic.Lanes.start(configProvider.Configuration);
            result.IsRestrictedMode = appliedPatches.Count != patches.Count;

            return result;
        }

        public void Stop() {
            Traffic.Lanes.stop();
            if (!isEnabled) return;

            Log.Info("The 'Rush Hour' mod reverts method patches.");
            patcher.Revert();

            ResidentAIPatch.RealTimeAI = null;
            TouristAIPatch.RealTimeAI = null;
            BuildingAIPatch.RealTimeAI = null;
            BuildingAIPatch.WeatherInfo = null;
            TransferManagerPatch.RealTimeAI = null;
            SimulationHandler.EventManager = null;
            SimulationHandler.DayTimeSimulation = null;
            SimulationHandler.TimeAdjustment = null;
            SimulationHandler.WeatherInfo = null;
            SimulationHandler.Buildings = null;
            SimulationHandler.CitizenCycle = null;
            SimulationHandler.Statistics?.Close();
            SimulationHandler.Statistics = null;
            ParkPatch.SpareTimeBehavior = null;
            OutsideConnectionAIPatch.SpareTimeBehavior = null;
            CitizenManagerPatch.NewCitizenBehavior = null;

            vanillaEvents.Revert();

            timeAdjustment.Disable();
            timeBar.CityEventClick -= CustomTimeBarCityEventClick;
            timeBar.Disable();
            eventManager.EventsChanged -= CityEventsChanged;
            SimulationHandler.NewDay -= CityEventsChanged;

            CityEventsLoader.Instance.Clear();

            AwakeSleepSimulation.Uninstall();

            if (StorageBase.CurrentLevelStorage != null) StorageBase.CurrentLevelStorage.GameSaving -= GameSaving;

            WorldInfoPanelPatch.CitizenInfoPanel?.Disable();
            WorldInfoPanelPatch.CitizenInfoPanel = null;

            WorldInfoPanelPatch.VehicleInfoPanel?.Disable();
            WorldInfoPanelPatch.VehicleInfoPanel = null;

            WorldInfoPanelPatch.CampusWorldInfoPanel?.Disable();
            WorldInfoPanelPatch.CampusWorldInfoPanel = null;

            isEnabled = false;
        }

        public void Translate(ILocalizationProvider localizationProvider) {
            if (localizationProvider == null) throw new ArgumentNullException(nameof(localizationProvider));

            timeBar.Translate(localizationProvider.CurrentCulture);
            UIGraphPatch.Translate(localizationProvider.CurrentCulture);
        }

        static List<IPatch> GetMethodPatches(Compatibility compatibility) {
            var patches = new List<IPatch> {
                BuildingAIPatch.GetConstructionTime,
                Traffic.Cars.patch,
                BuildingAIPatch.HandleWorkers,
                BuildingAIPatch.CommercialSimulation,
                BuildingAIPatch.FishingMarketSimulation,
                BuildingAIPatch.GetColor,
                BuildingAIPatch.CalculateUnspawnPosition,
                BuildingAIPatch.ProduceGoods,
                BuildingAIPatch.TrySpawnBoat,
                ResidentAIPatch.Location,
                ResidentAIPatch.ArriveAtTarget,
                ResidentAIPatch.StartMoving,
                ResidentAIPatch.InstanceSimulationStep,
                TouristAIPatch.Location,
                TransferManagerPatch.AddOutgoingOffer,
                WorldInfoPanelPatch.UpdateBindings,
                UIGraphPatch.MinDataPoints,
                UIGraphPatch.VisibleEndTime,
                UIGraphPatch.BuildLabels,
                WeatherManagerPatch.SimulationStepImpl,
                ParkPatch.DistrictParkSimulation,
                OutsideConnectionAIPatch.DummyTrafficProbability,
            };

            if (compatibility.IsAnyModActive(WorkshopMods.CitizenLifecycleRebalance, WorkshopMods.LifecycleRebalanceRevisited)) {
                Log.Info("The 'Rush Hour' mod will not change the citizens aging because a 'Lifecycle Rebalance' mod is active.");
            } else {
                patches.Add(ResidentAIPatch.UpdateAge);
                patches.Add(ResidentAIPatch.CanMakeBabies);
                patches.Add(CitizenManagerPatch.CreateCitizenPatch1);
                patches.Add(CitizenManagerPatch.CreateCitizenPatch2);
            }

            if (compatibility.IsAnyModActive(
                WorkshopMods.BuildingThemes,
                WorkshopMods.ForceLevelUp,
                WorkshopMods.PloppableRico,
                WorkshopMods.PloppableRicoHighDensityFix,
                WorkshopMods.PloppableRicoRevisited,
                WorkshopMods.PlopTheGrowables)) {
                Log.Info("The 'Rush Hour' mod will not change the building construction and upgrading behavior because some building mod is active.");
            } else {
                patches.Add(BuildingAIPatch.GetUpgradeInfo);
                patches.Add(BuildingAIPatch.CreateBuilding);
            }

            patches.AddRange(TimeControlCompatibility.GetCompatibilityPatches());

            return patches;
        }

        static bool CheckRequiredMethodPatches(HashSet<IPatch> appliedPatches) {
            IPatch[] requiredPatches = {
                Traffic.Cars.patch,
                BuildingAIPatch.HandleWorkers,
                BuildingAIPatch.CommercialSimulation,
                BuildingAIPatch.FishingMarketSimulation,
                ResidentAIPatch.Location,
                ResidentAIPatch.ArriveAtTarget,
                TouristAIPatch.Location,
                TransferManagerPatch.AddOutgoingOffer,
            };

            return requiredPatches.All(appliedPatches.Contains);
        }

        static bool SetupCustomAI(
            TimeInfo timeInfo,
            RealTimeConfig config,
            GameConnections gameConnections,
            CityEvents eventManager,
            Compatibility compatibility) {
            var residentAIConnection = ResidentAIPatch.GetResidentAIConnection();
            if (residentAIConnection == null) return false;

            float travelDistancePerCycle = compatibility.IsAnyModActive(WorkshopMods.RealisticWalkingSpeed)
                ? Constants.AverageTravelDistancePerCycle * 0.583f
                : Constants.AverageTravelDistancePerCycle;

            var spareTimeBehavior = new SpareTimeBehavior(config, timeInfo);
            var travelBehavior = new TravelBehavior(gameConnections.BuildingManager, travelDistancePerCycle);
            var workBehavior = new WorkBehavior(config, gameConnections.Random, gameConnections.BuildingManager, timeInfo, travelBehavior);

            ParkPatch.SpareTimeBehavior = spareTimeBehavior;
            OutsideConnectionAIPatch.SpareTimeBehavior = spareTimeBehavior;

            var buildings = new Buildings(
                config,
                timeInfo,
                gameConnections.BuildingManager,
                new ToolManagerConnection(),
                workBehavior,
                travelBehavior);

            BuildingAIPatch.RealTimeAI = buildings;
            BuildingAIPatch.WeatherInfo = gameConnections.WeatherInfo;
            TransferManagerPatch.RealTimeAI = buildings;

            var residents = new Residents(
                config,
                gameConnections,
                residentAIConnection,
                eventManager,
                buildings,
                workBehavior,
                spareTimeBehavior,
                travelBehavior);

            ResidentAIPatch.RealTimeAI = residents;
            SimulationHandler.CitizenCycle = new CitizenCycle(
                residents, timeInfo, spareTimeBehavior, travelBehavior);

            var touristAIConnection = TouristAIPatch.GetTouristAIConnection();
            if (touristAIConnection == null) return false;

            var tourists = new Tourists(
                config,
                gameConnections,
                touristAIConnection,
                eventManager,
                spareTimeBehavior);

            TouristAIPatch.RealTimeAI = tourists;
            return true;
        }

        static void CustomTimeBarCityEventClick(object sender, CustomTimeBarClickEventArgs e)
            => CameraHelper.NavigateToBuilding(e.CityEventBuildingId, zoomIn: true);

        static void LoadStorageData(IEnumerable<IStorageData> storageData, StorageBase storage) {
            foreach (var item in storageData) {
                storage.Deserialize(item);
            }
        }

        void CityEventsChanged(object sender, EventArgs e) => timeBar.UpdateEventsDisplay(eventManager.AllEvents);

        void GameSaving(object sender, EventArgs e) {
            var storage = (StorageBase)sender;
            foreach (var item in storageData) {
                storage.Serialize(item);
            }
        }
    }

    static class WorkshopMods {
        public const ulong CitizenLifecycleRebalance = 654707599ul;
        public const ulong PloppableRico = 586012417ul;
        public const ulong PloppableRicoHighDensityFix = 1204126182ul;
        public const ulong PlopTheGrowables = 924884948ul;
        public const ulong BuildingThemes = 466158459ul;
        public const ulong ForceLevelUp = 523818382ul;
        public const ulong RealisticWalkingSpeed = 1412844620ul;
        public const ulong RushHourII = 605590542ul;
        public const ulong ClimateControl = 629713122ul;
        public const ulong ExportElectricity = 702070768ul;
        public const ulong DistrictServiceLimit = 649522495ul;
        public const ulong DateChanger = 1729576238ul;
        public const ulong RealTimeOffline = 1749971558ul;
        public const ulong PloppableRicoRevisited = 2016920607ul;
        public const ulong LifecycleRebalanceRevisited = 2027161563ul;
    }

    sealed class Compatibility {
        static readonly ulong[] IncompatibleModIds = {
            RushHourII,
            ClimateControl,
            ExportElectricity,
            DistrictServiceLimit,
            DateChanger,
            RealTimeOffline,
        };
        readonly ILocalizationProvider localizationProvider;
        readonly Dictionary<ulong, PluginManager.PluginInfo> activeMods;

        Compatibility(ILocalizationProvider localizationProvider) {
            this.localizationProvider = localizationProvider;
            activeMods = new Dictionary<ulong, PluginManager.PluginInfo>();
        }

        public static Compatibility Create(ILocalizationProvider localizationProvider) {
            var result = new Compatibility(localizationProvider ?? throw new ArgumentNullException(nameof(localizationProvider)));
            result.Initialize();
            return result;
        }

        public bool AreAnyIncompatibleModsActive(out string message) {
            var incompatibleMods = GetIncompatibleModNames();
            if (incompatibleMods.Count == 0) {
                message = null;
                return false;
            }

            string separator = Environment.NewLine + " - ";
            message = localizationProvider.Translate(TranslationKeys.IncompatibleModsFoundMessage)
                + Environment.NewLine + separator
                + string.Join(separator, incompatibleMods.ToArray())
                + Environment.NewLine + Environment.NewLine;

            return true;
        }

        public bool IsAnyModActive(ulong modId, params ulong[] furtherModIds)
            => activeMods.ContainsKey(modId) || furtherModIds?.Any(activeMods.ContainsKey) == true;

        List<string> GetIncompatibleModNames() {
            var result = new List<string>();
            foreach (ulong modId in IncompatibleModIds) {
                try {
                    if (activeMods.TryGetValue(modId, out var mod)) {
                        result.Add((mod.userModInstance as IUserMod)?.Name ?? mod.publishedFileID.AsUInt64.ToString());
                    }
                } catch (Exception ex) {
                    Log.Warning($"The 'Rush Hour' mod wanted to check compatibility but failed, error message: {ex}");
                }
            }

            return result;
        }

        void Initialize() {
            activeMods.Clear();
            foreach (var plugin in PluginManager.instance.GetPluginsInfo().Where(m => m.isEnabled)) {
                activeMods[plugin.publishedFileID.AsUInt64] = plugin;
            }
        }
    }
}

namespace RealTime {
    internal enum LogCategory {
        None,
        Generic,
        Schedule,
        Movement,
        Events,
        State,
        Simulation,
    }
}
