using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Presentation
{
    /// <summary>
    /// The map corner of the unit HUD. The game's own minimap only ever centres on an aircraft, so this draws the same map
    /// picture around the controlled unit, turned so that up is where the camera looks.
    /// </summary>
    internal sealed class UnitMinimap
    {
        public const float Side = 240f;

        private const float SelfX = Side * 0.5f, SelfY = Side * 0.38f, Cover = Side * 1.65f;
        private const float GroundSpan = 6000f, NavalSpan = 24000f, GatherInterval = 0.25f;

        private struct Contact
        {
            public GlobalPosition Position;
            public uint Id;
            public bool Hostile, Air;
        }

        private readonly Contact[] contacts = new Contact[48];
        private readonly RectTransform picture;
        private readonly RawImage image;
        private readonly AvVector ink;
        private readonly UnitHudTag north, range;
        private readonly char[] chars = new char[16];
        private int count;
        private float nextGather;

        public UnitMinimap(RectTransform parent, TMP_FontAsset font, Material material, float labelSize)
        {
            RectTransform frame = AvLay.Child(parent, "Minimap");
            frame.anchorMin = frame.anchorMax = frame.pivot = Vector2.zero;
            frame.anchoredPosition = new Vector2(HudZones.Margin, HudZones.Margin);
            frame.sizeDelta = new Vector2(Side, Side);
            AvLay.Nest(frame, false);
            frame.gameObject.AddComponent<RectMask2D>();

            picture = AvLay.Child(frame, "Picture");
            picture.anchorMin = picture.anchorMax = Vector2.zero;
            picture.pivot = new Vector2(0.5f, 0.5f);
            picture.anchoredPosition = new Vector2(SelfX, SelfY);
            picture.sizeDelta = new Vector2(Cover, Cover);
            image = picture.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;

            ink = AvVector.CreateHud(frame, "Contacts", 512);
            north = new UnitHudTag(frame, "North", font, material, TextAlignmentOptions.Center, labelSize, bold: true);
            range = new UnitHudTag(frame, "Range", font, material, TextAlignmentOptions.Right, labelSize);
        }

        /// <param name="self">The unit in the middle, or null for a beast that is no unit.</param>
        public void Render(Unit self, GlobalPosition here, FactionHQ hq, UnitHudSnapshot s, float halfFovDeg, AvUnits units, float now, in HudTokens t)
        {
            float span = s.Kind == SurfaceUnitKind.Ship ? NavalSpan : GroundSpan, perMetre = Side / span;
            float yaw = s.Camera.CameraYawDeg;

            PlacePicture(here, yaw, span);
            if (now >= nextGather)
            {
                nextGather = now + GatherInterval;
                Gather(self, hq, here, span);
            }

            AvQuadBuffer q = ink.Buffer;
            q.Clear();

            float ring = Side / 3f;
            AvStrokes.DashedRing(q, SelfX, SelfY, ring, 40, 0.5f, HudStroke.Hairline, t.InkRgba.WithAlpha(HudInk.LineLow));
            Ray(q, halfFovDeg, Side, HudStroke.Hairline, t.InkRgba.WithAlpha(HudInk.LineLow));
            Ray(q, -halfFovDeg, Side, HudStroke.Hairline, t.InkRgba.WithAlpha(HudInk.LineLow));

            float cos = Mathf.Cos(yaw * Mathf.Deg2Rad), sin = Mathf.Sin(yaw * Mathf.Deg2Rad);
            for (int i = 0; i < count; i++)
            {
                ref Contact c = ref contacts[i];
                float dx = (float)(c.Position.x - here.x) * perMetre, dz = (float)(c.Position.z - here.z) * perMetre;
                float x = SelfX + dx * cos - dz * sin, y = SelfY + dx * sin + dz * cos;
                Rgba colour = c.Hostile ? t.WarningRgba : t.InkRgba;
                if (c.Air) HudKey.Chevron(q, x, y, 7f, 90f, HudStroke.Standard, colour);
                else if (c.Hostile) HudKey.Diamond(q, x, y, 4f, HudStroke.Standard, colour);
                else
                {
                    AvStrokes.Fill(q, x - 3f, y - 3f, 6f, 6f, HudPlate.Key);
                    AvStrokes.Fill(q, x - 2f, y - 2f, 4f, 4f, colour);
                }
                if (s.HasLockedTarget && c.Id == s.LockedTargetId)
                    AvStrokes.Bracket(q, x - 9f, y - 9f, 18f, 18f, 5f, HudStroke.Standard, t.HiRgba);
            }

            PaintSelf(q, Scalar.Wrap180(s.HeadingDeg - yaw), t);
            if (s.HasTurret)
                Ray(q, Scalar.Wrap180(Vec3.HeadingDeg(new Vec3(s.BoreDirection.X, 0f, s.BoreDirection.Z)) - yaw), 22f, HudStroke.Heavy, t.HiRgba);
            ink.Commit();

            float northRad = yaw * Mathf.Deg2Rad;
            north.At(SelfX - Mathf.Sin(northRad) * (ring + 10f) - 12f, Side - SelfY - Mathf.Cos(northRad) * (ring + 10f), 24f);
            north.Set("N", t.Ink);
            int n = AvUnitTable.DistanceReading(chars, 0, span / 3f, units);
            for (int i = 0; i < n; i++) chars[i] = char.ToUpperInvariant(chars[i]);
            // Inside the ring's right edge: outside it the label would cross the frame.
            range.At(SelfX + ring - 66f, Side - SelfY, 60f);
            range.Set(chars, n, t.Dim);
        }

        private void PlacePicture(GlobalPosition here, float yaw, float span)
        {
            if (image.texture == null)
            {
                MapSettings map = NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.LoadedMapSettings : null;
                Sprite sprite = map != null ? map.MapImage : null;
                image.enabled = sprite != null;
                if (sprite == null) return;
                image.texture = sprite.texture;
                image.color = NuclearOption.UIStyleSystem.ThemeManager.Active.ColorTheme.MapBackground;
                // The picture is line art on black; the game's own map material adds it, so the black vanishes as in its minimap.
                DynamicMap game = SceneSingleton<DynamicMap>.i;
                Image gameImage = game != null && game.mapImage != null ? game.mapImage.GetComponent<Image>() : null;
                if (gameImage != null) image.material = gameImage.material;
            }

            Vector2 size = TheaterFrame.Resolve();
            float u = span * (Cover / Side) / size.x, v = span * (Cover / Side) / size.y;
            image.uvRect = new Rect(0.5f + (float)here.x / size.x - u * 0.5f, 0.5f + (float)here.z / size.y - v * 0.5f, u, v);
            picture.localEulerAngles = new Vector3(0f, 0f, yaw);
        }

        private void Gather(Unit self, FactionHQ hq, GlobalPosition here, float reach)
        {
            count = 0;
            if (hq == null) return;
            foreach (KeyValuePair<PersistentID, TrackingInfo> known in hq.trackingDatabase)
            {
                if (count >= contacts.Length / 2) break;
                if (known.Value != null && known.Value.TryGetUnit(out Unit u) && u != null && u.NetworkHQ != hq)
                    Add(u, known.Value.GetPosition(), here, reach, hostile: true);
            }
            for (int i = 0; i < hq.factionUnits.Count && count < contacts.Length; i++)
                if (UnitRegistry.TryGetUnit(hq.factionUnits[i], out Unit u) && u != null && u != self)
                    Add(u, u.GlobalPosition(), here, reach, hostile: false);
        }

        private void Add(Unit unit, GlobalPosition at, GlobalPosition here, float reach, bool hostile)
        {
            bool air = unit is Aircraft;
            if (unit.disabled || !(air || unit is GroundVehicle || unit is Ship)) return;
            if (Mathf.Abs((float)(at.x - here.x)) > reach || Mathf.Abs((float)(at.z - here.z)) > reach) return;
            contacts[count++] = new Contact { Position = at, Id = unit.persistentID.Id, Hostile = hostile, Air = air };
        }

        private static void Ray(AvQuadBuffer q, float bearingDeg, float length, float width, Rgba colour)
        {
            float a = bearingDeg * Mathf.Deg2Rad;
            AvStrokes.Line(q, SelfX, SelfY, SelfX + Mathf.Sin(a) * length, SelfY + Mathf.Cos(a) * length, width, colour);
        }

        private static void PaintSelf(AvQuadBuffer q, float bearingDeg, in HudTokens t)
        {
            float a = bearingDeg * Mathf.Deg2Rad, fx = Mathf.Sin(a), fy = Mathf.Cos(a);
            void Edge(float x0, float y0, float x1, float y1, Rgba colour) => HudKey.Line(q,
                SelfX + fy * x0 + fx * y0, SelfY - fx * x0 + fy * y0,
                SelfX + fy * x1 + fx * y1, SelfY - fx * x1 + fy * y1, HudStroke.Standard, colour);

            Edge(-5f, -8f, 5f, -8f, t.HiRgba);
            Edge(-5f, -8f, -5f, 5f, t.HiRgba);
            Edge(5f, -8f, 5f, 5f, t.HiRgba);
            Edge(-5f, 5f, 0f, 10f, t.HiRgba);
            Edge(5f, 5f, 0f, 10f, t.HiRgba);
        }
    }
}
