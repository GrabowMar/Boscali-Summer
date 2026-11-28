using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class NativeCues
    {
        private static readonly AccessTools.FieldRef<AircraftActionsReport, TextMeshProUGUI> ActionTextRef = FieldRefs.OrNull<AircraftActionsReport, TextMeshProUGUI>("actionsText");
        private static readonly AccessTools.FieldRef<AircraftActionsReport, Image> ActionBackgroundRef = FieldRefs.OrNull<AircraftActionsReport, Image>("background");
        private static readonly AccessTools.FieldRef<KillDisplay, TextMeshProUGUI> ScoreTextRef = FieldRefs.OrNull<KillDisplay, TextMeshProUGUI>("killText");

        private sealed class Box
        {
            public TMP_Text Text;
            public GameObject Root;
            public CanvasGroup[] Groups = new CanvasGroup[0];
            public bool[] Owned = new bool[0];
            public float[] Alpha = new float[0];
        }

        private readonly Box[] boxes = new Box[4];

        public bool Complete
        {
            get
            {
                for (int i = 0; i < boxes.Length; i++) if (!Held((CueSource)i)) return false;
                return true;
            }
        }

        public bool Held(CueSource source)
        {
            Box box = boxes[(int)source];
            if (box == null || box.Groups.Length == 0 || (box.Text == null && box.Root == null)) return false;
            for (int i = 0; i < box.Groups.Length; i++) if (box.Groups[i] == null) return false;
            return true;
        }

        public bool Showing(CueSource source)
        {
            Box box = boxes[(int)source];
            if (box == null) return false;
            if (box.Text != null) return box.Text.isActiveAndEnabled && box.Text.text.Length > 0;
            return box.Root != null && box.Root.activeInHierarchy;
        }

        public void Find()
        {
            if (!Held(CueSource.Action))
            {
                AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
                TextMeshProUGUI text = NativeRefs.Get(ActionTextRef, report);
                Image background = NativeRefs.Get(ActionBackgroundRef, report);
                if (text != null) Adopt(CueSource.Action, text, null, background != null ? background.gameObject : null, text.gameObject);
            }
            if (!Held(CueSource.Reserve))
            {
                ReserveReport reserve = SceneSingleton<ReserveReport>.i;
                if (reserve != null) Adopt(CueSource.Reserve, null, reserve.gameObject, reserve.gameObject);
            }
            if (!Held(CueSource.Allocation))
            {
                AllocationDisplay allocation = SceneSingleton<AllocationDisplay>.i;
                if (allocation != null) Adopt(CueSource.Allocation, null, allocation.gameObject, allocation.gameObject);
            }
            if (!Held(CueSource.Score))
            {
                TextMeshProUGUI score = NativeRefs.Get(ScoreTextRef, SceneSingleton<KillDisplay>.i);
                if (score != null) Adopt(CueSource.Score, score, null, score.gameObject);
            }
        }

        public void Adopt(CueSource source, TMP_Text text, GameObject root, params GameObject[] hide)
        {
            Release(source);
            var box = new Box { Text = text, Root = root };
            int n = 0;
            for (int i = 0; i < hide.Length; i++) if (hide[i] != null && System.Array.IndexOf(hide, hide[i]) == i) n++;
            box.Groups = new CanvasGroup[n];
            box.Owned = new bool[n];
            box.Alpha = new float[n];
            int at = 0;
            for (int i = 0; i < hide.Length; i++)
            {
                if (hide[i] == null || System.Array.IndexOf(hide, hide[i]) != i) continue;
                CanvasGroup group = hide[i].GetComponent<CanvasGroup>();
                bool owned = group == null;
                if (owned) group = hide[i].AddComponent<CanvasGroup>();
                box.Groups[at] = group;
                box.Owned[at] = owned;
                box.Alpha[at] = owned || group == null ? 1f : group.alpha;
                at++;
            }
            boxes[(int)source] = box;
        }

        public void Hide(CueSource source, bool hide)
        {
            Box box = boxes[(int)source];
            if (box == null) return;
            for (int i = 0; i < box.Groups.Length; i++)
            {
                CanvasGroup group = box.Groups[i];
                if (group == null) continue;
                float alpha = hide ? 0f : box.Alpha[i];
                if (group.alpha != alpha) group.alpha = alpha;
            }
        }

        private void Release(CueSource source)
        {
            Box box = boxes[(int)source];
            boxes[(int)source] = null;
            if (box == null) return;
            for (int i = 0; i < box.Groups.Length; i++)
            {
                if (box.Groups[i] == null) continue;
                box.Groups[i].alpha = box.Alpha[i];
                if (box.Owned[i]) Object.Destroy(box.Groups[i]);
            }
        }

        public void Dispose()
        {
            for (int i = 0; i < boxes.Length; i++) Release((CueSource)i);
        }
    }
}
