using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope.Pages;
using BoscaliSummer.Features.Hud.Runtime;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed partial class StatusPanel
    {
        private static readonly AccessTools.FieldRef<WeaponStatus, Image> WeaponImage = FieldRefs.OrNull<WeaponStatus, Image>("weaponImage");

        private readonly StoresHeader header = new StoresHeader();

        private bool headerFault;
        private RawImage[] artImages;

        private void PollStores()
        {
            StoreIcons.Bake();
            header.Poll(now, CuePriority.Has(allow.Voiced, ScopePage.Threat) ? ((ThreatPage)pages[(int)ScopePage.Threat]).CallMask : (byte)0);
        }

        private void ClearHeader()
        {
            header.Clear();
            headerFault = false;
        }

        private void ReportHeaderOnce(Exception e)
        {
            if (failed.Add(CuePriority.PageCount)) BoscaliSummer.Core.Diagnostics.PatchGuard.Report("Hud.Scope.StoresHeader", e);
        }

        private static void TakeArtMaterial(WeaponStatus weaponStatus)
        {
            Image image = NativeRefs.Get(WeaponImage, weaponStatus);
            Material material = image != null ? image.material : null;
            StoreIcons.Material = material != null && material != Canvas.GetDefaultCanvasMaterial() ? material : null;
        }

        private void PaintStores(in ScopePalette pal, in BoardGeometry geo, bool flashOn)
        {
            float bottom = Math.Max(geo.Wpn.Present ? geo.Wpn.Bottom : 0f, geo.Cm.Present ? geo.Cm.Bottom : 0f);
            if (header.HasCap && geo.Sys.Present) bottom = Math.Max(bottom, geo.Sys.Bottom);
            if (bottom <= 0f) { Show(storesRect, false); ClearHeader(); return; }
            Show(storesRect, true);
            float height = Whole(bottom * unit);
            PlaceOnGrid(storesRect, 0f, 0f, Whole(geo.Width * unit), height);
            ScopeCanvas g = storesCanvas;
            g.Furniture = allow.Furniture;
            g.Begin(pal, unit, height, pixel, HudType.BoardBoost);
            try
            {
                header.Paint(g, geo, boardStack, (int)Options.Declutter, now, flashOn, allow.ShowStores);
                headerFault = false;
            }
            catch (Exception e)
            {
                ReportHeaderOnce(e);
                header.Clear();
                headerFault = true;
            }
            g.End();
            storesVector.Commit();
            PlaceArt(pal);
        }

        private void PlaceArt(in ScopePalette pal)
        {
            EnsureArt();
            for (int i = 0; i < artImages.Length; i++)
            {
                ArtSlot s = header.Art[i];
                RawImage image = artImages[i];

                Sprite sprite = s.Mask || s.Icon <= 0 || s.Place.W <= 0f || StoreIcons.Material == null ? null : StoreIcons.Get(s.Icon);
                Texture texture = s.Mask && s.Place.W > 0f ? StoreIcons.MaskOf(s.Icon) : sprite != null ? sprite.texture : null;
                Show(image, texture != null);
                if (texture == null) continue;
                Rect at = sprite != null ? sprite.rect : new Rect(0f, 0f, texture.width, texture.height);
                float tw = texture.width, th = texture.height;

                var uv = new Rect((at.x + s.Place.U0 * at.width) / tw, (at.y + (1f - s.Place.V1) * at.height) / th, (s.Place.U1 - s.Place.U0) * at.width / tw, (s.Place.V1 - s.Place.V0) * at.height / th);
                if (image.texture != texture) image.texture = texture;
                if (image.uvRect != uv) image.uvRect = uv;
                if (s.Mask) image.material = null;
                else if (image.material != StoreIcons.Material) image.material = StoreIcons.Material;
                var c = pal.Of(s.Tone, s.Alpha);
                var color = new Color(c.R, c.G, c.B, c.A);
                if (image.color != color) image.color = color;
                PlaceOnGrid(image.rectTransform, s.Place.X * unit, s.Place.Y * unit, Whole(s.Place.W * unit), Whole(s.Place.H * unit));
            }
        }

        private void EnsureArt()
        {
            if (artImages != null && artImages[0] != null && artImages[0].transform.parent == storesRect) return;
            artImages = new RawImage[StoresHeader.ArtSlots];
            for (int i = 0; i < artImages.Length; i++)
            {
                var go = new GameObject("Art" + i, typeof(RectTransform), typeof(RawImage));
                go.SetActive(false);
                var rect = (RectTransform)go.transform;
                rect.SetParent(storesRect, false);
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
                rect.SetSiblingIndex(i);
                RawImage image = go.GetComponent<RawImage>();
                image.raycastTarget = false;
                artImages[i] = image;
            }
        }

        public void TickNatives()
        {
            bool stale = NativeTakeover.Stale(Time.unscaledTime, presentedAt);
            if (stale && root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);

            cornersSuppressed = !CockpitOverlayGate.NotSuppressed();
            CornersFrame(root != null && hasBoard && !stale, false);
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            bool hudUp = hud != null && hud.iconLayer != null && hud.iconLayer.gameObject.activeInHierarchy, batch = Application.isBatchMode;
            bool boardLive = Options.Enabled && root != null && hasBoard && !stale && root.gameObject.activeInHierarchy;
            bool airframeWant = boardLive && allow.ShowSystems && !underNative && hudUp && !batch;
            if (airframeWant && airframeArtRect != null && nativeStatus != null && nativeStatus.Sync(airframeArtRect, Palette(), airframeDamaged))
            {
                Show(airframeRect, true);
            }
            else
            {
                nativeStatus?.Release();
                Show(airframeRect, false);
            }
            if (corner == null) return;
            bool alive = boardLive && Options.ShowStores && !headerFault;
            corner.Apply(NativeTakeover.Hide(alive, true, hudUp, batch, header.WeaponDrawn), NativeTakeover.Hide(alive, true, hudUp, batch, header.CmDrawn), NativeTakeover.Hide(alive, true, hudUp, batch, header.CapDrawn));
        }
    }
}
