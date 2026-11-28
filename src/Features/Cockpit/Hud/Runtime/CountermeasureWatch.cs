using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Presentation;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope.Pages;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class CountermeasureWatch
    {
        private const float RescanSeconds = 5f;

        private static readonly Comparison<Countermeasure> ByName = (a, b) =>
            a == null || b == null ? (a == null ? (b == null ? 0 : 1) : -1) : string.CompareOrdinal(a.displayName, b.displayName);

        private static readonly AccessTools.FieldRef<RadarJammer, float> JamIntensity = FieldRefs.OrNull<RadarJammer, float>("jamIntensityPrev");

        private const float JamOn = 0.01f;

        private readonly CmStation[] stations = new CmStation[HudCm.MaxStations];
        private readonly string[] names = new string[HudCm.MaxStations];
        private Aircraft watched;
        private float nextScan;
        private readonly List<Countermeasure> parts = new List<Countermeasure>();
        private int[] partStation = Array.Empty<int>();
        private int stationCount;

        public void Read(Aircraft aircraft, BoardFrame frame)
        {
            frame.CmCount = 0;
            if (aircraft == null)
            {
                watched = null;
                parts.Clear();
                stationCount = 0;
                return;
            }
            float now = Time.unscaledTime;
            Countermeasure active = AircraftReadout.ActiveCountermeasure(aircraft);
            if (aircraft != watched || (active != null && !parts.Contains(active)) || NeedsScan(now)) Scan(aircraft, now);
            for (int i = 0; i < stationCount; i++)
            {
                frame.Cm[i] = stations[i];
                frame.Cm[i].Ammo = 0;
                frame.Cm[i].Active = false;
            }
            for (int i = 0; i < parts.Count; i++)
            {
                if (partStation[i] < 0 || parts[i] == null) continue;
                frame.Cm[partStation[i]].Ammo += parts[i].ammo;
                if (parts[i] is RadarJammer jammer && NativeRefs.Get(JamIntensity, jammer) > JamOn) frame.Cm[partStation[i]].Active = true;
            }

            float charge = Mathf.Clamp01(aircraft.GetPowerSupply() != null ? aircraft.GetPowerSupply().GetCharge() : 0f);
            for (int i = 0; i < stationCount; i++)
                if (frame.Cm[i].Chargeable) frame.Cm[i].Charge = charge;

            for (int i = 0; active != null && i < stationCount; i++)
                frame.Cm[i].Selected = names[i] == active.displayName;
            frame.CmCount = stationCount;
        }

        private bool NeedsScan(float now)
        {
            if (now >= nextScan) return true;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] == null) return true;
            return false;
        }

        private void Scan(Aircraft aircraft, float now)
        {
            watched = aircraft;
            nextScan = now + RescanSeconds;
            aircraft.GetComponentsInChildren(true, parts);
            AircraftReadout.AddRegisteredCountermeasures(aircraft, parts);
            parts.Sort(ByName);
            if (partStation.Length < parts.Count) partStation = new int[parts.Count];
            stationCount = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                partStation[i] = -1;
                Countermeasure part = parts[i];
                if (part == null) continue;
                int s = stationCount - 1;
                if (s < 0 || names[s] != part.displayName)
                {
                    if (stationCount == HudCm.MaxStations) continue;
                    s = stationCount++;
                    names[s] = part.displayName;
                    stations[s] = default;
                }
                if (stations[s].Icon == 0) stations[s].Icon = StoreIcons.Id(part.displayImage);
                stations[s].Max += MaxOf(part);
                stations[s].Chargeable |= part.chargeable;
                stations[s].Mask |= MaskOf(part.GetThreatTypes());
                partStation[i] = s;
            }
            for (int s = 0; s < stationCount; s++)
                stations[s].Tag = HudCm.TagOf(stations[s].Mask, stations[s].Chargeable, names[s]);
            InCycleOrder(aircraft);
        }

        private readonly string[] cycle = new string[8];
        private readonly int[] rank = new int[HudCm.MaxStations], order = new int[HudCm.MaxStations], moved = new int[HudCm.MaxStations];
        private readonly CmStation[] sorted = new CmStation[HudCm.MaxStations];
        private readonly string[] sortedNames = new string[HudCm.MaxStations];

        private void InCycleOrder(Aircraft aircraft)
        {
            int known = AircraftReadout.CountermeasureOrder(aircraft, cycle);
            for (int s = 0; s < stationCount; s++) rank[s] = HudCm.CycleRank(names[s], cycle, known);
            HudCm.CycleOrder(rank, stationCount, order);
            for (int k = 0; k < stationCount; k++)
            {
                sorted[k] = stations[order[k]];
                sortedNames[k] = names[order[k]];
                moved[order[k]] = k;
            }
            for (int k = 0; k < stationCount; k++) { stations[k] = sorted[k]; names[k] = sortedNames[k]; }
            for (int i = 0; i < parts.Count; i++) if (partStation[i] >= 0) partStation[i] = moved[partStation[i]];
        }

        private static int MaxOf(Countermeasure part) =>
            part is FlareEjector flares ? flares.GetMaxAmmo()
            : part is ChaffEjector chaff ? chaff.GetMaxAmmo()
            : part is ICountermeasureCapacity custom ? custom.MaxAmmo
            : part.chargeable ? 1 : 0;

        private static byte MaskOf(List<string> threatTypes)
        {
            bool ir = false, radar = false;
            for (int i = 0; threatTypes != null && i < threatTypes.Count; i++)
            {
                string t = threatTypes[i];
                if (t == "IR") ir = true;
                else if (t == "ARH" || t == "SARH") radar = true;
            }
            return HudCm.MaskOf(ir, radar);
        }
    }
}
