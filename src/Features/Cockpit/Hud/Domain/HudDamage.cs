using System;

namespace BoscaliSummer.Features.Hud.Domain
{
    [Flags]
    internal enum DamageFlags : byte { None = 0, EngineDamaged = 1, FuelLeak = 2, Fire = 4 }

    internal struct DamageState
    {
        public DamageFlags Flags;

        public int Engines, EnginesOut;

        public float DetachedRatio;

        public byte EngineSlots, EngineOut, Leak, Fire, WingLoss;
    }

    [Flags]
    internal enum ZoneSide : byte { None = 0, Left = 1, Centre = 2, Right = 4 }

    internal static class HudDamage
    {
        public const int MaxLamps = 4;

        public const float StructureCaution = 0.10f, StructureWarning = 0.25f;

        public static int Fill(in DamageState s, Lamp[] lamps)
        {
            int n = 0;
            if ((s.Flags & DamageFlags.Fire) != 0) lamps[n++] = new Lamp { Legend = "FIRE", Present = true, State = LampState.Warning, Flash = true };
            bool engineOut = s.EnginesOut > 0;
            if (engineOut && n < MaxLamps)
                lamps[n++] = new Lamp
                {
                    Legend = s.Engines > 1 && s.EnginesOut < s.Engines ? "ENG " + s.EnginesOut + " OUT" : "ENG OUT",
                    Present = true, State = LampState.Warning,
                };
            if ((s.Flags & DamageFlags.FuelLeak) != 0 && n < MaxLamps) lamps[n++] = new Lamp { Legend = "FUEL LEAK", Present = true, State = LampState.Caution };
            if (s.DetachedRatio >= StructureCaution && n < MaxLamps)
            {
                int left = (int)Math.Round((1f - Math.Min(1f, s.DetachedRatio)) * 100f, MidpointRounding.AwayFromZero);
                lamps[n++] = new Lamp
                {
                    Legend = "STR " + left + "%", Present = true,
                    State = s.DetachedRatio >= StructureWarning ? LampState.Warning : LampState.Caution,
                };
            }
            if ((s.Flags & DamageFlags.EngineDamaged) != 0 && !engineOut && n < MaxLamps)
                lamps[n++] = new Lamp { Legend = "ENG DMG", Present = true, State = LampState.Caution };
            for (int i = n; i < lamps.Length; i++) lamps[i] = default;
            return n;
        }
    }
}
