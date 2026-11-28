using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal sealed class FuelEndurance
    {
        public const float RateTau = 60f, ReserveFraction = 0.1f, ClearMargin = 0.05f, MinSpeed = 50f, JokerMargin = 0.15f;

        public const float CautionLevel = 0.25f, WarningLevel = 0.10f;

        private float lastFuel = float.NaN, rate = float.NaN, need;

        public bool Bingo { get; private set; }
        public bool Joker { get; private set; }

        public bool JokerNow { get; private set; }

        public float EnduranceSeconds => float.IsNaN(rate) || rate <= 0f || float.IsNaN(lastFuel) ? float.PositiveInfinity : lastFuel / rate;

        public float Need => need;

        public bool HasNeed { get; private set; }

        public bool Update(float fuel, float distanceToField, float cruiseSpeed, float dt, bool afterburner = false)
        {
            JokerNow = false;
            if (!float.IsNaN(lastFuel) && dt > 0f && !afterburner)
            {
                float instant = Math.Max(0f, (lastFuel - fuel) / dt);
                rate = float.IsNaN(rate) ? instant : rate + (instant - rate) * Math.Min(1f, dt / RateTau);
            }
            lastFuel = fuel;
            if (float.IsNaN(distanceToField))
            {
                Bingo = Joker = HasNeed = false;
                return false;
            }
            if (float.IsNaN(rate) || rate <= 0f) return false;
            float needed = rate * distanceToField / Math.Max(cruiseSpeed, MinSpeed) + ReserveFraction;
            need = needed;
            HasNeed = true;
            if (Joker && fuel > needed + JokerMargin + ClearMargin) Joker = false;
            if (!Joker && fuel < needed + JokerMargin)
            {
                Joker = true;
                JokerNow = fuel >= needed;
            }
            if (Bingo && fuel > needed + ClearMargin) Bingo = false;
            if (Bingo || fuel >= needed) return false;
            Bingo = true;
            return true;
        }

        public void Reset()
        {
            lastFuel = rate = float.NaN;
            need = 0f;
            Bingo = Joker = JokerNow = HasNeed = false;
        }

        public static HudTone Tone(float level, bool bingo, bool joker)
        {
            if (bingo || (float.IsFinite(level) && level <= WarningLevel)) return HudTone.Warning;
            if (joker || (float.IsFinite(level) && level <= CautionLevel)) return HudTone.Caution;
            return HudTone.Info;
        }
    }

    internal struct FuelState
    {
        public bool Valid;

        public float Level;

        public float EnduranceS;
        public bool Bingo, Joker;

        public string Field;
        public float FieldM;

        public float FieldRelDeg;

        public float FieldBearingDeg;

        public bool HasNeed;
        public float Need;
        public HudTone Tone;
    }

    internal static class FuelText
    {
        public static string Legend(bool bingo, bool joker, HudTone tone) =>
            bingo ? "BINGO" : joker ? "JOKER" : tone != HudTone.Info ? "LOW" : "FUEL";
    }
}
