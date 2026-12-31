using System.Collections.Generic;
using NuclearOption.PhysicalHUD;
using NuclearOption.UIStyleSystem;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Presentation
{
    /// <summary>
    /// The marks over enemies and friends in the view of a controlled unit. The game draws its own only for an aircraft,
    /// so this shows what the player's side knows with the same icons, sizes and colours.
    /// </summary>
    internal sealed class UnitMarkers
    {
        private const float GatherInterval = 0.25f, OldAlpha = 0.5f, HiddenAlpha = 0.38f;

        private struct Mark
        {
            public Unit Unit;
            public GlobalPosition Known;
            public bool Seen;
        }

        private readonly RectTransform layer;
        private readonly List<Mark> marks = new List<Mark>();
        private readonly List<Image> images = new List<Image>();
        private readonly HashSet<PersistentID> done = new HashSet<PersistentID>();
        private float nextGather;

        public UnitMarkers(RectTransform parent)
        {
            layer = AvLay.Child(parent, "Units");
            AvLay.Fill(layer);
            AvLay.Nest(layer, false);
        }

        public void Hide() => AvBind.Active(layer, false);

        /// <param name="self">The controlled unit, or null for a beast that is no unit.</param>
        public void Render(Camera eye, Unit self, FactionHQ hq, bool dimHidden, float now)
        {
            AvBind.Active(layer, true);
            if (now >= nextGather)
            {
                nextGather = now + GatherInterval;
                Gather(eye, self, hq, dimHidden);
            }

            float halfW = HudGlass.View.x * 0.5f, halfH = HudGlass.Height * 0.5f;
            for (int i = 0; i < marks.Count; i++)
            {
                Mark mark = marks[i];
                float x = 0f, y = 0f;
                bool shown = mark.Unit != null && !mark.Unit.disabled &&
                    UnitControlHud.Project(eye, mark.Seen ? mark.Unit.transform.position : mark.Known.ToLocalPosition(), out x, out y) &&
                    Mathf.Abs(x) < halfW && Mathf.Abs(y) < halfH;
                if (images[i].enabled != shown) images[i].enabled = shown;
                if (shown) images[i].rectTransform.anchoredPosition = new Vector2(x, -y);
            }
        }

        private void Gather(Camera eye, Unit self, FactionHQ hq, bool dimHidden)
        {
            marks.Clear();
            done.Clear();
            if (hq != null)
            {
                foreach (KeyValuePair<PersistentID, TrackingInfo> known in hq.trackingDatabase)
                    if (known.Value != null && known.Value.TryGetUnit(out Unit u))
                        Add(eye, self, u, known.Value.GetPosition(), known.Value.Observed(), dimHidden);
                for (int i = 0; i < hq.factionUnits.Count; i++)
                    if (UnitRegistry.TryGetUnit(hq.factionUnits[i], out Unit u) && u != null)
                        Add(eye, self, u, u.GlobalPosition(), true, dimHidden);
            }
            for (int i = marks.Count; i < images.Count; i++) images[i].enabled = false;
        }

        private void Add(Camera eye, Unit self, Unit unit, GlobalPosition at, bool seen, bool dimHidden)
        {
            if (unit == null || unit == self || unit.disabled || unit is Scenery || !done.Add(unit.persistentID)) return;
            if (unit is PilotDismounted && SceneSingleton<MapOptions>.i != null && !SceneSingleton<MapOptions>.i.showPilotIcons) return;

            FactionMode side = DynamicMap.GetFactionMode(unit.NetworkHQ);
            bool hostile = side == FactionMode.Enemy, air = unit is Aircraft;
            Vector3 from = eye.transform.position;
            float metres = Vector3.Distance(from, at.ToLocalPosition());
            HUDOptions options = SceneSingleton<HUDOptions>.i;
            float threat = self != null ? self.definition.ThreatPosedBy(unit.definition.roleIdentity) : 1f;
            bool dot = UnitMarkerMath.Dot(air, metres, threat, options != null ? options.CheckMaximizeIcon(unit) : 15000f);
            Sprite icon = dot
                ? hostile ? GameAssets.i.minimizedHostileSprite : GameAssets.i.minimizedFriendlySprite
                : hostile ? unit.definition.hostileIcon : unit.definition.friendlyIcon;
            if (icon == null) return;

            ColorTheme theme = ThemeManager.Active.ColorTheme;
            Color colour = hostile ? theme.HudUnitHostile : side == FactionMode.Friendly ? theme.HudUnitFriendly : theme.HudUnitNeutral;
            if (!seen) colour.a *= OldAlpha;
            else if (dimHidden && !dot && !air && unit is not Missile && !unit.LineOfSight(from, 1f)) colour.a *= HiddenAlpha;

            if (images.Count == marks.Count) images.Add(NewImage());
            Image image = images[marks.Count];
            marks.Add(new Mark { Unit = unit, Known = at, Seen = seen });
            if (image.sprite != icon) image.sprite = icon;
            if (image.color != colour) image.color = colour;
            float size = UnitMarkerMath.Size(unit.definition.iconSize, dot, hostile, air, metres, PhysicalHUDScaling.UnitIconFactor);
            image.rectTransform.sizeDelta = new Vector2(size, size);
        }

        private Image NewImage()
        {
            RectTransform rect = AvLay.Child(layer, "Unit");
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            Image image = rect.gameObject.AddComponent<Image>();
            image.raycastTarget = image.enabled = false;
            // The game's icons are light on black; the material of its own marks adds them, so the black vanishes.
            CombatHUD game = SceneSingleton<CombatHUD>.i;
            if (game != null && game.unitMarker != null && game.unitMarker.TryGetComponent(out Image pattern)) image.material = pattern.material;
            return image;
        }
    }
}
