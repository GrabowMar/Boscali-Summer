using System.Collections.Generic;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Strategic.Nation.Domain
{
    internal static class PoliticsRules
    {
        public const float Start = 40f, Max = 100f;

        public const float NoBoldBelow = 25f, MoreJetsAbove = 75f;
        public const int ThresholdJets = 2;

        public const float StaffSpendsAbove = 60f, StaffKeeps = 25f;
        public const float RankTwoSeconds = 900f;
        public const float BaseTaken = 10f, AircraftDown = 1f, PilotDown = -2f, SiteDestroyed = 3f, FactoryLost = -3f;
        public const float OffensiveTaken = 15f, SabotageDestroyed = 5f;
        public const float HeavyLossSeconds = 300f;
        public const int HeavyLossCount = 4;
        public const float ProfiteersFunds = 8000f, PeaceFeelerBelow = 20f;
        public const float WarBondsFunds = 3000f, ParadeFunds = 1000f, WindfallFunds = 3000f;

        public const float MergeSeconds = 60f;
        public const int MaxMoves = 4;
        public const string Staff = "THE STAFF";

        public static int WarCabinetPick(int ours, int theirs) => ours > theirs ? 0 : ours < theirs ? 1 : 2;
    }

    internal struct PoliticsEffect
    {
        public float Funds, EnemySupport;
        public int Warheads;
        public bool Wave, Offensive, Counterattack, Fortify, Sabotage;
    }

    internal struct SupportLine
    {
        public float Delta, At;
        public string Text;
    }

    internal sealed class PoliticsBook
    {
        public float WarSupport = PoliticsRules.Start;
        public readonly List<SupportLine> Moves = new List<SupportLine>(PoliticsRules.MaxMoves + 1);
        public Doctrine Doctrine;
        public float ChosenAt = -1f;
        public string ChosenBy = "";

        public readonly float[] ReadyAt = new float[Decisions.Count], Until = new float[Decisions.Count];
        public int Decided = -1, DecidedSerial;
        public float DecidedAt;
        public string DecidedBy = "";

        public float BoldUntil, CautiousUntil, RetreatUntil, RotateUntil, LookAwayUntil;

        public readonly List<float> Losses = new List<float>(8);

        public int Serial, Card = -1, Staff, Chosen = -1;
        public string Place = "", AnsweredBy = "";
        public float OpenedAt, ClosesAt, AnsweredAt;
        public float LastCardAt = -1e6f;
        public readonly float[] CardAt = { -1e6f, -1e6f, -1e6f, -1e6f, -1e6f, -1e6f };

        public bool Dirty = true;

        public void Earn(float delta, string why, float now)
        {
            float before = WarSupport;
            WarSupport = Clamp(WarSupport + delta, 0f, PoliticsRules.Max);
            float moved = WarSupport - before;
            if (moved == 0f) return;
            if (Moves.Count > 0 && Moves[0].Text == why && now - Moves[0].At < PoliticsRules.MergeSeconds)
                Moves[0] = new SupportLine { Delta = Moves[0].Delta + moved, At = now, Text = why };
            else
            {
                Moves.Insert(0, new SupportLine { Delta = moved, At = now, Text = why ?? "" });
                if (Moves.Count > PoliticsRules.MaxMoves) Moves.RemoveAt(PoliticsRules.MaxMoves);
            }
            Dirty = true;
        }

        public void Lost(float now)
        {
            Losses.Add(now);
            while (Losses.Count > 0 && now - Losses[0] > PoliticsRules.HeavyLossSeconds) Losses.RemoveAt(0);
        }

        public int LossesNow(float now)
        {
            int n = 0;
            for (int i = 0; i < Losses.Count; i++) if (now - Losses[i] <= PoliticsRules.HeavyLossSeconds) n++;
            return n;
        }

        public int Rank(float now, int stage) =>
            Doctrine == Doctrine.None ? 0 : stage >= 1 ? 3 : now - ChosenAt >= PoliticsRules.RankTwoSeconds ? 2 : 1;

        public bool InForce(DecisionId id, float now) => now < Until[(int)id];

        public NationOutcome Check(int id, float now, int stage)
        {
            if (!Decisions.Valid(id)) return NationOutcome.Unknown;
            Doctrine own = Decisions.DoctrineOf(id);
            if (own != Doctrine.None && own != Doctrine) return NationOutcome.Locked;
            if (Decisions.Rank(id) > Rank(now, stage)) return NationOutcome.NotOpen;
            if (now < ReadyAt[id]) return NationOutcome.Busy;
            if (WarSupport < Decisions.Cost(id)) return NationOutcome.NoSupport;
            return NationOutcome.Ok;
        }

        public NationOutcome Decide(int id, string by, float now, int stage, out PoliticsEffect effect)
        {
            effect = default;
            NationOutcome outcome = Check(id, now, stage);
            if (outcome != NationOutcome.Ok) return outcome;
            by = by ?? "";
            Earn(-Decisions.Cost(id), Decisions.Name(id) + (by.Length > 0 ? " · " + by : ""), now);
            ReadyAt[id] = now + Decisions.CooldownSeconds;
            Until[id] = now + Decisions.Lasts(id);
            Decided = id;
            DecidedSerial++;
            DecidedAt = now;
            DecidedBy = by;
            switch ((DecisionId)id)
            {
                case DecisionId.WarBonds: effect.Funds = PoliticsRules.WarBondsFunds; break;
                case DecisionId.GeneralOffensive: effect.Offensive = true; effect.Wave = true; break;
                case DecisionId.StrategicStrike: effect.Warheads = 1; break;
                case DecisionId.HoldTheLine: effect.Fortify = true; break;
                case DecisionId.Counterattack: effect.Counterattack = true; effect.Wave = true; break;
                case DecisionId.Sabotage: effect.Sabotage = true; break;
                case DecisionId.Propaganda: effect.EnemySupport = -20f; break;
            }
            Dirty = true;
            return NationOutcome.Ok;
        }

        public int StaffPick(float now, int stage)
        {
            if (WarSupport <= PoliticsRules.StaffSpendsAbove) return -1;
            for (int rank = 3; rank >= 1; rank--)
            {
                int id = Decisions.Of(Doctrine, rank);
                if (id >= 0 && Affordable(id, now, stage)) return id;
            }
            if (Affordable((int)DecisionId.SurgeProduction, now, stage)) return (int)DecisionId.SurgeProduction;
            return Affordable((int)DecisionId.WarBonds, now, stage) ? (int)DecisionId.WarBonds : -1;
        }

        private bool Affordable(int id, float now, int stage) =>
            Check(id, now, stage) == NationOutcome.Ok && now >= Until[id] && WarSupport - Decisions.Cost(id) >= PoliticsRules.StaffKeeps;

        public bool CanOpen(int card, float now)
        {
            if (Card >= 0 || !CabinetCards.Valid(card)) return false;
            if (card == (int)CardId.WarCabinet) return Doctrine == Doctrine.None;
            return now - LastCardAt >= CabinetCards.GapSeconds && now - CardAt[card] >= CabinetCards.RepeatSeconds;
        }

        public bool Open(int card, string place, int staff, float now)
        {
            if (!CanOpen(card, now)) return false;
            Serial++;
            Card = card;
            Place = place ?? "";
            Staff = staff >= 0 && staff < CabinetCards.OptionCount(card) ? staff : 0;
            Chosen = -1;
            AnsweredBy = "";
            OpenedAt = now;
            ClosesAt = now + CabinetCards.AnswerSeconds;
            LastCardAt = now;
            CardAt[card] = now;
            Dirty = true;
            return true;
        }

        public int DueCard(float now, float funds, float enemySupport)
        {
            if (now >= CabinetCards.WarCabinetAt && CanOpen((int)CardId.WarCabinet, now)) return (int)CardId.WarCabinet;
            if (LossesNow(now) >= PoliticsRules.HeavyLossCount && CanOpen((int)CardId.HeavyLosses, now)) return (int)CardId.HeavyLosses;
            if (funds > PoliticsRules.ProfiteersFunds && CanOpen((int)CardId.WarProfiteers, now)) return (int)CardId.WarProfiteers;
            if (enemySupport < PoliticsRules.PeaceFeelerBelow && CanOpen((int)CardId.PeaceFeeler, now)) return (int)CardId.PeaceFeeler;
            return -1;
        }

        public bool StaffDue(float now) => Card >= 0 && Chosen < 0 && now >= ClosesAt;

        public NationOutcome Answer(int serial, int option, string by, float now, out PoliticsEffect effect)
        {
            effect = default;
            if (Card < 0 || serial != Serial) return NationOutcome.NotOpen;
            if (Chosen >= 0) return NationOutcome.Busy;
            if (option < 0 || option >= CabinetCards.OptionCount(Card)) return NationOutcome.Unknown;
            Chosen = option;
            AnsweredBy = by ?? "";
            AnsweredAt = now;
            switch ((CardId)Card)
            {
                case CardId.WarCabinet:
                    Doctrine = (Doctrine)(option + 1);
                    ChosenAt = now;
                    ChosenBy = AnsweredBy;
                    break;
                case CardId.FallOf:
                    if (option == 0) { Earn(5f, "VOW REVENGE", now); BoldUntil = now + 300f; }
                    else { Earn(-5f, "ORDERLY RETREAT", now); CautiousUntil = now + 300f; RetreatUntil = now + 300f; }
                    break;
                case CardId.VictoryAt:
                    if (option == 0) { Earn(5f, "PARADE IN THE CAPITAL", now); effect.Funds = -PoliticsRules.ParadeFunds; }
                    else effect.Wave = true;
                    break;
                case CardId.HeavyLosses:
                    if (option == 0) { Earn(5f, "CREWS ROTATED", now); RotateUntil = now + 600f; }
                    else Earn(-5f, "FIGHT ON", now);
                    break;
                case CardId.WarProfiteers:
                    if (option == 0) { Earn(-5f, "WINDFALL TAX", now); effect.Funds = PoliticsRules.WindfallFunds; }
                    else LookAwayUntil = now + 600f;
                    break;
                case CardId.PeaceFeeler:
                    if (option == 0) Earn(10f, "PEACE FEELER REFUSED", now);
                    else { Earn(-10f, "PEACE TALKS", now); effect.EnemySupport = -10f; }
                    break;
            }
            Dirty = true;
            return NationOutcome.Ok;
        }

        public void Tick(float now)
        {
            if (Card < 0 || Chosen < 0 || now - AnsweredAt < CabinetCards.AnsweredSeconds) return;
            Card = -1;
            Dirty = true;
        }

        public void Band(float now, out byte floor, out byte ceiling)
        {
            if (now < CautiousUntil) { floor = ceiling = 0; return; }
            if (now < BoldUntil || InForce(DecisionId.GeneralOffensive, now)) { floor = ceiling = 2; return; }
            floor = 0;
            ceiling = WarSupport < PoliticsRules.NoBoldBelow ? (byte)1 : (byte)2;
        }

        public int Jets(float now) =>
            (WarSupport < PoliticsRules.NoBoldBelow ? -PoliticsRules.ThresholdJets : WarSupport > PoliticsRules.MoreJetsAbove ? PoliticsRules.ThresholdJets : 0) +
            (InForce(DecisionId.AirSurge, now) ? 4 : 0) + (now < RetreatUntil ? 2 : 0) - (now < RotateUntil ? 2 : 0);

        public float Output(float now) => (InForce(DecisionId.SurgeProduction, now) ? 1.5f : 1f) * (now < LookAwayUntil ? 1.25f : 1f);

        public float Defence(float now) => InForce(DecisionId.Shield, now) ? 1.5f : 1f;

        public float EnemySkill(float now) => InForce(DecisionId.Defector, now) ? 0.9f : 1f;

        public void Fill(NationView v, float now, int stage)
        {
            v.WarSupport = WarSupport;
            v.Moves.Clear();
            for (int i = 0; i < Moves.Count; i++) v.Moves.Add(new SupportMove { Delta = Moves[i].Delta, Text = Moves[i].Text, Age = now - Moves[i].At });
            v.Doctrine = Doctrine;
            v.Rank = Rank(now, stage);
            v.DoctrineAge = Doctrine == Doctrine.None ? -1f : now - ChosenAt;
            v.DoctrineBy = ChosenBy;
            Band(now, out v.PostureFloor, out v.PostureCeiling);
            v.JetsDelta = Jets(now);
            for (int i = 0; i < Decisions.Count; i++)
            {
                v.Cooldown[i] = ReadyAt[i] > now ? ReadyAt[i] - now : 0f;
                v.InForce[i] = Until[i] > now ? Until[i] - now : 0f;
            }
            v.Decided = Decided;
            v.DecidedSerial = DecidedSerial;
            v.DecidedBy = DecidedBy;
            v.DecidedAge = Decided >= 0 ? now - DecidedAt : 0f;
            v.CabinetSerial = Card >= 0 ? Serial : 0;
            v.CabinetId = Card;
            v.CabinetPlace = Place;
            v.CabinetStaff = Staff;
            v.CabinetChosen = Card >= 0 ? Chosen : -1;
            v.CabinetChosenBy = Card >= 0 ? AnsweredBy : "";
            v.CabinetLeft = Card >= 0 && Chosen < 0 ? Clamp(ClosesAt - now, 0f, CabinetCards.AnswerSeconds) : 0f;
        }

        public void FillEnemy(NationView v, float now, int stage)
        {
            v.EnemyDoctrine = Doctrine;
            v.EnemyRank = Rank(now, stage);
            v.EnemyWarSupport = WarSupport;
            v.EnemyDecided = Decided;
            v.EnemyDecidedSerial = DecidedSerial;
            v.EnemyDecidedAge = Decided >= 0 ? now - DecidedAt : 0f;
            v.EnemyDecidedLeft = Decided >= 0 && Until[Decided] > now ? Until[Decided] - now : 0f;
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
