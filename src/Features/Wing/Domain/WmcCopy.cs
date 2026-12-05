using System;
using System.Globalization;
using System.Text;
using BoscaliSummer.Core.Ai.Flight.Ground;

namespace BoscaliSummer.Features.Wing.Domain;

internal static class LoadoutWords
{
    public const int BuildChars = 60, CaptionChars = 22, StationChars = 40, StoreChars = 48, LiveryChars = 36;
    public const string EmptyStore = "EMPTY", Standard = "STANDARD (FACTION)";
    public const string Unreadable = "This airframe's hardpoints cannot be read here";
    public const string NoAirframe = "NO AIRFRAME · pick one above";
    public const string ClientWhy = "HOST ONLY · the host launches the wing, so only the host edits loadouts and liveries";

    public static string Title(string code, bool custom) => code + " · " + (custom ? "CUSTOM LOADOUT" : "STANDARD FIT");

    public static string Chip(bool custom, bool supplyFit, out string state)
    {
        state = !custom ? "inert" : supplyFit ? "info" : "live";
        return !custom ? "STANDARD" : supplyFit ? "SUPPLY FIT" : "SAVED";
    }

    public static string Build(in FitSummary f, int emptyHere)
    {
        string s = Stations(f) + " FITTED · " + Mass(f.Mass) + " KG · " + Role(f);
        string caption = StationsCaption(f, emptyHere);
        return caption == "ALL FITTED" || s.Length + 3 + caption.Length > BuildChars ? s : s + " · " + caption;
    }

    public static string PickerHead(int station, string name) => "STATION " + WmcText.N(station + 1) + " · " + (name ?? "").ToUpperInvariant();
    public static string PickerHolds(string label) => string.IsNullOrEmpty(label) ? "EMPTY" : WmcText.Cut(label, 30) + " IS FITTED";

    public static string StationName(string name, int pylons)
    {
        string suffix = pylons > 1 ? " ×" + WmcText.N(pylons) : "";
        return WmcText.Cut(name, StationChars - suffix.Length) + suffix;
    }

    public static string Stations(in FitSummary f) => WmcText.N(f.Fitted) + "/" + WmcText.N(f.Stations);

    public static string Mass(float kg)
    {
        double v = Math.Round(Math.Max(0f, kg));
        return v < 1_000_000 ? v.ToString("N0", CultureInfo.InvariantCulture) : (v / 1000).ToString("N0", CultureInfo.InvariantCulture) + "t";
    }

    public static string Role(in FitSummary f)
    {
        int aa = f.Aam, ag = f.Agm + f.Bombs;
        if (aa + ag > 0)
        {
            if (aa > ag * 1.5f) return "A-A";
            if (ag > aa * 1.5f) return "A-G";
            return "MULTI";
        }
        if (f.Cargo > 0) return "CARGO";
        if (f.MslDef > 0) return "MSL DEF";
        if (f.Ecm > 0) return "ECM";
        return "UNARMED";
    }

    public static string StationsCaption(in FitSummary f, int emptyHere)
    {
        int empty = Math.Max(0, f.Stations - f.Fitted - f.Blocked - emptyHere);
        var sb = new StringBuilder();
        Part(sb, emptyHere, "EMPTY HERE", "EMPTY HERE");
        Part(sb, f.Blocked, "BLOCKED", "BLOCKED");
        Part(sb, empty, "EMPTY", "EMPTY");
        return sb.Length == 0 ? "ALL FITTED" : sb.ToString();
    }

    public static string EmptyHereAlert(int n) =>
        n <= 0 ? null : n == 1 ? "1 STATION LAUNCHES EMPTY HERE · clear it or fit another store"
        : WmcText.N(n) + " STATIONS LAUNCH EMPTY HERE · clear them or fit other stores";

    public static string Livery(string label) => WmcText.Cut(label, LiveryChars);

    private static void Part(StringBuilder sb, int n, string one, string many)
    {
        if (n <= 0) return;
        string part = WmcText.N(n) + " " + (n == 1 ? one : many);
        int add = (sb.Length > 0 ? 3 : 0) + part.Length;
        if (sb.Length + add > CaptionChars) return;
        if (sb.Length > 0) sb.Append(" · ");
        sb.Append(part);
    }
}

internal static class SquadronWords
{
    public const int SlotChars = 90;
    public const string ClientWhy = "THE HOST KEEPS THE SQUADRON ROSTER";
    public const string Empty = "NO PILOTS · RECRUIT below, or requisition on WMC SUPPLY";
    public const string StudioTip = "Open this pilot in STUDIO: save them for every mission, edit the look and bio.";
    public const string PerksTitle = "PERKS";
    public const string RowTip = "Open this pilot's dossier (WMC SUPPLY's pilot card picks who flies next).";
    public const string RecruitTip = "Recruit a pilot into the squadron (free). A new pilot starts at 0 XP.";
    public const string AirTip = "Send the nearest helicopter able to pick this pilot up (free; the rescue pays a bounty).";
    public const string ReleaseTip = "Hand this aircraft to the game's AI (press twice): the pilot reads FREE, the jet flies on.";

    public static string LocalTip(string cost) =>
        "Search for this pilot locally (press twice): " + cost + ", back in 5:00. Not refunded if the pilot is lost meanwhile.";

    public static string Row(PilotStatus s, bool next, int number)
    {
        switch (s)
        {
            case PilotStatus.Inbound: return "INBOUND";
            case PilotStatus.Flying: return number > 0 ? "FLYING #" + WmcText.N(number) : "FLYING";
            case PilotStatus.Downed: return "DOWNED — SAR";
            case PilotStatus.Rescue: return "SAR #" + WmcText.N(number) + " GOING";
            case PilotStatus.Missing: return "MIA";
            case PilotStatus.LocalSar: return "LOCAL SAR";
            case PilotStatus.Captured: return "CAPTURED";
            case PilotStatus.Kia: return "KIA";
            default: return next ? "FREE · NEXT UP" : "FREE";
        }
    }

    public static string Tag(PilotStatus s, bool next, int number, float localLeft)
    {
        switch (s)
        {
            case PilotStatus.Free: return next ? "NEXT UP" : "FREE";
            case PilotStatus.Downed: return "DOWNED";
            case PilotStatus.Rescue: return "SAR #" + WmcText.N(number);
            case PilotStatus.LocalSar: return localLeft >= 0f ? "LOCAL SAR · " + WmcText.Clock(localLeft) : "LOCAL SAR";
            default: return Row(s, next, number);
        }
    }

    public static string CountLine(int pilots, int flying, int next, int sar, int mia, int captured, int kia)
    {
        if (pilots <= 0) return "NO PILOTS";
        var sb = new StringBuilder(WmcText.N(pilots) + (pilots == 1 ? " PILOT" : " PILOTS"));
        if (flying > 0) sb.Append(" · ").Append(WmcText.N(flying)).Append(" FLYING");
        if (next > 0) sb.Append(" · ").Append(WmcText.N(next)).Append(" NEXT UP");
        if (sar > 0) sb.Append(" · ").Append(WmcText.N(sar)).Append(" SAR");
        if (mia > 0) sb.Append(" · ").Append(WmcText.N(mia)).Append(" MIA");
        if (captured > 0) sb.Append(" · ").Append(WmcText.N(captured)).Append(" CAPTURED");
        if (kia > 0) sb.Append(" · ").Append(WmcText.N(kia)).Append(" KIA");
        return sb.ToString();
    }

    public const string SquadronTitle = "WING SQUADRON", FileTitle = "PERSONNEL FILE";

    public static string Rail(PilotStatus s, bool next)
    {
        switch (s)
        {
            case PilotStatus.Free: return next ? "info" : "inert";
            case PilotStatus.Inbound: return "info";
            case PilotStatus.Flying: return "live";
            case PilotStatus.Captured:
            case PilotStatus.Kia: return "danger";
            default: return "warn";
        }
    }

    public static string Airframe(string current, string lastFlew) =>
        !string.IsNullOrEmpty(current) ? current : !string.IsNullOrEmpty(lastFlew) ? "LAST FLEW " + lastFlew : "NO AIRFRAME YET";

    public static string FlyingSlot(int number, string element, string duty) => Cap("#" + WmcText.N(number) + " · " + element + " · " + duty);
    public static string InboundSlot(string phase, string field) => Cap(phase + (string.IsNullOrEmpty(field) ? "" : " · FROM " + field));
    public static string FreeSlot(bool next) => next ? "NEXT UP · FLIES THE NEXT LAUNCH" : "FREE · WMC SUPPLY SEATS THE NEXT UP FIRST";

    public static string DownedSlot(string localCost, bool air) =>
        Cap((air ? "DOWNED · AIR SAR SENDS A HELICOPTER · LOCAL SAR " : "DOWNED · NO HELICOPTER CAN GO · LOCAL SAR ") + localCost);

    public static string RescueSlot(int rescuer) => "SAR #" + WmcText.N(rescuer) + " EN ROUTE";
    public static string MissingSlot(string localCost, string duration) => Cap("MIA · NO SIGNAL · LOCAL SAR " + localCost + " SEARCHES " + duration);
    public static string LocalSarSlot(string countdown) => "LOCAL SAR · BACK IN " + countdown;
    public const string CapturedSlot = "CAPTURED · OUT FOR THIS MISSION";

    public static string KiaSlot(string cause, string killer) =>
        Cap("KIA" + (string.IsNullOrEmpty(cause) ? "" : " · " + cause.ToUpperInvariant())
            + (string.IsNullOrEmpty(killer) ? "" : " · BY " + killer.ToUpperInvariant()));

    public static string Record(int kills, int sorties) =>
        WmcText.N(kills) + (kills == 1 ? " KILL · " : " KILLS · ") + WmcText.N(sorties) + (sorties == 1 ? " SORTIE" : " SORTIES");

    public static string Persona(string persona) => "RADIO · " + WmcText.Cut((persona ?? "STANDARD").ToUpperInvariant(), 24);
    public static string ReleaseLabel(bool asking) => asking ? "RELEASE?" : "RELEASE";
    public static string ReleaseWhy(PilotStatus s, bool client) => client ? ClientWhy : s == PilotStatus.Flying ? null : "Only a flying pilot can be released";

    public static string ReleaseAsk(string callsign, int number) =>
        "Release #" + WmcText.N(number) + " " + callsign + " to the game's AI? The pilot reads FREE; the jet flies on. Press RELEASE again";

    public static string AirLabel(int rescuer) => rescuer > 0 ? "#" + WmcText.N(rescuer) + " GOING" : "AIR SAR";

    public static string AirWhy(PilotStatus s, bool client)
    {
        if (client) return ClientWhy;
        if (s == PilotStatus.Downed) return null;
        if (s == PilotStatus.Missing) return "No survivor signal: LOCAL SAR searches";
        if (s == PilotStatus.Rescue) return "A helicopter is already on the way";
        if (s == PilotStatus.LocalSar) return "A local search is already under way";
        return "Only a pilot down on land can be picked up";
    }

    public static string LocalLabel(bool asking, string countdown) =>
        !string.IsNullOrEmpty(countdown) ? countdown + " LEFT" : asking ? "LOCAL SAR?" : "LOCAL SAR";

    public static string LocalWhy(PilotStatus s, bool client)
    {
        if (client) return ClientWhy;
        if (s == PilotStatus.Downed || s == PilotStatus.Missing) return null;
        if (s == PilotStatus.LocalSar) return "A local search is already under way";
        if (s == PilotStatus.Rescue) return "A helicopter is already on the way";
        return "Only a missing or downed pilot can be searched for";
    }

    public const string LocalPending = "Checking for an ejection: wait for the survivor's signal";
    public const string LocalGone = "The survivor can no longer be reached";
    public const string NoFunds = "No funds to draw on";

    public static string LocalNeeds(string cost, string funds) => "Needs " + cost + " (funds " + funds + ")";

    public static string LocalAsk(string callsign, string cost, string duration) =>
        "Local search for " + callsign + ": " + cost + ", back in " + duration + ". Press LOCAL SAR again";

    public static string Alert(PilotStatus s, string callsign) =>
        s == PilotStatus.Downed ? callsign + " DOWNED — SAR NEEDED" : s == PilotStatus.Missing ? callsign + " MIA — NO SIGNAL" : null;

    public static string Hint(bool client, int pilots) =>
        client ? "The host keeps the squadron roster; you can look."
        : pilots == 0 ? "Recruit a pilot, or requisition on WMC SUPPLY: a new pilot is drafted at launch."
        : "A row opens the dossier; WMC SUPPLY's pilot card picks who flies next.";

    public static string Recruited(string callsign, string name) => "Recruited " + callsign + (string.IsNullOrEmpty(name) ? "" : " (" + name + ")");
    private static string Cap(string s) => WmcText.Cut(s, SlotChars);
}

internal static class StoreWords
{
    public static string Detail(StoreVerdict v, StoreKind kind, int ammo, int rank)
    {
        if (v != StoreVerdict.Ok) return Short(v, rank);
        string word = Kind(kind), rounds = ammo > 0 ? "×" + WmcText.N(ammo) : "";
        return word.Length == 0 ? rounds : rounds.Length == 0 ? word : word + " " + rounds;
    }

    public static string Short(StoreVerdict v, int rank)
    {
        switch (v)
        {
            case StoreVerdict.Missing: return "NOT INSTALLED";
            case StoreVerdict.NotOnStation: return "WRONG PYLON";
            case StoreVerdict.Disabled: return "SWITCHED OFF";
            case StoreVerdict.EventOnly: return "EVENT ONLY";
            case StoreVerdict.Restricted: return "RESTRICTED";
            case StoreVerdict.Blocked: return "BLOCKED";
            case StoreVerdict.NuclearNotYet: return "NOT YET";
            case StoreVerdict.NuclearRank: return "RANK " + WmcText.N(rank);
            default: return "";
        }
    }

    public static string Why(StoreVerdict v, int rank)
    {
        switch (v)
        {
            case StoreVerdict.Missing: return "This build does not have that store; the station launches empty.";
            case StoreVerdict.NotOnStation: return "That store no longer fits this station; it launches empty.";
            case StoreVerdict.Disabled: return "The game has switched that store off.";
            case StoreVerdict.EventOnly: return "Event content: this mission does not allow it.";
            case StoreVerdict.Restricted: return "This mission restricts that store; the station launches empty.";
            case StoreVerdict.Blocked: return "Another station's store keeps this one empty.";
            case StoreVerdict.NuclearNotYet: return "Nuclear stores open with escalation; until then the station launches empty.";
            case StoreVerdict.NuclearRank: return "Nuclear stores need rank " + WmcText.N(rank) + "; until then the station launches empty.";
            default: return "";
        }
    }

    public static string Row(string label, StoreVerdict v, int rank)
    {
        if (string.IsNullOrEmpty(label)) return "UNKNOWN STORE";
        if (v == StoreVerdict.Ok) return WmcText.Cut(label, LoadoutWords.StoreChars);
        string why = Short(v, rank);
        int room = LoadoutWords.StoreChars - 3 - why.Length;
        string name = label.Length <= room ? label : label.Substring(0, room).TrimEnd();
        return name + " · " + why;
    }

    public static string BlockedBy(string station) =>
        WmcText.Cut("BLOCKED BY " + (station ?? "").ToUpperInvariant(), LoadoutWords.StoreChars);

    public static string Kind(StoreKind kind)
    {
        switch (kind)
        {
            case StoreKind.AirToAir: return "A-A";
            case StoreKind.AirToGround: return "A-G";
            case StoreKind.Bomb: return "BOMB";
            case StoreKind.Ecm: return "ECM";
            case StoreKind.Cargo: return "CARGO";
            case StoreKind.MissileDefence: return "MSL DEF";
            default: return "";
        }
    }
}

internal enum DraftState : byte { New, Saved, Edited, NotSaved }

internal static class StudioWords
{
    public const string IdentityTitle = "IDENTITY", BioTitle = "BIO";
    public const string NotSaved = "NOT SAVED · SAVE keeps this pilot for every mission";
    public const string ClientRecord = "THE HOST KEEPS THIS MISSION'S ROSTER · your saved pilots are this machine's";
    public const string UnsavedAsk = "UNSAVED EDITS · press again to drop them";
    public const string Hint = "PILOT › or ‹ › opens a pilot; SAVE keeps identity and look for every mission. Every pilot starts a mission a ROOKIE.";
    public const string NoPilot = "NO PILOT · NEW makes one";

    public static string Chip(DraftState s, out string rail)
    {
        switch (s)
        {
            case DraftState.New: rail = "info"; return "NEW";
            case DraftState.Saved: rail = "live"; return "SAVED";
            case DraftState.Edited: rail = "warn"; return "EDITED";
            default: rail = "inert"; return "NOT SAVED";
        }
    }

    public static string Service(int missions, int sorties, int kills) =>
        Count(missions, "MISSION", "MISSIONS") + " · " + Count(sorties, "SORTIE", "SORTIES") + " · " + Count(kills, "KILL", "KILLS");

    public static string BestRank(int missions, int bestXp) =>
        missions <= 0 ? "NO MISSIONS YET" : "BEST RANK " + PilotPerks.RankName(PilotPerks.RankFor(bestXp));

    public static string DischargeWhy(PilotStatus s)
    {
        string w;
        switch (s)
        {
            case PilotStatus.Free: return null;
            case PilotStatus.Flying: w = "IN THE AIR"; break;
            case PilotStatus.Inbound: w = "ON A LAUNCH"; break;
            case PilotStatus.Downed:
            case PilotStatus.Rescue: w = "DOWNED — SAR"; break;
            case PilotStatus.Missing: w = "MIA"; break;
            case PilotStatus.LocalSar: w = "LOCAL SAR"; break;
            case PilotStatus.Captured: w = "CAPTURED"; break;
            default: w = "KIA"; break;
        }
        return "Only a free pilot can be discharged: " + w;
    }

    public static string RecruitLabel(bool onRoster, bool asking) => !onRoster ? "RECRUIT" : asking ? "DISCHARGE?" : "DISCHARGE";
    public const string RecruitTip = "Add this saved pilot to this mission now, a ROOKIE with 0 XP.";
    public const string DischargeTip = "Take this pilot off this mission's roster (press twice). A saved pilot stays saved.";

    public static string Hair(int h) => h <= 0 ? "BALD" : WmcText.N(h) + "/" + WmcText.N(PilotPortraitGenerator.HairCount - 1);
    public static string Face(int f) => WmcText.N(f + 1) + "/" + WmcText.N(PilotPortraitGenerator.FacesPerBody);
    public static string Scene(int s) => PilotPortraitGenerator.BackdropLabel(s);
    public static string BioCounter(int n) => WmcText.N(n) + "/" + WmcText.N(PilotText.BioChars);
    public static string Radio(ChatterPersona p) => p.ToString().ToUpperInvariant();
    public static string DeleteAsk(string callsign) => "Delete " + callsign + " from the saved pilots? Press DELETE again (this mission keeps them)";

    public static string ImportToast(int added, int skipped, int files) =>
        "IMPORT · " + WmcText.N(added) + " added, " + WmcText.N(skipped) + " skipped from " + Count(files, "file", "files");

    public static string ExportToast(int pilots) => "EXPORT · " + Count(pilots, "pilot", "pilots") + " to Pilots/exported_pilots.json";
    public static string Saved(string callsign) => "Saved " + callsign;
    public static string SaveFailed => "Could not write pilots.user.json: the pilot is not saved";
    private static string Count(int n, string one, string many) => WmcText.N(n) + " " + (n == 1 ? one : many);
}

internal static class SupplyWords
{
    public const int CodeChars = 12, NameChars = 20;
    public const string PilotTitle = "PILOT & CREW", AirframeTitle = "AIRFRAME", FitTitle = "FIT & FUEL", BaseTitle = "LAUNCH BASE";
    public const string NotFlyingTiles = "NOT FLYING · take off to see what your faction offers.";
    public const string NoneOffered = "NO AIRFRAME OFFERED · your faction's supply lists none here (Squadron/SandboxFreeCalls lists every one).";
    public const string NotFlyingBases = "Not flying: take off to see the fields in reach.";
    public const string NoField = "No friendly or unowned field in reach to launch from.";

    public static string Code(string code, string unitName)
    {
        string c = !string.IsNullOrEmpty(code) ? code : unitName ?? "";
        int space = c.IndexOf(' ');
        return WmcText.Cut(string.IsNullOrEmpty(code) && space > 0 ? c.Substring(0, space) : c, CodeChars);
    }

    public static string Name(string unitName, string code)
    {
        if (string.IsNullOrEmpty(unitName)) return "";
        string s = unitName;
        if (!string.IsNullOrEmpty(code) && s.Length > code.Length + 1 && s[code.Length] == ' '
            && s.StartsWith(code, StringComparison.OrdinalIgnoreCase))
            s = s.Substring(code.Length + 1).TrimStart();
        return WmcText.Cut(s, NameChars);
    }

    public static string BaseChip(int on, int total) =>
        total <= 0 ? "NO FIELD" : on <= 0 ? "ALL OFF" : on == 1 ? "1 BASE ON" : WmcText.N(on) + " BASES ON";

    public static string Fit(string fit) => fit == null ? "AUTO" : fit == CallSpec.YourLoadout ? "YOUR LOADOUT" : "CUSTOM";
    public static readonly int[] FuelSteps = { 25, 50, 75, 100 };

    public static int FuelIndex(int percent)
    {
        for (int i = 0; i < FuelSteps.Length; i++) if (FuelSteps[i] == percent) return i;
        return FuelSteps.Length - 1;
    }

    public static string PilotCaption(int index, int free) => free <= 0 ? "A NEW PILOT IS DRAFTED" : "NEXT FROM ROSTER · " + WmcText.N(index + 1) + " / " + WmcText.N(free);

    public static string FundsAfter(bool sandbox, float price, float funds, int stock) =>
        sandbox ? "SANDBOX · FREE CALLS" : "FUNDS AFTER " + Credits.Text(funds - price) + (stock > 0 ? " · " + WmcText.N(stock) + " IN STOCK" : " · NONE IN STOCK");

    public static string FieldDistance(float km) => WmcText.N((int)Math.Round(km)) + " KM";

    public static string ShortRunway(string unitName, string code, float runwayMetres, int fuelPercent) =>
        TakeoffRuns.Short(unitName, runwayMetres, fuelPercent)
            ? "SHORT RUNWAY · " + WmcText.N((int)Math.Round(runwayMetres)) + " M HERE · "
              + (fuelPercent >= 100 ? "A FULLY FUELLED " + code : code + " AT " + WmcText.N(fuelPercent) + "% FUEL") + " NEEDS ABOUT "
              + (TakeoffRuns.NeedMetres(unitName, fuelPercent) / 1000f).ToString("0.0", CultureInfo.InvariantCulture)
              + " KM AND MAY NOT GET AIRBORNE · " + (fuelPercent > FuelSteps[0] ? "LESS FUEL OR " : "") + "A LONGER FIELD"
            : null;

    public static float InboundProgress(InboundPhase p) => 0.1f + 0.2f * (int)p;
    public static string Requisition(float price) => "REQUISITION · " + Credits.Price(price);

    public static string Hint(bool client, int inbound)
    {
        if (client) return "The host runs SUPPLY; you can look, the host requisitions.";
        return inbound > 0 ? WmcText.N(inbound) + " inbound · they join as they take off" : null;
    }
}
