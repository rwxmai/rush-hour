namespace RealTime.CustomAI {
    using RealTime.Config;
    using RealTime.GameConnection;
    using RealTime.Simulation;
    using System.Collections.Generic;
    using System.Linq;
    using System;
    using static Constants;

    sealed class Buildings {
        const int ConstructionSpeedPaused = 10880;
        const int ConstructionSpeedMinimum = 1088;
        const int StepMask = 0xFF;
        const int BuildingStepSize = 192;
        const int ConstructionRestrictionThreshold1 = 100;
        const int ConstructionRestrictionThreshold2 = 1_000;
        const int ConstructionRestrictionThreshold3 = 10_000;
        const int ConstructionRestrictionStep1 = MaximumBuildingsInConstruction / 10;
        const int ConstructionRestrictionStep2 = MaximumBuildingsInConstruction / 5;
        const int ConstructionRestrictionScale2 = ConstructionRestrictionThreshold2 / (ConstructionRestrictionStep2 - ConstructionRestrictionStep1);
        const int ConstructionRestrictionScale3 = ConstructionRestrictionThreshold3 / (MaximumBuildingsInConstruction - ConstructionRestrictionStep2);
        static readonly string[] BannedEntertainmentBuildings = { "parking", "garage", "car park" };
        readonly TimeSpan lightStateCheckInterval = TimeSpan.FromSeconds(15);
        readonly RealTimeConfig config;
        readonly ITimeInfo timeInfo;
        readonly IBuildingManagerConnection buildingManager;
        readonly ToolManagerConnection toolManager;
        readonly WorkBehavior workBehavior;
        readonly TravelBehavior travelBehavior;
        readonly bool[] lightStates;
        readonly byte[] reachingTroubles;
        readonly HashSet<ushort>[] buildingsInConstruction;

        int lastProcessedMinute = -1;
        bool freezeProblemTimers;

        uint lastConfigConstructionSpeedValue;
        double constructionSpeedValue;

        int lightStateCheckFramesInterval;
        int lightStateCheckCounter;
        ushort lightCheckStep;

        public Buildings(
            RealTimeConfig config,
            ITimeInfo timeInfo,
            IBuildingManagerConnection buildingManager,
            ToolManagerConnection toolManager,
            WorkBehavior workBehavior,
            TravelBehavior travelBehavior) {
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            this.timeInfo = timeInfo ?? throw new ArgumentNullException(nameof(timeInfo));
            this.buildingManager = buildingManager ?? throw new ArgumentNullException(nameof(buildingManager));
            this.toolManager = toolManager ?? throw new ArgumentNullException(nameof(toolManager));
            this.workBehavior = workBehavior ?? throw new ArgumentNullException(nameof(workBehavior));
            this.travelBehavior = travelBehavior ?? throw new ArgumentNullException(nameof(travelBehavior));

            lightStates = new bool[buildingManager.GetMaxBuildingsCount()];
            for (int i = 0; i < lightStates.Length; ++i) {
                lightStates[i] = true;
            }

            reachingTroubles = new byte[lightStates.Length];

            var preallocated = Enumerable.Range(0, MaximumBuildingsInConstruction * 2).Select(v => (ushort)v).ToList();
            buildingsInConstruction = new[] {
                new HashSet<ushort>(preallocated),
                new HashSet<ushort>(preallocated),
                new HashSet<ushort>(preallocated),
                new HashSet<ushort>(preallocated),
            };

            for (int i = 0; i < buildingsInConstruction.Length; ++i) {
                buildingsInConstruction[i].Clear();
            }
        }

        public int GetConstructionTime() {
            if ((toolManager.GetCurrentMode() & ItemClass.Availability.AssetEditor) != 0) return 0;

            if (config.ConstructionSpeed != lastConfigConstructionSpeedValue) {
                lastConfigConstructionSpeedValue = config.ConstructionSpeed;
                double inverted = 101d - lastConfigConstructionSpeedValue;
                constructionSpeedValue = inverted * inverted * inverted / 1_000_000d;
            }

            return timeInfo.IsNightTime && config.StopConstructionAtNight
                ? ConstructionSpeedPaused
                : (int)(ConstructionSpeedMinimum * constructionSpeedValue);
        }

        public bool CanBuildOrUpgrade(ItemClass.Service buildingZone, ushort buildingId = 0) {
            int index;
            switch (buildingZone) {
                case ItemClass.Service.Residential:
                    index = 0;
                    break;
                case ItemClass.Service.Commercial:
                    index = 1;
                    break;
                case ItemClass.Service.Industrial:
                    index = 2;
                    break;
                case ItemClass.Service.Office:
                    index = 3;
                    break;
                default:
                    return true;
            }

            var buildings = buildingsInConstruction[index];
            buildings.RemoveWhere(IsBuildingCompletedOrMissing);

            int allowedCount = GetAllowedConstructingUpradingCount(buildingManager.GeBuildingsCount());
            bool result = buildings.Count < allowedCount;
            if (result && buildingId != 0) {
                buildings.Add(buildingId);
            }

            return result;
        }

        public void RegisterConstructingBuilding(ushort buildingId, ItemClass.Service buildingZone) {
            switch (buildingZone) {
                case ItemClass.Service.Residential:
                    buildingsInConstruction[0].Add(buildingId);
                    return;
                case ItemClass.Service.Commercial:
                    buildingsInConstruction[1].Add(buildingId);
                    return;
                case ItemClass.Service.Industrial:
                    buildingsInConstruction[2].Add(buildingId);
                    return;
                case ItemClass.Service.Office:
                    buildingsInConstruction[3].Add(buildingId);
                    return;
            }
        }

        // a closed shop shouldn't lose customers just because everyone is asleep
        bool frozen() => timeInfo.IsNightTime || timeInfo.Now.Minute % ProblemTimersInterval != 0 || freezeProblemTimers;

        public void ProcessBuildingProblems(ushort id, byte old) {
            if (frozen()) buildingManager.SetOutgoingProblemTimer(id, old);
        }

        public void ProcessWorkerProblems(ushort id, byte old) {
            if (frozen()) buildingManager.SetWorkersProblemTimer(id, old);
        }

        public void InitializeLightState() {
            for (ushort i = 0; i <= StepMask; i++) {
                UpdateLightState(i, updateBuilding: false);
            }
        }

        public void UpdateFrameDuration() {
            lightStateCheckFramesInterval = (int)(lightStateCheckInterval.TotalHours / timeInfo.HoursPerFrame);
            if (lightStateCheckFramesInterval == 0) {
                ++lightStateCheckFramesInterval;
            }
        }

        public void ProcessFrame(uint frameIndex) {
            UpdateReachingTroubles(frameIndex & StepMask);
            UpdateLightState();

            if ((frameIndex & StepMask) != 0) return;

            int currentMinute = timeInfo.Now.Minute;
            if (lastProcessedMinute != currentMinute) {
                lastProcessedMinute = currentMinute;
                freezeProblemTimers = false;
            } else {
                freezeProblemTimers = true;
            }
        }

        public bool ShouldSwitchBuildingLightsOff(ushort buildingId) => config.SwitchOffLightsAtNight && !lightStates[buildingId];

        public bool IsEntertainmentTarget(ushort buildingId) {
            if (buildingId == 0) return true;

            if (!buildingManager.BuildingHasFlags(buildingId, Building.Flags.Active)) return false;

            var buildingService = buildingManager.GetBuildingService(buildingId);
            if (buildingService == ItemClass.Service.VarsitySports) {
                return false;
            }

            string className = buildingManager.GetBuildingClassName(buildingId);
            if (string.IsNullOrEmpty(className)) return true;

            for (int i = 0; i < BannedEntertainmentBuildings.Length; ++i) {
                if (className.IndexOf(BannedEntertainmentBuildings[i], 0, StringComparison.OrdinalIgnoreCase) >= 0) return false;
            }

            return true;
        }

        public bool IsShoppingTarget(ushort buildingId) {
            if (buildingId == 0) return true;

            if (!buildingManager.BuildingHasFlags(buildingId, Building.Flags.Active)) return false;

            var buildingService = buildingManager.GetBuildingService(buildingId);
            if (buildingService == ItemClass.Service.VarsitySports) {
                return false;
            } else if (buildingService == ItemClass.Service.Monument) {
                return buildingManager.IsRealUniqueBuilding(buildingId);
            } else {
                return true;
            }
        }

        public bool IsBuildingActive(ushort buildingId) => buildingManager.BuildingHasFlags(buildingId, Building.Flags.Active);

        public bool IsNoiseRestricted(ushort buildingId, ushort currentBuildingId = 0) {
            if (buildingManager.GetBuildingSubService(buildingId) != ItemClass.SubService.CommercialLeisure) return false;

            float currentHour = timeInfo.CurrentHour;
            if (currentHour >= config.GoToSleepHour || currentHour <= config.WakeUpHour) return buildingManager.IsBuildingNoiseRestricted(buildingId);

            if (currentBuildingId == 0) return false;

            float travelTime = travelBehavior.GetEstimatedTravelTime(currentBuildingId, buildingId);
            if (travelTime == 0) return false;

            float arriveHour = (float)timeInfo.Now.AddHours(travelTime).TimeOfDay.TotalHours;
            if (arriveHour >= config.GoToSleepHour || arriveHour <= config.WakeUpHour) return buildingManager.IsBuildingNoiseRestricted(buildingId);

            return false;
        }

        public void RegisterReachingTrouble(ushort buildingId) {
            ref byte trouble = ref reachingTroubles[buildingId];
            if (trouble < 255) {
                trouble = (byte)Math.Min(255, trouble + 10);
                buildingManager.UpdateBuildingColors(buildingId);
            }
        }

        public float GetBuildingReachingTroubleFactor(ushort buildingId) => reachingTroubles[buildingId] / 255f;

        static int GetAllowedConstructingUpradingCount(int currentBuildingCount) {
            if (currentBuildingCount < ConstructionRestrictionThreshold1) return ConstructionRestrictionStep1;

            if (currentBuildingCount < ConstructionRestrictionThreshold2) {
                return ConstructionRestrictionStep1 + currentBuildingCount / ConstructionRestrictionScale2;
            }

            if (currentBuildingCount < ConstructionRestrictionThreshold3) {
                return ConstructionRestrictionStep2 + currentBuildingCount / ConstructionRestrictionScale3;
            }

            return MaximumBuildingsInConstruction;
        }

        bool IsBuildingCompletedOrMissing(ushort buildingId)
            => buildingManager.BuildingHasFlags(buildingId, Building.Flags.Completed | Building.Flags.Deleted, includeZero: true);

        void UpdateLightState() {
            if (lightStateCheckCounter > 0) {
                --lightStateCheckCounter;
                return;
            }

            ushort step = lightCheckStep;
            lightCheckStep = (ushort)((step + 1) & StepMask);
            lightStateCheckCounter = lightStateCheckFramesInterval;

            UpdateLightState(step, updateBuilding: true);
        }

        void UpdateReachingTroubles(uint step) {
            ushort first = (ushort)(step * BuildingStepSize);
            ushort last = (ushort)((step + 1) * BuildingStepSize - 1);

            for (ushort i = first; i <= last; ++i) {
                ref byte trouble = ref reachingTroubles[i];
                if (trouble > 0) {
                    --trouble;
                    buildingManager.UpdateBuildingColors(i);
                }
            }
        }

        void UpdateLightState(ushort step, bool updateBuilding) {
            ushort first = (ushort)(step * BuildingStepSize);
            ushort last = (ushort)((step + 1) * BuildingStepSize - 1);

            for (ushort i = first; i <= last; ++i) {
                if (!buildingManager.BuildingHasFlags(i, Building.Flags.Created)) continue;

                buildingManager.GetBuildingService(i, out var service, out var subService);
                bool lightsOn = !ShouldSwitchBuildingLightsOff(i, service, subService);
                if (lightsOn == lightStates[i]) continue;

                lightStates[i] = lightsOn;
                if (updateBuilding) {
                    buildingManager.UpdateBuildingColors(i);
                    if (!lightsOn && service != ItemClass.Service.Residential) {
                        buildingManager.DeactivateVisually(i);
                    }
                }
            }
        }

        bool ShouldSwitchBuildingLightsOff(ushort buildingId, ItemClass.Service service, ItemClass.SubService subService) {
            switch (service) {
                case ItemClass.Service.None:
                    return false;
                case ItemClass.Service.Residential:
                    if (buildingManager.GetBuildingHeight(buildingId) > config.SwitchOffLightsMaxHeight) return false;

                    float currentHour = timeInfo.CurrentHour;
                    return currentHour < Math.Min(config.WakeUpHour, EarliestWakeUp) || currentHour >= config.GoToSleepHour;
                case ItemClass.Service.Commercial when subService == ItemClass.SubService.CommercialLeisure:
                    return IsNoiseRestricted(buildingId);
                case ItemClass.Service.Office:
                case ItemClass.Service.Commercial:
                    if (buildingManager.GetBuildingHeight(buildingId) > config.SwitchOffLightsMaxHeight) return false;

                    goto default;
                case ItemClass.Service.Monument:
                case ItemClass.Service.VarsitySports:
                case ItemClass.Service.Museums:
                case ItemClass.Service.ServicePoint:
                    return false;
                case ItemClass.Service.PlayerEducation:
                case ItemClass.Service.PlayerIndustry:
                    if (buildingManager.IsAreaMainBuilding(buildingId)) {
                        return false;
                    } else if (buildingManager.IsAreaResidentalBuilding(buildingId)) {
                        return false;
                    } else {
                        goto default;
                    }
                case ItemClass.Service.Beautification when subService == ItemClass.SubService.BeautificationParks:
                    byte parkId = buildingManager.GetParkId(buildingId);
                    if (parkId == 0 || (buildingManager.GetParkPolicies(parkId) & DistrictPolicies.Park.NightTours) == 0) {
                        goto default;
                    }

                    return false;
                default:
                    return !workBehavior.IsBuildingWorking(service, subService);
            }
        }
    }
}
