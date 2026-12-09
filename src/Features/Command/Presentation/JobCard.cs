using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Presentation;

internal sealed class JobCard : AvPart
{
    private const float Pad = 12f, Gap = 6f, ActionH = 26f, StepH = 24f, StepTagW = 44f, BadgeSize = 26f;
    private const int MaxInlineSteps = 4;

    private static readonly string[] SerialCache = BuildSerialCache();

    private readonly AvFrame frame, iconBadgeFrame, kindFrame;
    private readonly Image headHit, rule, actionRule;
    private readonly TMP_Text iconBadgeGlyph, serialTag, kindTag, title, money, disclosure, line, actionStatusIcon, actionStatus, next, detail;
    private readonly TMP_Text[] stepTags = new TMP_Text[MaxInlineSteps];
    private readonly TMP_Text[] stepBodies = new TMP_Text[MaxInlineSteps];
    private readonly AvState[] stepStates = new AvState[MaxInlineSteps];
    private readonly AvControl locate, act, release;
    private JobRow row;
    private SecondaryObjectiveView entry;
    private bool fresh, hovered;
    private int inlineStepCount;
    private string missionKind = "CONTRACT";
    private MissionTaskPlot plot;
    private MissionTaskActions actions;
    private float placedWidth;

    internal bool Expanded { get; private set; }
    internal bool Expandable => entry != null;
    internal JobRow Row => row;

    internal JobCard(RectTransform parent, Action<JobCard> pick, Action<JobCard> onLocate, Action<JobCard> onAct, Action<JobCard> onRelease)
    {
        Rect = AvLay.Child(parent, "Job card");
        frame = AvFrame.Add(Rect, "Card frame", default);
        frame.Radius = 0f;
        frame.Stroke = 1f;
        frame.Bracket = 0f;
        frame.raycastTarget = false;
        headHit = AvLay.Solid(Rect, "Card header", Color.clear);
        actionRule = AvLay.Solid(Rect, "Action top divider", Color.clear);
        rule = AvLay.Solid(Rect, "Action divider", Color.clear);
        AvHit hit = AvHit.On(headHit);
        hit.Click = _ => pick?.Invoke(this);
        hit.Hover = h => { hovered = h; Restyle(); };

        iconBadgeFrame = AvFrame.Add(Rect, "IconBadge", default);
        iconBadgeFrame.Radius = 0f;
        iconBadgeFrame.Stroke = 1f;
        iconBadgeFrame.Bracket = 3f;
        iconBadgeFrame.raycastTarget = false;
        iconBadgeGlyph = AvIcons.Make(Rect, AvIcon.Crosshair, 15f, Color.white);

        serialTag = AvText.Make(Rect, "Serial", AvTextRole.Micro, "TSK·01", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(serialTag, false);

        kindFrame = AvFrame.Add(Rect, "Kind pill", default);
        kindFrame.Radius = 0f;
        kindFrame.Stroke = 1f;
        kindFrame.Bracket = 0f;
        kindFrame.raycastTarget = false;
        kindTag = AvText.Make(Rect, "Kind tag", AvTextRole.Label, "CONTRACT", TextAlignmentOptions.Center);
        AvText.Size(kindTag, AvTypeScale.Floor);
        AvText.Fit(kindTag, false);

        title = Label(Rect, "Title", AvTextRole.Head);
        money = Label(Rect, "Pay", AvTextRole.DataSmall, TextAlignmentOptions.TopRight);
        AvText.Fit(money, false);
        disclosure = AvIcons.Make(Rect, AvIcon.ChevronDown, 14f, Color.white);
        line = Label(Rect, "Detail", AvTextRole.ProseSmall);
        actionStatusIcon = AvIcons.Make(Rect, AvIcon.Clock, 12f, Color.white);
        actionStatusIcon.gameObject.SetActive(false);
        actionStatus = AvText.Make(Rect, "Action status", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(actionStatus, false);
        actionStatus.overflowMode = TextOverflowModes.Ellipsis;

        for (int i = 0; i < MaxInlineSteps; i++)
        {
            stepTags[i] = Label(Rect, "StepTag " + i, AvTextRole.Label, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(stepTags[i], false);
            stepBodies[i] = Label(Rect, "StepBody " + i, AvTextRole.Prose, TextAlignmentOptions.MidlineLeft);
            stepTags[i].gameObject.SetActive(false);
            stepBodies[i].gameObject.SetActive(false);
        }

        locate = AvControl.Make(Rect, new AvControl.Spec("Locate", () => onLocate?.Invoke(this), AvButtonStyle.Default, AvIcon.Focus2));
        act = AvControl.Make(Rect, new AvControl.Spec("Accept", () => onAct?.Invoke(this), AvButtonStyle.Primary, AvIcon.Check));
        release = AvControl.Make(Rect, new AvControl.Spec("Release", () => onRelease?.Invoke(this), AvButtonStyle.Quiet));
        locate.SingleLine();
        act.SingleLine();
        release.SingleLine();
        locate.Help = "Locate: moves the map to this job.";
        release.Help = "Release: hands this job back.";

        next = Label(Rect, "Next action", AvTextRole.Head);
        detail = Label(Rect, "Order detail", AvTextRole.ProseSmall);
        Restyle();
    }

    internal void Set(JobRow job, string km, SecondaryObjectiveView contract, bool isFresh, bool expanded, int serial = 0)
    {
        bool hasAct = !string.IsNullOrEmpty(job.Act);
        bool layoutChanged = Expandable != (contract != null) || Expanded != expanded || row.Mine != job.Mine || row.Act != job.Act;
        row = job; entry = contract; fresh = isFresh; Expanded = expanded && contract != null;
        if (!Expanded && plot != null) Detach();

        headHit.raycastTarget = Expandable;
        disclosure.gameObject.SetActive(Expandable);
        if (Expandable) AvIcons.Set(disclosure, Expanded ? AvIcon.ChevronUp : AvIcon.ChevronDown, 14f);

        string nextKind = ExtractMissionKind(in job, contract);
        if (!string.Equals(missionKind, nextKind, StringComparison.Ordinal))
        {
            missionKind = nextKind;
            layoutChanged = true;
        }
        AvIcons.Set(iconBadgeGlyph, KindIcon(missionKind, job.Kind), 15f);
        layoutChanged |= AvText.Set(serialTag, FormatSerial(serial));
        layoutChanged |= AvText.Set(kindTag, missionKind);
        layoutChanged |= AvText.Set(title, Clean(job.Title));
        string pay = FormatPay(job);
        layoutChanged |= AvText.Set(money, pay);

        string where = string.IsNullOrWhiteSpace(job.Detail) ? "" : Clean(job.Detail);
        string meta = BuildMeta(job, km, where, contract);
        layoutChanged |= AvText.Set(line, meta);
        AvText.Set(actionStatus, BuildActionSummary(in job, contract));

        int prevSteps = inlineStepCount;
        UpdateInlineSteps();
        if (prevSteps != inlineStepCount) layoutChanged = true;

        locate.Interactable = job.HasSite;
        act.gameObject.SetActive(hasAct);
        if (hasAct)
        {
            string actLabel = PrettyButton(job.Act);
            act.Label = actLabel;
            act.SetIcon(string.Equals(actLabel, "Arm", StringComparison.Ordinal) ? AvIcon.Target : AvIcon.Check);
            act.Interactable = job.ActLive;
        }
        release.gameObject.SetActive(job.Mine);

        next.gameObject.SetActive(Expanded);
        detail.gameObject.SetActive(Expanded);
        if (Expanded)
        {
            ObjectiveTasking task = entry.Tasking;
            layoutChanged |= AvText.Set(next, !fresh ? "Wait for a fresh host report." :
                !string.IsNullOrWhiteSpace(task?.NextAction) ? Clean(task.NextAction) :
                entry.IsOffered ? "Accept to take this work for the faction." : Clean(entry.Status));
            layoutChanged |= AvText.Set(detail, Detail(task));
        }

        Restyle();
        if (layoutChanged)
        {
            if (placedWidth > 0f) Arrange(placedWidth, true);
            Changed();
        }
    }

    private void UpdateInlineSteps()
    {
        inlineStepCount = 0;
        if (!row.Mine)
        {
            for (int i = 0; i < MaxInlineSteps; i++)
            {
                stepTags[i].gameObject.SetActive(false);
                stepBodies[i].gameObject.SetActive(false);
            }
            return;
        }

        ObjectiveTasking task = entry != null ? entry.Tasking : null;
        if (task != null && task.Phases != null && task.Phases.Length > 0)
        {
            int count = Mathf.Min(MaxInlineSteps, task.Phases.Length);
            for (int i = 0; i < count; i++)
            {
                ObjectivePhase p = task.Phases[i];
                string tag = p.Status == ObjectivePhaseStatus.Done ? "DONE"
                    : p.Status == ObjectivePhaseStatus.Current ? "NOW" : "NEXT";
                AvState st = p.Status == ObjectivePhaseStatus.Done ? AvState.Ready
                    : p.Status == ObjectivePhaseStatus.Current ? AvState.Caution : AvState.Inert;
                string body = Clean(p.Title);
                if (p.Status == ObjectivePhaseStatus.Done) body = "<s>" + body + "</s>";
                AvText.Set(stepTags[i], tag);
                AvText.Set(stepBodies[i], body);
                stepStates[i] = st;
                stepTags[i].gameObject.SetActive(true);
                stepBodies[i].gameObject.SetActive(true);
            }
            inlineStepCount = count;
        }
        else if (task != null && !string.IsNullOrWhiteSpace(task.NextAction))
        {
            AvText.Set(stepTags[0], "NOW");
            AvText.Set(stepBodies[0], Clean(task.NextAction));
            stepStates[0] = AvState.Caution;
            stepTags[0].gameObject.SetActive(true);
            stepBodies[0].gameObject.SetActive(true);
            inlineStepCount = 1;
        }

        for (int i = inlineStepCount; i < MaxInlineSteps; i++)
        {
            stepTags[i].gameObject.SetActive(false);
            stepBodies[i].gameObject.SetActive(false);
        }
    }

    internal void Attach(MissionTaskPlot sharedPlot, MissionTaskActions sharedActions)
    {
        if (plot != sharedPlot)
        {
            if (sharedPlot.Parent is JobCard previous) previous.Detach();
            plot = sharedPlot; actions = sharedActions;
            plot.Rect.SetParent(Rect, false); plot.Parent = this; plot.Height = 170f;
            actions.Rect.SetParent(Rect, false); actions.Parent = this;
            plot.Rect.gameObject.SetActive(true); actions.Rect.gameObject.SetActive(true);
            Changed();
        }
        plot.Set(entry, fresh);
    }

    private void Detach()
    {
        plot.Rect.gameObject.SetActive(false); actions.Rect.gameObject.SetActive(false);
        plot.Parent = null; actions.Parent = null;
        plot = null; actions = null;
        Changed();
    }

    public override float Measure(float width) => Arrange(width, false);

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        placedWidth = slot.W;
        AvLay.Fill(frame.rectTransform);
        Arrange(slot.W, true);
    }

    private float Arrange(float width, bool place)
    {
        float inner = Mathf.Max(1f, width - 2f * Pad), y = Pad;
        float contentX = Pad + BadgeSize + 10f;
        float contentW = Mathf.Max(40f, width - contentX - Pad);
        float iconSpace = Expandable ? 18f : 0f;
        float serialW = Mathf.Clamp(Mathf.Ceil(AvText.Width(serialTag)) + 2f, 40f, 56f);
        float kindW = Mathf.Clamp(Mathf.Ceil(AvText.Width(kindTag)) + 14f, 44f, 84f);
        const float kindH = 18f;
        float payWidth = Mathf.Min(contentW * 0.36f, AvText.Width(money) + 4f);
        float payHeight = AvText.Height(money, Mathf.Max(20f, payWidth));
        float titleHeight = AvText.Height(title, contentW);
        if (place)
        {
            AvLay.Place(iconBadgeFrame.rectTransform, Pad, y, BadgeSize, BadgeSize);
            AvLay.Place(iconBadgeGlyph.rectTransform, Pad, y, BadgeSize, BadgeSize);
            AvLay.Place(serialTag.rectTransform, contentX, y, serialW, kindH);
            AvLay.Place(kindFrame.rectTransform, contentX + serialW + 6f, y, kindW, kindH);
            AvLay.Place(kindTag.rectTransform, contentX + serialW + 8f, y, kindW - 4f, kindH);
            AvLay.Place(money, width - Pad - iconSpace - payWidth, y + 1f, payWidth, payHeight);
            if (Expandable) AvLay.Place(disclosure, width - Pad - 14f, y + 2f, 14f, 14f);
            AvLay.Place(title, contentX, y + kindH + 2f, contentW, titleHeight);
        }
        y = Mathf.Max(Pad + BadgeSize + 4f, y + kindH + 2f + titleHeight + 4f);

        float lineHeight = line.text.Length > 0 ? AvText.Height(line, inner) : 0f;
        if (place) AvLay.Place(line, Pad, y, inner, lineHeight);
        if (lineHeight > 0f) y += lineHeight + 6f;

        if (inlineStepCount > 0)
        {
            float bodyW = Mathf.Max(40f, inner - StepTagW - 10f);
            for (int i = 0; i < inlineStepCount; i++)
            {
                float bh = Mathf.Max(StepH, AvText.Height(stepBodies[i], bodyW) + 2f);
                if (place)
                {
                    AvLay.Place(stepTags[i], Pad, y, StepTagW, bh);
                    AvLay.Place(stepBodies[i], Pad + StepTagW + 10f, y, bodyW, bh);
                }
                y += bh;
            }
            y += 6f;
        }

        if (place) AvLay.Place(headHit.rectTransform, 0f, 0f, width, y);

        float ctrlY = y + 7f;
        if (place)
        {
            AvLay.Place(actionRule.rectTransform, Pad, y + 1f, inner, 1f);
            actionRule.enabled = true;
            if (!Expanded)
            {
                AvLay.Place(rule.rectTransform, Pad, y - 1f, inner, 0f);
                rule.enabled = false;
            }

            float right = width - Pad;
            if (row.Mine)
            {
                float relW = Mathf.Clamp(release.PreferredWidth + 14f, 70f, inner * 0.30f);
                right -= relW;
                AvLay.Place(release.Rect, right, ctrlY, relW, ActionH);
                right -= Gap;
            }
            if (act.gameObject.activeSelf)
            {
                float actW = Mathf.Clamp(act.PreferredWidth + 16f, 72f, inner * 0.34f);
                right -= actW;
                AvLay.Place(act.Rect, right, ctrlY, actW, ActionH);
                right -= Gap;
            }
            float locateW = Mathf.Clamp(locate.PreferredWidth + 14f, 68f, inner * 0.28f);
            float locateX = Mathf.Max(Pad, right - locateW);
            AvLay.Place(locate.Rect, locateX, ctrlY, locateW, ActionH);

            float statusW = locateX - Pad - 8f;
            bool showStatus = statusW >= 60f && actionStatus.text.Length > 0;
            bool showClock = showStatus && (actionStatus.text.IndexOf("OFFER", StringComparison.OrdinalIgnoreCase) >= 0 || actionStatus.text.IndexOf(':') >= 0);
            actionStatusIcon.gameObject.SetActive(showClock);
            actionStatus.gameObject.SetActive(showStatus);
            if (showClock)
            {
                AvLay.Place(actionStatusIcon.rectTransform, Pad, ctrlY + (ActionH - 12f) * 0.5f, 12f, 12f);
                AvLay.Place(actionStatus.rectTransform, Pad + 16f, ctrlY, Mathf.Max(0f, statusW - 16f), ActionH);
            }
            else if (showStatus)
            {
                AvLay.Place(actionStatus.rectTransform, Pad, ctrlY, statusW, ActionH);
            }
        }
        y = ctrlY + ActionH;
        if (!Expanded) return y + Pad;

        y += 10f;
        if (place)
        {
            rule.enabled = true;
            AvLay.Place(rule.rectTransform, Pad, y - 5f, inner, 1f);
        }
        float nextHeight = AvText.Height(next, inner);
        if (place) AvLay.Place(next, Pad, y, inner, nextHeight);
        y += nextHeight + Gap;
        float detailHeight = AvText.Height(detail, inner);
        if (place) AvLay.Place(detail, Pad, y, inner, detailHeight);
        y += detailHeight + Pad;
        if (plot != null)
        {
            if (place) plot.Place(new AvSlot(Pad, y, inner, plot.Height));
            y += plot.Height + Pad;
        }
        if (actions != null)
        {
            float height = actions.Measure(inner);
            if (place) actions.Place(new AvSlot(Pad, y, inner, height));
            y += height;
        }
        return y + Pad;
    }

    public override void Restyle()
    {
        if (Rect == null) return;
        Color picked = VanillaMfdRebuild.GlassKit.Picked();
        Color kindColor = KindColor(missionKind);
        Color border = Expanded ? VanillaMfdRebuild.GlassKit.Select().WithAlpha(0.75f)
            : hovered && Expandable ? VanillaMfdRebuild.GlassKit.Frame()
            : row.Mine ? picked.WithAlpha(0.28f) : Color.clear;
        frame.SetLeftBar(row.Mine ? 3f : 2f, row.Mine ? picked : kindColor.WithAlpha(0.68f));
        frame.Paint(Expanded ? VanillaMfdRebuild.GlassKit.Raised() : VanillaMfdRebuild.GlassKit.Card(), border);
        Color carbonTint = Color.Lerp(new Color(0.76f, 0.85f, 0.94f, 1f), AvStyleHost.FuiColor("select", AvTheme.RailInfo), 0.35f).WithAlpha(0.075f);
        AvTextures.AttachBacking(Rect, "TexHeaderCarbon", AvTextures.HeaderCarbon, carbonTint, 42f, new Vector2(1.1f, 1f));
        frame.rectTransform.SetAsFirstSibling();

        Color badgeTint = row.Mine ? picked : kindColor;
        iconBadgeFrame.SetBracket(3f, badgeTint.WithAlpha(0.55f));
        iconBadgeFrame.Paint(AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground), badgeTint.WithAlpha(0.35f));
        iconBadgeGlyph.color = badgeTint;
        serialTag.color = row.Mine ? picked : AvInk.Muted;

        kindFrame.Paint(kindColor.WithAlpha(0.14f), kindColor.WithAlpha(0.35f));
        kindTag.color = kindColor;

        Color hair = VanillaMfdRebuild.GlassKit.Hairline();
        actionRule.color = hair.WithAlpha(0.55f);
        rule.color = hair;
        disclosure.color = Expanded ? VanillaMfdRebuild.GlassKit.Select() : AvInk.Dim;
        title.color = AvInk.Ink;
        money.color = row.Pay > 0 ? AvInk.State(AvState.Ready) : AvInk.Dim;
        line.color = AvInk.Dim;
        actionStatus.color = row.Mine ? picked : AvInk.Dim;
        actionStatusIcon.color = actionStatus.color;

        for (int i = 0; i < inlineStepCount; i++)
        {
            AvState st = stepStates[i];
            stepTags[i].color = st == AvState.Inert ? AvInk.Muted : AvInk.State(st);
            stepBodies[i].color = st == AvState.Caution ? AvInk.Ink : AvInk.Dim;
        }

        next.color = AvInk.Ink;
        detail.color = AvInk.Dim;
        locate.Restyle(); act.Restyle(); release.Restyle();
        plot?.Restyle();
    }

    private static string FormatPay(in JobRow job)
    {
        if (job.Pay == 0) return job.Kind == JobKind.StrikePackage ? "Free" : "—";
        string sign = job.Pay > 0 ? "+" : "-";
        int abs = Mathf.Abs(job.Pay);
        string num = abs >= 100000 ? AvNum.Fixed(abs / 1000000f, 1) + " M" : AvNum.Thousands(abs);
        bool omitCurrency = string.IsNullOrEmpty(job.Currency) ||
            string.Equals(job.Currency, "ALLOCATION", StringComparison.OrdinalIgnoreCase);
        return omitCurrency ? sign + num : sign + num + " " + job.Currency;
    }

    private static string BuildMeta(in JobRow job, string km, string where, SecondaryObjectiveView contract)
    {
        var sb = new System.Text.StringBuilder(96);
        if (!string.IsNullOrEmpty(where)) sb.Append(where);
        if (!string.IsNullOrEmpty(km))
        {
            if (sb.Length > 0) sb.Append(" · ");
            sb.Append(km);
        }
        if (contract != null && !string.IsNullOrWhiteSpace(contract.AcceptedBy))
        {
            if (sb.Length > 0) sb.Append(" · ");
            sb.Append(Clean(contract.AcceptedBy));
        }
        else if (!string.IsNullOrWhiteSpace(job.State) && !job.Mine &&
            job.State.IndexOf("OFFER", StringComparison.OrdinalIgnoreCase) < 0)
        {
            if (sb.Length > 0) sb.Append(" · ");
            sb.Append(Clean(job.State));
        }
        return sb.ToString();
    }

    private static string PrettyButton(string label)
    {
        if (string.IsNullOrWhiteSpace(label)) return "Accept";
        string trimmed = label.Trim();
        if (trimmed.Equals("ACCEPT", StringComparison.OrdinalIgnoreCase)) return "Accept";
        if (trimmed.Equals("ARM", StringComparison.OrdinalIgnoreCase)) return "Arm";
        return char.ToUpperInvariant(trimmed[0]) + (trimmed.Length > 1 ? trimmed.Substring(1).ToLowerInvariant() : "");
    }

    private string Detail(ObjectiveTasking task)
    {
        var sb = new System.Text.StringBuilder(256);
        int current = task?.CurrentPhase ?? -1;
        string condition = current >= 0 ? Clean(task.Phases[current].Condition) : Clean(entry.Description);
        if (!string.IsNullOrWhiteSpace(condition)) sb.Append(condition);
        if (fresh && !string.IsNullOrWhiteSpace(task?.Blocker)) sb.Append("\nHOLD · ").Append(Clean(task.Blocker));
        if (task != null && task.Phases.Length > 1)
            for (int i = 0; i < task.Phases.Length; i++)
            {
                ObjectivePhase p = task.Phases[i];
                string mark = p.Status == ObjectivePhaseStatus.Done ? "DONE" : p.Status == ObjectivePhaseStatus.Current ? "NOW" : "NEXT";
                sb.Append(i == 0 ? "\n\n" : "\n").Append(i + 1).Append("  ").Append(Clean(p.Title)).Append("  ·  ").Append(mark);
            }
        if (!string.IsNullOrWhiteSpace(task?.Effect)) sb.Append("\n\nPAYS OFF · ").Append(Clean(task.Effect));
        sb.Append("\nLEAD · ").Append(string.IsNullOrWhiteSpace(entry.AcceptedBy) ? entry.IsOffered ? "UNASSIGNED" : "NOT REPORTED" : Clean(entry.AcceptedBy));
        return sb.ToString();
    }

    private static TMP_Text Label(RectTransform parent, string name, AvTextRole role,
        TextAlignmentOptions align = TextAlignmentOptions.TopLeft) => AvText.Make(parent, name, role, "", align, true);

    internal static string Clean(string value) => MfdSecondaryObjectives.Humanize(MfdSecondaryObjectives.PlainObjective(value ?? ""));

    private static string BuildActionSummary(in JobRow job, SecondaryObjectiveView contract)
    {
        if (job.Mine) return "Active · on your HUD";
        if (contract != null && !string.IsNullOrWhiteSpace(contract.Status) && !contract.IsOffered)
            return Clean(contract.Status);
        if (!string.IsNullOrWhiteSpace(job.State)) return Clean(job.State);
        return contract != null ? "Offered · tap card to brief" : job.HasSite ? "Ready · locate or accept" : "Available";
    }

    private static Color KindColor(string kind)
    {
        if (string.Equals(kind, "ESCORT", StringComparison.Ordinal) || string.Equals(kind, "CAP", StringComparison.Ordinal))
            return AvInk.State(AvState.Info);
        if (string.Equals(kind, "RECON", StringComparison.Ordinal) || string.Equals(kind, "SUPPLY", StringComparison.Ordinal))
            return AvInk.State(AvState.Ready);
        if (string.Equals(kind, "SEAD", StringComparison.Ordinal) || string.Equals(kind, "STRIKE", StringComparison.Ordinal) ||
            string.Equals(kind, "INTERDICT", StringComparison.Ordinal) || string.Equals(kind, "CAS", StringComparison.Ordinal))
            return AvInk.State(AvState.Caution);
        return AvInk.Dim;
    }

    private static string ExtractMissionKind(in JobRow job, SecondaryObjectiveView contract)
    {
        string a = job.Title;
        string b = job.Detail;
        string c = contract != null ? contract.Title : null;
        string d = contract != null ? contract.Description : null;
        string e = contract != null ? contract.Target : null;

        // Match title keywords first so e.g. "Interdict Convoy" is never hijacked by "SAM" or "radar" in body text.
        string titleKind = MatchKindText(a, null, c, null, null);
        if (titleKind != null) return titleKind;

        string fullKind = MatchKindText(a, b, c, d, e);
        if (fullKind != null) return fullKind;

        if (job.Kind == JobKind.StrikePackage) return "STRIKE";
        return job.Kind == JobKind.Sortie ? "SORTIE" : "CONTRACT";
    }

    private static string MatchKindText(string a, string b, string c, string d, string e)
    {
        if (AnyContains(a, b, c, d, e, "interdict")) return "INTERDICT";
        if (AnyContains(a, b, c, d, e, "escort")) return "ESCORT";
        if (AnyContains(a, b, c, d, e, "sead")) return "SEAD";
        if (AnyContains(a, b, c, d, e, "convoy") || AnyContains(a, b, c, d, e, "supply line")) return "INTERDICT";
        if (AnyContains(a, b, c, d, e, "radar") ||
            AnyContains(a, b, c, d, e, "air defence") || AnyContains(a, b, c, d, e, "air defense") ||
            AnyWord(a, b, c, d, e, "SAM")) return "SEAD";
        if (AnyContains(a, b, c, d, e, "recon") || AnyContains(a, b, c, d, e, "scout") ||
            AnyContains(a, b, c, d, e, "surveillance") || AnyContains(a, b, c, d, e, "spot")) return "RECON";
        if (AnyWord(a, b, c, d, e, "CAP") || AnyContains(a, b, c, d, e, "combat air") ||
            AnyContains(a, b, c, d, e, "patrol") || AnyContains(a, b, c, d, e, "sweep") ||
            AnyContains(a, b, c, d, e, "intercept")) return "CAP";
        if (AnyContains(a, b, c, d, e, "supply") || AnyContains(a, b, c, d, e, "cargo") ||
            AnyContains(a, b, c, d, e, "resupply") || AnyContains(a, b, c, d, e, "transport") ||
            AnyContains(a, b, c, d, e, "airlift")) return "SUPPLY";
        if (AnyWord(a, b, c, d, e, "CAS") || AnyContains(a, b, c, d, e, "close air") ||
            AnyContains(a, b, c, d, e, "frontline") || AnyContains(a, b, c, d, e, "armor") ||
            AnyContains(a, b, c, d, e, "armour")) return "CAS";
        if (AnyContains(a, b, c, d, e, "strike") || AnyContains(a, b, c, d, e, "destroy") ||
            AnyContains(a, b, c, d, e, "factory") || AnyContains(a, b, c, d, e, "depot") ||
            AnyContains(a, b, c, d, e, "facility")) return "STRIKE";
        return null;
    }

    private static bool AnyContains(string a, string b, string c, string d, string e, string needle) =>
        ContainsText(a, needle) || ContainsText(b, needle) || ContainsText(c, needle) || ContainsText(d, needle) || ContainsText(e, needle);

    private static bool AnyWord(string a, string b, string c, string d, string e, string word) =>
        ContainsWord(a, word) || ContainsWord(b, word) || ContainsWord(c, word) || ContainsWord(d, word) || ContainsWord(e, word);

    private static bool ContainsText(string hay, string needle) =>
        !string.IsNullOrEmpty(hay) && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool ContainsWord(string hay, string word)
    {
        if (string.IsNullOrEmpty(hay)) return false;
        int idx = 0;
        while (idx <= hay.Length - word.Length)
        {
            int found = hay.IndexOf(word, idx, StringComparison.OrdinalIgnoreCase);
            if (found < 0) return false;
            bool leftOk = found == 0 || !char.IsLetterOrDigit(hay[found - 1]);
            int after = found + word.Length;
            bool rightOk = after >= hay.Length || !char.IsLetterOrDigit(hay[after]);
            if (leftOk && rightOk) return true;
            idx = found + 1;
        }
        return false;
    }

    private static AvIcon KindIcon(string kind, JobKind jobKind) => kind switch
    {
        "ESCORT" => AvIcon.Shield,
        "SEAD" => AvIcon.Sam,
        "STRIKE" => AvIcon.Crosshair,
        "INTERDICT" => AvIcon.Swords,
        "CAP" => AvIcon.Plane,
        "RECON" => AvIcon.Eye,
        "SUPPLY" => AvIcon.Truck,
        "CAS" => AvIcon.Bomb,
        _ => jobKind == JobKind.Sortie ? AvIcon.Plane : AvIcon.Crosshair,
    };

    private static string[] BuildSerialCache()
    {
        var arr = new string[64];
        for (int i = 0; i < arr.Length; i++)
            arr[i] = "TSK·" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        return arr;
    }

    private static string FormatSerial(int serial)
    {
        int n = serial > 0 ? serial : 1;
        return n < SerialCache.Length ? SerialCache[n] : "TSK·" + n.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static string Kind(JobKind kind) =>
        kind == JobKind.Sortie ? "SORTIE" : kind == JobKind.StrikePackage ? "STRIKE PACKAGE" : "CONTRACT";
}
