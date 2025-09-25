namespace RealTime.CustomAI {
    using Age = Citizen.AgeGroup;
    using RealTime.Config;
    using RealTime.Simulation;
    using SkyTools.Tools;
    using System;
    using static Constants;

    sealed class SpareTimeBehavior {
        readonly RealTimeConfig cfg;
        readonly ITimeInfo clock;
        static readonly int ages = Enum.GetValues(typeof(Age)).Length;
        readonly uint[] relax = new uint[ages];
        readonly uint[] shop = new uint[ages];
        long minute = -1;
        float cycle;
        bool second, night;
        uint vacation;

        public SpareTimeBehavior(RealTimeConfig cfg, ITimeInfo clock) {
            this.cfg = cfg;
            this.clock = clock;
        }
        public bool AreFireworksAllowed => clock.CurrentHour >= clock.SunsetHour && clock.CurrentHour < cfg.GoToSleepHour;
        public void SetSimulationCyclePeriod(float hours) => cycle = hours;

        // all citizens share the same chance tables for the current minute
        public void RefreshChances() {
            var now = clock.Now;
            long m = now.Ticks / TimeSpan.TicksPerMinute;
            if (m == minute) return;
            minute = m;
            float h = clock.CurrentHour, sleep = 24f + (cfg.WakeUpHour - cfg.GoToSleepHour);
            bool weekend = cfg.IsWeekendEnabled && now.IsWeekendTime(12f, cfg.GoToSleepHour);
            second = weekend || h < cfg.WakeUpHour || h >= sleep;
            night = weekend || h < cfg.WakeUpHour || h >= cfg.WorkBegin + sleep;
            outings(h, weekend);
            shopping(h);
            int d = now.DayOfYear;
            vacation = d < 7 ? 800u : d < 150 ? 100u : d < 270 ? 300u : d < 352 ? 100u : 2000u;
        }

        public uint GetShoppingChance(Age age) => shop[(int)age];

        public uint GetRelaxingChance(Age age, WorkShift shift = WorkShift.Unemployed, bool away = false) {
            uint p = relax[(int)age];
            if (away) return 2 * p;
            if (age != Age.Young && age != Age.Adult) return p;
            if (shift == WorkShift.Second && !second || shift == WorkShift.Night && !night) return 0;
            return p;
        }

        public uint GetPreciseVacationChance(Citizen.Wealth w) =>
            w == Citizen.Wealth.Low ? vacation / 2 : w == Citizen.Wealth.High ? vacation * 3 / 2 : vacation;

        void outings(float h, bool weekend) {
            float end = cfg.GoToSleepHour - cycle;
            bool day = h >= cfg.WakeUpHour && h < end;
            float t;
            if (day) t = FastMath.Clamp(h - cfg.WakeUpHour, 0, 4f);
            else {
                float len = 24 - (end - cfg.WakeUpHour), elapsed = h - end;
                if (elapsed < 0) elapsed += 24;
                t = 3f / len * (len - elapsed);
            }
            float p = (t + (weekend ? 11 : 1)) * t;
            relax[(int)Age.Adult] = (uint)Math.Round(p);
            relax[(int)Age.Young] = (uint)Math.Round(p * 1.3f);
            relax[(int)Age.Child] = day ? relax[(int)Age.Adult] : 0;
            relax[(int)Age.Teen] = day ? (uint)Math.Round(p * .9f) : 0;
            relax[(int)Age.Senior] = day ? (uint)Math.Round(p * .8f) : 0;
        }

        // ramp up from the night rate before work and back down after closing
        void shopping(float h) {
            float a = Math.Min(cfg.WakeUpHour, EarliestWakeUp), b = Math.Max(cfg.WorkBegin, cfg.WakeUpHour);
            float end = Math.Max(cfg.GoToSleepHour, cfg.WorkEnd);
            if (a == b) a = FastMath.Clamp(b - 1, 2f, b - 1);
            bool day = h >= b && h < end;
            float p = NightShoppingChance;
            if (day) p = 100;
            else if (h >= end) p += (100 - NightShoppingChance) * (24 - h) / (24 - end);
            else if (h >= a) p += (100 - NightShoppingChance) * (h - a) / (b - a);
            shop[(int)Age.Adult] = shop[(int)Age.Young] = day ? 100u : (uint)Math.Round(p);
            shop[(int)Age.Child] = shop[(int)Age.Teen] = day ? 100u : 0u;
            shop[(int)Age.Senior] = day ? 100u : (uint)Math.Round(p * .1f);
        }
    }
}
