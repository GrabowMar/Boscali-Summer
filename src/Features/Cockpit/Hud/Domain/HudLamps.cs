using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal enum GearLamp { Unknown, Up, Down, Moving }

    internal enum LampState { Dark, On, Caution, Warning }

    internal struct SystemStates
    {
        public GearLamp Gear;
        public bool? FlightAssist, AutoHover, RadarEmitting, NightVision;

        public bool? Laser;

        public FuelState Fuel;
        public DamageState Damage;

        public float Heat;
        public bool AcesInbound;

        public string NvgLegend;
    }

    internal struct Lamp
    {
        public string Legend;
        public LampState State;
        public bool Flash;
        public bool Present;
    }

    internal static class HudLamps
    {
        public const int Count = 8;

        public const int Fuel = 0, Dmg = 1, Ace = 2, Gear = 3, Rdr = 4, Nvg = 5, Hovr = 6, FaOff = 7;

        public const float AceCaution = 0.75f;

        public const int NvgMaxLegend = 5;

        public static void Fill(in SystemStates s, Lamp[] lamps)
        {
            lamps[Fuel] = s.Fuel.Valid && (s.Fuel.Joker || s.Fuel.Bingo)
                ? new Lamp { Legend = s.Fuel.Bingo ? "BINGO" : "JOKER", Present = true, State = s.Fuel.Bingo ? LampState.Warning : LampState.Caution, Flash = s.Fuel.Bingo }
                : Mode("LASR", s.Laser, LampState.On);
            SystemsHeadline h = SystemsMath.Headline(s.Damage, default(FuelState));
            ScopeTone tone = SystemsMath.HeadlineTone(h, s.Damage);
            lamps[Dmg] = new Lamp
            {
                Legend = DamageWord(h), Present = s.Fuel.Valid,
                State = tone == ScopeTone.Red ? LampState.Warning : tone == ScopeTone.Amber ? LampState.Caution : LampState.Dark,
                Flash = h == SystemsHeadline.Fire,
            };
            lamps[Ace] = AceLamp(s.Heat, s.AcesInbound);
            lamps[Gear] = new Lamp
            {
                Legend = "GEAR", Present = s.Gear != GearLamp.Unknown,
                State = s.Gear == GearLamp.Down ? LampState.On : s.Gear == GearLamp.Moving ? LampState.Caution : LampState.Dark,
                Flash = s.Gear == GearLamp.Moving,
            };
            lamps[Rdr] = Mode("RDR", s.RadarEmitting, LampState.On);
            lamps[Nvg] = Mode(s.NightVision == true && s.NvgLegend != null && s.NvgLegend.Length <= NvgMaxLegend ? s.NvgLegend : "NVG", s.NightVision, LampState.On);
            lamps[Hovr] = Mode("HOVR", s.AutoHover, LampState.On);
            lamps[FaOff] = Mode("FA OFF", s.FlightAssist.HasValue ? !s.FlightAssist.Value : (bool?)null, LampState.On);
        }

        public static string DamageWord(SystemsHeadline h) =>
            h == SystemsHeadline.Fire ? "FIRE" : h == SystemsHeadline.EngineOut ? "ENG" : h == SystemsHeadline.FuelLeak ? "LEAK" : h == SystemsHeadline.Structure ? "STR" : "DMG";

        public static void Slot(int i, float w, out float x, out int row) { x = (i % 4) * (w / 4f); row = i / 4; }

        public static Lamp AceLamp(float heat, bool hunting) => new Lamp
        {
            Legend = "ACE", Present = !float.IsNaN(heat),
            State = !float.IsNaN(heat) && (heat >= AceCaution || hunting) ? LampState.Caution : LampState.Dark,
        };

        public static bool Drawn(LampState state, bool changed, bool showDark) => showDark || changed || state != LampState.Dark;

        private static Lamp Mode(string legend, bool? on, LampState lit) =>
            new Lamp { Legend = legend, Present = on.HasValue, State = on == true ? lit : LampState.Dark };
    }

    internal static class LampLine
    {
        public const float Marker = 0f, SlotGap = 10f, PackedGap = 14f, MinGap = 4f;

        public static float Width(int letters) => Marker + (float)Math.Ceiling(letters * 7.8f * BoscaliSummer.Core.Contracts.HudType.BoardBoost);

        public static float PlaceRight(ReadOnlySpan<float> widths, float right, bool slots, Span<float> xs)
        {
            if (widths.Length == 0) return right;
            float sum = 0f, gap = slots ? SlotGap : PackedGap;
            foreach (float w in widths) sum += w;
            int gaps = widths.Length - 1;
            if (gaps > 0 && sum + gaps * gap > right) gap = Math.Max(MinGap, (right - sum) / gaps);
            float x = right - sum - gaps * gap, left = x;
            for (int i = 0; i < widths.Length; i++) { xs[i] = x; x += widths[i] + gap; }
            return left;
        }
    }
}
