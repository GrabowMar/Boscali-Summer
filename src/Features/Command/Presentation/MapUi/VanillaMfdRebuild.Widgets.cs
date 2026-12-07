using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class VanillaMfdRebuild
{
    private readonly struct ButtonSpec
    {
        public readonly AvControl.Spec Spec;
        public readonly string Help;

        public ButtonSpec(string label, Action onClick, AvButtonStyle style = AvButtonStyle.Default,
            AvIcon icon = AvIcon.None, string help = null)
        {
            Spec = new AvControl.Spec(label, onClick, style, icon);
            Help = help;
        }
    }

    private static AvButtons MakeButtonBar(AvFlow page, params ButtonSpec[] items)
    {
        var specs = new AvControl.Spec[items.Length];
        for (int i = 0; i < items.Length; i++) specs[i] = items[i].Spec;
        AvButtons bar = page.Buttons(specs);
        for (int i = 0; i < items.Length; i++)
            if (!string.IsNullOrEmpty(items[i].Help)) bar.Controls[i].Help = items[i].Help;
        return bar;
    }

    private static AvControl[] MakeButtons(AvFlow page, params ButtonSpec[] items) =>
        MakeButtonBar(page, items).Controls;

    private static AvMetric[] MakeMetrics(AvConsole console, params (string Label, string Help)[] items)
    {
        var labels = new string[items.Length];
        for (int i = 0; i < items.Length; i++) labels[i] = items[i].Label;
        AvMetric[] result = console.Metrics(labels);
        for (int i = 0; i < result.Length; i++)
            if (!string.IsNullOrEmpty(items[i].Help))
                AvHelpTip.Attach(result[i].Rect.gameObject, items[i].Help);
        return result;
    }

    private readonly struct TaxonomyEntry
    {
        public readonly string Key, Alias, FilterNote, HudNote;
        public readonly AvIcon Glyph;

        public TaxonomyEntry(string key, AvIcon glyph, string filterNote, string hudNote = null, string alias = null)
        {
            Key = key;
            Alias = alias;
            Glyph = glyph;
            FilterNote = filterNote;
            HudNote = hudNote;
        }
    }

    private static readonly TaxonomyEntry[] CategorySpecs =
    {
        new TaxonomyEntry("FRIENDLY", AvIcon.Shield, "Friendly contacts"),
        new TaxonomyEntry("ENEMY", AvIcon.Skull, "Hostile contacts"),
        new TaxonomyEntry("AIRCRAFT", AvIcon.Plane, "Airborne tracks"),
        new TaxonomyEntry("MISSILES", AvIcon.ArrowUpRight, "Missiles in flight"),
        new TaxonomyEntry("GROUND", AvIcon.ChartArrows, "Vehicles & troops", alias: "VEHICLES"),
        new TaxonomyEntry("BUILDINGS", AvIcon.BuildingBank, "Bases & structures"),
        new TaxonomyEntry("SHIPS", AvIcon.Flag, "Naval contacts"),
    };

    private static readonly TaxonomyEntry[] VehicleSpecs =
    {
        new TaxonomyEntry("TRUCK", AvIcon.Stack2, "Supply trucks", "Supply trucks. Tap to toggle them in the HUD priority list."),
        new TaxonomyEntry("UGV", AvIcon.CurrentLocation, "Unmanned ground", "Unmanned vehicles. Tap to toggle them in the HUD priority list."),
        new TaxonomyEntry("LCV", AvIcon.Eye, "Light combat", "Light combat armor. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("AFV", AvIcon.Shield, "Armored vehicles", "Armored vehicles. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("MBT", AvIcon.ShieldLock, "Main battle tanks", "Heavy tanks. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("ART", AvIcon.Target, "Field artillery", "Field artillery. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("AAA", AvIcon.Bolt, "Anti-air guns", "Anti-air guns. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("IR SAM", AvIcon.Flame, "Heat-seeking SAM", "Heat-seeking SAMs. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("R SAM", AvIcon.Antenna, "Radar-guided SAM", "Radar-guided SAMs. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("RADAR", AvIcon.Radar2, "Search radars", "Search radars. Tap to toggle it in the HUD priority list.", alias: "RDR"),
    };

    private static readonly TaxonomyEntry[] BuildingSpecs =
    {
        new TaxonomyEntry("CIVILIAN", AvIcon.User, null, "Civilian sites. Listed gives them full-size HUD markers; unlisted keeps them minimised."),
        new TaxonomyEntry("INDUSTRY", AvIcon.BuildingBank, null, "Industrial plants. Tap to toggle them in the HUD priority list."),
        new TaxonomyEntry("EW RADAR", AvIcon.Radar2, null, "Early warning radar. Tap to toggle it in the HUD priority list.", alias: "RDR"),
        new TaxonomyEntry("DEPOT", AvIcon.Database, null, "Fuel and supply depots. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("HANGAR", AvIcon.Plane, null, "Hangars and shelters. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("FORTIFY", AvIcon.Shield, null, "Fortifications. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("MUNITIONS", AvIcon.Flame, null, "Munitions stores. Tap to toggle it in the HUD priority list.", alias: "AMMO"),
    };

    private static int FindTaxonomy(TaxonomyEntry[] table, string label, int indexFallback = -1)
    {
        if (!string.IsNullOrEmpty(label))
        {
            for (int i = 0; i < table.Length; i++)
                if (label == table[i].Key || label == table[i].Alias) return i;
        }
        return indexFallback >= 0 && indexFallback < table.Length ? indexFallback : -1;
    }

    private static AvIcon CategoryGlyph(string label, AvIcon fallback)
    {
        int i = FindTaxonomy(CategorySpecs, label);
        return i >= 0 ? CategorySpecs[i].Glyph : fallback;
    }

    private static AvIcon VehicleGlyph(string label, int index)
    {
        int i = FindTaxonomy(VehicleSpecs, label, index);
        return i >= 0 ? VehicleSpecs[i].Glyph : AvIcon.Circle;
    }

    private static AvIcon BuildingGlyph(string label, int index)
    {
        int i = FindTaxonomy(BuildingSpecs, label, index);
        return i >= 0 ? BuildingSpecs[i].Glyph : AvIcon.BuildingBank;
    }

    private static string FilterNote(string label)
    {
        int c = FindTaxonomy(CategorySpecs, label);
        if (c >= 0) return CategorySpecs[c].FilterNote;
        int v = FindTaxonomy(VehicleSpecs, label);
        return v >= 0 ? VehicleSpecs[v].FilterNote : null;
    }

    private static string DefinitionClassWord(UnitDefinition def, bool plural, string fallback)
    {
        if (def == null) return fallback;
        switch (def.GetType().Name)
        {
            case "AircraftDefinition": return "AIRCRAFT";
            case "MissileDefinition": return plural ? "MISSILES" : "MISSILE";
            case "VehicleDefinition": return plural ? "VEHICLES" : "VEHICLE";
            case "BuildingDefinition": return plural ? "BUILDINGS" : "STRUCTURE";
            case "ShipDefinition": return plural ? "SHIPS" : "SHIP";
            default: return fallback;
        }
    }
}
