namespace RealTime.Events.Storage {
    using ColossalFramework.Packaging;
    using SkyTools.Tools;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Xml.Serialization;
    using System;

    sealed class CityEventsLoader {
        const string RealTimeEventsDirectoryName = "Events";
        const string RushHourEventsDirectoryName = "RushHour Events";
        const string EventFileSearchPattern = "*.xml";

        readonly List<CityEventTemplate> events = new List<CityEventTemplate>();

        CityEventsLoader() {
        }

        public static CityEventsLoader Instance { get; } = new CityEventsLoader();

        public void ReloadEvents(string modPath) {
            if (string.IsNullOrEmpty(modPath)) {
                throw new ArgumentException("The data path cannot be null or empty string", nameof(modPath));
            }

            events.Clear();

            var loadedEvents = new HashSet<string>();
            string eventsPath = Path.Combine(modPath, RealTimeEventsDirectoryName);
            if (Directory.Exists(eventsPath)) {
                LoadEventsFromDirectory(eventsPath, loadedEvents);
            } else {
                Log.Warning($"The 'Rush Hour' mod did not find any event templates, the directory '{eventsPath}' doesn't exist");
            }

            LoadRushHourEvents(loadedEvents);
        }

        public void Clear() => events.Clear();

        public ICityEvent GetRandomEvent(string buildingClass) {
            if (string.IsNullOrEmpty(buildingClass)) {
                throw new ArgumentException("The building class cannot be null or empty string", nameof(buildingClass));
            }

            var buildingEvents = events.Where(e => e.BuildingClassName == buildingClass).ToList();
            if (buildingEvents.Count == 0) return null;

            int eventNumber = SimulationManager.instance.m_randomizer.Int32((uint)buildingEvents.Count);
            return new RealTimeCityEvent(buildingEvents[eventNumber]);
        }

        public CityEventTemplate GetEventTemplate(string eventName, string buildingClassName) {
            if (string.IsNullOrEmpty(eventName)) {
                throw new ArgumentException("The event name cannot be null or empty string", nameof(eventName));
            }

            if (string.IsNullOrEmpty(buildingClassName)) {
                throw new ArgumentException("The building class name cannot be null or empty string", nameof(buildingClassName));
            }

            return events.Find(e => e.EventName == eventName && e.BuildingClassName == buildingClassName);
        }

        void LoadRushHourEvents(HashSet<string> loadedEvents) {
            var buildingPaths = PackageManager.FilterAssets(UserAssetType.CustomAssetMetaData)
                .Where(a => a.isEnabled)
                .Select(a => a.Instantiate<CustomAssetMetaData>())
                .Where(m => m?.service == ItemClass.Service.Monument && !string.IsNullOrEmpty(m.assetRef.package?.packagePath))
                .Select(m => Path.GetDirectoryName(m.assetRef.package.packagePath))
                .Distinct();

            try {
                foreach (string path in buildingPaths) {
                    string eventsPath = Path.Combine(path, RushHourEventsDirectoryName);
                    if (Directory.Exists(eventsPath)) {
                        LoadEventsFromDirectory(eventsPath, loadedEvents);
                    }
                }
            } catch (Exception ex) {
                Log.Warning($"The 'Rush Hour' mod could not load Rush Hour events, error message: {ex}");
            }
        }

        void LoadEventsFromDirectory(string eventsPath, HashSet<string> loadedEvents) {
            try {
                string[] files = Directory.GetFiles(eventsPath, EventFileSearchPattern);
                LoadEvents(files, loadedEvents);
            } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                Log.Warning($"The 'Rush Hour' mod could not load event templates from {eventsPath}, error message: {ex}");
            }
        }

        void LoadEvents(IEnumerable<string> files, HashSet<string> loadedEvents) {
            var serializer = new XmlSerializer(typeof(CityEventContainer));

            foreach (string file in files) {
                try {
                    using (var sr = new StreamReader(file)) {
                        var container = (CityEventContainer)serializer.Deserialize(sr);
                        foreach (var cityEvent in container.Templates.Where(e => loadedEvents.Add(e.EventName))) {
                            events.Add(cityEvent);
                        }
                    }
                } catch (Exception ex) {
                    Log.Error($"The 'Rush Hour' mod was unable to load an event template from file '{file}', error message: {ex}");
                }
            }
        }
    }

    public sealed class CityEventAttendees {
        [XmlElement("Males")]
        public int Males { get; set; } = 100;
        [XmlElement("Females")]
        public int Females { get; set; } = 100;
        [XmlElement("Children")]
        public int Children { get; set; } = 100;
        [XmlElement("Teens")]
        public int Teens { get; set; } = 100;
        [XmlElement("YoungAdults")]
        public int YoungAdults { get; set; } = 100;
        [XmlElement("Adults")]
        public int Adults { get; set; } = 100;
        [XmlElement("Seniors")]
        public int Seniors { get; set; } = 100;
        [XmlElement("LowWealth")]
        public int LowWealth { get; set; } = 60;
        [XmlElement("MediumWealth")]
        public int MediumWealth { get; set; } = 100;
        [XmlElement("HighWealth")]
        public int HighWealth { get; set; } = 100;
        [XmlElement("Uneducated")]
        public int Uneducated { get; set; } = 100;
        [XmlElement("OneSchool")]
        public int OneSchool { get; set; } = 100;
        [XmlElement("TwoSchools")]
        public int TwoSchools { get; set; } = 100;
        [XmlElement("ThreeSchools")]
        public int ThreeSchools { get; set; } = 100;
        [XmlElement("BadHappiness")]
        public int BadHappiness { get; set; } = 40;
        [XmlElement("PoorHappiness")]
        public int PoorHappiness { get; set; } = 60;
        [XmlElement("GoodHappiness")]
        public int GoodHappiness { get; set; } = 100;
        [XmlElement("ExcellentHappiness")]
        public int ExcellentHappiness { get; set; } = 100;
        [XmlElement("SuperbHappiness")]
        public int SuperbHappiness { get; set; } = 100;
        [XmlElement("VeryUnhappyWellbeing")]
        public int VeryUnhappyWellbeing { get; set; } = 20;
        [XmlElement("UnhappyWellbeing")]
        public int UnhappyWellbeing { get; set; } = 50;
        [XmlElement("SatisfiedWellbeing")]
        public int SatisfiedWellbeing { get; set; } = 100;
        [XmlElement("HappyWellbeing")]
        public int HappyWellbeing { get; set; } = 100;
        [XmlElement("VeryHappyWellbeing")]
        public int VeryHappyWellbeing { get; set; } = 100;
    }

    public class CityEventCosts {
        [XmlElement("EntryCost")]
        public float Entry { get; set; } = 10;
    }

    public sealed class CityEventTemplate {
        [XmlAttribute("EventName")]
        public string EventName { get; set; } = string.Empty;
        [XmlAttribute("BuildingName")]
        public string BuildingClassName { get; set; } = string.Empty;
        [XmlAttribute("UserEventName")]
        public string UserEventName { get; set; } = string.Empty;
        [XmlAttribute("Capacity")]
        public int Capacity { get; set; } = 300;
        [XmlAttribute("LengthInHours")]
        public double Duration { get; set; } = 1.5;
        [XmlElement("ChanceOfAttendingPercentage", IsNullable = false)]
        public CityEventAttendees Attendees { get; set; } = new CityEventAttendees();
        [XmlElement("Costs", IsNullable = false)]
        public CityEventCosts Costs { get; set; }
    }

    [XmlRoot("EventContainer")]
    public sealed class CityEventContainer {
        [XmlArray("Events", IsNullable = false)]
        [XmlArrayItem("Event")]
        public List<CityEventTemplate> Templates { get; } = new List<CityEventTemplate>();
    }

    public sealed class RealTimeEventStorage {
        [XmlAttribute]
        public string EventName { get; set; }
        [XmlAttribute]
        public string BuildingClassName { get; set; }
        [XmlElement]
        public long StartTime { get; set; }
        [XmlElement]
        public ushort BuildingId { get; set; }
        [XmlElement]
        public string BuildingName { get; set; }
        [XmlElement]
        public int AttendeesCount { get; set; }
    }

    [XmlRoot("RealTimeEventStorage")]
    public sealed class RealTimeEventStorageContainer {
        [XmlAttribute]
        public int Version { get; set; } = 1;
        [XmlElement]
        public long EarliestEvent { get; set; }
        [XmlArray("Events")]
        [XmlArrayItem("RealTimeEventStorage")]
        public List<RealTimeEventStorage> Events { get; set; } = new List<RealTimeEventStorage>();
    }
}
