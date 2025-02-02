namespace RealTime.Events {
    using RealTime.Config;
    using RealTime.Events.Storage;
    using RealTime.GameConnection;
    using RealTime.Simulation;
    using SkyTools.Storage;
    using SkyTools.Tools;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Xml.Serialization;
    using System;

    sealed class CityEvents : IStorageData {
        const int MaximumEventsCount = 5;
        const int EventStartTimeAdjustmentMaximumRetryCount = 10;
        const string StorageDataId = "RushHourEvents";
        const uint EventIntervalVariance = 48u;
        static readonly TimeSpan MinimumIntervalBetweenEvents = TimeSpan.FromHours(3);
        static readonly TimeSpan EventStartTimeGranularity = TimeSpan.FromMinutes(30);
        static readonly TimeSpan EventProcessInterval = TimeSpan.FromMinutes(15);
        static readonly ItemClass.Service[] EventBuildingServices = { ItemClass.Service.Monument, ItemClass.Service.Beautification, ItemClass.Service.Museums };
        readonly LinkedList<ICityEvent> upcomingEvents;
        readonly RealTimeConfig config;
        readonly CityEventsLoader eventProvider;
        readonly EventManagerConnection eventManager;
        readonly IBuildingManagerConnection buildingManager;
        readonly IRandomizer randomizer;
        readonly ITimeInfo timeInfo;
        readonly List<ICityEvent> eventsCache;
        readonly IReadOnlyList<ICityEvent> readonlyEventsCache;
        readonly float attendingTimeMargin;
        readonly List<ICityEvent> eventsToAttend;

        readonly List<ICityEvent> finishedEvents = new List<ICityEvent>();
        readonly List<ICityEvent> activeEvents = new List<ICityEvent>();
        DateTime lastProcessed;
        DateTime earliestEvent;

        public CityEvents(
            RealTimeConfig config,
            CityEventsLoader eventProvider,
            EventManagerConnection eventManager,
            IBuildingManagerConnection buildingManager,
            IRandomizer randomizer,
            ITimeInfo timeInfo,
            float attendingTimeMargin) {
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            this.eventProvider = eventProvider ?? throw new ArgumentNullException(nameof(eventProvider));
            this.eventManager = eventManager ?? throw new ArgumentNullException(nameof(eventManager));
            this.buildingManager = buildingManager ?? throw new ArgumentNullException(nameof(buildingManager));
            this.randomizer = randomizer ?? throw new ArgumentNullException(nameof(randomizer));
            this.timeInfo = timeInfo ?? throw new ArgumentNullException(nameof(timeInfo));
            this.attendingTimeMargin = attendingTimeMargin;

            upcomingEvents = new LinkedList<ICityEvent>();
            eventsCache = new List<ICityEvent>();
            readonlyEventsCache = new ReadOnlyList<ICityEvent>(eventsCache);
            eventsToAttend = new List<ICityEvent>();
            EventsToAttend = new ReadOnlyList<ICityEvent>(eventsToAttend);
        }
        public event EventHandler EventsChanged;

        public IReadOnlyList<ICityEvent> AllEvents {
            get {
                eventsCache.Clear();
                eventsCache.AddRange(finishedEvents);
                eventsCache.AddRange(activeEvents);
                upcomingEvents.CopyTo(eventsCache);
                return readonlyEventsCache;
            }
        }
        public IReadOnlyList<ICityEvent> EventsToAttend { get; }

        string IStorageData.StorageDataId => StorageDataId;

        public CityEventState GetEventState(ushort buildingId, DateTime latestStart) {
            if (buildingId == 0) return CityEventState.None;

            ushort eventId = buildingManager.GetEvent(buildingId);
            if (eventId != 0) {
                var vanillaEventState = eventManager.GetEventFlags(eventId);
                if ((vanillaEventState & (EventData.Flags.Preparing | EventData.Flags.Ready)) != 0) {
                    if (eventManager.TryGetEventStartTime(eventId, out var startTime) && startTime <= latestStart) return CityEventState.Upcoming;

                    return CityEventState.None;
                }

                if ((vanillaEventState & EventData.Flags.Active) != 0) return CityEventState.Ongoing;

                if (vanillaEventState != EventData.Flags.None) return CityEventState.Finished;
            }

            if (FindEventByBuildingId(activeEvents, buildingId) != null) return CityEventState.Ongoing;

            if (FindEventByBuildingId(finishedEvents, buildingId) != null) return CityEventState.Finished;

            if (upcomingEvents.FirstOrDefaultNode(e => e.BuildingId == buildingId && e.StartTime <= latestStart) != null) return CityEventState.Upcoming;

            return CityEventState.None;
        }

        public ICityEvent GetCityEvent(ushort buildingId) {
            if (buildingId == 0) return null;

            var activeEvent = FindEventByBuildingId(activeEvents, buildingId);
            if (activeEvent != null) return activeEvent;

            if (upcomingEvents.Count == 0) return null;

            var upcomingEvent = upcomingEvents.First;
            while (upcomingEvent != null) {
                if (upcomingEvent.Value.BuildingId == buildingId) return upcomingEvent.Value;

                upcomingEvent = upcomingEvent.Next;
            }

            return null;
        }

        // drop canceled events right away and look for new ones every 15 minutes
        public void ProcessEvents() {
            if (RemoveOldAndCanceledEvents()) {
                OnEventsChanged();
            }

            UpdateEventsToAttend();

            if ((timeInfo.Now - lastProcessed) < EventProcessInterval) return;

            lastProcessed = timeInfo.Now;

            Update();
            if (upcomingEvents.Count >= MaximumEventsCount || !config.AreEventsEnabled) return;

            ushort building = buildingManager.GetRandomBuilding(EventBuildingServices);
            if (!buildingManager.BuildingHasFlags(building, Building.Flags.Active)) return;

            CreateRandomEvent(building);
        }

        void IStorageData.ReadData(Stream source) {
            finishedEvents.Clear();
            activeEvents.Clear();
            upcomingEvents.Clear();

            var serializer = new XmlSerializer(typeof(RealTimeEventStorageContainer));
            var data = (RealTimeEventStorageContainer)serializer.Deserialize(source);

            earliestEvent = new DateTime(data.EarliestEvent);

            foreach (var storedEvent in data.Events) {
                if (string.IsNullOrEmpty(storedEvent.EventName) || string.IsNullOrEmpty(storedEvent.BuildingClassName)) continue;

                var template = eventProvider.GetEventTemplate(storedEvent.EventName, storedEvent.BuildingClassName);
                var realTimeEvent = new RealTimeCityEvent(template, storedEvent.AttendeesCount);
                realTimeEvent.Configure(storedEvent.BuildingId, storedEvent.BuildingName, new DateTime(storedEvent.StartTime));

                if (realTimeEvent.EndTime < timeInfo.Now) {
                    finishedEvents.Add(realTimeEvent);
                } else {
                    upcomingEvents.AddLast(realTimeEvent);
                }
            }

            OnEventsChanged();
        }

        void IStorageData.StoreData(Stream target) {
            var serializer = new XmlSerializer(typeof(RealTimeEventStorageContainer));
            var data = new RealTimeEventStorageContainer {
                EarliestEvent = earliestEvent.Ticks,
            };

            AddEventsToStorage(finishedEvents);
            AddEventsToStorage(activeEvents);
            AddEventsToStorage(upcomingEvents);

            serializer.Serialize(target, data);

            void AddEventsToStorage(IEnumerable<ICityEvent> cityEvents) {
                foreach (var cityEvent in cityEvents.OfType<RealTimeCityEvent>()) {
                    data.Events.Add(cityEvent.GetStorageData());
                }
            }
        }

        static ICityEvent FindEventByBuildingId(List<ICityEvent> cityEvents, ushort buildingId) {
            for (int i = 0; i < cityEvents.Count; ++i) {
                var cityEvent = cityEvents[i];
                if (cityEvent.BuildingId == buildingId) return cityEvent;
            }

            return null;
        }

        static ICityEvent GetVanillaEvent(IReadOnlyList<ICityEvent> events, ushort eventId, ushort buildingId) {
            for (int i = 0; i < events.Count; ++i) {
                if (events[i] is VanillaEvent vanillaEvent
                    && vanillaEvent.EventId == eventId
                    && vanillaEvent.BuildingId == buildingId) {
                    return vanillaEvent;
                }
            }

            return null;
        }

        void Update() {
            for (int i = activeEvents.Count - 1; i >= 0; --i) {
                var cityEvent = activeEvents[i];
                if (cityEvent.EndTime <= timeInfo.Now) {
                    finishedEvents.Add(cityEvent);
                    activeEvents.RemoveAt(i);
                }
            }

            bool eventsChanged = SynchronizeWithVanillaEvents();

            if (upcomingEvents.Count != 0) {
                var upcomingEvent = upcomingEvents.First;
                while (upcomingEvent != null && upcomingEvent.Value.StartTime <= timeInfo.Now) {
                    activeEvents.Add(upcomingEvent.Value);
                    upcomingEvents.RemoveFirst();
                    eventsChanged = true;
                    upcomingEvent = upcomingEvent.Next;
                }
            }

            if (eventsChanged) {
                OnEventsChanged();
            }
        }

        void UpdateEventsToAttend() {
            var latestAttendTime = timeInfo.Now.AddHours(attendingTimeMargin);

            eventsToAttend.Clear();
            for (int i = 0; i < activeEvents.Count; ++i) {
                var activeEvent = activeEvents[i];
                if (activeEvent.EndTime > latestAttendTime) {
                    eventsToAttend.Add(activeEvent);
                }
            }

            if (upcomingEvents.Count == 0) return;

            var upcomingEventNode = upcomingEvents.First;
            while (upcomingEventNode != null) {
                var upcomingEvent = upcomingEventNode.Value;
                if (upcomingEvent.StartTime <= latestAttendTime) {
                    eventsToAttend.Add(upcomingEvent);
                }

                upcomingEventNode = upcomingEventNode.Next;
            }
        }

        bool SynchronizeWithVanillaEvents() {
            bool eventsChanged = false;

            var today = timeInfo.Now.Date;
            var upcomingEventIds = eventManager.GetUpcomingEvents(today, today.AddDays(1));

            for (int i = 0; i < upcomingEventIds.Count; ++i) {
                // every event needs a visit even if an earlier one already changed
                eventsChanged |= SynchronizeWithVanillaEvent(upcomingEventIds[i]);
            }

            return eventsChanged;
        }

        bool SynchronizeWithVanillaEvent(ushort eventId) {
            if (!eventManager.TryGetEventInfo(eventId, out var eventInfo)) return false;

            var startTime = eventInfo.StartTime;

            if (startTime.AddHours(eventInfo.Duration) < timeInfo.Now) return false;

            var existingVanillaEvent = GetVanillaEvent(AllEvents, eventId, eventInfo.BuildingId);

            if (existingVanillaEvent != null) {
                if (Math.Abs((startTime - existingVanillaEvent.StartTime).TotalMinutes) <= 5d) {
                    return false;
                } else if (activeEvents.Contains(existingVanillaEvent)) {
                    activeEvents.Remove(existingVanillaEvent);
                } else {
                    upcomingEvents.Remove(existingVanillaEvent);
                }
            }

            var newStartTime = EnsureUniqueStartTime(startTime);
            if (newStartTime != startTime) {
                startTime = newStartTime;
                eventManager.SetStartTime(eventId, startTime);
            }

            var newEvent = new VanillaEvent(eventId, eventInfo.Duration, eventInfo.TicketPrice, eventManager);
            newEvent.Configure(eventInfo.BuildingId, buildingManager.GetBuildingName(eventInfo.BuildingId), startTime);

            var existingEvent = upcomingEvents.FirstOrDefaultNode(e => e.StartTime >= startTime);
            if (existingEvent == null) {
                upcomingEvents.AddLast(newEvent);
            } else {
                upcomingEvents.AddBefore(existingEvent, newEvent);
            }

            return true;
        }

        DateTime EnsureUniqueStartTime(DateTime startTime) {
            if (startTime <= timeInfo.Now) return startTime;

            int retryCount = 0;

            do {
                startTime = AdjustEventStartTime(startTime, randomize: false);
                var existingEvent = upcomingEvents.FirstOrDefaultNode(e => e.StartTime == startTime);
                if (existingEvent == null) {
                    return startTime;
                } else {
                    startTime = existingEvent.Value.EndTime;
                    ++retryCount;
                }
            }
            while (retryCount < EventStartTimeAdjustmentMaximumRetryCount);

            return startTime;
        }

        bool RemoveOldAndCanceledEvents() {
            bool eventsChanged = false;
            for (int i = finishedEvents.Count - 1; i >= 0; --i) {
                var finishedEvent = finishedEvents[i];
                bool isOldEvent = finishedEvent.EndTime.Day != timeInfo.Now.Day;
                if (isOldEvent || MustCancelEvent(finishedEvent)) {
                    finishedEvents.RemoveAt(i);
                    if (!isOldEvent) {
                        eventsChanged = true;
                    }
                }
            }

            for (int i = activeEvents.Count - 1; i >= 0; --i) {
                if (MustCancelEvent(activeEvents[i])) {
                    activeEvents.RemoveAt(i);
                    eventsChanged = true;
                }
            }

            if (upcomingEvents.Count == 0) return eventsChanged;

            var cityEvent = upcomingEvents.First;
            while (cityEvent != null) {
                if (MustCancelEvent(cityEvent.Value)) {
                    eventsChanged = true;
                    var nextEvent = cityEvent.Next;
                    upcomingEvents.Remove(cityEvent);
                    cityEvent = nextEvent;
                } else {
                    cityEvent = cityEvent.Next;
                }
            }

            return eventsChanged;
        }

        bool MustCancelEvent(ICityEvent cityEvent) {
            if (!config.AreEventsEnabled && cityEvent is RealTimeCityEvent) return true;

            const Building.Flags flags = Building.Flags.Abandoned | Building.Flags.BurnedDown | Building.Flags.Collapsed
                | Building.Flags.Deleted | Building.Flags.Demolishing | Building.Flags.Evacuating | Building.Flags.Flooded;

            if (buildingManager.BuildingHasFlags(cityEvent.BuildingId, flags, includeZero: true)) return true;

            if (cityEvent is VanillaEvent vanillaEvent) {
                var eventFlags = eventManager.GetEventFlags(vanillaEvent.EventId);
                return eventFlags == 0 || (eventFlags & (EventData.Flags.Cancelled | EventData.Flags.Deleted)) != 0;
            }

            return false;
        }

        void CreateRandomEvent(ushort buildingId) {
            string buildingClass = buildingManager.GetBuildingClassName(buildingId);
            if (string.IsNullOrEmpty(buildingClass)) return;

            var newEvent = eventProvider.GetRandomEvent(buildingClass);
            if (newEvent == null) return;

            var startTime = upcomingEvents.Count == 0
                ? timeInfo.Now
                : upcomingEvents.Last.Value.EndTime.Add(MinimumIntervalBetweenEvents);

            startTime = AdjustEventStartTime(startTime, randomize: true);
            if (startTime < earliestEvent) return;

            earliestEvent = startTime.AddHours(randomizer.GetRandomValue(EventIntervalVariance));

            newEvent.Configure(buildingId, buildingManager.GetBuildingName(buildingId), startTime);
            upcomingEvents.AddLast(newEvent);
            OnEventsChanged();
        }

        DateTime AdjustEventStartTime(DateTime eventStartTime, bool randomize) {
            var result = eventStartTime;

            float earliestHour;
            float latestHour;
            if (config.IsWeekendEnabled && result.IsWeekend()) {
                earliestHour = config.EarliestHourEventStartWeekend;
                latestHour = config.LatestHourEventStartWeekend;
            } else {
                earliestHour = config.EarliestHourEventStartWeekday;
                latestHour = config.LatestHourEventStartWeekday;
            }

            float randomOffset = randomize
                ? randomizer.GetRandomValue((uint)((latestHour - earliestHour) * 60f)) / 60f
                : 0;

            result = result.AddHours(randomOffset).RoundCeil(EventStartTimeGranularity);

            if (result.Hour >= latestHour) {
                return result.Date.AddHours(24 + earliestHour + randomOffset).RoundCeil(EventStartTimeGranularity);
            }

            if (result.Hour < earliestHour) {
                return result.AddHours(earliestHour - result.Hour + randomOffset).RoundCeil(EventStartTimeGranularity);
            }

            return result;
        }

        void OnEventsChanged() => EventsChanged?.Invoke(this, EventArgs.Empty);
    }

    internal interface ICityEvent {
        DateTime StartTime { get; }

        DateTime EndTime { get; }

        ushort BuildingId { get; }

        string BuildingName { get; }

        EventColor Color { get; }

        void Configure(ushort buildingId, string buildingName, DateTime startTime);

        bool TryAcceptAttendee(
            Citizen.AgeGroup age,
            Citizen.Gender gender,
            Citizen.Education education,
            Citizen.Wealth wealth,
            Citizen.Wellbeing wellbeing,
            Citizen.Happiness happiness,
            IRandomizer randomizer);
    }

    internal enum CityEventState {
        None,
        Upcoming,
        Ongoing,
        Finished,
    }

    internal abstract class CityEventBase : ICityEvent {
        public DateTime StartTime { get; private set; }

        public DateTime EndTime => StartTime.AddHours(GetDuration());
        public ushort BuildingId { get; private set; }
        public string BuildingName { get; private set; }
        public abstract EventColor Color { get; }

        public virtual bool TryAcceptAttendee(
            Citizen.AgeGroup age,
            Citizen.Gender gender,
            Citizen.Education education,
            Citizen.Wealth wealth,
            Citizen.Wellbeing wellbeing,
            Citizen.Happiness happiness,
            IRandomizer randomizer) => true;

        public void Configure(ushort buildingId, string buildingName, DateTime startTime) {
            BuildingId = buildingId;
            BuildingName = buildingName ?? string.Empty;
            StartTime = startTime;
        }

        protected static float GetCitizenBudgetForEvent(Citizen.Wealth wealth, IRandomizer randomizer) {
            switch (wealth) {
                case Citizen.Wealth.Low:
                    return 30f + randomizer.GetRandomValue(60);
                case Citizen.Wealth.Medium:
                    return 80f + randomizer.GetRandomValue(80);
                case Citizen.Wealth.High:
                    return 120f + randomizer.GetRandomValue(320);
                default:
                    return 0;
            }
        }

        protected abstract float GetDuration();
    }

    sealed class RealTimeCityEvent : CityEventBase {
        readonly CityEventTemplate eventTemplate;

        int attendeesCount;

        public RealTimeCityEvent(CityEventTemplate eventTemplate) {
            this.eventTemplate = eventTemplate ?? throw new ArgumentNullException(nameof(eventTemplate));
        }

        public RealTimeCityEvent(CityEventTemplate eventTemplate, int attendeesCount)
            : this(eventTemplate) {
            this.attendeesCount = attendeesCount;
        }

        public override EventColor Color { get; } = new EventColor(180, 0, 90);

        public override bool TryAcceptAttendee(
            Citizen.AgeGroup age,
            Citizen.Gender gender,
            Citizen.Education education,
            Citizen.Wealth wealth,
            Citizen.Wellbeing wellbeing,
            Citizen.Happiness happiness,
            IRandomizer randomizer) {
            if (attendeesCount > eventTemplate.Capacity) return false;

            if (eventTemplate.Costs != null && eventTemplate.Costs.Entry > GetCitizenBudgetForEvent(wealth, randomizer)) return false;

            var attendees = eventTemplate.Attendees;
            // stop at the first failed roll so later citizens get the same random sequence
            if (!accept(age, attendees, randomizer.GetRandomValue(100u))) return false;
            if (!accept(gender, attendees, randomizer.GetRandomValue(100u))) return false;
            if (!accept(education, attendees, randomizer.GetRandomValue(100u))) return false;
            if (!accept(wealth, attendees, randomizer.GetRandomValue(100u))) return false;
            if (!accept(wellbeing, attendees, randomizer.GetRandomValue(100u))) return false;
            if (!accept(happiness, attendees, randomizer.GetRandomValue(100u))) return false;

            attendeesCount++;
            return true;
        }

        public RealTimeEventStorage GetStorageData() => new RealTimeEventStorage {
            EventName = eventTemplate.EventName,
            BuildingClassName = eventTemplate.BuildingClassName,
            StartTime = StartTime.Ticks,
            BuildingId = BuildingId,
            BuildingName = BuildingName,
            AttendeesCount = attendeesCount,
        };

        protected override float GetDuration() => (float)eventTemplate.Duration;

        static bool accept(Citizen.AgeGroup x, CityEventAttendees a, float r) => x switch {
            Citizen.AgeGroup.Child => r < a.Children,
            Citizen.AgeGroup.Teen => r < a.Teens,
            Citizen.AgeGroup.Young => r < a.YoungAdults,
            Citizen.AgeGroup.Adult => r < a.Adults,
            Citizen.AgeGroup.Senior => r < a.Seniors,
            _ => false
        };

        static bool accept(Citizen.Wellbeing x, CityEventAttendees a, float r) => x switch {
            Citizen.Wellbeing.VeryUnhappy => r < a.VeryUnhappyWellbeing,
            Citizen.Wellbeing.Unhappy => r < a.UnhappyWellbeing,
            Citizen.Wellbeing.Satisfied => r < a.SatisfiedWellbeing,
            Citizen.Wellbeing.Happy => r < a.HappyWellbeing,
            Citizen.Wellbeing.VeryHappy => r < a.VeryHappyWellbeing,
            _ => false
        };

        static bool accept(Citizen.Happiness x, CityEventAttendees a, float r) => x switch {
            Citizen.Happiness.Bad => r < a.BadHappiness,
            Citizen.Happiness.Poor => r < a.PoorHappiness,
            Citizen.Happiness.Good => r < a.GoodHappiness,
            Citizen.Happiness.Excellent => r < a.ExcellentHappiness,
            Citizen.Happiness.Suberb => r < a.SuperbHappiness,
            _ => false
        };

        static bool accept(Citizen.Gender x, CityEventAttendees a, float r) => x switch {
            Citizen.Gender.Female => r < a.Females,
            Citizen.Gender.Male => r < a.Males,
            _ => false
        };

        static bool accept(Citizen.Education x, CityEventAttendees a, float r) => x switch {
            Citizen.Education.Uneducated => r < a.Uneducated,
            Citizen.Education.OneSchool => r < a.OneSchool,
            Citizen.Education.TwoSchools => r < a.TwoSchools,
            Citizen.Education.ThreeSchools => r < a.ThreeSchools,
            _ => false
        };

        static bool accept(Citizen.Wealth x, CityEventAttendees a, float r) => x switch {
            Citizen.Wealth.Low => r < a.LowWealth,
            Citizen.Wealth.Medium => r < a.MediumWealth,
            Citizen.Wealth.High => r < a.HighWealth,
            _ => false
        };
    }

    sealed class VanillaEvent : CityEventBase {
        readonly float duration;
        readonly float ticketPrice;
        readonly EventManagerConnection eventManager;

        public VanillaEvent(ushort id, float duration, float ticketPrice, EventManagerConnection eventManager) {
            this.duration = duration;
            this.ticketPrice = ticketPrice;
            EventId = id;
            this.eventManager = eventManager ?? throw new System.ArgumentNullException(nameof(eventManager));
        }
        public ushort EventId { get; }

        public override EventColor Color => eventManager.GetEventColor(EventId);

        public override bool TryAcceptAttendee(
            Citizen.AgeGroup age,
            Citizen.Gender gender,
            Citizen.Education education,
            Citizen.Wealth wealth,
            Citizen.Wellbeing wellbeing,
            Citizen.Happiness happiness,
            IRandomizer randomizer) => ticketPrice <= GetCitizenBudgetForEvent(wealth, randomizer);

        protected override float GetDuration() => duration;
    }

    sealed class VanillaEvents {
        readonly Dictionary<EventAI, EventAIData> eventData = new Dictionary<EventAI, EventAIData>();

        VanillaEvents() {
        }

        public static VanillaEvents Customize() {
            var result = new VanillaEvents();

            for (uint i = 0; i < PrefabCollection<EventInfo>.PrefabCount(); ++i) {
                var eventInfo = PrefabCollection<EventInfo>.GetPrefab(i);
                if (eventInfo?.m_eventAI?.m_info == null) continue;

                var eventAI = eventInfo.m_eventAI;
                var originalData = new EventAIData(eventAI.m_eventDuration, eventAI.m_prepareDuration, eventAI.m_disorganizeDuration);
                result.eventData[eventAI] = originalData;
                Customize(eventAI);
            }

            return result;
        }

        public static void ProcessUpdatedTimeSpeed(Func<uint, DateTime> timeConverter) {
            if (timeConverter == null) throw new ArgumentNullException(nameof(timeConverter));

            for (int i = 0; i < EventManager.instance.m_events.m_size; ++i) {
                ref EventData eventData = ref EventManager.instance.m_events.m_buffer[i];
                if (eventData.m_startFrame == 0) continue;

                var originalTime = timeConverter(eventData.m_startFrame);
                eventData.m_startFrame = SimulationManager.instance.TimeToFrame(originalTime);

                originalTime = timeConverter(eventData.m_expireFrame);
                eventData.m_expireFrame = SimulationManager.instance.TimeToFrame(originalTime);
            }
        }

        public void Revert() {
            foreach (var item in eventData) {
                var eventAI = item.Key;
                eventAI.m_eventDuration = item.Value.EventDuration;
                eventAI.m_prepareDuration = item.Value.PrepareDuration;
                eventAI.m_disorganizeDuration = item.Value.DisorganizeDuration;
            }

            eventData.Clear();
        }

        static void Customize(EventAI eventAI) {
            float eventDuration;
            float prepareDuration;
            float disorganizeDuration;

            switch (eventAI.m_info.m_type) {
                case EventManager.EventType.Concert:
                    eventDuration = 4f;
                    prepareDuration = 4f;
                    disorganizeDuration = 2f;
                    break;
                case EventManager.EventType.VarsitySportsMatch:
                case EventManager.EventType.Football:
                    eventDuration = 2f;
                    prepareDuration = 4f;
                    disorganizeDuration = 2f;
                    break;
                case EventManager.EventType.RocketLaunch:
                    eventDuration = 4f;
                    prepareDuration = 12f;
                    disorganizeDuration = 4f;
                    break;
                case EventManager.EventType.AcademicYear:
                    eventDuration = 7f * 24f;
                    prepareDuration = 2f;
                    disorganizeDuration = 2f;
                    break;
                default:
                    return;
            }

            eventAI.m_eventDuration = eventDuration;
            eventAI.m_prepareDuration = prepareDuration;
            eventAI.m_disorganizeDuration = disorganizeDuration;
        }

        readonly struct EventAIData {
            public EventAIData(float eventDuration, float prepareDuration, float disorganizeDuration) {
                EventDuration = eventDuration;
                PrepareDuration = prepareDuration;
                DisorganizeDuration = disorganizeDuration;
            }

            public float EventDuration { get; }

            public float PrepareDuration { get; }

            public float DisorganizeDuration { get; }
        }
    }

    internal struct EventColor : IEquatable<EventColor> {
        public EventColor(byte red, byte green, byte blue) {
            Red = red;
            Green = green;
            Blue = blue;
        }
        public byte Red { get; }
        public byte Green { get; }
        public byte Blue { get; }

        public static bool operator ==(EventColor left, EventColor right) => left.Equals(right);

        public static bool operator !=(EventColor left, EventColor right) => !(left == right);

        public override bool Equals(object obj) => obj is EventColor color && Equals(color);

        public bool Equals(EventColor other) => Red == other.Red && Green == other.Green && Blue == other.Blue;

        public override int GetHashCode() {
            int hashCode = -1058441243;
            hashCode = hashCode * -1521134295 + Red.GetHashCode();
            hashCode = hashCode * -1521134295 + Green.GetHashCode();
            hashCode = hashCode * -1521134295 + Blue.GetHashCode();
            return hashCode;
        }
    }
}
