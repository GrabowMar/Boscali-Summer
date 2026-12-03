using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Ops
{
    internal struct OpsRow
    {
        public OpDomain Domain;
        public OpKind Kind;
        public OpState State;
        public bool Paused, HasTarget;
        public byte Percent, WorkPercent;
        public int Goal, TargetId, MyCr;
        public float X, Z;

        public float EndsAt;
    }

    internal struct OpsPingRow
    {
        public OpKind Kind;
        public OpPingPhase Phase;
        public int Seq;

        public byte Detail;
        public float Until;
        public string Name;
    }

    internal struct OpsEventRow
    {
        public int Seq;
        public OpEventKind Kind;
        public OpDomain Domain;
        public OpKind Op;
    }

    internal enum SiteState : byte { Up = 0, Down = 1, Rebuilding = 2, Damaged = 3, Building = 4 }

    internal struct OpsSiteRow
    {
        public byte Slot;
        public byte Tier;
        public SiteState State;
        public float X, Z;
        public PadPhase Phase;
        public float PhaseEnd;

        // 0..100 (own pads).
        public byte Health;
        public bool AutoRebuild;
        public bool Upgrading;
        public float CoolingEnd;

        // Enemy rows: true while the position is exact (LAUNCH DETECTED), else a 2 km fuzz.
        public bool Exact;
    }

    /// <summary>One own satellite slot (0..8, home pad = slot / 3) as the OPS SPACE tab needs it.</summary>
    internal struct OpsSlotRow
    {
        public byte Loadout, Serial;

        // DarkAt: +inf while linked, in the future during the grace, in the past once DARK. OrbitAt: +inf while the row still builds.
        // RechargeEnd of a DARK slot is paused: show RechargeEnd - State.Now (the receive-time remaining), not RechargeEnd - now.
        public float OrbitAt, RechargeEnd, BusyUntil, DarkAt, HandoverUntil;
        public OrbitCollection Pass;

        public BirdKind Kind => (BirdKind)(Loadout & 3);
        public SatelliteBus Bus => (SatelliteBus)((Loadout >> 2) & 3);
        public int Rounds => (Loadout >> 4) & 7;
        public bool AutoEvade => (Loadout & 0x80) != 0;
    }

    internal enum OpsFlightKind : byte { GroundAsat = 0, AirAsat = 1, OrbitalLaunch = 2 }

    internal struct OpsFlightRow
    {
        public int Id;
        public float X, Z, EndsAt;
        public byte Seconds;
        public OpsFlightKind Kind;
    }

    internal sealed class OpsStateData : FactionStateData<OpsStateData>
    {
        public bool Active, CyberOps, SofOps;

        // Alive = in orbit (dark ones included: Dark is a subset of Alive). Launching = queued row or countdown/ascent.
        public ushort AliveMask, DarkMask, LaunchingMask;

        // Enemy slots alive and linked; a tracked enemy slot outside it is dark (draw hollow).
        public ushort EnemyLive;
        public byte SatCap;
        public byte BirdsLaunched;
        public readonly OpsSlotRow[] Slots = new OpsSlotRow[OpsWire.SlotCount];

        // [0..8] own alive slots; [9..17] enemy sector centres with Payload = kind.
        public readonly GeoBird[] Geo = new GeoBird[OpsWire.GeoCount];
        public readonly int[] EnemyTrackIds = new int[OpsWire.SlotCount];

        // Own slot an ASAT is coming for, or -1.
        public int IncomingBird = -1;
        public bool IncomingLaunched, IncomingClear;
        public float IncomingDeadline, IncomingConjunctionAt;
        public int OutgoingTrackId;
        public bool OutgoingLaunched;
        public float OutgoingDeadline;
        public readonly List<OpsRow> Rows = new List<OpsRow>();
        public readonly List<OpsPingRow> Pings = new List<OpsPingRow>();
        public readonly List<OpsEventRow> Events = new List<OpsEventRow>();
        public readonly List<OpsFlightRow> Flights = new List<OpsFlightRow>();

        public readonly List<OpsSiteRow> Sites = new List<OpsSiteRow>();
        public readonly List<OpsSiteRow> EnemySites = new List<OpsSiteRow>();

        public readonly List<WatchLogRow> Log = new List<WatchLogRow>();

        // ---- non-wire helpers (the legacy per-kind SPACE tab reads these until P3) ----

        /// <summary>In orbit, not dark and not in handover at <paramref name="now"/> (the live clock: a handover end changes no wire field); a satellite in its grace still counts.</summary>
        public bool Linked(int slot, float now)
        {
            if (slot < 0 || slot >= OpsWire.SlotCount) return false;
            int bit = 1 << slot;
            return (AliveMask & bit) != 0 && (DarkMask & bit) == 0 && Slots[slot].DarkAt > now && !(Slots[slot].HandoverUntil > now);
        }

        /// <summary>Kinds with no linked slot.</summary>
        public byte BirdsDown(float now)
        {
            int up = 0;
            for (int i = 0; i < OpsWire.SlotCount; i++) if (Linked(i, now)) up |= 1 << (int)Slots[i].Kind;
            return (byte)(~up & ((1 << SpaceRules.BirdCount) - 1));
        }

        /// <summary>First linked slot of that kind, else the first alive one, else -1.</summary>
        public int KindSlot(BirdKind kind, float now)
        {
            int alive = -1;
            for (int i = 0; i < OpsWire.SlotCount; i++)
            {
                if ((AliveMask & (1 << i)) == 0 || Slots[i].Kind != kind) continue;
                if (Linked(i, now)) return i;
                if (alive < 0) alive = i;
            }
            return alive;
        }

        public GeoBird KindGeo(BirdKind kind, float now)
        {
            int slot = KindSlot(kind, now);
            return slot >= 0 ? Geo[slot] : default;
        }

        /// <summary>First tracked enemy slot of that kind, live ones first, else -1.</summary>
        public int EnemyKindSlot(BirdKind kind)
        {
            int dark = -1;
            for (int i = 0; i < OpsWire.SlotCount; i++)
            {
                if (EnemyTrackIds[i] <= 0 || Geo[OpsWire.SlotCount + i].Payload != kind) continue;
                if ((EnemyLive & (1 << i)) != 0) return i;
                if (dark < 0) dark = i;
            }
            return dark;
        }

        public override OpsStateData Clone()
        {
            var c = new OpsStateData
            {
                Protocol = Protocol, Faction = Faction, Epoch = Epoch, Active = Active, CyberOps = CyberOps, SofOps = SofOps, Seq = Seq, Now = Now,
                AliveMask = AliveMask, DarkMask = DarkMask, LaunchingMask = LaunchingMask, EnemyLive = EnemyLive, SatCap = SatCap, BirdsLaunched = BirdsLaunched
            };
            Array.Copy(Slots, c.Slots, Slots.Length);
            Array.Copy(Geo, c.Geo, Geo.Length);
            Array.Copy(EnemyTrackIds, c.EnemyTrackIds, EnemyTrackIds.Length);
            c.IncomingBird = IncomingBird; c.IncomingLaunched = IncomingLaunched; c.IncomingDeadline = IncomingDeadline;
            c.IncomingClear = IncomingClear; c.IncomingConjunctionAt = IncomingConjunctionAt;
            c.OutgoingTrackId = OutgoingTrackId; c.OutgoingLaunched = OutgoingLaunched; c.OutgoingDeadline = OutgoingDeadline;
            c.Rows.AddRange(Rows); c.Pings.AddRange(Pings); c.Events.AddRange(Events); c.Flights.AddRange(Flights);
            c.Sites.AddRange(Sites); c.EnemySites.AddRange(EnemySites); c.Log.AddRange(Log);
            return c;
        }

        private static bool SameTime(float a, float b) => a == b || SpaceMirror.SameExpiry(a, b);

        public override bool SameAs(OpsStateData o)
        {
            if (o == null || Active != o.Active || CyberOps != o.CyberOps || SofOps != o.SofOps || AliveMask != o.AliveMask || DarkMask != o.DarkMask ||
                LaunchingMask != o.LaunchingMask || EnemyLive != o.EnemyLive || SatCap != o.SatCap || BirdsLaunched != o.BirdsLaunched ||
                Rows.Count != o.Rows.Count || Pings.Count != o.Pings.Count || Events.Count != o.Events.Count || Flights.Count != o.Flights.Count ||
                Sites.Count != o.Sites.Count || EnemySites.Count != o.EnemySites.Count || Log.Count != o.Log.Count) return false;
            for (int i = 0; i < OpsWire.SlotCount; i++)
            {
                OpsSlotRow a = Slots[i], b = o.Slots[i];
                // A DARK slot's paused recharge slides forward every host tick; DarkMask already resends when the pause starts and ends.
                bool paused = (DarkMask & (1 << i)) != 0;
                if (a.Loadout != b.Loadout || a.Serial != b.Serial || !SameTime(a.OrbitAt, b.OrbitAt) || (!paused && !SameTime(a.RechargeEnd, b.RechargeEnd)) ||
                    !SameTime(a.BusyUntil, b.BusyUntil) || !SameTime(a.DarkAt, b.DarkAt) || !SameTime(a.HandoverUntil, b.HandoverUntil) ||
                    a.Pass.Status != b.Pass.Status ||
                    (a.Pass.Status != 0 && (!OpsWire.SameCell(a.Pass.U, b.Pass.U) || !OpsWire.SameCell(a.Pass.V, b.Pass.V) || !SameTime(a.Pass.At, b.Pass.At)))) return false;
                if (!OpsWire.SameGeo(Geo[i], o.Geo[i]) || EnemyTrackIds[i] != o.EnemyTrackIds[i]) return false;
                GeoBird ea = Geo[OpsWire.SlotCount + i], eb = o.Geo[OpsWire.SlotCount + i];
                if (EnemyTrackIds[i] != 0 && (!OpsWire.SameSector(ea, eb) || ea.Payload != eb.Payload)) return false;
            }
            if (IncomingBird != o.IncomingBird || IncomingLaunched != o.IncomingLaunched || IncomingClear != o.IncomingClear ||
                !SpaceMirror.SameExpiry(IncomingDeadline, o.IncomingDeadline) || !SpaceMirror.SameExpiry(IncomingConjunctionAt, o.IncomingConjunctionAt) ||
                OutgoingTrackId != o.OutgoingTrackId || OutgoingLaunched != o.OutgoingLaunched || !SpaceMirror.SameExpiry(OutgoingDeadline, o.OutgoingDeadline)) return false;
            for (int i = 0; i < Rows.Count; i++)
            {
                OpsRow a = Rows[i], b = o.Rows[i];
                if (a.Domain != b.Domain || a.Kind != b.Kind || a.State != b.State || a.Paused != b.Paused || a.HasTarget != b.HasTarget || a.Percent != b.Percent ||
                    a.WorkPercent != b.WorkPercent || a.Goal != b.Goal || a.TargetId != b.TargetId || a.MyCr != b.MyCr || !SpaceMirror.SamePoint(a.X, b.X) ||
                    !SpaceMirror.SamePoint(a.Z, b.Z) || !SpaceMirror.SameExpiry(a.EndsAt, b.EndsAt)) return false;
            }
            for (int i = 0; i < Pings.Count; i++)
                if (Pings[i].Seq != o.Pings[i].Seq || Pings[i].Detail != o.Pings[i].Detail || Pings[i].Phase != o.Pings[i].Phase || Pings[i].Kind != o.Pings[i].Kind || (Pings[i].Name ?? "") != (o.Pings[i].Name ?? "")) return false;
            for (int i = 0; i < Events.Count; i++) if (Events[i].Seq != o.Events[i].Seq) return false;
            for (int i = 0; i < Log.Count; i++) if (Log[i].Seq != o.Log[i].Seq) return false;
            for (int i = 0; i < Flights.Count; i++)
                if (Flights[i].Id != o.Flights[i].Id || Flights[i].Kind != o.Flights[i].Kind ||
                    !SpaceMirror.SamePoint(Flights[i].X, o.Flights[i].X) || !SpaceMirror.SamePoint(Flights[i].Z, o.Flights[i].Z) ||
                    !SpaceMirror.SameExpiry(Flights[i].EndsAt, o.Flights[i].EndsAt)) return false;
            for (int i = 0; i < Sites.Count; i++) if (!SameSite(Sites[i], o.Sites[i])) return false;
            for (int i = 0; i < EnemySites.Count; i++) if (!SameSite(EnemySites[i], o.EnemySites[i])) return false;
            return true;
        }

        private static bool SameSite(in OpsSiteRow a, in OpsSiteRow b) =>
            a.Slot == b.Slot && a.Tier == b.Tier && a.State == b.State && SpaceMirror.SamePoint(a.X, b.X) && SpaceMirror.SamePoint(a.Z, b.Z) && a.Phase == b.Phase &&
            SameTime(a.PhaseEnd, b.PhaseEnd) && a.Health == b.Health && a.AutoRebuild == b.AutoRebuild && a.Upgrading == b.Upgrading &&
            SameTime(a.CoolingEnd, b.CoolingEnd) && a.Exact == b.Exact;
    }

    internal static class OpsWire
    {
        public const int MaxRows = OpsDesk.Slots, MaxPings = 4, MaxEvents = 8, MaxFlights = 4, MaxSites = 3, MaxEnemySites = 3, MaxName = 12, MaxLog = WatchLogRing.Capacity;
        public const int SlotCount = SpaceProgression.SlotCount, GeoCount = SlotCount * 2;
        private const int MinRowBytes = 10, MinPingBytes = 5, MinEventBytes = 2, MinFlightBytes = 8, MinSiteBytes = 13, MinEnemySiteBytes = 8, MinLogBytes = 4;
        private const byte FlagActive = 1, FlagCyber = 2, FlagSof = 4;
        private const int SlotMask = (1 << SlotCount) - 1, Never = 65535;

        /// <summary>kind 2 bits | drive 2 bits | rounds 3 bits | AUTO-EVADE 1 bit.</summary>
        public static byte Loadout(BirdKind kind, SatelliteBus bus, int rounds, bool autoEvade) =>
            (byte)(((int)kind & 3) | (((int)bus & 3) << 2) | (Math.Clamp(rounds, 0, 7) << 4) | (autoEvade ? 0x80 : 0));

        private static int Cell(float x) => (int)Math.Round(Math.Clamp(x, 0f, 1f) * 65535f);
        private static void Put16(ISpaceWriter w, int v) { w.WriteByte((byte)v); w.WriteByte((byte)(v >> 8)); }
        private static bool Get16(ISpaceReader r, out int v)
        {
            v = 0;
            if (!r.TryReadByte(out byte lo) || !r.TryReadByte(out byte hi)) return false;
            v = lo | (hi << 8);
            return true;
        }

        private static bool ReadCell(ISpaceReader r, out float value)
        {
            value = 0f;
            if (!Get16(r, out int raw)) return false;
            value = raw / 65535f;
            return true;
        }

        // Like an expiry, but +inf (linked / not counting down yet) rides as 65535.
        private static void WriteUntil(ISpaceWriter w, float at, float now)
        {
            if (float.IsPositiveInfinity(at)) { Put16(w, Never); return; }
            double left = float.IsFinite(at) && float.IsFinite(now) ? Math.Round((at - now) * 10d) : 0d;
            Put16(w, (int)Math.Clamp(left, 0d, Never - 1));
        }

        private static bool ReadUntil(ISpaceReader r, float now, out float at)
        {
            at = 0f;
            if (!Get16(r, out int raw)) return false;
            at = raw == Never ? float.PositiveInfinity : now + raw / 10f;
            return true;
        }

        public static bool SameCell(float a, float b) => Cell(a) == Cell(b);

        public static bool SameSector(in GeoBird a, in GeoBird b) =>
            AsatRules.TrackSector(a.ToU) == AsatRules.TrackSector(b.ToU) && AsatRules.TrackSector(a.ToV) == AsatRules.TrackSector(b.ToV);

        public static bool SameGeo(in GeoBird a, in GeoBird b) =>
            SameCell(a.FromU, b.FromU) && SameCell(a.FromV, b.FromV) && SameCell(a.ToU, b.ToU) && SameCell(a.ToV, b.ToV) &&
            a.Fuel == b.Fuel && a.Bus == b.Bus && a.Payload == b.Payload && a.OrbitRevision == b.OrbitRevision &&
            a.DepartAt == b.DepartAt && a.FromEpochAt == b.FromEpochAt && a.EpochAt == b.EpochAt && a.ArrivalAt == b.ArrivalAt;

        private static void WriteGeo(ISpaceWriter w, in GeoBird g)
        {
            Put16(w, Cell(g.FromU)); Put16(w, Cell(g.FromV)); Put16(w, Cell(g.ToU)); Put16(w, Cell(g.ToV));
            SpaceWire.WriteFloat(w, g.DepartAt);
            SpaceWire.WriteFloat(w, g.Fuel);
            w.WriteByte((byte)g.Bus); w.WriteByte((byte)g.Payload);
            SpaceWire.WriteFloat(w, g.FromEpochAt); SpaceWire.WriteFloat(w, g.EpochAt); SpaceWire.WriteFloat(w, g.ArrivalAt);
            SpaceWire.WriteVar(w, (uint)Math.Max(0, g.OrbitRevision));
        }

        private static bool ReadGeo(ISpaceReader r, out GeoBird g)
        {
            g = default;
            if (!ReadCell(r, out float fromU) || !ReadCell(r, out float fromV) || !ReadCell(r, out float toU) || !ReadCell(r, out float toV) ||
                !SpaceWire.ReadFloat(r, out float departAt) || !float.IsFinite(departAt) || !SpaceWire.ReadFloat(r, out float fuel) || !float.IsFinite(fuel) || fuel < 0f || fuel > 100f ||
                !r.TryReadByte(out byte bus) || bus > (byte)SatelliteBus.Wideband || !r.TryReadByte(out byte payload) || payload >= SpaceRules.BirdCount ||
                !SpaceWire.ReadFloat(r, out float fromEpochAt) || !float.IsFinite(fromEpochAt) ||
                !SpaceWire.ReadFloat(r, out float epochAt) || !float.IsFinite(epochAt) || !SpaceWire.ReadFloat(r, out float arrivalAt) || !float.IsFinite(arrivalAt) ||
                !SpaceWire.ReadInt(r, out int revision)) return false;
            g = new GeoBird(fromU, fromV, toU, toV, departAt, fuel, (SatelliteBus)bus, (BirdKind)payload, fromEpochAt, epochAt, arrivalAt, revision);
            return true;
        }

        public static void WriteState(ISpaceWriter w, OpsStateData s)
        {
            w.WriteByte(s.Protocol);
            w.WriteByte((byte)((s.Active ? FlagActive : 0) | (s.CyberOps ? FlagCyber : 0) | (s.SofOps ? FlagSof : 0)));
            s.WriteHeader(w);
            if (!s.Active) { WriteLog(w, s); return; }
            int alive = s.AliveMask & SlotMask, launching = s.LaunchingMask & SlotMask & ~alive;
            Put16(w, alive); Put16(w, s.DarkMask & alive); Put16(w, launching);
            w.WriteByte(s.SatCap); w.WriteByte(s.BirdsLaunched);
            for (int i = 0; i < SlotCount; i++)
            {
                int bit = 1 << i;
                if (((alive | launching) & bit) == 0) continue;
                OpsSlotRow row = s.Slots[i];
                w.WriteByte(row.Loadout); w.WriteByte(row.Serial);
                if ((launching & bit) != 0) { WriteUntil(w, row.OrbitAt, s.Now); continue; }
                WriteGeo(w, s.Geo[i]);
                SpaceWire.WriteExpiry(w, row.RechargeEnd, s.Now);
                SpaceWire.WriteExpiry(w, row.BusyUntil, s.Now);
                WriteUntil(w, row.DarkAt, s.Now);
                SpaceWire.WriteExpiry(w, row.HandoverUntil, s.Now);
                w.WriteByte(row.Pass.Status);
                if (row.Pass.Status == 0) continue;
                Put16(w, Cell(row.Pass.U)); Put16(w, Cell(row.Pass.V)); SpaceWire.WriteFloat(w, row.Pass.At);
            }
            Put16(w, s.EnemyLive & SlotMask);
            for (int i = 0; i < SlotCount; i++)
            {
                int id = s.EnemyTrackIds[i];
                SpaceWire.WriteVar(w, (uint)Math.Max(0, id));
                if (id <= 0) continue;
                GeoBird track = s.Geo[SlotCount + i];
                Put16(w, Cell(AsatRules.TrackSector(track.ToU))); Put16(w, Cell(AsatRules.TrackSector(track.ToV)));
                w.WriteByte((byte)track.Payload);
            }
            bool incoming = s.IncomingBird >= 0 && s.IncomingBird < SlotCount;
            w.WriteByte(incoming ? (byte)((s.IncomingBird + 1) | (s.IncomingLaunched ? 0x10 : 0) | (s.IncomingClear ? 0x20 : 0)) : (byte)0);
            if (incoming)
            {
                SpaceWire.WriteFloat(w, s.IncomingDeadline);
                if (!s.IncomingLaunched) SpaceWire.WriteFloat(w, s.IncomingConjunctionAt);
            }
            SpaceWire.WriteVar(w, (uint)Math.Max(0, s.OutgoingTrackId));
            if (s.OutgoingTrackId > 0)
            {
                w.WriteByte(s.OutgoingLaunched ? (byte)1 : (byte)0);
                SpaceWire.WriteFloat(w, s.OutgoingDeadline);
            }
            int n = Math.Min(s.Rows.Count, MaxRows);
            w.WriteByte((byte)n);
            for (int i = 0; i < n; i++)
            {
                OpsRow r = s.Rows[i];
                w.WriteByte((byte)((int)r.Domain | ((int)r.Kind << 1) | ((int)r.State << 3) | (r.Paused ? 64 : 0) | (r.HasTarget ? 128 : 0)));
                w.WriteByte(r.Percent); w.WriteByte(r.WorkPercent);
                SpaceWire.WriteVar(w, (uint)Math.Max(0, r.Goal));
                SpaceWire.WriteVar(w, (uint)Math.Max(0, r.TargetId));
                SpaceWire.WriteVar(w, (uint)Math.Max(0, r.MyCr));
                SpaceWire.WriteCoordinate(w, r.X); SpaceWire.WriteCoordinate(w, r.Z);
                SpaceWire.WriteExpiry(w, r.EndsAt, s.Now);
            }
            n = Math.Min(s.Pings.Count, MaxPings);
            w.WriteByte((byte)n);
            for (int i = 0; i < n; i++)
            {
                OpsPingRow p = s.Pings[i];
                w.WriteByte((byte)((int)p.Kind | ((int)p.Phase << 2) | (Math.Min((int)p.Detail, 3) << 4)));
                SpaceWire.WriteVar(w, (uint)Math.Max(0, p.Seq));
                SpaceWire.WriteExpiry(w, p.Until, s.Now);
                SpaceWire.WriteText(w, p.Name, MaxName);
            }
            n = Math.Min(s.Events.Count, MaxEvents);
            w.WriteByte((byte)n);
            for (int i = 0; i < n; i++)
            {
                OpsEventRow e = s.Events[i];
                SpaceWire.WriteVar(w, (uint)Math.Max(0, e.Seq));
                w.WriteByte((byte)((int)e.Kind | ((int)e.Domain << 4) | ((int)e.Op << 5)));
            }
            n = Math.Min(s.Flights.Count, MaxFlights);
            w.WriteByte((byte)n);
            for (int i = 0; i < n; i++)
            {
                OpsFlightRow f = s.Flights[i];
                SpaceWire.WriteVar(w, (uint)Math.Max(0, f.Id));
                SpaceWire.WriteCoordinate(w, f.X); SpaceWire.WriteCoordinate(w, f.Z);
                SpaceWire.WriteExpiry(w, f.EndsAt, s.Now);
                w.WriteByte((byte)((Math.Clamp((int)f.Seconds, 0, 63) & 0x3F) | (((int)f.Kind & 3) << 6)));
            }
            n = Math.Min(s.Sites.Count, MaxSites);
            w.WriteByte((byte)n);
            for (int i = 0; i < n; i++)
            {
                OpsSiteRow site = s.Sites[i];
                w.WriteByte(SiteBits(site, site.AutoRebuild));
                w.WriteByte((byte)((site.Tier & 3) | (site.Upgrading ? 0x04 : 0)));
                w.WriteByte((byte)Math.Min((int)site.Health, 100));
                SpaceWire.WriteCoordinate(w, site.X); SpaceWire.WriteCoordinate(w, site.Z);
                SpaceWire.WriteExpiry(w, site.PhaseEnd, s.Now);
                SpaceWire.WriteExpiry(w, site.CoolingEnd, s.Now);
            }
            n = Math.Min(s.EnemySites.Count, MaxEnemySites);
            w.WriteByte((byte)n);
            for (int i = 0; i < n; i++)
            {
                OpsSiteRow site = s.EnemySites[i];
                w.WriteByte(SiteBits(site, site.Exact));
                w.WriteByte((byte)(site.Tier & 3));
                SpaceWire.WriteCoordinate(w, site.X); SpaceWire.WriteCoordinate(w, site.Z);
            }
            WriteLog(w, s);
        }

        // slot 2 bits | state 3 bits | flag (own: AUTO-REBUILD, enemy: exact) | phase 2 bits.
        private static byte SiteBits(in OpsSiteRow site, bool flag) =>
            (byte)((site.Slot & 3) | (((int)site.State & 7) << 2) | (flag ? 0x20 : 0) | (((int)site.Phase & 3) << 6));

        private static bool ReadSiteBits(byte bits, bool enemy, out OpsSiteRow site)
        {
            bool flag = (bits & 0x20) != 0;
            site = new OpsSiteRow { Slot = (byte)(bits & 3), State = (SiteState)((bits >> 2) & 7), Phase = (PadPhase)(bits >> 6), AutoRebuild = !enemy && flag, Exact = enemy && flag };
            return site.Slot < SpaceProgression.MaxPads && site.State <= SiteState.Building;
        }

        private static void WriteLog(ISpaceWriter w, OpsStateData s)
        {
            int n = Math.Min(s.Log.Count, MaxLog);
            w.WriteByte((byte)n);
            for (int i = 0; i < n; i++)
            {
                WatchLogRow l = s.Log[i];
                SpaceWire.WriteVar(w, (uint)Math.Max(0, l.Seq));
                w.WriteByte((byte)((int)l.Domain | ((int)l.Code << 2)));
                w.WriteByte(l.A); w.WriteByte(l.B);
            }
        }

        private static bool ReadLog(ISpaceReader r, OpsStateData s)
        {
            if (!r.TryReadByte(out byte n) || n > MaxLog || r.Remaining < n * MinLogBytes) return false;
            for (int i = 0; i < n; i++)
            {
                if (!SpaceWire.ReadInt(r, out int lseq) || lseq <= 0 || !r.TryReadByte(out byte bits) || (bits & 3) > (int)WatchDomain.Ops ||
                    (bits >> 2) < (int)WatchCode.CyberHop || (bits >> 2) > (int)WatchCode.SofSweep || !r.TryReadByte(out byte a) || !r.TryReadByte(out byte b)) return false;
                s.Log.Add(new WatchLogRow { Seq = lseq, Domain = (WatchDomain)(bits & 3), Code = (WatchCode)(bits >> 2), A = a, B = b });
            }
            return true;
        }

        private static bool ReadSlot(ISpaceReader r, OpsStateData s, int i, bool launching, float now)
        {
            if (!r.TryReadByte(out byte loadout) || (loadout & 3) >= SpaceRules.BirdCount || ((loadout >> 2) & 3) > (int)SatelliteBus.Wideband ||
                !r.TryReadByte(out byte serial)) return false;
            var row = new OpsSlotRow { Loadout = loadout, Serial = serial, OrbitAt = float.PositiveInfinity, DarkAt = float.PositiveInfinity };
            if (launching)
            {
                if (!ReadUntil(r, now, out row.OrbitAt)) return false;
                s.Slots[i] = row;
                return true;
            }
            if (!ReadGeo(r, out s.Geo[i]) || !SpaceWire.ReadExpiry(r, now, out row.RechargeEnd) || !SpaceWire.ReadExpiry(r, now, out row.BusyUntil) ||
                !ReadUntil(r, now, out row.DarkAt) || !SpaceWire.ReadExpiry(r, now, out row.HandoverUntil) ||
                !r.TryReadByte(out byte status) || status > OrbitCollection.Missed) return false;
            if (status != 0)
            {
                if (!ReadCell(r, out float u) || !ReadCell(r, out float v) || !SpaceWire.ReadFloat(r, out float at) || !SpaceRules.MissionTime(at)) return false;
                row.Pass = new OrbitCollection { Status = status, U = u, V = v, At = at };
            }
            s.Slots[i] = row;
            return true;
        }

        public static OpsStateData ReadState(ISpaceReader r, byte protocol)
        {
            if (!r.TryReadByte(out byte version)) return Bad();
            if (version != protocol) return new OpsStateData { Protocol = version };
            var s = new OpsStateData { Protocol = version };
            if (!r.TryReadByte(out byte flags) || (flags & ~(FlagActive | FlagCyber | FlagSof)) != 0 || !s.ReadHeader(r)) return Bad();
            float now = s.Now;
            s.Active = (flags & FlagActive) != 0; s.CyberOps = (flags & FlagCyber) != 0; s.SofOps = (flags & FlagSof) != 0;
            if (!s.Active) return ReadLog(r, s) ? s : Bad();
            if (!Get16(r, out int alive) || !Get16(r, out int dark) || !Get16(r, out int launching) || (alive & ~SlotMask) != 0 || (dark & ~alive) != 0 ||
                (launching & ~SlotMask) != 0 || (launching & alive) != 0 || !r.TryReadByte(out s.SatCap) || s.SatCap > SlotCount ||
                !r.TryReadByte(out s.BirdsLaunched) || (s.BirdsLaunched & ~7) != 0) return Bad();
            s.AliveMask = (ushort)alive; s.DarkMask = (ushort)dark; s.LaunchingMask = (ushort)launching;
            for (int i = 0; i < SlotCount; i++)
            {
                int bit = 1 << i;
                if (((alive | launching) & bit) != 0 && !ReadSlot(r, s, i, (launching & bit) != 0, now)) return Bad();
            }
            if (!Get16(r, out int enemyLive) || (enemyLive & ~SlotMask) != 0) return Bad();
            s.EnemyLive = (ushort)enemyLive;
            for (int i = 0; i < SlotCount; i++)
            {
                if (!SpaceWire.ReadInt(r, out s.EnemyTrackIds[i])) return Bad();
                if (s.EnemyTrackIds[i] == 0) continue;
                if (!ReadCell(r, out float u) || !ReadCell(r, out float v) || !r.TryReadByte(out byte kind) || kind >= SpaceRules.BirdCount) return Bad();
                s.Geo[SlotCount + i] = new GeoBird(u, v, u, v, 0f, 0f, SatelliteBus.Balanced, (BirdKind)kind, 0f, 0f, 0f, 0);
            }
            if (!r.TryReadByte(out byte incoming) || (incoming & ~0x3F) != 0 || (incoming & 15) > SlotCount || (incoming != 0 && (incoming & 15) == 0)) return Bad();
            if (incoming > 0)
            {
                s.IncomingBird = (incoming & 15) - 1;
                s.IncomingLaunched = (incoming & 0x10) != 0;
                s.IncomingClear = (incoming & 0x20) != 0;
                if (!SpaceWire.ReadFloat(r, out s.IncomingDeadline) || !SpaceRules.MissionTime(s.IncomingDeadline)) return Bad();
                if (s.IncomingLaunched) s.IncomingConjunctionAt = s.IncomingDeadline;
                else if (!SpaceWire.ReadFloat(r, out s.IncomingConjunctionAt) || !SpaceRules.MissionTime(s.IncomingConjunctionAt) ||
                    s.IncomingConjunctionAt < s.IncomingDeadline) return Bad();
            }
            if (!SpaceWire.ReadInt(r, out s.OutgoingTrackId)) return Bad();
            if (s.OutgoingTrackId > 0)
            {
                if (!r.TryReadByte(out byte launched) || launched > 1 || !SpaceWire.ReadFloat(r, out s.OutgoingDeadline) ||
                    !SpaceRules.MissionTime(s.OutgoingDeadline)) return Bad();
                s.OutgoingLaunched = launched != 0;
            }
            if (!r.TryReadByte(out byte n) || n > MaxRows || r.Remaining < n * MinRowBytes) return Bad();
            for (int i = 0; i < n; i++)
            {
                if (!r.TryReadByte(out byte bits) || ((bits >> 1) & 3) > (int)OpKind.Fob || ((bits >> 3) & 7) > (int)OpState.Broken ||
                    !r.TryReadByte(out byte pct) || pct > 100 || !r.TryReadByte(out byte work) || work > 100 || !SpaceWire.ReadInt(r, out int goal) ||
                    !SpaceWire.ReadInt(r, out int target) || !SpaceWire.ReadInt(r, out int mine) || !SpaceWire.ReadCoordinate(r, out float x) ||
                    !SpaceWire.ReadCoordinate(r, out float z) || !SpaceWire.ReadExpiry(r, now, out float ends)) return Bad();
                s.Rows.Add(new OpsRow
                {
                    Domain = (OpDomain)(bits & 1), Kind = (OpKind)((bits >> 1) & 3), State = (OpState)((bits >> 3) & 7), Paused = (bits & 64) != 0, HasTarget = (bits & 128) != 0,
                    Percent = pct, WorkPercent = work, Goal = goal, TargetId = target, MyCr = mine, X = x, Z = z, EndsAt = ends <= now ? 0f : ends
                });
            }
            if (!r.TryReadByte(out n) || n > MaxPings || r.Remaining < n * MinPingBytes) return Bad();
            for (int i = 0; i < n; i++)
            {
                if (!r.TryReadByte(out byte bits) || (bits & 3) < (int)OpKind.Asat || (bits & 3) > (int)OpKind.Fob || ((bits >> 2) & 3) > (int)OpPingPhase.Loss || (bits >> 4) > 3 ||
                    !SpaceWire.ReadInt(r, out int pseq) || !SpaceWire.ReadExpiry(r, now, out float until) || !SpaceWire.ReadText(r, MaxName, out string name)) return Bad();
                s.Pings.Add(new OpsPingRow { Kind = (OpKind)(bits & 3), Phase = (OpPingPhase)((bits >> 2) & 3), Detail = (byte)(bits >> 4), Seq = pseq, Until = until <= now ? 0f : until, Name = name });
            }
            if (!r.TryReadByte(out n) || n > MaxEvents || r.Remaining < n * MinEventBytes) return Bad();
            for (int i = 0; i < n; i++)
            {
                if (!SpaceWire.ReadInt(r, out int eseq) || !r.TryReadByte(out byte bits) || (bits & 15) < (int)OpEventKind.Started || (bits & 15) > (int)OpEventKind.Done ||
                    ((bits >> 5) & 3) > (int)OpKind.Fob || (bits >> 7) != 0) return Bad();
                s.Events.Add(new OpsEventRow { Seq = eseq, Kind = (OpEventKind)(bits & 15), Domain = (OpDomain)((bits >> 4) & 1), Op = (OpKind)((bits >> 5) & 3) });
            }
            if (!r.TryReadByte(out n) || n > MaxFlights || r.Remaining < n * MinFlightBytes) return Bad();
            for (int i = 0; i < n; i++)
            {
                if (!SpaceWire.ReadInt(r, out int id) || id <= 0 || !SpaceWire.ReadCoordinate(r, out float x) || !SpaceWire.ReadCoordinate(r, out float z) ||
                    !SpaceWire.ReadExpiry(r, now, out float ends) || !r.TryReadByte(out byte rawFlight)) return Bad();
                byte sec = (byte)(rawFlight & 0x3F);
                byte kindBits = (byte)((rawFlight >> 6) & 3);
                OpsFlightKind fkind = kindBits <= (byte)OpsFlightKind.OrbitalLaunch ? (OpsFlightKind)kindBits : OpsFlightKind.GroundAsat;
                s.Flights.Add(new OpsFlightRow { Id = id, X = x, Z = z, EndsAt = ends <= now ? 0f : ends, Seconds = sec, Kind = fkind });
            }
            if (!r.TryReadByte(out n) || n > MaxSites || r.Remaining < n * MinSiteBytes) return Bad();
            for (int i = 0; i < n; i++)
            {
                if (!r.TryReadByte(out byte bits) || !ReadSiteBits(bits, false, out OpsSiteRow site) ||
                    !r.TryReadByte(out byte tierMeta) || (tierMeta & ~7) != 0 || (tierMeta & 3) > SpaceProgression.MaxPadTier ||
                    !r.TryReadByte(out site.Health) || site.Health > 100 ||
                    !SpaceWire.ReadCoordinate(r, out site.X) || !SpaceWire.ReadCoordinate(r, out site.Z) ||
                    !SpaceWire.ReadExpiry(r, now, out site.PhaseEnd) || !SpaceWire.ReadExpiry(r, now, out site.CoolingEnd)) return Bad();
                site.Tier = (byte)(tierMeta & 3);
                site.Upgrading = (tierMeta & 4) != 0;
                s.Sites.Add(site);
            }
            if (!r.TryReadByte(out n) || n > MaxEnemySites || r.Remaining < n * MinEnemySiteBytes) return Bad();
            for (int i = 0; i < n; i++)
            {
                if (!r.TryReadByte(out byte bits) || !ReadSiteBits(bits, true, out OpsSiteRow site) ||
                    !r.TryReadByte(out byte tier) || tier > SpaceProgression.MaxPadTier ||
                    !SpaceWire.ReadCoordinate(r, out site.X) || !SpaceWire.ReadCoordinate(r, out site.Z)) return Bad();
                site.Tier = tier;
                s.EnemySites.Add(site);
            }
            return ReadLog(r, s) ? s : Bad();
        }

        private static OpsStateData Bad() => new OpsStateData();
    }

    internal sealed class OpsMirror : FactionMirror<OpsStateData>
    {
        protected override bool Bounds(OpsStateData d) =>
            d.Rows.Count <= OpsWire.MaxRows && d.Pings.Count <= OpsWire.MaxPings && d.Events.Count <= OpsWire.MaxEvents && d.Flights.Count <= OpsWire.MaxFlights &&
            d.Sites.Count <= OpsWire.MaxSites && d.EnemySites.Count <= OpsWire.MaxEnemySites && d.Log.Count <= OpsWire.MaxLog;

        protected override OpsStateData Shift(OpsStateData d, float offset, float clientNow)
        {
            OpsStateData copy = d.Clone();
            copy.Now = clientNow;
            for (int i = 0; i < copy.Rows.Count; i++) { OpsRow r = copy.Rows[i]; if (r.EndsAt > 0f) r.EndsAt += offset; copy.Rows[i] = r; }
            for (int i = 0; i < copy.Pings.Count; i++) { OpsPingRow p = copy.Pings[i]; if (p.Until > 0f) p.Until += offset; copy.Pings[i] = p; }
            for (int i = 0; i < copy.Flights.Count; i++) { OpsFlightRow f = copy.Flights[i]; if (f.EndsAt > 0f) f.EndsAt += offset; copy.Flights[i] = f; }
            for (int i = 0; i < copy.Sites.Count; i++) { OpsSiteRow s = copy.Sites[i]; s.PhaseEnd += offset; s.CoolingEnd += offset; copy.Sites[i] = s; }
            if (copy.IncomingBird >= 0) { copy.IncomingDeadline += offset; copy.IncomingConjunctionAt += offset; }
            if (copy.OutgoingTrackId > 0) copy.OutgoingDeadline += offset;
            for (int i = 0; i < OpsWire.SlotCount; i++)
            {
                ref OpsSlotRow s = ref copy.Slots[i];
                s.OrbitAt += offset; s.RechargeEnd += offset; s.BusyUntil += offset; s.DarkAt += offset; s.HandoverUntil += offset;
                if (s.Pass.Status != 0) s.Pass.At += offset;
                GeoBird g = copy.Geo[i];
                copy.Geo[i] = new GeoBird(g.FromU, g.FromV, g.ToU, g.ToV, g.DepartAt + offset, g.Fuel, g.Bus,
                    g.Payload, g.FromEpochAt + offset, g.EpochAt + offset, g.ArrivalAt + offset, g.OrbitRevision);
            }
            return copy;
        }

        public IReadOnlyList<OpsSiteRow> Sites => Known && State.Active ? (IReadOnlyList<OpsSiteRow>)State.Sites : Array.Empty<OpsSiteRow>();

        /// <summary>Any linked slot of that kind (unknown state reads as up).</summary>
        public bool BirdUp(BirdKind bird, float now) => !Known || !State.Active || (byte)bird >= SpaceRules.BirdCount || (State.BirdsDown(now) & (1 << (byte)bird)) == 0;
    }
    internal enum OpsNoticeKind : byte { None, Execute, Broken, Done, Ping }

    internal readonly struct OpsNotice
    {
        public readonly OpsNoticeKind Kind;
        public readonly string Text;
        public OpsNotice(OpsNoticeKind kind, string text) { Kind = kind; Text = text ?? ""; }
        public static readonly OpsNotice None = new OpsNotice(OpsNoticeKind.None, "");
    }

    internal sealed class OpsNoticeTracker : NoticeTrackerBase
    {
        private int lastEvent = -1, lastPing = -1;

        public void Reset() { lastEvent = lastPing = -1; ResetGate(); }

        public OpsNotice Observe(bool known, OpsStateData state, float now, bool quiet)
        {
            if (!known || state == null || !state.Active) { Reset(); return OpsNotice.None; }
            int newestEvent = 0, newestPing = 0;
            foreach (OpsEventRow e in state.Events) newestEvent = Math.Max(newestEvent, e.Seq);
            foreach (OpsPingRow p in state.Pings) newestPing = Math.Max(newestPing, p.Seq);
            if (lastEvent < 0) { lastEvent = newestEvent; lastPing = newestPing; return OpsNotice.None; }
            OpsNotice found = OpsNotice.None;
            foreach (OpsEventRow e in state.Events)
            {
                if (e.Seq <= lastEvent) continue;
                if (e.Kind == OpEventKind.Broken) found = new OpsNotice(OpsNoticeKind.Broken, OpsWords.Event(e.Kind, e.Op));
                else if (e.Kind == OpEventKind.Execute && found.Kind != OpsNoticeKind.Broken) found = new OpsNotice(OpsNoticeKind.Execute, OpsWords.Event(e.Kind, e.Op));
                else if (e.Kind == OpEventKind.Fired && found.Kind == OpsNoticeKind.None) found = new OpsNotice(OpsNoticeKind.Done, OpsWords.Event(e.Kind, e.Op));
            }
            if (found.Kind == OpsNoticeKind.None)
                foreach (OpsPingRow p in state.Pings)
                    if (p.Seq > lastPing) found = new OpsNotice(OpsNoticeKind.Ping, OpsWords.Ping(p.Kind, p.Phase, p.Name, p.Detail));
            lastEvent = Math.Max(lastEvent, newestEvent);
            lastPing = Math.Max(lastPing, newestPing);
            return Admit(found.Kind != OpsNoticeKind.None, now, quiet) ? found : OpsNotice.None;
        }
    }
}
