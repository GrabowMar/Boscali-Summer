using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Chatter;

namespace BoscaliSummer.Features.Radio.Runtime;

/// <summary>
/// Asks the airborne player over the radio whether to accept a contract, arm and fire a ready OPS mission, or send the
/// drones to strike, and carries out a YES.
/// </summary>
internal sealed class RadioAsks
{
    private const float ContractGap = 150f, PerkGap = 150f, DroneGap = 60f, AirborneAlt = 30f;

    private readonly HashSet<int> known = new HashSet<int>(), active = new HashSet<int>(), seen = new HashSet<int>();
    private readonly Dictionary<string, bool> ready = new Dictionary<string, bool>(StringComparer.Ordinal);
    private readonly HashSet<string> listed = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> gone = new List<string>();
    private bool contractsBaseline, perksBaseline, couldStrike = true;
    private float lastContract = float.NegativeInfinity, lastPerk = float.NegativeInfinity, lastDrones = float.NegativeInfinity;
    private int selectWhenActive;

    public void Reset()
    {
        known.Clear();
        active.Clear();
        ready.Clear();
        contractsBaseline = perksBaseline = false;
        couldStrike = true;
        lastContract = lastPerk = lastDrones = float.NegativeInfinity;
        selectWhenActive = 0;
    }

    public void Tick(ChatterService radio, Aircraft me)
    {
        bool airborne = me != null && me.radarAlt > AirborneAlt;
        Contracts(radio, airborne);
        Perks(radio, airborne);
        Drones(radio, airborne);
    }

    private void Contracts(ChatterService radio, bool airborne)
    {
        if (!SecondaryObjectivesState.IsFresh) return;
        ChatterSpeaker command = radio.Station(ChatterNet.Command, "COMMAND");
        SecondaryObjectiveView offer = null;
        int activeCount = 0;
        seen.Clear();
        foreach (SecondaryObjectiveView o in SecondaryObjectivesState.Objectives)
        {
            if (o == null) continue;
            if (o.IsActive) { seen.Add(o.Id); activeCount++; }

            if (o.IsComplete && active.Contains(o.Id) && contractsBaseline)
                radio.Raise("command.contractdone", command, "contractdone:" + o.Id, ("title", o.Title ?? "the contract"));
            if (o.IsOffered && !known.Contains(o.Id) && (offer == null || o.Id < offer.Id)) offer = o;
        }
        active.Clear();
        active.UnionWith(seen);
        if (!contractsBaseline)
        {
            foreach (SecondaryObjectiveView o in SecondaryObjectivesState.Objectives) if (o != null && o.IsOffered) known.Add(o.Id);
            contractsBaseline = true;
            return;
        }
        if (selectWhenActive != 0 && active.Contains(selectWhenActive))
        {
            SecondaryObjectivesState.SelectForHud(selectWhenActive);
            selectWhenActive = 0;
        }
        if (offer == null || !airborne || SecondaryObjectivesState.IsActionPending || radio.Now - lastContract < ContractGap) return;
        if (SecondaryObjectivesState.ActiveLimit > 0 && activeCount >= SecondaryObjectivesState.ActiveLimit) return;
        int id = offer.Id;
        if (!radio.Ask(command, "command.askcontract", "contract:" + id,
                () => AcceptContract(radio, id),
                () => radio.Raise("command.contractno", command, "contractno:" + id),
                ("title", string.IsNullOrEmpty(offer.Title) ? "a contract" : offer.Title))) return;
        known.Add(id);
        lastContract = radio.Now;
    }

    private void AcceptContract(ChatterService radio, int id)
    {
        if (!SecondaryObjectivesState.Available || SecondaryObjectivesState.IsActionPending) return;
        bool stillOffered = false;
        foreach (SecondaryObjectiveView o in SecondaryObjectivesState.Objectives) if (o != null && o.Id == id && o.IsOffered) stillOffered = true;
        if (!stillOffered) return;
        SecondaryObjectivesState.RequestAccept(id);
        selectWhenActive = id;
        radio.Raise("command.contractyes", radio.Station(ChatterNet.Command, "COMMAND"), "contractyes:" + id);
    }

    private void Perks(ChatterService radio, bool airborne)
    {
        if (!SupportFrontState.Perks.Available) return;
        string candidate = null;
        listed.Clear();
        int count = SupportFrontState.Perks.PerkCount;
        for (int i = 0; i < count; i++)
        {
            string label = SupportFrontState.Perks.PerkLabel(i);
            if (string.IsNullOrEmpty(label)) continue;
            listed.Add(label);
            bool now = SupportFrontState.Perks.PerkCooldown(i) <= 0 && !SupportFrontState.Perks.PerkArmed(i);

            bool was = ready.TryGetValue(label, out bool before) && before;
            if (now && !was && perksBaseline && candidate == null) candidate = label;
            ready[label] = now;
        }

        if (ready.Count > listed.Count)
        {
            gone.Clear();
            foreach (string label in ready.Keys) if (!listed.Contains(label)) gone.Add(label);
            for (int i = 0; i < gone.Count; i++) ready.Remove(gone[i]);
            gone.Clear();
        }
        perksBaseline = true;
        if (candidate == null || !airborne || radio.Now - lastPerk < PerkGap) return;
        ChatterSpeaker ops = radio.Station(ChatterNet.Command, "OPS");
        string perk = candidate;
        if (radio.Ask(ops, "command.askperk", "perk:" + perk, () => ArmPerk(radio, perk), () => radio.Raise("command.perkno", ops, "perkno:" + perk), ("perk", perk)))
            lastPerk = radio.Now;
    }

    private static int PerkIndex(string label)
    {
        int count = SupportFrontState.Perks.PerkCount;
        for (int i = 0; i < count; i++) if (SupportFrontState.Perks.PerkLabel(i) == label) return i;
        return -1;
    }

    private void ArmPerk(ChatterService radio, string perk)
    {
        if (!SupportFrontState.Perks.Available) return;
        int i = PerkIndex(perk);
        if (i < 0 || SupportFrontState.Perks.PerkCooldown(i) > 0) return;

        if (!SupportFrontState.Perks.PerkArmed(i)) SupportFrontState.Perks.PerkPress(i);
        if (!SupportFrontState.Perks.PerkArmed(i)) return;
        ChatterSpeaker ops = radio.Station(ChatterNet.Command, "OPS");
        radio.Ask(ops, "command.askfire", "perkfire:" + perk, () => FirePerk(radio, perk), () => radio.Raise("command.fireno", ops, "fireno:" + perk), ("perk", perk));
    }

    private static void FirePerk(ChatterService radio, string perk)
    {
        if (!SupportFrontState.Perks.Available) return;
        int i = PerkIndex(perk);
        if (i < 0 || !SupportFrontState.Perks.PerkArmed(i)) return;

        if (SupportFrontState.Perks.PerkPress(i))
            radio.Raise("command.fireyes", radio.Station(ChatterNet.Command, "OPS"), "fireyes:" + perk);
    }

    private void Drones(ChatterService radio, bool airborne)
    {
        if (!AircraftCapabilityState.Drones.Available) return;
        bool can = (AircraftCapabilityState.Drones.Ready > 0 || AircraftCapabilityState.Drones.Linkable > 0) &&
            AircraftCapabilityState.Drones.CanStrike && !AircraftCapabilityState.Drones.Striking;
        bool fresh = can && !couldStrike;
        couldStrike = can;
        if (!fresh || !airborne || radio.Now - lastDrones < DroneGap) return;
        ChatterSpeaker vanguard = radio.Station(ChatterNet.Command, "VANGUARD");
        if (radio.Ask(vanguard, "command.askdrones", "drones",
                () =>
                {
                    if (!AircraftCapabilityState.Drones.Available || !AircraftCapabilityState.Drones.CanStrike ||
                        (AircraftCapabilityState.Drones.Ready == 0 && AircraftCapabilityState.Drones.Linkable == 0)) return;
                    AircraftCapabilityState.Drones.Strike();
                    radio.Raise("command.dronesyes", vanguard, "dronesyes");
                },
                () => radio.Raise("command.dronesno", vanguard, "dronesno")))
            lastDrones = radio.Now;
    }
}
