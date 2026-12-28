using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Fills the fact rows of the map's right-click card for a point on the ground: who holds it, terrain height, distance and
/// ETA from you, known air defence rings and last recon.
/// </summary>
internal static class MapContextRead
{
    private const float DefaultAgl = 1000f;
    private const float ReconRadius = 1500f;

    internal static Color Fill(DynamicMap map, GlobalPosition ground, GlobalPosition? mark, List<MapMenuRow> rows)
    {
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Dim);
        Color danger = AvStyleHost.FuiColor("danger", AvTheme.Alert);
        Color ready = AvStyleHost.FuiColor("ready", AvTheme.Accent);
        rows.Clear();

        FactionHQ hq = map != null ? map.HQ : null;
        int observer = hq != null ? hq.GetInstanceID() : 0;
        float strength = 0f;
        bool read = hq != null && TheaterState.TryGetHoldStrength(observer, ground.x, ground.z, out strength);
        Color tone;
        string holder;
        switch (MapFix.Classify(read, strength))
        {
            case MapFix.Hold.Friendly: holder = MfdStrings.Chrome.HoldFriendly; tone = AvStyleHost.FuiColor("friendly", AvTheme.Friendly); break;
            case MapFix.Hold.Hostile: holder = MfdStrings.Chrome.HoldHostile; tone = danger; break;
            case MapFix.Hold.Contested: holder = MfdStrings.Chrome.HoldContested; tone = AvStyleHost.FuiColor("caution", AvTheme.Warning); break;
            case MapFix.Hold.Unclaimed: holder = MfdStrings.Chrome.HoldUnclaimed; tone = muted; break;
            default: holder = MfdStrings.Chrome.NoDataDash; tone = muted; break;
        }
        rows.Add(new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyGround, Value = holder, Tone = tone });

        string fix = MfdStrings.Chrome.FixCoordsKm(AvNum.Fixed(ground.x / 1000f, 1), AvNum.Fixed(ground.z / 1000f, 1));
        rows.Add(new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyFix, Value = fix, Tone = ink });
        if (MfdTerrainRelief.TryElevation(ground, out float elevation))
            rows.Add(new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyTerrain, Value = MfdStrings.Chrome.ElevationMeters(AvNum.Fixed(elevation, 0)), Tone = ink });

        float agl = DefaultAgl;
        if (GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled)
        {
            GlobalPosition own = aircraft.GlobalPosition();
            rows.Add(new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyFromYou, Value = MfdMapInteractions.LegText(own, ground), Tone = ink });
            int eta = MapFix.EtaSeconds(MapFix.Range(own.x, own.z, ground.x, ground.z), aircraft.speed);
            if (eta >= 0)
                rows.Add(new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyEta, Value = MfdStrings.Chrome.EtaAtSpeed(MfdChromeLay.TwoDigits(eta / 60), MfdChromeLay.TwoDigits(eta % 60)), Tone = ink });
            agl = Mathf.Max(0f, aircraft.radarAlt);
        }
        if (mark.HasValue)
            rows.Add(new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyFromMark, Value = MfdMapInteractions.LegText(mark.Value, ground),
                Tone = AvStyleHost.FuiColor("select", AvTheme.Accent) });
        if (LandingZoneState.Available && LandingZoneState.TryGetLocal(out GlobalPosition lz))
            rows.Add(new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyFromLz, Value = MfdMapInteractions.LegText(lz, ground),
                Tone = AvStyleHost.FuiColor("friendly", AvTheme.Friendly) });

        if (TheaterState.TryGetUrbanSiege(out TheaterState.IUrbanSiegeHandler urban) &&
            urban.TryGetZoneAt(ground, hq, out UrbanZoneSummary u) && (u.UrbanTier >= 1 || u.IntactStrongpoints > 0))
        {
            string tierWord = u.UrbanTier >= 3 ? MfdStrings.Chrome.UrbanMetro : u.UrbanTier == 2 ? MfdStrings.Chrome.UrbanCity : u.UrbanTier == 1 ? MfdStrings.Chrome.UrbanTown : MfdStrings.Chrome.UrbanZone;
            string val = MfdStrings.Chrome.UrbanSummary(tierWord, u.IntactStrongpoints, Mathf.Max(u.InitialStrongpoints, u.IntactStrongpoints), Mathf.RoundToInt(u.SiegeFloor * 100f));
            rows.Add(new MapMenuRow
            {
                Key = MfdStrings.Chrome.CtxKeyUrban,
                Value = val,
                Tone = u.IsHostile ? AvStyleHost.FuiColor("caution", AvTheme.Warning) : ready
            });
        }

        ThreatPictureService picture = ThreatPictureService.Active;
        if (hq == null || picture == null) return tone;
        if (!picture.IsReady(observer))
        {
            rows.Add(new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyAirDef, Value = MfdStrings.Chrome.NoDataDash, Tone = muted });
            return tone;
        }

        string at = MfdStrings.Chrome.AglSuffix(AvNum.Fixed(Mathf.Round(agl / 10f) * 10f, 0));
        if (picture.TryGetCoverage(observer, ground.x, ground.z, agl, out _, out int rings) && rings >= 0)
            rows.Add(rings > 0
                ? new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyAirDef, Value = MfdStrings.Chrome.AirDefRings(rings, at), Tone = danger }
                : new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyAirDef, Value = MfdStrings.Chrome.AirDefNoneKnown(at), Tone = ready });
        else rows.Add(new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyAirDef, Value = MfdStrings.Chrome.NoDataDash, Tone = muted });

        if (!picture.TryGetAreaIntel(observer, ground.x, ground.z, ReconRadius, out AreaIntel intel)) return tone;
        rows.Add(intel.Scouted
            ? new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyRecon, Value = MfdStrings.Chrome.ReconEyesOn(TheaterReadout.Age(intel.LastObservedAgeSeconds)), Tone = ready }
            : float.IsNaN(intel.LastObservedAgeSeconds)
                ? new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyRecon, Value = MfdStrings.Chrome.ReconNeverObserved, Tone = muted }
                : new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyRecon, Value = MfdStrings.Chrome.ReconLastSeen(TheaterReadout.Age(intel.LastObservedAgeSeconds)), Tone = ink });
        if (intel.Power > 0f)
            rows.Add(new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyEnemy, Value = MfdStrings.Chrome.EnemyGroundForce + (intel.AntiTank > 0f ? MfdStrings.Chrome.EnemyTagAt : "") +
                (intel.AirDefence > 0f ? MfdStrings.Chrome.EnemyTagAd : "") + (intel.Artillery > 0f ? MfdStrings.Chrome.EnemyTagArty : ""), Tone = danger });
        return tone;
    }
}
