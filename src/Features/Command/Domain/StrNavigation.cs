using System.Collections.Generic;
using System.Globalization;

namespace BoscaliSummer.Features.Command.Domain;

internal sealed class RebuildGate
{
    private readonly float interval;
    private bool built;
    private int lastRevision;
    private float lastAt;

    public RebuildGate(float minIntervalSeconds) { interval = minIntervalSeconds > 0f ? minIntervalSeconds : 0f; }

    public bool ShouldRebuild(int rawRevision, float now)
    {
        if (float.IsNaN(now)) return false;
        if (built)
        {
            if (rawRevision == lastRevision) return false;
            if (now >= lastAt && now - lastAt < interval) return false;
        }
        built = true; lastRevision = rawRevision; lastAt = now;
        return true;
    }

    public void Reset() { built = false; }
}

internal readonly struct StrPagePlan
{
    public readonly bool Hero;
    public readonly bool ProposalTickets;
    public readonly bool Lanes;
    public readonly bool Posture;

    private StrPagePlan(bool hero, bool tickets, bool lanes, bool posture)
    {
        Hero = hero; ProposalTickets = tickets; Lanes = lanes; Posture = posture;
    }

    public static StrPagePlan For(StrBoardMode mode)
    {
        switch (mode)
        {
            case StrBoardMode.Operation: return new StrPagePlan(true, false, true, true);
            case StrBoardMode.Proposals: return new StrPagePlan(false, true, true, true);
            case StrBoardMode.Assessing: return new StrPagePlan(false, false, true, true);
            case StrBoardMode.NoOpening: return new StrPagePlan(false, false, true, true);
            case StrBoardMode.Reduced: return new StrPagePlan(false, false, true, false);
            default: return new StrPagePlan(false, false, false, false);
        }
    }

    public static bool ShowsLane(StrBoardMode mode, StrFrontRow row) =>
        row != null && !(mode == StrBoardMode.Proposals && !row.Offer.IsNone);
}

internal static class StrAnchors
{
    public static StrAct LocateGate(StrViewModel vm, StrItemId id) =>
        TryGet(vm, id, out _, out _) ? new StrAct(StrWhy.None, "") : new StrAct(StrWhy.Gone, "NO KNOWN PLACE ON THE MAP FOR THIS ITEM");

    public static bool TryGet(StrViewModel vm, StrItemId id, out float x, out float z)
    {
        x = z = float.NaN;
        if (vm == null) return false;
        switch (id.Kind)
        {
            case StrItemKind.Effort:
                if (vm.Effort.Live && vm.Effort.Id == id) { x = vm.Effort.X; z = vm.Effort.Z; }
                break;
            case StrItemKind.Proposal:
                StrProposalRow p = StrGate.Proposal(vm, id);
                if (p != null) { x = p.X; z = p.Z; }
                break;
            case StrItemKind.Front:
                for (int i = 0; i < vm.FrontCount && i < vm.Fronts.Length; i++)
                    if (vm.Fronts[i] != null && vm.Fronts[i].Id == id) { x = vm.Fronts[i].X; z = vm.Fronts[i].Z; break; }
                break;
            case StrItemKind.Sortie:
                StrSortieRow s = StrGate.Sortie(vm, id);
                if (s != null && s.SiteKnown) { x = s.X; z = s.Z; }
                break;
            case StrItemKind.Post:
                for (int i = 0; i < vm.PostCount && i < vm.Posts.Length; i++)
                    if (vm.Posts[i] != null && vm.Posts[i].Id == id) { x = vm.Posts[i].X; z = vm.Posts[i].Z; break; }
                break;
        }
        bool known = float.IsFinite(x) && float.IsFinite(z);
        if (!known) x = z = float.NaN;
        return known;
    }
}

internal sealed class StrOrdinals
{
    public const int Max = 99;

    private readonly string[] tags = new string[Max + 1];
    private readonly Dictionary<string, int> byText = new Dictionary<string, int>();
    private readonly Dictionary<int, int> byNumber = new Dictionary<int, int>();
    private int next = 1;

    public StrOrdinals(string prefix)
    {
        tags[0] = "";
        for (int i = 1; i <= Max; i++) tags[i] = (prefix ?? "") + i.ToString(CultureInfo.InvariantCulture);
    }

    public int Of(string key)
    {
        if (key == null) return 0;
        if (byText.TryGetValue(key, out int n)) return n;
        if (next > Max) return 0;
        byText[key] = next;
        return next++;
    }

    public int Of(int key)
    {
        if (byNumber.TryGetValue(key, out int n)) return n;
        if (next > Max) return 0;
        byNumber[key] = next;
        return next++;
    }

    public string Tag(int number) => number >= 0 && number <= Max ? tags[number] : "";

    public void Reset()
    {
        byText.Clear();
        byNumber.Clear();
        next = 1;
    }
}
