using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Runtime;
    /// <summary>
    /// Finds entries other mods add to the game's radial wheel so the interaction menu can list and trigger them, and runs the
    /// game's own wheel actions for its rows.
    /// </summary>
    internal static class ExternalRadialBridge
    {
        private static readonly List<RadialMenuAction> LiveActions = new List<RadialMenuAction>(16);
        private static readonly HashSet<RadialMenuAction> Seen = new HashSet<RadialMenuAction>();
        private static RadialMenuMain trackedMenu;
        private static RadialMenuAction[] baselineMain;
        private static bool menuSwapped;

        public static void Reset()
        {
            LiveActions.Clear();
            Seen.Clear();
            trackedMenu = null;
            baselineMain = null;
            menuSwapped = false;
        }

        public static bool ConsumeMenuSwap()
        {
            if (!menuSwapped) return false;
            menuSwapped = false;
            return true;
        }

        public static bool GearAllowedOnGround(Aircraft aircraft) =>
            aircraft != null && !aircraft.disabled && LiveActions.Count > 0;

        public static void ReadExternal(Aircraft aircraft, MenuWorld w)
        {
            LiveActions.Clear();
            w.ExternalActions.Clear();
            w.ExternalMenuSwapped = false;
            if (aircraft == null || aircraft.disabled) return;

            RadialMenuMain main = SceneSingleton<RadialMenuMain>.i;
            if (main == null) return;

            if (trackedMenu != main)
            {
                trackedMenu = main;
                baselineMain = main.actionsMain != null && main.actionsMain.Length > 0
                    ? (RadialMenuAction[])main.actionsMain.Clone()
                    : null;
            }

            RadialMenuAction[] currentMain = main.actionsMain;
            w.ExternalMenuSwapped = baselineMain != null && currentMain != null && !ArraysEqual(baselineMain, currentMain);

            Seen.Clear();
            ScanList(currentMain, aircraft, w, Seen);
            ScanList(main.actionsWeapons, aircraft, w, Seen);
            Seen.Clear();
        }

        public static bool TriggerExternal(int index, Aircraft aircraft)
        {
            if (aircraft == null || aircraft.disabled) return false;
            if (index < 0 || index >= LiveActions.Count) return false;
            RadialMenuAction action = LiveActions[index];
            if (action == null) return false;

            RadialMenuMain main = SceneSingleton<RadialMenuMain>.i;
            RadialMenuAction[] before = main != null ? main.actionsMain : null;
            try
            {
                action.TriggerAction(aircraft);
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("CockpitControls: external radial action failed (" + e.Message + ")");
                return false;
            }
            RadialMenuAction[] after = main != null ? main.actionsMain : null;
            if (before != null && after != null && !ReferenceEquals(before, after))
                menuSwapped = true;
            return true;
        }

        public static void ResetExternalMenu()
        {
            RadialMenuMain main = SceneSingleton<RadialMenuMain>.i;
            if (main == null || baselineMain == null) return;
            try
            {
                main.actionsMain = (RadialMenuAction[])baselineMain.Clone();
                main.SetupMain();
                menuSwapped = true;
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("CockpitControls: failed to reset external radial menu (" + e.Message + ")");
            }
        }

        public static bool TryTriggerVanilla(RadialMenuAction.ActionType type, Aircraft aircraft)
        {
            if (aircraft == null || aircraft.disabled) return false;
            RadialMenuAction found = FindVanilla(type);
            if (found == null) return false;
            try
            {
                found.TriggerAction(aircraft);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("CockpitControls: vanilla radial action '" + type + "' failed (" + e.Message + ")");
                return false;
            }
        }

        private static RadialMenuAction FindVanilla(RadialMenuAction.ActionType type)
        {
            RadialMenuAction hit = SearchVanilla(baselineMain, type);
            if (hit != null) return hit;
            RadialMenuMain main = SceneSingleton<RadialMenuMain>.i;
            return main != null ? SearchVanilla(main.actionsMain, type) : null;
        }

        private static RadialMenuAction SearchVanilla(RadialMenuAction[] list, RadialMenuAction.ActionType type)
        {
            if (list == null) return null;
            for (int i = 0; i < list.Length; i++)
            {
                RadialMenuAction action = list[i];
                if (action == null) continue;
                if (action.GetType() == typeof(RadialMenuAction) && action.GetActionType() == type)
                    return action;
            }
            return null;
        }

        private static void ScanList(RadialMenuAction[] list, Aircraft aircraft, MenuWorld w, HashSet<RadialMenuAction> seen)
        {
            if (list == null) return;
            for (int i = 0; i < list.Length; i++)
            {
                RadialMenuAction action = list[i];
                if (action == null || !seen.Add(action)) continue;
                if (IsBuiltinVanilla(action)) continue;
                if (!SafeAllowed(action, aircraft)) continue;

                int idx = LiveActions.Count;
                LiveActions.Add(action);
                string label = !string.IsNullOrEmpty(action.DisplayName) ? action.DisplayName : action.name;
                string typeName = action.GetType().Name;
                string state = typeName.IndexOf("SwitchMenu", StringComparison.OrdinalIgnoreCase) >= 0 ? "OPEN SUB-WHEEL" : "";
                w.ExternalActions.Add(new WorldExternalAction
                {
                    Id = "ext_" + idx,
                    Label = label ?? "ACTION",
                    State = state,
                    Caution = action.Caution,
                    NativeIcon = action.iconSprite != null ? action.iconSprite : null,
                    Index = idx,
                });
            }
        }

        private static bool IsBuiltinVanilla(RadialMenuAction action)
        {
            if (action.GetType() != typeof(RadialMenuAction)) return false;
            switch (action.GetActionType())
            {
                case RadialMenuAction.ActionType.Eject:
                case RadialMenuAction.ActionType.Gear:
                case RadialMenuAction.ActionType.Radar:
                case RadialMenuAction.ActionType.FlightAssist:
                case RadialMenuAction.ActionType.AutoHover:
                case RadialMenuAction.ActionType.Engine:
                case RadialMenuAction.ActionType.Nightvis:
                case RadialMenuAction.ActionType.TurretAuto:
                case RadialMenuAction.ActionType.LinkGuns:
                case RadialMenuAction.ActionType.SelectWeapon:
                    return true;
                default:
                    return false;
            }
        }

        private static bool SafeAllowed(RadialMenuAction action, Aircraft aircraft)
        {
            try { return action.AllowedOnAircraft(aircraft); }
            catch (Exception ex) { ModLog.WarnOnce("Cockpit.ExternalRadial.Allowed", ex); return false; }
        }

        private static bool ArraysEqual(RadialMenuAction[] a, RadialMenuAction[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!ReferenceEquals(a[i], b[i])) return false;
            return true;
        }
    }
