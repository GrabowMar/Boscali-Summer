using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal sealed class SatelliteMapReadout
{
    internal TMP_Text Text { get; }

    private enum Reading { None, Message, Contact, Ground, View, Logistics, Ops, Site, Base }
    private (Reading kind, long first, int second, int third, string label, string detail) last;

    public SatelliteMapReadout(RectTransform parent)
    {
        Text = AvText.Make(parent, "Selection readout", AvTextRole.ProseSmall);
        Text.raycastTarget = false;
        Text.enableWordWrapping = false;
        Text.overflowMode = TextOverflowModes.Ellipsis;
        Text.color = new Color32(194, 206, 214, 255);
    }

    internal void ResetObserver()
    {
        last = default;
        AvText.Set(Text, "");
    }

    // The console samples at 0.15 s. Format a new line only when something displayed changes.
    internal void Sync(DynamicMap map, SatelliteMode mode)
    {
        if (MapPicker.IsBusy && !string.IsNullOrEmpty(MapPicker.Prompt))
        {
            Message(MapPicker.Prompt);
            return;
        }
        if (mode == SatelliteMode.Ops) { ShowOps(); return; }

        MapIcon track = SatelliteOverlay.Hovered;
        if (track == null && map != null && map.selectedIcons.Count > 0)
            track = map.selectedIcons[0];
        bool visible = track is AirbaseMapIcon airport ? SatelliteOverlay.IsChartAirfield(map, airport) :
            track != null && track.iconImage != null && track.iconImage.isActiveAndEnabled && track.iconImage.color.a >= .02f;
        if (visible && (mode == SatelliteMode.Tactical || (map != null && track is UnitMapIcon transport && LogisticsMapOverlay.IsKnownTransport(transport, map.HQ))))
        {
            ShowTrack(map, track, mode);
            return;
        }
        if (mode == SatelliteMode.Logistics) { ShowLogistics(map); return; }
        ShowTactical(map);
    }

    private bool Changed(Reading kind, long first = 0, int second = 0, int third = 0, string label = null, string detail = null)
    {
        var next = (kind, first, second, third, label, detail);
        if (last == next) return false;
        last = next;
        return true;
    }

    private void Message(string value)
    {
        if (Changed(Reading.Message, label: value)) AvText.Set(Text, value);
    }

    private void ShowTrack(DynamicMap map, MapIcon track, SatelliteMode mode)
    {
        if (track is UnitMapIcon u && u.unit != null && map != null && map.HQ != null && u.unit.NetworkHQ != map.HQ &&
            (u.trackingInfo == null || !u.trackingInfo.Observed()))
        {
            Message(u.trackingInfo == null ? MfdStrings.Map.UnidentifiedContact : MfdStrings.Map.LastReportedContact);
            return;
        }

        // The native description includes mutable callsigns/cargo and has no change revision.
        // Refresh only the inspected contact, at most once every two seconds.
        if (!Changed(Reading.Contact, track.GetInstanceID(), (int)mode, (int)(Time.unscaledTime * .5f))) return;
        string info = track.GetInfoText() ?? "";
        int end = info.IndexOf('\n');
        if (end < 0) { AvText.Set(Text, info); return; }
        string title = info.Substring(0, end).TrimEnd('\r');
        if (mode == SatelliteMode.Logistics || track is AirbaseMapIcon)
        {
            int stop = info.IndexOf('\n', end + 1);
            string detail = info.Substring(end + 1, (stop < 0 ? info.Length : stop) - end - 1).Trim();
            if (detail.Length > 0) title = MfdStrings.ChartReadout.ContactDetail(title, detail);
        }
        AvText.Set(Text, title);
    }

    private void ShowTactical(DynamicMap map)
    {
        if (MfdTerrainRelief.TryInspectCursor(out GlobalPosition at, out float elevation))
        {
            if (elevation <= .01f) { Message(MfdStrings.Map.OpenWater); return; }
            string control = MfdStrings.Map.ControlUnavailable;
            ComMapOverlay overlay = ComMapOverlay.Active;
            if (map != null && map.HQ != null && overlay != null && overlay.HasControlData &&
                overlay.Grid != null && overlay.Grid.WorldToCell(at.x, at.z, out int col, out int row))
            {
                control = overlay.Grid.GetSectorControl(col, row) switch
                {
                    SectorControl.Friendly => MfdStrings.Map.FriendlyGround,
                    SectorControl.Hostile => MfdStrings.Map.HostileGround,
                    SectorControl.Contested => MfdStrings.Map.ContestedGround,
                    _ => MfdStrings.Map.NeutralGround
                };
            }
            int metres = Mathf.RoundToInt(elevation);
            if (Changed(Reading.Ground, metres, label: control))
                AvText.Set(Text, MfdStrings.ChartReadout.Ground(control, metres));
            return;
        }

        int heading = Mathf.RoundToInt(Mathf.Repeat(MfdTerrainRelief.Yaw, 360f)) % 360;
        int tenths = Mathf.RoundToInt(MfdTerrainRelief.Zoom * 10f);
        if (Changed(Reading.View, heading, tenths))
            AvText.Set(Text, MfdStrings.ChartReadout.View(heading, tenths * .1f));
    }

    private void ShowLogistics(DynamicMap map)
    {
        if (map == null || !GameAccess.TryGetLocalFaction(out FactionHQ own) || own != map.HQ || !float.IsFinite(own.factionFunds))
        {
            Message(MfdStrings.ChartReadout.FundsUnavailable);
            return;
        }

        // Match precision of the compact currency shown on the instrument.
        double amount = own.factionFunds;
        double magnitude = Math.Abs(amount);
        double step = magnitude >= 1e9 ? 1e7 : magnitude >= 1e6 ? 1e4 : magnitude >= 1e3 ? 100 : 1;
        long cash = (long)(Math.Round(amount / step, MidpointRounding.AwayFromZero) * step);
        if (Changed(Reading.Logistics, cash)) AvText.Set(Text, MfdStrings.ChartReadout.Funds(AvNum.Money(cash)));
    }

    private static string SiteName(WarOpsSiteKind kind) => kind switch
    {
        WarOpsSiteKind.Artillery => MfdStrings.Operations.ArtilleryBattery,
        WarOpsSiteKind.LaunchPad => MfdStrings.Operations.LaunchPad,
        WarOpsSiteKind.Satellite => MfdStrings.Operations.SatelliteLabel,
        WarOpsSiteKind.EwTruck => MfdStrings.Operations.EwTruckLabel,
        WarOpsSiteKind.DataCenter => MfdStrings.Operations.DataCenterLabel,
        WarOpsSiteKind.SofCamp => MfdStrings.Operations.SofCampLabel,
        _ => MfdStrings.Operations.OpsSiteLabel
    };

    private void ShowOps()
    {
        if (SatelliteOverlay.TryInspectOps(out WarOpsSiteView site))
        {
            float now = WarState.GameTime;
            bool live = site.Alive && site.ActiveUntil > now;
            string state = !site.Alive ? MfdStrings.ChartReadout.Lost :
                site.Phase == WarOpsSiteView.PhaseMoving ? MfdStrings.ChartReadout.Moving :
                site.Phase == WarOpsSiteView.PhaseSupply ? MfdStrings.ChartReadout.Resupplying :
                live ? (site.Stage == 1 ? MfdStrings.ChartReadout.Tasked : MfdStrings.ChartReadout.Active) :
                site.CooldownUntil > now ? MfdStrings.ChartReadout.Cooldown : MfdStrings.ChartReadout.Ready;
            string action = live ? site.ActiveActionLabel : null;
            int tier = site.Kind == WarOpsSiteKind.Satellite ? -1 : site.Tier;
            if (Changed(Reading.Site, (int)site.Kind, tier, label: state, detail: action))
                AvText.Set(Text, MfdStrings.ChartReadout.Site(SiteName(site.Kind), tier, state, action));
            return;
        }
        if (SatelliteOverlay.TryInspectBase(out WarOpsBaseView fob))
        {
            ShowBase(in fob);
            return;
        }
        int bases = SatelliteOverlay.OpsBaseCount, sites = SatelliteOverlay.OpsSiteCount, missions = SatelliteOverlay.OpsMissionCount;
        if (Changed(Reading.Ops, sites, missions, bases))
            AvText.Set(Text, MfdStrings.ChartReadout.OpsSummary(bases, sites, missions));
    }

    // "Your FOB · Maris Airport · Setting up · 3 trucks inbound · ETA 2:52"
    private void ShowBase(in WarOpsBaseView fob)
    {
        float now = WarState.GameTime;
        int seconds = fob.LastEta > now ? Mathf.CeilToInt(fob.LastEta - now) : 0;
        string state = fob.Phase == WarOpsBasePhase.Moving ? MfdStrings.ChartReadout.FobMoving
            : fob.Phase == WarOpsBasePhase.SettingUp ? MfdStrings.ChartReadout.FobSettingUp
            : fob.Phase == WarOpsBasePhase.Wrecked ? MfdStrings.ChartReadout.FobWrecked
            : MfdStrings.ChartReadout.FobOnline;
        string progress = fob.Phase == WarOpsBasePhase.Wrecked ? null
            : fob.Inbound > 0 ? MfdStrings.ChartReadout.Trucks(fob.Inbound) + (seconds > 0 ? " \u00b7 " + MfdStrings.ChartReadout.Eta(seconds) : string.Empty)
            : fob.Phase == WarOpsBasePhase.Moving && seconds > 0 ? MfdStrings.ChartReadout.Eta(seconds)
            : null;
        if (!Changed(Reading.Base, fob.Id, (int)fob.Phase | (fob.Inbound << 4), seconds, label: state, detail: progress)) return;
        string whose = fob.Own ? MfdStrings.ChartReadout.YourFob
            : fob.Side == WarState.LocalSide ? MfdStrings.ChartReadout.FriendlyFob : MfdStrings.ChartReadout.EnemyFob;
        string zone = WarState.TryGetZone(fob.ZoneId, out WarZoneView z) && !string.IsNullOrEmpty(z.Name) ? z.Name : MfdStrings.ChartReadout.OpenGround;
        AvText.Set(Text, MfdStrings.ChartReadout.Fob(whose, zone, state, progress));
    }
}
