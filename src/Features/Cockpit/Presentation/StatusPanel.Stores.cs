using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The part of the HUD board that places weapon and countermeasure pictures and hides the game's weapon block and damage
/// schematic while the mod's versions are drawn.
/// </summary>
internal sealed partial class StatusPanel
{

    private readonly StoresHeader header = new StoresHeader();

    private bool headerFault;
    private AvPool<RawImage> artPool;
    private RectTransform artParent;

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
        if (failed.Add(CuePriority.PageCount)) PatchGuard.Report("Hud.Scope.StoresHeader", e);
    }

    private static void TakeArtMaterial(WeaponStatus weaponStatus)
    {
        Image image = weaponStatus != null ? weaponStatus.weaponImage : null;
        Material material = image != null ? image.material : null;
        StoreIcons.Material = material != null && material != Canvas.GetDefaultCanvasMaterial() ? material : null;
    }

    private void PaintStores(in ScopePalette pal, in BoardGeometry geo, bool flashOn)
    {
        float bottom = Math.Max(geo.Strip.Present ? geo.Strip.Bottom : 0f, Math.Max(geo.Wpn.Present ? geo.Wpn.Bottom : 0f, geo.Cm.Present ? geo.Cm.Bottom : 0f));
        if (header.HasCap && geo.Sys.Present) bottom = Math.Max(bottom, geo.Sys.Bottom);
        if (bottom <= 0f) { AvLay.Show(stores.Rect, false); ClearHeader(); return; }
        AvLay.Show(stores.Rect, true);
        float height = Whole(bottom * unit);
        PlaceOnGrid(stores.Rect, 0f, 0f, Whole(geo.Width * unit), height);
        ScopeCanvas g = stores.Canvas;
        g.Furniture = allow.Furniture;
        g.Begin(pal, unit, height, pixel, 1f);
        try
        {
            header.Paint(g, geo, now, flashOn, allow.ShowStores);
            headerFault = false;
        }
        catch (Exception e)
        {
            ReportHeaderOnce(e);
            header.Clear();
            headerFault = true;
        }
        g.End();
        stores.Vector.Commit();
        PlaceArt(pal);
    }

    private void PlaceArt(in ScopePalette pal)
    {
        EnsureArt();
        artPool.BeginFrame();
        for (int i = 0; i < StoresHeader.ArtSlots; i++)
        {
            ArtSlot s = header.Art[i];
            Sprite sprite = s.Mask || s.Icon <= 0 || s.Place.W <= 0f || StoreIcons.Material == null ? null : StoreIcons.Get(s.Icon);
            Texture texture = s.Mask && s.Place.W > 0f ? StoreIcons.MaskOf(s.Icon) : sprite != null ? sprite.texture : null;
            if (texture == null) continue;
            RawImage image = artPool.Rent();
            if (image == null) break;
            Rect at = sprite != null ? sprite.rect : new Rect(0f, 0f, texture.width, texture.height);
            float tw = texture.width, th = texture.height;

            var uv = new Rect((at.x + s.Place.U0 * at.width) / tw, (at.y + (1f - s.Place.V1) * at.height) / th, (s.Place.U1 - s.Place.U0) * at.width / tw, (s.Place.V1 - s.Place.V0) * at.height / th);
            if (image.texture != texture) image.texture = texture;
            if (image.uvRect != uv) image.uvRect = uv;
            if (s.Mask) { if (image.material != null) image.material = null; }
            else if (image.material != StoreIcons.Material) image.material = StoreIcons.Material;
            var c = pal.Of(s.Tone, s.Alpha);
            AvBind.Color(image, new Color(c.R, c.G, c.B, c.A));
            PlaceOnGrid(image.rectTransform, s.Place.X * unit, s.Place.Y * unit, Whole(s.Place.W * unit), Whole(s.Place.H * unit));
        }
        artPool.EndFrame();
    }

    private void EnsureArt()
    {
        if (artPool != null && artParent == stores.Rect) return;
        artPool?.Clear();
        artParent = stores.Rect;
        artPool = new AvPool<RawImage>(() =>
        {
            int idx = artPool.PooledCount;
            var go = new GameObject("Art" + idx, typeof(RectTransform), typeof(RawImage));
            var rect = (RectTransform)go.transform;
            rect.SetParent(artParent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.SetSiblingIndex(idx);
            RawImage image = go.GetComponent<RawImage>();
            image.raycastTarget = false;
            return image;
        }, (img, active) => AvBind.Active(img, active), initialCapacity: StoresHeader.ArtSlots, maxCapacity: StoresHeader.ArtSlots);
        artPool.BeginFrame();
        for (int i = 0; i < StoresHeader.ArtSlots; i++) artPool.Rent();
        artPool.BeginFrame();
        artPool.EndFrame();
    }

    public void TickNatives()
    {
        bool stale = NativeTakeover.Stale(Time.unscaledTime, presentedAt);
        if (stale && root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);

        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        bool hudUp = hud != null && hud.iconLayer != null && hud.iconLayer.gameObject.activeInHierarchy, batch = Application.isBatchMode;
        cornersSuppressed = !hudUp || !CockpitOverlayGate.NotSuppressed();
        CornersFrame(root != null && hasBoard && !stale, false);
        // Only the Default bar takes over the game's schematic and weapon block; the other styles hang the board under them.
        bool boardLive = HudLooks.Default && Options.Enabled && !cornersSuppressed && root != null && hasBoard && !stale && root.gameObject.activeInHierarchy;
        bool airframeWant = boardLive && allow.ShowSystems && !underNative && hudUp && !batch;
        if (airframeWant && airframeArtRect != null && nativeStatus != null && nativeStatus.Sync(airframeArtRect, Palette(), airframeDamaged))
        {
            AvLay.Show(airframe?.Rect, true);
        }
        else
        {
            nativeStatus?.Release();
            AvLay.Show(airframe?.Rect, false);
        }
        if (corner == null) return;
        bool alive = boardLive && Options.ShowStores && !headerFault;
        corner.Apply(NativeTakeover.Hide(alive, true, hudUp, batch, header.WeaponDrawn), NativeTakeover.Hide(alive, true, hudUp, batch, header.CmDrawn), NativeTakeover.Hide(alive, true, hudUp, batch, header.CapDrawn));
    }
}
