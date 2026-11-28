using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal enum StoreState : byte { Armed, Safe, Firing, Launch, Release, Reload, Empty }

    internal enum CmCellState : byte { Ready, Selected, Firing, Low, Empty, Dispense }

    internal static class StoresMath
    {
        public const float LowShare = 0.2f;

        public const float FireWordS = 0.9f;

        public const float CapLowShare = 0.2f;

        public const float TrendBand = 1f;

        public static StoreClass ClassOf(in WeaponFlags f)
        {
            if (f.Gun) return StoreClass.Gun;
            if (f.Energy) return StoreClass.Rail;
            if (f.Bomb) return StoreClass.Bomb;
            if (f.Jammer || f.Cargo) return StoreClass.Kit;
            if (f.Launcher) return StoreClass.Pod;
            if (f.Missile) return f.AntiSurface > f.AntiAir ? StoreClass.Agm : StoreClass.Aam;
            return StoreClass.Kit;
        }

        public static string ClassWord(StoreClass c)
        {
            switch (c)
            {
                case StoreClass.Gun: return "GUN";
                case StoreClass.Aam: return "AAM";
                case StoreClass.Agm: return "AGM";
                case StoreClass.Bomb: return "BOMB";
                case StoreClass.Pod: return "POD";
                case StoreClass.Rail: return "RAIL";
                default: return "KIT";
            }
        }

        public static void Pool(in StoresScope d, int index, out int total, out int max)
        {
            total = max = 0;
            if (d.Stations == null || index < 0 || index >= d.StationCount) return;
            string name = d.Stations[index].Name;
            for (int i = 0; i < d.StationCount; i++)
            {
                if (!ReferenceEquals(d.Stations[i].Name, name) && d.Stations[i].Name != name) continue;
                total += Math.Max(0, d.Stations[i].Ammo);
                max += Math.Max(0, d.Stations[i].Max);
            }
        }

        public static bool Empty(int total) => total <= 0;

        public static bool Low(int total, int max) => total > 0 && max > 0 && total <= max * LowShare + 1e-4f;

        public static float Fraction(int total, int max) => max > 0 ? Math.Min(1f, Math.Max(0f, (float)total / max)) : 0f;

        public static StoreState StateOf(in StoresScope d)
        {
            if (d.Selected < 0 || d.Selected >= d.StationCount) return StoreState.Armed;
            StoreStation s = d.Stations[d.Selected];
            if (s.Reloading) return StoreState.Reload;
            Pool(d, d.Selected, out int total, out _);
            if (s.FiredAgeS < FireWordS) return s.Class == StoreClass.Gun ? StoreState.Firing : s.Class == StoreClass.Bomb ? StoreState.Release : StoreState.Launch;
            if (total <= 0) return StoreState.Empty;
            return d.Safe ? StoreState.Safe : StoreState.Armed;
        }

        public static string Word(StoreState s)
        {
            switch (s)
            {
                case StoreState.Safe: return "SAFE";
                case StoreState.Firing: return "FIRING";
                case StoreState.Launch: return "LAUNCH";
                case StoreState.Release: return "RELEASE";
                case StoreState.Reload: return "RELOAD";
                case StoreState.Empty: return "EMPTY";
                default: return "ARMED";
            }
        }

        public static CmCellState CmStateOf(in CmStation s, bool call, bool firing)
        {
            if (call) return CmCellState.Dispense;
            if (firing) return CmCellState.Firing;
            CmLevel level = HudCm.Level(s);
            if (level == CmLevel.Empty) return CmCellState.Empty;
            if (level == CmLevel.Low) return CmCellState.Low;
            return s.Selected ? CmCellState.Selected : CmCellState.Ready;
        }

        public static bool Called(in CmStation s, byte call) => !s.Chargeable && (s.Mask & call) != 0;

        public static int Cued(int ammo, int targets, bool salvo) => ammo <= 0 || targets <= 0 ? 0 : salvo ? Math.Min(ammo, targets) : 1;

        public static bool ShowTargets(StoreClass c) => c == StoreClass.Aam || c == StoreClass.Agm || c == StoreClass.Bomb;

        public static bool ShowPips(StoreClass c, int max) => ShowTargets(c) && max > 1 && max <= StoresLayout.PipMax;

        public static bool HasHero(in StoresScope d) => d.Stations != null && d.Selected >= 0 && d.Selected < d.StationCount;

        public static bool HasPwr(in StoresScope d) => d.HasCap;

        public static bool HasExp(in StoresScope d) => d.CmCount > 0;

        public static ScopeTone ArmTone(StoreState s) => s == StoreState.Safe || s == StoreState.Reload || s == StoreState.Empty ? ScopeTone.Amber : ScopeTone.Hi;

        public static bool ArmFilled(StoreState s) => s != StoreState.Safe;

        public static ScopeTone RoundsTone(bool reloading, bool empty, bool low) => reloading ? ScopeTone.Ink : empty || low ? ScopeTone.Amber : ScopeTone.Hi;

        public static ScopeTone ArtTone(StoreState s, bool low) => low || s == StoreState.Reload || s == StoreState.Empty ? ScopeTone.Amber : s == StoreState.Safe ? ScopeTone.Dim : ScopeTone.Hi;

        public static ScopeTone ClassTone(StoreClass c) => c == StoreClass.Gun ? ScopeTone.Dim : ScopeTone.Ink;

        public static bool Magazine(StoreClass c, int max) => (c == StoreClass.Gun || c == StoreClass.Pod) && max > 1;

        public const float SpentArtAlpha = 0.4f;

        public const float SpentMarkAlpha = 0.8f;

        public static RailMark RailMarkOf(in StoreStation q, bool selected)
        {
            bool spent = q.Ammo <= 0 && !q.Reloading;
            return new RailMark(q.Reloading ? ScopeTone.Amber : selected ? ScopeTone.Hi : ScopeTone.Ink, spent ? SpentMarkAlpha : 1f, spent, selected || q.Reloading, selected);
        }

        public const float CellW = 7f, CellH = 10f, CellPitch = 9f;

        public const float UnlitTickX = 3f;

        public static int Cells(float width) => Math.Max(1, (int)Math.Floor((width + CellPitch - CellW) / CellPitch));

        public static int LitCells(float frac, int cells) => (int)Math.Floor((frac < 0f ? 0f : frac > 1f ? 1f : frac) * cells + 0.5f);

        public const float ShotMinShare = 0.04f, ShotMinKj = 5f, ShotMinRate = 100f;

        public const float ShotWordS = 1.1f;

        public static bool Shot(float before, float now, float seconds, float maxKj, out float drop)
        {
            drop = before - now;
            return drop >= Math.Max(ShotMinKj, maxKj * ShotMinShare) && drop >= ShotMinRate * Math.Max(seconds, 0.02f);
        }

        public static string StateWord(CmCellState s) =>
            s == CmCellState.Dispense ? "DISPENSE" : s == CmCellState.Firing ? "FIRING" : s == CmCellState.Low ? "LOW" : s == CmCellState.Selected ? "SEL" : null;

        public static ScopeTone CountTone(CmLevel l, bool selected) => l == CmLevel.Empty ? ScopeTone.Red : l == CmLevel.Low ? ScopeTone.Amber : selected ? ScopeTone.Hi : ScopeTone.Ink;

        public static float BarShare(in CmStation c) =>
            c.Chargeable ? Math.Max(0f, Math.Min(1f, c.Charge)) : c.Max > 0 ? Math.Max(0f, Math.Min(1f, c.Ammo / (float)c.Max)) : c.Ammo > 0 ? 1f : 0f;

        public static CapWord CapWordOf(float rateKjS, float fraction) =>
            rateKjS <= -TrendBand ? CapWord.Drain : rateKjS >= TrendBand ? CapWord.Charge : fraction >= 0.999f ? CapWord.Full : CapWord.Hold;

        public static bool CapLow(float kj, float max) => max > 0f && kj / max <= CapLowShare;
    }

    internal enum CapWord : byte { Hold, Full, Charge, Drain }

    internal readonly struct RailMark
    {
        public readonly ScopeTone Tone;
        public readonly float Alpha;
        public readonly bool Dashed, Bold, Bracketed;

        public RailMark(ScopeTone tone, float alpha, bool dashed, bool bold, bool bracketed) { Tone = tone; Alpha = alpha; Dashed = dashed; Bold = bold; Bracketed = bracketed; }
    }
}
