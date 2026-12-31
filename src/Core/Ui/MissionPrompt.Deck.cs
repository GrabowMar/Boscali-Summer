using System;
using System.Collections.Generic;
using System.Text;
using NuclearOption.SceneLoading;
using NuclearOption.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui
{
    /// <summary>
    /// The Deploy page of the mission start screen: mission brief, weather and wind report, and a poster card per side with
    /// strength, objective and the DEPLOY button.
    /// </summary>
    internal sealed partial class MissionPrompt
    {
        // The deploy page, laid out like the game's own join screen under it: the mission and its SITREP on top, one card per side
        // (its living propaganda poster over a plate with its strength, objective and DEPLOY), and the game's actions beneath.
        private sealed class DashboardDeck
        {
            internal const float Top = 30f, H = Height - Top - AvGridTokens.Footer;   // the window between its title bar and footer
            private const float W = Width, Margin = 26f, Gutter = 20f, CardW = (W - 2f * Margin - Gutter) * .5f, SitrepX = 760f;
            private const float CardY = 204f, ArtH = 286f, PlateH = 112f, ActionsY = CardY + ArtH + PlateH + 14f;
            private static readonly Color Mint = new Color(.29f, .8f, .67f), Amber = new Color(.95f, .53f, .3f);
            private static readonly Color Ink = new Color(.95f, .93f, .88f), Label = new Color(.66f, .64f, .59f), Muted = new Color(.66f, .76f, .83f);
            private static readonly Color Plate = new Color(.03f, .045f, .06f, .94f);
            private const string LabelTag = "<color=#A9A396>";
            private readonly MissionPrompt owner;
            private readonly RectTransform stage;
            private readonly TMP_Text title, objective, phase;
            private readonly TMP_Text[] labels = new TMP_Text[5], values = new TMP_Text[5];
            private readonly Image sitrepRule;
            private readonly FactionCard[] factions = new FactionCard[2];
            private readonly AvControl moreFactions;
            private readonly string theater;
            private LeaderboardFactionItem[] factionItems = Array.Empty<LeaderboardFactionItem>();
            private int factionOffset;

            public bool Shown { set => stage.gameObject.SetActive(value); }

            public DashboardDeck(MissionPrompt owner, RectTransform stage)
            {
                this.owner = owner;
                this.stage = stage;
                theater = TheaterName();
                // The posters move every frame: their own canvas keeps the rest of the window from re-batching.
                RectTransform show = AvLay.Child(stage, "Posters");
                AvLay.Place(show, 0f, 0f, W, H);
                AvLay.Nest(show, false);

                title = Text(owner.mission.ToUpperInvariant(), 30, Ink, Margin, 62f, SitrepX - Margin - 30f, 42f, role: AvTextRole.Headline);
                title.characterSpacing = 4f;
                // Long briefs shrink to fit rather than lose their end.
                objective = Text("", 15, Ink.WithAlpha(.78f), Margin + 2f, 108f, SitrepX - Margin - 34f, 80f, TextAlignmentOptions.TopLeft);
                objective.fontSizeMin = 12;
                sitrepRule = AvLay.Solid(stage, "SitrepRule", Ink.WithAlpha(.18f));
                AvLay.Place(sitrepRule.rectTransform, SitrepX, 70f, 1f, 0f);
                for (int i = 0; i < labels.Length; i++)
                {
                    labels[i] = Text("", 11, Label, SitrepX + 18f, 66f + i * 23f, 120f, 22f, role: AvTextRole.DataSmall);
                    labels[i].characterSpacing = 6f;
                    values[i] = Text("", 14, Ink, SitrepX + 140f, 66f + i * 23f, W - Margin - SitrepX - 140f, 22f, role: AvTextRole.Data);
                }
                // A scored match's phase and clock, at the far end of the tab row.
                phase = Text("", 14, Ink.WithAlpha(.85f), W - Margin - 360f, 14f, 360f, 44f, TextAlignmentOptions.MidlineRight, AvTextRole.DataSmall);
                phase.characterSpacing = 4f;

                factions[0] = new FactionCard(this, show, Margin, false, Mint);
                factions[1] = new FactionCard(this, show, Margin + CardW + Gutter, true, Amber);

                // The game's own actions in its order, centred under the cards as on its join screen.
                float x = (W - 654f) * .5f;
                Button(owner.nativeMenu == null ? MfdStrings.Mission.ReturnToMission : MfdStrings.Mission.Spectate, owner.Spectate,
                    x, ActionsY, 200f, 40f, AvIcon.Eye, Muted, AvButtonStyle.Quiet);
                AvControl settings = Button(MfdStrings.Mission.FlightSettings, owner.OpenSettings, x + 212f, ActionsY, 230f, 40f, AvIcon.Gauge, Muted, AvButtonStyle.Quiet);
                settings.Interactable = owner.nativeMenu != null;
                AvControl quit = Button(MfdStrings.Mission.QuitMission, owner.QuitMission, x + 454f, ActionsY, 200f, 40f, AvIcon.X, Muted, AvButtonStyle.Danger);
                quit.Interactable = owner.nativeMenu != null;
                moreFactions = Button(MfdStrings.Mission.NextFactions, () => { factionOffset += 2; BindFactions(); Refresh(); },
                    Margin, ActionsY, 190f, 40f, AvIcon.ArrowRight, Muted, AvButtonStyle.Quiet);

                PosterDirector director = show.gameObject.AddComponent<PosterDirector>();
                director.Left = factions[0].Poster; director.Right = factions[1].Poster;
                director.LeftJoin = factions[0].JoinRect; director.RightJoin = factions[1].JoinRect;
                director.LeftCard = new Rect(Margin, CardY, CardW, ArtH + PlateH);
                director.RightCard = new Rect(Margin + CardW + Gutter, CardY, CardW, ArtH + PlateH);
                director.Width = W; director.Height = H;
                show.gameObject.AddComponent<PosterSound>().Director = director;
                BindFactions();
                Refresh();
            }

            private void BindFactions()
            {
                var items = new List<LeaderboardFactionItem>();
                if (owner.nativeMenu != null)
                    foreach (var item in owner.nativeMenu.GetComponentsInChildren<LeaderboardFactionItem>(true))
                        if (item.HQ != null) items.Add(item);
                factionItems = items.ToArray();
                if (factionOffset >= factionItems.Length) factionOffset = 0;
                for (int i = 0; i < 2; i++) factions[i].Bind(factionOffset + i < factionItems.Length ? factionItems[factionOffset + i] : null);
                moreFactions.Rect.gameObject.SetActive(factionItems.Length > 2);
            }

            public void Refresh()
            {
                if (owner.nativeMenu != null && factionItems.Length == 0) BindFactions();
                bool live = MissionState.TryReadDashboard(out var state);
                if (live) AvText.Set(title, state.Name.ToUpperInvariant());
                AvText.Set(objective, Flow(live ? state.Objective : MissionManager.CurrentMission?.missionSettings?.description));
                // Gamemode team 0 is the BDF; the cards follow the native menu's order.
                bool flip = factions[0].FactionName == "Primeva", scored = live && state.HasScores;
                factions[0].Refresh(scored ? (flip ? state.Score1 : state.Score0).ToString("00") : "");
                factions[1].Refresh(scored ? (flip ? state.Score0 : state.Score1).ToString("00") : "");
                string clock = !live ? "" : state.HasTimer
                    ? state.Phase + "  ·  " + TimeSpan.FromSeconds(Mathf.Max(0f, state.RemainingSeconds)).ToString(@"mm\:ss") : state.Phase;
                AvText.Set(phase, clock ?? "");

                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                Row(0, MfdStrings.Mission.SitrepTheater, theater);
                Row(1, MfdStrings.Mission.SitrepConditions, level != null ? Sky(level) : "");
                Row(2, MfdStrings.Mission.SitrepWind, level != null ? Wind(level) : "");
                Row(3, MfdStrings.Mission.SitrepRules, live ? state.Detail : "");
                Row(4, MfdStrings.Mission.SitrepRoute, live ? state.Route : "");
                int rows = 0;
                for (int i = 0; i < values.Length; i++) if (values[i].text.Length > 0) rows = i + 1;
                float ruleH = Mathf.Max(0f, rows * 23f - 6f);
                if (!Mathf.Approximately(sitrepRule.rectTransform.sizeDelta.y, ruleH))
                    sitrepRule.rectTransform.sizeDelta = new Vector2(1f, ruleH);
            }

            private void Row(int i, string label, string value)
            {
                AvText.Set(labels[i], string.IsNullOrEmpty(value) ? "" : label);
                AvText.Set(values[i], value ?? "");
            }

            // The side's first open, visible mission objective, with its progress and how many more are open.
            private static string ObjectiveLine(FactionHQ hq)
            {
                if (!GameAccess.TryGetActiveObjectives(hq, out List<NuclearOption.SavedMission.Objective> active)) return "";
                string first = null;
                float done = 0f;
                int more = 0;
                foreach (var objective in active)
                {
                    if (objective?.SavedObjective == null || objective.SavedObjective.Hidden ||
                        objective.Status == NuclearOption.SavedMission.ObjectiveStatus.Complete || objective.CompletePercent >= .999f) continue;
                    string name = objective.SavedObjective.DisplayName;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (first == null) { first = name; done = objective.CompletePercent; }
                    else more++;
                }
                if (first == null) return "";
                return LabelTag + MfdStrings.Mission.ObjectiveLabel + "</color>  " + first.Trim().ToUpperInvariant() +
                    (done > .005f ? "  " + Mathf.RoundToInt(done * 100f) + "%" : "") + (more > 0 ? "  " + LabelTag + "+" + more + "</color>" : "");
            }

            // Mission descriptions carry paragraph breaks in several forms (newlines, Unicode separators, literal \n that TMP
            // also breaks on); the brief is one flowing block, so every run of whitespace or control characters becomes one space.
            private static string Flow(string text)
            {
                if (string.IsNullOrWhiteSpace(text)) return "";
                var flat = new StringBuilder(text.Length);
                foreach (char c in text.Replace("\\r", " ").Replace("\\n", " "))
                {
                    if (!char.IsWhiteSpace(c) && !char.IsControl(c)) flat.Append(c);
                    else if (flat.Length > 0 && flat[flat.Length - 1] != ' ') flat.Append(' ');
                }
                return flat.ToString().TrimEnd();
            }

            private static string Sky(LevelInfo level)
            {
                float hour = level.timeOfDay, weather = level.conditions;
                string light = hour < 5f || hour >= 20.5f ? MfdStrings.Mission.SkyNight : hour < 7.5f ? MfdStrings.Mission.SkyDawn
                    : hour < 17.5f ? MfdStrings.Mission.SkyDay : MfdStrings.Mission.SkyDusk;
                if (weather < .2f) return light + "  ·  " + MfdStrings.Mission.SkyClear;
                string sky = weather < .45f ? MfdStrings.Mission.SkyScattered : weather < .7f ? MfdStrings.Mission.SkyOvercast : MfdStrings.Mission.SkyStorm;
                return light + "  ·  " + sky + "  ·  " + MfdStrings.Mission.CloudBase(Mathf.RoundToInt(level.cloudHeight / 100f) * 100);
            }

            // Where the wind blows from, as a pilot reads it; the game's velocity points where it blows to.
            private static string Wind(LevelInfo level)
            {
                Vector3 velocity = level.GetWind();
                float speed = new Vector2(velocity.x, velocity.z).magnitude;
                if (speed < .5f) return MfdStrings.Mission.WindCalm;
                int from = Mathf.RoundToInt((Mathf.Atan2(-velocity.x, -velocity.z) * Mathf.Rad2Deg + 360f) % 360f);
                return (from == 0 ? 360 : from).ToString("000") + "°  ·  " + Mathf.RoundToInt(speed * 1.94384f) + " KT";
            }

            private static string TheaterName()
            {
                var mission = MissionManager.CurrentMission;
                if (mission == null) return "";
                MapLoader loader = MapLoader.i;
                if (loader != null && loader.TryResolveKey(mission.MapKey, out MapDetails details) && details != null &&
                    !string.IsNullOrEmpty(details.MapName))
                    return details.MapName.ToUpperInvariant();
                return (mission.MapKey.Path ?? "").ToUpperInvariant();
            }

            private static string Motto(string factionName) => factionName switch
            {
                "Boscali" => MfdStrings.Mission.MottoBoscali,
                "Primeva" => MfdStrings.Mission.MottoPrimeva,
                _ => ""
            };

            private TMP_Text Text(string value, float size, Color color, float x, float y, float w, float h,
                TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft, AvTextRole role = AvTextRole.Prose)
            {
                var text = AvText.Make(stage, "Readout", role, value, alignment, true);
                text.fontSize = size; text.color = color; text.richText = false; text.raycastTarget = false;
                text.enableAutoSizing = true; text.fontSizeMax = size; text.fontSizeMin = Mathf.Min(20, size);
                text.overflowMode = TextOverflowModes.Ellipsis;
                AvLay.Place(text.rectTransform, x, y, w, h);
                return text;
            }

            private AvControl Button(string label, Action click, float x, float y, float w, float h, AvIcon icon, Color accent,
                AvButtonStyle style = AvButtonStyle.Default)
            {
                var button = AvControl.Make(stage, new AvControl.Spec(label, click, style, icon));
                SizeControl(button);
                button.Accent = accent; AvLay.Place(button.Rect, x, y, w, h);
                return button;
            }

            // One side: its poster in a framed art window with its insignia, name and motto at the foot, over a plate with its
            // strength, first objective and DEPLOY.
            private sealed class FactionCard
            {
                private readonly MissionPrompt owner;
                private readonly TMP_Text motto, name, score, objective;
                private readonly TMP_Text[] metrics = new TMP_Text[5], metricLabels = new TMP_Text[5];
                private readonly Image logo;
                private readonly AvControl join;
                private LeaderboardFactionItem item;

                public PosterSide Poster { get; }
                public string FactionName => item != null && item.HQ != null ? item.HQ.faction.factionName : "";
                public RectTransform JoinRect => join.Rect;

                public FactionCard(DashboardDeck deck, RectTransform show, float x, bool right, Color accent)
                {
                    owner = deck.owner;
                    RectTransform art = AvLay.Child(show, right ? "ArtRight" : "ArtLeft");
                    AvLay.Place(art, x, CardY, CardW, ArtH);
                    art.gameObject.AddComponent<RectMask2D>();
                    Poster = PosterSide.Make(art, right, accent, CardW, ArtH);
                    RawImage grain = AvLay.Child(art, "Grain").gameObject.AddComponent<RawImage>();
                    grain.texture = PosterTextures.Grain(); grain.uvRect = new Rect(right ? .5f : 0f, 0f, CardW / 128f, ArtH / 128f);
                    grain.color = new Color(1f, 1f, 1f, .045f); grain.raycastTarget = false;
                    AvLay.Fill(grain.rectTransform);
                    // A shade at the poster's foot, so the side's name reads over any art.
                    Image shade = AvLay.Solid(art, "Shade", Color.black);
                    AvLay.Place(shade.rectTransform, 0f, ArtH - 150f, CardW, 150f);
                    AvSurfaceGradient.Apply(shade, new Color(1f, 1f, 1f, 0f), new Color(1f, 1f, 1f, .92f));
                    // The plate and frame sit on the posters' canvas too: the frame lights up while the side is chosen.
                    float y = CardY + ArtH;
                    AvLay.Place(AvLay.Solid(show, "Plate", Plate).rectTransform, x, y, CardW, PlateH);
                    AvLay.Rule(show, "SideRule", x, y, CardW, 2f, accent.WithAlpha(.85f));
                    Poster.Frame = AvLay.Framed(show, "Frame", default, Color.clear, accent.WithAlpha(.3f));
                    Poster.Frame.Fill = false;
                    AvLay.Place(Poster.Frame.rectTransform, x, CardY, CardW, ArtH + PlateH);

                    logo = AvLay.Solid(deck.stage, "FactionInsignia", Color.white);
                    logo.preserveAspect = true; logo.raycastTarget = false;
                    AvLay.Place(logo.rectTransform, x + 16f, y - 72f, 56f, 56f);
                    // Pale tint: the side's own colour vanishes over its poster.
                    motto = deck.Text("", 11, Color.Lerp(accent, Ink, .45f), x + 84f, y - 72f, CardW - 100f, 18f, role: AvTextRole.Headline);
                    motto.characterSpacing = 6f;
                    name = deck.Text("", 22, Ink, x + 84f, y - 52f, CardW - 100f, 34f, role: AvTextRole.Title);
                    score = deck.Text("", 34, Ink, x + CardW - 136f, CardY + 10f, 120f, 46f, TextAlignmentOptions.MidlineRight, AvTextRole.Headline);
                    // Boxes ~1.5x the type: TMP draws nothing when a line is taller than its box.
                    for (int i = 0; i < metrics.Length; i++)
                    {
                        metrics[i] = deck.Text("", 19, Ink, x + 18f + i * 72f, y + 12f, 68f, 30f, role: AvTextRole.Data);
                        metricLabels[i] = deck.Text("", 11, Label, x + 18f + i * 72f, y + 42f, 68f, 18f, role: AvTextRole.DataSmall);
                        metricLabels[i].characterSpacing = 1.5f;
                    }
                    objective = deck.Text("", 13, Ink, x + 18f, y + 70f, CardW - 236f, 26f, role: AvTextRole.DataSmall);
                    objective.richText = true;
                    join = deck.Button(MfdStrings.Mission.Deploy, () => { if (item != null) owner.Join(item.HQ); },
                        x + CardW - 200f, y + 32f, 184f, 48f, AvIcon.Plane, accent, AvButtonStyle.Primary);
                }

                public void Bind(LeaderboardFactionItem source)
                {
                    item = source;
                    FactionHQ hq = item != null ? item.HQ : null;
                    logo.sprite = hq != null ? hq.faction.factionColorLogo : null;
                    logo.enabled = logo.sprite != null;
                    AvText.Set(name, hq != null ? (hq.faction.factionExtendedName ?? "").ToUpperInvariant() : MfdStrings.Mission.AwaitingFaction);
                    string faction = hq != null ? hq.faction.factionName : null;
                    AvText.Set(motto, Motto(faction));
                    Poster.Show(faction);
                }

                // matchScore: a scored match's points for this side, empty outside one.
                public void Refresh(string matchScore)
                {
                    AvText.Set(score, matchScore);
                    FactionHQ hq = item != null ? item.HQ : null;
                    bool available = hq != null && !hq.preventJoin;
                    join.Interactable = available;
                    join.Label = available ? MfdStrings.Mission.Deploy : item != null ? MfdStrings.Mission.EnlistmentClosed : MfdStrings.Mission.Unavailable;
                    if (hq == null)
                    {
                        for (int i = 0; i < metrics.Length; i++) Metric(i, "", "");
                        AvText.Set(objective, "");
                        return;
                    }
                    AvText.Set(objective, ObjectiveLine(hq));
                    int airbases = 0, warheads = hq.GetWarheadStockpile();
                    foreach (Airbase airbase in hq.GetAirbases()) airbases++;
                    Metric(0, MfdStrings.Mission.StrengthAirbases, airbases.ToString());
                    Metric(1, MfdStrings.Mission.StrengthUnits, hq.factionUnits.Count.ToString());
                    Metric(2, MfdStrings.Mission.StrengthPilots, hq.GetPlayers(false).Count.ToString());
                    Metric(3, MfdStrings.Mission.StrengthScore, Mathf.RoundToInt(hq.factionScore).ToString());
                    Metric(4, warheads > 0 ? MfdStrings.Mission.StrengthWarheads : "", warheads > 0 ? warheads.ToString() : "");
                }

                private void Metric(int i, string label, string value)
                {
                    AvText.Set(metricLabels[i], label);
                    AvText.Set(metrics[i], value);
                }
            }
        }
    }
}
