using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Writes the relief map console's one-line readout: the contact, ground control and height under the cursor, faction
/// funds, or the state of an Ops site or FOB.
/// </summary>
internal sealed class SatelliteMapReadout
{
    internal TMP_Text Text { get; }

    private enum Reading { None, Message, Contact, Ground, View, Logistics, Ops, Site, Base }
    private (Reading kind, long first, int second, int third, string label, string detail) last;

    public SatelliteMapReadout(RectTransform parent)
    {
        Text = AvText.Make(parent, "Selection readout", AvTextRole.Prose);
        Text.raycastTarget = false;
        AvText.Fit(Text, true);
        Text.overflowMode = TextOverflowModes.Ellipsis;
        Text.color = AvInk.Ink;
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

        // Funds are in millions; the key is $100, the finest step the reading shows.
        long cash = (long)Math.Round(own.factionFunds * 10000.0);
        if (Changed(Reading.Logistics, cash)) AvText.Set(Text, MfdStrings.ChartReadout.Funds(UnitConverter.ValueReading(own.factionFunds)));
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
            int seconds = Mathf.Max(0, Mathf.CeilToInt((live ? site.ActiveUntil : site.CooldownUntil) - now));
            if (Changed(Reading.Site, (int)site.Kind, tier, seconds, state, action))
                AvText.Set(Text, MfdStrings.ChartReadout.Site(SiteName(site.Kind), tier, state, action, seconds));
            return;
        }
        if (SatelliteOverlay.TryInspectBase(out WarOpsBaseView fob))
        {
            ShowBase(in fob);
            return;
        }
        int bases = SatelliteOverlay.OpsBaseCount, sites = SatelliteOverlay.OpsSiteCount, missions = SatelliteOverlay.OpsMissionCount;
        int links = SatelliteOverlay.OpsLinkCount, launch = SatelliteOverlay.OpsLaunchSeconds;
        bool pending = SatelliteOverlay.AwaitingPass;
        if (Changed(Reading.Ops, ((long)launch << 32) | (uint)sites, missions, (bases << 16) | links, pending ? MfdStrings.ChartReadout.Tasked : null))
            AvText.Set(Text, MfdStrings.ChartReadout.OpsSummary(bases, sites, missions, links, launch, pending));
    }

    private void ShowBase(in WarOpsBaseView fob)
    {
        bool hostile = fob.Side != WarState.LocalSide;
        string whose = fob.Own ? MfdStrings.ChartReadout.YourFob
            : hostile ? MfdStrings.ChartReadout.EnemyFob : MfdStrings.ChartReadout.FriendlyFob;
        string zone = WarState.TryGetZone(fob.ZoneId, out WarZoneView z) && !string.IsNullOrEmpty(z.Name)
            ? z.Name : MfdStrings.ChartReadout.OpenGround;
        int seconds = Mathf.Max(0, Mathf.CeilToInt(fob.LastEta - WarState.GameTime));
        if (!Changed(Reading.Base, fob.Id, (int)fob.Phase | (fob.Inbound << 4), seconds, whose, zone)) return;
        if (hostile) { AvText.Set(Text, MfdStrings.ChartReadout.ContactDetail(whose, zone)); return; }
        string state = fob.Phase switch
        {
            WarOpsBasePhase.Moving => MfdStrings.ChartReadout.FobMoving,
            WarOpsBasePhase.SettingUp => MfdStrings.ChartReadout.FobSettingUp,
            WarOpsBasePhase.Wrecked => MfdStrings.ChartReadout.FobWrecked,
            _ => MfdStrings.ChartReadout.FobOnline,
        };
        string progress = fob.Inbound > 0 ? MfdStrings.ChartReadout.Trucks(fob.Inbound) : null;
        if (seconds > 0)
            progress = progress == null ? MfdStrings.ChartReadout.Eta(seconds) : progress + " · " + MfdStrings.ChartReadout.Eta(seconds);
        AvText.Set(Text, MfdStrings.ChartReadout.Fob(whose, zone, state, progress));
    }
}
