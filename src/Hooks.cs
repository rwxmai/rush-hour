namespace RealTime.GameConnection.Patches {
    using System.Reflection;
    using System;

    // match the exact overload since several game methods share the same name
    static class Hook {
        public static MethodInfo hidden<T>(string name, params Type[] args) =>
            typeof(T).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic, null, args, null);

        public static MethodInfo visible<T>(string name, params Type[] args) =>
            typeof(T).GetMethod(name, BindingFlags.Instance | BindingFlags.Public, null, args, null);
    }
}

namespace RealTime.GameConnection.Patches {
    using RealTime.CustomAI;
    using SkyTools.Patching;
    using SkyTools.Tools;
    using System.Reflection;
    using System;
    using static HumanAIConnectionBase<ResidentAI>;
    using static ResidentAIConnection;

    static class ResidentAIPatch {
        public static Residents RealTimeAI { get; set; }

        public static IPatch Location { get; } = new ResidentAI_UpdateLocation();

        public static IPatch ArriveAtTarget { get; } = new HumanAI_ArriveAtTarget();

        public static IPatch StartMoving { get; } = new ResidentAI_StartMoving();

        public static IPatch InstanceSimulationStep { get; } = new ResidentAI_SimulationStep();

        public static IPatch UpdateAge { get; } = new ResidentAI_UpdateAge();

        public static IPatch CanMakeBabies { get; } = new ResidentAI_CanMakeBabies();

        public static ResidentAIConnection GetResidentAIConnection() {
            try {
                var doRandomMove = FastDelegateFactory.Create<DoRandomMoveDelegate>(typeof(ResidentAI), "DoRandomMove", instanceMethod: true);
                var findEvacuationPlace = FastDelegateFactory.Create<FindEvacuationPlaceDelegate>(typeof(ResidentAI), "FindEvacuationPlace", instanceMethod: true);
                var findHospital = FastDelegateFactory.Create<FindHospitalDelegate>(typeof(ResidentAI), "FindHospital", instanceMethod: true);
                var findVisitPlace = FastDelegateFactory.Create<FindVisitPlaceDelegate>(typeof(ResidentAI), "FindVisitPlace", instanceMethod: true);
                var getEntertainmentReason = FastDelegateFactory.Create<GetEntertainmentReasonDelegate>(typeof(ResidentAI), "GetEntertainmentReason", instanceMethod: true);
                var getEvacuationReason = FastDelegateFactory.Create<GetEvacuationReasonDelegate>(typeof(ResidentAI), "GetEvacuationReason", instanceMethod: true);
                var getShoppingReason = FastDelegateFactory.Create<GetShoppingReasonDelegate>(typeof(ResidentAI), "GetShoppingReason", instanceMethod: true);
                var startMoving = FastDelegateFactory.Create<StartMovingDelegate>(typeof(ResidentAI), "StartMoving", instanceMethod: true);
                var startMovingWithOffer = FastDelegateFactory.Create<StartMovingWithOfferDelegate>(typeof(ResidentAI), "StartMoving", instanceMethod: true);
                var attemptAutodidact = FastDelegateFactory.Create<AttemptAutodidactDelegate>(typeof(ResidentAI), "AttemptAutodidact", instanceMethod: true);

                return new ResidentAIConnection(
                    doRandomMove,
                    findEvacuationPlace,
                    findHospital,
                    findVisitPlace,
                    getEntertainmentReason,
                    getEvacuationReason,
                    getShoppingReason,
                    startMoving,
                    startMovingWithOffer,
                    attemptAutodidact);
            } catch (Exception e) {
                Log.Error("The 'Rush Hour' mod failed to create a delegate for type 'ResidentAI', no method patching for the class: " + e);
                return null;
            }
        }

        sealed class ResidentAI_UpdateLocation : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.hidden<ResidentAI>("UpdateLocation", typeof(uint), typeof(Citizen).MakeByRefType());

            static bool Prefix(ResidentAI __instance, uint citizenID, ref Citizen data) {
                RealTimeAI.UpdateLocation(__instance, citizenID, ref data);
                return false;
            }
        }

        sealed class HumanAI_ArriveAtTarget : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.hidden<ResidentAI>("ArriveAtTarget", typeof(ushort), typeof(CitizenInstance).MakeByRefType());

            static void Postfix(ref CitizenInstance citizenData, bool __result) {
                if (__result && citizenData.m_citizen != 0) {
                    RealTimeAI.RegisterCitizenArrival(citizenData.m_citizen);
                }
            }
        }

        sealed class ResidentAI_UpdateAge : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.hidden<ResidentAI>("UpdateAge", typeof(uint), typeof(Citizen).MakeByRefType());

            static bool Prefix(ref bool __result) {
                if (RealTimeAI.CanCitizensGrowUp) return true;

                __result = false;
                return false;
            }
        }

        sealed class ResidentAI_CanMakeBabies : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.visible<ResidentAI>("CanMakeBabies", typeof(uint), typeof(Citizen).MakeByRefType());

            static bool Prefix(uint citizenID, ref Citizen data, ref bool __result) {
                __result = RealTimeAI.CanMakeBabies(citizenID, ref data);
                return false;
            }
        }

        sealed class ResidentAI_StartMoving : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.visible<ResidentAI>("StartMoving",
                    typeof(uint), typeof(Citizen).MakeByRefType(), typeof(ushort), typeof(ushort));

            static void Postfix(uint citizenID, bool __result) {
                if (__result && citizenID != 0) {
                    RealTimeAI.RegisterCitizenDeparture(citizenID);
                }
            }
        }

        sealed class ResidentAI_SimulationStep : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.visible<ResidentAI>("SimulationStep",
                    typeof(ushort), typeof(CitizenInstance).MakeByRefType(), typeof(CitizenInstance.Frame).MakeByRefType(), typeof(bool));

            static void Postfix(ushort instanceID, ref CitizenInstance citizenData, ResidentAI __instance) {
                if (instanceID == 0) return;

                if ((citizenData.m_flags & (CitizenInstance.Flags.WaitingTaxi | CitizenInstance.Flags.WaitingTransport)) != 0) {
                    RealTimeAI.ProcessWaitingForTransport(__instance, citizenData.m_citizen, instanceID);
                }
            }
        }
    }
}

namespace RealTime.GameConnection.Patches {
    using RealTime.CustomAI;
    using SkyTools.Patching;
    using SkyTools.Tools;
    using System.Reflection;
    using System;
    using static HumanAIConnectionBase<TouristAI>;
    using static TouristAIConnection;

    static class TouristAIPatch {
        public static Tourists RealTimeAI { get; set; }

        public static IPatch Location { get; } = new TouristAI_UpdateLocation();

        public static TouristAIConnection GetTouristAIConnection() {
            try {
                var getRandomTargetType = FastDelegateFactory.Create<GetRandomTargetTypeDelegate>(typeof(TouristAI), "GetRandomTargetType", instanceMethod: true);
                var getLeavingReason = FastDelegateFactory.Create<GetLeavingReasonDelegate>(typeof(TouristAI), "GetLeavingReason", instanceMethod: true);
                var addTouristVisit = FastDelegateFactory.Create<AddTouristVisitDelegate>(typeof(TouristAI), "AddTouristVisit", instanceMethod: true);
                var doRandomMove = FastDelegateFactory.Create<DoRandomMoveDelegate>(typeof(TouristAI), "DoRandomMove", instanceMethod: true);
                var findEvacuationPlace = FastDelegateFactory.Create<FindEvacuationPlaceDelegate>(typeof(TouristAI), "FindEvacuationPlace", instanceMethod: true);
                var findVisitPlace = FastDelegateFactory.Create<FindVisitPlaceDelegate>(typeof(TouristAI), "FindVisitPlace", instanceMethod: true);
                var getEntertainmentReason = FastDelegateFactory.Create<GetEntertainmentReasonDelegate>(typeof(TouristAI), "GetEntertainmentReason", instanceMethod: true);
                var getEvacuationReason = FastDelegateFactory.Create<GetEvacuationReasonDelegate>(typeof(TouristAI), "GetEvacuationReason", instanceMethod: true);
                var getShoppingReason = FastDelegateFactory.Create<GetShoppingReasonDelegate>(typeof(TouristAI), "GetShoppingReason", instanceMethod: true);
                var startMoving = FastDelegateFactory.Create<StartMovingDelegate>(typeof(TouristAI), "StartMoving", instanceMethod: true);

                return new TouristAIConnection(
                    getRandomTargetType,
                    getLeavingReason,
                    addTouristVisit,
                    doRandomMove,
                    findEvacuationPlace,
                    findVisitPlace,
                    getEntertainmentReason,
                    getEvacuationReason,
                    getShoppingReason,
                    startMoving);
            } catch (Exception e) {
                Log.Error("The 'Rush Hour' mod failed to create a delegate for type 'TouristAI', no method patching for the class: " + e);
                return null;
            }
        }

        sealed class TouristAI_UpdateLocation : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.hidden<TouristAI>("UpdateLocation", typeof(uint), typeof(Citizen).MakeByRefType());

            static bool Prefix(TouristAI __instance, uint citizenID, ref Citizen data) {
                RealTimeAI.UpdateLocation(__instance, citizenID, ref data);
                return false;
            }
        }
    }
}

namespace RealTime.GameConnection.Patches {
    using ColossalFramework.Math;
    using RealTime.CustomAI;
    using SkyTools.Patching;
    using System.Reflection;

    static class CitizenManagerPatch {
        public static NewCitizenBehavior NewCitizenBehavior { get; set; }

        public static IPatch CreateCitizenPatch1 { get; } = new CitizenManager_CreateCitizen1();

        public static IPatch CreateCitizenPatch2 { get; } = new CitizenManager_CreateCitizen2();

        static void UpdateCitizenAge(uint citizenId) {
            ref var citizen = ref CitizenManager.instance.m_citizens.m_buffer[citizenId];
            citizen.Age = NewCitizenBehavior.AdjustCitizenAge(citizen.Age);
        }

        static void UpdateCitizenEducation(uint citizenId) {
            ref var citizen = ref CitizenManager.instance.m_citizens.m_buffer[citizenId];
            var newEducation = NewCitizenBehavior.GetEducation(citizen.Age, citizen.EducationLevel);
            citizen.Education3 = newEducation == Citizen.Education.ThreeSchools;
            citizen.Education2 = newEducation == Citizen.Education.TwoSchools || newEducation == Citizen.Education.ThreeSchools;
            citizen.Education1 = newEducation != Citizen.Education.Uneducated;
        }

        sealed class CitizenManager_CreateCitizen1 : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.visible<CitizenManager>("CreateCitizen",
                    typeof(uint).MakeByRefType(), typeof(int), typeof(int), typeof(Randomizer).MakeByRefType());

            static void Postfix(ref uint citizen, bool __result) {
                if (__result) {
                    UpdateCitizenAge(citizen);
                    UpdateCitizenEducation(citizen);
                }
            }
        }

        sealed class CitizenManager_CreateCitizen2 : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.visible<CitizenManager>("CreateCitizen",
                    typeof(uint).MakeByRefType(), typeof(int), typeof(int), typeof(Randomizer).MakeByRefType(), typeof(Citizen.Gender));

            static void Postfix(ref uint citizen, bool __result) {
                if (__result) {
                    UpdateCitizenEducation(citizen);
                }
            }
        }
    }
}

namespace RealTime.GameConnection.Patches {
    using ColossalFramework.Math;
    using RealTime.CustomAI;
    using RealTime.Simulation;
    using SkyTools.Patching;
    using System.Reflection;
    using System;
    using UnityEngine;

    static class BuildingAIPatch {
        public static Buildings RealTimeAI { get; set; }
        public static RealTime.CustomAI.WeatherInfo WeatherInfo { get; set; }

        public static IPatch CommercialSimulation { get; } = new CommercialBuildingAI_SimulationStepActive();

        public static IPatch FishingMarketSimulation { get; } = new MarketAI_SimulationStep();

        public static IPatch HandleWorkers { get; } = new PrivateBuildingAI_HandleWorkers();

        public static IPatch GetConstructionTime { get; } = new PrivateBuildingAI_GetConstructionTime();

        public static IPatch GetColor { get; } = new CommonBuildingAI_GetColor();

        public static IPatch CalculateUnspawnPosition { get; } = new BuildingAI_CalculateUnspawnPosition();

        public static IPatch GetUpgradeInfo { get; } = new PrivateBuildingAI_GetUpgradeInfo();

        public static IPatch CreateBuilding { get; } = new BuildingManager_CreateBuilding();

        public static IPatch ProduceGoods { get; } = new PlayerBuildingAI_ProduceGoods();

        public static IPatch TrySpawnBoat { get; } = new FishingHarborAI_TrySpawnBoat();

        // a full stockroom stops the game sending shoppers, so spoil one unit
        static bool stock(ref Building b, ref byte timer) {
            timer = b.m_outgoingProblemTimer;
            if (b.m_customBuffer2 > 0) b.m_customBuffer2--;
            return true;
        }

        static void problems(ushort id, ref Building b, byte timer) {
            if (timer != b.m_outgoingProblemTimer) RealTimeAI.ProcessBuildingProblems(id, timer);
        }

        sealed class CommercialBuildingAI_SimulationStepActive : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.hidden<CommercialBuildingAI>("SimulationStepActive",
                    typeof(ushort), typeof(Building).MakeByRefType(), typeof(Building.Frame).MakeByRefType());

            static bool Prefix(ref Building buildingData, ref byte __state) => stock(ref buildingData, ref __state);
            static void Postfix(ushort buildingID, ref Building buildingData, byte __state) =>
                problems(buildingID, ref buildingData, __state);
        }

        sealed class MarketAI_SimulationStep : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.visible<MarketAI>(nameof(MarketAI.SimulationStep),
                    typeof(ushort), typeof(Building).MakeByRefType(), typeof(Building.Frame).MakeByRefType());

            static bool Prefix(ref Building buildingData, ref byte __state) => stock(ref buildingData, ref __state);
            static void Postfix(ushort buildingID, ref Building buildingData, byte __state) =>
                problems(buildingID, ref buildingData, __state);
        }

        sealed class PrivateBuildingAI_HandleWorkers : PatchBase {
            protected override MethodInfo GetMethod() {
                var refInt = typeof(int).MakeByRefType();

                return typeof(PrivateBuildingAI).GetMethod(
                    "HandleWorkers",
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(ushort), typeof(Building).MakeByRefType(), typeof(Citizen.BehaviourData).MakeByRefType(), refInt, refInt, refInt },
                    new ParameterModifier[0]);
            }

            static bool Prefix(ref Building buildingData, ref byte __state) {
                __state = buildingData.m_workerProblemTimer;
                return true;
            }

            static void Postfix(ushort buildingID, ref Building buildingData, byte __state) {
                if (__state != buildingData.m_workerProblemTimer) {
                    RealTimeAI.ProcessWorkerProblems(buildingID, __state);
                }
            }
        }

        sealed class PrivateBuildingAI_GetConstructionTime : PatchBase {
            protected override MethodInfo GetMethod() =>
                typeof(PrivateBuildingAI).GetMethod(
                    "GetConstructionTime",
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new Type[0],
                    new ParameterModifier[0]);

            static bool Prefix(ref int __result) {
                __result = RealTimeAI.GetConstructionTime();
                return false;
            }
        }

        sealed class BuildingAI_CalculateUnspawnPosition : PatchBase {
            protected override MethodInfo GetMethod() =>
                typeof(BuildingAI).GetMethod(
                    "CalculateUnspawnPosition",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] {
                        typeof(ushort),
                        typeof(Building).MakeByRefType(),
                        typeof(Randomizer).MakeByRefType(),
                        typeof(CitizenInfo),
                        typeof(ushort),
                        typeof(Vector3).MakeByRefType(),
                        typeof(Vector3).MakeByRefType(),
                        typeof(Vector2).MakeByRefType(),
                        typeof(CitizenInstance.Flags).MakeByRefType(),
                    },
                    new ParameterModifier[0]);

            static void Postfix(BuildingAI __instance, ushort buildingID, ref Building data, ref Randomizer randomizer, CitizenInfo info, ref Vector3 position, ref Vector3 target, ref CitizenInstance.Flags specialFlags) {
                if (!WeatherInfo.IsBadWeather || data.Info == null || data.Info.m_enterDoors == null) return;

                var enterDoors = data.Info.m_enterDoors;
                bool doorFound = false;
                for (int i = 0; i < enterDoors.Length; ++i) {
                    var prop = enterDoors[i].m_finalProp;
                    if (prop == null) continue;

                    if (prop.m_doorType == PropInfo.DoorType.Enter || prop.m_doorType == PropInfo.DoorType.Both) {
                        doorFound = true;
                        break;
                    }
                }

                if (!doorFound) return;

                __instance.CalculateSpawnPosition(buildingID, ref data, ref randomizer, info, out var spawnPosition, out var spawnTarget);

                position = spawnPosition;
                target = spawnTarget;
                specialFlags &= ~(CitizenInstance.Flags.HangAround | CitizenInstance.Flags.SittingDown);
            }
        }

        sealed class PrivateBuildingAI_GetUpgradeInfo : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.visible<PrivateBuildingAI>("GetUpgradeInfo", typeof(ushort), typeof(Building).MakeByRefType());

            static bool Prefix(ref BuildingInfo __result, ushort buildingID, ref Building data) {
                if ((data.m_flags & Building.Flags.Upgrading) != 0) return true;

                if (!RealTimeAI.CanBuildOrUpgrade(data.Info.GetService(), buildingID)) {
                    __result = null;
                    return false;
                }

                return true;
            }
        }

        sealed class BuildingManager_CreateBuilding : PatchBase {
            protected override MethodInfo GetMethod() =>
                typeof(BuildingManager).GetMethod(
                    "CreateBuilding",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] {
                        typeof(ushort).MakeByRefType(),
                        typeof(Randomizer).MakeByRefType(),
                        typeof(BuildingInfo),
                        typeof(Vector3),
                        typeof(float),
                        typeof(int),
                        typeof(uint),
                    },
                    new ParameterModifier[0]);

            static bool Prefix(BuildingInfo info, ref bool __result) {
                if (!RealTimeAI.CanBuildOrUpgrade(info.GetService())) {
                    __result = false;
                    return false;
                }

                return true;
            }

            static void Postfix(bool __result, ref ushort building, BuildingInfo info) {
                if (__result) {
                    RealTimeAI.RegisterConstructingBuilding(building, info.GetService());
                }
            }
        }

        sealed class PlayerBuildingAI_ProduceGoods : PatchBase {
            protected override MethodInfo GetMethod() =>
                typeof(PlayerBuildingAI).GetMethod(
                    "ProduceGoods",
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new[] {
                        typeof(ushort),
                        typeof(Building).MakeByRefType(),
                        typeof(Building.Frame).MakeByRefType(),
                        typeof(int),
                        typeof(int),
                        typeof(Citizen.BehaviourData).MakeByRefType(),
                        typeof(int),
                        typeof(int),
                        typeof(int),
                        typeof(int),
                        typeof(int),
                        typeof(int),
                    },
                    new ParameterModifier[0]);

            static void Postfix(ushort buildingID, ref Building buildingData) {
                if ((buildingData.m_flags & Building.Flags.Active) != 0
                    && RealTimeAI.ShouldSwitchBuildingLightsOff(buildingID)) {
                    buildingData.m_flags &= ~Building.Flags.Active;
                }
            }
        }

        sealed class CommonBuildingAI_GetColor : PatchBase {
            static Color negativeColor;
            static Color targetColor;

            protected override MethodInfo GetMethod() {
                negativeColor = InfoManager.instance.m_properties.m_modeProperties[(int)InfoManager.InfoMode.TrafficRoutes].m_negativeColor;
                targetColor = InfoManager.instance.m_properties.m_modeProperties[(int)InfoManager.InfoMode.TrafficRoutes].m_targetColor;

                return typeof(CommonBuildingAI).GetMethod(
                    "GetColor",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(ushort), typeof(Building).MakeByRefType(), typeof(InfoManager.InfoMode) },
                    new ParameterModifier[0]);
            }

            static void Postfix(ushort buildingID, InfoManager.InfoMode infoMode, ref Color __result) {
                switch (infoMode) {
                    case InfoManager.InfoMode.TrafficRoutes:
                        __result = Color.Lerp(negativeColor, targetColor, RealTimeAI.GetBuildingReachingTroubleFactor(buildingID));
                        return;
                    case InfoManager.InfoMode.None:
                        if (RealTimeAI.ShouldSwitchBuildingLightsOff(buildingID)) {
                            __result.a = 0f;
                        }

                        return;
                }
            }
        }

        sealed class FishingHarborAI_TrySpawnBoat : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.visible<FishingHarborAI>(nameof(FishingHarborAI.TrySpawnBoat), typeof(ushort), typeof(Building).MakeByRefType());

            static bool Prefix(ref Building buildingData) => (buildingData.m_flags & Building.Flags.Active) != 0;
        }
    }
}

namespace RealTime.GameConnection.Patches {
    using RealTime.CustomAI;
    using SkyTools.Patching;
    using System.Reflection;
    using System;

    static class OutsideConnectionAIPatch {
        public static SpareTimeBehavior SpareTimeBehavior { get; set; }

        public static IPatch DummyTrafficProbability { get; } = new OutsideConnectionAI_DummyTrafficProbability();

        sealed class OutsideConnectionAI_DummyTrafficProbability : PatchBase {
            protected override MethodInfo GetMethod() =>
                typeof(OutsideConnectionAI).GetMethod(
                    "DummyTrafficProbability",
                    BindingFlags.Static | BindingFlags.NonPublic,
                    null,
                    new Type[0],
                    new ParameterModifier[0]);

            static void Postfix(ref int __result) {
                int chance = (int)SpareTimeBehavior.GetRelaxingChance(Citizen.AgeGroup.Adult);
                __result = __result * chance * chance / 10_000;
            }
        }
    }
}

namespace RealTime.GameConnection.Patches {
    using RealTime.CustomAI;
    using SkyTools.Patching;
    using System.Reflection;

    static class ParkPatch {
        public static IPatch DistrictParkSimulation { get; } = new DistrictPark_SimulationStep();
        public static SpareTimeBehavior SpareTimeBehavior { get; set; }

        sealed class DistrictPark_SimulationStep : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.visible<DistrictPark>("SimulationStep", typeof(byte));

            static void Postfix(byte parkID) {
                ref DistrictPark park = ref DistrictManager.instance.m_parks.m_buffer[parkID];

                if (!SpareTimeBehavior.AreFireworksAllowed) {
                    park.m_flags &= ~DistrictPark.Flags.SpecialMode;
                    return;
                }

                if (park.m_dayNightCount == 6 || (park.m_parkPolicies & DistrictPolicies.Park.FireworksBoost) != 0) {
                    park.m_flags |= DistrictPark.Flags.SpecialMode;
                }
            }
        }
    }
}

namespace RealTime.GameConnection.Patches {
    using SkyTools.Patching;
    using System.Reflection;
    using System;

    static class WeatherManagerPatch {
        public static IPatch SimulationStepImpl { get; } = new WeatherManager_SimulationStepImpl();

        sealed class WeatherManager_SimulationStepImpl : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.hidden<WeatherManager>("SimulationStepImpl", typeof(int));

            static void Prefix(ref float ___m_temperatureSpeed, float ___m_targetTemperature, float ___m_currentTemperature) {
                float delta = Math.Abs((___m_targetTemperature - ___m_currentTemperature) * 0.000_05f);
                delta = Math.Min(Math.Abs(___m_temperatureSpeed) + 0.000_01f, delta);
                ___m_temperatureSpeed = delta - 0.000_099f;
            }
        }
    }
}

namespace RealTime.GameConnection.Patches {
    using RealTime.CustomAI;
    using SkyTools.Patching;
    using System.Reflection;

    static class TransferManagerPatch {
        public static IPatch AddOutgoingOffer { get; } = new TransferManager_AddOutgoingOffer();
        public static Buildings RealTimeAI { get; set; }

        sealed class TransferManager_AddOutgoingOffer : PatchBase {
            protected override MethodInfo GetMethod() =>
                Hook.visible<TransferManager>("AddOutgoingOffer",
                    typeof(TransferManager.TransferReason), typeof(TransferManager.TransferOffer));

            static bool Prefix(TransferManager.TransferReason material, ref TransferManager.TransferOffer offer) {
                switch (material) {
                    case TransferManager.TransferReason.Entertainment:
                    case TransferManager.TransferReason.EntertainmentB:
                    case TransferManager.TransferReason.EntertainmentC:
                    case TransferManager.TransferReason.EntertainmentD:
                    case TransferManager.TransferReason.TouristA:
                    case TransferManager.TransferReason.TouristB:
                    case TransferManager.TransferReason.TouristC:
                    case TransferManager.TransferReason.TouristD:
                        return RealTimeAI.IsEntertainmentTarget(offer.Building);
                    case TransferManager.TransferReason.Shopping:
                    case TransferManager.TransferReason.ShoppingB:
                    case TransferManager.TransferReason.ShoppingC:
                    case TransferManager.TransferReason.ShoppingD:
                    case TransferManager.TransferReason.ShoppingE:
                    case TransferManager.TransferReason.ShoppingF:
                    case TransferManager.TransferReason.ShoppingG:
                    case TransferManager.TransferReason.ShoppingH:
                        return RealTimeAI.IsShoppingTarget(offer.Building);
                    case TransferManager.TransferReason.ParkMaintenance:
                        return RealTimeAI.IsBuildingActive(offer.Building);
                    default:
                        return true;
                }
            }
        }
    }
}
