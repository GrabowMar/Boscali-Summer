using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Command.Domain
{
    internal static class StrWords
    {
        public const string Dash = "—";

        public const string Dot = " · ";

        public const string Yes = "OK", No = "✕", Arrow = "→", Degree = "°";

        public static string OfficeOf(int tier) => tier == 0 ? "THEATER" : tier == 1 ? "COMPONENT" : "BASE";

        public static string Chip(StrBoardMode mode)
        {
            switch (mode)
            {
                case StrBoardMode.Proposals: return "STAFF PROPOSING";
                case StrBoardMode.Assessing: return "STAFF ASSESSING";
                case StrBoardMode.NoOpening: return "NO OPENING";
                case StrBoardMode.Reduced: return "NO PLATFORMS";
                case StrBoardMode.StaffOff: return "STAFF OFF";
                case StrBoardMode.HostLacksStaff: return "STAFF OFF";
                case StrBoardMode.NoFaction: return "NO FACTION";
                case StrBoardMode.Waiting: return "ASKING THE HOST";
                case StrBoardMode.NoAnswer: return "NO ANSWER";
                default: return "";
            }
        }

        public static string Head(StrBoardMode mode)
        {
            switch (mode)
            {
                case StrBoardMode.Proposals: return "PICK THE MAIN EFFORT";
                case StrBoardMode.Assessing: return "THE STAFF IS SURVEYING THE FRONT";
                case StrBoardMode.NoOpening: return "THE STAFF HAS NOTHING TO OFFER YET";
                case StrBoardMode.Reduced: return ReducedHead(TheaterEmptyReason.NoGroundWar);
                case StrBoardMode.StaffOff: return "STAFF SWITCHED OFF IN THIS GAME";
                case StrBoardMode.HostLacksStaff: return "THE HOST TURNED THE STAFF OFF";
                case StrBoardMode.NoFaction: return "YOU ARE NOT ON A SIDE";
                case StrBoardMode.Waiting: return "WAITING FOR THE FIRST REPORT";
                case StrBoardMode.NoAnswer: return "THE HOST DID NOT ANSWER";
                default: return "";
            }
        }

        public static string Status(StrBoardMode mode)
        {
            switch (mode)
            {
                case StrBoardMode.Operation: return "BOARD CURRENT";
                case StrBoardMode.Proposals: return "NO OPERATION RUNNING";
                case StrBoardMode.Assessing: return "FIRST REVIEW";
                case StrBoardMode.NoOpening: return "NO OPENING" + Dot + "STAFF REVIEWING EVERY 10 S";
                case StrBoardMode.Reduced: return "REDUCED MODE";
                case StrBoardMode.StaffOff: return "STAFF OFF" + Dot + "BOARD UNAVAILABLE";
                case StrBoardMode.HostLacksStaff: return "STAFF OFF ON HOST" + Dot + "BOARD UNAVAILABLE";
                case StrBoardMode.NoFaction: return "NO FACTION" + Dot + "NO STAFF TO REPORT";
                case StrBoardMode.Waiting: return "WAITING FOR HOST" + Dot + "NO REPORT YET";
                default: return "NO ANSWER FROM HOST" + Dot + "BOARD UNAVAILABLE";
            }
        }

        public static string Flavour(StrBoardMode mode)
        {
            switch (mode)
            {
                case StrBoardMode.Operation: return "The staff runs the plan and the ground force carries it out.";
                case StrBoardMode.Proposals: return "A pick sets the main effort for every pilot of your side.";
                case StrBoardMode.Assessing: return "The staff reads every front before it proposes anything.";
                case StrBoardMode.NoOpening: return "Sorties on MIS JOBS are still offered while the board waits.";
                case StrBoardMode.Reduced: return "Nothing is broken. The staff has no fronts to plan here.";
                case StrBoardMode.StaffOff: return "SITREP reads live counts only when you host the game. The staff log needs the staff.";
                case StrBoardMode.HostLacksStaff: return "Nothing is wrong on your side. SITREP and LOG show dashes until the host turns the staff on.";
                case StrBoardMode.NoFaction: return "Pick a side and the board fills in on the next report.";
                case StrBoardMode.Waiting: return "Controls stay locked until a report is under 15 s old.";
                default: return "The host may not run LIVING FRONT, or runs another build.";
            }
        }

        public static string ReducedHead(TheaterEmptyReason reason)
        {
            switch (reason)
            {
                case TheaterEmptyReason.TacticsOff: return "GROUND STEERING OFF";
                case TheaterEmptyReason.RtsOwnsOrders: return "RTS HAS THE GROUND";
                default: return "NO GROUND WAR HERE";
            }
        }

        public static string StaleReport(float ageSeconds) =>
            (!float.IsFinite(ageSeconds) || ageSeconds < 0f ? "REPORT STALE" : "REPORT " + ((int)System.Math.Floor(ageSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " S OLD")
            + Dot + "ORDERS WAIT FOR THE HOST";

        public static string NoAnswerWhy() => "No report after 30 s. The host may not run LIVING FRONT, or it runs a different build.";

        public static string NoAnswerDo() => "Ask the host to enable LIVING FRONT in F1 and match builds. SITREP and LOG show dashes until it answers.";

        public static string Route(TheaterOpKind kind, int step)
        {
            if (step == 1) return "FORMING";
            if (step == 2) return kind == TheaterOpKind.Assault ? "ADVANCING" : kind == TheaterOpKind.Defend ? "HOLDING" : "SCOUTING";
            if (step == 3 && kind == TheaterOpKind.Assault) return "IN CONTACT";
            return "";
        }

        public static int RouteSteps(TheaterOpKind kind) => kind == TheaterOpKind.Assault ? 3 : 2;

        public static string Family(ObjectiveFamily family)
        {
            switch (family)
            {
                case ObjectiveFamily.Control: return "CONTROL";
                case ObjectiveFamily.Strike: return "STRIKE";
                case ObjectiveFamily.AirCover: return "COVER";
                case ObjectiveFamily.Electronic: return "EW";
                case ObjectiveFamily.Insertion: return "INSERT";
                case ObjectiveFamily.Recovery: return "RECOVER";
                case ObjectiveFamily.Reconnaissance: return "RECON";
                case ObjectiveFamily.Logistics: return "SUPPLY";
                default: return "SORTIE";
            }
        }

        public static string Alert(int level)
        {
            switch (level)
            {
                case 5: return "NORMAL";
                case 4: return "ELEVATED";
                case 3: return "HIGH";
                case 2: return "SEVERE";
                case 1: return "MAXIMUM";
                default: return "NOT MEASURED";
            }
        }

        public static string WaveBlockCaption(WaveBlock block)
        {
            switch (block)
            {
                case WaveBlock.SwitchedOff: return "SWITCHED OFF";
                case WaveBlock.NoSorties: return "NO SORTIES";
                case WaveBlock.MissionForbids: return "MISSION FORBIDS";
                case WaveBlock.NoOperation: return "NO OPERATION";
                case WaveBlock.NoDepot: return "NO DEPOT";
                case WaveBlock.NoGroup: return "NO GROUP";
                case WaveBlock.Cooling: return "COOLING DOWN";
                case WaveBlock.PoolShort: return "FUNDS SHORT";
                default: return "";
            }
        }
    }
}
