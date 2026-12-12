using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Cockpit.Domain.Menu;

internal static class GeneralRadialPage
{
    public const int MaxChoices = 4;

    public static MenuCategory Build(MenuWorld w, Func<MenuRow, Action> bind, float angle, string key)
    {
        string frontShort = w.WarSelectedFrontName.Length > 0
            ? MenuText.Upper(w.WarSelectedFrontName, 14)
            : "NO FRONT";
        string seatTag = w.WarSeated ? "YOU" : w.WarSeatHolder.Length > 0
            ? MenuText.Upper(w.WarSeatHolder, 10)
            : "AI";
        string lookTag = w.WarFrontSource == WarFrontSource.Look ? "LOOK: " + frontShort : frontShort;

        var cat = new MenuCategory("general", "GENERAL", angle, key, "ping-rally")
        {
            Context = seatTag + MenuText.Dot + lookTag,
            DynamicRows = true,
            HubNote = lookTag + MenuText.Dot + (w.WarSeated ? "SEATED" : "AI CMD"),
            HubWarn = !w.WarSeated,
            Reason = "NO WAR",
            EmptyTitle = "THEATER INACTIVE",
            EmptyBody = "NO ACTIVE FRONT LINE",
        };

        if (!w.WarAvailable) return cat;

        cat.Rows.Add(Reg(BuildSeatRow(w), bind));
        cat.Rows.Add(Reg(BuildFrontRow(w, bind), bind));
        cat.Rows.Add(Reg(BuildOrdersRow(w, bind, frontShort), bind));
        cat.Rows.Add(Reg(BuildStaffRow(w, bind, frontShort), bind));

        if (w.WarSeated)
        {
            cat.Badge = "SEAT";
            cat.BadgeShow = true;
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

    private static MenuRow BuildSeatRow(MenuWorld w)
    {
        if (w.WarSeated)
        {
            MenuRow rel = MenuRow.Action(
                "general/seat/release",
                "cockpit-view",
                "RELEASE SEAT",
                "STAFF ACTIVE",
                "KEEP ORDERS AND RELEASE SEAT",
                "SEAT RELEASED",
                MenuTone.Active);
            rel.Pill = "YOU";
            rel.PreviewNote = "STANDING ORDERS STAY IN FORCE";
            return rel;
        }

        string holder = w.WarSeatHolder.Length > 0 ? MenuText.Upper(w.WarSeatHolder, 14) : "";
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

    private static MenuRow BuildOrdersRow(MenuWorld w, Func<MenuRow, Action> bind, string frontShort)
    {
        var verbs = new List<MenuRow>(MaxChoices)
        {
            Reg(BuildPostureSubmenu(w, bind, frontShort), bind),
            Reg(BuildOffensiveSubmenu(w, bind, frontShort), bind),
            Reg(BuildReassignSubmenu(w, bind), bind),
            Reg(BuildAggressivenessSubmenu(w, bind, frontShort), bind),
        };

        string state = w.WarSeated
            ? frontShort + MenuText.Dot + "4 VERBS"
            : "TAKE SEAT FIRST";
        MenuRow orders = MenuRow.Submenu(
            "general/orders",
            "engage",
            "ORDERS",
            state,
            "POSTURE, OFFENSIVE, REASSIGN, AGGRESSIVENESS",
            frontShort,
            "VERBS",
            verbs);
        orders.Pill = w.WarSeated ? "4" : "LOCK";
        orders.PreviewNote = w.WarSeated ? frontShort + MenuText.Dot + "4 COMMANDS" : "TAKE SEAT TO ISSUE ORDERS";
        orders.PreviewWarn = !w.WarSeated;
        return orders;
    }

    private static MenuRow BuildStaffRow(MenuWorld w, Func<MenuRow, Action> bind, string frontShort)
    {
        WarDirective plan = SelectedFront(w)?.Directive ?? default;
        string blocked = SeatBlockReason(w) ?? (w.WarSelectedFrontId <= 0 ? "NO FRONT" : null);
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

    private static MenuRow BuildPostureSubmenu(MenuWorld w, Func<MenuRow, Action> bind, string frontShort)
    {
        WorldWarFront sel = SelectedFront(w);
        string holdPreview = sel != null && sel.PreviewPostureHold.Length > 0 ? sel.PreviewPostureHold : "DIG IN & HOLD LINE";
        string atkPreview = sel != null && sel.PreviewPostureAttack.Length > 0 ? sel.PreviewPostureAttack : "PRESS FORWARD ALONG FRONT";
        string fbPreview = sel != null && sel.PreviewPostureFallBack.Length > 0 ? sel.PreviewPostureFallBack : "YIELD GROUND, CONSERVE FORCE";

        string seatBlock = SeatBlockReason(w);
        if (seatBlock == null && w.WarSelectedFrontId <= 0) seatBlock = "NO FRONT";

        WarIntent intent = sel?.Directive.Intent ?? WarIntent.Auto;
        var choices = new List<MenuRow>(MaxChoices)
        {
            MakeVerbAction("general/verb/posture/hold", "escort", "HOLD", holdPreview, intent == WarIntent.Hold, seatBlock, false, bind),
            MakeVerbAction("general/verb/posture/attack", "engage", "ADVANCE", atkPreview, intent == WarIntent.Advance, seatBlock, false, bind),
            MakeVerbAction("general/verb/posture/fallback", "break-off", "FALL BACK", fbPreview, intent == WarIntent.Withdraw, seatBlock, false, bind),
            MakeVerbAction("general/verb/staff/delegate", "scope", "DELEGATE", "STAFF CHOOSES OBJECTIVES", intent == WarIntent.Auto, seatBlock, false, bind),
        };

        MenuRow sub = MenuRow.Submenu(
            "general/orders/posture",
            "escort",
            "POSTURE",
            "NOW: " + PostureWord(w.WarSelectedPosture),
            "SET INTENT OR DELEGATE",
            frontShort,
            "POSTURE",
            choices);
        sub.Pill = ShortPosture(w.WarSelectedPosture);
        sub.PreviewNote = frontShort + MenuText.Dot + "POSTURE: " + PostureWord(w.WarSelectedPosture);
        return sub;
    }

    private static MenuRow BuildOffensiveSubmenu(MenuWorld w, Func<MenuRow, Action> bind, string frontShort)
    {
        string seatBlock = SeatBlockReason(w);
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
            row.Pill = t.OddsRatio > 0f ? t.OddsRatio.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "X" : "TGT";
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
        sub.Pill = w.WarTargets.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        sub.PreviewNote = frontShort + MenuText.Dot + (w.WarTargets.Count > 0 ? "PICK OFFENSIVE TARGET" : "NO TARGET IN 3 HOPS");
        return sub;
    }

    private static MenuRow BuildReassignSubmenu(MenuWorld w, Func<MenuRow, Action> bind)
    {
        string seatBlock = SeatBlockReason(w);
        var regRows = new List<MenuRow>(MaxChoices);
        int regLimit = Math.Min(w.WarRegiments.Count, MaxChoices);
        for (int i = 0; i < regLimit; i++)
        {
            WorldWarRegiment r = w.WarRegiments[i];
            var destRows = new List<MenuRow>(MaxChoices);
            int destLimit = Math.Min(r.Destinations.Count, MaxChoices);
            for (int j = 0; j < destLimit; j++)
            {
                WorldWarDestFront d = r.Destinations[j];
                string preview = d.PreviewLine.Length > 0 ? MenuText.Upper(d.PreviewLine, 30) : "MOVE TO " + MenuText.Upper(d.Name, 14);
                MenuRow destRow = MenuRow.Action(
                    "general/verb/reassign/" + r.Id + "/" + d.FrontId,
                    "form-up",
                    MenuText.Upper(d.Name, 18),
                    preview,
                    preview,
                    "MOVING REG " + r.Id,
                    d.HasGapWarning ? MenuTone.Caution : MenuTone.Normal);
                destRow.Index = d.FrontId;
                destRow.Pill = d.HasGapWarning ? "GAP!" : "MOVE";
                destRow.PreviewNote = preview;
                destRow.PreviewWarn = d.HasGapWarning;
                if (seatBlock != null) destRow.Blocked = seatBlock;
                destRows.Add(Reg(destRow, bind));
            }

            if (destRows.Count == 0)
            {
                MenuRow none = MenuRow.Action("general/orders/reassign/" + r.Id + "/none", "form-up", "NO OTHER FRONT", "ONLY ONE FRONT", "NEED 2+ FRONTS TO MOVE");
                none.Blocked = "NO DEST";
                destRows.Add(none);
            }

            string regLabel = "REG " + r.Id + " (" + ShortRole(r.Role) + ")";
            string regState = MenuText.Upper(r.FrontName, 14) + MenuText.Dot + r.UnitCount + "U";
            MenuRow regSub = MenuRow.Submenu(
                "general/orders/reassign/" + r.Id,
                "form-up",
                regLabel,
                regState,
                "PICK DESTINATION FRONT",
                regLabel,
                "DEST",
                destRows);
            regSub.Pill = r.UnitCount + "U";
            regSub.PreviewNote = regLabel + MenuText.Dot + regState;
            regRows.Add(Reg(regSub, bind));
        }

        if (regRows.Count == 0)
        {
            MenuRow none = MenuRow.Action("general/orders/reassign/none", "form-up", "NO REGIMENTS", "NO FORCES ASSIGNED", "NO FRIENDLY REGIMENTS");
            none.Blocked = "NONE";
            regRows.Add(none);
        }

        MenuRow sub = MenuRow.Submenu(
            "general/orders/reassign",
            "form-up",
            "REASSIGN",
            w.WarRegiments.Count > 0 ? w.WarRegiments.Count + " REGIMENTS" : "NO REGIMENTS",
            "MOVE REGIMENT TO ANOTHER FRONT",
            "REASSIGN",
            "REGIMENTS",
            regRows);
        sub.Pill = w.WarRegiments.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        sub.PreviewNote = w.WarRegiments.Count > 0 ? "PICK REGIMENT TO MOVE" : "NO REGIMENTS";
        return sub;
    }

    private static MenuRow BuildAggressivenessSubmenu(MenuWorld w, Func<MenuRow, Action> bind, string frontShort)
    {
        WorldWarFront sel = SelectedFront(w);
        string carefulPrev = sel != null && sel.PreviewAggrCareful.Length > 0 ? sel.PreviewAggrCareful : "SLOWER LAUNCH, LOWER LOSSES";
        string balancedPrev = sel != null && sel.PreviewAggrBalanced.Length > 0 ? sel.PreviewAggrBalanced : "STANDARD LAUNCH & LOSSES";
        string rushPrev = sel != null && sel.PreviewAggrRush.Length > 0 ? sel.PreviewAggrRush : "FASTEST LAUNCH, HIGHER LOSSES";

        string seatBlock = SeatBlockReason(w);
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
            upperPreview,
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

    private static string SeatBlockReason(MenuWorld w)
    {
        if (w.WarSeated) return null;
        if (!w.WarCanTakeSeat && w.WarSeatHolder.Length > 0)
            return "SEAT HELD BY " + MenuText.Upper(w.WarSeatHolder, 12);
        return "TAKE SEAT FIRST";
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
}
