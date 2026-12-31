using System;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

/// <summary>
/// The part of the ARES tabs that shows what is going on: the armed-tool band with its Cancel button above the page and the
/// footer with results and active cheats.
/// </summary>
internal sealed partial class AresTabs
{
    private static readonly (string Name, Func<AresTabs, bool> Enabled)[] Aids =
    {
        (MfdStrings.Extras.GodMode, _ => AresCheats.God),
        (MfdStrings.Ares.FriendlyGod, _ => AresCheats.FriendlyGod),
        (MfdStrings.Extras.InfiniteFuel, _ => AresCheats.Fuel),
        (MfdStrings.Extras.InfiniteAmmo, _ => AresCheats.Ammo),
        (MfdStrings.Extras.InfiniteFlares, _ => AresCheats.Flares),
        (MfdStrings.Extras.NoBlackout, _ => AresCheats.NoBlackout),
        (MfdStrings.Extras.OneHitKills, _ => AresCheats.OneHit),
        (MfdStrings.Extras.BoostX2, _ => AresCheats.Boost),
        (MfdStrings.Extras.LowGravity, _ => AresCheats.LowGravity),
        (MfdStrings.Extras.RevealAll, _ => AresCheats.Reveal),
        (MfdStrings.Extras.TimeStop, _ => AresCheats.TimeStop),
        (MfdStrings.Extras.BulletTime, _ => AresCheats.BulletTime),
        (MfdStrings.Ares.OpsWithoutFob, _ => AresCheats.OpsWithoutFob),
        (MfdStrings.Extras.BypassReqs, tabs => tabs.settings.Diagnostics.BypassRequirements.Value),
        (MfdStrings.Extras.NoOpsCooldown, tabs => tabs.settings.Diagnostics.DisableOpsCooldowns.Value)
    };

    private static string DescribeAids(int mask)
    {
        if (mask == 0) return "";
        int count = 0;
        string names = "";
        for (int i = 0; i < Aids.Length; i++)
        {
            if ((mask & (1 << i)) == 0) continue;
            if (++count == 1) names = Aids[i].Name;
            else if (count == 2) names += ", " + Aids[i].Name;
        }
        return MfdStrings.Ares.AidsSummary(count, names);
    }

    // Keep Cancel above the scroll viewport, including when a host switches ARES tabs.
    private void BuildStatus(int firstPage, AvFlow flow, AvConsole console)
    {
        var band = new AvRow(console.Root) { Dense = true };
        band.SetShown(false);
        AvControl cancel = band.AddTrailing(Button(MfdStrings.Ares.Cancel, host.CancelPick, AvIcon.X, AvButtonStyle.Quiet));
        AvTip.Set(cancel.Rect, MfdStrings.Ares.CancelTip);
        console.HeaderBand(band);

        int lastMask = -1;
        float nextAidsPoll = float.NegativeInfinity;
        string lastTool = null, lastSub = null, aids = "";
        void Refresh()
        {
            int tab = console.CurrentPage - firstPage;
            if (tab < 0 || tab >= Count)
            {
                if (!band.Shown) return;
                band.SetShown(false);
                console.Relayout();
                return;
            }

            bool armed = host.Armed || host.ConfirmingClear;
            string tool = host.ConfirmingClear ? MfdStrings.Ares.ClearAllUpper : host.PickLabel;
            string message = host.Result;
            if (message.Length == 0 && armed)
                message = host.ConfirmingClear ? MfdStrings.Ares.ConfirmClearOrCancel : host.Placing ? Helps[0] : Helps[1];
            float now = Time.unscaledTime;
            bool changed = false;
            if (lastMask < 0 || now >= nextAidsPoll || armed)
            {
                nextAidsPoll = now + 0.5f;
                int mask = 0;
                for (int i = 0; i < Aids.Length; i++)
                    if (Aids[i].Enabled(this)) mask |= 1 << i;
                changed = mask != lastMask;
                if (changed) aids = DescribeAids(mask);
                lastMask = mask;
            }
            bool showAids = message.Length == 0;
            console.Footer.Set(showAids ? aids : message,
                armed || (showAids && lastMask != 0) ? AvState.Caution : showAids ? AvState.Inert : AvState.Info);
            if (!armed)
            {
                if (band.Shown)
                {
                    band.SetShown(false);
                    console.Relayout();
                }
                return;
            }
            string actionHint = host.ConfirmingClear ? MfdStrings.Ares.HintConfirmClear
                : host.InWorld ? MfdStrings.Ares.HintClickSpot : MfdStrings.Ares.HintRightClickMap;
            string sub = aids.Length > 0 ? actionHint + " · " + aids : actionHint;
            if (band.Shown && !changed && tool == lastTool && sub == lastSub) return;
            lastTool = tool;
            lastSub = sub;
            band.SetShown(true);
            band.Armed = true;
            band.Set(tool, sub, MfdStrings.Ares.Armed, AvState.Caution);
            console.Relayout();
        }
        console.PageChanged += _ => { nextAidsPoll = float.NegativeInfinity; Refresh(); };
        flow.Ticker.Add(-1, AvTickRate.Fast, Refresh);
    }

}
