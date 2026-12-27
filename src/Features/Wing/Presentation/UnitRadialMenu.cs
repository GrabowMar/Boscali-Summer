using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Avionics;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Presentation
{
    /// <summary>
    /// The small radial of a controlled unit, drawn like the cockpit radial: slate discs, quiet plates, the aimed entry lit and
    /// named in the hub. One ring, no submenus, only what the unit can do.
    /// </summary>
    internal sealed class UnitRadialMenu
    {
        private const float Orbit = 190f, DiscRadius = 30f, HubRadius = 50f, OpenSeconds = 0.07f, CloseSeconds = 0.09f;
        private const float PointerGain = 0.5f, DeadZone = 0.35f;

        private static readonly Rgba Slate = new Rgba(0.075f, 0.105f, 0.12f);
        private static readonly Color Paper = new Color(0.93f, 0.96f, 0.95f), PaperQuiet = new Color(0.93f, 0.96f, 0.95f, 0.6f);

        private readonly UnitMenuItem[] items = new UnitMenuItem[UnitMenu.MaxItems];
        private readonly string[] labels = new string[UnitMenu.MaxItems], states = new string[UnitMenu.MaxItems];
        private readonly AvIcon[] icons = new AvIcon[UnitMenu.MaxItems];
        private readonly float[] widths = new float[UnitMenu.MaxItems];
        private readonly TMP_Text[] iconTexts = new TMP_Text[UnitMenu.MaxItems];
        private readonly UnitHudTag[] labelTags = new UnitHudTag[UnitMenu.MaxItems], stateTags = new UnitHudTag[UnitMenu.MaxItems];
        private int count, aimed = -1;
        private Vector2 pointer;
        private float shown;
        private bool relabel;

        private AvHudHost host;
        private AvVector ink;
        private TMP_Text hubIcon;
        private UnitHudTag hubLabel;

        public bool IsOpen { get; private set; }

        public void Open(UnitHudSnapshot s, string nextUnit)
        {
            count = UnitMenu.Build(s, nextUnit != null, items);
            for (int i = 0; i < count; i++) Describe(i, s, nextUnit);
            pointer = Vector2.zero;
            aimed = -1;
            relabel = true;
            IsOpen = true;
            VisorSound.PlayMenu(AvUiCue.Engage);
        }

        public void Steer(Rewired.Player pad)
        {
            AvNavMath.ApplyRadialDeadzone(pad.GetAxis("Pan View"), -pad.GetAxis("Tilt View"), 0.16f, 1.35f, out float px, out float py);
            pointer = Vector2.ClampMagnitude(pointer + new Vector2(px, py) * PointerGain, 1f);
            AvNavMath.ApplyRadialDeadzone(pad.GetAxis("Radial Menu Horizontal"), -pad.GetAxis("Radial Menu Vertical"), DeadZone, 1.25f, out float sx, out float sy);
            var stick = new Vector2(sx, sy);
            if (stick.sqrMagnitude > 0.001f)
            {
                Aim(stick);
                return;
            }
            if (AvionicsInputDriver.PollAnyHat(out bool hL, out bool hR, out bool hU, out bool hD))
            {
                float hx = (hR ? 1f : 0f) - (hL ? 1f : 0f);
                float hy = (hD ? 1f : 0f) - (hU ? 1f : 0f);
                if (hx != 0f || hy != 0f) { Aim(new Vector2(hx, hy)); return; }
            }
            Aim(pointer);
        }

        public void Aim(Vector2 at)
        {
            int next = UnitMenu.Pick(at.x, at.y, count, DeadZone);
            if (next == aimed) return;
            aimed = next;
            if (next >= 0) VisorSound.PlayMenu(AvUiCue.Navigate);
        }

        /// <summary>Closes the menu; true with the entry that was aimed at.</summary>
        public bool Release(out UnitMenuItem item)
        {
            bool chosen = IsOpen && aimed >= 0;
            item = chosen ? items[aimed] : default;
            IsOpen = false;
            VisorSound.PlayMenu(chosen ? AvUiCue.Confirm : AvUiCue.Release);
            return chosen;
        }

        public void Cancel()
        {
            if (IsOpen) VisorSound.PlayMenu(AvUiCue.Release);
            IsOpen = false;
        }

        public void Dispose()
        {
            IsOpen = false;
            shown = 0f;
            if (host != null) host.Destroy();
            host = null;
        }

        private void Describe(int i, UnitHudSnapshot s, string nextUnit)
        {
            (labels[i], states[i], icons[i]) = items[i] switch
            {
                UnitMenuItem.View => (MfdStrings.UnitRadial.View, s.Camera.StationLabel, AvIcon.Camera),
                UnitMenuItem.Binoculars => (MfdStrings.UnitRadial.Binoculars, s.Camera.Mode == SurfaceCameraMode.Binoculars ? MfdStrings.UnitRadial.On : MfdStrings.UnitRadial.Off, AvIcon.Focus2),
                UnitMenuItem.NightVision => (MfdStrings.UnitRadial.NightVision, s.Camera.NightVisionActive ? MfdStrings.UnitRadial.On : MfdStrings.UnitRadial.Off, AvIcon.Eye),
                UnitMenuItem.Turrets => (MfdStrings.UnitRadial.Turrets, s.UnselectedStance == TurretAiStance.Engage ? MfdStrings.UnitRadial.Engage : s.UnselectedStance == TurretAiStance.Hold ? MfdStrings.UnitRadial.HoldFire : MfdStrings.UnitRadial.Defend, AvIcon.Shield),
                UnitMenuItem.NextUnit => (MfdStrings.UnitRadial.NextUnit, nextUnit, AvIcon.ArrowRight),
                UnitMenuItem.Deploy => s.IsDeployed ? (MfdStrings.UnitRadial.PackUp, MfdStrings.UnitRadial.Deployed, AvIcon.ArrowUp) : (MfdStrings.UnitRadial.Deploy, MfdStrings.UnitRadial.Packed, AvIcon.ArrowDown),
                UnitMenuItem.Cargo => (MfdStrings.UnitRadial.Unload, s.CargoDeploying ? MfdStrings.UnitRadial.Unloading : MfdStrings.UnitRadial.Ready, AvIcon.Stack2),
                UnitMenuItem.Radar => (MfdStrings.UnitRadial.Radar, s.RadarActive ? MfdStrings.UnitRadial.On : MfdStrings.UnitRadial.Silent, AvIcon.RadarDish),
                UnitMenuItem.FireMap => (MfdStrings.UnitRadial.FireMap, MfdStrings.UnitRadial.PickOnMap, AvIcon.Map2),
                UnitMenuItem.Launch => (MfdStrings.UnitRadial.Launch, DroneRailState.LaunchWord(UnitControlState.ControlledUnit), AvIcon.Flame),
                UnitMenuItem.Load => (MfdStrings.UnitRadial.Load, DroneRailState.LoadWord(UnitControlState.ControlledUnit), AvIcon.Drone),
                _ => (MfdStrings.UnitRadial.Leave, s.HomeAircraft == HomeAircraftStatus.Orbiting || s.HomeAircraft == HomeAircraftStatus.Hovering ? MfdStrings.UnitRadial.ToAircraft : MfdStrings.UnitRadial.ToMap, AvIcon.ArrowBackUp),
            };
        }

        private void Build(Transform hostParent)
        {
            if (host != null && host.Root != null) return;
            if (!VanillaHudStyle.TryHudFont(out TMP_FontAsset font, out Material material))
            {
                font = AvType.Face(AvFace.Mono);
                material = font != null ? font.material : null;
            }

            host = AvHudHost.Create("BoscaliUnitRadial", hostParent, sortingOrder: 14);
            ink = AvVector.CreateHud(host.Static, "Ink", 1024);
            Color clear = new Color(1f, 1f, 1f, 0f);
            for (int i = 0; i < UnitMenu.MaxItems; i++)
            {
                iconTexts[i] = AvIcons.Make(host.Data, AvIcon.None, DiscRadius * 1.15f, clear);
                labelTags[i] = new UnitHudTag(host.Data, "Label" + i, font, material, TextAlignmentOptions.Left, NativeType.Label + 1f, bold: true);
                stateTags[i] = new UnitHudTag(host.Data, "State" + i, font, material, TextAlignmentOptions.Left, NativeType.Label - 1f);
            }
            hubIcon = AvIcons.Make(host.Data, AvIcon.X, HubRadius * 0.62f, clear);
            hubLabel = new UnitHudTag(host.Data, "HubLabel", font, material, TextAlignmentOptions.Center, NativeType.Label - 1f);
            relabel = true;
        }

        public void Render(Transform hostParent, float dt)
        {
            shown = Mathf.MoveTowards(shown, IsOpen ? 1f : 0f, dt / (IsOpen ? OpenSeconds : CloseSeconds));
            if (shown <= 0f)
            {
                if (host != null) host.SetVisible(false);
                return;
            }

            Build(hostParent);
            host.SetVisible(true);
            host.Refresh(1f);
            AvBind.Alpha(host.Group, shown);
            HudTokens t = VanillaHudStyle.Tokens;
            if (relabel) Relabel(in t);

            float w = Screen.width / host.ScaleFactor, h = Screen.height / host.ScaleFactor, cx = w * 0.5f, cy = h * 0.5f;
            float orbit = Orbit * (1f - 0.2f * (1f - shown) * (1f - shown));
            Rgba hair = t.InkRgba.WithAlpha(0.24f), edge = t.InkRgba.WithAlpha(0.55f), disc = Slate.WithAlpha(0.88f), plate = Slate.WithAlpha(0.8f);

            AvQuadBuffer q = ink.Buffer;
            q.Clear();
            AvStrokes.Ring(q, cx, cy, orbit, 96, HudStroke.Hairline, hair);
            AvStrokes.Ring(q, cx, cy, HubRadius + 10f, 64, HudStroke.Hairline, hair);
            Disc(q, cx, cy, HubRadius, Slate.WithAlpha(0.92f));
            AvStrokes.Ring(q, cx, cy, HubRadius, 64, HudStroke.Standard, aimed >= 0 ? t.HiRgba : edge);

            for (int i = 0; i < count; i++)
            {
                float a = 2f * Mathf.PI * i / count, sin = Mathf.Sin(a), cos = Mathf.Cos(a), x = cx + sin * orbit, y = cy + cos * orbit;
                bool aim = i == aimed, right = sin > -0.01f;
                if (aim)
                {
                    float half = 180f / count, at = 90f - a * Mathf.Rad2Deg;
                    AvStrokes.Line(q, cx + sin * (HubRadius + 12f), cy + cos * (HubRadius + 12f), x - sin * (DiscRadius + 4f), y - cos * (DiscRadius + 4f),
                        HudStroke.Standard, t.HiRgba.WithAlpha(0.55f));
                    AvStrokes.Arc(q, cx, cy, HubRadius + 10f, at - half, at + half, 24, 3.5f, t.HiRgba);
                }
                if (aim) AvStrokes.Ring(q, x, y, DiscRadius + 5f, 40, HudStroke.Hairline, t.HiRgba.WithAlpha(0.5f));
                Disc(q, x, y, DiscRadius, disc);
                AvStrokes.Ring(q, x, y, DiscRadius, 40, aim ? HudStroke.Heavy : HudStroke.Hairline, aim ? t.HiRgba : edge);

                float width = widths[i] + 20f, left = right ? x + DiscRadius + 10f : x - DiscRadius - 10f - width;
                HudPlate.Fill(q, left, y - 20f, left + width, y + 20f, plate);
                if (aim) HudPlate.Frame(q, left, y - 20f, left + width, y + 20f, HudStroke.Hairline, t.HiRgba);

                AvBind.Place(iconTexts[i].rectTransform, x - DiscRadius, h - y - DiscRadius, DiscRadius * 2f, DiscRadius * 2f);
                AvBind.Color(iconTexts[i], Paper);
                labelTags[i].At(left + 10f, h - y - 8f, width);
                labelTags[i].Set(labels[i], Paper);
                stateTags[i].At(left + 10f, h - y + 9f, width);
                stateTags[i].Set(states[i], PaperQuiet);
            }
            ink.Commit();

            // The middle shows what letting go does now: the aimed entry and its name, or a cross for nothing.
            AvIcons.Set(hubIcon, aimed >= 0 ? icons[aimed] : AvIcon.X, HubRadius * 0.62f);
            AvBind.Place(hubIcon.rectTransform, cx - HubRadius, h - cy - HubRadius - 11f, HubRadius * 2f, HubRadius * 2f);
            AvBind.Color(hubIcon, aimed >= 0 ? Paper : PaperQuiet);
            hubLabel.At(cx - HubRadius, h - cy + 17f, HubRadius * 2f);
            if (aimed >= 0) hubLabel.Set(labels[aimed], Paper);
            else hubLabel.Hide();
        }

        private void Relabel(in HudTokens t)
        {
            relabel = false;
            for (int i = 0; i < UnitMenu.MaxItems; i++)
            {
                AvBind.Active(iconTexts[i], i < count);
                if (i >= count)
                {
                    labelTags[i].Hide();
                    stateTags[i].Hide();
                    continue;
                }
                AvIcons.Set(iconTexts[i], icons[i], DiscRadius * 1.15f);
                if (states[i].Length > 20) states[i] = states[i].Substring(0, 20);
                states[i] = states[i].ToUpperInvariant();
                labelTags[i].Set(labels[i], Paper);
                stateTags[i].Set(states[i], PaperQuiet);
                widths[i] = Mathf.Max(labelTags[i].Width, stateTags[i].Width);
            }
        }

        private static void Disc(AvQuadBuffer q, float x, float y, float radius, Rgba colour) =>
            AvStrokes.Ring(q, x, y, radius * 0.5f, 40, radius, colour);
    }
}
