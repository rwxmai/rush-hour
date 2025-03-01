namespace RealTime.UI {
    using ColossalFramework.UI;
    using RealTime.Events;
    using SkyTools.Tools;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Reflection;
    using System;
    using UnityEngine;

    sealed class CustomTimeBar {
        const string UIInfoPanel = "InfoPanel";
        const string UIWrapperField = "m_GameTime";
        const string UIPanelTime = "PanelTime";
        const string UISpriteProgress = "Sprite";
        const string UILabelTime = "Time";
        const string UISpriteEvent = "Event";
        const byte EventSpriteOpacity = 128;

        static readonly Color32 TimeLabelShadowColor = new Color32(32, 32, 32, 255);
        static readonly Vector2 TimeLabelShadowOffset = new Vector2(1f, -1f);

        readonly List<ICityEvent> displayedEvents = new List<ICityEvent>();
        readonly List<UISprite> displayedEventSprites = new List<UISprite>();
        readonly List<ICityEvent> eventsToDisplay = new List<ICityEvent>();

        CultureInfo currentCulture = CultureInfo.CurrentCulture;
        RealTimeUIDateTimeWrapper customDateTimeWrapper;
        UIDateTimeWrapper originalWrapper;
        UISprite progressSprite;
        public event EventHandler<CustomTimeBarClickEventArgs> CityEventClick;

        public void Enable(DateTime currentDate) {
            if (originalWrapper != null) {
                Log.Warning("Trying to enable the CustomTimeBar multiple times.");
                return;
            }

            customDateTimeWrapper = new RealTimeUIDateTimeWrapper(currentDate);
            originalWrapper = SetCustomUIDateTimeWrapper(customDateTimeWrapper, enableWrapper: true);
            SetEventColorUpdater(progressSprite, enableUpdater: true);
        }

        public void Disable() {
            if (originalWrapper == null) return;

            RemoveAllCityEvents();
            SetCustomUIDateTimeWrapper(originalWrapper, enableWrapper: false);
            SetEventColorUpdater(progressSprite, enableUpdater: false);
            originalWrapper = null;
            progressSprite = null;
            customDateTimeWrapper = null;
        }

        public void Translate(CultureInfo cultureInfo) {
            currentCulture = cultureInfo ?? throw new ArgumentNullException(nameof(cultureInfo));
            customDateTimeWrapper.Translate(cultureInfo);
            TranslateTooltip(progressSprite, cultureInfo);

            var todayStart = customDateTimeWrapper.CurrentValue.Date;
            var todayEnd = todayStart.AddDays(1).AddMilliseconds(-1);

            var sprites = progressSprite.components
                .OfType<UISprite>()
                .Where(c => c.name?.StartsWith(UISpriteEvent, StringComparison.Ordinal) == true);

            foreach (var item in sprites) {
                SetEventTooltip(item, todayStart, todayEnd);
            }
        }

        public void UpdateEventsDisplay(IReadOnlyList<ICityEvent> availableEvents) {
            var todayStart = customDateTimeWrapper.CurrentValue.Date;
            var todayEnd = todayStart.AddDays(1).AddMilliseconds(-1);

            eventsToDisplay.Clear();
            for (int i = 0; i < availableEvents.Count; ++i) {
                var e = availableEvents[i];
                if (e.StartTime >= todayStart && e.StartTime <= todayEnd || e.EndTime >= todayStart && e.EndTime <= todayEnd) {
                    eventsToDisplay.Add(e);
                }
            }

            if (EventListsEqual(displayedEvents, eventsToDisplay)) return;

            RemoveAllCityEvents();

            if (progressSprite == null) return;

            displayedEvents.AddRange(eventsToDisplay);
            foreach (var cityEvent in displayedEvents) {
                DisplayCityEvent(cityEvent, todayStart, todayEnd);
            }
        }

        public void UpdateEventsColors() {
            if (progressSprite == null) return;

            foreach (var sprite in displayedEventSprites) {
                var cityEvent = (ICityEvent)sprite.objectUserData;
                sprite.color = GetColor(cityEvent.Color, EventSpriteOpacity);
            }
        }

        static Color32 GetColor(EventColor color, byte alpha) => new Color32(color.Red, color.Green, color.Blue, alpha);

        static bool EventListsEqual(List<ICityEvent> first, List<ICityEvent> second) {
            if (first.Count != second.Count) return false;

            for (int i = 0; i < first.Count; ++i) {
                if (first[i] != second[i]) return false;
            }

            return true;
        }

        static UIDateTimeWrapper ReplaceUIDateTimeWrapperInPanel(UIPanel infoPanel, UIDateTimeWrapper wrapper) {
            var bindings = infoPanel.GetUIView().GetComponent<Bindings>();
            if (bindings == null) {
                Log.Warning($"The UIPanel '{UIInfoPanel}' contains no '{nameof(Bindings)}' component");
                return null;
            }

            var field = typeof(Bindings).GetField(UIWrapperField, BindingFlags.GetField | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null) {
                Log.Warning($"The UIPanel {UIInfoPanel} has no field '{UIWrapperField}'");
                return null;
            }

            if (!(field.GetValue(bindings) is UIDateTimeWrapper originalWrapper)) {
                Log.Warning($"The '{nameof(Bindings)}' component has no '{nameof(UIDateTimeWrapper)}'");
                return null;
            }

            field.SetValue(bindings, wrapper);
            return originalWrapper;
        }

        static UISprite GetProgressSprite(UIPanel infoPanel) {
            var panelTime = infoPanel.Find<UIPanel>(UIPanelTime);
            if (panelTime == null) {
                Log.Warning("No UIPanel found: " + UIPanelTime);
                return null;
            }

            var progressSprite = panelTime.Find<UISprite>(UISpriteProgress);
            if (progressSprite == null) {
                Log.Warning("No UISprite found: " + UISpriteProgress);
                return null;
            }

            return progressSprite;
        }

        static void SetCustomTimePanelLayout(UISprite progressSprite, bool enableCustomization) {
            var dateLabel = progressSprite.Find<UILabel>(UILabelTime);
            if (dateLabel == null) {
                Log.Warning("No UILabel found: " + UILabelTime);
                return;
            }

            dateLabel.autoSize = !enableCustomization;
            dateLabel.isInteractive = !enableCustomization;
            dateLabel.useDropShadow = enableCustomization;
            if (enableCustomization) {
                dateLabel.size = progressSprite.size;
                dateLabel.textAlignment = UIHorizontalAlignment.Center;
                dateLabel.relativePosition = new Vector3(0, 0, 0);
                dateLabel.dropShadowColor = TimeLabelShadowColor;
                dateLabel.dropShadowOffset = TimeLabelShadowOffset;
            }
        }

        static void SetCustomTooltip(UIComponent component, CultureInfo cultureInfo, bool enableTooltip) {
            var tooltipBehavior = component.gameObject.GetComponent<DateTooltipBehavior>();
            if (enableTooltip && tooltipBehavior == null) {
                tooltipBehavior = component.gameObject.AddComponent<DateTooltipBehavior>();
                tooltipBehavior.IgnoredComponentNamePrefix = UISpriteEvent;
                tooltipBehavior.Translate(cultureInfo);
            } else if (!enableTooltip && tooltipBehavior != null) {
                UnityEngine.Object.Destroy(tooltipBehavior);
            }
        }

        static void TranslateTooltip(UIComponent tooltipParent, CultureInfo cultureInfo) {
            var tooltipBehavior = tooltipParent.gameObject.GetComponent<DateTooltipBehavior>();
            tooltipBehavior?.Translate(cultureInfo);
        }

        void SetEventColorUpdater(UIComponent parent, bool enableUpdater) {
            var updateBehavior = parent.gameObject.GetComponent<EventColorsUpdateBehavior>();
            if (enableUpdater && updateBehavior == null) {
                updateBehavior = parent.gameObject.AddComponent<EventColorsUpdateBehavior>();
                updateBehavior.TimeBar = this;
            } else if (!enableUpdater && updateBehavior != null) {
                UnityEngine.Object.Destroy(updateBehavior);
            }
        }

        UIDateTimeWrapper SetCustomUIDateTimeWrapper(UIDateTimeWrapper wrapper, bool enableWrapper) {
            var infoPanel = UIView.Find<UIPanel>(UIInfoPanel);
            if (infoPanel == null) {
                Log.Warning("No UIPanel found: " + UIInfoPanel);
                return null;
            }

            progressSprite = GetProgressSprite(infoPanel);
            if (progressSprite != null) {
                SetCustomTooltip(progressSprite, currentCulture, enableWrapper);
                SetCustomTimePanelLayout(progressSprite, enableWrapper);
            }

            return ReplaceUIDateTimeWrapperInPanel(infoPanel, wrapper);
        }

        void DisplayCityEvent(ICityEvent cityEvent, DateTime todayStart, DateTime todayEnd) {
            float startPercent = cityEvent.StartTime <= todayStart
                ? 0
                : (float)cityEvent.StartTime.TimeOfDay.TotalHours / 24f;

            float endPercent = cityEvent.EndTime >= todayEnd
                ? 1f
                : (float)cityEvent.EndTime.TimeOfDay.TotalHours / 24f;

            float startPosition = progressSprite.width * startPercent;
            float endPosition = progressSprite.width * endPercent;

            var eventSprite = progressSprite.AddUIComponent<UISprite>();
            eventSprite.name = UISpriteEvent + cityEvent.BuildingId;
            eventSprite.relativePosition = new Vector3(startPosition, 0);
            eventSprite.atlas = progressSprite.atlas;
            eventSprite.spriteName = progressSprite.spriteName;
            eventSprite.height = progressSprite.height;
            eventSprite.width = endPosition - startPosition;
            eventSprite.fillDirection = UIFillDirection.Horizontal;
            eventSprite.color = GetColor(cityEvent.Color, EventSpriteOpacity);
            eventSprite.fillAmount = 1f;
            eventSprite.SendToBack();
            eventSprite.objectUserData = cityEvent;
            eventSprite.eventClicked += EventSprite_Clicked;
            SetEventTooltip(eventSprite, todayStart, todayEnd);

            var spriteBounds = eventSprite.GetBounds();
            var overlappingEvents = displayedEventSprites
                .Where(e => e.GetBounds().Intersects(spriteBounds))
                .ToList();

            if (overlappingEvents.Count > 0) {
                overlappingEvents.Add(eventSprite);
                int itemCount = overlappingEvents.Count;
                float newSpriteHeight = progressSprite.height / itemCount;
                for (int i = 0; i < itemCount; ++i) {
                    var sprite = overlappingEvents[i];
                    sprite.height = newSpriteHeight;
                    sprite.relativePosition = new Vector3(sprite.relativePosition.x, i * newSpriteHeight);
                }
            }

            displayedEventSprites.Add(eventSprite);
        }

        void SetEventTooltip(UISprite eventSprite, DateTime todayStart, DateTime todayEnd) {
            if (eventSprite.objectUserData is ICityEvent cityEvent) {
                string startString = cityEvent.StartTime <= todayStart
                ? cityEvent.StartTime.ToString(currentCulture)
                : cityEvent.StartTime.ToString("t", currentCulture);

                string endString = cityEvent.EndTime >= todayEnd
                    ? cityEvent.EndTime.ToString(currentCulture)
                    : cityEvent.EndTime.ToString("t", currentCulture);

                eventSprite.tooltip = $"{cityEvent.BuildingName} ({startString} - {endString})";
            }
        }

        void RemoveAllCityEvents() {
            if (progressSprite == null) return;

            foreach (var sprite in displayedEventSprites) {
                sprite.eventClicked -= EventSprite_Clicked;
                UnityEngine.Object.Destroy(sprite);
            }

            displayedEventSprites.Clear();
            displayedEvents.Clear();
        }

        void EventSprite_Clicked(UIComponent component, UIMouseEventParameter eventParam) {
            if (component.objectUserData is ICityEvent cityEvent) {
                OnCityEventClick(cityEvent.BuildingId);
            }
        }

        void OnCityEventClick(ushort buildingId) => CityEventClick?.Invoke(this, new CustomTimeBarClickEventArgs(buildingId));

        sealed class EventColorsUpdateBehavior : MonoBehaviour {
            public CustomTimeBar TimeBar { get; set; }

            public void Update() => TimeBar?.UpdateEventsColors();
        }
    }

    sealed class CustomTimeBarClickEventArgs : EventArgs {
        public CustomTimeBarClickEventArgs(ushort cityEventBuildingId) {
            CityEventBuildingId = cityEventBuildingId;
        }
        public ushort CityEventBuildingId { get; }
    }

    sealed class DateTooltipBehavior : MonoBehaviour {
        UIComponent target;
        DateTime lastValue;
        string tooltip;
        CultureInfo currentCulture = CultureInfo.CurrentCulture;
        public string IgnoredComponentNamePrefix { get; set; }

        public void Translate(CultureInfo cultureInfo) {
            currentCulture = cultureInfo ?? throw new ArgumentNullException(nameof(cultureInfo));
            UpdateTooltip(force: true);
        }

        public void Start() => target = gameObject.GetComponent<UIComponent>();

        public void Update() => UpdateTooltip();

        void UpdateTooltip(bool force = false) {
            if (target == null) return;

            var newValue = SimulationManager.instance.m_currentGameTime;
            if (lastValue.Date != newValue.Date || force) {
                tooltip = newValue.ToString("d", currentCulture);
            }

            lastValue = newValue;

            if (!target.containsMouse) return;

            if (!string.IsNullOrEmpty(IgnoredComponentNamePrefix)) {
                var hovered = UIInput.hoveredComponent;
                if (hovered?.name != null && hovered.name.StartsWith(IgnoredComponentNamePrefix, StringComparison.Ordinal)) return;
            }

            target.tooltip = tooltip;
            target.RefreshTooltip();
        }
    }

    public sealed class RealTimeUIDateTimeWrapper : UIDateTimeWrapper {
        CultureInfo currentCulture = CultureInfo.CurrentCulture;

        internal RealTimeUIDateTimeWrapper(DateTime initial)
            : base(initial) {
            Convert();
        }
        public DateTime CurrentValue => m_Value;

        public override void Check(DateTime newVal) {
            if (m_Value.Minute == newVal.Minute && m_Value.Hour == newVal.Hour && m_Value.DayOfWeek == newVal.DayOfWeek) return;

            m_Value = newVal;
            Convert();
        }

        public void Translate(CultureInfo cultureInfo) {
            currentCulture = cultureInfo ?? throw new ArgumentNullException(nameof(cultureInfo));
            Convert();
        }

        void Convert() => m_String = m_Value.ToString("t", currentCulture) + ", " + m_Value.ToString("dddd", currentCulture);
    }
}

namespace RealTime.Simulation {
    using ColossalFramework.Globalization;
    using ColossalFramework.UI;
    using RealTime.Localization;
    using SkyTools.Localization;
    using SkyTools.Tools;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using System;
    using UnityEngine;

    sealed class Statistics {
        const int VanillaFramesPerWeek = 3840;
        const string UnitPlaceholder = "{unit}";
        const string OverrddenTranslationType = "Units";
        const string CityInfoPanelName = "(Library) CityInfoPanel";
        const string DistrictInfoPanelName = "(Library) DistrictWorldInfoPanel";
        const string IndustryInfoPanelName = "(Library) IndustryWorldInfoPanel";
        const string UniqueFactoryInfoPanelName = "(Library) UniqueFactoryWorldInfoPanel";
        const string TouristsPanelName = "Tourists";
        const string TouristsLabelName = "Label";
        const string InfoPanelName = "InfoPanel";
        const string CitizensChangeLabelName = "ProjectedChange";
        const string IncomeLabelName = "ProjectedIncome";
        const string BuildingsButtonsContainer = "TSContainer";
        readonly ITimeInfo timeInfo;
        readonly ILocalizationProvider localizationProvider;
        readonly Locale customLocale;

        Locale mainLocale;
        UILabel cityInfoPanelTourists;
        UILabel districtInfoPanelTourists;
        UILabel labelPopulation;
        UILabel labelIncome;
        UITabContainer buildingsTabContainer;
        WorldInfoPanel industryInfoPanel;
        WorldInfoPanel uniqueFactoryInfoPanel;

        public Statistics(ITimeInfo timeInfo, ILocalizationProvider localizationProvider) {
            this.timeInfo = timeInfo ?? throw new ArgumentNullException(nameof(timeInfo));
            this.localizationProvider = localizationProvider ?? throw new ArgumentNullException(nameof(localizationProvider));

            customLocale = new Locale();
        }

        public bool Initialize() {
            if (mainLocale != null) return true;

            try {
                var field = typeof(LocaleManager).GetField("m_Locale", BindingFlags.Instance | BindingFlags.NonPublic);
                mainLocale = field.GetValue(LocaleManager.instance) as Locale;
            } catch (Exception ex) {
                Log.Warning("The 'Rush Hour' mod could not obtain the locale field of the LocaleManager, error message: " + ex);
                return false;
            }

            cityInfoPanelTourists = GameObject
                .Find(CityInfoPanelName)?
                .GetComponent<CityInfoPanel>()?
                .Find<UIPanel>(TouristsPanelName)?
                .Find<UILabel>(TouristsLabelName);

            if (cityInfoPanelTourists == null) {
                Log.Warning("The 'Rush Hour' mod could not obtain the CityInfoPanel.Tourists.Label object");
            }

            districtInfoPanelTourists = GameObject
                .Find(DistrictInfoPanelName)?
                .GetComponent<DistrictWorldInfoPanel>()?
                .Find<UIPanel>(TouristsPanelName)?
                .Find<UILabel>(TouristsLabelName);

            if (districtInfoPanelTourists == null) {
                Log.Warning("The 'Rush Hour' mod could not obtain the DistrictWorldInfoPanel.Tourists.Label object");
            }

            industryInfoPanel = GameObject
                .Find(IndustryInfoPanelName)?
                .GetComponent<IndustryWorldInfoPanel>();

            if (industryInfoPanel == null) {
                Log.Warning("The 'Rush Hour' mod could not obtain the IndustryWorldInfoPanel object");
            }

            uniqueFactoryInfoPanel = GameObject
                .Find(UniqueFactoryInfoPanelName)?
                .GetComponent<UniqueFactoryWorldInfoPanel>();

            if (uniqueFactoryInfoPanel == null) {
                Log.Warning("The 'Rush Hour' mod could not obtain the UniqueFactoryWorldInfoPanel object");
            }

            var infoPanel = UIView.Find<UIPanel>(InfoPanelName);
            if (infoPanel == null) {
                Log.Warning("The 'Rush Hour' mod could not obtain the InfoPanel object");
            } else {
                labelPopulation = infoPanel.Find<UILabel>(CitizensChangeLabelName);
                if (labelPopulation == null) {
                    Log.Warning("The 'Rush Hour' mod could not obtain the ProjectedChange object");
                }

                labelIncome = infoPanel.Find<UILabel>(IncomeLabelName);
                if (labelIncome == null) {
                    Log.Warning("The 'Rush Hour' mod could not obtain the ProjectedIncome object");
                }
            }

            buildingsTabContainer = UIView.Find<UITabContainer>(BuildingsButtonsContainer);
            if (buildingsTabContainer == null) {
                Log.Warning("The 'Rush Hour' mod could not obtain the TSContainer object");
            }

            LocaleManager.eventLocaleChanged += LocaleChanged;
            return true;
        }

        public void Close() {
            LocaleManager.eventLocaleChanged -= LocaleChanged;
            mainLocale = null;
            cityInfoPanelTourists = null;
            districtInfoPanelTourists = null;
            labelIncome = null;
            labelPopulation = null;
            buildingsTabContainer = null;
            industryInfoPanel = null;
            uniqueFactoryInfoPanel = null;
        }

        public void RefreshUnits() {
            if (mainLocale == null) return;

            var unit = TimeSpan.FromHours(VanillaFramesPerWeek * timeInfo.HoursPerFrame);

            double minutes = Math.Round(unit.TotalMinutes);
            if (minutes >= 30d) {
                minutes = Math.Round(minutes / 10d) * 10d;
            } else if (minutes >= 10d) {
                minutes = Math.Round(minutes / 5d) * 5d;
            }

            string displayUnit = $"{minutes:F0} {localizationProvider.Translate(TranslationKeys.Minutes)}";
            if (RefreshUnits(displayUnit)) {
                RefreshUI();
            }
        }

        static void RefreshToolTips(Component panel) {
            if (panel == null) return;

            var components = panel
                .GetComponentsInChildren<UIComponent>()?
                .Where(c => !string.IsNullOrEmpty(c.tooltipLocaleID));

            if (components == null) return;

            foreach (var component in components.Where(c => c is UISprite || c is UITextComponent)) {
                component.tooltip = Locale.Get(component.tooltipLocaleID);
            }
        }

        bool RefreshUnits(string displayUnit) {
            customLocale.Reset();

            var overridden = localizationProvider.GetOverriddenTranslations(OverrddenTranslationType);
            if (overridden == null || overridden.Count == 0) return false;

            foreach (var value in overridden) {
                string translated = value.Value.Replace(UnitPlaceholder, displayUnit);
                customLocale.AddLocalizedString(new Locale.Key { m_Identifier = value.Key }, translated);
            }

            mainLocale.Merge(null, customLocale);
            return true;
        }

        void RefreshUI() {
            if (labelIncome != null) {
                labelIncome.tooltip = Locale.Get(labelIncome.tooltipLocaleID);
            }

            if (labelPopulation != null) {
                labelPopulation.tooltip = Locale.Get(labelPopulation.tooltipLocaleID);
            }

            if (cityInfoPanelTourists != null) {
                cityInfoPanelTourists.text = Locale.Get(cityInfoPanelTourists.localeID);
            }

            if (districtInfoPanelTourists != null) {
                districtInfoPanelTourists.text = Locale.Get(districtInfoPanelTourists.localeID);
            }

            RefreshToolTips(ToolsModifierControl.economyPanel);
            RefreshToolTips(industryInfoPanel);
            RefreshToolTips(uniqueFactoryInfoPanel);
            RefreshBuildingsButtons();
        }

        void RefreshBuildingsButtons() {
            if (buildingsTabContainer == null) return;

            var items = buildingsTabContainer.GetComponentsInChildren<UIButton>()?
                .Select(b => new { Info = b.objectUserData as PrefabInfo, Button = b })
                .Where(i => i.Info is BuildingInfo || i.Info is NetInfo);

            if (items == null) return;

            foreach (var item in items) {
                item.Button.tooltip = item.Info.GetLocalizedTooltip();
            }
        }

        void LocaleChanged() => RefreshUnits();
    }
}

namespace RealTime.GameConnection.Patches {
    using ColossalFramework.UI;
    using ColossalFramework;
    using SkyTools.Patching;
    using SkyTools.Tools;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Reflection;
    using System;
    using UnityEngine;
    using static ColossalFramework.UI.UIGraph;

    static class UIGraphPatch {
        const int MinRangeInDays = 7;
        const int MinPointsCount = 32;
        const float GridIntervalX = 768f;
        static CultureInfo currentCulture = CultureInfo.CurrentCulture;

        public static IPatch MinDataPoints { get; } = new UIGraph_GetMinDataPoints();

        public static IPatch VisibleEndTime { get; } = new UIGraph_GetVisibleEndTime();

        public static IPatch BuildLabels { get; } = new UIGraph_BuildLabels();

        public static void Translate(CultureInfo cultureInfo)
            => currentCulture = cultureInfo ?? throw new ArgumentNullException(nameof(cultureInfo));

        static int GetMinDataPoints(List<CurveSettings> curves, DateTime startTime, DateTime endTime) {
            if (curves.Count >= 1 && startTime != endTime && curves[curves.Count - 1].data.Length >= 2) {
                long minRange = startTime.AddDays(MinRangeInDays).Ticks - startTime.Ticks;
                long ticksPerPoint = (endTime.Ticks - startTime.Ticks) / (curves[curves.Count - 1].data.Length - 1);
                int result = Mathf.CeilToInt((float)minRange / ticksPerPoint);
                return Math.Max(MinPointsCount, result);
            }

            return MinPointsCount;
        }

        static DateTime GetVisibleEndTime(List<CurveSettings> curves, DateTime startTime, DateTime endTime) {
            if (curves.Count >= 1 && startTime != endTime && curves[curves.Count - 1].data.Length >= 2) {
                int minPointsCount = GetMinDataPoints(curves, startTime, endTime);
                int pointsCount = Math.Max(minPointsCount, curves[curves.Count - 1].data.Length);
                long ticksPerPoint = (endTime.Ticks - startTime.Ticks) / (curves[curves.Count - 1].data.Length - 1);
                return new DateTime(startTime.Ticks + (pointsCount - 1) * ticksPerPoint);
            }

            return new DateTime(1, 1, 1);
        }

        sealed class UIGraph_GetMinDataPoints : PatchBase {
            protected override MethodInfo GetMethod() =>
                typeof(UIGraph).GetMethod(
                    "GetMinDataPoints",
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new Type[0],
                    new ParameterModifier[0]);

            static bool Prefix(List<CurveSettings> ___m_Curves, DateTime ___m_StartTime, DateTime ___m_EndTime, ref int __result) {
                __result = GetMinDataPoints(___m_Curves, ___m_StartTime, ___m_EndTime);
                return false;
            }
        }

        sealed class UIGraph_GetVisibleEndTime : PatchBase {
            protected override MethodInfo GetMethod() =>
                typeof(UIGraph).GetMethod(
                    "GetVisibleEndTime",
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new Type[0],
                    new ParameterModifier[0]);

            static bool Prefix(List<CurveSettings> ___m_Curves, DateTime ___m_StartTime, DateTime ___m_EndTime, ref DateTime __result) {
                __result = GetVisibleEndTime(___m_Curves, ___m_StartTime, ___m_EndTime);
                return false;
            }
        }

        sealed class UIGraph_BuildLabels : PatchBase {
            static PixelsToUnitsDelegate pixelsToUnits;
            static AddSolidQuadDelegate addSolidQuad;

            public UIGraph_BuildLabels() {
                try {
                    pixelsToUnits = FastDelegateFactory.Create<PixelsToUnitsDelegate>(typeof(UIComponent), "PixelsToUnits", instanceMethod: true);
                    addSolidQuad = FastDelegateFactory.Create<AddSolidQuadDelegate>(typeof(UIGraph), "AddSolidQuad", instanceMethod: true);
                } catch (Exception ex) {
                    Log.Error("The 'Rush Hour' mod failed to create delegates for the UIGraph. Error message: " + ex);
                }
            }

            delegate float PixelsToUnitsDelegate(UIComponent instance);

            delegate void AddSolidQuadDelegate(
                UIGraph instance,
                Vector2 corner1,
                Vector2 corner2,
                Color32 col,
                PoolList<Vector3> vertices,
                PoolList<int> indices,
                PoolList<Vector2> uvs,
                PoolList<Color32> colors);

            protected override MethodInfo GetMethod() {
                if (pixelsToUnits == null || addSolidQuad == null) {
                    return null;
                } else {
                    return typeof(UIGraph).GetMethod(
                        "BuildLabels",
                        BindingFlags.Instance | BindingFlags.NonPublic,
                        null,
                        new[] { typeof(PoolList<Vector3>), typeof(PoolList<int>), typeof(PoolList<Vector2>), typeof(PoolList<Color32>) },
                        new ParameterModifier[0]);
                }
            }

            static void Postfix(
                UIGraph __instance,
                List<CurveSettings> ___m_Curves,
                Rect ___m_GraphRect,
                PoolList<UIRenderData> ___m_RenderData,
                PoolList<Vector3> vertices,
                PoolList<int> indices,
                PoolList<Vector2> uvs,
                PoolList<Color32> colors) {
                if (___m_Curves.Count == 0) return;

                float units = pixelsToUnits(__instance);
                var maxSize = new Vector2(__instance.size.x, __instance.size.y);
                var center = __instance.pivot.TransformToCenter(__instance.size, __instance.arbitraryPivotOffset) * units;
                Vector3 size = units * __instance.size;
                float aspectRatio = __instance.size.x / __instance.size.y;

                using (var uiFontRenderer = __instance.font.ObtainRenderer()) {
                    float xmin = units * __instance.width * (-0.5f + ___m_GraphRect.xMin);
                    float xmax = units * __instance.width * (-0.5f + ___m_GraphRect.xMax);
                    float minInterval = GridIntervalX * units;

                    float startTicks = __instance.StartTime.Ticks;
                    var visibleEndTime = GetVisibleEndTime(___m_Curves, __instance.StartTime, __instance.EndTime);
                    float endTicks = visibleEndTime.Ticks;

                    float minRangeTicks = __instance.StartTime.AddDays(MinRangeInDays).Ticks - __instance.StartTime.Ticks;
                    float rangeTicks = __instance.EndTime.Ticks - __instance.StartTime.Ticks;
                    float timeScale = minRangeTicks / rangeTicks;

                    float scaledX = Mathf.Lerp(xmin, xmax, timeScale) - xmin;
                    var step = scaledX <= 0.0001f ? TimeSpan.FromDays(10000) : TimeSpan.FromDays(minInterval / scaledX);

                    var textRenderData = ___m_RenderData.Count > 1 ? ___m_RenderData[1] : null;

                    for (var current = __instance.StartTime.AddDays(1); current <= visibleEndTime; current += step) {
                        float currentTicks = current.Ticks;
                        float x = Mathf.Lerp(xmin, xmax, (currentTicks - startTicks) / (endTicks - startTicks));
                        string text = current.ToString("M", currentCulture);
                        uiFontRenderer.textScale = 1f;
                        uiFontRenderer.vectorOffset = new Vector3(x, __instance.height * units * -0.95f, 0f);
                        uiFontRenderer.pixelRatio = units;
                        uiFontRenderer.maxSize = maxSize;
                        uiFontRenderer.textAlign = UIHorizontalAlignment.Center;
                        uiFontRenderer.defaultColor = __instance.TextColor;
                        uiFontRenderer.Render(text, textRenderData);
                        float val = Mathf.Lerp(-0.5f + ___m_GraphRect.xMin, -0.5f + ___m_GraphRect.xMax, (currentTicks - startTicks) / (endTicks - startTicks));
                        var corner1 = new Vector2(val - units * __instance.HelpAxesWidth * aspectRatio, -0.5f + ___m_GraphRect.yMin);
                        var corner2 = new Vector2(val + units * __instance.HelpAxesWidth * aspectRatio, corner1.y + ___m_GraphRect.height);
                        addSolidQuad(
                            __instance,
                            Vector3.Scale(corner1, size) + center,
                            Vector3.Scale(corner2, size) + center,
                            __instance.HelpAxesColor,
                            vertices,
                            indices,
                            uvs,
                            colors);
                    }
                }
            }
        }
    }
}
