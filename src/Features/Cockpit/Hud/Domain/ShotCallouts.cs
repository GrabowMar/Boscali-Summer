using System;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal enum CalloutKind : byte { None, Missed, Decoyed, Hit, Destroyed }

    internal sealed class ShotCallouts
    {
        public const float PopS = 0.12f, HoldS = 1.5f, FadeS = 0.3f, LifeS = PopS + HoldS + FadeS, GuardS = 1f;

        private static readonly string[] Words = { "", "MISSED", "DECOYED", "HIT", "DESTROYED" };
        private static readonly AvIcon[] Icons = { AvIcon.None, AvIcon.Circle, AvIcon.Unlink, AvIcon.Target, AvIcon.Burst };

        public CalloutKind Kind { get; private set; }

        public string Sub { get; private set; }
        public float At { get; private set; } = float.NegativeInfinity;

        public int Streak { get; private set; }

        public int Version { get; private set; }

        public void Push(CalloutKind kind, string sub, float now)
        {
            if (kind == CalloutKind.None) return;
            bool live = Live(now);
            if (live && kind < Kind && now - At < GuardS) return;
            Streak = kind == CalloutKind.Destroyed ? (live && Kind == CalloutKind.Destroyed ? Streak + 1 : 1) : 0;
            Kind = kind;
            Sub = sub;
            At = now;
            Version++;
        }

        public bool Live(float now) => Kind != CalloutKind.None && now - At < LifeS;

        public void Clear()
        {
            Kind = CalloutKind.None;
            Streak = 0;
            Version++;
        }

        public static string Word(CalloutKind kind) => Words[(int)kind];

        public static AvIcon Icon(CalloutKind kind) => Icons[(int)kind];

        public static CalloutKind Of(ShotState state) =>
            state == ShotState.Hit ? CalloutKind.Hit : state == ShotState.Miss ? CalloutKind.Missed : state == ShotState.Defeated ? CalloutKind.Decoyed : CalloutKind.None;

        public static float Alpha(float age) => age < LifeS - FadeS ? 1f : Math.Max(0f, (LifeS - age) / FadeS);

        public static float Scale(float age) => age >= PopS ? 1f : 1.25f - 0.25f * Math.Max(0f, age) / PopS;
    }
}
