namespace RealTime.CustomAI {
    using RealTime.Config;
    using RealTime.Events;
    using RealTime.GameConnection;
    using SkyTools.Tools;
    using System;
    using UnityEngine;
    using static Constants;

    sealed class Residents : PersonAI {
        readonly ResidentAIConnection residentAI;
        readonly Buildings buildingAI;
        readonly WorkBehavior workBehavior;
        readonly SpareTimeBehavior spareTimeBehavior;
        readonly TravelBehavior travelBehavior;
        readonly CitizenSchedule[] residentSchedules;
        readonly float abandonCarRideToWorkDurationThreshold;
        readonly float abandonCarRideDurationThreshold;

        float simulationCycle;

        public Residents(
            RealTimeConfig config,
            GameConnections connections,
            ResidentAIConnection residentAI,
            CityEvents eventManager,
            Buildings buildingAI,
            WorkBehavior workBehavior,
            SpareTimeBehavior spareTimeBehavior,
            TravelBehavior travelBehavior)
            : base(config, connections, eventManager) {
            this.residentAI = residentAI ?? throw new ArgumentNullException(nameof(residentAI));
            this.buildingAI = buildingAI ?? throw new ArgumentNullException(nameof(buildingAI));
            this.workBehavior = workBehavior ?? throw new ArgumentNullException(nameof(workBehavior));
            this.spareTimeBehavior = spareTimeBehavior ?? throw new ArgumentNullException(nameof(spareTimeBehavior));
            this.travelBehavior = travelBehavior ?? throw new ArgumentNullException(nameof(travelBehavior));

            residentSchedules = new CitizenSchedule[CitizenMgr.GetMaxCitizensCount()];
            abandonCarRideDurationThreshold = Constants.MaxTravelTime * 0.8f;
            abandonCarRideToWorkDurationThreshold = Constants.MaxTravelTime;
        }
        public bool CanCitizensGrowUp { get; private set; }

        // finish the current trip before picking the next stop
        public void UpdateLocation(ResidentAI instance, uint citizenId, ref Citizen citizen) {
            if (!EnsureCitizenCanBeProcessed(citizenId, ref citizen)) {
                residentSchedules[citizenId] = default;
                return;
            }

            ref CitizenSchedule schedule = ref residentSchedules[citizenId];
            if (citizen.Dead) {
                ProcessCitizenDead(instance, citizenId, ref citizen);
                schedule.Schedule(ResidentState.Unknown);
                return;
            }

            if (citizen.Sick && ProcessCitizenSick(instance, citizenId, ref citizen)
                || citizen.Arrested && ProcessCitizenArrested(ref citizen)) {
                schedule.Schedule(ResidentState.Unknown);
                return;
            }

            switch (UpdateCitizenState(ref citizen, ref schedule)) {
                case ScheduleAction.Ignore:
                    return;
                case ScheduleAction.ProcessTransition when ProcessCitizenMoving(ref schedule, citizenId, ref citizen):
                    return;
            }

            switch (schedule.CurrentState) {
                case ResidentState.Unknown:
                    citizen.CurrentLocation = Citizen.Location.Moving;
                    return;
                case ResidentState.Evacuation:
                    schedule.Schedule(ResidentState.InShelter);
                    break;
            }

            if (TimeInfo.Now < schedule.ScheduledStateTime) return;

            bool updated = schedule.CurrentState != ResidentState.InShelter && UpdateCitizenSchedule(ref schedule, citizenId, ref citizen);
            ExecuteCitizenSchedule(ref schedule, instance, citizenId, ref citizen, updated);
        }

        // only a trip from home to work belongs in the commute estimate
        public void RegisterCitizenArrival(uint citizenId) {
            ref CitizenSchedule schedule = ref residentSchedules[citizenId];
            switch (CitizenMgr.GetCitizenLocation(citizenId)) {
                case Citizen.Location.Work:
                    schedule.UpdateTravelTimeToWork(TimeInfo.Now);
                    break;
                case Citizen.Location.Moving:
                    return;
            }

            schedule.DepartureTime = default;
        }

        public void ProcessWaitingForTransport(ResidentAI instance, uint citizenId, ushort instanceId) {
            const CitizenInstance.Flags flagsMask = CitizenInstance.Flags.BoredOfWaiting | CitizenInstance.Flags.EnteringVehicle;

            if (!Config.CanAbandonJourney
                || CitizenMgr.GetInstanceFlags(instanceId, flagsMask) != CitizenInstance.Flags.BoredOfWaiting
                || (CitizenMgr.GetInstanceWaitCounter(instanceId) & 0x3F) != 1) {
                return;
            }

            ref Citizen citizen = ref CitizenMgr.GetCitizen(instanceId);
            ushort targetBuilding = CitizenMgr.GetTargetBuilding(instanceId);

            buildingAI.RegisterReachingTrouble(targetBuilding);
            if (targetBuilding == citizen.m_homeBuilding) return;

            CitizenMgr.StopMoving(instanceId, resetTarget: false);
            DoScheduledHome(ref residentSchedules[citizenId], instance, citizenId, ref citizen);
        }

        public void RegisterCitizenDeparture(uint citizenId) {
            if (CitizenMgr.GetCitizenLocation(citizenId) == Citizen.Location.Moving) {
                ref CitizenSchedule schedule = ref residentSchedules[citizenId];
                schedule.DepartureTime = TimeInfo.Now;
            }
        }

        public void BeginNewHourCycleProcessing(int hour) {
            if (hour == 0) {
                workBehavior.BeginNewDay();
                todayWakeUp = TimeInfo.Now.Date.AddHours(Config.WakeUpHour);
            }

            CanCitizensGrowUp = true;
        }

        public void EndHourCycleProcessing() {
            if (Config.UseSlowAging) {
                CanCitizensGrowUp = false;
            }
        }

        public void BeginNewDayForCitizen(uint citizenId) {
            if (citizenId != 0) {
                ProcessVacation(citizenId);
            }
        }

        public bool CanMakeBabies(uint citizenId, ref Citizen citizen) {
            uint idFlag = citizenId % 3;
            uint timeFlag = (uint)TimeInfo.CurrentHour % 3;
            if (!Config.UseSlowAging) {
                idFlag = 0;
                timeFlag = 0;
            }

            if (timeFlag != idFlag || citizen.Dead || (citizen.m_flags & Citizen.Flags.MovingIn) != 0) return false;

            switch (Citizen.GetAgeGroup(citizen.m_age)) {
                case Citizen.AgeGroup.Young:
                    return Citizen.GetGender(citizenId) == Citizen.Gender.Male
                        || Random.ShouldOccur(Constants.YoungFemalePregnancyChance);
                case Citizen.AgeGroup.Adult:
                    return true;
                default:
                    return false;
            }
        }

        public void SetSimulationCyclePeriod(float cyclePeriod) {
            simulationCycle = cyclePeriod;
        }

        public CitizenScheduleStorage storage() =>
            new CitizenScheduleStorage(residentSchedules, CitizenMgr.GetCitizensArray, TimeInfo);

        public ref CitizenSchedule GetCitizenSchedule(uint citizenId) {
            if (citizenId == 0) {
                throw new ArgumentOutOfRangeException(nameof(citizenId), citizenId, "The citizen ID cannot be 0");
            }

            return ref residentSchedules[citizenId];
        }

        DateTime todayWakeUp;

        enum ScheduleAction {
            Ignore,
            ProcessTransition,
            ProcessState,
        }

        void ProcessCitizenDead(ResidentAI instance, uint citizenId, ref Citizen citizen) {
            ushort currentBuilding = citizen.GetBuildingByLocation();
            switch (citizen.CurrentLocation) {
                case Citizen.Location.Home when currentBuilding != 0:
                    citizen.SetWorkplace(citizenId, 0, 0u);
                    citizen.SetVisitplace(citizenId, 0, 0u);
                    break;
                case Citizen.Location.Work when currentBuilding != 0:
                    citizen.SetHome(citizenId, 0, 0u);
                    citizen.SetVisitplace(citizenId, 0, 0u);
                    break;
                case Citizen.Location.Visit when currentBuilding != 0:
                    citizen.SetHome(citizenId, 0, 0u);
                    citizen.SetWorkplace(citizenId, 0, 0u);

                    if (BuildingMgr.GetBuildingService(citizen.m_visitBuilding) == ItemClass.Service.HealthCare) return;

                    break;
                case Citizen.Location.Moving when citizen.m_vehicle != 0:
                    citizen.SetHome(citizenId, 0, 0u);
                    citizen.SetWorkplace(citizenId, 0, 0u);
                    citizen.SetVisitplace(citizenId, 0, 0u);
                    return;
                default:
                    residentSchedules[citizenId] = default;
                    CitizenMgr.ReleaseCitizen(citizenId);
                    return;
            }

            residentAI.FindHospital(instance, citizenId, currentBuilding, TransferManager.TransferReason.Dead);
        }

        bool ProcessCitizenArrested(ref Citizen citizen) {
            switch (citizen.CurrentLocation) {
                case Citizen.Location.Moving:
                    return false;
                case Citizen.Location.Visit
                    when BuildingMgr.GetBuildingService(citizen.m_visitBuilding) == ItemClass.Service.PoliceDepartment:
                    return true;
            }

            citizen.Arrested = false;
            return false;
        }

        bool ProcessCitizenSick(ResidentAI instance, uint citizenId, ref Citizen citizen) {
            var currentLocation = citizen.CurrentLocation;
            if (currentLocation == Citizen.Location.Moving) return false;

            ushort currentBuilding = citizen.GetBuildingByLocation();

            if (currentLocation != Citizen.Location.Home && currentBuilding == 0) {
                citizen.CurrentLocation = Citizen.Location.Home;
                return true;
            }

            if (currentLocation != Citizen.Location.Home && citizen.m_vehicle != 0) return true;

            if (currentLocation == Citizen.Location.Visit) {
                ushort visitBuilding = citizen.m_visitBuilding;
                switch (BuildingMgr.GetBuildingService(visitBuilding)) {
                    case ItemClass.Service.HealthCare:
                        UpdateSickStateOnVisitingHealthcare(citizenId, visitBuilding, ref citizen);
                        return true;
                    case ItemClass.Service.Disaster when !BuildingMgr.BuildingHasFlags(visitBuilding, Building.Flags.Downgrading):
                        return true;
                }
            }

            residentAI.FindHospital(instance, citizenId, currentBuilding, TransferManager.TransferReason.Sick);
            return true;
        }

        void DoScheduledEvacuation(ref CitizenSchedule schedule, ResidentAI instance, uint citizenId, ref Citizen citizen) {
            schedule.Schedule(ResidentState.Unknown);
            ushort building = citizen.GetBuildingByLocation();
            if (building == 0) {
                TransferMgr.AddOutgoingOfferFromCurrentPosition(citizenId, residentAI.GetEvacuationReason(instance, 0));
            } else {
                residentAI.FindEvacuationPlace(instance, citizenId, building, residentAI.GetEvacuationReason(instance, building));
            }
        }

        bool ProcessCitizenInShelter(ref CitizenSchedule schedule, ref Citizen citizen) {
            ushort shelter = citizen.m_visitBuilding;
            if (BuildingMgr.BuildingHasFlags(shelter, Building.Flags.Downgrading)) {
                citizen.m_flags &= ~Citizen.Flags.Evacuating;
                return true;
            }

            if (schedule.ScheduledState != ResidentState.Unknown) {
                schedule.Schedule(ResidentState.Unknown);
            }

            return false;
        }

        ScheduleAction UpdateCitizenState(ref Citizen citizen, ref CitizenSchedule schedule) {
            if (schedule.CurrentState == ResidentState.Ignored) return ScheduleAction.Ignore;

            if ((citizen.m_flags & Citizen.Flags.DummyTraffic) != 0) {
                schedule.CurrentState = ResidentState.Ignored;
                return ScheduleAction.Ignore;
            }

            var location = citizen.CurrentLocation;
            if (location == Citizen.Location.Moving) {
                if (CitizenMgr.InstanceHasFlags(
                    citizen.m_instance,
                    CitizenInstance.Flags.OnTour | CitizenInstance.Flags.TargetIsNode,
                    all: true)) {
                    schedule.Hint = ScheduleHint.OnTour;
                }

                schedule.CurrentState = ResidentState.InTransition;
                return ScheduleAction.ProcessTransition;
            }

            ushort currentBuilding = citizen.GetBuildingByLocation();
            if (currentBuilding == 0) {
                schedule.CurrentState = ResidentState.Unknown;
                return ScheduleAction.ProcessState;
            }

            if (BuildingMgr.BuildingHasFlags(currentBuilding, Building.Flags.Evacuating)) {
                schedule.CurrentState = ResidentState.Evacuation;
                return ScheduleAction.ProcessState;
            }

            var buildingService = BuildingMgr.GetBuildingService(currentBuilding);
            switch (location) {
                case Citizen.Location.Home:
                    schedule.CurrentState = ResidentState.AtHome;
                    return ScheduleAction.ProcessState;
                case Citizen.Location.Work:
                    if (citizen.m_visitBuilding == currentBuilding && schedule.WorkStatus != WorkStatus.Working) {
                        // shopping at your own workplace also sets the work flag
                        goto case Citizen.Location.Visit;
                    }

                    switch (buildingService) {
                        case ItemClass.Service.Electricity:
                        case ItemClass.Service.Water:
                        case ItemClass.Service.HealthCare:
                        case ItemClass.Service.PoliceDepartment:
                        case ItemClass.Service.FireDepartment:
                        case ItemClass.Service.Disaster:
                            if (BuildingMgr.IsAreaEvacuating(currentBuilding)) {
                                schedule.CurrentState = ResidentState.InShelter;
                                return ScheduleAction.ProcessState;
                            }

                            break;
                    }

                    schedule.CurrentState = ResidentState.AtSchoolOrWork;
                    return ScheduleAction.ProcessState;
                case Citizen.Location.Visit:
                    switch (buildingService) {
                        case ItemClass.Service.Beautification:
                        case ItemClass.Service.Monument:
                        case ItemClass.Service.Tourism:
                        case ItemClass.Service.Commercial
                            when BuildingMgr.GetBuildingSubService(currentBuilding) == ItemClass.SubService.CommercialLeisure
                                && schedule.WorkStatus != WorkStatus.Working:

                            schedule.CurrentState = ResidentState.Relaxing;
                            return ScheduleAction.ProcessState;
                        case ItemClass.Service.Commercial:
                            schedule.CurrentState = ResidentState.Shopping;
                            return ScheduleAction.ProcessState;
                        case ItemClass.Service.Disaster:
                            schedule.CurrentState = ResidentState.InShelter;
                            return ScheduleAction.ProcessState;
                    }

                    schedule.CurrentState = ResidentState.Visiting;
                    return ScheduleAction.ProcessState;
            }

            return ScheduleAction.Ignore;
        }

        bool UpdateCitizenSchedule(ref CitizenSchedule schedule, uint citizenId, ref Citizen citizen) {
            ushort workBuilding = citizen.m_workBuilding;
            if (schedule.WorkBuilding != workBuilding || workBuilding == 0 && schedule.WorkShift != WorkShift.Unemployed) {
                schedule.WorkBuilding = workBuilding;
                workBehavior.UpdateWorkShift(ref schedule, Citizen.GetAgeGroup(citizen.m_age));
                if (schedule.CurrentState == ResidentState.AtSchoolOrWork && schedule.ScheduledStateTime == default) {
                    schedule.Schedule(ResidentState.Unknown, TimeInfo.Now.FutureHour(schedule.WorkShiftEndHour));
                } else if (schedule.WorkBuilding == 0
                    && (schedule.ScheduledState == ResidentState.AtSchoolOrWork || schedule.WorkStatus == WorkStatus.Working)) {
                    schedule.Schedule(ResidentState.Unknown);
                }
            }

            if (schedule.ScheduledState != ResidentState.Unknown) return false;

            if (schedule.WorkStatus == WorkStatus.Working) {
                schedule.WorkStatus = WorkStatus.None;
            }

            var nextActivityTime = todayWakeUp;
            if (schedule.CurrentState != ResidentState.AtSchoolOrWork
                && workBuilding != 0
                && schedule.WorkStatus != WorkStatus.OnVacation) {
                if (ScheduleWork(ref schedule, ref citizen)) return true;

                if (schedule.ScheduledStateTime > nextActivityTime) {
                    nextActivityTime = schedule.ScheduledStateTime;
                }
            }

            if (ScheduleShopping(ref schedule, ref citizen, localOnly: false)) return true;

            if (ScheduleRelaxing(ref schedule, citizenId, ref citizen)) return true;

            if (schedule.CurrentState == ResidentState.AtHome) {
                if (Random.ShouldOccur(StayHomeAllDayChance)) {
                    if (nextActivityTime < TimeInfo.Now) {
                        nextActivityTime = todayWakeUp.FutureHour(Config.WakeUpHour);
                    }
                } else {
                    nextActivityTime = default;
                }

                schedule.Schedule(ResidentState.Unknown, nextActivityTime);
            } else {
                schedule.Schedule(ResidentState.AtHome);
            }

            return true;
        }

        void ExecuteCitizenSchedule(ref CitizenSchedule schedule, ResidentAI instance, uint citizenId, ref Citizen citizen, bool noReschedule) {
            if (ProcessCurrentState(ref schedule, instance, citizenId, ref citizen)
                && schedule.ScheduledState == ResidentState.Unknown
                && !noReschedule) {

                UpdateCitizenSchedule(ref schedule, citizenId, ref citizen);
            }

            if (TimeInfo.Now < schedule.ScheduledStateTime) return;

            if (schedule.CurrentState == ResidentState.AtHome
                && schedule.ScheduledState != ResidentState.InShelter
                && IsCitizenVirtual(instance, ref citizen, ShouldRealizeCitizen)) {
                schedule.Schedule(ResidentState.Unknown);
                return;
            }

            bool executed;
            switch (schedule.ScheduledState) {
                case ResidentState.AtHome:
                    DoScheduledHome(ref schedule, instance, citizenId, ref citizen);
                    return;
                case ResidentState.AtSchoolOrWork:
                    DoScheduledWork(ref schedule, instance, citizenId, ref citizen);
                    return;
                case ResidentState.Shopping when schedule.WorkStatus == WorkStatus.Working:
                    DoScheduledLunch(ref schedule, instance, citizenId, ref citizen);
                    return;
                case ResidentState.Shopping:
                    executed = DoScheduledShopping(ref schedule, instance, citizenId, ref citizen);
                    break;
                case ResidentState.Relaxing:
                    executed = DoScheduledRelaxing(ref schedule, instance, citizenId, ref citizen);
                    break;
                case ResidentState.InShelter when schedule.CurrentState != ResidentState.InShelter:
                    DoScheduledEvacuation(ref schedule, instance, citizenId, ref citizen);
                    return;
                default:
                    return;
            }

            if (!executed && (schedule.CurrentState == ResidentState.AtSchoolOrWork || schedule.CurrentState == ResidentState.InShelter)) {
                schedule.Schedule(ResidentState.Unknown);
                DoScheduledHome(ref schedule, instance, citizenId, ref citizen);
            }
        }

        bool ProcessCurrentState(ref CitizenSchedule schedule, ResidentAI instance, uint citizenId, ref Citizen citizen) {
            switch (schedule.CurrentState) {
                case ResidentState.AtHome:
                    return RescheduleAtHome(ref schedule, citizenId, ref citizen);
                case ResidentState.Shopping:
                    return ProcessCitizenShopping(ref schedule, citizenId, ref citizen);
                case ResidentState.Relaxing:
                    return ProcessCitizenRelaxing(ref schedule, citizenId, ref citizen);
                case ResidentState.Visiting:
                    return ProcessCitizenVisit(ref schedule, instance, citizenId, ref citizen);
                case ResidentState.InShelter:
                    return ProcessCitizenInShelter(ref schedule, ref citizen);
            }

            return false;
        }

        bool ShouldRealizeCitizen(ResidentAI ai) => residentAI.DoRandomMove(ai);

        void UpdateSickStateOnVisitingHealthcare(uint citizenId, ushort buildingId, ref Citizen citizen) {
            var citizenAge = Citizen.GetAgeGroup(citizen.m_age);
            if ((citizenAge == Citizen.AgeGroup.Child || citizenAge == Citizen.AgeGroup.Teen) && BuildingMgr.IsBuildingAIOfType<ChildcareAI>(buildingId)
                || citizenAge == Citizen.AgeGroup.Senior && BuildingMgr.IsBuildingAIOfType<EldercareAI>(buildingId)) {
                if (citizen.m_health > Random.GetRandomValue(100u)) {
                    citizen.Sick = false;
                }
            }
        }

        void DoScheduledHome(ref CitizenSchedule schedule, ResidentAI instance, uint citizenId, ref Citizen citizen) {
            ushort homeBuilding = citizen.m_homeBuilding;
            if (homeBuilding == 0) return;

            ushort currentBuilding = citizen.GetBuildingByLocation();
            citizen.m_flags &= ~Citizen.Flags.Evacuating;

            if (residentAI.StartMoving(instance, citizenId, ref citizen, currentBuilding, homeBuilding)) {
                citizen.SetVisitplace(citizenId, 0, 0u);
                schedule.Schedule(ResidentState.Unknown);
            }
        }

        bool RescheduleAtHome(ref CitizenSchedule schedule, uint citizenId, ref Citizen citizen) {
            if (schedule.CurrentState != ResidentState.AtHome || TimeInfo.Now < schedule.ScheduledStateTime) return false;

            if (schedule.ScheduledState != ResidentState.Relaxing && schedule.ScheduledState != ResidentState.Shopping) return false;

            if (schedule.ScheduledState != ResidentState.Shopping && WeatherInfo.IsBadWeather) {
                schedule.Schedule(ResidentState.Unknown);
                return true;
            }

            var age = Citizen.GetAgeGroup(citizen.m_age);
            uint goingOutChance = schedule.ScheduledState == ResidentState.Shopping
                ? spareTimeBehavior.GetShoppingChance(age)
                : spareTimeBehavior.GetRelaxingChance(age, schedule.WorkShift);

            if (goingOutChance > 0) return false;

            schedule.Schedule(ResidentState.Unknown);
            return true;
        }
        readonly uint[] family = new uint[4];

        // a short trip to a shop still fits if work is a few hours away
        bool ScheduleWork(ref CitizenSchedule s, ref Citizen citizen) {
            ushort here = citizen.GetBuildingByLocation();
            if (!workBehavior.ScheduleGoToWork(ref s, here, simulationCycle)) return false;
            float left = (float)(s.ScheduledStateTime - TimeInfo.Now).TotalHours;
            if (left <= PrepareToWorkHours) return true;
            if (left > MaxTravelTime) return false;
            if (s.CurrentState != ResidentState.AtHome) s.Schedule(ResidentState.AtHome);
            else ScheduleShopping(ref s, ref citizen, localOnly: true);
            return true;
        }

        void DoScheduledWork(ref CitizenSchedule s, ResidentAI instance, uint id, ref Citizen citizen) {
            ushort here = citizen.GetBuildingByLocation();
            s.WorkStatus = WorkStatus.Working;
            if (here == s.WorkBuilding && s.CurrentState != ResidentState.AtSchoolOrWork) {
                citizen.SetVisitplace(id, 0, 0u);
                citizen.CurrentLocation = Citizen.Location.Work;
                return;
            }
            if (!residentAI.StartMoving(instance, id, ref citizen, here, s.WorkBuilding)) {
                s.Schedule(ResidentState.Unknown);
                return;
            }
            if (s.CurrentState != ResidentState.AtHome) s.DepartureTime = default;
            var age = Citizen.GetAgeGroup(citizen.m_age);
            if (!workBehavior.ScheduleLunch(ref s, age)) workBehavior.ScheduleReturnFromWork(ref s, age);
        }

        void DoScheduledLunch(ref CitizenSchedule s, ResidentAI instance, uint id, ref Citizen citizen) {
            if (MoveToCommercialBuilding(instance, id, ref citizen, LocalSearchDistance) != 0)
                workBehavior.ScheduleReturnFromLunch(ref s);
            else workBehavior.ScheduleReturnFromWork(ref s, Citizen.GetAgeGroup(citizen.m_age));
        }

        void vacation(uint id, byte days) {
            residentSchedules[id].WorkStatus = WorkStatus.OnVacation;
            residentSchedules[id].VacationDaysLeft = days;
        }

        void ProcessVacation(uint id) {
            ref var s = ref residentSchedules[id];
            if (s.VacationDaysLeft > 0) {
                if (--s.VacationDaysLeft == 0) s.WorkStatus = WorkStatus.None;
                return;
            }
            if (s.WorkBuilding == 0 || Config.MaxVacationLength == 0) return;
            var wealth = CitizenMgr.GetCitizenWealth(id);
            if (!Random.ShouldOccurPrecise(spareTimeBehavior.GetPreciseVacationChance(wealth))) return;
            byte days = (byte)(1 + Random.GetRandomValue(Config.MaxVacationLength - 1));
            vacation(id, days);
            if (!Random.ShouldOccur(FamilyVacationChance) || !CitizenMgr.TryGetFamily(id, family)) return;
            foreach (uint member in family) if (member != 0) vacation(member, days);
        }

        bool ProcessCitizenMoving(ref CitizenSchedule schedule, uint citizenId, ref Citizen citizen) {
            ushort instanceId = citizen.m_instance;
            ushort vehicleId = citizen.m_vehicle;

            if (instanceId == 0) {
                if (vehicleId == 0) {
                    if (citizen.m_visitBuilding != 0) {
                        citizen.SetVisitplace(citizenId, 0, 0u);
                    }

                    if ((citizen.m_flags & Citizen.Flags.MovingIn) != 0) {
                        CitizenMgr.ReleaseCitizen(citizenId);
                        schedule = default;
                    } else {
                        citizen.CurrentLocation = Citizen.Location.Home;
                        citizen.Arrested = false;
                        schedule.Schedule(ResidentState.Unknown);
                    }
                }

                return true;
            }

            bool isEvacuating = (citizen.m_flags & Citizen.Flags.Evacuating) != 0;
            if (vehicleId == 0 && !isEvacuating && CitizenMgr.IsAreaEvacuating(instanceId)) {
                schedule.CurrentState = ResidentState.Evacuation;
                return false;
            }

            if (isEvacuating) return true;

            if (schedule.Hint == ScheduleHint.OnTour) {
                schedule.Schedule(ResidentState.Unknown);
                schedule.Hint = ScheduleHint.None;
                return false;
            }

            ushort targetBuilding = CitizenMgr.GetTargetBuilding(instanceId);
            bool headingToWork = targetBuilding == citizen.m_workBuilding;
            if (vehicleId != 0 && schedule.DepartureTime != default) {
                float maxTravelTime = headingToWork
                    ? abandonCarRideToWorkDurationThreshold
                    : abandonCarRideDurationThreshold;

                if ((TimeInfo.Now - schedule.DepartureTime).TotalHours > maxTravelTime) {
                    buildingAI.RegisterReachingTrouble(targetBuilding);
                    if (targetBuilding == citizen.m_homeBuilding) return true;

                    schedule.Schedule(ResidentState.Relaxing);
                    schedule.Hint = ScheduleHint.RelaxNearbyOnly;
                    return false;
                }
            }

            if (headingToWork) return true;

            var targetService = BuildingMgr.GetBuildingService(targetBuilding);
            if (targetService == ItemClass.Service.Beautification && WeatherInfo.IsBadWeather) {
                schedule.Schedule(ResidentState.AtHome);
                return false;
            }

            return true;
        }

        ushort MoveToCommercialBuilding(ResidentAI instance, uint citizenId, ref Citizen citizen, float distance) {
            ushort currentBuilding = citizen.GetBuildingByLocation();
            if (currentBuilding == 0) return 0;

            ushort foundBuilding = BuildingMgr.FindActiveBuilding(currentBuilding, distance, ItemClass.Service.Commercial);
            if (foundBuilding == 0) return 0;

            if (buildingAI.IsNoiseRestricted(foundBuilding, currentBuilding)) return 0;

            if (StartMovingToVisitBuilding(instance, citizenId, ref citizen, foundBuilding)) {
                ushort homeBuilding = citizen.m_homeBuilding;
                uint homeUnit = BuildingMgr.GetCitizenUnit(homeBuilding);
                uint citizenUnit = citizenId == 0 || homeUnit == 0 ? 0u : citizen.GetContainingUnit(citizenId, homeUnit, CitizenUnit.Flags.Home);
                if (citizenUnit != 0) {
                    CitizenMgr.ModifyUnitGoods(citizenUnit, ShoppingGoodsAmount);
                }

                return foundBuilding;
            }

            return 0;
        }

        ushort MoveToLeisureBuilding(ResidentAI instance, uint citizenId, ref Citizen citizen, ushort currentBuilding) {
            ushort leisureBuilding = BuildingMgr.FindActiveBuilding(
                currentBuilding,
                LeisureSearchDistance,
                ItemClass.Service.Commercial,
                ItemClass.SubService.CommercialLeisure);

            if (buildingAI.IsNoiseRestricted(leisureBuilding, currentBuilding)) return 0;

            return StartMovingToVisitBuilding(instance, citizenId, ref citizen, leisureBuilding)
                ? leisureBuilding
                : (ushort)0;
        }

        bool StartMovingToVisitBuilding(ResidentAI instance, uint citizenId, ref Citizen citizen, ushort visitBuilding) {
            if (visitBuilding == 0) return false;

            ushort currentBuilding = citizen.GetBuildingByLocation();

            if (currentBuilding == visitBuilding) {
                citizen.SetVisitplace(citizenId, visitBuilding, 0u);
                citizen.CurrentLocation = Citizen.Location.Visit;
                return true;
            }

            citizen.SetVisitplace(citizenId, visitBuilding, 0u);
            if (citizen.m_visitBuilding == 0) {
                return false;
            }

            if (!residentAI.StartMoving(instance, citizenId, ref citizen, currentBuilding, visitBuilding)) {
                citizen.SetVisitplace(citizenId, 0, 0u);
                return false;
            }

            return true;
        }

        bool ScheduleRelaxing(ref CitizenSchedule schedule, uint citizenId, ref Citizen citizen) {
            var citizenAge = Citizen.GetAgeGroup(citizen.m_age);

            uint relaxChance = spareTimeBehavior.GetRelaxingChance(citizenAge, schedule.WorkShift, schedule.WorkStatus == WorkStatus.OnVacation);
            relaxChance = AdjustRelaxChance(relaxChance, ref citizen);

            if (!Random.ShouldOccur(relaxChance) || WeatherInfo.IsBadWeather) return false;

            var cityEvent = GetEventToAttend(citizenId, ref citizen);
            if (cityEvent != null) {
                ushort currentBuilding = citizen.GetBuildingByLocation();
                var departureTime = cityEvent.StartTime.AddHours(-travelBehavior.GetEstimatedTravelTime(currentBuilding, cityEvent.BuildingId));
                schedule.Schedule(ResidentState.Relaxing, departureTime);
                schedule.EventBuilding = cityEvent.BuildingId;
                schedule.Hint = ScheduleHint.AttendingEvent;
                return true;
            }

            schedule.Schedule(ResidentState.Relaxing);
            schedule.Hint = TimeInfo.IsNightTime && Random.ShouldOccur(NightLeisureChance)
                ? ScheduleHint.RelaxAtLeisureBuilding
                : ScheduleHint.None;

            return true;
        }

        bool DoScheduledRelaxing(ref CitizenSchedule schedule, ResidentAI instance, uint citizenId, ref Citizen citizen) {
            if ((schedule.CurrentState == ResidentState.AtSchoolOrWork || schedule.CurrentState == ResidentState.InShelter)
                && schedule.LastScheduledState == ResidentState.Relaxing) {
                return false;
            }

            ushort buildingId = citizen.GetBuildingByLocation();
            switch (schedule.Hint) {
                case ScheduleHint.RelaxAtLeisureBuilding:
                    schedule.Schedule(ResidentState.Unknown);

                    ushort leisure = MoveToLeisureBuilding(instance, citizenId, ref citizen, buildingId);
                    if (leisure == 0) return false;

                    return true;
                case ScheduleHint.AttendingEvent:
                    ushort eventBuilding = schedule.EventBuilding;
                    schedule.EventBuilding = 0;

                    var cityEvent = EventMgr.GetCityEvent(eventBuilding);
                    if (cityEvent != null && StartMovingToVisitBuilding(instance, citizenId, ref citizen, eventBuilding)) {
                        schedule.Schedule(ResidentState.Unknown, cityEvent.EndTime);
                        return true;
                    }

                    schedule.Schedule(ResidentState.Unknown);
                    return false;
                case ScheduleHint.RelaxNearbyOnly:
                    var currentPosition = CitizenMgr.GetCitizenPosition(citizen.m_instance);
                    ushort parkBuildingId = BuildingMgr.FindActiveBuilding(currentPosition, LocalSearchDistance, ItemClass.Service.Beautification);
                    if (StartMovingToVisitBuilding(instance, citizenId, ref citizen, parkBuildingId)) {
                        schedule.Schedule(ResidentState.Unknown);
                        return true;
                    }

                    schedule.Schedule(ResidentState.Unknown);
                    DoScheduledHome(ref schedule, instance, citizenId, ref citizen);
                    return true;
            }

            uint relaxChance = spareTimeBehavior.GetRelaxingChance(
                Citizen.GetAgeGroup(citizen.m_age),
                schedule.WorkShift,
                schedule.WorkStatus == WorkStatus.OnVacation);

            relaxChance = AdjustRelaxChance(relaxChance, ref citizen);

            var nextState = Random.ShouldOccur(relaxChance)
                    ? ResidentState.Relaxing
                    : ResidentState.Unknown;

            schedule.Schedule(nextState);
            if (schedule.CurrentState != ResidentState.Relaxing || Random.ShouldOccur(FindAnotherShopOrEntertainmentChance)) {

                TransferManager.TransferReason entertainmentReason;
                var citizenAge = Citizen.GetAgeGroup(citizen.m_age);
                if (citizenAge == Citizen.AgeGroup.Child || citizenAge == Citizen.AgeGroup.Teen) {
                    entertainmentReason = TransferManager.TransferReason.ChildCare;
                } else if (citizenAge == Citizen.AgeGroup.Senior && Random.ShouldOccur(Constants.SeniorElderCareVisitChance)) {
                    entertainmentReason = TransferManager.TransferReason.ElderCare;
                } else {
                    entertainmentReason = residentAI.GetEntertainmentReason(instance);
                }

                residentAI.FindVisitPlace(instance, citizenId, buildingId, entertainmentReason);
            }

            return true;
        }

        bool ProcessCitizenRelaxing(ref CitizenSchedule schedule, uint citizenId, ref Citizen citizen) {
            ushort currentBuilding = citizen.m_visitBuilding;
            if ((citizen.m_flags & Citizen.Flags.NeedGoods) != 0
                && BuildingMgr.GetBuildingSubService(currentBuilding) == ItemClass.SubService.CommercialLeisure) {
                BuildingMgr.ModifyMaterialBuffer(currentBuilding, TransferManager.TransferReason.Shopping, -ShoppingGoodsAmount);
            }

            return RescheduleVisit(ref schedule, citizenId, ref citizen, currentBuilding);
        }

        bool ScheduleShopping(ref CitizenSchedule schedule, ref Citizen citizen, bool localOnly) {
            if ((citizen.m_flags & Citizen.Flags.NeedGoods) == 0) {
                if (schedule.Hint == ScheduleHint.NoShoppingAnyMore || WeatherInfo.IsBadWeather || !Random.ShouldOccur(Config.ShoppingForFunQuota)) {
                    schedule.Hint = ScheduleHint.None;
                    return false;
                }

                schedule.Hint = ScheduleHint.NoShoppingAnyMore;
            } else {
                schedule.Hint = ScheduleHint.None;
            }

            if (!Random.ShouldOccur(spareTimeBehavior.GetShoppingChance(Citizen.GetAgeGroup(citizen.m_age)))) return false;

            if (TimeInfo.IsNightTime || localOnly || Random.ShouldOccur(Config.LocalBuildingSearchQuota)) {
                schedule.Hint = ScheduleHint.LocalShoppingOnly;
            }

            schedule.Schedule(ResidentState.Shopping);
            return true;
        }

        bool DoScheduledShopping(ref CitizenSchedule schedule, ResidentAI instance, uint citizenId, ref Citizen citizen) {
            if ((schedule.CurrentState == ResidentState.AtSchoolOrWork || schedule.CurrentState == ResidentState.InShelter)
                && schedule.LastScheduledState == ResidentState.Shopping) {
                return false;
            }

            ushort currentBuilding = citizen.GetBuildingByLocation();
            if (schedule.Hint == ScheduleHint.LocalShoppingOnly) {
                schedule.Schedule(ResidentState.Unknown);

                ushort shop = MoveToCommercialBuilding(instance, citizenId, ref citizen, LocalSearchDistance);
                if (shop == 0) return false;

                if (TimeInfo.IsNightTime) {
                    schedule.Hint = ScheduleHint.NoShoppingAnyMore;
                }

                return true;
            }

            uint moreShoppingChance = spareTimeBehavior.GetShoppingChance(Citizen.GetAgeGroup(citizen.m_age));
            var nextState = schedule.Hint != ScheduleHint.NoShoppingAnyMore && Random.ShouldOccur(moreShoppingChance)
                ? ResidentState.Shopping
                : ResidentState.Unknown;

            schedule.Schedule(nextState);

            if (schedule.CurrentState != ResidentState.Shopping || Random.ShouldOccur(FindAnotherShopOrEntertainmentChance)) {
                residentAI.FindVisitPlace(instance, citizenId, currentBuilding, residentAI.GetShoppingReason(instance));
            }

            return true;
        }

        bool ProcessCitizenShopping(ref CitizenSchedule schedule, uint citizenId, ref Citizen citizen) {
            ushort currentBuilding = citizen.m_visitBuilding;
            if ((citizen.m_flags & Citizen.Flags.NeedGoods) != 0 && currentBuilding != 0) {
                BuildingMgr.ModifyMaterialBuffer(currentBuilding, TransferManager.TransferReason.Shopping, -ShoppingGoodsAmount);
                citizen.m_flags &= ~Citizen.Flags.NeedGoods;
            }

            return RescheduleVisit(ref schedule, citizenId, ref citizen, currentBuilding);
        }

        bool ProcessCitizenVisit(ref CitizenSchedule schedule, ResidentAI instance, uint citizenId, ref Citizen citizen) {
            ushort currentBuilding = citizen.m_visitBuilding;
            var currentBuildingService = BuildingMgr.GetBuildingService(currentBuilding);
            if (currentBuildingService == ItemClass.Service.Education) {
                residentAI.AttemptAutodidact(instance, ref citizen, currentBuildingService);
            }

            return RescheduleVisit(ref schedule, citizenId, ref citizen, currentBuilding);
        }

        bool RescheduleVisit(ref CitizenSchedule schedule, uint citizenId, ref Citizen citizen, ushort currentBuilding) {
            switch (schedule.ScheduledState) {
                case ResidentState.Shopping:
                case ResidentState.Relaxing:
                case ResidentState.Visiting:
                    break;
                default:
                    return false;
            }

            if (schedule.CurrentState != ResidentState.Shopping && WeatherInfo.IsBadWeather) {
                schedule.Schedule(ResidentState.AtHome);
                return true;
            }

            if (buildingAI.IsNoiseRestricted(currentBuilding, currentBuilding)) {
                schedule.Schedule(ResidentState.Unknown);
                return true;
            }

            var age = Citizen.GetAgeGroup(citizen.m_age);
            uint stayChance = schedule.CurrentState == ResidentState.Shopping
                ? spareTimeBehavior.GetShoppingChance(age)
                : spareTimeBehavior.GetRelaxingChance(age, schedule.WorkShift, schedule.WorkStatus == WorkStatus.OnVacation);

            if (!Random.ShouldOccur(stayChance)) {
                schedule.Schedule(ResidentState.AtHome);
                return true;
            }

            return false;
        }

        uint AdjustRelaxChance(uint relaxChance, ref Citizen citizen) {
            ushort visitBuilding = citizen.GetBuildingByLocation();

            if (BuildingMgr.GetBuildingSubService(visitBuilding) == ItemClass.SubService.BeautificationParks) {
                return relaxChance * 2;
            } else if (Citizen.GetAgeGroup(citizen.m_age) == Citizen.AgeGroup.Senior
                && BuildingMgr.IsBuildingServiceLevel(visitBuilding, ItemClass.Service.HealthCare, ItemClass.Level.Level3)) {
                return relaxChance * 4;
            } else {
                return relaxChance;
            }
        }
    }
}
