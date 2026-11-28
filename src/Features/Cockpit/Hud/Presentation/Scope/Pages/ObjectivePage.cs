using System;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation.Scope.Pages
{
    internal sealed partial class ObjectivePage : ScopePageBase
    {
        private const int TrailPoints = 13;
        private const float TrailEvery = 0.35f, EnvelopeFlash = 3f, DoneSeconds = 1.5f;

        private ObjectiveScope d;
        private bool live, strip, primed, inSam, inGun, wasInEnvelope;
        private float now, trailAt, rangeKm;
        private readonly float[] trailX = new float[TrailPoints], trailZ = new float[TrailPoints];
        private int trailN, trailId, lastCurrent;
        private float doneAt = float.NegativeInfinity, strikeDoneAt = float.NegativeInfinity, samAt = float.NegativeInfinity;
        private string doneWord;

        private string subText, lineText, moneyText, xpText, multText, totalText, zoneText, headlineText;
        private readonly string[] nextLines = new string[3], lostLines = new string[5];
        private string lostSource;
        private int lostCount;
        private int subKey = -1, lineKey = -1, moneyKey = -1, xpKey = -1, totalKey = -1, zoneKey = -1, headlineKey = -1, nextCount;
        private string nextSource;
        private float multKey = -1f;
        private ScopeTone headlineTone;
        private bool headlineFlash;
        private string aglText, aglSub, samSub, phaseSub;
        private int aglKey = int.MinValue, aglSubKey = int.MinValue, samSubKey = int.MinValue, phaseSubKey = int.MinValue;
        private readonly char[] scratch = new char[24];
        private readonly float[] aglTicks = new float[1];

        public override ScopePage Id => ScopePage.Objective;

        public override string Title => "OBJECTIVE";

        public override string IdleWord => "NO OBJECTIVE";

        public override string IdleHint => "NO CONTRACT SELECTED FOR THE HUD";

        public override bool Fast => live;

        public override bool HasStrip => strip;

        public override bool Poll(in ScopeEnv env)
        {
            now = env.Now;
            units = env.Units;
            if (!ScopeFeeds.TryRead(out d) || d.Id == 0) { Forget(); return false; }
            live = true;
            strip = d.Phases != null && d.PhaseCount > 0;

            if (d.Id != trailId) NewContract();
            if (trailN == 0 || now - trailAt >= TrailEvery) Sample();
            ReadAir(env);
            Phases();
            ReadHeadline(env.Units);
            primed = true;
            return true;
        }

        public override bool Lamp(string legend, out LampState state, out bool flash, out string text)
        {
            state = LampState.Caution;
            flash = true;
            text = null;
            if (live && inSam && legend == "SPK") return true;
            state = LampState.Dark;
            flash = false;
            return false;
        }

        private void Forget()
        {
            live = strip = primed = inSam = inGun = wasInEnvelope = false;
            trailId = 0;
            trailN = 0;
        }

        private void NewContract()
        {
            trailId = d.Id;
            trailN = 0;
            rangeKm = 0f;
            primed = false;
            lastCurrent = d.Current;
            doneAt = strikeDoneAt = samAt = float.NegativeInfinity;
            subKey = lineKey = totalKey = zoneKey = headlineKey = -1;
            nextSource = null;
            wasInEnvelope = false;
        }

        private void Sample()
        {
            if (trailN == TrailPoints)
            {
                Array.Copy(trailX, 1, trailX, 0, TrailPoints - 1);
                Array.Copy(trailZ, 1, trailZ, 0, TrailPoints - 1);
                trailN--;
            }
            trailX[trailN] = d.OwnX;
            trailZ[trailN] = d.OwnZ;
            trailN++;
            trailAt = now;
        }

        private void ReadAir(in ScopeEnv env)
        {
            bool sam = false, gun = false;
            int nearest = -1;
            float best = float.MaxValue;
            for (int i = 0; i < d.RingCount; i++)
            {
                SamExposure e = ObjectiveMath.Expose(d.Rings[i], d.OwnX, d.OwnZ, d.OwnAgl);
                if (!e.Inside) continue;
                if (ObjectiveMath.Radar(d.Rings[i])) sam = true; else gun = true;
                if (e.DistanceM < best) { best = e.DistanceM; nearest = i; }
            }
            if ((sam || gun) && !wasInEnvelope && primed)
            {
                SamExposure e = ObjectiveMath.Expose(d.Rings[nearest], d.OwnX, d.OwnZ, d.OwnAgl);
                bool radar = ObjectiveMath.Radar(d.Rings[nearest]);
                env.Notice?.Invoke(radar ? "sam" : "gun", HudTone.Caution, "IN " + ObjectiveMath.Kind(d.Rings[nearest].Kind) + " ENVELOPE - " + ScopeStr.Distance("", e.DistanceM, env.Units, 12).ToString(),
                    radar && e.MaskM > 0f ? "BELOW " + (int)Math.Ceiling(AvUnitTable.Altitude(e.MaskM, env.Units)) + (env.Units == AvUnits.Imperial ? " FT" : " M") + " IS MASKED" : null);
            }
            if (sam && !inSam) samAt = now;
            wasInEnvelope = sam || gun;
            inSam = sam;
            inGun = gun;
        }

        private void Phases()
        {
            if (d.Current != lastCurrent)
            {
                if (primed && d.Current > lastCurrent && lastCurrent >= 0 && d.Phases != null && lastCurrent < d.Phases.Length)
                {
                    doneAt = now;
                    doneWord = d.Phases[lastCurrent].Title + " DONE";
                    if (d.Phases[lastCurrent].Title == "STRIKE") strikeDoneAt = now;
                }
                lastCurrent = d.Current;
            }
        }

        private bool StrikeDone => d.Phases != null && d.PhaseCount > 1 && d.Phases[0].Status == ObjectivePhaseStatus.Done && d.Phases[0].Title == "STRIKE";

        private void ReadHeadline(AvUnits units)
        {
            ObjectiveLine line = ObjectiveMath.Line(d);
            float edge = d.HasMarker ? Math.Max(0f, ObjectiveMath.Distance(d.OwnX, d.OwnZ, d.X, d.Z) - d.Radius) : 0f;
            bool inZone = edge <= 0f;
            string text;
            int key;
            ScopeTone tone = Hi;
            bool flash = false;
            if (inSam) { key = 1; text = "SAM ENV"; tone = Amber; flash = now < samAt + EnvelopeFlash; }
            else if (line == ObjectiveLine.NoSightline) { key = 2; text = "NO LOS"; tone = Amber; flash = true; }
            else if (line == ObjectiveLine.TooLow) { key = 3; text = "TOO LOW"; tone = Amber; flash = true; }
            else if (line == ObjectiveLine.NoTrack) { key = 4; text = "NO TRACK"; tone = Amber; flash = true; }
            else if (line == ObjectiveLine.ContactLost) { key = 5; text = "NO CONTACT"; tone = Amber; flash = true; }
            else if (inGun && !inZone) { key = 6; text = "GUN ENV"; tone = Amber; flash = true; }
            else if (now < doneAt + DoneSeconds) { key = 7; text = doneWord; }
            else
            {
                key = 300000 + d.Current * 1024 + d.PhaseCount;
                text = key == headlineKey ? headlineText : d.PhaseCount > 0 ? "PH " + (d.Current + 1) + "/" + d.PhaseCount : null;
                tone = Dim;
            }
            headlineText = text;
            headlineKey = key;
            headlineTone = tone;
            headlineFlash = flash;
        }

        public override ScopeHeadline Headline() => live ? new ScopeHeadline { Text = headlineText, Tone = headlineTone, Flash = headlineFlash } : default;

        public override int Gauges(GaugeSpec[] into)
        {
            if (!live) return 0;
            int n = 0;
            ObjectivePhase current = d.Phases != null && d.Current >= 0 && d.Current < d.PhaseCount && d.Current < d.Phases.Length ? d.Phases[d.Current] : null;
            if (current != null)
            {
                float prog = ObjectiveMath.Progress(d);
                int pct = (int)Math.Round(prog * 100f), subKeyNow = prog > 0f ? pct : -1 - d.Current * 100 - d.PhaseCount;
                if (subKeyNow != phaseSubKey)
                {
                    phaseSubKey = subKeyNow;
                    phaseSub = prog > 0f ? ScopeStr.Pct(pct) : ScopeStr.Cat("PH ", d.Current + 1, "/", d.PhaseCount, null).ToString();
                }
                into[n++] = new GaugeSpec { Id = "phase", Label = "PHASE", Kind = GaugeKind.Ring, Value = prog, Inner = ScopeStr.Int(d.Current + 1), Text = current.Title, Sub = phaseSub, Tone = Ink };
            }

            int radar = ObjectiveMath.NearestRadar(d.Rings, d.RingCount, d.OwnX, d.OwnZ);
            SamExposure e = radar >= 0 ? ObjectiveMath.Expose(d.Rings[radar], d.OwnX, d.OwnZ, d.OwnAgl) : default;
            if (radar >= 0)
            {
                int key = (int)(e.DistanceM / 100f);
                if (key != samSubKey) { samSubKey = key; samSub = ScopeStr.Distance("", e.DistanceM, units, 7).ToString(); }
                into[n++] = new GaugeSpec { Id = "sam", Label = "SAM", Kind = GaugeKind.Needle, Angle = ObjectiveMath.Relative(e.BearingDeg, d.OwnHeading), Text = ObjectiveMath.Kind(d.Rings[radar].Kind), Sub = samSub, Tone = e.Inside ? Amber : Ink };
            }

            bool exposed = radar >= 0 && e.Inside && d.OwnAgl > e.MaskM;
            int altKey = (int)Math.Round(d.OwnAgl / 10f) * 10 + (units == AvUnits.Imperial ? 1 : 0);
            if (altKey != aglKey) { aglKey = altKey; aglText = Reading(d.OwnAgl, units); }
            string sub = null;
            int tickCount = 0;
            if (radar >= 0 && e.MaskM > 0f)
            {
                int maskKey = (int)Math.Round(e.MaskM / 10f) * 10 + (units == AvUnits.Imperial ? 1 : 0);
                if (maskKey != aglSubKey) { aglSubKey = maskKey; aglSub = "<" + Reading(e.MaskM, units); }
                sub = aglSub;
                aglTicks[0] = Math.Min(0.99f, e.MaskM / AglFull);
                tickCount = 1;
            }
            into[n++] = new GaugeSpec { Id = "agl", Label = "AGL", Kind = GaugeKind.Bar, Value = d.OwnAgl / AglFull, Text = aglText, Sub = sub, Tone = exposed ? Amber : Ink, Ticks = aglTicks, TickCount = tickCount, TickTone = exposed ? Amber : Dim };
            return n;
        }

        private const float AglFull = 2000f;

        private string Reading(float metres, AvUnits units)
        {
            int len = AvUnitTable.AltitudeReading(scratch, 0, metres, units);
            return new string(scratch, 0, len).ToUpperInvariant();
        }
    }
}
