using System;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Presentation.Scope
{
    internal sealed partial class StoresHeader
    {
        private StoresScope d;
        private bool live, primed, capPrimed;
        private float now;
        private readonly int[] cmLast = new int[HudCm.MaxStations], cmFired = new int[HudCm.MaxStations];
        private readonly float[] cmUntil = new float[HudCm.MaxStations];

        private float capLast, capLastAt, shotKj, shotAt = float.NegativeInfinity, shotFrom;

        public readonly ArtSlot[] Art = new ArtSlot[ArtSlots];
        public const int ArtSlots = CmArtStart + HudCm.MaxStations;
        private const int HeroLit = 0, HeroSpent = 1, CmArtStart = 2;

        public bool WeaponDrawn, CmDrawn, CapDrawn;

        public bool Beat { get; private set; }

        public bool HasWeapon => live && StoresMath.HasHero(d);

        public bool HasCm => live && StoresMath.HasExp(d);

        public bool HasCap => live && StoresMath.HasPwr(d);

        public void Poll(float time, byte call)
        {
            now = time;
            live = ScopeFeeds.TryRead(out d);
            if (!live) { primed = capPrimed = false; return; }
            d.Call |= call;
            for (int i = 0; i < d.CmCount && i < cmLast.Length; i++)
            {
                int ammo = d.Cm[i].Ammo;
                if (primed && ammo < cmLast[i] && !d.Cm[i].Chargeable) { cmFired[i] = cmLast[i] - ammo; cmUntil[i] = now + 0.45f; }
                cmLast[i] = ammo;
            }
            primed = true;
            if (!d.HasCap) { capPrimed = false; return; }
            float max = d.CapMaxKj > 0f ? d.CapMaxKj : Math.Max(1f, d.CapKj);
            if (capPrimed && StoresMath.Shot(capLast, d.CapKj, now - capLastAt, max, out float drop)) { shotKj = drop; shotAt = now; shotFrom = capLast / max; }
            capLast = d.CapKj;
            capLastAt = now;
            capPrimed = true;
        }

        public void Clear()
        {
            live = primed = capPrimed = false;
            WeaponDrawn = CmDrawn = CapDrawn = Beat = false;
            shotAt = float.NegativeInfinity;
            for (int i = 0; i < Art.Length; i++) Art[i] = default;
        }

        public void Paint(ScopeCanvas g, in BoardGeometry geo, bool stackLayout, int declutterLevel, float clock, bool flashOn, bool storesShown)
        {
            WeaponDrawn = CmDrawn = CapDrawn = false;
            for (int i = 0; i < Art.Length; i++) Art[i] = default;
            bool beat = false;
            if (!live) { Beat = false; return; }
            now = clock;
            if (HasWeapon && geo.Wpn.Present)
            {
                PaintHero(g, geo.Wpn, flashOn);
                WeaponDrawn = true;
                beat |= d.InRange;
            }
            if (HasCm && geo.Cm.Present)
            {
                beat |= PaintExp(g, geo.Cm, flashOn);
                CmDrawn = true;
            }
            if (HasCap && geo.Sys.Present && storesShown)
            {
                beat |= PaintPower(g, geo.Sys);
                CapDrawn = true;
            }
            Beat = beat;
        }

        private static int Put(Span<char> buf, int n, ReadOnlySpan<char> s)
        {
            for (int i = 0; i < s.Length && n < buf.Length; i++) buf[n++] = s[i];
            return n;
        }
    }
}
