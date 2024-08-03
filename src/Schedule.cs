namespace RealTime.CustomAI {
    using System;
    using static Constants;

    static class Constants {
        public const int ShoppingGoodsAmount = 100;
        public const float LocalSearchDistance = BuildingManager.BUILDINGGRID_CELL_SIZE * 5;
        public const float LeisureSearchDistance = BuildingManager.BUILDINGGRID_CELL_SIZE * 10;
        public const float HotelSearchDistance = BuildingManager.BUILDINGGRID_CELL_SIZE * 20;
        public const uint StayHomeAllDayChance = 2u;
        public const uint FamilyVacationChance = 30u;
        public const uint FindAnotherShopOrEntertainmentChance = 50u;
        public const uint NightShoppingChance = 20u;
        public const uint NightLeisureChance = 70u;
        public const uint SeniorElderCareVisitChance = 50u;
        public const uint FindHotelChance = 60;
        public const uint TouristShoppingChance = 50;
        public const uint TouristEventChance = 70;
        public const int TouristDoNothingProbability = 5000;
        public const float PrepareToWorkHours = 1f;
        public const float MaxTravelTime = 4f;
        public const float MinTravelTime = 0.5f;
        public const float EarliestWakeUp = 5.5f;
        public const uint FewVirtualCitizensChance = 20;
        public const uint ManyVirtualCitizensChance = 50;
        public const float BadWeatherPrecipitationThreshold = 0.05f;
        public const uint MinimumStayInsideChanceOnPrecipitation = 85u;
        public const int ProblemTimersInterval = 10;
        public const uint YoungFemalePregnancyChance = 50u;
        public const float AverageTravelDistancePerCycle = 450f;
        public const int MaximumBuildingsInConstruction = 50;
    }

    // these numbers are stored in old saves, so keep the order
    enum WorkShift : byte { Unemployed, First, Second, Night }

    enum WorkStatus : byte { None, Working, OnVacation }

    enum ScheduleHint : byte { None, LocalShoppingOnly, NoShoppingAnyMore, RelaxAtLeisureBuilding, OnTour, AttendingEvent, RelaxNearbyOnly }

    enum ResidentState : byte { Unknown, Ignored, AtHome, AtSchoolOrWork, Shopping, Relaxing, Visiting, Evacuation, InShelter, InTransition }

    internal struct CitizenSchedule {
        public const int DataRecordSize = 6;
        public ResidentState CurrentState;
        public ScheduleHint Hint;
        public ushort EventBuilding;
        public WorkStatus WorkStatus;
        public byte VacationDaysLeft;
        public ushort WorkBuilding;
        public DateTime DepartureTime;
        const float TravelTimeMultiplier = ushort.MaxValue / MaxTravelTime;
        public ResidentState ScheduledState { get; private set; }
        public ResidentState LastScheduledState { get; private set; }
        public DateTime ScheduledStateTime { get; private set; }
        public float TravelTimeToWork { get; private set; }
        public WorkShift WorkShift { get; private set; }
        public float WorkShiftStartHour { get; private set; }
        public float WorkShiftEndHour { get; private set; }
        public bool WorksOnWeekends { get; private set; }

        // mix the last trip with the previous estimate so one bad jam only moves it halfway
        public void UpdateTravelTimeToWork(DateTime arrival) {
            if (DepartureTime == default || arrival < DepartureTime) return;
            float t = Math.Min(MaxTravelTime, (float)(arrival - DepartureTime).TotalHours);
            TravelTimeToWork = TravelTimeToWork == 0 ? t : (TravelTimeToWork + t) / 2;
        }

        public void UpdateWorkShift(WorkShift workShift, float startHour, float endHour, bool worksOnWeekends) {
            WorkShift = workShift;
            WorkShiftStartHour = startHour;
            WorkShiftEndHour = endHour;
            WorksOnWeekends = worksOnWeekends;
        }

        public void Schedule(ResidentState nextState, DateTime nextStateTime) {
            LastScheduledState = ScheduledState;
            ScheduledState = nextState;
            ScheduledStateTime = nextStateTime;
        }

        public void Schedule(ResidentState nextState) => Schedule(nextState, default);

        // two pairs of 4 bit values, then minutes and travel time in two bytes each
        public void Write(byte[] target, long referenceTime) {
            target[0] = (byte)(((int)WorkShift & 0xF) + ((int)WorkStatus << 4));
            target[1] = (byte)(((int)ScheduledState & 0xF) + (VacationDaysLeft << 4));

            ushort minutes = ScheduledStateTime == default
                ? (ushort)0
                : (ushort)((ScheduledStateTime.Ticks - referenceTime) / TimeSpan.TicksPerMinute);

            target[2] = (byte)(minutes & 0xFF);
            target[3] = (byte)(minutes >> 8);

            ushort travelTime = (ushort)(TravelTimeToWork * TravelTimeMultiplier);
            target[4] = (byte)(travelTime & 0xFF);
            target[5] = (byte)(travelTime >> 8);
        }

        public void Read(byte[] source, long referenceTime) {
            WorkShift = (WorkShift)(source[0] & 0xF);
            WorkStatus = (WorkStatus)(source[0] >> 4);
            ScheduledState = (ResidentState)(source[1] & 0xF);
            VacationDaysLeft = (byte)(source[1] >> 4);

            int minutes = source[2] + (source[3] << 8);
            ScheduledStateTime = minutes == 0
                ? default
                : new DateTime(minutes * TimeSpan.TicksPerMinute + referenceTime);

            int travelTime = source[4] + (source[5] << 8);
            TravelTimeToWork = travelTime / TravelTimeMultiplier;
        }
    }
}

namespace RealTime.Simulation {
    internal interface IRandomizer {
        bool ShouldOccur(uint probability);

        bool ShouldOccurPrecise(uint preciseProbability);

        int GetRandomValue(uint max);
    }
}
