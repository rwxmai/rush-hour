using System;
using RealTime.CustomAI;
using RealTime.Config;
using RealTime.GameConnection;
using RealTime.Simulation;

public class BuildingManager { public const float BUILDINGGRID_CELL_SIZE = 64; }
public class Citizen { public enum Wealth { Low, Medium, High } public enum AgeGroup { Child, Teen, Young, Adult, Senior } }
public class ItemClass {
    public enum Service { Beautification, Citizen, Commercial, Disaster, Education, Electricity,
        FireDepartment, Fishing, Garbage, HealthCare, Industrial, Monument, Museums, Natural, Office,
        PlayerEducation, PlayerIndustry, PoliceDepartment, PublicTransport, Residential, Road, Tourism,
        VarsitySports, Water }
    public enum SubService { None, CommercialEco, CommercialHigh, CommercialLow, IndustrialFarming,
        IndustrialForestry, IndustrialGeneric, IndustrialOil, IndustrialOre, PlayerIndustryFarming,
        PlayerIndustryForestry, PlayerIndustryOil, PlayerIndustryOre }
}
namespace SkyTools.Tools {
    static class Clock {
        public static bool IsWeekend(this DateTime t) => t.DayOfWeek == DayOfWeek.Saturday || t.DayOfWeek == DayOfWeek.Sunday;
        public static bool IsWeekendTime(this DateTime t, float a, float b) => t.IsWeekend();
        public static DateTime FutureHour(this DateTime t, float h) {
            var next = t.Date.AddHours(h);
            return next < t ? next.AddDays(1) : next;
        }
    }
    static class FastMath {
        public static float Clamp(float x, float a, float b) => Math.Min(b, Math.Max(a,x));
    }
}
namespace RealTime.Config {
    public partial class RealTimeConfig {
        public bool IsWeekendEnabled = true, IsLunchtimeEnabled = true;
        public float GoToSleepHour = 22;
        public float SchoolBegin = 8, SchoolEnd = 15, WorkBegin = 9, WorkEnd = 18, WakeUpHour = 6;
        public float LunchBegin = 12, LunchEnd = 13, MaxOvertime = 2;
        public uint LunchQuota = 100, NightShiftQuota = 6, SecondShiftQuota = 13, OnTimeQuota = 100;
    }
}
namespace RealTime.GameConnection {
    interface IBuildingManagerConnection {
        ItemClass.Service GetBuildingService(ushort id);
        ItemClass.SubService GetBuildingSubService(ushort id);
        float GetDistanceBetweenBuildings(ushort a, ushort b);
    }
}
namespace RealTime.Simulation {
    interface ITimeInfo {
        DateTime Now { get; }
        float CurrentHour { get; }
        float SunsetHour { get; }
    }
}
public class Commute : IBuildingManagerConnection, IRandomizer, ITimeInfo {
    public DateTime Now { get; set; }
    public float CurrentHour => (float)Now.TimeOfDay.TotalHours;
    public float SunsetHour => 20;
    int roll;
    public bool ShouldOccur(uint p) => roll < p;
    public bool ShouldOccurPrecise(uint p) => roll < p;
    public int GetRandomValue(uint max) => roll;
    ItemClass.Service service = ItemClass.Service.Office;
    ItemClass.SubService sub;
    public ItemClass.Service GetBuildingService(ushort id) => id == 2 ? service : ItemClass.Service.HealthCare;
    public ItemClass.SubService GetBuildingSubService(ushort id) => sub;
    public float GetDistanceBetweenBuildings(ushort a, ushort b) => 100;

    static int tests;
    static void check(bool ok, string s) {
        if (!ok) throw new Exception(s);
        tests++;
    }
    public static void run() {
        var monday = new DateTime(2026,1,5);
        var city = new Commute { Now = monday.AddHours(6) };
        var travel = new TravelBehavior(city, 100);
        var work = new WorkBehavior(new RealTimeConfig(), city, city, city, travel);
        work.BeginNewDay();
        var s = new CitizenSchedule { WorkBuilding = 2, CurrentState = ResidentState.AtHome };
        work.UpdateWorkShift(ref s, Citizen.AgeGroup.Adult);
        check(work.ScheduleGoToWork(ref s, 1, .25f) && s.ScheduledStateTime == monday.AddHours(7.75), "weekday commute");
        s.DepartureTime = city.Now;
        s.UpdateTravelTimeToWork(city.Now.AddHours(2));
        work.ScheduleGoToWork(ref s, 1, .25f);
        check(s.ScheduledStateTime == monday.AddHours(6.75), "learned commute");
        s.WorkStatus = WorkStatus.Working;
        check(work.ScheduleLunch(ref s, Citizen.AgeGroup.Adult) && s.ScheduledStateTime.Hour == 12, "lunch");
        work.ScheduleReturnFromLunch(ref s);
        check(s.ScheduledStateTime.Hour == 13, "back from lunch");
        work.ScheduleReturnFromWork(ref s, Citizen.AgeGroup.Adult);
        check(s.ScheduledStateTime.Hour == 18, "evening commute");
        work.UpdateWorkShift(ref s, Citizen.AgeGroup.Child);
        check(s.WorkShiftStartHour == 8 && s.WorkShiftEndHour == 15, "school hours");
        city.Now = monday.AddDays(5);
        check(!work.ScheduleGoToWork(ref s, 1, 0), "weekend");
        foreach (int roll in new [] { 0, 10 }) {
            city.roll = roll;
            s = new CitizenSchedule { WorkBuilding = 3 };
            work.UpdateWorkShift(ref s, Citizen.AgeGroup.Adult);
            check(s.WorksOnWeekends && s.WorkShift == (roll == 0 ? WorkShift.Night : WorkShift.Second), "shift");
        }
        s.VacationDaysLeft = 3;
        s.Schedule(ResidentState.AtHome, city.Now.AddHours(8));
        byte[] buf = new byte[CitizenSchedule.DataRecordSize];
        s.Write(buf, city.Now.Ticks);
        var copy = new CitizenSchedule();
        copy.Read(buf, city.Now.Ticks);
        check(copy.VacationDaysLeft == 3 && copy.ScheduledStateTime == s.ScheduledStateTime && copy.WorkShift == s.WorkShift, "save schedule");
        var free = new SpareTimeBehavior(new RealTimeConfig(), city);
        city.Now = monday.AddHours(13);
        free.RefreshChances();
        uint lunch = free.GetRelaxingChance(Citizen.AgeGroup.Adult);
        check(lunch > 0 && free.GetRelaxingChance(Citizen.AgeGroup.Adult, WorkShift.Night) == 0, "night shift asleep");
        check(free.GetRelaxingChance(Citizen.AgeGroup.Adult, WorkShift.Night, true) == 2 * lunch, "vacation");
        city.Now = monday.AddHours(23.5);
        free.RefreshChances();
        check(free.GetShoppingChance(Citizen.AgeGroup.Child) == 0 && free.GetShoppingChance(Citizen.AgeGroup.Adult) > 0, "night shopping");
        city.Now = monday.AddDays(5).AddHours(13);
        free.RefreshChances();
        check(free.GetRelaxingChance(Citizen.AgeGroup.Adult, WorkShift.Night) > lunch, "weekend outings");
        city.Now = new DateTime(2026,12,25);
        free.RefreshChances();
        check(free.GetPreciseVacationChance(Citizen.Wealth.High) == 3000, "holiday travel");
        Console.WriteLine(tests + " schedule checks passed");
    }
}
