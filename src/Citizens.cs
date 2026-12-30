namespace RealTime.CustomAI {
    using ColossalFramework;
    using RealTime.Config;
    using RealTime.Events;
    using RealTime.GameConnection;
    using RealTime.Simulation;
    using SkyTools.Storage;
    using SkyTools.Tools;
    using System.IO;
    using System;
    using static Constants;

    internal abstract class PersonAI {
        protected PersonAI(RealTimeConfig config, GameConnections connections, CityEvents eventManager) {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            EventMgr = eventManager ?? throw new ArgumentNullException(nameof(eventManager));

            if (connections == null) throw new ArgumentNullException(nameof(connections));

            CitizenMgr = connections.CitizenManager;
            BuildingMgr = connections.BuildingManager;
            TransferMgr = connections.TransferManager;
            TimeInfo = connections.TimeInfo;
            Random = connections.Random;
            WeatherInfo = connections.WeatherInfo;

            CitizenInstancesMaxCount = CitizenMgr.GetMaxInstancesCount();
        }

        protected bool IsWeekend => Config.IsWeekendEnabled && TimeInfo.Now.IsWeekend();

        protected bool IsWorkDay => !Config.IsWeekendEnabled || !TimeInfo.Now.IsWeekend();
        protected RealTimeConfig Config { get; }
        protected CityEvents EventMgr { get; }
        protected CitizenManagerConnection CitizenMgr { get; }
        protected IBuildingManagerConnection BuildingMgr { get; }
        protected TransferManagerConnection TransferMgr { get; }
        protected ITimeInfo TimeInfo { get; }
        protected IRandomizer Random { get; }
        protected RealTime.CustomAI.WeatherInfo WeatherInfo { get; }
        protected uint CitizenInstancesMaxCount { get; }

        protected bool EnsureCitizenCanBeProcessed(uint citizenId, ref Citizen citizen) {
            bool empty = citizen.m_homeBuilding == 0 && citizen.m_workBuilding == 0 &&
                citizen.m_visitBuilding == 0 && citizen.m_instance == 0 && citizen.m_vehicle == 0;
            if (empty
                || (citizen.m_flags & Citizen.Flags.MovingIn) != 0 && citizen.CurrentLocation == Citizen.Location.Home) {
                CitizenMgr.ReleaseCitizen(citizenId);
                return false;
            }

            return !citizen.Collapsed;
        }

        protected ICityEvent GetEventToAttend(uint citizenId, ref Citizen citizen) {
            ushort currentBuilding = citizen.GetBuildingByLocation();
            if (EventMgr.GetEventState(currentBuilding, DateTime.MaxValue) == CityEventState.Ongoing) return null;

            var cityEvents = EventMgr.EventsToAttend;
            for (int i = 0; i < cityEvents.Count; ++i) {
                var cityEvent = cityEvents[i];
                if (CanAttendEvent(citizenId, ref citizen, cityEvent)) return cityEvent;
            }

            return null;
        }

        protected void FindEvacuationPlace(uint citizenId, TransferManager.TransferReason reason)
            => TransferMgr.AddOutgoingOfferFromCurrentPosition(citizenId, reason);

        protected bool IsCitizenVirtual<TAI>(TAI humanAI, ref Citizen citizen, Func<TAI, bool> realizeCitizen) {
            if (citizen.m_instance != 0) return false;

            switch (Config.VirtualCitizens) {
                case VirtualCitizensLevel.None:
                    return false;
                default:
                    return !realizeCitizen(humanAI);
            }
        }

        bool CanAttendEvent(uint citizenId, ref Citizen citizen, ICityEvent cityEvent) {
            var age = Citizen.GetAgeGroup(citizen.m_age);
            var gender = Citizen.GetGender(citizenId);
            var education = citizen.EducationLevel;
            var wealth = citizen.WealthLevel;
            var wellbeing = Citizen.GetWellbeingLevel(citizen.EducationLevel, citizen.m_wellbeing);
            var happiness = Citizen.GetHappinessLevel(Citizen.GetHappiness(citizen.m_health, citizen.m_wellbeing));

            return cityEvent.TryAcceptAttendee(age, gender, education, wealth, wellbeing, happiness, Random);
        }
    }

    sealed class NewCitizenBehavior {
        readonly IRandomizer randomizer;
        readonly RealTimeConfig config;

        public NewCitizenBehavior(IRandomizer randomizer, RealTimeConfig config) {
            this.randomizer = randomizer ?? throw new ArgumentNullException(nameof(randomizer));
            this.config = config ?? throw new ArgumentNullException(nameof(config));
        }

        public Citizen.Education GetEducation(int age, Citizen.Education currentEducation) {
            if (!config.UseSlowAging) return currentEducation;

            int r = randomizer.GetRandomValue(100);
            if (age < 10) return Citizen.Education.Uneducated;
            if (age < 40) return r <= 25 ? Citizen.Education.Uneducated : Citizen.Education.OneSchool;
            if (r < 50) return Citizen.Education.Uneducated;
            if (r < (age < 80 ? 90 : 80)) return Citizen.Education.OneSchool;
            return age < 80 || r < 90 ? Citizen.Education.TwoSchools : Citizen.Education.ThreeSchools;
        }

        public int AdjustCitizenAge(int age) {
            if (!config.UseSlowAging || age <= 1) return age;
            return age <= 15 ? 4 + randomizer.GetRandomValue(40) : 75 + randomizer.GetRandomValue(115);
        }
    }

    sealed class CitizenScheduleStorage : IStorageData {
        const string StorageDataId = "RushHourCitizenSchedule";
        readonly CitizenSchedule[] residentSchedules;
        readonly Citizen[] citizens;
        readonly ITimeInfo timeInfo;

        public CitizenScheduleStorage(CitizenSchedule[] residentSchedules, Func<Citizen[]> citizensProvider, ITimeInfo timeInfo) {
            this.residentSchedules = residentSchedules ?? throw new ArgumentNullException(nameof(residentSchedules));
            if (citizensProvider == null) throw new ArgumentNullException(nameof(citizensProvider));

            this.timeInfo = timeInfo ?? throw new ArgumentNullException(nameof(timeInfo));

            citizens = citizensProvider();
            if (citizens == null || residentSchedules.Length != citizens.Length) {
                throw new ArgumentException($"{nameof(residentSchedules)} and citizens arrays must have equal length");
            }
        }

        string IStorageData.StorageDataId => StorageDataId;

        // skip the same slots on read and write so the records stay aligned
        void IStorageData.ReadData(Stream source) {
            if (source == null) throw new ArgumentNullException(nameof(source));

            byte[] buffer = new byte[CitizenSchedule.DataRecordSize];
            long referenceTime = timeInfo.Now.Date.Ticks;

            for (int i = 0; i < citizens.Length; ++i) {
                var flags = citizens[i].m_flags;
                if ((flags & Citizen.Flags.Created) == 0
                    || (flags & Citizen.Flags.DummyTraffic) != 0) {
                    continue;
                }

                int read = 0;
                while (read < buffer.Length) {
                    int n = source.Read(buffer, read, buffer.Length - read);
                    if (n == 0) throw new EndOfStreamException("The citizen schedule data ended early.");
                    read += n;
                }
                residentSchedules[i].Read(buffer, referenceTime);
            }
        }

        void IStorageData.StoreData(Stream target) {
            if (target == null) throw new ArgumentNullException(nameof(target));

            byte[] buffer = new byte[CitizenSchedule.DataRecordSize];
            long referenceTime = timeInfo.Now.Date.Ticks;

            for (int i = 0; i < citizens.Length; ++i) {
                var flags = citizens[i].m_flags;
                if ((flags & Citizen.Flags.Created) == 0
                    || (flags & Citizen.Flags.DummyTraffic) != 0) {
                    continue;
                }

                residentSchedules[i].Write(buffer, referenceTime);
                target.Write(buffer, 0, buffer.Length);
            }
        }
    }

    sealed class WeatherInfo {
        readonly WeatherManagerConnection weatherManager;
        readonly IRandomizer randomizer;
        uint stayInsideChance;
        bool isDisasterHazardActive;

        public WeatherInfo(WeatherManagerConnection weatherManager, IRandomizer randomizer) {
            this.weatherManager = weatherManager ?? throw new ArgumentNullException(nameof(weatherManager));
            this.randomizer = randomizer ?? throw new ArgumentNullException(nameof(randomizer));
        }

        public bool IsBadWeather => isDisasterHazardActive || stayInsideChance != 0 && randomizer.ShouldOccur(stayInsideChance);

        public void Update() {
            float weatherFactor = weatherManager.GetRainIntensity() + weatherManager.GetSnowIntensity() / 2f;
            UpdateDisasterHazard();

            if (weatherFactor < BadWeatherPrecipitationThreshold) {
                stayInsideChance = 0u;
                return;
            }

            stayInsideChance = MinimumStayInsideChanceOnPrecipitation
                    + (uint)((weatherFactor - BadWeatherPrecipitationThreshold)
                    * ((100u - MinimumStayInsideChanceOnPrecipitation) / (1f - BadWeatherPrecipitationThreshold)));
        }

        void UpdateDisasterHazard() {
            if (DisasterManager.instance.m_disasterCount == 0) {
                isDisasterHazardActive = false;
                return;
            }

            for (int i = 1; i < DisasterManager.instance.m_disasters.m_size; i++) {
                ref DisasterData disaster = ref DisasterManager.instance.m_disasters.m_buffer[i];

                if ((disaster.m_flags & DisasterData.Flags.Significant) == 0
                    || (disaster.m_flags & (DisasterData.Flags.Active | DisasterData.Flags.Located)) == 0) {
                    continue;
                }

                isDisasterHazardActive = true;
                return;
            }

            isDisasterHazardActive = false;
        }
    }

    sealed class Tourists : PersonAI {
        readonly TouristAIConnection touristAI;
        readonly SpareTimeBehavior spareTimeBehavior;

        public Tourists(
            RealTimeConfig config,
            GameConnections connections,
            TouristAIConnection touristAI,
            CityEvents eventManager,
            SpareTimeBehavior spareTimeBehavior)
            : base(config, connections, eventManager) {
            this.touristAI = touristAI ?? throw new ArgumentNullException(nameof(touristAI));
            this.spareTimeBehavior = spareTimeBehavior ?? throw new ArgumentNullException(nameof(spareTimeBehavior));
        }

        enum TouristTarget {
            DoNothing = 0,
            LeaveCity = 1,
            Shopping = 2,
            Relaxing = 3,
            Party,
            Hotel,
        }

        public void UpdateLocation(TouristAI instance, uint citizenId, ref Citizen citizen) {
            if (!EnsureCitizenCanBeProcessed(citizenId, ref citizen)) return;

            if (citizen.Dead || citizen.Sick) {
                CitizenMgr.ReleaseCitizen(citizenId);
                return;
            }

            switch (citizen.CurrentLocation) {
                case Citizen.Location.Home:
                case Citizen.Location.Work:
                    CitizenMgr.ReleaseCitizen(citizenId);
                    break;
                case Citizen.Location.Visit:
                    ProcessVisit(instance, citizenId, ref citizen);
                    break;
                case Citizen.Location.Moving:
                    ProcessMoving(instance, citizenId, ref citizen);
                    break;
            }
        }

        void ProcessMoving(TouristAI instance, uint citizenId, ref Citizen citizen) {
            ushort instanceId = citizen.m_instance;
            ushort vehicleId = citizen.m_vehicle;

            if (instanceId == 0) {
                if (vehicleId == 0) {
                    CitizenMgr.ReleaseCitizen(citizenId);
                }

                return;
            }

            bool isEvacuating = (citizen.m_flags & Citizen.Flags.Evacuating) != 0;
            if (vehicleId == 0 && !isEvacuating && CitizenMgr.IsAreaEvacuating(instanceId)) {
                TransferMgr.AddOutgoingOfferFromCurrentPosition(citizenId, touristAI.GetEvacuationReason(instance, 0));
                return;
            }

            if (isEvacuating) return;

            if (CitizenMgr.InstanceHasFlags(instanceId, CitizenInstance.Flags.TargetIsNode | CitizenInstance.Flags.OnTour, all: true)) {
                FindRandomVisitPlace(instance, citizenId, ref citizen, TouristDoNothingProbability, 0);
                return;
            }

            ushort targetBuildingId = citizen.m_visitBuilding;

            TouristTarget target;
            if (CitizenMgr.InstanceHasFlags(instanceId, CitizenInstance.Flags.TargetIsNode)) {
                if (CitizenMgr.GetTargetNode(instanceId) != 0) {
                    target = TouristTarget.Relaxing;
                } else {
                    return;
                }
            } else {
                if (targetBuildingId == 0) {
                    targetBuildingId = CitizenMgr.GetTargetBuilding(instanceId);
                }

                BuildingMgr.GetBuildingService(targetBuildingId, out var targetService, out var targetSubService);
                switch (targetService) {
                    case ItemClass.Service.Commercial when targetSubService == ItemClass.SubService.CommercialTourist:
                        return;
                    case ItemClass.Service.Commercial when targetSubService == ItemClass.SubService.CommercialLeisure:
                        target = TouristTarget.Party;
                        break;
                    case ItemClass.Service.Tourism:
                    case ItemClass.Service.Beautification:
                    case ItemClass.Service.Monument:
                        target = TouristTarget.Relaxing;
                        break;
                    case ItemClass.Service.Commercial:
                        target = TouristTarget.Shopping;
                        break;
                    default:
                        return;
                }
            }

            if (GetTouristGoingOutChance(ref citizen, target) > 0) return;

            ushort hotel = FindHotel(targetBuildingId);
            if (hotel != 0) {
                StartMovingToVisitBuilding(instance, citizenId, ref citizen, 0, hotel);
            } else {
                touristAI.FindVisitPlace(instance, citizenId, 0, touristAI.GetLeavingReason(instance, citizenId, ref citizen));
            }
        }

        void ProcessVisit(TouristAI instance, uint citizenId, ref Citizen citizen) {
            ushort visitBuilding = citizen.m_visitBuilding;
            if (visitBuilding == 0) {
                CitizenMgr.ReleaseCitizen(citizenId);
                return;
            }

            if (BuildingMgr.BuildingHasFlags(visitBuilding, Building.Flags.Evacuating)) {
                touristAI.FindEvacuationPlace(instance, citizenId, visitBuilding, touristAI.GetEvacuationReason(instance, visitBuilding));
                return;
            }

            switch (BuildingMgr.GetBuildingService(visitBuilding)) {
                case ItemClass.Service.Disaster:
                    if (BuildingMgr.BuildingHasFlags(visitBuilding, Building.Flags.Downgrading)) {
                        citizen.m_flags &= ~Citizen.Flags.Evacuating;
                        FindRandomVisitPlace(instance, citizenId, ref citizen, 0, visitBuilding);
                    }

                    return;

                case ItemClass.Service.Commercial
                    when BuildingMgr.GetBuildingSubService(visitBuilding) == ItemClass.SubService.CommercialTourist
                        && !Random.ShouldOccur(GetHotelLeaveChance()):
                    return;
            }

            var currentEvent = EventMgr.GetCityEvent(visitBuilding);
            if (currentEvent != null && currentEvent.StartTime < TimeInfo.Now) {
                if (Random.ShouldOccur(TouristShoppingChance)) {
                    BuildingMgr.ModifyMaterialBuffer(visitBuilding, TransferManager.TransferReason.Shopping, -ShoppingGoodsAmount);
                }

                return;
            }

            if (Random.ShouldOccur(TouristEventChance) && !WeatherInfo.IsBadWeather) {
                var cityEvent = GetEventToAttend(citizenId, ref citizen);
                if (cityEvent != null
                    && StartMovingToVisitBuilding(instance, citizenId, ref citizen, citizen.GetBuildingByLocation(), cityEvent.BuildingId)) {
                    return;
                }
            }

            FindRandomVisitPlace(instance, citizenId, ref citizen, 0, visitBuilding);
        }

        void FindRandomVisitPlace(TouristAI instance, uint citizenId, ref Citizen citizen, int doNothingProbability, ushort currentBuilding) {
            var target = (TouristTarget)touristAI.GetRandomTargetType(instance, doNothingProbability, ref citizen);
            target = AdjustTargetToTimeAndWeather(ref citizen, target);

            switch (target) {
                case TouristTarget.LeaveCity:
                    touristAI.FindVisitPlace(instance, citizenId, currentBuilding, touristAI.GetLeavingReason(instance, citizenId, ref citizen));
                    break;
                case TouristTarget.Shopping:
                    touristAI.FindVisitPlace(instance, citizenId, currentBuilding, touristAI.GetShoppingReason(instance));
                    break;
                case TouristTarget.Relaxing:
                    touristAI.FindVisitPlace(instance, citizenId, currentBuilding, touristAI.GetEntertainmentReason(instance));
                    break;
                case TouristTarget.Party:
                    ushort leisureBuilding = BuildingMgr.FindActiveBuilding(
                        currentBuilding,
                        LeisureSearchDistance,
                        ItemClass.Service.Commercial,
                        ItemClass.SubService.CommercialLeisure);
                    if (leisureBuilding == 0) {
                        goto case TouristTarget.Hotel;
                    }

                    StartMovingToVisitBuilding(instance, citizenId, ref citizen, currentBuilding, leisureBuilding);
                    break;
                case TouristTarget.Hotel:
                    ushort hotel = FindHotel(currentBuilding);
                    if (hotel == 0) {
                        goto case TouristTarget.LeaveCity;
                    }

                    StartMovingToVisitBuilding(instance, citizenId, ref citizen, currentBuilding, hotel);
                    break;
            }
        }

        TouristTarget AdjustTargetToTimeAndWeather(ref Citizen citizen, TouristTarget target) {
            switch (target) {
                case TouristTarget.Shopping:
                case TouristTarget.Relaxing:
                case TouristTarget.Party:
                    uint goingOutChance = GetTouristGoingOutChance(ref citizen, target);
                    if (!Random.ShouldOccur(goingOutChance)) return TouristTarget.Hotel;

                    if (target == TouristTarget.Relaxing && TimeInfo.IsNightTime) return TouristTarget.Party;

                    goto default;
                default:
                    return target;
            }
        }

        uint GetTouristGoingOutChance(ref Citizen citizen, TouristTarget target) {
            var age = Citizen.GetAgeGroup(citizen.m_age);
            switch (target) {
                case TouristTarget.Shopping:
                    return spareTimeBehavior.GetShoppingChance(age);
                case TouristTarget.Relaxing when WeatherInfo.IsBadWeather:
                    return 0u;
                case TouristTarget.Party:
                case TouristTarget.Relaxing:
                    return spareTimeBehavior.GetRelaxingChance(age);
                default:
                    return 100u;
            }
        }

        ushort FindHotel(ushort currentBuilding) {
            if (!Random.ShouldOccur(FindHotelChance)) return 0;

            return BuildingMgr.FindActiveBuilding(
                currentBuilding,
                HotelSearchDistance,
                ItemClass.Service.Commercial,
                ItemClass.SubService.CommercialTourist);
        }

        bool StartMovingToVisitBuilding(TouristAI instance, uint citizenId, ref Citizen citizen, ushort currentBuilding, ushort visitBuilding) {
            citizen.SetVisitplace(citizenId, visitBuilding, 0u);
            if (citizen.m_visitBuilding == 0) {
                return false;
            }

            if (!touristAI.StartMoving(instance, citizenId, ref citizen, currentBuilding, visitBuilding)) {
                citizen.SetVisitplace(citizenId, 0, 0u);
                return false;
            }

            return true;
        }

        uint GetHotelLeaveChance() => TimeInfo.IsNightTime ? 0u : (uint)((TimeInfo.CurrentHour - Config.WakeUpHour) / 0.03f);
    }
}
