namespace RealTime.GameConnection {
    using RealTime.Config;
    using RealTime.Events;
    using RealTime.Simulation;
    using System.Collections.Generic;
    using System;

    sealed class GameConnections {
        public GameConnections(
            ITimeInfo timeInfo,
            CitizenManagerConnection citizenManager,
            IBuildingManagerConnection buildingManager,
            IRandomizer randomizer,
            TransferManagerConnection transferManager,
            RealTime.CustomAI.WeatherInfo weatherInfo) {
            TimeInfo = timeInfo ?? throw new ArgumentNullException(nameof(timeInfo));
            CitizenManager = citizenManager ?? throw new ArgumentNullException(nameof(citizenManager));
            BuildingManager = buildingManager ?? throw new ArgumentNullException(nameof(buildingManager));
            Random = randomizer ?? throw new ArgumentNullException(nameof(randomizer));
            TransferManager = transferManager ?? throw new ArgumentNullException(nameof(transferManager));
            WeatherInfo = weatherInfo ?? throw new ArgumentNullException(nameof(weatherInfo));
        }
        public ITimeInfo TimeInfo { get; }
        public CitizenManagerConnection CitizenManager { get; }
        public IBuildingManagerConnection BuildingManager { get; }
        public IRandomizer Random { get; }
        public TransferManagerConnection TransferManager { get; }
        public RealTime.CustomAI.WeatherInfo WeatherInfo { get; }
    }

    sealed class GameRandomizer : IRandomizer {
        public int GetRandomValue(uint max) => SimulationManager.instance.m_randomizer.Int32(max + 1u);
        public bool ShouldOccur(uint probability) => SimulationManager.instance.m_randomizer.Int32(100u) < probability;

        public bool ShouldOccurPrecise(uint preciseProbability)
            => SimulationManager.instance.m_randomizer.Int32(10000u) < preciseProbability;
    }

    sealed class TimeInfo : ITimeInfo {
        readonly RealTimeConfig config;
        DateTime currentTime;
        float currentHour;

        public TimeInfo(RealTimeConfig config) {
            this.config = config ?? throw new ArgumentNullException(nameof(config));
        }
        public DateTime Now => SimulationManager.instance.m_currentGameTime;

        public float CurrentHour {
            get {
                if (SimulationManager.instance.m_currentGameTime != currentTime) {
                    currentTime = SimulationManager.instance.m_currentGameTime;
                    currentHour = (float)Now.TimeOfDay.TotalHours;
                }

                return currentHour;
            }
        }
        public float SunriseHour => SimulationManager.SUNRISE_HOUR;
        public float SunsetHour => SimulationManager.SUNSET_HOUR;

        public bool IsNightTime {
            get {
                float current = CurrentHour;
                return current >= config.GoToSleepHour || current < config.WakeUpHour;
            }
        }
        public float DayDuration => SunsetHour - SunriseHour;
        public float NightDuration => 24f - DayDuration;
        public float HoursPerFrame => SimulationManager.DAYTIME_FRAME_TO_HOUR;
    }

    sealed class ToolManagerConnection {
        public ItemClass.Availability GetCurrentMode() => ToolManager.instance.m_properties.m_mode;
    }

    sealed class TransferManagerConnection {
        public void AddOutgoingOfferFromCurrentPosition(uint citizenId, TransferManager.TransferReason reason) {
            if (citizenId == 0) return;

            ushort instanceId = CitizenManager.instance.m_citizens.m_buffer[citizenId].m_instance;
            if (instanceId == 0) return;

            var position = CitizenManager.instance.m_instances.m_buffer[instanceId].GetLastFramePosition();

            TransferManager.TransferOffer offer = default;
            offer.Priority = SimulationManager.instance.m_randomizer.Int32(8u);
            offer.Citizen = citizenId;
            offer.Position = position;
            offer.Amount = 1;
            offer.Active = true;
            TransferManager.instance.AddOutgoingOffer(reason, offer);
        }
    }

    sealed class WeatherManagerConnection {
        public float GetRainIntensity() =>
            WeatherManager.instance.m_properties.m_rainIsSnow
                ? 0f
                : WeatherManager.instance.m_currentRain;

        public float GetSnowIntensity() =>
            WeatherManager.instance.m_properties.m_rainIsSnow
                ? WeatherManager.instance.m_currentRain
                : 0f;
    }

    sealed class EventManagerConnection {
        readonly List<ushort> upcomingEvents = new List<ushort>();
        readonly ReadOnlyList<ushort> readonlyUpcomingEvents;

        public EventManagerConnection() {
            readonlyUpcomingEvents = new ReadOnlyList<ushort>(upcomingEvents);
        }

        public EventData.Flags GetEventFlags(ushort eventId) {
            if (eventId == 0 || eventId >= EventManager.instance.m_events.m_size) return EventData.Flags.None;

            ref EventData eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            return eventData.Info?.m_type == EventManager.EventType.AcademicYear
                ? EventData.Flags.None
                : eventData.m_flags;
        }

        public IReadOnlyList<ushort> GetUpcomingEvents(DateTime earliestTime, DateTime latestTime) {
            upcomingEvents.Clear();
            var events = EventManager.instance.m_events;
            for (ushort i = 1; i < events.m_size; ++i) {
                ref EventData eventData = ref events.m_buffer[i];

                if ((eventData.m_flags & (EventData.Flags.Preparing | EventData.Flags.Ready | EventData.Flags.Active)) == 0) continue;

                if ((eventData.m_flags
                    & (EventData.Flags.Cancelled | EventData.Flags.Completed | EventData.Flags.Deleted | EventData.Flags.Expired)) != 0) {
                    continue;
                }

                if (eventData.Info?.m_type == EventManager.EventType.AcademicYear) continue;

                if (eventData.StartTime >= earliestTime && eventData.StartTime < latestTime) {
                    upcomingEvents.Add(i);
                }
            }

            return readonlyUpcomingEvents;
        }

        public bool TryGetEventStartTime(ushort eventId, out DateTime startTime) {
            if (eventId == 0 || eventId >= EventManager.instance.m_events.m_size) {
                startTime = default;
                return false;
            }

            ref EventData eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            if (eventData.Info?.m_type == EventManager.EventType.AcademicYear) {
                startTime = default;
                return false;
            }

            startTime = eventData.StartTime;
            return true;
        }

        public bool TryGetEventInfo(ushort eventId, out VanillaEventInfo eventInfo) {
            if (eventId == 0 || eventId >= EventManager.instance.m_events.m_size) {
                eventInfo = default;
                return false;
            }

            ref EventData eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            if (eventData.Info?.m_type == EventManager.EventType.AcademicYear) {
                eventInfo = default;
                return false;
            }

            eventInfo = new VanillaEventInfo(
                eventData.m_building,
                eventData.StartTime,
                eventData.Info.m_eventAI.m_eventDuration,
                eventData.m_ticketPrice / 100f);
            return true;
        }

        public EventColor GetEventColor(ushort eventId) {
            if (eventId == 0 || eventId >= EventManager.instance.m_events.m_size) return default;

            ref EventData eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            var color = eventData.m_color;
            return new EventColor(color.r, color.g, color.b);
        }

        public void SetStartTime(ushort eventId, DateTime startTime) {
            if (eventId == 0 || eventId >= EventManager.instance.m_events.m_size) return;

            ref EventData eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            if (eventData.Info?.m_type == EventManager.EventType.AcademicYear) return;

            uint duration = eventData.m_expireFrame - eventData.m_startFrame;
            eventData.m_startFrame = SimulationManager.instance.TimeToFrame(startTime);
            eventData.m_expireFrame = eventData.m_startFrame + duration;
        }
    }

    internal readonly ref struct VanillaEventInfo {
        public VanillaEventInfo(ushort buildingId, DateTime startTime, float duration, float ticketPrice) {
            BuildingId = buildingId;
            StartTime = startTime;
            Duration = duration;
            TicketPrice = ticketPrice;
        }
        public ushort BuildingId { get; }
        public DateTime StartTime { get; }
        public float Duration { get; }
        public float TicketPrice { get; }
    }
}

namespace RealTime.Simulation {
    using System;

    internal interface ITimeInfo {
        DateTime Now { get; }

        float CurrentHour { get; }

        float SunriseHour { get; }

        float SunsetHour { get; }

        bool IsNightTime { get; }

        float DayDuration { get; }

        float NightDuration { get; }

        float HoursPerFrame { get; }
    }
}

namespace RealTime {
    using System.Collections.Generic;
    using System;

    internal interface IReadOnlyList<T> {
        int Count { get; }

        T this[int index] { get; }
    }

    sealed class ReadOnlyList<T> : IReadOnlyList<T> {
        readonly IList<T> dataContainer;

        public ReadOnlyList(IList<T> dataContainer) {
            this.dataContainer = dataContainer ?? throw new ArgumentNullException(nameof(dataContainer));
        }
        public int Count => dataContainer.Count;
        public T this[int index] => dataContainer[index];
    }
}
