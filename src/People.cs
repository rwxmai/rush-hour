namespace RealTime.GameConnection {
    using System;
    using UnityEngine;

    sealed class CitizenManagerConnection {
        public void ReleaseCitizen(uint citizenId) => CitizenManager.instance.ReleaseCitizen(citizenId);

        public ushort GetTargetBuilding(ushort instanceId) {
            if (instanceId == 0) return 0;

            ref CitizenInstance instance = ref CitizenManager.instance.m_instances.m_buffer[instanceId];
            return (instance.m_flags & CitizenInstance.Flags.TargetIsNode) == 0
                ? instance.m_targetBuilding
                : (ushort)0;
        }

        public ushort GetTargetNode(ushort instanceId) {
            if (instanceId == 0) return 0;

            ref CitizenInstance instance = ref CitizenManager.instance.m_instances.m_buffer[instanceId];
            return (instance.m_flags & CitizenInstance.Flags.TargetIsNode) == 0
                ? (ushort)0
                : instance.m_targetBuilding;
        }

        public bool InstanceHasFlags(ushort instanceId, CitizenInstance.Flags flags, bool all = false) {
            if (instanceId == 0) return false;

            var currentFlags = CitizenManager.instance.m_instances.m_buffer[instanceId].m_flags & flags;
            return all
                ? currentFlags == flags
                : currentFlags != 0;
        }

        public CitizenInstance.Flags GetInstanceFlags(ushort instanceId, CitizenInstance.Flags mask) =>
            instanceId == 0
                ? CitizenInstance.Flags.None
                : CitizenManager.instance.m_instances.m_buffer[instanceId].m_flags & mask;

        public byte GetInstanceWaitCounter(ushort instanceId) =>
            instanceId == 0
               ? (byte)0
               : CitizenManager.instance.m_instances.m_buffer[instanceId].m_waitCounter;

        public bool IsAreaEvacuating(ushort instanceId) {
            if (instanceId == 0) return false;

            var position = CitizenManager.instance.m_instances.m_buffer[instanceId].GetLastFramePosition();
            return DisasterManager.instance.IsEvacuating(position);
        }

        public Vector3 GetCitizenPosition(ushort instanceId) {
            if (instanceId == 0) {
                throw new ArgumentOutOfRangeException(nameof(instanceId), "The citizen instance ID cannot be 0");
            }

            return CitizenManager.instance.m_instances.m_buffer[instanceId].GetLastFramePosition();
        }

        public bool ModifyUnitGoods(uint unitId, ushort amount) {
            if (unitId == 0) return false;

            CitizenManager.instance.m_units.m_buffer[unitId].m_goods += amount;
            return true;
        }

        public uint GetInstancesCount() => CitizenManager.instance.m_instances.ItemCount();
        public uint GetMaxInstancesCount() => CitizenManager.instance.m_instances.m_size;
        public uint GetMaxCitizensCount() => CitizenManager.instance.m_citizens.m_size;

        public Citizen.Location GetCitizenLocation(uint citizenId) {
            if (citizenId == 0) {
                throw new ArgumentOutOfRangeException(nameof(citizenId), "The citizen ID cannot be 0");
            }

            return CitizenManager.instance.m_citizens.m_buffer[citizenId].CurrentLocation;
        }

        public Citizen.Wealth GetCitizenWealth(uint citizenId) {
            if (citizenId == 0) {
                throw new ArgumentOutOfRangeException(nameof(citizenId), "The citizen ID cannot be 0");
            }

            return CitizenManager.instance.m_citizens.m_buffer[citizenId].WealthLevel;
        }

        public bool TryGetFamily(uint citizenId, uint[] targetBuffer) {
            if (targetBuffer == null) throw new ArgumentNullException(nameof(targetBuffer));

            for (int i = 0; i < targetBuffer.Length; ++i) {
                targetBuffer[i] = 0;
            }

            ref Citizen citizen = ref CitizenManager.instance.m_citizens.m_buffer[citizenId];
            if (citizen.m_homeBuilding == 0) return false;

            uint unitId = BuildingManager.instance.m_buildings.m_buffer[citizen.m_homeBuilding].FindCitizenUnit(CitizenUnit.Flags.Home, citizenId);
            if (unitId == 0) return false;

            ref CitizenUnit unit = ref CitizenManager.instance.m_units.m_buffer[unitId];
            int currentMember = -1;
            if (unit.m_citizen0 != 0 && unit.m_citizen0 != citizenId) {
                targetBuffer[++currentMember] = unit.m_citizen0;
            }

            if (unit.m_citizen1 != 0 && unit.m_citizen1 != citizenId) {
                targetBuffer[++currentMember] = unit.m_citizen1;
            }

            if (unit.m_citizen2 != 0 && unit.m_citizen2 != citizenId) {
                targetBuffer[++currentMember] = unit.m_citizen2;
            }

            if (unit.m_citizen3 != 0 && unit.m_citizen3 != citizenId) {
                targetBuffer[++currentMember] = unit.m_citizen3;
            }

            if (currentMember < 3 && unit.m_citizen4 != 0 && unit.m_citizen4 != citizenId) {
                targetBuffer[++currentMember] = unit.m_citizen4;
            }

            return currentMember > 0;
        }

        public Citizen[] GetCitizensArray() => CitizenManager.instance.m_citizens.m_buffer;

        public void StopMoving(ushort instanceId, bool resetTarget) {
            if (instanceId == 0) return;

            ref CitizenInstance instance = ref CitizenManager.instance.m_instances.m_buffer[instanceId];
            if (instance.m_path != 0) {
                PathManager.instance.ReleasePath(instance.m_path);
                instance.m_path = 0u;
            }

            instance.m_flags &= ~(CitizenInstance.Flags.WaitingTransport | CitizenInstance.Flags.EnteringVehicle | CitizenInstance.Flags.BoredOfWaiting | CitizenInstance.Flags.WaitingTaxi);
            if (resetTarget) {
                instance.Info.m_citizenAI.SetTarget(instanceId, ref instance, 0);
            }
        }

        public ref Citizen GetCitizen(ushort instanceId) {
            if (instanceId == 0) {
                throw new ArgumentOutOfRangeException(nameof(instanceId), "The instance ID cannot be 0");
            }

            var citizenMgr = CitizenManager.instance;
            uint citizenId = citizenMgr.m_instances.m_buffer[instanceId].m_citizen;
            return ref citizenMgr.m_citizens.m_buffer[citizenId];
        }
    }

    internal abstract class HumanAIConnectionBase<TAI>
        where TAI : class {
        protected HumanAIConnectionBase(
            DoRandomMoveDelegate doRandomMove,
            FindEvacuationPlaceDelegate findEvacuationPlace,
            FindVisitPlaceDelegate findVisitPlace,
            GetEntertainmentReasonDelegate getEntertainmentReason,
            GetEvacuationReasonDelegate getEvacuationReason,
            GetShoppingReasonDelegate getShoppingReason,
            StartMovingDelegate startMoving) {
            DoRandomMove = doRandomMove ?? throw new ArgumentNullException(nameof(doRandomMove));
            FindEvacuationPlace = findEvacuationPlace ?? throw new ArgumentNullException(nameof(findEvacuationPlace));
            FindVisitPlace = findVisitPlace ?? throw new ArgumentNullException(nameof(findVisitPlace));
            GetEntertainmentReason = getEntertainmentReason ?? throw new ArgumentNullException(nameof(getEntertainmentReason));
            GetEvacuationReason = getEvacuationReason ?? throw new ArgumentNullException(nameof(getEvacuationReason));
            GetShoppingReason = getShoppingReason ?? throw new ArgumentNullException(nameof(getShoppingReason));
            StartMoving = startMoving ?? throw new ArgumentNullException(nameof(startMoving));
        }

        public delegate bool DoRandomMoveDelegate(TAI instance);

        public delegate void FindEvacuationPlaceDelegate(TAI instance, uint citizenId, ushort sourceBuilding, TransferManager.TransferReason reason);

        public delegate void FindVisitPlaceDelegate(TAI instance, uint citizenId, ushort sourceBuilding, TransferManager.TransferReason reason);

        public delegate TransferManager.TransferReason GetEntertainmentReasonDelegate(TAI instance);

        public delegate TransferManager.TransferReason GetEvacuationReasonDelegate(TAI instance, ushort sourceBuilding);

        public delegate TransferManager.TransferReason GetShoppingReasonDelegate(TAI instance);

        public delegate bool StartMovingDelegate(TAI instance, uint citizenId, ref Citizen citizen, ushort sourceBuilding, ushort targetBuilding);
        public DoRandomMoveDelegate DoRandomMove { get; }
        public FindEvacuationPlaceDelegate FindEvacuationPlace { get; }
        public FindVisitPlaceDelegate FindVisitPlace { get; }
        public GetEntertainmentReasonDelegate GetEntertainmentReason { get; }
        public GetEvacuationReasonDelegate GetEvacuationReason { get; }
        public GetShoppingReasonDelegate GetShoppingReason { get; }
        public StartMovingDelegate StartMoving { get; }
    }

    sealed class ResidentAIConnection : HumanAIConnectionBase<ResidentAI> {
        public ResidentAIConnection(
            DoRandomMoveDelegate doRandomMove,
            FindEvacuationPlaceDelegate findEvacuationPlace,
            FindHospitalDelegate findHospital,
            FindVisitPlaceDelegate findVisitPlace,
            GetEntertainmentReasonDelegate getEntertainmentReason,
            GetEvacuationReasonDelegate getEvacuationReason,
            GetShoppingReasonDelegate getShoppingReason,
            StartMovingDelegate startMoving,
            StartMovingWithOfferDelegate startMovingWithOffer,
            AttemptAutodidactDelegate attemptAutodidact)
        : base(doRandomMove, findEvacuationPlace, findVisitPlace, getEntertainmentReason, getEvacuationReason, getShoppingReason, startMoving) {
            FindHospital = findHospital ?? throw new ArgumentNullException(nameof(findHospital));
            StartMovingWithOffer = startMovingWithOffer ?? throw new ArgumentNullException(nameof(startMovingWithOffer));
            AttemptAutodidact = attemptAutodidact ?? throw new ArgumentNullException(nameof(attemptAutodidact));
        }

        public delegate bool FindHospitalDelegate(ResidentAI instance, uint citizenId, ushort sourceBuilding, TransferManager.TransferReason reason);

        public delegate bool StartMovingWithOfferDelegate(ResidentAI instance, uint citizenId, ref Citizen citizen, ushort sourceBuilding, TransferManager.TransferOffer offer);

        public delegate void AttemptAutodidactDelegate(ResidentAI instance, ref Citizen citizen, ItemClass.Service visitedBuildingType);
        public FindHospitalDelegate FindHospital { get; }
        public StartMovingWithOfferDelegate StartMovingWithOffer { get; }
        public AttemptAutodidactDelegate AttemptAutodidact { get; }
    }

    sealed class TouristAIConnection : HumanAIConnectionBase<TouristAI> {
        public TouristAIConnection(
            GetRandomTargetTypeDelegate getRandomTargetType,
            GetLeavingReasonDelegate getLeavingReason,
            AddTouristVisitDelegate addTouristVisit,
            DoRandomMoveDelegate doRandomMove,
            FindEvacuationPlaceDelegate findEvacuationPlace,
            FindVisitPlaceDelegate findVisitPlace,
            GetEntertainmentReasonDelegate getEntertainmentReason,
            GetEvacuationReasonDelegate getEvacuationReason,
            GetShoppingReasonDelegate getShoppingReason,
            StartMovingDelegate startMoving)
            : base(doRandomMove, findEvacuationPlace, findVisitPlace, getEntertainmentReason, getEvacuationReason, getShoppingReason, startMoving) {
            GetRandomTargetType = getRandomTargetType ?? throw new ArgumentNullException(nameof(getRandomTargetType));
            GetLeavingReason = getLeavingReason ?? throw new ArgumentNullException(nameof(getLeavingReason));
            AddTouristVisit = addTouristVisit ?? throw new ArgumentNullException(nameof(addTouristVisit));
        }

        public delegate TouristAI.Target GetRandomTargetTypeDelegate(TouristAI instance, int doNothingProbability, ref Citizen data);

        public delegate TransferManager.TransferReason GetLeavingReasonDelegate(TouristAI instance, uint citizenId, ref Citizen citizen);

        public delegate void AddTouristVisitDelegate(TouristAI instance, uint citizenId, ushort buildingId);
        public GetRandomTargetTypeDelegate GetRandomTargetType { get; }
        public GetLeavingReasonDelegate GetLeavingReason { get; }
        public AddTouristVisitDelegate AddTouristVisit { get; }
    }
}
