using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Cockpit.Domain.Menu;

internal static class GeneralRadialPage
{
    public const int MaxChoices = 4;

    internal sealed class BrigadeEntry
    {
        public int Id;
        public string Callsign = "";
        public WarBrigadeTemplate Template;
        public WarBrigadeMission Mission;
        public string FrontName = "";
        public int AliveCount;
        public int MaxCount;
        public bool InMicroOverride;
        public readonly List<WorldWarDestFront> Destinations = new List<WorldWarDestFront>(MaxChoices);
    }

    internal sealed class WarExtras
    {
        public bool SeatLocked;
        public readonly List<BrigadeEntry> Brigades = new List<BrigadeEntry>(MaxChoices);

        public void Reset()
        {
            SeatLocked = false;
            Brigades.Clear();
        }
    }

    private static readonly ConditionalWeakTable<MenuWorld, WarExtras> extrasTable =
        new ConditionalWeakTable<MenuWorld, WarExtras>();

    internal static WarExtras ExtrasOf(MenuWorld w) => extrasTable.GetOrCreateValue(w);

    internal static bool TryGetExtras(MenuWorld w, out WarExtras extras)
    {
        if (w != null && extrasTable.TryGetValue(w, out extras)) return true;
        extras = null;
        return false;
    }

    public static MenuCategory Build(MenuWorld w, Func<MenuRow, Action> bind, float angle, string key)
    {
        bool seatLocked = TryGetExtras(w, out WarExtras extras)
            ? extras.SeatLocked
            : (WarState.Available && w.WarSide != 0 && WarState.GetSeat(w.WarSide).SeatLocked);

        string frontShort = w.WarSelectedFrontName.Length > 0
            ? MenuText.Upper(w.WarSelectedFrontName, 14)
            : "NO FRONT";
        string seatTag = w.WarSeated ? "YOU"
            : seatLocked ? "LOCKED"
            : w.WarSeatHolder.Length > 0 ? MenuText.Upper(w.WarSeatHolder, 10)
            : "AI";
        string lookTag = w.WarFrontSource == WarFrontSource.Look ? "LOOK: " + frontShort : frontShort;

        var cat = new MenuCategory("general", "GENERAL", angle, key, "ping-rally")
        {
            Context = seatTag + MenuText.Dot + lookTag,
            DynamicRows = true,
            HubNote = lookTag + MenuText.Dot + (w.WarSeated ? "SEATED" : seatLocked ? "SEAT LOCKED" : "AI CMD"),
            HubWarn = !w.WarSeated,
            Reason = "NO WAR",
            EmptyTitle = "THEATER INACTIVE",
            EmptyBody = "NO ACTIVE FRONT LINE",
        };

        if (!w.WarAvailable) return cat;

        cat.Rows.Add(InGroup("COMMAND", Reg(BuildSeatRow(w, seatLocked), bind)));
        cat.Rows.Add(InGroup("COMMAND", Reg(BuildFrontRow(w, bind), bind)));

        WorldWarFront sel = SelectedFront(w);
        string holdPreview = sel != null && sel.PreviewPostureHold.Length > 0 ? sel.PreviewPostureHold : "DIG IN & HOLD LINE";
        string atkPreview = sel != null && sel.PreviewPostureAttack.Length > 0 ? sel.PreviewPostureAttack : "PRESS FORWARD ALONG FRONT";
        string fbPreview = sel != null && sel.PreviewPostureFallBack.Length > 0 ? sel.PreviewPostureFallBack : "YIELD GROUND, CONSERVE FORCE";
        string seatBlock = SeatBlockReason(w, seatLocked) ?? (w.WarSelectedFrontId <= 0 ? "NO FRONT" : null);
        WarIntent intent = sel?.Directive.Intent ?? WarIntent.Auto;

        cat.Rows.Add(InGroup("POSTURE", MakeVerbAction("general/verb/posture/hold", "escort", "HOLD LINE", holdPreview, intent == WarIntent.Hold, seatBlock, false, bind)));
        cat.Rows.Add(InGroup("POSTURE", MakeVerbAction("general/verb/posture/attack", "engage", "ADVANCE FRONT", atkPreview, intent == WarIntent.Advance, seatBlock, false, bind)));
        cat.Rows.Add(InGroup("POSTURE", MakeVerbAction("general/verb/posture/fallback", "break-off", "FALL BACK", fbPreview, intent == WarIntent.Withdraw, seatBlock, false, bind)));
        cat.Rows.Add(InGroup("POSTURE", MakeVerbAction("general/verb/staff/delegate", "scope", "DELEGATE INTENT", "STAFF CHOOSES OBJECTIVES", intent == WarIntent.Auto, seatBlock, false, bind)));

        cat.Rows.Add(InGroup("ORDERS", Reg(BuildOffensiveSubmenu(w, bind, frontShort, seatLocked), bind)));
        cat.Rows.Add(InGroup("ORDERS", Reg(BuildAggressivenessSubmenu(w, bind, frontShort, seatLocked), bind)));
        cat.Rows.Add(InGroup("ORDERS", Reg(BuildReassignSubmenu(w, bind, extras, seatLocked), bind)));
        cat.Rows.Add(InGroup("ORDERS", Reg(BuildStaffRow(w, bind, frontShort, seatLocked), bind)));

        if (w.WarSeated)
        {
            cat.Badge = "SEAT";
            cat.BadgeShow = true;
        }
        else if (seatLocked)
        {
            cat.Badge = "LOCKED";
            cat.BadgeShow = true;
            cat.BadgeAlert = true;
        }
        else if (w.WarFrontSource == WarFrontSource.Look)
        {
            cat.Badge = "LOOK";
            cat.BadgeShow = true;
        }
        else
        {
            cat.Badge = "AI";
            cat.BadgeShow = false;
        }

        return cat;
    }

    private static MenuRow BuildSeatRow(MenuWorld w, bool seatLocked)
    {
        if (w.WarSeated)
        {
            MenuRow rel = MenuRow.Action(
                "general/seat/release",
                "cockpit-view",
                "RELEASE SEAT",
                seatLocked ? "SEAT LOCKED" + MenuText.Dot + "STAFF ACTIVE" : "STAFF ACTIVE",
                "KEEP ORDERS AND RELEASE SEAT",
                "SEAT RELEASED",
                MenuTone.Active);
            rel.Pill = seatLocked ? "LOCK" : "YOU";
            rel.PreviewNote = seatLocked ? "SEAT LOCKED BY HOST" + MenuText.Dot + "ORDERS STAY" : "STANDING ORDERS STAY IN FORCE";
            return rel;
        }

        string holder = w.WarSeatHolder.Length > 0 ? MenuText.Upper(w.WarSeatHolder, 14) : "";
        if (seatLocked)
        {
            MenuRow locked = MenuRow.Action(
                "general/seat/take",
                "ping-rally",
                "TAKE SEAT",
                "SEAT LOCKED",
                holder.Length > 0 ? "SEAT LOCKED · HELD BY " + holder : "SEAT LOCKED BY HOST",
                "SEAT TAKEN",
                MenuTone.Caution);
            locked.Pill = "LOCKED";
            locked.PreviewNote = holder.Length > 0 ? "SEAT LOCKED" + MenuText.Dot + "HELD BY " + holder : "SEAT LOCKED BY HOST";
            locked.PreviewWarn = true;
            if (!w.WarCanTakeSeat)
                locked.Blocked = "SEAT LOCKED";
            return locked;
        }

        MenuRow take = MenuRow.Action(
            "general/seat/take",
            "ping-rally",
            "TAKE SEAT",
            holder.Length > 0 ? "HELD: " + holder : "SEAT: AI GENERAL",
            "TAKE GENERAL SEAT FOR THIS SIDE",
            "SEAT TAKEN");
        take.Pill = holder.Length > 0 ? "HELD" : "AI";
        take.PreviewNote = holder.Length > 0 ? "SEAT HELD BY " + holder : "TAKE GENERAL SEAT";
        if (!w.WarCanTakeSeat)
            take.Blocked = holder.Length > 0 ? "HELD BY " + holder : "SEAT UNAVAILABLE";
        return take;
    }

    private static MenuRow BuildFrontRow(MenuWorld w, Func<MenuRow, Action> bind)
    {
        var children = new List<MenuRow>(MaxChoices);
        bool showAutoRow = w.WarFronts.Count < MaxChoices;
        if (showAutoRow)
        {
            bool autoActive = w.WarFrontSource != WarFrontSource.Manual;
            MenuRow auto = MenuRow.Pick(
                "general/front/auto",
                "scope",
                "AUTO LOOK",
                "USE GAZE OR MAP",
                "AUTO" + MenuText.Dot + SourceWord(w.WarFrontSource),
                autoActive,
                "SELECT FRONT YOU LOOK AT",
                "FRONT: AUTO LOOK",
                autoActive ? MenuTone.Active : MenuTone.Normal);
            auto.Pill = autoActive ? "ON" : "AUTO";
            auto.PreviewNote = "AUTO SELECT LOOK OR MAP FRONT";
            children.Add(Reg(auto, bind));
        }

        int maxFronts = showAutoRow ? MaxChoices - 1 : MaxChoices;
        int limit = Math.Min(w.WarFronts.Count, maxFronts);
        for (int i = 0; i < limit; i++)
        {
            WorldWarFront f = w.WarFronts[i];
            string fname = MenuText.Upper(f.Name, 16);
            string dist = f.DistanceKm >= 0f ? MenuText.Distance(f.DistanceKm) : "";
            string state = PostureWord(f.Posture) + (dist.Length > 0 ? MenuText.Dot + dist : "");
            MenuRow pick = MenuRow.Pick(
                "general/front/pick/" + f.Id,
                f.IsLookTarget ? "threat-lock" : "map",
                fname,
                state,
                (f.IsLookTarget ? "LOOK" : "ACTIVE") + MenuText.Dot + PostureWord(f.Posture),
                f.Selected,
                "COMMAND " + fname,
                "FRONT: " + fname,
                f.IsLookTarget || f.Selected ? MenuTone.Active : MenuTone.Normal);
            pick.Index = f.Id;
            pick.Pill = f.IsLookTarget ? "LOOK" : ShortPosture(f.Posture);
            pick.PreviewNote = fname + MenuText.Dot + PostureWord(f.Posture);
            children.Add(Reg(pick, bind));
        }

        if (children.Count == 0)
        {
            MenuRow none = MenuRow.Action("general/front/none", "map", "NO ACTIVE FRONT", "WAITING FOR FRONTS", "NO FRONT LINE ON THIS SIDE");
            none.Blocked = "NO FRONTS";
            children.Add(none);
        }

        string label = w.WarSelectedFrontName.Length > 0
            ? "FRONT: " + MenuText.Upper(w.WarSelectedFrontName, 14)
            : "SELECT FRONT";
        string frontState = SourceWord(w.WarFrontSource) + MenuText.Dot + PostureWord(w.WarSelectedPosture);
        MenuRow frontSub = MenuRow.Submenu(
            "general/front",
            w.WarFrontSource == WarFrontSource.Look ? "threat-lock" : "map",
            label,
            frontState,
            "PICK FRONT (LOOK OR MANUAL)",
            "FRONT" + MenuText.Dot + MenuText.Upper(w.WarSelectedFrontName, 12),
            "FRONTS",
            children);
        frontSub.Pill = SourceWord(w.WarFrontSource);
        frontSub.PreviewNote = label + MenuText.Dot + SourceWord(w.WarFrontSource);
        return frontSub;
    }

    private static MenuRow BuildStaffRow(MenuWorld w, Func<MenuRow, Action> bind, string frontShort, bool seatLocked)
    {
        WarDirective plan = SelectedFront(w)?.Directive ?? default;
        string blocked = SeatBlockReason(w, seatLocked) ?? (w.WarSelectedFrontId <= 0 ? "NO FRONT" : null);
        var choices = new List<MenuRow>(MaxChoices)
        {
            MakeVerbAction("general/verb/staff/main", "ping-rally", "MAIN EFFORT", "FIRST FOR SUPPLY AND RESERVES",
                plan.Priority == WarPriority.Main, blocked, false, bind),
            MakeVerbAction("general/verb/staff/normal", "scope", "NORMAL", "STANDARD FRONT PRIORITY",
                plan.Priority == WarPriority.Normal, blocked, false, bind),
            MakeVerbAction("general/verb/staff/economy", "escort", "ECONOMY", "HOLD BACK GUARDS AND RESERVES",
                plan.Priority == WarPriority.Economy, blocked, false, bind),
            MakeVerbAction("general/verb/staff/ops", "map", "AI OPS", "NEXT · " + SupportText(NextSupport(plan.Support)),
                false, blocked, false, bind),
        };
        MenuRow sub = MenuRow.Submenu("general/staff", "ping-rally", "STAFF",
            frontShort + MenuText.Dot + plan.Priority.ToString().ToUpperInvariant(),
            "PRIORITY AND OPS PERMISSION", frontShort, "STAFF", choices);
        sub.PreviewNote = "AI OPS" + MenuText.Dot + SupportText(plan.Support);
        return sub;
    }

    internal static WarSupport NextSupport(WarSupport value) =>
        value == WarSupport.Auto ? WarSupport.Opening : value == WarSupport.Opening ? WarSupport.Manual : WarSupport.Auto;

    private static string SupportText(WarSupport value) =>
        value == WarSupport.Opening ? "BUILDUP ONLY" : value == WarSupport.Manual ? "MANUAL" : "AUTO";

    private static MenuRow BuildOffensiveSubmenu(MenuWorld w, Func<MenuRow, Action> bind, string frontShort, bool seatLocked)
    {
        string seatBlock = SeatBlockReason(w, seatLocked);
        var choices = new List<MenuRow>(MaxChoices);
        int limit = Math.Min(w.WarTargets.Count, MaxChoices);
        for (int i = 0; i < limit; i++)
        {
            WorldWarTarget t = w.WarTargets[i];
            string preview = t.PreviewLine.Length > 0 ? MenuText.Upper(t.PreviewLine, 30) : "TARGET HOSTILE ZONE";
            MenuRow row = MenuRow.Action(
                "general/verb/offensive/" + t.ZoneId,
                "threat-lock",
                MenuText.Upper(t.Name, 18),
                preview,
                preview,
                "TARGET: " + MenuText.Upper(t.Name, 14));
            row.Index = t.ZoneId;
            row.Pill = t.OddsRatio > 0f ? t.OddsRatio.ToString("0.0", CultureInfo.InvariantCulture) + "X" : "TGT";
            row.PreviewNote = preview;
            if (seatBlock != null) row.Blocked = seatBlock;
            choices.Add(Reg(row, bind));
        }

        if (choices.Count == 0)
        {
            MenuRow none = MenuRow.Action("general/orders/offensive/none", "threat-lock", "NO TARGETS", "NO ROUTE IN 3 HOPS", "NO REACHABLE ENEMY ZONE");
            none.Blocked = "NO ROUTE";
            choices.Add(none);
        }

        MenuRow sub = MenuRow.Submenu(
            "general/orders/offensive",
            "threat-lock",
            "OFFENSIVE",
            w.WarTargets.Count > 0 ? w.WarTargets.Count + " IN RANGE" : "NO TARGETS",
            "LAUNCH OFFENSIVE AT ZONE",
            frontShort,
            "TARGETS",
            choices);
        sub.Pill = w.WarTargets.Count.ToString(CultureInfo.InvariantCulture);
        sub.PreviewNote = frontShort + MenuText.Dot + (w.WarTargets.Count > 0 ? "PICK OFFENSIVE TARGET" : "NO TARGET IN 3 HOPS");
        return sub;
    }

    private static MenuRow BuildReassignSubmenu(MenuWorld w, Func<MenuRow, Action> bind, WarExtras extras, bool seatLocked)
    {
        string seatBlock = SeatBlockReason(w, seatLocked);
        if (extras != null && extras.Brigades.Count > 0)
            return BuildBrigadeReassignSubmenu(extras.Brigades, bind, seatBlock);

        var flatMoves = new List<MenuRow>(MaxChoices * 2);
        int regLimit = Math.Min(w.WarRegiments.Count, MaxChoices);
        for (int i = 0; i < regLimit; i++)
        {
            WorldWarRegiment r = w.WarRegiments[i];
            int destLimit = Math.Min(r.Destinations.Count, MaxChoices);
            for (int j = 0; j < destLimit; j++)
            {
                WorldWarDestFront d = r.Destinations[j];
                string destShort = MenuText.Upper(d.Name, 11);
                string label = MenuText.Upper("R" + r.Id + " TO " + destShort, 22);
                string preview = d.PreviewLine.Length > 0 ? MenuText.Upper(d.PreviewLine, 30) : "MOVE TO " + MenuText.Upper(d.Name, 14);
                MenuRow destRow = MenuRow.Action(
                    "general/verb/reassign/" + r.Id + "/" + d.FrontId,
                    "form-up",
                    label,
                    MenuText.Upper(r.FrontName, 14) + " (" + r.UnitCount + "U)",
                    preview.Replace(MenuText.Dot, " / "),
                    "MOVING REG " + r.Id,
                    d.HasGapWarning ? MenuTone.Caution : MenuTone.Normal);
                destRow.Group = "REG " + r.Id + " (" + ShortRole(r.Role) + ")";
                destRow.Index = d.FrontId;
                destRow.Pill = d.HasGapWarning ? "GAP!" : "MOVE";
                destRow.PreviewNote = preview;
                destRow.PreviewWarn = d.HasGapWarning;
                if (seatBlock != null) destRow.Blocked = seatBlock;
                flatMoves.Add(Reg(destRow, bind));
            }
        }

        if (flatMoves.Count == 0)
        {
            MenuRow none = MenuRow.Action("general/orders/reassign/none", "form-up", "NO MOVES AVAILABLE", "NO FORCES OR DEST", "NEED BRIGADE AND 2+ FRONTS");
            none.Blocked = "NONE";
            flatMoves.Add(none);
        }

        MenuRow sub = MenuRow.Submenu(
            "general/orders/reassign",
            "form-up",
            "REASSIGN",
            w.WarRegiments.Count > 0 ? w.WarRegiments.Count + " REGIMENTS" : "NO REGIMENTS",
            "MOVE REGIMENT TO ANOTHER FRONT",
            "REASSIGN",
            "MOVES",
            flatMoves);
        sub.Pill = w.WarRegiments.Count.ToString(CultureInfo.InvariantCulture);
        sub.PreviewNote = w.WarRegiments.Count > 0 ? "PICK REGIMENT TRANSFER" : "NO REGIMENTS";
        return sub;
    }

    private static MenuRow BuildBrigadeReassignSubmenu(List<BrigadeEntry> brigades, Func<MenuRow, Action> bind, string seatBlock)
    {
        var flatMoves = new List<MenuRow>(MaxChoices * 2);
        int brigLimit = Math.Min(brigades.Count, MaxChoices);
        for (int i = 0; i < brigLimit; i++)
        {
            BrigadeEntry b = brigades[i];
            string callsign = !string.IsNullOrEmpty(b.Callsign)
                ? MenuText.Upper(b.Callsign, 12)
                : "B" + b.Id.ToString(CultureInfo.InvariantCulture);
            string tmpl = ShortTemplate(b.Template);
            string mission = ShortMission(b.Mission);
            int maxCount = Math.Max(b.AliveCount, b.MaxCount);
            string strength = b.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" + maxCount.ToString(CultureInfo.InvariantCulture);
            string group = callsign + MenuText.Dot + tmpl + " " + strength;
            string stateBase = mission + MenuText.Dot + MenuText.Upper(b.FrontName, 10) + " (" + strength + ")";

            if (b.InMicroOverride)
            {
                string rejoinPreview = callsign + MenuText.Dot + tmpl + MenuText.Dot + "REJOIN " + MenuText.Upper(b.FrontName, 10);
                MenuRow rejoin = MenuRow.Action(
                    "general/verb/brigade/rejoin/" + b.Id,
                    "form-up",
                    MenuText.Upper("REJOIN " + callsign, 22),
                    stateBase,
                    "RELEASE MICRO OVERRIDE / RETURN TO " + MenuText.Upper(b.FrontName, 14),
                    "REJOINING " + callsign,
                    MenuTone.Caution);
                rejoin.Group = group;
                rejoin.Index = b.Id;
                rejoin.Pill = "REJOIN";
                rejoin.PreviewNote = MenuText.Upper(rejoinPreview, 30);
                if (seatBlock != null) rejoin.Blocked = seatBlock;
                flatMoves.Add(Reg(rejoin, bind));
            }

            int destLimit = Math.Min(b.Destinations.Count, MaxChoices);
            for (int j = 0; j < destLimit; j++)
            {
                WorldWarDestFront d = b.Destinations[j];
                string destShort = MenuText.Upper(d.Name, 9);
                string label = MenuText.Upper(MenuText.Upper(callsign, 9) + " TO " + destShort, 22);
                string preview = d.PreviewLine.Length > 0 ? MenuText.Upper(d.PreviewLine, 30) : "ASSIGN TO " + MenuText.Upper(d.Name, 14);
                MenuRow destRow = MenuRow.Action(
                    "general/verb/reassign/" + b.Id + "/" + d.FrontId,
                    "form-up",
                    label,
                    stateBase,
                    preview.Replace(MenuText.Dot, " / "),
                    "ASSIGNING " + callsign,
                    d.HasGapWarning ? MenuTone.Caution : MenuTone.Normal);
                destRow.Group = group;
                destRow.Index = d.FrontId;
                destRow.Pill = d.HasGapWarning ? "GAP!" : "MOVE";
                destRow.PreviewNote = preview;
                destRow.PreviewWarn = d.HasGapWarning;
                if (seatBlock != null) destRow.Blocked = seatBlock;
                flatMoves.Add(Reg(destRow, bind));
            }
        }

        if (flatMoves.Count == 0)
        {
            MenuRow none = MenuRow.Action("general/orders/reassign/none", "form-up", "NO MOVES AVAILABLE", "NO FORCES OR DEST", "NEED BRIGADE AND 2+ FRONTS");
            none.Blocked = "NONE";
            flatMoves.Add(none);
        }

        MenuRow sub = MenuRow.Submenu(
            "general/orders/reassign",
            "form-up",
            "REASSIGN",
            brigades.Count.ToString(CultureInfo.InvariantCulture) + " BRIGADES",
            "REASSIGN OR REJOIN BRIGADE",
            "REASSIGN",
            "MOVES",
            flatMoves);
        sub.Pill = brigades.Count.ToString(CultureInfo.InvariantCulture);
        sub.PreviewNote = "PICK BRIGADE TRANSFER OR REJOIN";
        return sub;
    }

    private static MenuRow InGroup(string group, MenuRow row)
    {
        row.Group = group;
        return row;
    }

    private static MenuRow BuildAggressivenessSubmenu(MenuWorld w, Func<MenuRow, Action> bind, string frontShort, bool seatLocked)
    {
        WorldWarFront sel = SelectedFront(w);
        string carefulPrev = sel != null && sel.PreviewAggrCareful.Length > 0 ? sel.PreviewAggrCareful : "SLOWER LAUNCH, LOWER LOSSES";
        string balancedPrev = sel != null && sel.PreviewAggrBalanced.Length > 0 ? sel.PreviewAggrBalanced : "STANDARD LAUNCH & LOSSES";
        string rushPrev = sel != null && sel.PreviewAggrRush.Length > 0 ? sel.PreviewAggrRush : "FASTEST LAUNCH, HIGHER LOSSES";

        string seatBlock = SeatBlockReason(w, seatLocked);
        if (seatBlock == null && w.WarSelectedFrontId <= 0) seatBlock = "NO FRONT";

        var choices = new List<MenuRow>(3)
        {
            MakeVerbAction("general/verb/aggr/careful", "escort", "CAREFUL", carefulPrev, w.WarSelectedAggressiveness == WarAggressiveness.Careful, seatBlock, false, bind),
            MakeVerbAction("general/verb/aggr/balanced", "scope", "BALANCED", balancedPrev, w.WarSelectedAggressiveness == WarAggressiveness.Balanced, seatBlock, false, bind),
            MakeVerbAction("general/verb/aggr/rush", "engage", "RUSH", rushPrev, w.WarSelectedAggressiveness == WarAggressiveness.Rush, seatBlock, true, bind),
        };

        MenuRow sub = MenuRow.Submenu(
            "general/orders/aggressiveness",
            "scope",
            "AGGRESSIVENESS",
            "NOW: " + AggrWord(w.WarSelectedAggressiveness),
            "CAREFUL, BALANCED, OR RUSH",
            frontShort,
            "TEMPO",
            choices);
        sub.Pill = ShortAggr(w.WarSelectedAggressiveness);
        sub.PreviewNote = frontShort + MenuText.Dot + "TEMPO: " + AggrWord(w.WarSelectedAggressiveness);
        return sub;
    }

    private static MenuRow MakeVerbAction(
        string id,
        string icon,
        string label,
        string preview,
        bool current,
        string blocked,
        bool warn,
        Func<MenuRow, Action> bind)
    {
        string upperPreview = MenuText.Upper(preview, 30);
        MenuRow row = MenuRow.Action(
            id,
            icon,
            label,
            upperPreview,
            upperPreview.Replace(MenuText.Dot, " / "),
            label,
            current ? MenuTone.Active : warn ? MenuTone.Caution : MenuTone.Normal);
        row.Pill = current ? "NOW" : warn ? "RISK" : null;
        row.PreviewNote = upperPreview;
        row.PreviewWarn = warn;
        if (blocked != null) row.Blocked = blocked;
        return Reg(row, bind);
    }

    private static MenuRow Reg(MenuRow row, Func<MenuRow, Action> bind)
    {
        if (bind != null) row.Run = bind(row);
        return row;
    }

    private static WorldWarFront SelectedFront(MenuWorld w)
    {
        for (int i = 0; i < w.WarFronts.Count; i++)
            if (w.WarFronts[i].Id == w.WarSelectedFrontId) return w.WarFronts[i];
        return w.WarFronts.Count > 0 ? w.WarFronts[0] : null;
    }

    private static string SeatBlockReason(MenuWorld w, bool seatLocked)
    {
        if (w.WarSeated) return null;
        if (seatLocked) return "SEAT LOCKED";
        if (w.WarCanTakeSeat) return null;
        if (w.WarSeatHolder.Length > 0)
            return "SEAT HELD BY " + MenuText.Upper(w.WarSeatHolder, 12);
        return "SEAT UNAVAILABLE";
    }

    private static string SourceWord(WarFrontSource src) => src switch
    {
        WarFrontSource.Look => "LOOK",
        WarFrontSource.Map => "MAP",
        WarFrontSource.Manual => "PICKED",
        _ => "NEAR",
    };

    private static string PostureWord(WarPosture p) => p switch
    {
        WarPosture.Attack => "ATTACK",
        WarPosture.FallBack => "FALL BACK",
        _ => "HOLD",
    };

    private static string ShortPosture(WarPosture p) => p switch
    {
        WarPosture.Attack => "ATK",
        WarPosture.FallBack => "FALL",
        _ => "HOLD",
    };

    private static string AggrWord(WarAggressiveness a) => a switch
    {
        WarAggressiveness.Careful => "CAREFUL",
        WarAggressiveness.Rush => "RUSH",
        _ => "BALANCED",
    };

    private static string ShortAggr(WarAggressiveness a) => a switch
    {
        WarAggressiveness.Careful => "SLOW",
        WarAggressiveness.Rush => "RUSH",
        _ => "BAL",
    };

    private static string ShortRole(WarRegimentRole r) => r switch
    {
        WarRegimentRole.Strike => "STK",
        WarRegimentRole.Reserve => "RES",
        _ => "LINE",
    };

    private static string ShortTemplate(WarBrigadeTemplate t) => t switch
    {
        WarBrigadeTemplate.Armored => "ARM",
        WarBrigadeTemplate.Mech => "MECH",
        WarBrigadeTemplate.Recon => "REC",
        WarBrigadeTemplate.ShoradSam => "SAM",
        WarBrigadeTemplate.Artillery => "ART",
        WarBrigadeTemplate.Engineer => "ENG",
        WarBrigadeTemplate.UrbanAssault => "URB",
        WarBrigadeTemplate.ConvoyEscort => "ESC",
        WarBrigadeTemplate.Logistics => "LOG",
        _ => "BRG",
    };

    private static string ShortMission(WarBrigadeMission m) => m switch
    {
        WarBrigadeMission.Fallback => "FALLBACK",
        WarBrigadeMission.Garrison => "GARRISON",
        WarBrigadeMission.Patrol => "PATROL",
        WarBrigadeMission.ConvoyEscort => "ESCORT",
        WarBrigadeMission.FireSupport => "FIRES",
        WarBrigadeMission.Reserve => "RESERVE",
        WarBrigadeMission.MicroOverride => "MICRO",
        _ => "FRONT",
    };
}
