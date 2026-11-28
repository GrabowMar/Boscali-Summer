using System;

namespace BoscaliSummer.Core.Fx
{
    internal enum VisorClip : byte
    {
        PowerUp, Resync, Tick, Ok, Fault, Align, Online, Glitch, Emp, Warn, Wipe, Caret,
        MenuOpen, MenuMove, MenuSelect, MenuBack, MenuDeny, Yes, No,
    }

    internal enum VisorSoundClass : byte { Chatter, Cue, Accent }

    internal static class VisorSoundRules
    {
        public const float PitchSpread = 0.02f, DuckedCueGain = 0.5f;

        public const float ChatterGap = 1f / 8f;
        public const float GlitchGap = 0.15f;

        private static readonly string[] Names =
        {
            "visor-powerup", "visor-resync", "visor-tick", "visor-ok", "visor-fault", "visor-align", "visor-online", "visor-glitch", "visor-emp", "visor-warn", "visor-wipe", "visor-caret",
            "visor-menu-open", "visor-menu-move", "visor-menu-select", "visor-menu-back", "visor-menu-deny", "visor-yes", "visor-no",
        };
        private static readonly byte[] Counts = { 2, 1, 3, 1, 1, 1, 1, 3, 1, 1, 2, 2, 1, 3, 1, 1, 1, 1, 1 };

        public static string Name(VisorClip c) => Names[(int)c];
        public static int Variants(VisorClip c) => Counts[(int)c];

        public static VisorSoundClass ClassOf(VisorClip c)
        {
            switch (c)
            {
                case VisorClip.Tick: case VisorClip.Wipe: case VisorClip.Caret: case VisorClip.MenuMove: return VisorSoundClass.Chatter;
                case VisorClip.Warn: return VisorSoundClass.Accent;
                default: return VisorSoundClass.Cue;
            }
        }

        public static float MinGap(VisorClip c) =>
            c == VisorClip.Glitch ? GlitchGap : c == VisorClip.Ok ? 0.12f : c == VisorClip.Emp ? 0.28f : c == VisorClip.Warn ? 0.45f : ClassOf(c) == VisorSoundClass.Chatter ? ChatterGap : 0.05f;

        public static int NextVariant(int last, int count, uint seed)
        {
            if (count <= 1) return 0;
            int step = 1 + (int)(Mix(seed) % (uint)(count - 1));
            return ((last < 0 ? -1 : last) + step + count) % count;
        }

        public static float Pitch(uint seed) => 1f + ((Mix(seed + 0x9e3779b9u) & 0xFFFF) / 32767.5f - 1f) * PitchSpread;

        private static uint Mix(uint x)
        {
            x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
            return x;
        }
    }

    internal sealed class VisorSoundGate
    {
        private readonly float[] last = new float[Enum.GetValues(typeof(VisorClip)).Length];
        private float lastChatter = float.NegativeInfinity;

        public VisorSoundGate() { Reset(); }

        public void Reset()
        {
            for (int i = 0; i < last.Length; i++) last[i] = float.NegativeInfinity;
            lastChatter = float.NegativeInfinity;
        }

        public bool TryPass(VisorClip clip, float now, bool busy, out float gain)
        {
            gain = 1f;
            VisorSoundClass c = VisorSoundRules.ClassOf(clip);
            if (now - last[(int)clip] < VisorSoundRules.MinGap(clip)) return false;
            if (c == VisorSoundClass.Chatter)
            {
                if (busy || now - lastChatter < VisorSoundRules.ChatterGap) return false;
                lastChatter = now;
            }
            else if (c == VisorSoundClass.Cue && busy) gain = VisorSoundRules.DuckedCueGain;
            last[(int)clip] = now;
            return true;
        }
    }
}
