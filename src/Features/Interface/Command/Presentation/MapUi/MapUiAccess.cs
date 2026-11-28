using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Ui.Fui;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class MapUiAccess
    {
        private static readonly FieldInfo Speed = AccessTools.Field(typeof(VirtualMFD), "speed");
        private static readonly FieldInfo Airbase = AccessTools.Field(typeof(GameplayUI), "selectAirbasePanel");
        private static readonly FieldInfo Spectator = AccessTools.Field(typeof(GameplayUI), "spectatorPanel");
        public static bool MfdAvailable => GameAccess.MfdAvailable;
        public static bool MfdFooterAvailable => Speed != null && Airbase != null && Spectator != null;
        public static List<Button> GetLeftButtons(VirtualMFD mfd) => GameAccess.GetLeftMfdButtons(mfd);
        public static List<Button> GetRightButtons(VirtualMFD mfd) => GameAccess.GetRightMfdButtons(mfd);
        public static List<MFDScreen> GetLeftScreens(VirtualMFD mfd) => GameAccess.GetLeftMfdScreens(mfd);
        public static List<MFDScreen> GetRightScreens(VirtualMFD mfd) => GameAccess.GetRightMfdScreens(mfd);
        public static RectTransform GetMfdTopInstruments(VirtualMFD mfd)
        {
            var speed = Speed?.GetValue(mfd) as TMP_Text;
            return speed != null ? speed.transform.parent as RectTransform : null;
        }

        public static bool TryPosition(Unit unit, FactionHQ hq, out Vector3 position, FactionHQ owner = null)
        {
            GlobalPosition? at = hq == null || (owner != null ? owner : unit.NetworkHQ) == hq ? unit.GlobalPosition() : hq.GetKnownPosition(unit);
            position = at.HasValue ? at.Value.AsVector3() : default;
            return at.HasValue && float.IsFinite(position.x) && float.IsFinite(position.z);
        }

        public static void AttachInk(RectTransform rect, DynamicMap map)
        {
            Transform image = map.mapImage.transform;
            rect.SetParent(image, false);
            AvLay.Fill(rect);
            rect.localPosition = Vector3.zero;
            rect.SetSiblingIndex(image.childCount > 1 ? 1 : 0);
        }
        public static GameObject GetSelectAirbasePanel(GameplayUI ui) => ui == null ? null : Airbase?.GetValue(ui) as GameObject;
        public static GameObject GetSpectatorPanel(GameplayUI ui) => ui == null ? null : Spectator?.GetValue(ui) as GameObject;

        private static readonly FieldInfo Message = AccessTools.Field(typeof(MessageUI), "messageText");
        private static readonly FieldInfo KillFeed = AccessTools.Field(typeof(MessageUI), "killFeedText");
        private static TextMeshProUGUI feedMessage, feedKill;
        private static bool feedHidden, messageWas, killWas;

        public static void HideNativeFeed()
        {
            MessageUI ui = SceneSingleton<MessageUI>.i;
            TextMeshProUGUI message = ui == null ? null : Message?.GetValue(ui) as TextMeshProUGUI;
            TextMeshProUGUI kill = ui == null ? null : KillFeed?.GetValue(ui) as TextMeshProUGUI;
            if (feedHidden && (message != feedMessage || kill != feedKill)) RestoreNativeFeed();
            if (!feedHidden)
            {
                feedMessage = message; feedKill = kill;
                messageWas = message != null && message.enabled;
                killWas = kill != null && kill.enabled;
                feedHidden = true;
            }
            if (message != null) message.enabled = false;
            if (kill != null) kill.enabled = false;
        }

        public static void RestoreNativeFeed()
        {
            if (!feedHidden) return;
            if (feedMessage != null) feedMessage.enabled = messageWas;
            if (feedKill != null) feedKill.enabled = killWas;
            feedMessage = feedKill = null;
            feedHidden = false;
        }
    }
}
