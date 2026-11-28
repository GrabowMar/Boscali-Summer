using System;
using System.Globalization;
using static BoscaliSummer.Features.Wing.Domain.Ui.Wmc.WmcText;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;

namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    public enum OverLimitMode : byte { Surcharge, MatchEnemy, RtbOne }

    internal enum LaunchMode : byte { Nearest, Any }

    internal enum WingBlock : byte { None, Client, NotFlying, NoFaction, WingFull, NoBaseOn, NotOffered, NoAiToSendHome }

    internal enum TileBlock : byte { None, Rank, NoStock, NoBase, Funds }

    internal struct ShopWing
    {
        public bool Host, Flying, HasFaction, Sandbox;
        public int Members, Pending, MaxMembers;

        public float Funds;
        public int PlayerRank;

        public int FactionAi;

        public float FactionAiLimit;
        public OverLimitMode Mode;
        public int BasesOn;

        public bool RtbCandidate;
    }

    internal struct ShopAirframe
    {
        public float Value;
        public int RankRequired;

        public bool Restricted, Vtol, Placeholder;
        public bool Jet;

        public bool Declared;
        public int FactionStock;

        public int BasesForClass;
    }

    internal struct ShopBase
    {
        public bool On, Carrier, HangarReady, Picked, Here;
        public float DistSq;
    }

    internal struct ShopQuote
    {
        public WingBlock Wing;
        public TileBlock Tile;
        public float Price;
        public bool OverLimit;

        public bool Allowed => Wing == WingBlock.None && Tile == TileBlock.None;
    }

    internal static class ShopRules
    {
        public static float SurchargeMultiplier = 3f;

        public static bool Listed(in ShopAirframe a, bool sandbox) =>
            !a.Restricted && !a.Vtol && !a.Placeholder && (sandbox || a.Declared);

        public static bool OverCap(in ShopWing w) => w.FactionAi >= w.FactionAiLimit;

        public static WingBlock WingBlocker(in ShopWing w)
        {
            if (!w.Host) return WingBlock.Client;
            if (!w.Flying) return WingBlock.NotFlying;
            if (!w.HasFaction) return WingBlock.NoFaction;
            if (w.Members + w.Pending >= w.MaxMembers) return WingBlock.WingFull;
            if (w.BasesOn <= 0) return WingBlock.NoBaseOn;
            if (OverCap(w) && w.Mode == OverLimitMode.RtbOne && !w.RtbCandidate) return WingBlock.NoAiToSendHome;
            return WingBlock.None;
        }

        public static ShopQuote Quote(in ShopWing w, in ShopAirframe a)
        {
            var q = new ShopQuote { Wing = WingBlocker(w), OverLimit = OverCap(w) };
            if (q.Wing == WingBlock.None && !Listed(a, w.Sandbox)) q.Wing = WingBlock.NotOffered;
            q.Price = w.Sandbox ? 0f : a.Value * (q.OverLimit && w.Mode == OverLimitMode.Surcharge ? SurchargeMultiplier : 1f);
            if (a.RankRequired > w.PlayerRank) q.Tile = TileBlock.Rank;
            else if (!w.Sandbox && a.FactionStock <= 0) q.Tile = TileBlock.NoStock;
            else if (a.BasesForClass <= 0) q.Tile = TileBlock.NoBase;
            else if (w.Funds < q.Price) q.Tile = TileBlock.Funds;
            return q;
        }

        public static ShopWing After(in ShopWing w, int launched, float spent)
        {
            ShopWing next = w;
            next.FactionAi += launched;
            next.Pending += launched;
            next.Funds -= spent;
            return next;
        }

        public static int EnemyBonus(in ShopWing w, int n, int given)
        {
            int over = w.FactionAi + n - Limit(w);
            return over > given ? over - given : 0;
        }

        public static int PickBase(LaunchMode mode, bool jet, ShopBase[] bases, int count)
        {
            int nearest = -1, picked = -1, ready = -1, deck = -1;
            for (int i = 0; i < count; i++)
            {
                ShopBase b = bases[i];
                if (!b.On) continue;
                if (jet && b.Carrier)
                {
                    int rank = DeckRank(b), best = deck < 0 ? -1 : DeckRank(bases[deck]);
                    if (rank > best || (rank == best && b.DistSq < bases[deck].DistSq)) deck = i;
                    continue;
                }
                if (nearest < 0 || b.DistSq < bases[nearest].DistSq) nearest = i;
                if (b.Picked) picked = i;
                if (b.HangarReady && (ready < 0 || b.DistSq < bases[ready].DistSq)) ready = i;
            }

            if (deck >= 0 && (bases[deck].Picked || (bases[deck].Here && picked < 0))) return deck;
            if (nearest < 0) return deck;
            if (mode == LaunchMode.Any && ready >= 0) return ready;
            return picked >= 0 ? picked : nearest;
        }

        private static int DeckRank(in ShopBase b) => b.Picked ? 2 : b.Here ? 1 : 0;

        public static string WingReason(WingBlock b, in ShopWing w)
        {
            switch (b)
            {
                case WingBlock.Client: return "HOST ONLY · the host requisitions";
                case WingBlock.NotFlying: return "Not flying";
                case WingBlock.NoFaction: return "No faction";
                case WingBlock.WingFull:
                    return "Wing is full (" + N(w.Members) + "/" + N(w.MaxMembers) + (w.Pending > 0 ? " · " + N(w.Pending) + " inbound" : "") + ")";
                case WingBlock.NoBaseOn: return "No launch base is ON";
                case WingBlock.NotOffered: return "Not offered here any more";
                case WingBlock.NoAiToSendHome: return "Faction AI limit (" + Cap(w) + ") · no AI can go home";
                default: return "";
            }
        }

        public static string TileFoot(in ShopQuote q, in ShopAirframe a, bool sandbox)
        {
            switch (q.Tile)
            {
                case TileBlock.Rank: return "RANK " + N(a.RankRequired);
                case TileBlock.NoStock: return "NO STOCK";
                case TileBlock.NoBase: return "NO BASE";
                case TileBlock.Funds: return "NEED " + Credits.Text(q.Price);
                default: return sandbox ? "FREE · SANDBOX" : Credits.Price(q.Price) + " · " + N(a.FactionStock) + " LEFT";
            }
        }

        public static string Blocker(in ShopQuote q, in ShopWing w, in ShopAirframe a)
        {
            if (q.Wing != WingBlock.None) return "BLOCKED · " + WingReason(q.Wing, w);
            switch (q.Tile)
            {
                case TileBlock.Rank: return "BLOCKED · needs rank " + N(a.RankRequired) + " (you are " + N(w.PlayerRank) + ")";
                case TileBlock.NoStock: return "BLOCKED · none left in stock";
                case TileBlock.NoBase: return "BLOCKED · no ON base can launch it";
                case TileBlock.Funds: return "BLOCKED · needs " + Credits.Text(q.Price) + ", you have " + Credits.Text(w.Funds);
                default: return null;
            }
        }

        public static string State(in ShopQuote q, bool selected, int inbound, out string state)
        {
            if (!selected)
            {
                state = "inert";
                return "NO AIRFRAME";
            }
            if (!q.Allowed)
            {
                state = "warn";
                return "BLOCKED";
            }
            if (inbound > 0)
            {
                state = "info";
                return "INBOUND " + N(inbound);
            }
            state = "live";
            return "READY";
        }

        public static string DispatchLine(string pilot, string fit, int fuelPercent, string baseName) =>
            (string.IsNullOrEmpty(pilot) ? "NEW PILOT" : pilot) + " · FIT " + fit + " · FUEL " + N(fuelPercent) + "% · "
            + (string.IsNullOrEmpty(baseName) ? "NO BASE" : "FROM " + baseName.ToUpperInvariant());

        public static string OverLimitNote(in ShopWing w)
        {
            if (!OverCap(w)) return "AI " + N(w.FactionAi) + "/" + N(Limit(w));
            switch (w.Mode)
            {
                case OverLimitMode.MatchEnemy: return "OVER LIMIT (" + Cap(w) + ") · ENEMY +1";
                case OverLimitMode.RtbOne: return "OVER LIMIT (" + Cap(w) + ") · 1 AI TO BASE";
                default:

                    return "OVER LIMIT (" + Cap(w) + ") · " + (w.Sandbox ? "SANDBOX, NO ×" : "×")
                        + SurchargeMultiplier.ToString("0.#", CultureInfo.InvariantCulture) + (w.Sandbox ? "" : " COST");
            }
        }

        private static int Limit(in ShopWing w) => (int)Math.Ceiling(w.FactionAiLimit);

        private static string Cap(in ShopWing w) => N(w.FactionAi) + "/" + N(Limit(w));
    }
}
