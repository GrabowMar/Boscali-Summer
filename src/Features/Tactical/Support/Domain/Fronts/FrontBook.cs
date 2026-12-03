using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Support.Domain.Fronts
{
    internal struct FrontWorld
    {
        public int PadsLive;

        public byte BirdsUp;
        public int DataCentersLive, TrucksLive, CampsLive, Teams;
        public bool HasHeldBuilding, FobUp;

        // The SpaceFleet checks launches and pads at queue time; the legacy BirdsUp/PadsLive math stays for FrontLaunchTests.
        public bool FleetLaunches;
    }

    internal enum DonateStatus : byte { Ok, NotQueued, InvalidAmount }

    internal readonly struct DonateResult
    {
        public readonly DonateStatus Status;

        public readonly float Accepted;
        public DonateResult(DonateStatus status, float accepted) { Status = status; Accepted = accepted; }
    }

    internal enum FrontLogCode : byte { Queued = 1, Started = 2, Done = 3, Directive = 4, Priority = 5, Focus = 6, Rebuild = 7, Counter = 8, Effect = 9, Failed = 10, Siphon = 11, Siphoned = 12 }

    internal sealed class FrontEvent
    {
        public FrontEvent() { }
        public Front Front;
        public ProgrammeId Id;

        public float Cost;
        public bool Settled;

        public byte Kind, Owner;
        public int TargetTrack;
        public bool HasPoint;
        public float X, Z;
        public ushort Row;
        public int Slot = -1;
        public bool Priority, Upgrade;
    }

    internal sealed class FrontProgrammeEntry
    {
        public ProgrammeId Id;
        public float Cost, Build, Funded;
        public ushort Row;
        public byte Kind, Owner;
        public int TargetTrack;
        public bool HasPoint;
        public float X, Z;
        public int Slot = -1;
        public bool Priority, Upgrade;

        public bool Waiting;

        public float BuildEnd = -1f;
        public bool Started => BuildEnd >= 0f;
        public float Remaining => Math.Max(0f, Cost - Funded);
    }

    internal sealed class FrontSide
    {
        public int Superiority;
        public float Budget;

        public byte Terms;
        public FrontDirective Directive;
        public float PriorityWeight = 1f / 3f;
        public bool HasFocus;
        public float FocusX, FocusZ;
        public float DirectiveLockUntil;
        public ulong DirectiveBy;
        public string DirectiveByName = "";
        public readonly List<FrontProgrammeEntry> Queue = new List<FrontProgrammeEntry>();
        public readonly List<FrontLogRow> Log = new List<FrontLogRow>();

        public bool Has(ProgrammeId id)
        {
            for (int i = 0; i < Queue.Count; i++) if (Queue[i].Id == id) return true;
            return false;
        }
    }

    internal sealed class FrontBook
    {
        private readonly FrontSide[] sides = new FrontSide[FrontRules.FrontCount];

        public float CostScale = 1f;
        public float PriorityLockUntil;
        public ulong PriorityBy;
        public string PriorityByName = "";

        private ushort nextRow = 1;

        // CancelRow has no clock of its own; its log row carries the last tick time.
        private float lastNow;

        public readonly float[] LastHumanQueue = { float.NaN, float.NaN, float.NaN };

        public FrontBook() : this(FrontRules.SeedFunds) { }

        public FrontBook(float seed)
        {
            float start = float.IsNaN(seed) ? 0f : Math.Clamp(seed, 0f, FrontRules.MaxSeed);
            for (int i = 0; i < sides.Length; i++) sides[i] = new FrontSide { Directive = FrontRules.DefaultDirective((Front)i), Budget = start };
        }

        public FrontSide Side(Front f) => sides[(int)f];

        public void SetSuperiority(Front f, int value) => sides[(int)f].Superiority = Math.Clamp(value, -100, 100);

        public float ShareTick(float factionFunds, float share, float cap = float.PositiveInfinity)
        {
            float taken = float.IsFinite(factionFunds) && factionFunds > 0f ? Math.Min(factionFunds, factionFunds * FrontRules.ClampShare(share)) : 0f;
            if (!float.IsNaN(cap)) taken = Math.Min(taken, Math.Max(0f, cap));
            float moved = 0f;
            if (taken > 0f)
            {
                float total = 0f;
                for (int i = 0; i < sides.Length; i++) total += sides[i].PriorityWeight;
                for (int i = 0; i < sides.Length; i++)
                {
                    float give = Math.Min(total > 0f ? taken * sides[i].PriorityWeight / total : taken / sides.Length, Math.Max(0f, FrontRules.BudgetCap - sides[i].Budget));
                    sides[i].Budget += give; moved += give;
                }
            }
            return moved;
        }

        public float TrimToCap()
        {
            float excess = 0f;
            foreach (FrontSide s in sides)
            {
                if (!(s.Budget > FrontRules.BudgetCap)) continue;
                excess += s.Budget - FrontRules.BudgetCap;
                s.Budget = FrontRules.BudgetCap;
            }
            return excess;
        }

        public DonateResult Donate(Front f, ushort row, float amount) => Donate(Find(sides[(int)f], row), amount);

        private static DonateResult Donate(FrontProgrammeEntry e, float amount)
        {
            if (!float.IsFinite(amount) || amount <= 0f) return new DonateResult(DonateStatus.InvalidAmount, 0f);
            if (e == null) return new DonateResult(DonateStatus.NotQueued, 0f);
            float take = Math.Min(amount, e.Remaining);
            e.Funded += take;
            return new DonateResult(DonateStatus.Ok, take);
        }

        public FrontOutcome RefusalCode(Front f, ProgrammeId id, byte kind, in FrontWorld w)
        {
            int normal = 0;
            foreach (FrontProgrammeEntry e in sides[(int)f].Queue) if (!e.Priority) normal++;
            if (normal >= FrontRules.MaxQueue) return FrontOutcome.QueueFull;
            return FrontLadder.Check(f, id, kind, w, Queued(f));
        }

        public QueuedCounts Queued(Front f) => Queued(sides[(int)f], null);

        private static QueuedCounts Queued(FrontSide s, FrontProgrammeEntry except)
        {
            var q = new QueuedCounts();
            foreach (FrontProgrammeEntry e in s.Queue) if (e != except) FrontLadder.Add(ref q, e.Id, e.Kind);
            return q;
        }

        /// <summary>A NaN cost or build uses FrontRules. A priority row (pad rebuild) skips QueueFull and goes in after the started head.</summary>
        public FrontOutcome Enqueue(Front f, ProgrammeId id, byte kind, bool hasPoint, float x, float z, byte owner, bool human, in FrontWorld w, float now, int targetTrack = 0,
            int slot = -1, float cost = float.NaN, float build = float.NaN, bool priority = false, bool upgrade = false)
        {
            FrontOutcome r = priority || upgrade ? FrontLadder.Check(f, id, kind, w, Queued(f)) : RefusalCode(f, id, kind, w);
            if (r != FrontOutcome.None) return r;
            FrontSide s = sides[(int)f];
            byte normalizedKind = id == ProgrammeId.LaunchSatellite || id == ProgrammeId.UplinkSite || id == ProgrammeId.Asat ? kind : (byte)0;
            var e = new FrontProgrammeEntry
            {
                Id = id, Cost = float.IsFinite(cost) && cost > 0f ? cost : FrontRules.Cost(id, CostScale), Build = float.IsFinite(build) && build >= 0f ? build : FrontRules.BuildSeconds(id),
                Row = nextRow, Kind = normalizedKind, Owner = owner,
                HasPoint = hasPoint && float.IsFinite(x) && float.IsFinite(z), X = x, Z = z, TargetTrack = id == ProgrammeId.Asat ? targetTrack : 0,
                Slot = slot, Priority = priority, Upgrade = upgrade, Waiting = !FrontLadder.Ready(id, w)
            };
            int at = s.Queue.Count;
            if (priority) { at = 0; while (at < s.Queue.Count && (s.Queue[at].Started || s.Queue[at].Priority)) at++; }
            s.Queue.Insert(at, e);
            lastNow = Math.Max(lastNow, now);
            if (++nextRow == 0) nextRow = 1;
            if (human) LastHumanQueue[(int)f] = now;
            AddLog(s, FrontLogCode.Queued, (int)id, 0, now);
            return FrontOutcome.None;
        }

        public bool CancelRow(Front f, ushort row, FrontOutcome why, out float refunded)
        {
            refunded = 0f;
            FrontSide s = sides[(int)f];
            FrontProgrammeEntry e = Find(s, row);
            if (e == null) return false;
            s.Queue.Remove(e);
            refunded = e.Funded;
            s.Budget += refunded;
            AddLog(s, FrontLogCode.Failed, (int)e.Id, (int)why, lastNow);
            return true;
        }

        public bool CancelSlot(Front f, ProgrammeId id, int slot, FrontOutcome why, out float refunded)
        {
            refunded = 0f;
            FrontProgrammeEntry e = FindSlot(sides[(int)f], id, slot);
            return e != null && CancelRow(f, e.Row, why, out refunded);
        }

        public void Reslot(Front f, ProgrammeId id, int from, int to)
        {
            FrontProgrammeEntry e = FindSlot(sides[(int)f], id, from);
            if (e != null) e.Slot = to;
        }

        public bool HasSlotRow(Front f, ProgrammeId id, int slot) => FindSlot(sides[(int)f], id, slot) != null;

        private static FrontProgrammeEntry FindSlot(FrontSide s, ProgrammeId id, int slot)
        {
            if (slot < 0) return null;
            foreach (FrontProgrammeEntry e in s.Queue) if (e.Id == id && e.Slot == slot) return e;
            return null;
        }

        public bool AdoptPick(Front f, ProgrammeId id, float x, float z, float now)
        {
            if (!float.IsFinite(x) || !float.IsFinite(z)) return false;
            FrontSide s = sides[(int)f];
            foreach (FrontProgrammeEntry e in s.Queue)
            {
                if (e.Id != id || e.HasPoint || e.Owner != 0) continue;
                e.HasPoint = true; e.X = x; e.Z = z;
                LastHumanQueue[(int)f] = now;
                AddLog(s, FrontLogCode.Queued, (int)id, 0, now);
                return true;
            }
            return false;
        }

        public bool QuartermasterDue(Front f, float now, bool humanFaction) =>
            sides[(int)f].Queue.Count == 0 && (!humanFaction || now - LastHumanQueue[(int)f] >= FrontRules.QuartermasterIdleSeconds);

        public void SetTerms(Front f, byte packed) => sides[(int)f].Terms = packed;

        private static bool Structural(FrontOutcome o)
        {
            switch (o)
            {
                case FrontOutcome.NoPad: case FrontOutcome.NoDataCenter: case FrontOutcome.NoCamp: case FrontOutcome.PadFull: case FrontOutcome.DataCenterFull:
                case FrontOutcome.CampFull: case FrontOutcome.KindUp: case FrontOutcome.BirdsUp: case FrontOutcome.UplinksMax: case FrontOutcome.DataCentersMax: case FrontOutcome.TrucksMax:
                case FrontOutcome.CampsMax: case FrontOutcome.TeamCap: case FrontOutcome.FobMax: case FrontOutcome.NoHeldBuilding: return true;
                default: return false;
            }
        }

        private void Prune(in FrontWorld w, float now)
        {
            for (int i = 0; i < sides.Length; i++)
            {
                FrontSide s = sides[i];
                bool again = true;
                while (again)
                {
                    again = false;
                    for (int r = 0; r < s.Queue.Count; r++)
                    {
                        FrontProgrammeEntry e = s.Queue[r];
                        if (e.Started) continue;
                        FrontOutcome o = FrontLadder.Check((Front)i, e.Id, e.Kind, w, Queued(s, e));
                        if (!Structural(o)) continue;
                        s.Queue.RemoveAt(r);
                        s.Budget += e.Funded;
                        AddLog(s, FrontLogCode.Failed, (int)e.Id, (int)o, now);
                        again = true;
                        break;
                    }
                }
            }
        }

        public List<FrontEvent> Tick(float now, in FrontWorld w)
        {
            var events = new List<FrontEvent>();
            lastNow = Math.Max(lastNow, now);
            for (int i = 0; i < LastHumanQueue.Length; i++) if (float.IsNaN(LastHumanQueue[i])) LastHumanQueue[i] = now;
            Prune(w, now);
            Advance(now, w);
            for (int i = 0; i < sides.Length; i++)
            {
                FrontSide s = sides[i];
                while (s.Queue.Count > 0 && s.Queue[0].Started && now >= s.Queue[0].BuildEnd)
                {
                    FrontProgrammeEntry done = s.Queue[0];
                    s.Queue.RemoveAt(0);
                    events.Add(new FrontEvent { Front = (Front)i, Id = done.Id, Cost = done.Cost, Kind = done.Kind, Owner = done.Owner, HasPoint = done.HasPoint, X = done.X, Z = done.Z, Row = done.Row, TargetTrack = done.TargetTrack, Slot = done.Slot, Priority = done.Priority, Upgrade = done.Upgrade });
                    Advance(now, w);
                }
            }
            return events;
        }

        public void Settle(FrontEvent e, FrontOutcome failure, float now)
        {
            if (e == null || e.Settled) return;
            e.Settled = true;
            FrontSide s = sides[(int)e.Front];
            if (failure == FrontOutcome.None) { AddLog(s, FrontLogCode.Done, (int)e.Id, 0, now); return; }
            s.Budget += e.Cost;
            AddLog(s, FrontLogCode.Failed, (int)e.Id, (int)failure, now);
        }

        private void Advance(float now, in FrontWorld w)
        {
            for (int i = 0; i < sides.Length; i++)
            {
                FrontSide s = sides[i];
                if (s.Queue.Count > 0 && !s.Queue[0].Started && !FrontLadder.Ready(s.Queue[0].Id, w))
                {
                    for (int r = 1; r < s.Queue.Count; r++)
                    {
                        if (s.Queue[r].Started || !FrontLadder.Ready(s.Queue[r].Id, w)) continue;
                        FrontProgrammeEntry up = s.Queue[r];
                        s.Queue.RemoveAt(r); s.Queue.Insert(0, up);
                        break;
                    }
                }
                foreach (FrontProgrammeEntry e in s.Queue) e.Waiting = !e.Started && !FrontLadder.Ready(e.Id, w);
                if (s.Queue.Count == 0) continue;
                FrontProgrammeEntry head = s.Queue[0];
                if (head.Started || head.Waiting) continue;
                float pay = Math.Min(s.Budget, head.Remaining);
                s.Budget -= pay; head.Funded += pay;
                if (head.Remaining > 0.0001f) continue;
                head.Funded = head.Cost; head.BuildEnd = now + head.Build;
                AddLog(s, FrontLogCode.Started, (int)head.Id, (int)Math.Round(head.Build), now);
            }
        }

        public bool SetDirective(Front f, FrontDirective d, ulong playerKey, string name, float now, out string reason)
        {
            FrontSide s = sides[(int)f];
            reason = "";
            if (!FrontRules.IsValid(f, d)) { reason = FrontRules.Name(d) + " IS NOT A " + FrontRules.Name(f) + " POSTURE"; return false; }
            if (now < s.DirectiveLockUntil && s.DirectiveBy != playerKey) { reason = Locked(s.DirectiveLockUntil - now, s.DirectiveByName); return false; }
            s.Directive = d; s.DirectiveBy = playerKey; s.DirectiveByName = Trim(name); s.DirectiveLockUntil = now + FrontRules.LockSeconds;
            AddLog(s, FrontLogCode.Directive, (int)d, 0, now);
            return true;
        }

        public bool SetPriority(float[] weights, ulong playerKey, string name, float now, out string reason)
        {
            reason = "";
            float sum = 0f;
            if (weights == null || weights.Length != FrontRules.FrontCount) { reason = "NEEDS THREE WEIGHTS"; return false; }
            for (int i = 0; i < weights.Length; i++)
            {
                if (!float.IsFinite(weights[i]) || weights[i] < 0f) { reason = "WEIGHTS MUST BE 0 OR MORE"; return false; }
                sum += weights[i];
            }
            if (sum <= 0f) { reason = "GIVE AT LEAST ONE FRONT A SHARE"; return false; }
            if (now < PriorityLockUntil && PriorityBy != playerKey) { reason = Locked(PriorityLockUntil - now, PriorityByName); return false; }
            for (int i = 0; i < sides.Length; i++) sides[i].PriorityWeight = weights[i] / sum;
            PriorityBy = playerKey; PriorityByName = Trim(name); PriorityLockUntil = now + FrontRules.LockSeconds;
            AddLog(sides[0], FrontLogCode.Priority, (int)Math.Round(sides[0].PriorityWeight * 100f), (int)Math.Round(sides[1].PriorityWeight * 100f), now);
            return true;
        }

        public void SetFocus(Front f, float x, float z, float now)
        {
            FrontSide s = sides[(int)f];
            if (!float.IsFinite(x) || !float.IsFinite(z)) return;
            s.HasFocus = true; s.FocusX = x; s.FocusZ = z;
            AddLog(s, FrontLogCode.Focus, 0, 0, now);
        }

        public void ClearFocus(Front f) => sides[(int)f].HasFocus = false;

        public void NoteLog(Front f, FrontLogCode code, int a, int b, float now) => AddLog(sides[(int)f], code, a, b, now);

        private static FrontProgrammeEntry Find(FrontSide s, ushort row)
        {
            for (int i = 0; i < s.Queue.Count; i++) if (s.Queue[i].Row == row) return s.Queue[i];
            return null;
        }

        private static string Locked(float left, string by) => "LOCKED " + FrontRules.Clock(left) + " BY " + (string.IsNullOrEmpty(by) ? "?" : by);

        private static string Trim(string name)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in (name ?? "").Trim()) if (c >= 0x20 && c <= 0x7E && sb.Length < FrontWire.MaxName) sb.Append(c);
            return sb.ToString();
        }

        private static void AddLog(FrontSide s, FrontLogCode code, int a, int b, float now)
        {
            if (s.Log.Count >= FrontRules.LogCapacity) s.Log.RemoveAt(0);
            s.Log.Add(new FrontLogRow { Code = (byte)code, A = (short)Math.Clamp(a, short.MinValue, short.MaxValue), B = (short)Math.Clamp(b, short.MinValue, short.MaxValue), Time = now });
        }

        public FrontStateData Snapshot(byte protocol, int seq, float now)
        {
            var d = new FrontStateData { Protocol = protocol, Seq = seq, Now = now };
            for (int i = 0; i < sides.Length; i++)
            {
                FrontSide s = sides[i];
                FrontRow r = d.Fronts[i];
                bool locked = s.DirectiveLockUntil > now;
                r.Superiority = (sbyte)s.Superiority; r.Terms = s.Terms;
                r.Budget = (ushort)Math.Clamp(Math.Round(s.Budget), 0, ushort.MaxValue);
                r.Directive = s.Directive; r.PriorityPct = (byte)Math.Round(s.PriorityWeight * 100f);
                r.HasFocus = s.HasFocus; r.FocusX = s.FocusX; r.FocusZ = s.FocusZ;
                r.DirectiveLockUntil = locked ? s.DirectiveLockUntil : 0f; r.DirectiveBy = locked ? s.DirectiveByName : "";
                foreach (FrontProgrammeEntry e in s.Queue)
                    r.Queue.Add(new FrontQueueRow
                    {
                        Id = e.Id, Percent = (byte)(e.Started || e.Remaining <= 0.0001f ? 100 : Math.Clamp(Math.Floor(e.Funded / e.Cost * 100f), 0, 99)),
                        BuildLeft = (ushort)Math.Clamp(Math.Round(e.Started ? e.BuildEnd - now : e.Build), 0, ushort.MaxValue),
                        Row = e.Row, Kind = e.Kind, Owner = e.Owner, HasPoint = e.HasPoint, X = e.X, Z = e.Z, Waiting = e.Waiting, TargetTrack = e.TargetTrack,
                        Slot = e.Slot, Priority = e.Priority, Upgrade = e.Upgrade
                    });
                r.Log.AddRange(s.Log);
            }
            bool pl = PriorityLockUntil > now;
            d.PriorityLockUntil = pl ? PriorityLockUntil : 0f;
            d.PriorityBy = pl ? PriorityByName : "";
            return d;
        }
    }
}
