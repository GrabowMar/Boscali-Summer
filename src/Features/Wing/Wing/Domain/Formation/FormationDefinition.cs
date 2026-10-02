using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.Formation
{
    [Flags]
    internal enum FormationModifiers : byte { None = 0, TurnCompress = 1, Crossover = 2, TerrainFlatten = 4 }

    [Flags]
    internal enum FormationUse : byte { None = 0, Jet = 1, Rotary = 2, Escort = 4 }

    internal readonly struct SlotDef
    {
        public readonly float Right, Aft, Up, RollFollow;

        public SlotDef(float right, float aft, float up, float rollFollow = -1f)
        {
            Right = right;
            Aft = aft;
            Up = up;
            RollFollow = rollFollow;
        }
    }

    internal sealed class FormationDefinition
    {
        public string Id = "", Family = "", Name = "";
        public SlotDef[] Slots = Array.Empty<SlotDef>();

        public int[] Element = Array.Empty<int>();
        public FormationModifiers Modifiers;

        public FormationUse Use = FormationUse.Jet;
        public float SpacingMin = 40f, SpacingMax = 160f, SpacingDefault = 80f;

        public float ClampSpacing(float spacing) => Scalar.Clamp(spacing, SpacingMin, SpacingMax);
    }
}
