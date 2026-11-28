using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed class StrikeScopeFeed
    {
        private const int Candidates = 16, MarkLifetime = 120;

        private readonly SupportManager manager;
        private readonly OpsPerkFan perks;
        private readonly StrikeTrack[] tracks = new StrikeTrack[StrikeScopeRules.MaxTracks];
        private readonly PerkTile[] tiles = new PerkTile[StrikeScopeRules.MaxPerks];
        private readonly ChainNodeKind[] chain = new ChainNodeKind[CyberRules.MaxHeldPerIntrusion + 1];
        private readonly float[] costs = new float[StrikeScopeRules.PricedStrikes.Length];
        private readonly int[] ids = new int[Candidates], source = new int[Candidates], picks = new int[StrikeScopeRules.MaxTracks];
        private readonly bool[] flying = new bool[Candidates];
        private readonly PerkPhase[] states = new PerkPhase[IOpsPerks.MaxPerks];
        private readonly float[] cooldowns = new float[IOpsPerks.MaxPerks], totals = new float[IOpsPerks.MaxPerks];
        private readonly string[] names = new string[IOpsPerks.MaxPerks], fronts = new string[IOpsPerks.MaxPerks];
        private readonly int[] perkPicks = new int[StrikeScopeRules.MaxPerks];
        private int perkCount, perkTiles;
        private float nextPerks;
        private readonly Dictionary<int, string> labels = new Dictionary<int, string>(Candidates);
        private readonly string[] callsigns = new string[SofRules.MaxTeams];
        private readonly float[] sofPeak = new float[SofRules.MaxTeams];
        private readonly TeamState[] sofPhase = new TeamState[SofRules.MaxTeams];
        private readonly string[] seconds = new string[1000];

        private StrikeScope cache;
        private bool live;
        private int frame = -1, radarSerial = -1, cameraSerial = -1, satContacts, rodCost;
        private float satOpenedAt = float.NegativeInfinity, nextCosts, lastNow;

        private int traceFor = -1, traceSig;
        private float traceBase, traceBaseAt, traceFactor = 1f;
        private bool satCamera;
        private string armedSource, armedSub, markText;
        private int markAge = -1;

        public StrikeScopeFeed(SupportManager manager, OpsPerkFan perks)
        {
            this.manager = manager;
            this.perks = perks;
            for (int i = 0; i < callsigns.Length; i++) callsigns[i] = SofRules.Callsign(i);
        }

        public void Register()
        {
            ScopeFeeds.Register<StrikeScope>(Read);
            ScopeGauges.Register("perk", ReadPerk);
            ScopeGauges.Register("mark", ReadMark);
        }

        public void Unregister()
        {
            ScopeFeeds.Unregister<StrikeScope>(Read);
            ScopeGauges.Unregister("perk", ReadPerk);
            ScopeGauges.Unregister("mark", ReadMark);
        }

        public bool Read(out StrikeScope data)
        {
            if (frame != Time.frameCount)
            {
                frame = Time.frameCount;
                live = Build();
            }
            data = cache;
            return live;
        }

        private bool Build()
        {
            SupportManager m = SupportManager.Active;
            if (m == null || !GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled) return false;
            GlobalPosition at = me.transform.position.ToGlobalPosition();
            float now = SupportManager.MissionNow();
            if (now < lastNow - 1f)
            {
                satOpenedAt = float.NegativeInfinity;
                satContacts = 0;
                nextCosts = 0f;
                traceFor = -1;
                Array.Clear(sofPeak, 0, sofPeak.Length);
            }
            lastNow = now;
            var scope = new StrikeScope { Tracks = tracks, Perks = tiles, Chain = chain, AllocCosts = costs };

            scope.TrackCount = Strikes(m, at, now);
            scope.PerkCount = Perks();
            Window(m, now, ref scope);
            Intrusion(m, now, ref scope);
            Economy(m, ref scope, now);
            Team(m, now, ref scope);
            cache = scope;
            return true;
        }

        private int Strikes(SupportManager m, GlobalPosition at, float now)
        {
            IReadOnlyList<ActiveStrikeInfo> list = m.ActiveStrikes;
            int c = 0;
            for (int i = 0; i < list.Count && c < Candidates; i++)
            {
                ActiveStrikeInfo s = list[i];
                if (!StrikeScopeRules.TryKind(s.ActionId, out StrikeKind kind)) continue;
                float eta = s.ImpactTime - now;
                if (!StrikeScopeRules.Keep(eta, StrikeScopeRules.Linger(kind, s.ImpactTime, s.ExpiryTime))) continue;
                ids[c] = s.RequestId;
                flying[c] = eta > 0f;
                source[c] = i;
                c++;
            }
            int n = StrikeScopeRules.Pick(c, ids, flying, picks);
            if (labels.Count > Candidates * 2) labels.Clear();
            for (int k = 0; k < n; k++)
            {
                ActiveStrikeInfo s = list[source[picks[k]]];
                StrikeScopeRules.TryKind(s.ActionId, out StrikeKind kind);
                float dx = s.Target.x - at.x, dz = s.Target.z - at.z;
                if (!labels.TryGetValue(s.RequestId, out string label)) labels[s.RequestId] = label = "GRID " + TheaterGrid.Km(s.Target.x) + "/" + TheaterGrid.Km(s.Target.z);
                tracks[k] = new StrikeTrack
                {
                    Id = s.RequestId, Kind = kind, Eta = s.ImpactTime - now, Lead = Math.Max(0.1f, s.ImpactTime - s.StartTime),
                    Linger = StrikeScopeRules.Linger(kind, s.ImpactTime, s.ExpiryTime), RangeM = Mathf.Sqrt(dx * dx + dz * dz),
                    BearingDeg = (Mathf.Atan2(dx, dz) * Mathf.Rad2Deg + 360f) % 360f, RadiusM = s.Radius,
                    Legs = kind == StrikeKind.Cruise ? m.CruiseLegCount(s.RequestId) : 0, Target = label,
                };
            }
            return n;
        }

        private int Perks()
        {
            RefreshPerks();
            return perkTiles;
        }

        private void RefreshPerks()
        {
            float now = Time.unscaledTime;
            if (now < nextPerks && now >= nextPerks - 1f) return;
            nextPerks = now + 0.25f;
            int count = Math.Min(perks.PerkCount, IOpsPerks.MaxPerks);
            for (int i = 0; i < count; i++)
            {
                int cooldown = perks.PerkCooldown(i);
                cooldowns[i] = cooldown;
                states[i] = perks.PerkArmed(i) ? PerkPhase.Armed : cooldown > 0 ? PerkPhase.Cooling : PerkPhase.Ready;
                names[i] = StrikeScopeRules.PerkName(perks.PerkLabel(i));
                fronts[i] = perks.PerkFront(i);
                totals[i] = perks.PerkTotal(i);
            }
            perkCount = count;
            perkTiles = StrikeScopeRules.PickPerks(count, states, cooldowns, perkPicks);
            for (int k = 0; k < perkTiles; k++)
            {
                int i = perkPicks[k];
                tiles[k] = new PerkTile { Name = names[i], Front = StrikeScopeRules.Front(fronts[i]), State = states[i], Cooldown = cooldowns[i], Total = totals[i] };
            }
        }

        private void Window(SupportManager m, float now, ref StrikeScope scope)
        {
            if (radarSerial < 0) { radarSerial = m.RadarScanSerial; cameraSerial = m.CameraSerial; }
            else
            {
                if (m.RadarScanSerial != radarSerial) { radarSerial = m.RadarScanSerial; satOpenedAt = now; satCamera = false; satContacts = m.RadarScanContacts; }
                if (m.CameraSerial != cameraSerial) { cameraSerial = m.CameraSerial; satOpenedAt = now; satCamera = true; satContacts = m.CameraContacts; }
            }
            float left = satOpenedAt + StrikeScopeRules.SatSeconds - now;
            scope.SatOpen = left > 0f && now >= satOpenedAt;
            scope.SatCamera = satCamera;
            scope.SatLeft = Math.Max(0f, left);
            scope.SatTotal = StrikeScopeRules.SatSeconds;
            scope.SatContacts = satContacts;
        }

        private void Intrusion(SupportManager m, float now, ref StrikeScope scope)
        {
            CyberMirror mirror = m.CyberMirror;
            if (!mirror.Known || !mirror.State.Active) return;
            List<CyberIntrusionRow> rows = mirror.State.Intrusions;
            for (int r = 0; r < rows.Count; r++)
            {
                CyberIntrusionRow row = rows[r];
                if (!row.Own || (row.Phase != IntrusionPhase.Hopping && row.Phase != IntrusionPhase.Holding)) continue;
                int held = 0, n = 0;
                for (int i = 0; row.Held != null && i < row.Held.Length && n < chain.Length; i++)
                    if (Kind(mirror.State.Nodes, row.Held[i], out NodeKind k)) { chain[n++] = StrikeScopeRules.Chain(k); held++; }
                bool hopping = row.Phase == IntrusionPhase.Hopping && row.HopTarget != 0;
                if (hopping && Kind(mirror.State.Nodes, row.HopTarget, out NodeKind target) && n < chain.Length) chain[n++] = StrikeScopeRules.Chain(target);
                else hopping = false;
                float left = row.HopEndsAt - now, rate = StrikeScopeRules.TraceRate(hopping, held) * MeasureTrace(row, hopping, held, mirror.State.Now);
                scope.CyberLive = true;
                scope.CyberHopping = hopping;
                scope.ChainCount = n;
                scope.ChainHeld = held;
                scope.HopLeft = hopping ? Math.Max(0f, left) : 0f;
                scope.HopProgress = hopping && row.HopSeconds > 0 ? Mathf.Clamp01(1f - left / row.HopSeconds) : 0f;
                scope.Trace = StrikeScopeRules.TraceNow(row.Trace, rate, now - mirror.State.Now);
                scope.TraceRate = rate;
                return;
            }
        }

        private float MeasureTrace(in CyberIntrusionRow row, bool hopping, int held, float snapshotAt)
        {
            int sig = (hopping ? 16 : 0) + held;
            if (row.Id != traceFor) { traceFor = row.Id; traceFactor = 1f; traceSig = sig; traceBase = row.Trace; traceBaseAt = snapshotAt; }
            else if (sig != traceSig) { traceSig = sig; traceBase = row.Trace; traceBaseAt = snapshotAt; }
            else if (snapshotAt - traceBaseAt >= StrikeScopeRules.TraceWindow)
            {
                traceFactor = StrikeScopeRules.TraceFactor(row.Trace - traceBase, snapshotAt - traceBaseAt, StrikeScopeRules.TraceRate(hopping, held), traceFactor);
                traceBase = row.Trace;
                traceBaseAt = snapshotAt;
            }
            return traceFactor;
        }

        private static bool Kind(List<CyberNodeRow> nodes, int id, out NodeKind kind)
        {
            for (int i = 0; i < nodes.Count; i++)
                if (nodes[i].Id == id) { kind = nodes[i].Kind; return true; }
            kind = default;
            return false;
        }

        private void Economy(SupportManager m, ref StrikeScope scope, float now)
        {
            if (!GameManager.GetLocalPlayer<Player>(out Player player) || player == null) return;
            if (now >= nextCosts || now < nextCosts - 5f)
            {
                nextCosts = now + 1f;
                for (int i = 0; i < costs.Length; i++) costs[i] = m.Quote(StrikeScopeRules.PricedStrikes[i]).Cost;
                rodCost = (int)costs[costs.Length - 1];
            }
            scope.HasAlloc = true;
            scope.Alloc = m.LocalAllocation;
            scope.RodCost = rodCost;
            scope.AllocCostCount = costs.Length;
            if (player.HQ != null && m.HasSpaceBird(player.HQ, BirdKind.Kinetic) && m.TryOwnGeo(player.HQ, (int)BirdKind.Kinetic, out GeoBird geo))
            {
                scope.HasBird = true;
                scope.BirdFuel = Mathf.Clamp01(geo.Fuel / 100f);
            }
        }

        private void Team(SupportManager m, float now, ref StrikeScope scope)
        {
            SofMirror mirror = m.SofMirror;
            if (!mirror.Known || !mirror.State.Active) return;
            List<SofTeamRow> teams = mirror.State.Teams;
            for (int i = 0; i < teams.Count; i++)
            {
                SofTeamRow t = teams[i];
                if (!StrikeScopeRules.OnMission(t.State, t.Mission) || t.EndsAt <= 0f) continue;
                int slot = Math.Min(t.Slot, sofPeak.Length - 1);
                float left = Math.Max(0f, t.EndsAt - now);
                if (sofPhase[slot] != t.State || left > sofPeak[slot]) { sofPhase[slot] = t.State; sofPeak[slot] = left; }
                scope.HasSof = true;
                scope.SofLeft = left;
                scope.SofTotal = Math.Max(left, sofPeak[slot]);
                scope.SofName = callsigns[slot];
                scope.SofMission = StrikeScopeRules.MissionWord(t.Mission);
                return;
            }
        }

        private string Seconds(float s)
        {
            int n = Mathf.Clamp(Mathf.CeilToInt(s), 0, seconds.Length - 1);
            return seconds[n] ?? (seconds[n] = n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        public bool ReadPerk(out GaugeSpec gauge)
        {
            gauge = default;
            RefreshPerks();
            int best = -1;
            float soonest = float.MaxValue;
            for (int i = 0; i < perkCount; i++)
            {
                if (states[i] == PerkPhase.Armed) { best = i; break; }
                if (states[i] == PerkPhase.Cooling && cooldowns[i] < soonest) { soonest = cooldowns[i]; best = i; }
            }
            if (best < 0) return false;
            bool armed = states[best] == PerkPhase.Armed;
            gauge = new GaugeSpec
            {
                Id = "perk", Label = "PERK", Kind = GaugeKind.Ring, Value = armed ? 1f : Mathf.Clamp01(1f - cooldowns[best] / Mathf.Max(1f, totals[best])), Inner = armed ? "GO" : Seconds(cooldowns[best]),
                Text = names[best], Sub = fronts[best], Tone = armed ? ScopeTone.Ink : ScopeTone.Dim, Ready = armed, Rank = 55,
            };
            return true;
        }

        public bool ReadMark(out GaugeSpec gauge)
        {
            gauge = default;
            ICameraTargetService camera = manager;
            if (!camera.HasMark) return false;
            float age = camera.AgeSeconds;
            int whole = (int)age;
            if (whole != markAge) { markAge = whole; markText = whole + "S OLD"; }
            string armed = camera.ArmedActionName;
            if (!ReferenceEquals(armed, armedSource)) { armedSource = armed; armedSub = armed == null ? null : armed.Length <= 7 ? armed.ToUpperInvariant() : armed.Substring(0, 7).ToUpperInvariant(); }
            bool stale = age >= MarkLifetime * 0.75f;
            gauge = new GaugeSpec
            {
                Id = "mark", Label = "MARK", Kind = GaugeKind.Ring, Value = Mathf.Clamp01(1f - age / MarkLifetime), Inner = Seconds(Mathf.Max(0f, MarkLifetime - age)), Text = markText,
                Sub = camera.CanCallAtMark ? armedSub ?? "CALL" : "NO CALL", Tone = stale ? ScopeTone.Amber : ScopeTone.Ink, Ready = camera.CanCallAtMark, Rank = 70,
            };
            return true;
        }
    }
}
