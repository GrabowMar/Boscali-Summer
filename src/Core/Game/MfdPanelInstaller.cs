using System;
using System.Collections.Generic;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Core.Game
{
    internal sealed class MfdPanelInstaller
    {
        public delegate RectTransform BuildFn(RectTransform host, float height);

        private readonly string id;
        private readonly string tag;
        private readonly string rootName;
        private readonly bool preferLeft;
        private float nextAttempt;

        public MfdPanelInstaller(string id, string tag, string rootName, bool preferLeft)
        {
            this.id = id;
            this.tag = tag;
            this.rootName = rootName;
            this.preferLeft = preferLeft;
        }

        public bool Host;

        public bool Wrap;

        public bool Clamp = true;

        public bool Plate;

        public string ShortName;

        public BuildFn Builder;

        public bool PreferNative;

        public Action Installed;

        public ManualLogSource Log;
        public MFDScreen Screen;

        public Button Bezel;
        public GameObject Root;
        public bool Failed;
        private List<MFDScreen> boundScreens;
        private int boundSlot = -1;

        public bool Tick()
        {
            if (Failed) return false;
            if (Application.isBatchMode || !GameAccess.MfdAvailable) { Failed = true; return false; }
            if (Screen != null) return true;
            if (Time.unscaledTime < nextAttempt) return false;
            nextAttempt = Time.unscaledTime + 1f;
            Install();
            return false;
        }

        private static VirtualMFD sharedMfd;
        private static float nextScan;

        internal static VirtualMFD ResolveMfd(Canvas canvas = null)
        {
            if (sharedMfd != null) return sharedMfd;
            float now = Time.unscaledTime;
            if (now < nextScan) return null;
            nextScan = now + 1f;
            if (canvas == null)
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (map != null) canvas = map.maximizedMapCanvas;
            }
            VirtualMFD mfd = canvas != null ? canvas.GetComponentInChildren<VirtualMFD>(true) : null;
            if (mfd == null) mfd = UnityEngine.Object.FindObjectOfType<VirtualMFD>(true);
            return sharedMfd = mfd;
        }

        public void Install()
        {
            try
            {
                VirtualMFD mfd = ResolveMfd();
                if (mfd == null) return;

                List<Button> buttons;
                List<MFDScreen> screens;
                int slot;
                bool left;
                bool claimed = Host
                    ? MfdScreenHost.TryHost(id, preferLeft, mfd, out buttons, out screens, out slot, out left)
                    : MfdBezel.TryClaim(id, preferLeft, mfd, out buttons, out screens, out slot, out left);
                if (!claimed)
                {
                    Failed = true;
                    Log?.LogWarning(tag + " MFD unavailable: " + (Host ? "could not add a host button." : "no free bezel slot."));
                    return;
                }

                MFDScreen template = MfdBezel.FindTemplate(screens, PreferNative) ?? MfdBezel.FindTemplate(mfd, PreferNative);
                if (template == null)
                {
                    Release();
                    return;
                }

                Screen = Build(template, buttons[slot]);
                Bezel = buttons[slot];
                if (Screen == null)
                {
                    Reset();
                    Failed = true;
                    return;
                }

                boundScreens = screens;
                boundSlot = slot;
                if (!MfdBezel.Bind(mfd, buttons, screens, slot, left, Screen))
                {
                    Reset();
                    Failed = true;
                    Log?.LogWarning(tag + " MFD unavailable: bezel changed during installation.");
                    return;
                }

                Log?.LogInfo(tag + " MFD installed on " + (left ? "left" : "right") + " bezel slot " + (slot + 1) + ".");
                Installed?.Invoke();
            }
            catch (Exception e)
            {
                Reset();
                Failed = true;
                Log?.LogError(tag + " MFD install failed: " + e);
            }
        }

        public MFDScreen Build(MFDScreen template, Button bezel)
        {
            TextMeshProUGUI label = bezel != null ? bezel.GetComponentInChildren<TextMeshProUGUI>(true) : null;
            Image highlight = FindHighlight(bezel);
            if (label == null || highlight == null) return null;

            RectTransform rootRect = MakeRoot(template, rootName, Clamp, Plate, out GameObject root, out float height);
            Root = root;

            RectTransform host = rootRect;
            if (Wrap)
            {
                var wrapper = new GameObject("Content", typeof(RectTransform));
                host = (RectTransform)wrapper.transform;
                host.SetParent(rootRect, false);
                AvLay.Fill(host);
            }

            RectTransform display = Builder(host, height) ?? host;
            MFDScreen screen = root.AddComponent<MFDScreen>();
            screen.shortName = ShortName ?? id;
            screen.displayPanel = display.gameObject;
            screen.aircraftOnly = false;
            screen.label = label;
            screen.highlight = highlight;
            return screen;
        }

        public void Reset()
        {
            Release();
            if (boundScreens != null && boundSlot >= 0 && boundSlot < boundScreens.Count && boundScreens[boundSlot] == Screen)
                boundScreens[boundSlot] = null;
            boundScreens = null;
            boundSlot = -1;
            if (Root != null)
            {
                Root.SetActive(false);
                UnityEngine.Object.Destroy(Root);
            }
            Root = null;
            Screen = null;
            Bezel = null;
            Failed = false;
            nextAttempt = 0f;
        }

        private void Release()
        {
            if (Host) MfdScreenHost.Release(id);
            else MfdBezel.Release(id);
        }

        public static RectTransform MakeRoot(
            MFDScreen template, string name, bool clamp, bool plate,
            out GameObject root, out float height)
        {
            root = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)root.transform;
            rect.SetParent(template.transform.parent, false);

            var templateRect = (RectTransform)template.transform;
            rect.anchorMin = templateRect.anchorMin;
            rect.anchorMax = templateRect.anchorMax;
            rect.pivot = templateRect.pivot;
            rect.localScale = templateRect.localScale;

            height = AvLay.BayHeight(templateRect);
            rect.sizeDelta = new Vector2(AvTokens.PanelWidth, height);
            if (clamp) AvLay.ClampIntoCanvas(rect);

            if (plate)
            {
                Image blocker = root.AddComponent<Image>();
                blocker.color = Color.clear;
                blocker.raycastTarget = true;
            }
            return rect;
        }

        public static Image FindHighlight(Button button)
        {
            if (button == null) return null;
            Image[] images = button.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < images.Length; i++)
                if (images[i] != null && images[i].gameObject != button.gameObject) return images[i];
            return button.GetComponent<Image>();
        }
    }
}
