namespace RealTime.GameConnection {
    using ColossalFramework;
    using System.Collections.Generic;
    using System.Linq;
    using UnityEngine;

    sealed class BuildingManagerConnection : IBuildingManagerConnection {
        const int MaxBuildingGridIndex = BuildingManager.BUILDINGGRID_RESOLUTION - 1;
        const int BuildingGridMiddle = BuildingManager.BUILDINGGRID_RESOLUTION / 2;

        public ItemClass.Service GetBuildingService(ushort buildingId) =>
            buildingId == 0
                ? ItemClass.Service.None
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.m_class?.m_service ?? ItemClass.Service.None;

        public ItemClass.SubService GetBuildingSubService(ushort buildingId) =>
            buildingId == 0
                ? ItemClass.SubService.None
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.m_class?.m_subService ?? ItemClass.SubService.None;

        public void GetBuildingService(ushort buildingId, out ItemClass.Service service, out ItemClass.SubService subService) {
            if (buildingId == 0) {
                service = ItemClass.Service.None;
                subService = ItemClass.SubService.None;
                return;
            }

            var itemClass = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.m_class;
            if (itemClass == null) {
                service = ItemClass.Service.None;
                subService = ItemClass.SubService.None;
                return;
            }

            service = itemClass.m_service;
            subService = itemClass.m_subService;
        }

        public uint GetCitizenUnit(ushort buildingId) =>
            buildingId == 0
                ? 0
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].m_citizenUnits;

        public bool BuildingHasFlags(ushort buildingId, Building.Flags flags, bool includeZero = false) {
            if (buildingId == 0) return false;

            var buildingFlags = BuildingManager.instance.m_buildings.m_buffer[buildingId].m_flags;
            return (buildingFlags & flags) != 0 || includeZero && buildingFlags == Building.Flags.None;
        }

        public float GetDistanceBetweenBuildings(ushort building1, ushort building2) {
            if (building1 == 0 || building2 == 0) return 0;

            var buildings = BuildingManager.instance.m_buildings.m_buffer;
            return Vector3.Distance(buildings[building1].m_position, buildings[building2].m_position);
        }

        public void ModifyMaterialBuffer(ushort buildingId, TransferManager.TransferReason reason, int delta) {
            if (buildingId == 0 || delta == 0) return;

            ref Building building = ref BuildingManager.instance.m_buildings.m_buffer[buildingId];
            building.Info?.m_buildingAI.ModifyMaterialBuffer(buildingId, ref building, reason, ref delta);
        }

        public ushort FindActiveBuilding(
            ushort searchAreaCenterBuilding,
            float maxDistance,
            ItemClass.Service service,
            ItemClass.SubService subService = ItemClass.SubService.None) {
            if (searchAreaCenterBuilding == 0) return 0;

            var currentPosition = BuildingManager.instance.m_buildings.m_buffer[searchAreaCenterBuilding].m_position;
            return FindActiveBuilding(currentPosition, maxDistance, service, subService);
        }

        public ushort FindActiveBuilding(
            Vector3 position,
            float maxDistance,
            ItemClass.Service service,
            ItemClass.SubService subService = ItemClass.SubService.None) {
            if (position == Vector3.zero) return 0;

            const Building.Flags restrictedFlags = Building.Flags.Deleted | Building.Flags.Evacuating | Building.Flags.Flooded | Building.Flags.Collapsed
                | Building.Flags.BurnedDown | Building.Flags.RoadAccessFailed;

            const Building.Flags requiredFlags = Building.Flags.Created | Building.Flags.Completed | Building.Flags.Active;
            const Building.Flags combinedFlags = requiredFlags | restrictedFlags;

            int gridXFrom = Mathf.Max((int)((position.x - maxDistance) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), 0);
            int gridZFrom = Mathf.Max((int)((position.z - maxDistance) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), 0);
            int gridXTo = Mathf.Min((int)((position.x + maxDistance) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), MaxBuildingGridIndex);
            int gridZTo = Mathf.Min((int)((position.z + maxDistance) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), MaxBuildingGridIndex);

            float sqrMaxDistance = maxDistance * maxDistance;
            for (int z = gridZFrom; z <= gridZTo; ++z) {
                for (int x = gridXFrom; x <= gridXTo; ++x) {
                    ushort buildingId = BuildingManager.instance.m_buildingGrid[z * BuildingManager.BUILDINGGRID_RESOLUTION + x];
                    uint counter = 0;
                    while (buildingId != 0) {
                        ref Building building = ref BuildingManager.instance.m_buildings.m_buffer[buildingId];
                        if (building.Info?.m_class != null
                            && building.Info.m_class.m_service == service
                            && (subService == ItemClass.SubService.None || building.Info.m_class.m_subService == subService)
                            && (building.m_flags & combinedFlags) == requiredFlags) {
                            float sqrDistance = Vector3.SqrMagnitude(position - building.m_position);
                            if (sqrDistance < sqrMaxDistance && BuildingCanBeVisited(buildingId)) return buildingId;
                        }

                        buildingId = building.m_nextGridBuilding;
                        if (++counter >= BuildingManager.MAX_BUILDING_COUNT) break;
                    }
                }
            }

            return 0;
        }

        public ushort GetEvent(ushort buildingId) =>
            buildingId == 0
                ? (ushort)0
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].m_eventIndex;

        public ushort GetRandomBuilding(IEnumerable<ItemClass.Service> services) {
            var buildings = new List<FastList<ushort>>();

            int totalCount = 0;
            foreach (var serviceBuildings in services
                .Select(s => BuildingManager.instance.GetServiceBuildings(s))
                .Where(b => b != null)) {
                totalCount += serviceBuildings.m_size;
                buildings.Add(serviceBuildings);
            }

            if (totalCount == 0) return 0;

            int buildingNumber = SimulationManager.instance.m_randomizer.Int32((uint)totalCount);
            totalCount = 0;
            foreach (var serviceBuildings in buildings) {
                if (buildingNumber < totalCount + serviceBuildings.m_size) return serviceBuildings[buildingNumber - totalCount];

                totalCount += serviceBuildings.m_size;
            }

            return 0;
        }

        public void SetOutgoingProblemTimer(ushort buildingId, byte value) {
            if (buildingId != 0) {
                BuildingManager.instance.m_buildings.m_buffer[buildingId].m_outgoingProblemTimer = value;
            }
        }

        public void SetWorkersProblemTimer(ushort buildingId, byte value) {
            if (buildingId != 0) {
                BuildingManager.instance.m_buildings.m_buffer[buildingId].m_workerProblemTimer = value;
            }
        }

        public string GetBuildingClassName(ushort buildingId) =>
            buildingId == 0
                ? string.Empty
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.name ?? string.Empty;

        public string GetBuildingName(ushort buildingId) =>
            buildingId == 0
                ? string.Empty
                : BuildingManager.instance.GetBuildingName(buildingId, InstanceID.Empty);

        public bool IsBuildingNoiseRestricted(ushort buildingId) {
            if (buildingId == 0) return false;

            var location = BuildingManager.instance.m_buildings.m_buffer[buildingId].m_position;
            byte district = DistrictManager.instance.GetDistrict(location);
            var policies = DistrictManager.instance.m_districts.m_buffer[district].m_cityPlanningPolicies;
            return (policies & DistrictPolicies.CityPlanning.NoLoudNoises) != 0;
        }

        public int GetMaxBuildingsCount() => BuildingManager.instance.m_buildings.m_buffer.Length;
        public int GeBuildingsCount() => (int)BuildingManager.instance.m_buildings.ItemCount();

        public void UpdateBuildingColors(ushort buildingId) {
            if (buildingId > 0
                && (BuildingManager.instance.m_buildings.m_buffer[buildingId].m_flags & Building.Flags.Created) != 0) {
                BuildingManager.instance.UpdateBuildingColors(buildingId);
            }
        }

        public float GetBuildingHeight(ushort buildingId) =>
            buildingId == 0
                ? 0f
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.m_size.y ?? 0f;

        public void DeactivateVisually(ushort buildingId) {
            if (buildingId == 0) return;

            ref Building building = ref BuildingManager.instance.m_buildings.m_buffer[buildingId];
            building.Info?.m_buildingAI.BuildingDeactivated(buildingId, ref building);
        }

        public byte GetParkId(ushort buildingId) {
            if (buildingId == 0) return 0;

            var position = BuildingManager.instance.m_buildings.m_buffer[buildingId].m_position;
            return DistrictManager.instance.GetPark(position);
        }

        public DistrictPolicies.Park GetParkPolicies(byte parkId) =>
            parkId == 0
                ? DistrictPolicies.Park.None
                : DistrictManager.instance.m_parks.m_buffer[parkId].m_parkPolicies;

        public bool IsAreaEvacuating(ushort buildingId)
            => buildingId != 0 && DisasterManager.instance.IsEvacuating(BuildingManager.instance.m_buildings.m_buffer[buildingId].m_position);

        public bool IsRealUniqueBuilding(ushort buildingId) {
            if (buildingId == 0) return false;

            var buildingInfo = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            if (buildingInfo?.m_class?.m_service != ItemClass.Service.Monument) return false;

            var monumentAI = buildingInfo.m_buildingAI as MonumentAI;
            return monumentAI != null
                && (monumentAI.m_supportEvents & (EventManager.EventType.Football | EventManager.EventType.Concert)) == 0;
        }

        public bool IsAreaMainBuilding(ushort buildingId) {
            if (buildingId == 0) return false;

            var buildingInfo = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            var buildinAI = buildingInfo?.m_buildingAI;
            return buildinAI is MainCampusBuildingAI || buildinAI is MainIndustryBuildingAI;
        }

        public bool IsAreaResidentalBuilding(ushort buildingId) {
            if (buildingId == 0) return false;

            var buildingInfo = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            var buildinAI = buildingInfo?.m_buildingAI;
            if (buildinAI is AuxiliaryBuildingAI && buildinAI.GetType().Name.Equals("BarracksAI") || buildinAI is CampusBuildingAI && buildinAI.GetType().Name.Equals("DormsAI")) return true;

            return false;
        }

        public bool IsBuildingAIOfType<T>(ushort buildingId)
            where T : BuildingAI {
            if (buildingId == 0) return false;

            var buildingInfo = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            return buildingInfo?.m_buildingAI is T;
        }

        public bool IsBuildingServiceLevel(ushort buildingId, ItemClass.Service buildingService, ItemClass.Level buildingLevel) {
            if (buildingId == 0) return false;

            var buildingInfo = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            if (buildingInfo == null) return false;

            return buildingInfo.GetService() == buildingService && buildingInfo.GetClassLevel() == buildingLevel;
        }

        static bool BuildingCanBeVisited(ushort buildingId) {
            var citizenUnitBuffer = Singleton<CitizenManager>.instance.m_units.m_buffer;
            uint currentUnitId = BuildingManager.instance.m_buildings.m_buffer[buildingId].m_citizenUnits;
            int unitBufferSize = citizenUnitBuffer.Length;

            uint counter = 0;
            while (currentUnitId != 0) {
                ref CitizenUnit currentUnit = ref citizenUnitBuffer[currentUnitId];
                if ((currentUnit.m_flags & CitizenUnit.Flags.Visit) != 0
                    && (currentUnit.m_citizen0 == 0
                        || currentUnit.m_citizen1 == 0
                        || currentUnit.m_citizen2 == 0
                        || currentUnit.m_citizen3 == 0
                        || currentUnit.m_citizen4 == 0)) {
                    return true;
                }

                currentUnitId = currentUnit.m_nextUnit;
                if (++counter >= unitBufferSize) break;
            }

            return false;
        }
    }

    internal interface IBuildingManagerConnection {
        ItemClass.Service GetBuildingService(ushort buildingId);

        ItemClass.SubService GetBuildingSubService(ushort buildingId);

        void GetBuildingService(ushort buildingId, out ItemClass.Service service, out ItemClass.SubService subService);

        uint GetCitizenUnit(ushort buildingId);

        bool BuildingHasFlags(ushort buildingId, Building.Flags flags, bool includeZero = false);

        float GetDistanceBetweenBuildings(ushort building1, ushort building2);

        void ModifyMaterialBuffer(ushort buildingId, TransferManager.TransferReason reason, int delta);

        ushort FindActiveBuilding(
            ushort searchAreaCenterBuilding,
            float maxDistance,
            ItemClass.Service service,
            ItemClass.SubService subService = ItemClass.SubService.None);

        ushort FindActiveBuilding(
            Vector3 position,
            float maxDistance,
            ItemClass.Service service,
            ItemClass.SubService subService = ItemClass.SubService.None);

        ushort GetEvent(ushort buildingId);

        ushort GetRandomBuilding(IEnumerable<ItemClass.Service> services);

        void SetOutgoingProblemTimer(ushort buildingId, byte value);

        void SetWorkersProblemTimer(ushort buildingId, byte value);

        string GetBuildingClassName(ushort buildingId);

        string GetBuildingName(ushort buildingId);

        bool IsBuildingNoiseRestricted(ushort buildingId);

        int GetMaxBuildingsCount();

        int GeBuildingsCount();

        void UpdateBuildingColors(ushort buildingId);

        float GetBuildingHeight(ushort buildingId);

        void DeactivateVisually(ushort buildingId);

        byte GetParkId(ushort buildingId);

        DistrictPolicies.Park GetParkPolicies(byte parkId);

        bool IsAreaEvacuating(ushort buildingId);

        bool IsRealUniqueBuilding(ushort buildingId);

        bool IsAreaMainBuilding(ushort buildingId);

        bool IsAreaResidentalBuilding(ushort buildingId);

        bool IsBuildingAIOfType<T>(ushort buildingId)
            where T : BuildingAI;

        bool IsBuildingServiceLevel(ushort buildingId, ItemClass.Service buildingService, ItemClass.Level buildingLevel);
    }
}
