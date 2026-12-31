using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>The game's damage picture in the bottom right corner, in the HUD's colours: small while all is well, larger and with one word when something is broken.</summary>
internal sealed class AirframePlan : IDisposable
{
    private const float GrowS = 0.35f;
    private readonly NativeStatusDisplay native = new NativeStatusDisplay();
    private RectTransform slot;
    private CanvasGroup group;
    private GlassPen pen;
    private float at;

    /// <summary>0 for a sound aircraft, 1 for a hurt one; the picture grows between them.</summary>
    public float Hurt { get; private set; }
    public bool Moving { get; private set; }

    public void Frame(bool want, in DamageState damage, bool cards, float alpha)
    {
        if (!want || HudLayer.Data == null || !GlassPen.Ready(ref pen, HudLayer.Data, "Airframe")) { Hide(); return; }
        if (slot == null)
        {
            slot = AvLay.Child(HudLayer.Data, "AirframeArt");
            slot.anchorMin = slot.anchorMax = slot.pivot = new Vector2(0.5f, 0.5f);
            group = slot.gameObject.AddComponent<CanvasGroup>();
        }
        bool critical = (damage.Flags & DamageFlags.Fire) != 0 || damage.DetachedRatio >= HudDamage.StructureWarning || damage.EnginesOut > 0;
        bool hurt = critical || damage.Flags != DamageFlags.None || damage.DetachedRatio >= HudDamage.StructureCaution || native.Marked;

        float now = Time.unscaledTime, goal = hurt ? 1f : 0f;
        Hurt = AvMotion.ReducedMotion ? goal : Mathf.MoveTowards(Hurt, goal, Mathf.Min(now - at, 0.05f) / GrowS);
        at = now;
        Moving = Hurt != goal;
        HudPlan plan = HudGlass.Plan;
        ZoneRect box = plan.Airframe(cards, Mathf.SmoothStep(0f, 1f, Hurt));
        Vector2 view = HudGlass.View, place = new Vector2(box.MidX - view.x * 0.5f, view.y * 0.5f - box.MidY), size = new Vector2(box.W, box.H);
        if (slot.anchoredPosition != place) slot.anchoredPosition = place;
        if (slot.sizeDelta != size) slot.sizeDelta = size;
        HudTokens t = VanillaHudStyle.Tokens;
        if (!native.Sync(slot, new ScopePalette(t.InkRgba, t.CautionRgba, t.WarningRgba), hurt)) { Hide(); return; }
        AvBind.Alpha(group, alpha);
        AvBind.Active(slot.gameObject, true);

        pen.Show(alpha);
        float k = plan.CardK, w = box.W / k, h = box.H / k, edge = (plan.Right - box.X) / k;
        pen.Place(box.X, box.Y, k);
        pen.Begin();
        // The thin outline is lost against bright cloud without something dark behind it.
        pen.Halo = false;
        pen.Soft(0f, 0f, w, h, hurt ? 1f : 0.45f);
        ScopeTone tone = critical ? ScopeTone.Red : hurt ? ScopeTone.Amber : ScopeTone.Ink;
        // It hangs on the edge of the screen like every block over it, and like them the edge tells of trouble.
        pen.Rail(edge, -4f, h + 8f, tone, right: true);
        if (hurt) pen.Chip(critical ? "CRIT" : "DMG", w + 4f, 8f, tone, critical, HudAlign.Right, GlassType.Body, 28f);
        pen.End();
    }

    public void Repaint() => native.Retint();

    public void Hide()
    {
        native.Release();
        Hurt = 0f;
        Moving = false;
        if (slot != null) AvBind.Active(slot.gameObject, false);
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    public void Dispose()
    {
        Hide();
        native.Dispose();
        if (slot != null) UnityEngine.Object.Destroy(slot.gameObject);
        slot = null;
        group = null;
    }
}
