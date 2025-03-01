namespace RealTime.UI {
    using ColossalFramework.UI;
    using RealTime.CustomAI;
    using RealTime.Localization;
    using SkyTools.Localization;
    using SkyTools.Patching;
    using SkyTools.Tools;
    using SkyTools.UI;
    using System.Text;
    using System;
    using UnityEngine;
    using static Localization.TranslationKeys;

    internal abstract class RealTimeInfoPanelBase<T> : CustomInfoPanelBase<T>
        where T : WorldInfoPanel {
        const string ComponentId = "RealTimeInfoSchedule";
        const string AgeEducationLabelName = "AgeEducation";
        const float LineHeight = 14f;
        readonly Residents residentAI;
        readonly ILocalizationProvider localizationProvider;
        UILabel scheduleLabel;
        CitizenSchedule scheduleCopy;

        protected RealTimeInfoPanelBase(string panelName, Residents residentAI, ILocalizationProvider localizationProvider)
            : base(panelName) {
            this.residentAI = residentAI ?? throw new System.ArgumentNullException(nameof(residentAI));
            this.localizationProvider = localizationProvider ?? throw new System.ArgumentNullException(nameof(localizationProvider));
        }

        protected sealed override void DisableCore() {
            if (scheduleLabel == null) return;

            ItemsPanel.RemoveUIComponent(scheduleLabel);
            UnityEngine.Object.Destroy(scheduleLabel.gameObject);
            scheduleLabel = null;
        }

        protected void UpdateCitizenInfo(uint citizenId) {
            if (citizenId == 0) {
                SetCustomPanelVisibility(scheduleLabel, visible: false);
                return;
            }

            ref CitizenSchedule schedule = ref residentAI.GetCitizenSchedule(citizenId);

            if (schedule.LastScheduledState == scheduleCopy.LastScheduledState
                && schedule.ScheduledStateTime == scheduleCopy.ScheduledStateTime
                && schedule.WorkStatus == scheduleCopy.WorkStatus
                && schedule.VacationDaysLeft == scheduleCopy.VacationDaysLeft
                && schedule.WorkShift == scheduleCopy.WorkShift) {
                return;
            }

            if (schedule.LastScheduledState == ResidentState.Ignored) return;

            SetCustomPanelVisibility(scheduleLabel, false);
            scheduleCopy = schedule;
            BuildTextInfo(ref schedule);
        }

        protected sealed override bool InitializeCore() {
            var statusLabel = ItemsPanel.Find<UILabel>(AgeEducationLabelName);
            if (statusLabel == null) return false;

            scheduleLabel = UIComponentTools.CreateCopy(statusLabel, ItemsPanel, ComponentId);
            scheduleLabel.width = 270;
            scheduleLabel.zOrder = statusLabel.zOrder + 1;
            scheduleLabel.isVisible = false;
            return true;
        }

        void BuildTextInfo(ref CitizenSchedule schedule) {
            var info = new StringBuilder(100);
            float labelHeight = 0;
            if (schedule.LastScheduledState != ResidentState.Unknown) {
                string action = localizationProvider.Translate(ScheduledAction + "." + schedule.LastScheduledState.ToString());
                if (!string.IsNullOrEmpty(action)) {
                    info.Append(localizationProvider.Translate(ScheduledAction)).Append(": ").Append(action);
                    labelHeight += LineHeight;
                }
            }

            if (schedule.ScheduledStateTime != default) {
                string action = localizationProvider.Translate(NextScheduledAction);
                if (!string.IsNullOrEmpty(action)) {
                    if (info.Length > 0) {
                        info.AppendLine();
                    }

                    info.Append(action).Append(": ").Append(schedule.ScheduledStateTime.ToString(localizationProvider.CurrentCulture));
                    labelHeight += LineHeight;
                }
            }

            if (schedule.WorkShift != WorkShift.Unemployed) {
                string workShift = localizationProvider.Translate(WorkShiftKey + "." + schedule.WorkShift.ToString());
                if (!string.IsNullOrEmpty(workShift)) {
                    if (info.Length > 0) {
                        info.AppendLine();
                    }

                    info.Append(workShift);
                    labelHeight += LineHeight;

                    if (schedule.WorkStatus == WorkStatus.OnVacation) {
                        string vacation = localizationProvider.Translate(WorkStatusOnVacation);
                        if (!string.IsNullOrEmpty(vacation)) {
                            info.Append(' ');
                            info.AppendFormat(vacation, schedule.VacationDaysLeft);
                        }
                    }
                }
            }

            scheduleLabel.height = labelHeight;
            scheduleLabel.text = info.ToString();
            SetCustomPanelVisibility(scheduleLabel, info.Length > 0);
        }
    }

    sealed class CustomCampusWorldInfoPanel : CustomInfoPanelBase<CampusWorldInfoPanel> {
        const string GameInfoPanelName = "(Library) CampusWorldInfoPanel";
        const string ProgressTooltipLabelName = "ProgressTooltipLabel";
        const string ComponentId = "RealTimeAcademicYearProgress";
        readonly ILocalizationProvider localizationProvider;
        UILabel progressTooltipLabel;
        UILabel originalProgressTooltipLabel;

        CustomCampusWorldInfoPanel(string infoPanelName, ILocalizationProvider localizationProvider)
            : base(infoPanelName) {
            this.localizationProvider = localizationProvider;
        }

        public static CustomCampusWorldInfoPanel Enable(ILocalizationProvider localizationProvider) {
            if (localizationProvider == null) throw new ArgumentNullException(nameof(localizationProvider));

            var result = new CustomCampusWorldInfoPanel(GameInfoPanelName, localizationProvider);
            return result.Initialize() ? result : null;
        }

        public override void UpdateCustomInfo(ref InstanceID instance) {
            ushort mainGate = DistrictManager.instance.m_parks.m_buffer[instance.Park].m_mainGate;
            ushort eventIndex = BuildingManager.instance.m_buildings.m_buffer[mainGate].m_eventIndex;
            ref EventData eventData = ref EventManager.instance.m_events.m_buffer[eventIndex];

            if (!(eventData.Info.m_eventAI is AcademicYearAI academicYearAI)) return;

            long endFrame = eventData.m_startFrame + (int)(academicYearAI.m_eventDuration * SimulationManager.DAYTIME_HOUR_TO_FRAME);
            long framesLeft = endFrame - SimulationManager.instance.m_currentFrameIndex;
            if (framesLeft < 0) {
                framesLeft = 0;
            }

            float hoursLeft = framesLeft * SimulationManager.DAYTIME_FRAME_TO_HOUR;
            if (hoursLeft < 1f) {
                progressTooltipLabel.text = localizationProvider.Translate(TranslationKeys.AcademicYearEndsSoon);
            } else if (hoursLeft < 24f) {
                string template = localizationProvider.Translate(TranslationKeys.AcademicYearHoursLeft);
                progressTooltipLabel.text = string.Format(template, Mathf.RoundToInt(hoursLeft));
            } else {
                float daysLeft = hoursLeft / 24f;
                string template = localizationProvider.Translate(TranslationKeys.AcademicYearDaysLeft);
                progressTooltipLabel.text = string.Format(template, (int)Math.Ceiling(daysLeft));
            }
        }

        protected override void DisableCore() {
            progressTooltipLabel.parent.RemoveUIComponent(progressTooltipLabel);
            UnityEngine.Object.Destroy(progressTooltipLabel.gameObject);
            originalProgressTooltipLabel.isVisible = true;
            progressTooltipLabel = null;
            originalProgressTooltipLabel = null;
        }

        protected override bool InitializeCore() {
            originalProgressTooltipLabel = ItemsPanel.parent.Find<UILabel>(ProgressTooltipLabelName);
            if (originalProgressTooltipLabel == null) return false;

            progressTooltipLabel = UIComponentTools.CreateCopy(originalProgressTooltipLabel, originalProgressTooltipLabel.parent, ComponentId);
            originalProgressTooltipLabel.isVisible = false;
            return true;
        }
    }

    sealed class CustomCitizenInfoPanel : RealTimeInfoPanelBase<HumanWorldInfoPanel> {
        const string GameInfoPanelName = "(Library) CitizenWorldInfoPanel";

        CustomCitizenInfoPanel(string panelName, Residents residentAI, ILocalizationProvider localizationProvider)
            : base(panelName, residentAI, localizationProvider) {
        }

        public static CustomCitizenInfoPanel Enable(Residents residentAI, ILocalizationProvider localizationProvider) {
            var result = new CustomCitizenInfoPanel(GameInfoPanelName, residentAI, localizationProvider);
            return result.Initialize() ? result : null;
        }

        public override void UpdateCustomInfo(ref InstanceID instance) {
            if (instance.Type != InstanceType.Citizen) {
                UpdateCitizenInfo(0);
            } else {
                UpdateCitizenInfo(instance.Citizen);
            }
        }
    }

    sealed class CustomVehicleInfoPanel : RealTimeInfoPanelBase<VehicleWorldInfoPanel> {
        const string GameInfoPanelName = "(Library) CitizenVehicleWorldInfoPanel";
        const string GetDriverInstanceMethodName = "GetDriverInstance";

        GetDriverInstanceDelegate<PassengerCarAI> passengerCarAIGetDriverInstance;
        GetDriverInstanceDelegate<BicycleAI> bicycleAIGetDriverInstance;

        CustomVehicleInfoPanel(string panelName, Residents residentAI, ILocalizationProvider localizationProvider)
            : base(panelName, residentAI, localizationProvider) {
            try {
                passengerCarAIGetDriverInstance = FastDelegateFactory.Create<GetDriverInstanceDelegate<PassengerCarAI>>(
                    typeof(PassengerCarAI),
                    GetDriverInstanceMethodName,
                    true);

                bicycleAIGetDriverInstance = FastDelegateFactory.Create<GetDriverInstanceDelegate<BicycleAI>>(
                    typeof(BicycleAI),
                    GetDriverInstanceMethodName,
                    true);
            } catch (Exception ex) {
                Debug.LogError("The 'Rush Hour' mod failed to obtain at least one of the GetDriverInstance methods. Error message: " + ex);
            }
        }

        delegate ushort GetDriverInstanceDelegate<T>(T instance, ushort vehicleId, ref Vehicle vehicle);

        public static CustomVehicleInfoPanel Enable(Residents residentAI, ILocalizationProvider localizationProvider) {
            if (residentAI == null) throw new ArgumentNullException(nameof(residentAI));

            if (localizationProvider == null) throw new ArgumentNullException(nameof(localizationProvider));

            var result = new CustomVehicleInfoPanel(GameInfoPanelName, residentAI, localizationProvider);
            return result.Initialize() ? result : null;
        }

        public override void UpdateCustomInfo(ref InstanceID instance) {
            ushort instanceId = 0;
            try {
                if (passengerCarAIGetDriverInstance == null || bicycleAIGetDriverInstance == null) return;

                if (instance.Type != InstanceType.Vehicle || instance.Vehicle == 0) return;

                ushort vehicleId = instance.Vehicle;
                vehicleId = VehicleManager.instance.m_vehicles.m_buffer[vehicleId].GetFirstVehicle(vehicleId);
                if (vehicleId == 0) return;

                var vehicleInfo = VehicleManager.instance.m_vehicles.m_buffer[vehicleId].Info;

                try {
                    switch (vehicleInfo.m_vehicleAI) {
                        case BicycleAI bicycleAI:
                            instanceId = bicycleAIGetDriverInstance(bicycleAI, vehicleId, ref VehicleManager.instance.m_vehicles.m_buffer[vehicleId]);
                            break;
                        case PassengerCarAI passengerCarAI:
                            instanceId = passengerCarAIGetDriverInstance(passengerCarAI, vehicleId, ref VehicleManager.instance.m_vehicles.m_buffer[vehicleId]);
                            break;
                        default:
                            return;
                    }
                } catch {
                    passengerCarAIGetDriverInstance = null;
                    bicycleAIGetDriverInstance = null;
                }
            } finally {
                uint citizenId = instanceId == 0
                    ? 0u
                    : CitizenManager.instance.m_instances.m_buffer[instanceId].m_citizen;
                UpdateCitizenInfo(citizenId);
            }
        }
    }

    static class Notification {
        const string UIInfoPanel = "InfoPanel";
        const string UIPanelTime = "PanelTime";

        public static void Notify(string caption, string text) {
            if (string.IsNullOrEmpty(caption)) {
                throw new ArgumentException("The caption cannot be null or an empty string", nameof(caption));
            }

            if (string.IsNullOrEmpty(text)) {
                throw new ArgumentException("The text cannot be null or an empty string.", nameof(text));
            }

            if (!NotifyWithPopup(caption, text)) {
                NotifyWithDialog(caption, text);
            }
        }

        static void NotifyWithDialog(string caption, string text) => MessageBox.Show(caption, text);

        static bool NotifyWithPopup(string caption, string text) {
            var infoPanel = UIView.Find<UIPanel>(UIInfoPanel);
            if (infoPanel == null) {
                Log.Warning("No UIPanel found: " + UIInfoPanel);
                return false;
            }

            var panelTime = infoPanel.Find<UIPanel>(UIPanelTime);
            if (panelTime == null) {
                Log.Warning("No UIPanel found: " + UIPanelTime);
                return false;
            }

            Popup.Show(panelTime, caption, text);
            return true;
        }
    }
}

namespace RealTime.GameConnection.Patches {
    using RealTime.UI;
    using SkyTools.Patching;
    using System.Reflection;
    using System;

    static class WorldInfoPanelPatch {
        public static CustomCitizenInfoPanel CitizenInfoPanel { get; set; }
        public static CustomVehicleInfoPanel VehicleInfoPanel { get; set; }
        public static CustomCampusWorldInfoPanel CampusWorldInfoPanel { get; set; }

        public static IPatch UpdateBindings { get; } = new WorldInfoPanel_UpdateBindings();

        sealed class WorldInfoPanel_UpdateBindings : PatchBase {
            protected override MethodInfo GetMethod() =>
                typeof(WorldInfoPanel).GetMethod(
                    "UpdateBindings",
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new Type[0],
                    new ParameterModifier[0]);

            static void Postfix(WorldInfoPanel __instance, ref InstanceID ___m_InstanceID) {
                switch (__instance) {
                    case CitizenWorldInfoPanel _:
                        CitizenInfoPanel?.UpdateCustomInfo(ref ___m_InstanceID);
                        break;
                    case VehicleWorldInfoPanel _:
                        VehicleInfoPanel?.UpdateCustomInfo(ref ___m_InstanceID);
                        break;
                    case CampusWorldInfoPanel _:
                        CampusWorldInfoPanel?.UpdateCustomInfo(ref ___m_InstanceID);
                        break;
                }
            }
        }
    }
}
