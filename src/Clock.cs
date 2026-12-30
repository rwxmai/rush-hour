namespace RealTime.Simulation {
    using ColossalFramework.IO;
    using ColossalFramework.Plugins;
    using ICities;
    using RealTime.Config;
    using RealTime.CustomAI;
    using RealTime.Events;
    using SkyTools.Patching;
    using SkyTools.Tools;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using System;
    using UnityEngine;

    public sealed class SimulationHandler : ThreadingExtensionBase {
        DateTime lastHandledDate;
        bool wasPaused;
        internal static event EventHandler NewDay;
        internal static CityEvents EventManager { get; set; }
        internal static DayTimeSimulation DayTimeSimulation { get; set; }
        internal static Buildings Buildings { get; set; }
        internal static TimeAdjustment TimeAdjustment { get; set; }
        internal static WeatherInfo WeatherInfo { get; set; }
        internal static CitizenCycle CitizenCycle { get; set; }
        internal static Statistics Statistics { get; set; }

        public override void OnBeforeSimulationTick() {
            if (SimulationManager.instance.SimulationPaused || SimulationManager.instance.ForcedSimulationPaused) {
                wasPaused = true;
                return;
            }

            WeatherInfo?.Update();

            bool updateFrameLength = TimeAdjustment?.Update(wasPaused) ?? false;
            wasPaused = false;

            if (updateFrameLength) CitizenCycle?.UpdateFrameDuration();
            CitizenCycle?.ProcessTick();
            if (updateFrameLength) {
                Buildings?.UpdateFrameDuration();
                Statistics?.RefreshUnits();
                VanillaEvents.ProcessUpdatedTimeSpeed(TimeAdjustment.GetOriginalTime);
            }
            EventManager?.ProcessEvents();
            if (DayTimeSimulation == null || CitizenCycle == null) return;

            var now = SimulationManager.instance.m_currentGameTime;
            if (lastHandledDate != default && now.Hour == lastHandledDate.Hour) return;
            int hour = lastHandledDate == default ? 0 : now.Hour;
            lastHandledDate = now;
            CitizenCycle.TriggerHour(hour);
            if (hour != 0) return;
            DayTimeSimulation.Process(now);
            NewDay?.Invoke(this, EventArgs.Empty);
        }

        public override void OnBeforeSimulationFrame() {
            uint currentFrame = SimulationManager.instance.m_currentFrameIndex;
            Traffic.Lanes.step(currentFrame);
            Buildings?.ProcessFrame(currentFrame);
            CitizenCycle?.ProcessFrame(currentFrame);
        }

        public override void OnUpdate(float realTimeDelta, float simulationTimeDelta) => TimeAdjustment?.UpdateSunPosition();
    }

    sealed class CitizenCycle {
        const uint StepSize = 256;
        const uint StepMask = 0xFFF;
        readonly Residents residentAI;
        readonly SpareTimeBehavior spareTimeBehavior;
        readonly TravelBehavior travelBehavior;
        readonly ITimeInfo timeInfo;
        int cycleStartFrame;
        int cycleHour;

        public CitizenCycle(
            Residents residentAI,
            ITimeInfo timeInfo,
            SpareTimeBehavior spareTimeBehavior,
            TravelBehavior travelBehavior) {
            this.residentAI = residentAI ?? throw new ArgumentNullException(nameof(residentAI));
            this.spareTimeBehavior = spareTimeBehavior ?? throw new ArgumentNullException(nameof(spareTimeBehavior));
            this.travelBehavior = travelBehavior ?? throw new ArgumentNullException(nameof(travelBehavior));
            this.timeInfo = timeInfo ?? throw new ArgumentNullException(nameof(timeInfo));
            cycleStartFrame = int.MinValue;
        }

        public void TriggerHour(int hour) {
            if (hour % 8 == 0) {
                cycleHour = hour;
                cycleStartFrame = int.MinValue;
            }
        }

        public void UpdateFrameDuration() {
            float cyclePeriod = timeInfo.HoursPerFrame * (StepMask + 1);
            residentAI.SetSimulationCyclePeriod(cyclePeriod);
            spareTimeBehavior.SetSimulationCyclePeriod(cyclePeriod);
            travelBehavior.SetSimulationCyclePeriod(cyclePeriod);
        }

        public void ProcessTick() => spareTimeBehavior.RefreshChances();

        public void ProcessFrame(uint frameIndex) {
            if (cycleStartFrame == -1) return;

            uint step = frameIndex & StepMask;
            if (cycleStartFrame == int.MinValue) {
                residentAI.BeginNewHourCycleProcessing(cycleHour);
                cycleStartFrame = (int)step;
            } else if (step == cycleStartFrame) {
                residentAI.EndHourCycleProcessing();
                cycleStartFrame = -1;
                return;
            }

            // handle 256 citizens per frame and stop when the first block comes around again
            var people = CitizenManager.instance.m_citizens.m_buffer;
            uint end = Math.Min((step + 1) * StepSize, (uint)people.Length);
            for (uint i = step * StepSize; i < end; i++)
                if ((people[i].m_flags & Citizen.Flags.Created) != 0) residentAI.BeginNewDayForCitizen(i);
        }
    }

    sealed class DayTimeSimulation {
        readonly RealTimeConfig cfg;
        readonly float rise = SimulationManager.SUNRISE_HOUR, set = SimulationManager.SUNSET_HOUR;

        public DayTimeSimulation(RealTimeConfig cfg) { this.cfg = cfg; }

        // the same date has opposite seasons on either side of the equator
        public void Process(DateTime date) {
            var map = DayNightProperties.instance;
            if (map == null) return;
            float a = rise, b = set;
            if (cfg.IsDynamicDayLengthEnabled) {
                float lat = map.m_Latitude;
                float amp = (.5f + Math.Min(80f, Math.Abs(lat)) / 15f) / 2f;
                float phase = lat < 0 ? 0f : (float)Math.PI;
                float delta = amp * (float)Math.Cos(2 * Math.PI * (date.DayOfYear + 10) / 365.25 + phase);
                a = 5.5f - delta;
                b = 20.5f + delta;
            } else if (a == SimulationManager.SUNRISE_HOUR && b == SimulationManager.SUNSET_HOUR) return;
            SimulationManager.SUNRISE_HOUR = a;
            SimulationManager.SUNSET_HOUR = b;
            SimulationManager.RELATIVE_DAY_LENGTH = (int)(100f * (b - a) / 24f);
            SimulationManager.RELATIVE_NIGHT_LENGTH = 100 - SimulationManager.RELATIVE_DAY_LENGTH;
        }
    }

    sealed class TimeAdjustment {
        const int RealtimeSpeed = 23;
        readonly uint vanillaFramesPerDay;
        readonly TimeSpan vanillaTimePerFrame;
        readonly RealTimeConfig config;

        uint dayTimeSpeed;
        uint nightTimeSpeed;
        bool isNightTime;
        bool isNightEnabled;
        TimeSpan originalTimePerFrame;
        long originalTimeOffsetTicks;

        public TimeAdjustment(RealTimeConfig config) {
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            vanillaFramesPerDay = SimulationManager.DAYTIME_FRAMES;
            vanillaTimePerFrame = SimulationManager.instance.m_timePerFrame;
        }

        public DateTime Enable(bool setDefaultTime) {
            dayTimeSpeed = config.DayTimeSpeed;
            nightTimeSpeed = config.NightTimeSpeed;
            isNightEnabled = SimulationManager.instance.m_enableDayNight;

            var now = SimulationManager.instance.m_ThreadingWrapper.simulationTime;
            if (setDefaultTime) {
                now = now.Date.AddHours(config.WakeUpHour);
                SetGameDateTime(now);
            }

            double currentHour = now.TimeOfDay.TotalHours;
            isNightTime = currentHour < config.WakeUpHour || currentHour >= config.GoToSleepHour;

            return UpdateTimeSimulationValues(CalculateFramesPerDay(), useCustomTimePerFrame: true);
        }

        public bool Update(bool force) {
            var sm = SimulationManager.instance;
            if (sm.m_enableDayNight != isNightEnabled || force) {
                isNightEnabled = SimulationManager.instance.m_enableDayNight;
            } else if (!sm.m_enableDayNight
                || sm.m_isNightTime == isNightTime && dayTimeSpeed == config.DayTimeSpeed && nightTimeSpeed == config.NightTimeSpeed) {
                return false;
            }

            double currentHour = SimulationManager.instance.m_currentGameTime.TimeOfDay.TotalHours;
            isNightTime = currentHour < config.WakeUpHour || currentHour >= config.GoToSleepHour;
            dayTimeSpeed = config.DayTimeSpeed;
            nightTimeSpeed = config.NightTimeSpeed;

            uint currentFramesPerDay = SimulationManager.DAYTIME_FRAMES;
            uint newFramesPerDay = CalculateFramesPerDay();
            UpdateTimeSimulationValues(newFramesPerDay, useCustomTimePerFrame: true);
            return currentFramesPerDay != newFramesPerDay;
        }

        public void Disable() => UpdateTimeSimulationValues(vanillaFramesPerDay, useCustomTimePerFrame: false);

        public DateTime GetOriginalTime(uint frameIndex) => new DateTime(frameIndex * originalTimePerFrame.Ticks + originalTimeOffsetTicks);

        public void UpdateSunPosition() {
            if (!config.IsDynamicDayLengthEnabled) return;

            float time = Mathf.Clamp(SimulationManager.instance.m_currentDayTimeHour, 0f, 24f);
            float sunrise = SimulationManager.SUNRISE_HOUR;
            float sunset = SimulationManager.SUNSET_HOUR;

            float interpolated;
            if (time >= sunrise && time <= sunset) {
                 interpolated = Mathf.Lerp(6f, 18f, (time - sunrise) / (sunset - sunrise));
            } else {
                if (time < sunset) {
                    time += 24f;
                }

                interpolated = Mathf.Lerp(18f, 30f, (time - sunset) / (24f - sunset + sunrise));
                if (interpolated >= 24f) {
                    interpolated -= 24f;
                }
            }

            DayNightProperties.instance.m_TimeOfDay = interpolated;
        }

        static void SetGameDateTime(DateTime dateTime) {
            var sm = SimulationManager.instance;
            sm.m_timeOffsetTicks = dateTime.Ticks - sm.m_currentFrameIndex * sm.m_timePerFrame.Ticks;
            sm.m_currentGameTime = dateTime;

            sm.m_currentDayTimeHour = (float)sm.m_currentGameTime.TimeOfDay.TotalHours;
            sm.m_dayTimeFrame = (uint)(SimulationManager.DAYTIME_FRAMES * sm.m_currentDayTimeHour / 24f);
            sm.m_dayTimeOffsetFrames = sm.m_dayTimeFrame - sm.m_currentFrameIndex & SimulationManager.DAYTIME_FRAMES - 1;
        }

        DateTime UpdateTimeSimulationValues(uint framesPerDay, bool useCustomTimePerFrame) {
            SimulationManager.DAYTIME_FRAMES = framesPerDay;
            SimulationManager.DAYTIME_FRAME_TO_HOUR = 24f / SimulationManager.DAYTIME_FRAMES;
            SimulationManager.DAYTIME_HOUR_TO_FRAME = SimulationManager.DAYTIME_FRAMES / 24f;

            var sm = SimulationManager.instance;

            originalTimePerFrame = sm.m_timePerFrame;
            originalTimeOffsetTicks = sm.m_timeOffsetTicks;

            var originalDate = sm.m_ThreadingWrapper.simulationTime;
            sm.m_timePerFrame = useCustomTimePerFrame
                ? new TimeSpan(24L * 3600L * 10_000_000L / framesPerDay)
                : vanillaTimePerFrame;

            SetGameDateTime(originalDate);

            return sm.m_currentGameTime;
        }

        uint CalculateFramesPerDay() {
            uint offset = isNightTime ? nightTimeSpeed : dayTimeSpeed;
            return 1u << (int)(RealtimeSpeed - offset);
        }
    }

    sealed class AwakeSleepSimulation : ISimulationManager {
        readonly ThreadProfiler threadProfiler;
        readonly RealTimeConfig config;

        AwakeSleepSimulation(RealTimeConfig config) {
            threadProfiler = new ThreadProfiler();
            this.config = config;
        }

        public static bool Install(RealTimeConfig config) {
            if (config == null) throw new ArgumentNullException(nameof(config));

            var managers = GetSimulationManagers();
            if (managers == null) {
                Log.Error("The 'Rush Hour' mod failed to get the simulation managers");
                return false;
            }

            if (managers.m_size == 0) {
                Log.Error("The 'Rush Hour' mod failed to register the awake/sleep simulation - no simulation managers found");
                return false;
            }

            if (managers.m_buffer[0] is AwakeSleepSimulation) return true;

            if (managers.m_buffer[managers.m_buffer.Length - 1] != null) {
                managers.EnsureCapacity(managers.m_buffer.Length + 4);
            }

            ++managers.m_size;

            for (int i = managers.m_size - 1; i > 0; --i) {
                managers.m_buffer[i] = managers.m_buffer[i - 1];
            }

            managers.m_buffer[0] = new AwakeSleepSimulation(config);
            return true;
        }

        public static void Uninstall() {
            var managers = GetSimulationManagers();
            if (managers == null || managers.m_size == 0 || !(managers.m_buffer[0] is AwakeSleepSimulation)) return;

            for (int i = 0; i < managers.m_size - 1; ++i) {
                managers.m_buffer[i] = managers.m_buffer[i + 1];
            }

            managers.m_buffer[managers.m_size - 1] = null;
            --managers.m_size;
        }

        void ISimulationManager.EarlyUpdateData() {
        }

        void ISimulationManager.GetData(FastList<IDataContainer> data) {
        }

        string ISimulationManager.GetName() => "RealTimeAwakeSleepSimulation";

        ThreadProfiler ISimulationManager.GetSimulationProfiler() => threadProfiler;

        void ISimulationManager.LateUpdateData(SimulationManager.UpdateMode mode) {
        }

        void ISimulationManager.SimulationStep(int subStep) {
            if (subStep == 0 || !SimulationManager.instance.m_enableDayNight) return;

            float currentHour = (float)SimulationManager.instance.m_currentGameTime.TimeOfDay.TotalHours;
            SimulationManager.instance.m_isNightTime = currentHour < config.WakeUpHour || currentHour >= config.GoToSleepHour;
        }

        void ISimulationManager.UpdateData(SimulationManager.UpdateMode mode) {
        }

        static FastList<ISimulationManager> GetSimulationManagers() {
            FieldInfo field;
            try {
                field = typeof(SimulationManager).GetField("m_managers", BindingFlags.Static | BindingFlags.NonPublic);
            } catch (Exception ex) {
                Log.Error("The 'Rush Hour' mod failed to get the simulation managers field: " + ex);
                return null;
            }

            if (field == null) {
                Log.Error("The 'Rush Hour' mod failed to get the simulation managers field");
                return null;
            }

            return field.GetValue(SimulationManager.instance) as FastList<ISimulationManager>;
        }
    }

    static class TimeControlCompatibility {
        const string SimulationStepMethodName = "SimulationStep";
        const string TimeOfDayPropertySetter = "set_TimeOfDay";
        const string TimeWarpManagerType = "TimeWarpMod.SunManager";
        const string UltimateEyecandyManagerType = "UltimateEyecandy.DayNightCycleManager";
        const ulong TimeWarpWorkshopId = 814698320ul;
        const ulong UltimateEyecandyWorkshopId = 672248733ul;

        public static IEnumerable<IPatch> GetCompatibilityPatches() {
            var timeWarpType = GetManagerType(TimeWarpWorkshopId, TimeWarpManagerType);
            var ultimateEyecandyType = GetManagerType(UltimateEyecandyWorkshopId, UltimateEyecandyManagerType);

            return GetPatches(timeWarpType).Concat(GetPatches(ultimateEyecandyType));
        }

        static Type GetManagerType(ulong modId, string typeName) {
            var mod = PluginManager.instance.GetPluginsInfo()
                .FirstOrDefault(pi => pi.publishedFileID.AsUInt64 == modId);

            if (mod?.isEnabled != true) return null;

            var assembly = mod.GetAssemblies()?.FirstOrDefault();
            if (assembly == null) {
                Log.Warning($"'Real Time' compatibility check: the mod {modId} has no assemblies.");
                return null;
            }

            try {
                return assembly.GetType(typeName);
            } catch (Exception ex) {
                Log.Warning($"'Real Time' compatibility check: the mod {modId} doesn't contain the '{typeName}' type: {ex}");
                return null;
            }
        }

        static IEnumerable<IPatch> GetPatches(Type managerType) {
            if (managerType != null) {
                yield return new SimulationStepPatch(managerType);
                yield return new SetTimeOfDayPatch(managerType);
            }
        }

        sealed class SimulationStepPatch : PatchBase {
            readonly Type managerType;

            public SimulationStepPatch(Type managerType) {
                this.managerType = managerType;
            }

            protected override MethodInfo GetMethod() {
                try {
                    return managerType?.GetMethod(SimulationStepMethodName, BindingFlags.Instance | BindingFlags.Public);
                } catch (Exception ex) {
                    Log.Warning($"'Real Time' compatibility check: the '{managerType.Name}' type doesn't contain the '{SimulationStepMethodName}' method: {ex}");
                    return null;
                }
            }

            static bool Prefix(ref uint ___dayOffsetFrames) {
                bool result = SimulationManager.instance.SimulationPaused;
                if (!result) {
                    ___dayOffsetFrames = SimulationManager.instance.m_dayTimeOffsetFrames;
                }

                return result;
            }
        }

        sealed class SetTimeOfDayPatch : PatchBase {
            readonly Type managerType;

            public SetTimeOfDayPatch(Type managerType) {
                this.managerType = managerType;
            }

            protected override MethodInfo GetMethod() {
                try {
                    return managerType?.GetMethod(TimeOfDayPropertySetter, BindingFlags.Instance | BindingFlags.Public);
                } catch (Exception ex) {
                    Log.Warning($"'Real Time' compatibility check: the '{managerType.Name}' type doesn't contain the '{TimeOfDayPropertySetter}' method: {ex}");
                    return null;
                }
            }

            static void Prefix(float value) {
                if (Math.Abs(value - SimulationManager.instance.m_currentDayTimeHour) >= 0.03f) {
                    SimulationManager.instance.SimulationPaused = true;
                }
            }
        }
    }
}
