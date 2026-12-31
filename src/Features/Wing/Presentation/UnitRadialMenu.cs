using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Avionics;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Presentation
{
    /// <summary>
    /// The small radial of a controlled unit, the same ring as the cockpit's: a sign and its words for each thing the unit can do, a white bar at the one aimed at.
    /// </summary>
    internal sealed class UnitRadialMenu
    {
        // The measures of the cockpit's dial (a feature may not read another's).
        private const float Ring = 190f, Signs = 226f, Words = 252f, LabelW = 230f, Icon = 32f, OpenSeconds = 0.1f, CloseSeconds = 0.07f;
        private const float PointerGain = 0.5f, DeadZone = 0.35f;

        private readonly UnitMenuItem[] items = new UnitMenuItem[UnitMenu.MaxItems];
        private readonly string[] labels = new string[UnitMenu.MaxItems], states = new string[UnitMenu.MaxItems];
        private readonly AvIcon[] icons = new AvIcon[UnitMenu.MaxItems];
        private readonly TMP_Text[] iconTexts = new TMP_Text[UnitMenu.MaxItems];
        private int count, aimed = -1;
        private Vector2 pointer;
        private float shown;
        private bool relabel;

        private AvHudHost host;
        private GlassPen pen;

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
            MenuBackdrop.Set(this, 0f);
            pen?.Destroy();
            if (host != null) host.Destroy();
            pen = null;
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
                UnitMenuItem.Dive => (s.GoesUp ? MfdStrings.UnitRadial.Submerge : MfdStrings.UnitRadial.Surface, s.IsDived ? MfdStrings.UnitRadial.Dived : MfdStrings.UnitRadial.Surfaced, s.GoesUp ? AvIcon.ArrowDown : AvIcon.ArrowUp),
                UnitMenuItem.Cargo => (MfdStrings.UnitRadial.Unload, s.CargoDeploying ? MfdStrings.UnitRadial.Unloading : MfdStrings.UnitRadial.Ready, AvIcon.Stack2),
                UnitMenuItem.Radar => (MfdStrings.UnitRadial.Radar, s.RadarActive ? MfdStrings.UnitRadial.On : MfdStrings.UnitRadial.Silent, AvIcon.RadarDish),
                UnitMenuItem.FireMap => (MfdStrings.UnitRadial.FireMap, MfdStrings.UnitRadial.PickOnMap, AvIcon.Map2),
                UnitMenuItem.Launch => (MfdStrings.UnitRadial.Launch, DroneRailState.LaunchWord(UnitControlState.ControlledUnit), AvIcon.Flame),
                UnitMenuItem.Load => (MfdStrings.UnitRadial.Load, DroneRailState.LoadWord(UnitControlState.ControlledUnit), AvIcon.Drone),
                _ => (MfdStrings.UnitRadial.Leave, s.HomeAircraft == HomeAircraftStatus.Orbiting || s.HomeAircraft == HomeAircraftStatus.Hovering ? MfdStrings.UnitRadial.ToAircraft : MfdStrings.UnitRadial.ToMap, AvIcon.Unlink),
            };
        }

        private bool Build(Transform hostParent)
        {
            if (host == null || host.Root == null)
            {
                host = AvHudHost.Create("BoscaliUnitRadial", hostParent, sortingOrder: 14);
                Color clear = new Color(1f, 1f, 1f, 0f);
                for (int i = 0; i < UnitMenu.MaxItems; i++) iconTexts[i] = AvIcons.Make(host.Data, AvIcon.None, Icon, clear);
                relabel = true;
            }
            return GlassPen.Ready(ref pen, host.Static, "Cells", flat: true);
        }

        public void Render(Transform hostParent, float dt)
        {
            shown = Mathf.MoveTowards(shown, IsOpen ? 1f : 0f, dt / (IsOpen ? OpenSeconds : CloseSeconds));
            if (shown <= 0f || !Build(hostParent))
            {
                if (host != null) host.SetVisible(false);
                MenuBackdrop.Set(this, 0f);
                return;
            }

            host.SetVisible(true);
            host.RefreshLikeGlass();
            AvBind.Alpha(host.Group, shown);
            MenuBackdrop.Set(this, shown);
            if (relabel) Relabel();

            float w = Screen.width / host.ScaleFactor, h = Screen.height / host.ScaleFactor;
            pen.Begin();
            float k = pen.K, rim = Ring * k, pitch = 24f * k, room = LabelW * k, step = 360f / count;
            // The compass tape bent into a circle.
            pen.Arc(0f, 0f, rim, 0f, 360f, ScopeTone.Ink, 0.8f, 1.5f * k);
            for (int i = 0; i < count * 4; i++) Tick(step * 0.25f * i, rim, rim + (i % 4 == 0 ? 10f : 5f) * k, ScopeTone.Ink, i % 4 == 0 ? 1f : 0.45f, (i % 4 == 0 ? 2f : 1.5f) * k);
            for (int i = 0; i < count; i++)
            {
                bool aim = i == aimed;
                float deg = step * i;
                if (aim)
                {
                    float from = deg - step * 0.5f + 1.5f, to = deg + step * 0.5f - 1.5f, bar = rim - 9f * k;
                    pen.Arc(0f, 0f, bar, from, to, ScopeTone.White, 1f, 8f * k);
                    Tick(from, bar - 7f * k, rim + 9f * k, ScopeTone.White, 1f, 2f * k);
                    Tick(to, bar - 7f * k, rim + 9f * k, ScopeTone.White, 1f, 2f * k);
                }
                GlassPen.Polar(deg, Signs * k, out float x, out float y);
                Put(iconTexts[i], x, y, k, aim ? ScopeTone.White : ScopeTone.Hi, w, h);
                GlassPen.Polar(deg, 1f, out float sx, out _);
                float signX = x;
                GlassPen.Polar(deg, Words * k, out x, out y);
                int side = sx > 0.2f ? 1 : sx < -0.2f ? -1 : 0;
                HudAlign align = side > 0 ? HudAlign.Left : side < 0 ? HudAlign.Right : HudAlign.Center;
                if (side != 0) x = signX + side * 28f * k;
                float high = pitch * (string.IsNullOrEmpty(states[i]) ? 1 : 2);
                y -= side != 0 ? high * 0.5f : y < 0f ? high : 0f;
                pen.Fit(labels[i], x, y + pitch * 0.5f, room, GlassType.Body, aim ? ScopeTone.White : ScopeTone.Hi, align);
                pen.Fit(states[i], x, y + pitch * 1.5f, room, GlassType.Label, aim ? ScopeTone.White : ScopeTone.Ink, align);
            }

            // The middle says what letting go does.
            string name = aimed < 0 ? MfdStrings.UnitRadial.Cancel : labels[aimed], state = aimed < 0 ? null : states[aimed];
            float open = 244f * k, half = Mathf.Min(open, pen.Width(name.Length, GlassType.Name)) * 0.5f;
            pen.Fit(name, 0f, -14f * k, open, GlassType.Name, aimed < 0 ? ScopeTone.Ink : ScopeTone.White, HudAlign.Center);
            if (aimed >= 0) pen.Line(-half, 4f * k, half, 4f * k, ScopeTone.White, 1f, 2f * k);
            pen.Fit(state, 0f, 22f * k, open, GlassType.Label, ScopeTone.Hi, HudAlign.Center);
            pen.End();
        }

        private void Tick(float deg, float from, float to, ScopeTone tone, float alpha, float width)
        {
            GlassPen.Polar(deg, from, out float ax, out float ay);
            GlassPen.Polar(deg, to, out float bx, out float by);
            pen.Line(ax, ay, bx, by, tone, alpha, width);
        }

        private void Put(TMP_Text icon, float x, float y, float k, ScopeTone tone, float w, float h)
        {
            float half = Icon * k;
            AvBind.Place(icon.rectTransform, w * 0.5f + x - half, h * 0.5f + y - half, 2f * half, 2f * half);
            AvBind.Color(icon, pen.Paint(tone));
        }

        private void Relabel()
        {
            relabel = false;
            for (int i = 0; i < UnitMenu.MaxItems; i++)
            {
                AvBind.Active(iconTexts[i], i < count);
                if (i < count) AvIcons.Set(iconTexts[i], icons[i], Icon * HudGlass.K);
            }
        }
    }
}
