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
    internal sealed partial class MissionPrompt
    {
        // The deploy page: each side's living propaganda poster (PosterSide) meets the other at a slanted seam, under the mission
        // brief, a SITREP and each side's strength, motto and DEPLOY.
        private sealed class DashboardDeck
        {
            internal const float Top = 30f, H = Height - Top - AvGridTokens.Footer;   // the window between its title bar and footer
            private const float W = Width, SeamTop = W * .5f + 70f, SeamBottom = W * .5f - 70f, VsY = 520f, BlockTop = H - 178f;
            private static readonly float Lean = Mathf.Atan2(SeamTop - SeamBottom, H) * Mathf.Rad2Deg;   // the seam's tilt from vertical
            private static readonly Color Mint = new Color(.29f, .8f, .67f), Amber = new Color(.95f, .53f, .3f);   // ink-strong, so the dark motto still reads
            // Text in the posters' warm paper white; marks printed in their near-black ink.
            private static readonly Color Ink = new Color(.95f, .93f, .88f), Label = new Color(.74f, .71f, .64f), Muted = new Color(.66f, .76f, .83f);
            private static readonly Color Paper = new Color(.94f, .91f, .84f), PrintInk = new Color(.06f, .08f, .11f);
            private const string LabelTag = "<color=#B3AA98>";
            private readonly MissionPrompt owner;
            private readonly RectTransform stage, scoreBand, phaseTab;
            private readonly TMP_Text title, objective, scoreLeft, scoreRight, phase;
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
                PosterSide left = PosterSide.Make(show, false, Mint, SeamTop, SeamBottom, W, H);
                PosterSide right = PosterSide.Make(show, true, Amber, SeamTop, SeamBottom, W, H);
                // The posters' paper edges meet at the seam; it sits under the scrims like the posters themselves.
                VersusMarks marks = AvLay.Child(show, "Seam").gameObject.AddComponent<VersusMarks>();
                marks.SeamTop = SeamTop; marks.SeamBottom = SeamBottom; marks.color = Paper; marks.raycastTarget = false;
                AvLay.Place(marks.rectTransform, 0f, 0f, W, H);
                // Dark only behind the header and the faction blocks, so the band between shows the posters at full strength.
                Scrim(show, 0f, 150f, .88f, .5f);
                Scrim(show, 150f, 120f, .5f, 0f);
                Scrim(show, H - 340f, 120f, 0f, .66f);
                Scrim(show, H - 220f, 220f, .66f, .95f);
                EdgeFade(show, false);
                EdgeFade(show, true);

                // The VS seal rides the seam when it leans toward the chosen side: split along the seam, one face per side,
                // with a scored match's score on a ribbon behind it and its phase on a tab beneath.
                float vsX = Mathf.Lerp(SeamTop, SeamBottom, VsY / H);
                RectTransform versus = AvLay.Child(show, "Versus");
                AvLay.Place(versus, 0f, 0f, W, H);
                scoreBand = AvLay.Child(versus, "Scores");
                AvLay.Place(scoreBand, 0f, 0f, W, H);
                ScoreRibbon(scoreBand, vsX - 172f, Mint);
                ScoreRibbon(scoreBand, vsX, Amber);
                scoreLeft = Text("", 30, PrintInk, vsX - 154f, VsY - 20f, 104f, 40f, TextAlignmentOptions.Center, AvTextRole.Headline, scoreBand);
                scoreRight = Text("", 30, PrintInk, vsX + 50f, VsY - 20f, 104f, 40f, TextAlignmentOptions.Center, AvTextRole.Headline, scoreBand);
                scoreLeft.fontStyle = scoreRight.fontStyle = FontStyles.Bold;
                // The phase and clock on a dark scroll tucked under the seal.
                PosterRibbon scroll = AvLay.Child(versus, "Phase").gameObject.AddComponent<PosterRibbon>();
                scroll.color = PrintInk; scroll.raycastTarget = false;
                phaseTab = scroll.rectTransform;
                AvLay.Place(phaseTab, vsX - 96f, VsY + 42f, 192f, 30f);
                phase = Text("", 15, Paper, 16f, 0f, 160f, 30f, TextAlignmentOptions.Center, AvTextRole.Head, phaseTab);
                phase.characterSpacing = 3f;
                PosterSeal seal = AvLay.Child(versus, "Seal").gameObject.AddComponent<PosterSeal>();
                seal.Rim = PrintInk; seal.LeftFace = Mint; seal.RightFace = Amber; seal.Ring = PrintInk.WithAlpha(.5f);
                seal.Lean = Lean; seal.raycastTarget = false;
                Centre(seal.rectTransform, vsX, VsY, 110f, 110f);
                TMP_Text vs = Text(MfdStrings.Mission.Versus, 40, PrintInk, vsX - 50f, VsY - 26f, 100f, 52f, TextAlignmentOptions.Center,
                    AvTextRole.Headline, versus);
                vs.fontStyle = FontStyles.Bold; vs.characterSpacing = 10f;   // opens the gap the split runs through
                // Last, so the print grain lies over the seal and its ribbons as well as the posters.
                RawImage grain = Overlay(show, "Grain", PosterTextures.Grain(), new Rect(0f, 0f, W / 128f, H / 128f), new Color(1f, 1f, 1f, .07f));

                title = Text(owner.mission.ToUpperInvariant(), 64, Ink, 24f, 58f, 854f, 80f, role: AvTextRole.Headline);
                // Clear of the seam's glow; long briefs shrink to fit rather than lose their end.
                objective = Text("", 20, Ink.WithAlpha(.86f), 28f, 138f, 790f, 96f, TextAlignmentOptions.TopLeft);
                objective.fontSizeMin = 15;
                sitrepRule = AvLay.Solid(stage, "SitrepRule", Ink.WithAlpha(.35f));
                AvLay.Place(sitrepRule.rectTransform, 1178f, 78f, 2f, 0f);
                for (int i = 0; i < labels.Length; i++)
                {
                    labels[i] = Text("", 13, Label, 1196f, 76f + i * 26f, 136f, 24f, role: AvTextRole.DataSmall);
                    labels[i].characterSpacing = 8f;
                    values[i] = Text("", 17, Ink, 1336f, 76f + i * 26f, 340f, 24f, role: AvTextRole.Data);
                }

                float x = W - 24f;
                AvControl quit = Button(MfdStrings.Mission.QuitMission, owner.QuitMission, x -= 220f, 14f, 220f, 44f, AvIcon.X, Muted, AvButtonStyle.Danger);
                quit.Interactable = owner.nativeMenu != null;
                AvControl settings = Button(MfdStrings.Mission.FlightSettings, owner.OpenSettings, x -= 262f, 14f, 250f, 44f, AvIcon.Gauge, Muted, AvButtonStyle.Quiet);
                settings.Interactable = owner.nativeMenu != null;
                Button(owner.nativeMenu == null ? MfdStrings.Mission.ReturnToMission : MfdStrings.Mission.Spectate, owner.Spectate,
                    x - 248f, 14f, 236f, 44f, AvIcon.Eye, Muted, AvButtonStyle.Quiet);

                factions[0] = new FactionCard(this, left, false, Mint);
                factions[1] = new FactionCard(this, right, true, Amber);
                moreFactions = Button(MfdStrings.Mission.NextFactions, () => { factionOffset += 2; BindFactions(); },
                    W * .5f - 110f, BlockTop + 82f, 220f, 52f, AvIcon.ArrowRight, Muted, AvButtonStyle.Quiet);

                PosterDirector director = show.gameObject.AddComponent<PosterDirector>();
                director.Left = left; director.Right = right; director.Marks = marks; director.Versus = versus; director.Grain = grain;
                director.LeftJoin = factions[0].JoinRect; director.RightJoin = factions[1].JoinRect;
                director.SeamTop = SeamTop; director.SeamBottom = SeamBottom; director.Width = W; director.Height = H;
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
                foreach (var faction in factions) faction.Refresh();
                bool live = MissionState.TryReadDashboard(out var state);
                if (live) AvText.Set(title, state.Name.ToUpperInvariant());
                AvText.Set(objective, Flow(live ? state.Objective : MissionManager.CurrentMission?.missionSettings?.description));
                // Gamemode team 0 is the BDF; the cards follow the native menu's order.
                bool flip = factions[0].FactionName == "Primeva", scored = live && state.HasScores;
                scoreBand.gameObject.SetActive(scored);
                AvText.Set(scoreLeft, scored ? (flip ? state.Score1 : state.Score0).ToString("00") : "");
                AvText.Set(scoreRight, scored ? (flip ? state.Score0 : state.Score1).ToString("00") : "");
                string clock = !live ? "" : state.HasTimer
                    ? state.Phase + "  ·  " + TimeSpan.FromSeconds(Mathf.Max(0f, state.RemainingSeconds)).ToString(@"mm\:ss") : state.Phase;
                AvText.Set(phase, clock ?? "");
                phaseTab.gameObject.SetActive(!string.IsNullOrEmpty(clock));

                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                Row(0, MfdStrings.Mission.SitrepTheater, theater);
                Row(1, MfdStrings.Mission.SitrepConditions, level != null ? Sky(level) : "");
                Row(2, MfdStrings.Mission.SitrepWind, level != null ? Wind(level) : "");
                Row(3, MfdStrings.Mission.SitrepRules, live ? state.Detail : "");
                Row(4, MfdStrings.Mission.SitrepRoute, live ? state.Route : "");
                int rows = 0;
                for (int i = 0; i < values.Length; i++) if (values[i].text.Length > 0) rows = i + 1;
                sitrepRule.rectTransform.sizeDelta = new Vector2(2f, Mathf.Max(0f, rows * 26f - 4f));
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
                foreach (MapLoader loader in Resources.FindObjectsOfTypeAll<MapLoader>())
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

            // One side's half of the score ribbon; its inner forked end tucks under the VS seal.
            private static void ScoreRibbon(RectTransform parent, float x, Color ink)
            {
                PosterRibbon ribbon = AvLay.Child(parent, "ScoreRibbon").gameObject.AddComponent<PosterRibbon>();
                ribbon.color = ink; ribbon.raycastTarget = false;
                AvLay.Place(ribbon.rectTransform, x, VsY - 20f, 172f, 40f);
            }

            private static void Scrim(RectTransform parent, float y, float h, float topAlpha, float bottomAlpha)
            {
                Image scrim = AvLay.Solid(parent, "Scrim", Color.black);
                AvLay.Place(scrim.rectTransform, 0f, y, W, h);
                AvSurfaceGradient.Apply(scrim, new Color(1f, 1f, 1f, topAlpha), new Color(1f, 1f, 1f, bottomAlpha));
            }

            // The outer edges darken a little, like the poster curling into shadow.
            private static void EdgeFade(RectTransform parent, bool right)
            {
                RawImage fade = Overlay(parent, "EdgeFade", PosterTextures.Fade(), right ? new Rect(1f, 0f, -1f, 1f) : new Rect(0f, 0f, 1f, 1f),
                    new Color(1f, 1f, 1f, .7f));
                AvLay.Place(fade.rectTransform, right ? W - 170f : 0f, 0f, 170f, H);
            }

            private static RawImage Overlay(RectTransform parent, string name, Texture texture, Rect uv, Color tint)
            {
                RawImage image = AvLay.Child(parent, name).gameObject.AddComponent<RawImage>();
                image.texture = texture; image.uvRect = uv; image.color = tint; image.raycastTarget = false;
                AvLay.Place(image.rectTransform, 0f, 0f, W, H);
                return image;
            }

            private static void Centre(RectTransform t, float x, float y, float w, float h)
            {
                t.anchorMin = t.anchorMax = new Vector2(0f, 1f); t.pivot = new Vector2(.5f, .5f);
                t.anchoredPosition = new Vector2(x, -y); t.sizeDelta = new Vector2(w, h); t.localScale = Vector3.one;
            }

            private TMP_Text Text(string value, float size, Color color, float x, float y, float w, float h,
                TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft, AvTextRole role = AvTextRole.Prose, RectTransform parent = null)
            {
                var text = AvText.Make(parent != null ? parent : stage, "Readout", role, value, alignment, true);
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

            private sealed class FactionCard
            {
                private readonly MissionPrompt owner;
                private readonly PosterSide poster;
                private readonly RectTransform banner;
                private readonly TMP_Text motto, objective, name, stats;
                private readonly Image logo;
                private readonly AvControl join;
                private LeaderboardFactionItem item;

                public string FactionName => item != null && item.HQ != null ? item.HQ.faction.factionName : "";
                public RectTransform JoinRect => join.Rect;

                public FactionCard(DashboardDeck deck, PosterSide poster, bool right, Color accent)
                {
                    owner = deck.owner;
                    this.poster = poster;
                    TextAlignmentOptions align = right ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
                    // text: the 540 px column the side's lines sit in, clear of the seam even when the other side is chosen.
                    float ring = right ? W - 90f : 90f, column = right ? W - 812f : 172f, text = right ? W - 712f : 172f;
                    // The side's motto on a swallowtail ribbon across the foot of its poster, over its text column.
                    banner = AvLay.Child(deck.stage, "Motto");
                    Centre(banner, right ? W - 462f : 462f, BlockTop - 68f, 560f, 40f);
                    banner.localEulerAngles = new Vector3(0f, 0f, right ? -2f : 2f);
                    var cloth = banner.gameObject.AddComponent<PosterRibbon>();
                    cloth.color = accent; cloth.raycastTarget = false;
                    motto = AvText.Make(banner, "MottoText", AvTextRole.Headline, "", TextAlignmentOptions.Center);
                    motto.fontSize = 21; motto.color = new Color(.03f, .04f, .06f); motto.characterSpacing = 9f; motto.raycastTarget = false;
                    AvLay.Fill(motto.rectTransform);
                    // The side's insignia on a printed medallion: a paper rim, a dark face and a thin ring in the side's colour, spanning
                    // the block from its objective line to the foot of DEPLOY.
                    PosterSeal medal = AvLay.Child(deck.stage, "Medallion").gameObject.AddComponent<PosterSeal>();
                    medal.Rim = Paper; medal.LeftFace = medal.RightFace = PrintInk; medal.Ring = accent; medal.RimWidth = 4f;
                    medal.raycastTarget = false;
                    Centre(medal.rectTransform, ring, BlockTop + 53f, 140f, 140f);
                    logo = AvLay.Solid(deck.stage, "FactionInsignia", Color.white);
                    logo.preserveAspect = true; logo.raycastTarget = false;
                    Centre(logo.rectTransform, ring, BlockTop + 53f, 96f, 96f);
                    objective = deck.Text("", 15, Ink, text, BlockTop - 28f, 540f, 24f, align, AvTextRole.DataSmall);
                    objective.richText = true;
                    name = deck.Text("", 34, Ink, text, BlockTop + 2f, 540f, 44f, align, AvTextRole.Title);
                    stats = deck.Text("", 16, Ink, text, BlockTop + 48f, 540f, 24f, align, AvTextRole.DataSmall);
                    stats.richText = true;
                    stats.fontSizeMin = 12;   // the warheads stat appears mid-mission; the line shrinks rather than crossing the seam
                    join = deck.Button(MfdStrings.Mission.Deploy, () => { if (item != null) owner.Join(item.HQ); },
                        right ? column + 360f : column, BlockTop + 82f, 280f, 52f, AvIcon.Plane, accent, AvButtonStyle.Primary);
                }

                public void Bind(LeaderboardFactionItem source)
                {
                    item = source;
                    FactionHQ hq = item != null ? item.HQ : null;
                    logo.sprite = hq != null ? hq.faction.factionColorLogo : null;
                    logo.enabled = logo.sprite != null;
                    AvText.Set(name, hq != null ? (hq.faction.factionExtendedName ?? "").ToUpperInvariant() : MfdStrings.Mission.AwaitingFaction);
                    string faction = hq != null ? hq.faction.factionName : null;
                    string line = Motto(faction);
                    AvText.Set(motto, line);
                    banner.gameObject.SetActive(line.Length > 0);
                    poster.Show(faction);
                    Refresh();
                }

                public void Refresh()
                {
                    FactionHQ hq = item != null ? item.HQ : null;
                    bool available = hq != null && !hq.preventJoin;
                    join.Interactable = available;
                    join.Label = available ? MfdStrings.Mission.Deploy : item != null ? MfdStrings.Mission.EnlistmentClosed : MfdStrings.Mission.Unavailable;
                    if (hq == null) { AvText.Set(stats, ""); AvText.Set(objective, ""); return; }
                    AvText.Set(objective, ObjectiveLine(hq));
                    int airbases = 0, warheads = hq.GetWarheadStockpile();
                    foreach (Airbase airbase in hq.GetAirbases()) airbases++;
                    string line = Stat(MfdStrings.Mission.StrengthAirbases, airbases) + Stat(MfdStrings.Mission.StrengthUnits, hq.factionUnits.Count) +
                        Stat(MfdStrings.Mission.StrengthPilots, hq.GetPlayers(false).Count) + Stat(MfdStrings.Mission.StrengthScore, Mathf.RoundToInt(hq.factionScore)) +
                        (warheads > 0 ? Stat(MfdStrings.Mission.StrengthWarheads, warheads) : "");
                    AvText.Set(stats, line.TrimEnd());
                }

                private static string Stat(string label, int value) => LabelTag + label + "</color> " + value + "    ";
            }
        }
    }

    // The seam: the two posters' paper edges meeting in a pale strip (the graphic's colour), each casting a soft shadow
    // onto the poster beside it.
    internal sealed class VersusMarks : MaskableGraphic
    {
        public float SeamTop, SeamBottom;           // seam x at the top and bottom edge

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            Vector2 top = new Vector2(r.xMin + SeamTop, r.yMax), bottom = new Vector2(r.xMin + SeamBottom, r.yMin);
            Vector2 edge = new Vector2(3f, 0f), shade = new Vector2(22f, 0f);
            Color dark = new Color(0f, 0f, 0f, .42f), clear = new Color(0f, 0f, 0f, 0f);
            Strip(vh, top - edge, bottom - edge, bottom - shade, top - shade, dark, clear);
            Strip(vh, top + edge, bottom + edge, bottom + shade, top + shade, dark, clear);
            Strip(vh, top - edge, bottom - edge, bottom + edge, top + edge, color, color);
        }

        private static void Strip(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color inner, Color outer)
        {
            int i = vh.currentVertCount;
            vh.AddVert(a, inner, Vector4.zero); vh.AddVert(b, inner, Vector4.zero);
            vh.AddVert(c, outer, Vector4.zero); vh.AddVert(d, outer, Vector4.zero);
            vh.AddTriangle(i, i + 1, i + 2); vh.AddTriangle(i, i + 2, i + 3);
        }
    }
}
