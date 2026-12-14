using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain.Scope;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Presentation.Scope.Pages;
using BoscaliSummer.Features.Cockpit.Presentation.Scope;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

internal sealed partial class StatusPanel
{

    private readonly StoresHeader header = new StoresHeader();

    private bool headerFault;

    private void PollStores()
    {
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
