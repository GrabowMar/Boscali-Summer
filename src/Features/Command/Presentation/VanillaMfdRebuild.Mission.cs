using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

using Mission = NuclearOption.SavedMission.Mission;

/// <summary>
/// The part of the stock page rebuild that holds the Missions page: its Jobs, Brief, Gamemode and Tasks tabs, and how jobs
/// and mission objectives are gathered and sorted for them.
/// </summary>
internal static partial class VanillaMfdRebuild
{
    private sealed class MissionPresenter : Presenter
    {
        private const int ObjectivePageSize = 6;
        private const int PageJobs = 0, PageBrief = 1, PageMode = 2, PageTasks = 3;
        private const int HudPageSize = 2, OpenPageSize = 4;

        private struct ObjectiveLine
        {
            public string Title, Kind, Source;
            public AvIcon Icon;
            public MfdPlate Plate;
            public float Fraction;

            public float DistanceM;
            public MissionPhase Phase;
        }

        private sealed class BoardModel
        {
            public string MissionName = MfdStrings.Mission.NoMissionLoaded, Brief = MfdStrings.Mission.ControllerStandby, Mode = "", Clock = "—";
            public bool HasBrief, HasHq;
            public float Score;
            public bool HasEscalation;
            public float Current, Tactical, Strategic;
            public readonly List<ObjectiveLine> Objectives = new List<ObjectiveLine>(24);
            public int ObjectivesDone, ObjectivesActive;
            public string ObjectiveSummary = "";

            public readonly List<SecondaryObjectiveView> Contracts = new List<SecondaryObjectiveView>(8);
            public readonly List<JobRow> Jobs = new List<JobRow>(16);
            public bool Installed, Sources;
            public bool HasModeReport;
            public MissionDashboardStatus ModeReport;
        }

        private readonly BoardModel model = new BoardModel();
        private readonly List<string> objectiveTypes = new List<string>(24);
        private readonly HashSet<Objective> activeObjectives = new HashSet<Objective>();
        private readonly List<Objective> completed = new List<Objective>();
        private int objectiveSummarySignature;
        private bool hasObjectiveSummary;

        private int selectedPage;

        private AvSection hudSection, openSection;
        private AvPagedStack<JobCard> hudJobs, openJobs;
        private AvRow openEmpty;
        private MfdPlateArt openEmptyArt;
        private MissionTaskPlot taskPlot;
        private MissionTaskActions taskActions;
        private int openSlipId = -2;
        private int hudShown, openShown;
        private bool secondaryFresh, actionPending;
        private string actionResult = "";
        private float selfX, selfZ;
        private bool hasSelf;
        private Comparison<JobRow> jobOrder;

        private BriefHeading briefHeading;
        private AvNote briefText;
        private AvCard leadCard, briefCard;
        private AvRow leadObjective;
        private AvMetric scoreTile, taskTile;
        private AvSection ladderSection;
        private EscalationLadderPart ladder;
        private AvSection checklistSection;
        private AvPagedStack<ChecklistRow> checklist;
        private AvRow objectivesEmpty;

        private AvSection modeObjectiveSection, modeRouteSection, modeDetailSection;
        private AvCard modeStatusCard, modeObjectiveCard, modeRouteCard, modeDetailCard;
        private AvRow modePhase, modeScore, modeTimer;
        private AvNote modeObjective, modeRoute, modeDetail, modeEmpty;

        public MissionPresenter(MFDScreen screen) : base(screen, VanillaMfdPanelId.Mis) { }

        protected override (AvIcon Icon, string Label)[] TabItems { get; } = new[]
        {
            (AvIcon.Star, MfdStrings.Chrome.MisTabJobs),
            (AvIcon.Flag, MfdStrings.Chrome.MisTabBrief),
            (AvIcon.Target, MfdStrings.Chrome.MisTabGamemode),
            (AvIcon.ListDetails, MfdStrings.Chrome.MisTabTasks),
        };

        protected override void BuildContent()
        {
            Console.SetTabTip(0, MfdStrings.Chrome.MisTipJobs);
            Console.SetTabTip(1, MfdStrings.Chrome.MisTipBrief);
            Console.SetTabTip(2, MfdStrings.Chrome.MisTipGamemode);
            Console.SetTabTip(3, MfdStrings.Chrome.MisTipTasks);
            BuildJobsPage(CreatePage());
            BuildBriefPage(CreatePage());
            BuildModePage(CreatePage());
            BuildTasksPage(CreatePage());
        }

        protected override void RefreshContent()
        {
            Gather();
            Render();
        }

        protected override string AmbientStatus() => "";

        public override void OnParked() => taskActions?.CancelConfirmation();

        protected override void OnPageChanged(int index)
        {
            selectedPage = index;
            taskActions?.CancelConfirmation();
            RequestRefresh();
        }

        private void BuildJobsPage(AvFlow page)
        {
            hudSection = page.Section(AvIcon.Bookmark, MfdStrings.Mission.YourJobs, MfdStrings.Mission.Value0Active);
            hudJobs = page.Add(new AvPagedStack<JobCard>(page.Content, page.Ticker, HudPageSize, 8f,
                (parent, slot) => BuildJob(parent), BindJob));
            openSection = page.Section(AvIcon.ListDetails, MfdStrings.Mission.AvailableJobs, MfdStrings.Mission.Value0Open);
            openJobs = page.Add(new AvPagedStack<JobCard>(page.Content, page.Ticker, OpenPageSize, 8f,
                (parent, slot) => BuildJob(parent), (index, card) => BindJob(hudShown + index, card)));
            openEmpty = page.Add(new AvRow(page.Content));
            openEmptyArt = AvLay.Child(openEmpty.Rect, "ContoursArt").gameObject.AddComponent<MfdPlateArt>();
            if (MfdPlates.Apply(openEmptyArt, MfdPlate.Contours))
            {
                openEmptyArt.color = MfdPlates.Tint(background: true).WithAlpha(0.32f);
                openEmptyArt.rectTransform.anchorMin = new Vector2(1f, 0f);
                openEmptyArt.rectTransform.anchorMax = new Vector2(1f, 1f);
                openEmptyArt.rectTransform.pivot = new Vector2(1f, 0.5f);
                openEmptyArt.rectTransform.sizeDelta = new Vector2(96f, 0f);
                openEmptyArt.rectTransform.anchoredPosition = new Vector2(-2f, 0f);
            }

            taskPlot = new MissionTaskPlot(page.Content); AvLay.Show(taskPlot.Rect, false);
            taskActions = new MissionTaskActions(page.Content, RequestRefresh); Console.Ticker.Register(taskActions);
            AvLay.Show(taskActions.Rect, false);
        }

        private JobCard BuildJob(RectTransform parent)
        {
            var card = new JobCard(parent, Pick, Locate, Act, Release);
            return card;
        }

        private void BindJob(int index, JobCard card)
        {
            JobRow job = model.Jobs[index];
            SecondaryObjectiveView entry = null;
            if (job.Kind != JobKind.StrikePackage)
            {
                for (int i = 0; i < model.Contracts.Count; i++)
                    if (model.Contracts[i].Id == job.Id) { entry = model.Contracts[i]; break; }
            }
            bool expanded = entry != null && entry.Id == openSlipId;
            card.Set(job, Range(job), entry, secondaryFresh, expanded);
            if (expanded)
            {
                card.Attach(taskPlot, taskActions);
                taskActions.Set(entry, secondaryFresh, actionPending, actionResult);
            }
        }

        private void Pick(JobCard card)
        {
            if (!card.Expandable) return;
            openSlipId = card.Expanded ? -1 : card.Row.Id;
            taskActions.CancelConfirmation();
            RequestRefresh();
        }

        private static void Locate(JobCard card)
        {
            JobRow job = card.Row;
            if (!job.HasSite) return;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null && !DynamicMap.mapMaximized) map.Maximize();
            MapFocus.To(job.X, job.Z, true);
        }

        private void Act(JobCard card) { SourceOf(card.Row.Kind)?.Act(card.Row.Id); RequestRefresh(); }

        private void Release(JobCard card) { SourceOf(card.Row.Kind)?.Release(card.Row.Id); RequestRefresh(); }

        private static JobBoardState.Source SourceOf(JobKind kind) =>
            JobBoardState.FindSource(kind == JobKind.StrikePackage ? "support" : "operations");

        private void RenderJobs()
        {
            List<JobRow> jobs = model.Jobs;

            if (openSlipId >= 0)
            {
                bool foundOpen = false;
                for (int i = 0; i < jobs.Count; i++)
                    if (jobs[i].Kind != JobKind.StrikePackage && jobs[i].Id == openSlipId) { foundOpen = true; break; }
                if (!foundOpen) openSlipId = -2;
            }
            if (openSlipId == -2)
            {
                openSlipId = -1;
                for (int i = 0; i < jobs.Count; i++)
                    if (jobs[i].Mine && jobs[i].Kind != JobKind.StrikePackage) { openSlipId = jobs[i].Id; break; }
            }

            hudShown = 0;
            while (hudShown < jobs.Count && jobs[hudShown].Mine) hudShown++;
            openShown = jobs.Count - hudShown;
            hudSection.SetShown(hudShown > 0);
            hudJobs.SetShown(hudShown > 0);
            if (hudShown > 0) hudSection.SetCaption(MfdStrings.Mission.Active(hudShown));
            openJobs.SetShown(openShown > 0);
            hudJobs.SetCount(hudShown);
            openJobs.SetCount(openShown);

            openEmpty.SetShown(openShown == 0);
            if (openShown == 0)
            {
                string message = !model.Sources ? MfdStrings.Mission.JobSourcesOffline :
                    hudShown > 0 ? MfdStrings.Mission.NoOtherJobs :
                    MfdSecondaryObjectives.EmptyMessage(!model.Installed ? BoardEmptyReason.Unavailable : !secondaryFresh ? BoardEmptyReason.LinkLost : BoardEmptyReason.Ready);
                int split = message.IndexOf('\n');
                string head = split < 0 ? message : message.Substring(0, split);
                string sub = split < 0 ? MfdStrings.Chrome.MisEmptyHint : message.Substring(split + 1);
                openEmpty.Set(head, sub, "",
                    model.Installed && !secondaryFresh ? AvState.Caution : AvState.Inert);
            }
            openSection.SetCaption(openShown > 0 ? MfdStrings.Mission.Open(openShown) : MfdStrings.Mission.Value0Open);
        }

        private string Range(in JobRow job) =>
            hasSelf && job.HasSite ? MfdSecondaryObjectives.RangeBearing(selfX, selfZ, job.X, job.Z) : "";

        private int CompareJobs(JobRow a, JobRow b)
        {
            if (a.Mine != b.Mine) return a.Mine ? -1 : 1;
            int byDistance = Metres(a).CompareTo(Metres(b));
            if (byDistance != 0) return byDistance;
            return a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Id.CompareTo(b.Id);
        }

        private float Metres(in JobRow job)
        {
            if (!hasSelf || !job.HasSite) return float.MaxValue;
            float dx = job.X - selfX, dz = job.Z - selfZ, d = dx * dx + dz * dz;
            return float.IsFinite(d) ? d : float.MaxValue;
        }

        private void RenderObjectives()
        {
            bool any = model.Objectives.Count > 0;
            checklist.SetShown(any);
            objectivesEmpty.SetShown(!any);
            if (!any)
            {
                checklistSection.SetCaption("");
                objectivesEmpty.Set(model.HasHq ? MfdStrings.Mission.NoTasksIssued : MfdStrings.Mission.TaskFeedOffline,
                    "", "", AvState.Inert);
                checklist.SetCount(0);
                return;
            }
            checklistSection.SetCaption(model.ObjectiveSummary);
            checklist.SetCount(model.Objectives.Count);
        }

        private void BindObjectiveRow(int index, ChecklistRow row)
        {
            if (index < 0 || index >= model.Objectives.Count)
            {
                row.Set(MfdStrings.Mission.ObjectiveLinkLost, "", "—", 0f, false, AvIcon.X, AvState.Danger);
                return;
            }

            ObjectiveLine line = model.Objectives[index];
            bool done = line.Phase == MissionPhase.Done;
            string detail = line.Kind;
            if (!string.IsNullOrEmpty(line.Source) && line.Source != line.Title) detail += "  ·  " + line.Source;
            if (!done && line.DistanceM >= 0f) detail += "  ·  " + AvNum.Percent(line.Fraction);
            string value = done ? MfdStrings.Mission.ObjectiveComplete : line.DistanceM >= 0f ? MfdMissionBoard.Distance(line.DistanceM) : AvNum.Percent(line.Fraction);

            row.Set(line.Title, detail, value, line.Fraction, !done, done ? AvIcon.CircleCheck : line.Icon,
                done ? AvState.Ready : AvState.Info);
        }

        private void BuildBriefPage(AvFlow page)
        {
            var overviewCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, brackets: false));
            overviewCard.SetHighlight(GlassKit.Select().WithAlpha(0.28f), GlassKit.Select());
            briefHeading = overviewCard.Flow.Add(new BriefHeading(overviewCard.Flow.Content));
            scoreTile = new AvMetric(page.Content, MfdStrings.Mission.FactionScore);
            taskTile = new AvMetric(page.Content, MfdStrings.Mission.TasksComplete);
            page.Row(scoreTile, taskTile);
            page.Section(AvIcon.Flag, MfdStrings.Mission.LeadObjective);
            leadCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, brackets: false));
            leadObjective = leadCard.Flow.Add(new AvRow(leadCard.Flow.Content));
            page.Section(AvIcon.Clipboard, MfdStrings.Mission.Briefing);
            briefCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, brackets: false));
            briefCard.SetHighlight(GlassKit.Hairline().WithAlpha(0.4f), null);
            briefText = briefCard.Flow.Add(new AvNote(briefCard.Flow.Content, AvTextRole.Prose, emphasize: true));

            ladderSection = page.Section(AvIcon.ChartLine, MfdStrings.Mission.Escalation);
            ladder = page.Add(new EscalationLadderPart(page.Content));
            CountryStrip.Mount(page, PageBrief);
        }

        private void BuildTasksPage(AvFlow page)
        {
            checklistSection = page.Section(AvIcon.ListDetails, MfdStrings.Mission.MissionObjectives);
            checklist = page.Add(new AvPagedStack<ChecklistRow>(page.Content, page.Ticker, ObjectivePageSize, 4f,
                (parent, slot) => new ChecklistRow(parent), BindObjectiveRow));
            objectivesEmpty = page.Add(new AvRow(page.Content));
            objectivesEmpty.SetShown(false);
        }

        private void RenderBrief()
        {
            string clock = model.Clock == "—" ? "" : MfdStrings.Chrome.MissionTimePrefix(model.Clock);
            string meta = model.Mode.Length == 0 || clock.Length == 0 ? model.Mode + clock : model.Mode + "   /   " + clock;
            briefText.Set(model.Brief);

            int lead = LeadObjective();
            briefHeading.Set(model.MissionName, meta, lead >= 0 ? model.Objectives[lead].Plate : MfdPlate.Coast);
            if (lead >= 0)
            {
                ObjectiveLine line = model.Objectives[lead];
                leadCard.SetHighlight(GlassKit.Select().WithAlpha(0.28f), GlassKit.Select());
                leadObjective.Set(line.Title, line.Kind + "  ·  " + AvNum.Percent(line.Fraction),
                    line.DistanceM >= 0f ? MfdMissionBoard.Distance(line.DistanceM) : "", AvState.Info);
            }
            else
            {
                leadCard.SetHighlight(GlassKit.Hairline().WithAlpha(0.35f), null);
                leadObjective.Set(MfdStrings.Mission.NoActiveObjective, "", "", AvState.Inert);
            }

            float progress = 0f;
            AvState holding = AvState.Ready;
            bool gated = model.HasEscalation && (model.Tactical > 0f || model.Strategic > 0f);
            if (gated)
            {
                int stage = MfdMissionOverview.Stage(model.Current, model.Tactical, model.Strategic);
                holding = stage == 2 ? AvState.Danger : stage == 1 ? AvState.Caution : AvState.Ready;
                progress = MfdMissionOverview.NextGateProgress(model.Current, model.Tactical, model.Strategic);
            }
            if (!model.HasHq) scoreTile.Set("—", "", 0f, AvState.Inert);
            else scoreTile.Set(AvNum.Fixed(model.Score, 1), "", progress, holding);
            int total = model.Objectives.Count;
            taskTile.Set(total > 0 ? model.ObjectivesDone + "/" + total : "—", "",
                total > 0 ? model.ObjectivesDone / (float)total : 0f,
                total == 0 ? AvState.Inert : model.ObjectivesActive > 0 ? AvState.Info : AvState.Ready);

            RenderLadder();
        }

        private int LeadObjective()
        {
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < model.Objectives.Count; i++)
            {
                ObjectiveLine line = model.Objectives[i];
                if (line.Phase != MissionPhase.Active) continue;
                if (best < 0) best = i;
                if (line.DistanceM >= 0f && line.DistanceM < bestDistance)
                {
                    bestDistance = line.DistanceM;
                    best = i;
                }
            }
            return best;
        }

        private void RenderLadder()
        {
            bool gated = model.Tactical > 0f || model.Strategic > 0f;
            ladderSection.SetShown(model.HasEscalation);
            ladder.SetShown(model.HasEscalation && gated);
            if (!model.HasEscalation) return;

            float current = Mathf.Max(0f, model.Current);
            float tactical = model.Tactical, strategic = model.Strategic;
            int stage = MfdMissionOverview.Stage(current, tactical, strategic);
            ladderSection.SetCaption(MfdMissionOverview.Caption(current, tactical, strategic));
            if (!gated) return;
            AvState holding = stage == 2 ? AvState.Danger : stage == 1 ? AvState.Caution : AvState.Ready;
            for (int i = 0; i < 3; i++)
            {
                bool set = i == 0 || (i == 1 ? tactical > 0f : strategic > 0f);
                AvState state = i == stage ? holding : i < stage ? AvState.Ready : AvState.Inert;
                ladder.SetRung(i, MfdMissionBoard.RungThreshold(i, tactical, strategic),
                    MfdMissionOverview.StageState(i, stage, set), state);
            }
            ladder.SetFill(MfdMissionBoard.LadderFill(stage, MfdMissionOverview.NextGateProgress(current, tactical, strategic)));
        }

        private void BuildModePage(AvFlow page)
        {
            page.Section(AvIcon.Target, MfdStrings.Mission.MatchStatus);
            modeStatusCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, brackets: false));
            modePhase = modeStatusCard.Flow.Add(new AvRow(modeStatusCard.Flow.Content));
            modeScore = modeStatusCard.Flow.Add(new AvRow(modeStatusCard.Flow.Content));
            modeTimer = modeStatusCard.Flow.Add(new AvRow(modeStatusCard.Flow.Content));
            modeEmpty = modeStatusCard.Flow.Add(new AvNote(modeStatusCard.Flow.Content, MfdStrings.Mission.ThisMissionUsesItsStandardBriefingAnd));
            modeObjectiveSection = page.Section(AvIcon.Flag, MfdStrings.Mission.MatchObjective);
            modeObjectiveCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, brackets: false));
            modeObjectiveCard.SetHighlight(GlassKit.Hairline().WithAlpha(0.35f), null);
            modeObjective = modeObjectiveCard.Flow.Add(new AvNote(modeObjectiveCard.Flow.Content, AvTextRole.Prose, emphasize: true));
            modeRouteSection = page.Section(AvIcon.MapPin, MfdStrings.Mission.Route);
            modeRouteCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, brackets: false));
            modeRouteCard.SetHighlight(GlassKit.Hairline().WithAlpha(0.35f), null);
            modeRoute = modeRouteCard.Flow.Add(new AvNote(modeRouteCard.Flow.Content) { CollapseEmpty = true });
            modeDetailSection = page.Section(AvIcon.Clipboard, MfdStrings.Mission.MatchRules);
            modeDetailCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, brackets: false));
            modeDetailCard.SetHighlight(GlassKit.Hairline().WithAlpha(0.35f), null);
            modeDetail = modeDetailCard.Flow.Add(new AvNote(modeDetailCard.Flow.Content) { CollapseEmpty = true });
        }

        private void RenderMode()
        {
            bool has = model.HasModeReport;
            modeStatusCard.SetHighlight(has ? GlassKit.Select().WithAlpha(0.28f) : GlassKit.Hairline().WithAlpha(0.35f),
                has ? GlassKit.Select() : null);
            modePhase.SetShown(has);
            modeEmpty.SetShown(!has);
            MissionDashboardStatus report = model.ModeReport;
            bool objective = has && !string.IsNullOrWhiteSpace(report.Objective);
            bool route = has && !string.IsNullOrWhiteSpace(report.Route);
            bool detail = has && !string.IsNullOrWhiteSpace(report.Detail);
            modeObjectiveSection.SetShown(objective); modeObjectiveCard.SetShown(objective); modeObjective.SetShown(objective);
            modeRouteSection.SetShown(route); modeRouteCard.SetShown(route); modeRoute.SetShown(route);
            modeDetailSection.SetShown(detail); modeDetailCard.SetShown(detail); modeDetail.SetShown(detail);
            modeScore.SetShown(has && report.Ready && report.HasScores);
            modeTimer.SetShown(has && report.Ready && report.HasTimer);
            if (!has) return;
            AvState state = report.Ready ? AvState.Info : AvState.Caution;
            modePhase.Set(report.Name, report.Ready ? report.Phase : MfdStrings.Mission.WaitingForHost, "", state);
            modeScore.Set(MfdStrings.Mission.BdfPala, MfdStrings.Mission.TeamScore, MfdStrings.Chrome.ScorePair(AvNum.Fixed(report.Score0, 0), AvNum.Fixed(report.Score1, 0)), AvState.Info);
            modeTimer.Set(MfdStrings.Mission.TimeRemaining, "", AvNum.Clock(report.RemainingSeconds), AvState.Info);
            modeObjective.Set(report.Objective);
            modeRoute.Set(report.Route);
            modeDetail.Set(report.Detail);
        }

        private void Render()
        {
            if (selectedPage == PageJobs) RenderJobs();
            else if (selectedPage == PageBrief) RenderBrief();
            else if (selectedPage == PageTasks) RenderObjectives();
            else RenderMode();
        }

        private void Gather()
        {
            Mission mission = MissionManager.CurrentMission;
            MissionManager manager = NetworkSceneSingleton<MissionManager>.i;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            FactionHQ hq = map != null ? map.HQ : null;

            model.Clock = MissionClock(manager);
            if (mission == null)
            {
                model.MissionName = MfdStrings.Mission.NoMissionLoaded;
                model.Brief = MfdStrings.Mission.ControllerStandby;
                model.HasBrief = false;
                model.Mode = "";
            }
            else
            {
                model.MissionName = string.IsNullOrEmpty(mission.Name) ? MfdStrings.Mission.UntitledMission : mission.Name;
                model.HasBrief = mission.missionSettings != null &&
                                 !string.IsNullOrWhiteSpace(mission.missionSettings.description);
                model.Brief = model.HasBrief ? mission.missionSettings.description : MfdStrings.Mission.BriefingMissing;
                model.Mode = ModeLabel(mission);
            }

            model.HasHq = hq != null;
            model.Score = hq != null ? hq.factionScore : 0f;
            model.HasEscalation = manager != null;
            if (manager != null)
            {
                model.Current = Mathf.Max(0f, manager.currentEscalation);
                model.Tactical = manager.tacticalThreshold;
                model.Strategic = manager.strategicThreshold;
            }

            if (selectedPage == PageBrief || selectedPage == PageTasks) GatherObjectives(mission, hq);
            if (selectedPage == PageMode)
            {
                model.ModeReport = default;
                model.HasModeReport = MissionState.TryReadDashboard(out model.ModeReport);
            }

            if (selectedPage == PageJobs) GatherJobs();
        }

        private void GatherObjectives(Mission mission, FactionHQ hq)
        {
            model.Objectives.Clear();
            objectiveTypes.Clear();
            activeObjectives.Clear();
            completed.Clear();
            model.ObjectivesDone = model.ObjectivesActive = 0;

            // No aircraft, no distance: the rows then show completion instead.
            GlobalPosition? from = null;
            if (GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled)
                from = aircraft.transform.position.ToGlobalPosition();
            if (GameAccess.TryGetActiveObjectives(hq, out List<Objective> active))
            {
                for (int i = 0; i < active.Count; i++)
                {
                    Objective objective = active[i];
                    if (objective == null || objective.SavedObjective == null) continue;
                    if (!activeObjectives.Add(objective)) continue;
                    bool complete = objective.Status == ObjectiveStatus.Complete || objective.CompletePercent >= 0.999f;
                    if (complete) completed.Add(objective);
                    else AddObjectiveLine(objective, false, from);
                }
            }
            foreach (Objective objective in completed) AddObjectiveLine(objective, true, from);

            MissionObjectives runtime = mission == null ? null : mission.RuntimeObjectives;
            if (runtime != null && runtime.AllObjectives != null)
            {
                List<Objective> all = runtime.AllObjectives;
                for (int i = 0; i < all.Count; i++)
                {
                    Objective objective = all[i];
                    if (objective == null || objective == runtime.StartObjective ||
                        objective.Status != ObjectiveStatus.Complete || objective.SavedObjective == null ||
                        objective.SavedObjective.Hidden || activeObjectives.Contains(objective) ||
                        (hq != null && objective.FactionHQ != hq)) continue;
                    AddObjectiveLine(objective, true, from);
                }
            }

            int signature = objectiveTypes.Count;
            unchecked
            {
                for (int i = 0; i < objectiveTypes.Count; i++)
                    signature = signature * 31 + (objectiveTypes[i] != null ? objectiveTypes[i].GetHashCode() : 0);
            }
            if (!hasObjectiveSummary || signature != objectiveSummarySignature)
            {
                hasObjectiveSummary = true;
                objectiveSummarySignature = signature;
                model.ObjectiveSummary = MfdMissionLabels.TypeSummary(objectiveTypes);
            }
        }

        private void AddObjectiveLine(Objective objective, bool complete, GlobalPosition? from)
        {
            SavedObjective saved = objective.SavedObjective;
            string type = saved.ObjectiveTypeEnum.ToString();
            var visual = ObjectiveVisual(type);
            string title = MfdSecondaryObjectives.Humanize(MfdSecondaryObjectives.PlainObjective(saved.DisplayName));
            string source = MfdSecondaryObjectives.Humanize(MfdSecondaryObjectives.PlainObjective(saved.UniqueName));
            float distance = -1f;
            if (!complete && !saved.Hidden && from.HasValue &&
                MissionPosition.DistanceTo(objective, from.Value, out MissionPosition.PositionResult result))
                distance = result.Distance;
            model.Objectives.Add(new ObjectiveLine
            {
                Title = string.IsNullOrWhiteSpace(title) ? source : title, Source = source,
                Kind = MfdMissionLabels.ObjectiveTypeLabel(type), Icon = visual.Icon, Plate = visual.Plate,
                Fraction = complete ? 1f : MfdChartScale.Fraction(objective.CompletePercent, 1f),
                DistanceM = distance, Phase = complete ? MissionPhase.Done : MissionPhase.Active,
            });
            objectiveTypes.Add(type);
            if (complete) model.ObjectivesDone++;
            else model.ObjectivesActive++;
        }

        private void GatherJobs()
        {
            model.Contracts.Clear();
            secondaryFresh = actionPending = false;
            actionResult = "";
            model.Installed = SecondaryObjectivesState.Available;
            if (model.Installed)
            {
                SecondaryObjectivesState.Refresh();
                secondaryFresh = SecondaryObjectivesState.IsFresh;
                actionPending = SecondaryObjectivesState.IsActionPending;
                actionResult = SecondaryObjectivesState.ActionResult;
                if (SecondaryObjectivesState.Objectives != null)
                    foreach (SecondaryObjectiveView e in SecondaryObjectivesState.Objectives)
                        if (e != null) model.Contracts.Add(e);
            }

            model.Jobs.Clear();
            model.Sources = JobBoardState.HasSources;
            JobBoardState.CopyAllJobs(model.Jobs);

            hasSelf = GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled && !aircraft.HasEjected();
            if (hasSelf)
            {
                GlobalPosition self = aircraft.transform.position.ToGlobalPosition();
                selfX = self.x; selfZ = self.z;
            }
            model.Jobs.Sort(jobOrder ??= CompareJobs);
        }

        private static string ModeLabel(Mission mission)
        {
            if (mission == null || mission.missionSettings == null) return "";
            switch (mission.missionSettings.playerMode)
            {
                case PlayerMode.Singleplayer: return MfdStrings.Mission.SinglePlayerMode;
                case PlayerMode.Multiplayer: return MfdStrings.Mission.MultiplayerMode;
                default: return MfdStrings.Mission.BothGameModes;
            }
        }

        private static string MissionClock(MissionManager manager) =>
            manager == null || !MissionTimeSource.TryNow(out float time) ? "—" : AvNum.Clock(Mathf.Max(0, Mathf.FloorToInt(time)));

        private static (AvIcon Icon, MfdPlate Plate) ObjectiveVisual(string typeName) => typeName switch
        {
            "DestroyUnits" => (AvIcon.Target, MfdPlate.Convoy),
            "CrashAircraft" or "SuccessfulSortie" => (AvIcon.Plane, MfdPlate.Flight),
            "CaptureAirbase" => (AvIcon.Flag, MfdPlate.Airfield),
            "ReachUnits" or "ReachWaypoints" => (AvIcon.MapPin, MfdPlate.Contours),
            "WaitSeconds" => (AvIcon.Clock, MfdPlate.Cloud),
            "CompleteOtherObjective" => (AvIcon.Link, MfdPlate.Signals),
            "SpotUnit" => (AvIcon.Eye, MfdPlate.Ridge),
            _ => (AvIcon.Flag, MfdPlate.Coast),
        };
    }
}
