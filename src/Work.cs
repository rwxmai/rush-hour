namespace RealTime.CustomAI {
    using Age = Citizen.AgeGroup;
    using RealTime.Config;
    using RealTime.GameConnection;
    using RealTime.Simulation;
    using S = ItemClass.Service;
    using SkyTools.Tools;
    using System;
    using T = ItemClass.SubService;
    using static Constants;

    sealed class TravelBehavior {
        readonly IBuildingManagerConnection city;
        readonly float distance;
        float speed;

        public TravelBehavior(IBuildingManagerConnection city, float distance) {
            if (distance <= 0) throw new ArgumentOutOfRangeException(nameof(distance));
            this.city = city;
            this.distance = speed = distance;
        }

        public void SetSimulationCyclePeriod(float hours) => speed = hours == 0 ? distance : distance / hours;

        public float GetEstimatedTravelTime(ushort a, ushort b) {
            if (a == 0 || b == 0 || a == b) return 0;
            float d = city.GetDistanceBetweenBuildings(a, b);
            return d == 0 ? MinTravelTime : FastMath.Clamp(d / speed, MinTravelTime, MaxTravelTime);
        }
    }

    sealed class WorkBehavior {
        readonly RealTimeConfig cfg;
        readonly IRandomizer rng;
        readonly IBuildingManagerConnection city;
        readonly ITimeInfo clock;
        readonly TravelBehavior travel;
        DateTime lunch, back;

        public WorkBehavior(RealTimeConfig cfg, IRandomizer rng, IBuildingManagerConnection city,
                            ITimeInfo clock, TravelBehavior travel) {
            this.cfg = cfg;
            this.rng = rng;
            this.city = city;
            this.clock = clock;
            this.travel = travel;
        }

        static bool farm(T t) => t == T.IndustrialFarming || t == T.IndustrialForestry;

        static bool early(S s, T t) =>
            s == S.Commercial && t == T.CommercialLow || s == S.Industrial && farm(t) ||
            s is S.Beautification or S.Education or S.PlayerIndustry or S.PlayerEducation or S.Fishing;

        static bool essential(S s) => s is S.PoliceDepartment or S.FireDepartment or S.PublicTransport
            or S.Disaster or S.Electricity or S.Water or S.HealthCare or S.Garbage or S.Road or S.Tourism;

        static bool weekends(S s, T t) {
            if (s == S.Commercial) return t != T.CommercialHigh && t != T.CommercialEco;
            if (s == S.Industrial) return t != T.IndustrialGeneric;
            return essential(s) || s is S.PlayerIndustry or S.Beautification or S.Monument or S.Museums
                or S.VarsitySports or S.Fishing;
        }

        static int shifts(S s, T t) {
            if (s == S.Industrial && farm(t)) return 1;
            if (s == S.PlayerIndustry && (t == T.PlayerIndustryForestry || t == T.PlayerIndustryFarming)) return 1;
            if (s is S.Beautification or S.Monument or S.Citizen) return 2;
            return essential(s) || s is S.Commercial or S.Industrial or S.Natural or S.PlayerIndustry ? 3 : 1;
        }

        public bool IsBuildingWorking(S s, T t) {
            if (essential(s) || s == S.Residential || t is T.CommercialLow or T.IndustrialOil
                or T.IndustrialOre or T.PlayerIndustryOre or T.PlayerIndustryOil) return true;
            if (cfg.IsWeekendEnabled && clock.Now.IsWeekend() && !weekends(s, t)) return false;
            int n = shifts(s, t);
            if (n == 3) return true;
            float start = early(s, t) ? Math.Min(cfg.WakeUpHour, EarliestWakeUp) : cfg.WorkBegin;
            float h = clock.CurrentHour;
            return h >= start && h < (n == 1 ? cfg.WorkEnd : 24);
        }

        WorkShift pick(int n) {
            if (n == 1) return WorkShift.First;
            if (n == 2) return rng.ShouldOccur(cfg.SecondShiftQuota) ? WorkShift.Second : WorkShift.First;
            int r = rng.GetRandomValue(100);
            if (r < cfg.NightShiftQuota) return WorkShift.Night;
            return r < cfg.NightShiftQuota + cfg.SecondShiftQuota ? WorkShift.Second : WorkShift.First;
        }

        // roll once when a citizen gets a job so their shift stays the same across days
        public void UpdateWorkShift(ref CitizenSchedule c, Age age) {
            if (c.WorkBuilding == 0 || age == Age.Senior) {
                c.UpdateWorkShift(WorkShift.Unemployed, 0, 0, false);
                return;
            }
            S s = city.GetBuildingService(c.WorkBuilding);
            T t = city.GetBuildingSubService(c.WorkBuilding);
            bool school = age == Age.Child || age == Age.Teen;
            if (!school && age != Age.Young && age != Age.Adult) return;
            var shift = school ? WorkShift.First : c.WorkShift;
            if (shift == WorkShift.Unemployed) shift = pick(shifts(s, t));
            float a = school ? cfg.SchoolBegin : cfg.WorkBegin, b = school ? cfg.SchoolEnd : cfg.WorkEnd;
            if (shift == WorkShift.Second) { a = b; b = 0; }
            else if (shift == WorkShift.Night) { b = a; a = 0; }
            else if (early(s, t)) {
                a = Math.Min(EarliestWakeUp, cfg.WakeUpHour);
                if (s == S.Education) a = Math.Min(a, cfg.SchoolBegin);
            }
            c.UpdateWorkShift(shift, a, b, weekends(s, t));
        }

        // leave one simulation cycle early since the game only checks each citizen once per cycle
        public bool ScheduleGoToWork(ref CitizenSchedule c, ushort from, float cycle) {
            var now = clock.Now;
            if (c.CurrentState == ResidentState.AtSchoolOrWork) return false;
            if (cfg.IsWeekendEnabled && now.IsWeekend() && !c.WorksOnWeekends) return false;
            float trip = c.CurrentState == ResidentState.AtHome ? c.TravelTimeToWork : 0;
            if (trip <= 0) trip = travel.GetEstimatedTravelTime(from, c.WorkBuilding);
            var end = now.FutureHour(c.WorkShiftEndHour);
            var leave = now.FutureHour(c.WorkShiftStartHour - trip - cycle);
            if (leave > end && now.AddHours(trip + cycle) < end) leave = now;
            c.Schedule(ResidentState.AtSchoolOrWork, leave);
            return true;
        }

        public void BeginNewDay() {
            var day = clock.Now.Date;
            lunch = day.AddHours(cfg.LunchBegin);
            back = day.AddHours(cfg.LunchEnd);
        }

        public bool ScheduleLunch(ref CitizenSchedule c, Age age) {
            if (!cfg.IsLunchtimeEnabled || clock.Now >= lunch || c.WorkStatus != WorkStatus.Working ||
                c.WorkShift != WorkShift.First || age is Age.Child or Age.Teen or Age.Senior ||
                !rng.ShouldOccur(cfg.LunchQuota)) return false;
            c.Schedule(ResidentState.Shopping, lunch);
            return true;
        }

        public void ScheduleReturnFromLunch(ref CitizenSchedule c) {
            if (c.WorkStatus == WorkStatus.Working) c.Schedule(ResidentState.AtSchoolOrWork, back);
        }

        public void ScheduleReturnFromWork(ref CitizenSchedule c, Age age) {
            if (c.WorkStatus != WorkStatus.Working) return;
            float end = c.WorkShiftEndHour;
            if ((age == Age.Young || age == Age.Adult) && !rng.ShouldOccur(cfg.OnTimeQuota))
                end += cfg.MaxOvertime * rng.GetRandomValue(100) / 100f;
            c.Schedule(ResidentState.Unknown, clock.Now.FutureHour(end));
        }
    }
}
