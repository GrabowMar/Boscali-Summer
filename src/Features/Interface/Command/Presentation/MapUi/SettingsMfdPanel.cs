using System;
using System.Collections.Generic;
using BepInEx.Logging;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal sealed partial class SettingsMfdPanel : MonoBehaviour, ISceneService
    {
        private const int CPanels = 0, CMap = 1, CHud = 2, CVisuals = 3, CPerf = 4, CCompat = 5;
        private const int SRules = 0;

        private static bool lastServerMode;

        private CommandSettings settings;
        private ComMapOverlay overlay;
        private ManualLogSource logger;
        private HostSettingsBoard hostSettings;
        private ClientSettingsBoard clientSettings;
        private GameObject root;
        private GameObject surface;
        private MFDScreen screen;
        private AvConsole con;
        private AvConsole clientCon;
        private AvConsole serverCon;
        private bool serverMode;
        private List<MFDScreen> boundScreens;
        private int boundSlot = -1;
        private bool claimed;
        private bool failed;
        private float nextTick;
        private string actionEcho;
        private float actionEchoUntil;
        private bool appearancePending;
        private bool overlayPending;
        private bool layoutPending;
        private bool tickerPending;

        public void Configure(CommandSettings config, ManualLogSource log, ComMapOverlay mapOverlay = null,
            HostSettingsBoard hostSettingsBoard = null, ClientSettingsBoard clientSettingsBoard = null)
        {
            settings = config;
            overlay = mapOverlay;
            logger = log;
            hostSettings = hostSettingsBoard;
            clientSettings = clientSettingsBoard;
            MfdMapDeck.Configure(config);
            ApplyDisplayEffects();
            if (configFile != null) configFile.SettingChanged -= OnSettingChanged;
            configFile = config.ExpandedMapUi.ConfigFile;
            configFile.SettingChanged += OnSettingChanged;
        }

        private ConfigFile configFile;

        private void OnSettingChanged(object sender, SettingChangedEventArgs args)
        {
            string section = args.ChangedSetting.Definition.Section;
            if (section != "Command") return;
            switch (args.ChangedSetting.Definition.Key)
            {
                case "ExpandedMapUi": layoutPending = true; break;
                case "GridRefreshInterval": overlayPending = true; break;
                case "NewsTicker": tickerPending = true; break;
                case "NewsTickerSpeed": break;
                default: appearancePending = true; break;
            }
        }

        private void Update()
        {
            if (settings == null || failed || Application.isBatchMode || Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + (screen == null ? 1f : 0.25f);
            ApplyPending();
            if (screen == null)
            {
                if (claimed) ReleaseClaim();
                VirtualMFD mfd = MapMfdLookup.Resolve(SceneSingleton<DynamicMap>.i?.maximizedMapCanvas);
                if (mfd == null) return;
                try { Install(mfd); }
                catch (Exception error)
                {
                    ResetForScene();
                    failed = true;
                    logger?.LogWarning("SET panel installation failed: " + error);
                }
            }
            bool mapOpen = DynamicMap.mapMaximized &&
                SceneSingleton<DynamicMap>.i?.maximizedMapCanvas?.isActiveAndEnabled == true;
            bool visible = screen != null && screen.isActive && mapOpen;
            if (!visible && maintenanceAction != MaintenanceAction.None) CancelMaintenance();

            if (surface != null && surface.activeSelf != visible) surface.SetActive(visible);
        }

        private static bool HostAuthority() => GameAccess.IsServer();

        private static string AmbientStatus(bool server)
        {
            if (server)
                return HostAuthority()
                    ? "Host controls are saved automatically."
                    : "Locked. These are the host's values for this server.";
            return "Changes apply now and are saved automatically.";
        }

        private void Install(VirtualMFD mfd)
        {
            if (claimed) return;
            if (!MfdBezel.TryClaim(MfdSlots.Set, preferLeft: false, mfd,
                    out var buttons, out var screens, out int slot, out bool left)) return;
            claimed = true;

            var template = MfdBezel.FindTemplate(screens) ?? MfdBezel.FindTemplate(mfd);
            if (template == null)
            {
                MfdBezel.Release(MfdSlots.Set);
                claimed = false;
                return;
            }

            var bezel = buttons[slot];
            var label = bezel.GetComponentInChildren<TextMeshProUGUI>(true);
            var highlight = MfdPanelInstaller.FindHighlight(bezel);
            if (label == null || highlight == null)
                throw new InvalidOperationException("SET bezel label or highlight is missing.");

            RectTransform rect = MfdPanelInstaller.MakeRoot(template, "BoscaliSummer.SET", true, false, out root, out float height);

            var content = new GameObject("Content", typeof(RectTransform));
            content.transform.SetParent(rect, false);
            var body = (RectTransform)content.transform;
            AvLay.Fill(body);
            surface = content;

            BuildConsoles(body, height);

            screen = root.AddComponent<MFDScreen>();
            screen.shortName = MfdSlots.Set;
            screen.displayPanel = content;
            screen.aircraftOnly = false;
            screen.label = label;
            screen.highlight = highlight;
            boundScreens = screens;
            boundSlot = slot;
            if (!MfdBezel.Bind(mfd, buttons, screens, slot, left, screen))
                throw new InvalidOperationException("SET bezel changed before binding.");

            if (DynamicMap.mapMaximized)
            {
                var dynMap = SceneSingleton<DynamicMap>.i;
                if (dynMap != null) MfdRailPatch.OnStructureChanged(dynMap);
            }

            MfdMapDeck.ApplyAppearance(settings);
            logger?.LogInfo("SET MFD installed on " + (left ? "left" : "right") + " bezel slot " + (slot + 1) + ".");
        }

        private void RefreshChrome(AvConsole c, ModeSwitch mode, bool server)
        {
            AvUiSound.Volume = settings.UiSoundVolume.Value;
            mode.Set(serverMode, HostAuthority());
            string echo = Time.unscaledTime < actionEchoUntil ? actionEcho : null;
            c.Footer.Set(echo ?? AmbientStatus(server), echo != null ? AvState.Info : AvState.Inert);
        }

        private void Echo(string text)
        {
            actionEcho = text;
            actionEchoUntil = Time.unscaledTime + 1.6f;
        }

        private void ApplyDisplayEffects()
        {
            AvDisplayGlass.Configure(settings.DisplayEffects.Value, settings.DisplayGlass.Value,
                settings.DisplayAutoLight.Value, settings.DisplayScanlines.Value,
                settings.DisplayVignette.Value);
        }

        private void ApplyPending()
        {
            if (appearancePending || layoutPending) ApplyDisplayEffects();
            if (layoutPending) MfdRailPatch.Reconcile();
            if (appearancePending || layoutPending) MfdMapDeck.ApplyAppearance(settings);
            if (overlayPending) overlay?.SyncSettings();
            if (tickerPending)
            {
                var map = SceneSingleton<DynamicMap>.i;
                if (DynamicMap.mapMaximized && map != null &&
                    MfdLayout.TryResolve(map.maximizedMapCanvas, out var columns))
                    MfdNewsTicker.Ensure(map.maximizedMapCanvas, columns, settings);
            }
            appearancePending = overlayPending = layoutPending = tickerPending = false;
        }

        private void Changed() => ApplyPending();

        private SetToggleBar ToggleCell(AvFlow flow, int page, string title, string help, Func<bool> get,
            Action<bool> set, Func<bool> enabled = null, Func<string> reason = null)
        {
            SetToggleBar bar = null;
            bar = flow.Add(new SetToggleBar(flow.Content, title, get, v =>
            {
                if (enabled != null && !enabled()) return;
                set(v);
                Echo(title + " — " + (get() ? "ON" : "OFF"));
                Changed();
            }));
            void RefreshBar()
            {
                bool avail = enabled == null || enabled();
                bar.Interactable = avail;
                bar.Help = avail ? help : (reason != null ? reason() : help);
                bar.Refresh();
            }
            RefreshBar();
            flow.Ticker.Add(page, AvTickRate.Slow, RefreshBar);
            return bar;
        }

        private SetRingCell Ring(AvFlow flow, SetRingRow row, int page, string title, Func<string> get, Func<float> level01,
            Action<int> change, Func<bool> decrease, Func<bool> increase, string help, Func<bool> enabled = null,
            Func<string> reason = null, Func<string> ringText = null)
        {
            SetRingCell cell = null;
            void Refresh()
            {
                bool avail = enabled == null || enabled();
                string text = get();
                string why = avail ? help : (reason != null ? reason() : help);
                cell.Bind(ringText != null ? ringText() : text, level01(), avail, decrease(), increase(),
                    avail ? help + " Now " + text + "." : why,
                    avail ? help + " Decrease. Now " + text + "." : why,
                    avail ? help + " Increase. Now " + text + "." : why);
            }
            void Nudge(int d)
            {
                if ((enabled != null && !enabled()) || !(d < 0 ? decrease() : increase())) return;
                change(d);
                Echo(title + " — " + get());
                Changed();
                Refresh();
            }
            cell = new SetRingCell(flow.Content, title, () => Nudge(-1), () => Nudge(1));
            row.Add(cell);
            Refresh();
            flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
            return cell;
        }

        private SetRingCell EntryRing(AvFlow flow, SetRingRow row, int page, string title, ConfigEntry<float> entry,
            float min, float max, float step, Func<float, string> text, string help, Func<bool> enabled = null, Func<string> reason = null) =>
            Ring(flow, row, page, title, () => text(entry.Value), () => Mathf.Clamp01((entry.Value - min) / (max - min)),
                d => entry.Value = Mathf.Clamp(Mathf.Round((entry.Value + d * step) * 100f) / 100f, min, max),
                () => entry.Value > min + .001f, () => entry.Value < max - .001f, help, enabled, reason);

        private SetRingCell PercentRing(AvFlow flow, SetRingRow row, int page, string title, ConfigEntry<float> entry,
            float min, float max, float step, string help, Func<bool> enabled = null, Func<string> reason = null) =>
            EntryRing(flow, row, page, title, entry, min, max, step, v => AvNum.Percent(v), help, enabled, reason);

        private AvRow Stepper(AvFlow flow, int page, string title, Func<string> get, Action<int> change,
            Func<bool> decrease, Func<bool> increase, string help, Func<bool> enabled = null,
            Func<string> reason = null, bool readOnlyValue = false)
        {
            var row = new AvRow(flow.Content);
            AvControl minus = row.AddTrailing(new AvControl.Spec("", () =>
            {
                if ((enabled != null && !enabled()) || !decrease()) return;
                change(-1);
                Echo(title + " — " + get());
                Changed();
            }, AvButtonStyle.Quiet, AvIcon.Minus));
            AvControl plus = row.AddTrailing(new AvControl.Spec("", () =>
            {
                if ((enabled != null && !enabled()) || !increase()) return;
                change(1);
                Echo(title + " — " + get());
                Changed();
            }, AvButtonStyle.Quiet, AvIcon.Plus));
            void Refresh()
            {
                bool avail = enabled == null || enabled();
                minus.Interactable = avail && decrease();
                plus.Interactable = avail && increase();
                string text = avail || readOnlyValue ? get() : "--";
                string why = avail ? help : (reason != null ? reason() : help);
                minus.Help = avail ? help + " Previous / decrease. " + text : why;
                plus.Help = avail ? help + " Next / increase. " + text : why;
                row.Set(title, avail ? "" : why, text, AvState.Info);
            }
            flow.Add(row);
            Refresh();
            flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
            return row;
        }

        public void ResetForScene()
        {
            maintenanceAction = MaintenanceAction.None;
            maintenanceMessage = null;
            maintenanceState = AvState.Inert;
            refreshMaintenance = null;
            ReleaseClaim();
            if (root != null) Destroy(root);
            root = null;
            screen = null;
            failed = false;
            nextTick = 0f;
            actionEcho = null;
            actionEchoUntil = 0f;
            clientCon = null;
            serverCon = null;
            AvUiSound.Reset();
        }

        private void ReleaseClaim()
        {
            maintenanceAction = MaintenanceAction.None;
            refreshMaintenance = null;
            MfdBezel.Release(MfdSlots.Set);
            if (boundScreens != null && boundSlot >= 0 && boundSlot < boundScreens.Count &&
                ReferenceEquals(boundScreens[boundSlot], screen)) boundScreens[boundSlot] = null;
            boundScreens = null;
            boundSlot = -1;
            claimed = false;
            surface = null;
            con = null;
            clientCon = null;
            serverCon = null;
        }

        private void OnDestroy()
        {
            if (configFile != null) configFile.SettingChanged -= OnSettingChanged;
            ResetForScene();
        }
    }
}
