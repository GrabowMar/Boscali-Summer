using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

internal static class SpookMenuPage
{
    private sealed class Theme
    {
        public SpookBoss Boss;
        public string Name, FileLabel, Out, Idle;
        public AvIcon Icon;
        public AvState AccentState;
        public bool MultiplayerOk;
    }

    private static readonly Theme[] Monsters =
    {
        new Theme
        {
            Boss = SpookBoss.Kaiju, FileLabel = MfdStrings.Extras.KaijuFile, Name = "KAIJU", Icon = AvIcon.Activity, Out = "ACTIVE", Idle = "DORMANT",
            AccentState = AvState.Caution, MultiplayerOk = true
        },
        new Theme
        {
            Boss = SpookBoss.FallenAce, FileLabel = MfdStrings.Extras.FallenAceFile, Name = "FALLEN ACE", Icon = AvIcon.Plane, Out = "AIRBORNE", Idle = "MISSING",
            AccentState = AvState.Info, MultiplayerOk = false
        },
        new Theme
        {
            Boss = SpookBoss.HellsArmy, FileLabel = MfdStrings.Extras.HellsArmyFile, Name = SpookMenu.HellTitle, Icon = AvIcon.Flame, Out = "GATE OPEN", Idle = "SEALED",
            AccentState = AvState.Danger, MultiplayerOk = false
        },
        new Theme
        {
            Boss = SpookBoss.Gigafly, FileLabel = MfdStrings.Extras.GigaflyFile, Name = "GIGAFLY", Icon = AvIcon.Plane, Out = "BUZZING", Idle = "GROUNDED",
            AccentState = AvState.Ready, MultiplayerOk = false
        }
    };

    public static void Build(int page, AvFlow flow, AvConsole av, SpookConsole console, Func<bool> kaijuAvailable, Func<bool> gigaflyAvailable)
    {
        flow.Section(AvIcon.Skull, MfdStrings.Extras.IncidentFiles, null);
        float resetArmedUntil = float.NegativeInfinity;
        int shownChain = -1;
        bool shownResetArmed = false;
        int shownBeatenMask = -1;
        Action resetAction = null;
        ContainmentLedgerCard ledgerCard = flow.Add(new ContainmentLedgerCard(flow.Content, () => resetAction?.Invoke()));
        AvControl resetBtn = ledgerCard.ResetButton;

        var fileTabs = flow.Add(new AvButtonGrid(flow.Content, Monsters.Length, 30f, 4f, 90f));
        int selectedFile = 0;
        var cards = new EvidenceCard[Monsters.Length];
        Action refreshNow = null;

        void SelectFile(int index)
        {
            if (index == selectedFile) return;
            cards[selectedFile].SetShown(false);
            fileTabs[selectedFile].Latched = false;
            selectedFile = index;
            cards[index].SetShown(true);
            fileTabs[index].Latched = true;
            refreshNow?.Invoke();
        }

        for (int i = 0; i < Monsters.Length; i++)
        {
            int index = i;
            Theme file = Monsters[i];
            fileTabs.Add(new AvControl.Spec(file.FileLabel, () => SelectFile(index), AvButtonStyle.Toggle, file.Icon)).Latched = i == selectedFile;
        }

        for (int i = 0; i < Monsters.Length; i++)
        {
            Theme theme = Monsters[i];
            EvidenceCard card = null;
            cards[i] = card = flow.Add(new EvidenceCard(flow.Content, theme,
                () =>
                {
                    SpookAudio.Play(SpookAudio.Stamp);
                    string reply = SpookBosses.Spawn(theme.Boss);
                    card.Say(reply);
                    console.Say(reply, 3f);
                    refreshNow?.Invoke();
                },
                () =>
                {
                    if (SpookBosses.Active != theme.Boss && !(theme.Boss == SpookBoss.Kaiju && SpookBosses.KaijuBodyOut)) return;
                    SpookAudio.Play(SpookAudio.Stamp, .6f);
                    string reply = SpookBosses.Dismiss();
                    card.Say(reply);
                    console.Say(reply, 3f);
                    refreshNow?.Invoke();
                }));
            cards[i].SetShown(i == selectedFile);
        }

        void SyncRecordHeader(float now, SpookProgress progress)
        {
            if (resetArmedUntil > float.NegativeInfinity && now >= resetArmedUntil)
                resetArmedUntil = float.NegativeInfinity;
            int chain = progress.ChainLevel;
            int beatenMask = 0;
            for (int i = 0; i < Monsters.Length; i++)
                if (progress.Beaten(Monsters[i].Boss)) beatenMask |= 1 << i;
            bool armed = chain > 0 && now < resetArmedUntil;
            if (chain == shownChain && armed == shownResetArmed && beatenMask == shownBeatenMask) return;
            shownChain = chain;
            shownResetArmed = armed;
            shownBeatenMask = beatenMask;
            ledgerCard.Set(chain, beatenMask,
                chain == 4 ? MfdStrings.Extras.AllFourAnomaliesContained : chain == 0 ? MfdStrings.Extras.NoContainmentsRecorded : MfdStrings.Extras.PersistentDefeatRecord,
                armed);
            resetBtn.Interactable = chain > 0;
            resetBtn.Label = armed ? MfdStrings.Extras.ConfirmReset : MfdStrings.Extras.ResetRecord;
            resetBtn.SetStyle(armed ? AvButtonStyle.Danger : AvButtonStyle.Quiet);
        }

        void LoadDossiersIfVisible()
        {
            if (av.CurrentPage == page && flow.Content.gameObject.activeInHierarchy)
                cards[selectedFile].EnsureDossier();
        }

        float lastSlow = float.NegativeInfinity;
        int whisperedSlot = -1;

        void Slow()
        {
            float now = SpookConsole.Clock();
            bool opened = now - lastSlow > 1.5f;
            if (opened && lastSlow > float.NegativeInfinity) SpookAudio.Menu(SpookAudio.File, flow.Content, .7f);
            lastSlow = now;
            int slot = (int)(now / 6f);
            bool creepy = Roll(slot, 1) % 4 == 0;
            if (creepy && slot != whisperedSlot && !opened)
            {
                whisperedSlot = slot;
                SpookAudio.Menu(SpookAudio.Whisper, flow.Content, .45f);
            }

            LoadDossiersIfVisible();

            SpookProgress progress = SpookStore.Current;
            SyncRecordHeader(now, progress);

            SpookBoss? active = SpookBosses.Active;
            bool host = !SpookMenu.SpawnBlocked(GameAccess.IsServer());
            bool remoteClients = GhostSide.RemoteClients();
            bool airborne = GameManager.GetLocalAircraft(out Aircraft localAc) && localAc != null && !localAc.disabled;
            string activeTelemetry = active == Monsters[selectedFile].Boss ? ReadActiveTelemetry(active.Value) : null;

            Theme selected = Monsters[selectedFile];
            bool kaiju = selected.Boss == SpookBoss.Kaiju;
            bool available = kaiju ? kaijuAvailable() : selected.Boss != SpookBoss.Gigafly || gigaflyAvailable();
            cards[selectedFile].Refresh(active, progress.Beaten(selected.Boss), available, host, remoteClients, airborne,
                kaiju && SpookBosses.KaijuBodyOut, active == selected.Boss ? activeTelemetry : null);
        }

        resetAction = () =>
        {
            float now = SpookConsole.Clock();
            SpookProgress progress = SpookStore.Current;
            if (progress.ChainLevel == 0)
            {
                resetArmedUntil = float.NegativeInfinity;
                console.Say(MfdStrings.Extras.NoDefeatsOnFileToReset, 3f);
                return;
            }
            if (now < resetArmedUntil)
            {
                resetArmedUntil = float.NegativeInfinity;
                progress.Reset();
                SpookStore.Save();
                SpookAudio.Play(SpookAudio.Stamp, .7f);
                console.Say(MfdStrings.Extras.EncounterRecordCleared04, 3f);
                Slow();
            }
            else
            {
                resetArmedUntil = now + 4f;
                SpookAudio.Play(SpookAudio.File, .6f);
                console.Say(MfdStrings.Extras.ClickConfirmResetWithin4STo, 4f);
                SyncRecordHeader(now, progress);
            }
        };

        av.PageChanged += changedPage => { if (changedPage == page) LoadDossiersIfVisible(); };
        refreshNow = Slow;
        Slow();
        flow.Ticker.Add(page, AvTickRate.Slow, Slow);
        console.RegisterMessage(page, flow, menu: true);
    }

    private static string ReadActiveTelemetry(SpookBoss boss)
    {
        bool ok = boss == SpookBoss.Kaiju ? KaijuDirector.TryReadHud(out string title, out string detail, out _, out _)
            : boss == SpookBoss.HellsArmy ? HellGate.TryReadHud(out title, out detail, out _, out _)
            : boss == SpookBoss.FallenAce ? FallenAce.TryReadHud(out title, out detail, out _, out _)
            : GigaflyBoss.TryReadHud(out title, out detail, out _, out _);
        if (!ok) return null;
        return !string.IsNullOrEmpty(detail) ? detail : title;
    }

    private static Texture2D Dossier(SpookBoss boss)
    {
        string file = boss == SpookBoss.Kaiju ? "kaiju" : boss == SpookBoss.FallenAce ? "ace" : boss == SpookBoss.Gigafly ? "gigafly" : "hell";
        Texture2D texture = AssetStore.Texture("BoscaliSummer.Spooktober.Dossiers." + file + ".png",
            mipChain: true, linear: false, maxBytes: 16 << 20);
        if (texture != null) texture.filterMode = FilterMode.Trilinear;
        return texture;
    }

    private sealed class ContainmentLedgerCard : AvPart
    {
        private const float PadX = 12f, PadY = 10f, IconSize = 16f, BtnW = 106f, BtnH = 28f, PipW = 28f, PipH = 5f, PipGap = 5f;
        private readonly AvFrame frame, iconBack;
        private readonly AvFrame[] pips = new AvFrame[Monsters.Length];
        private readonly TMP_Text icon, title, sub;
        private int chain, beatenMask, styledGen = -1;
        private bool armed;

        public readonly AvControl ResetButton;

        public ContainmentLedgerCard(RectTransform parent, Action onReset)
        {
            Rect = AvLay.Child(parent, "ContainmentLedger");
            frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 1f);
            frame.Radius = 0f;
            AvLay.Fill(frame.rectTransform);

            iconBack = AvLay.Framed(Rect, "IconBack", default, Color.clear, Color.clear, 1f);
            iconBack.Radius = 0f;
            icon = AvIcons.Make(iconBack.rectTransform, AvIcon.Skull, IconSize, Color.white);

            title = AvText.Make(Rect, "Title", AvTextRole.Head, MfdStrings.Extras.Contained04, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(title, false);
            sub = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, MfdStrings.Extras.NoContainmentsRecorded, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(sub, false);

            for (int i = 0; i < pips.Length; i++)
            {
                pips[i] = AvLay.Framed(Rect, "Pip " + i, default, Color.clear, Color.clear, 0f);
                pips[i].Radius = 0f;
            }

            ResetButton = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Extras.ResetRecord, onReset, AvButtonStyle.Quiet));
            ResetButton.SingleLine();
            Restyle();
        }

        public void Set(int nextChain, int nextMask, string subText, bool isArmed)
        {
            chain = nextChain;
            beatenMask = nextMask;
            armed = isArmed;
            AvText.Set(title, MfdStrings.Extras.Contained4(chain));
            AvText.Set(sub, subText ?? "");
            styledGen = -1;
            Restyle();
        }

        public override float Measure(float width) => PadY * 2f + 18f + 16f + 6f + PipH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float box = 28f;
            AvLay.Place(iconBack.rectTransform, PadX, (s.H - box) * 0.5f, box, box);
            AvLay.Fill(icon.rectTransform);

            float tx = PadX + box + 10f;
            float btnW = Mathf.Min(BtnW, s.W * 0.32f);
            float tw = Mathf.Max(60f, s.W - tx - btnW - PadX - 10f);
            AvLay.Place(title.rectTransform, tx, PadY, tw, 18f);
            AvLay.Place(sub.rectTransform, tx, PadY + 18f, tw, 16f);

            float pipY = PadY + 18f + 16f + 5f;
            for (int i = 0; i < pips.Length; i++)
                AvLay.Place(pips[i].rectTransform, tx + i * (PipW + PipGap), pipY, PipW, PipH);

            AvLay.Place(ResetButton.Rect, s.W - PadX - btnW, (s.H - BtnH) * 0.5f, btnW, BtnH);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen) return;
            styledGen = gen;

            Color s0 = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
            Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
            Color s4 = AvStyleHost.FuiColor("inert", AvTheme.Frame);
            Color hair = AvInk.Hairline;
            Color accent = armed ? AvInk.State(AvState.Danger)
                : chain == 4 ? AvInk.State(AvState.Ready)
                : chain > 0 ? AvInk.Select : AvInk.State(AvState.Info);

            frame.Paint(s2, hair.WithAlpha(0.55f));
            frame.SetBracket(3.5f, accent.WithAlpha(0.65f));
            iconBack.Paint(s0, accent.WithAlpha(0.45f));
            icon.color = accent;
            title.color = AvInk.Ink;
            sub.color = AvInk.Dim;

            for (int i = 0; i < pips.Length; i++)
            {
                bool lit = (beatenMask & (1 << i)) != 0;
                pips[i].Paint(lit ? AvInk.State(AvState.Ready) : s4.WithAlpha(1f), Color.clear);
            }
            ResetButton.Restyle();
        }
    }

    private sealed class EvidenceCard : AvPart
    {
        private const float Pad = 12f, Gap = 8f, StatusBarHeight = 28f, RecordHeight = 18f, BadgeWidth = 82f, BadgeHeight = 20f;
        private readonly Theme theme;
        private readonly RawImage dossier;
        private readonly AvFrame actionBack, statusBarFrame, modeBadgeFrame;
        private readonly TMP_Text status, modeBadgeText, record, telemetry, feedback, unavailable;
        private readonly AvControl spawn, send;
        private readonly string statusOut, statusOffline, statusIdle;
        private float feedbackUntil;
        private bool dossierLoaded, refreshed;
        private SpookBoss? shownActive;
        private bool shownBeaten, shownAvailable, shownHost, shownRemote, shownAirborne, shownKaijuBodyOut;
        private string shownTelemetry;
        private int styledGen = -1;

        public EvidenceCard(RectTransform parent, Theme theme, Action summon, Action banish)
        {
            this.theme = theme;
            statusOut = theme.Name + " · " + theme.Out;
            statusOffline = theme.Name + " · MODULE OFFLINE";
            statusIdle = theme.Name + " · " + theme.Idle;
            Rect = AvLay.Child(parent, "Evidence " + theme.Name);

            actionBack = AvLay.Framed(Rect, "LiveActions", default, Color.clear, Color.clear, 1f);
            actionBack.Radius = 0f;
            RectTransform art = AvLay.Child(Rect, "Dossier");
            dossier = art.gameObject.AddComponent<RawImage>();
            dossier.raycastTarget = false;
            dossier.enabled = false;
            AvBind.Active(dossier, false);

            statusBarFrame = AvLay.Framed(Rect, "StatusBar", default, Color.clear, Color.clear, 1f);
            statusBarFrame.Radius = 0f;

            unavailable = MakeText("AssetUnavailable", AvTextRole.Prose, "", wrap: true);
            unavailable.enabled = false;
            status = MakeText("Status", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineLeft);

            modeBadgeFrame = AvLay.Framed(Rect, "ModeBadge", default, Color.clear, Color.clear, 1f);
            modeBadgeFrame.Radius = 0f;
            modeBadgeText = MakeText("ModeBadgeText", AvTextRole.Micro, theme.MultiplayerOk ? MfdStrings.Extras.MpOk : MfdStrings.Extras.SoloOnly, TextAlignmentOptions.Center);

            record = MakeText("Record", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
            telemetry = MakeText("Telemetry", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, wrap: true);
            telemetry.enabled = false;

            spawn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Extras.Summon, summon, AvButtonStyle.Primary, theme.Icon));
            send = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Extras.Banish, banish, AvButtonStyle.Danger, AvIcon.X));
            feedback = MakeText("Feedback", AvTextRole.Prose, "", wrap: true);

            Restyle();
        }

        public void EnsureDossier()
        {
            if (dossierLoaded) return;
            dossierLoaded = true;
            Texture2D image = Dossier(theme.Boss);
            if (image != null)
            {
                dossier.texture = image;
                dossier.enabled = true;
                AvBind.Active(dossier, true);
                unavailable.enabled = false;
            }
            else
            {
                dossier.enabled = false;
                AvBind.Active(dossier, false);
                AvText.Set(unavailable, MfdStrings.Extras.DossierImageUnavailable(theme.Name));
                unavailable.enabled = true;
            }
            Changed();
        }

        private TMP_Text MakeText(string name, AvTextRole role, string text,
            TextAlignmentOptions align = TextAlignmentOptions.TopLeft, bool wrap = false)
        {
            TMP_Text t = AvText.Make(Rect, name, role, text, align, wrap);
            if (t.fontSize < AvTypeScale.Floor) t.fontSize = AvTypeScale.Floor;
            t.raycastTarget = false;
            return t;
        }

        private float ImageHeight(float width) => dossier != null && dossier.texture != null
            ? width * dossier.texture.height / Mathf.Max(1f, dossier.texture.width)
            : 0f;

        private float UnavailableHeight(float width) => unavailable.enabled
            ? AvText.Height(unavailable, width - 2f * Pad) + Gap
            : 0f;

        private float TelemetryHeight(float width) => !telemetry.enabled || string.IsNullOrEmpty(telemetry.text)
            ? 0f
            : AvText.Height(telemetry, width - 2f * Pad) + Gap;

        private float ButtonHeight(float width)
        {
            float w = (width - 2f * Pad - Gap) * .5f;
            return Mathf.Max(34f, Mathf.Max(spawn.PreferredHeight(w), send.PreferredHeight(w)));
        }

        private float FeedbackHeight(float width) => string.IsNullOrEmpty(feedback.text)
            ? 0f
            : Gap + AvText.Height(feedback, width - 2f * Pad);

        public override float Measure(float width) =>
            2f * Pad + StatusBarHeight + 4f + RecordHeight + Gap + TelemetryHeight(width) +
            ButtonHeight(width) + FeedbackHeight(width) + Gap + UnavailableHeight(width) + ImageHeight(width - 2f * Pad);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float w = s.W, inner = Mathf.Max(1f, w - 2f * Pad), y = Pad;
            AvLay.Place(actionBack.rectTransform, 0f, 0f, w, s.H);

            AvLay.Place(statusBarFrame.rectTransform, Pad, y, inner, StatusBarHeight);
            float statusWidth = Mathf.Max(40f, inner - BadgeWidth - 20f);
            AvLay.Place(status, Pad + 10f, y, statusWidth, StatusBarHeight);
            AvLay.Place(modeBadgeFrame.rectTransform, Pad + inner - BadgeWidth - 6f, y + (StatusBarHeight - BadgeHeight) * .5f, BadgeWidth, BadgeHeight);
            AvLay.Place(modeBadgeText, Pad + inner - BadgeWidth - 6f, y + (StatusBarHeight - BadgeHeight) * .5f, BadgeWidth, BadgeHeight);
            y += StatusBarHeight + 4f;

            AvLay.Place(record, Pad, y, inner, RecordHeight);
            y += RecordHeight + Gap;

            float teleH = TelemetryHeight(w);
            AvLay.Place(telemetry, Pad, y, inner, Mathf.Max(0f, teleH - Gap));
            y += teleH;

            float bh = ButtonHeight(w), bw = (inner - Gap) * .5f;
            AvLay.Place(spawn.Rect, Pad, y, bw, bh);
            AvLay.Place(send.Rect, Pad + bw + Gap, y, bw, bh);
            float response = FeedbackHeight(w);
            AvLay.Place(feedback, Pad, y + bh + Gap, inner, Mathf.Max(0f, response - Gap));
            y += bh + response + Gap;
            AvLay.Place(unavailable, Pad, y, inner, Mathf.Max(0f, UnavailableHeight(w) - Gap));
            AvLay.Place(dossier.rectTransform, Pad, y, inner, ImageHeight(inner));
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen != styledGen)
            {
                styledGen = gen;
                Color s1 = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
                Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
                Color hair = AvInk.Hairline;
                actionBack.Paint(s1, hair.WithAlpha(0.50f));
                statusBarFrame.Paint(s2, hair.WithAlpha(0.65f));
                Color badgeInk = AvInk.State(theme.MultiplayerOk ? AvState.Ready : AvState.Caution);
                modeBadgeFrame.Paint(badgeInk.WithAlpha(0.12f), badgeInk.WithAlpha(0.45f));
                AvBind.Color(modeBadgeText, badgeInk);
                AvBind.Color(unavailable, AvInk.Dim);
                AvBind.Color(feedback, AvInk.Ink);
            }
            ApplyStateColors();
            spawn.Restyle();
            send.Restyle();
        }

        private void ApplyStateColors()
        {
            bool out_ = shownActive == theme.Boss;
            Color accent = AvInk.State(theme.AccentState);
            Color barCol = out_ ? AvInk.State(AvState.Caution) : shownAvailable ? accent : AvInk.Muted;
            statusBarFrame.SetLeftBar(3f, barCol);
            AvBind.Color(status, barCol);
            AvBind.Color(record, shownBeaten ? AvInk.State(AvState.Ready) : AvInk.Dim);
            AvBind.Color(telemetry, out_ ? accent : AvInk.Dim);
        }

        public void Say(string reply)
        {
            AvText.Set(feedback, reply);
            feedbackUntil = SpookConsole.Clock() + 6f;
            Changed();
        }

        public void Refresh(SpookBoss? active, bool beaten, bool available, bool host, bool remoteClients, bool airborne,
            bool kaijuBodyOut, string liveTelemetry)
        {
            if (SpookConsole.Clock() >= feedbackUntil && AvText.Set(feedback, "")) Changed();

            bool out_ = active == theme.Boss;
            bool soloBlocked = !theme.MultiplayerOk && remoteClients;
            bool groundedBlocked = !theme.MultiplayerOk && !airborne;

            string sub = out_ && !string.IsNullOrEmpty(liveTelemetry) ? liveTelemetry
                : !host ? "Host only · only the session host can summon."
                : !available ? (theme.Boss == SpookBoss.Gigafly ? "Module offline · enable Gigafly airframe." : "Module offline · enable Kaiju module.")
                : soloBlocked ? "Solo only · unavailable with remote pilots connected."
                : groundedBlocked ? "Get airborne · spawn into an aircraft first."
                : "";

            if (refreshed && active == shownActive && beaten == shownBeaten && available == shownAvailable &&
                host == shownHost && remoteClients == shownRemote && airborne == shownAirborne &&
                kaijuBodyOut == shownKaijuBodyOut && sub == shownTelemetry) return;

            refreshed = true;
            shownActive = active;
            shownBeaten = beaten;
            shownAvailable = available;
            shownHost = host;
            shownRemote = remoteClients;
            shownAirborne = airborne;
            shownKaijuBodyOut = kaijuBodyOut;
            shownTelemetry = sub;

            AvBind.Text(status, out_ ? statusOut : !available ? statusOffline : statusIdle);
            AvBind.Text(record, beaten ? MfdStrings.Extras.DefeatOnFile : MfdStrings.Extras.NoDefeatRecorded);

            bool hasSub = !string.IsNullOrEmpty(sub);
            telemetry.enabled = hasSub;
            if (AvText.Set(telemetry, sub)) Changed();
            ApplyStateColors();

            bool canSummon = host && available && !soloBlocked && !groundedBlocked;
            spawn.Label = !host ? MfdStrings.Extras.HostOnlyLabel
                : !available ? MfdStrings.Extras.ModuleOffline
                : soloBlocked ? MfdStrings.Extras.SoloOnlyLabel
                : groundedBlocked ? MfdStrings.Extras.GetAirborne
                : out_ ? MfdStrings.Extras.SummonAgain
                : active.HasValue ? MfdStrings.Extras.ReplaceActive
                : MfdStrings.Extras.Summon;
            spawn.Interactable = canSummon;
            send.Interactable = host && (out_ || kaijuBodyOut);
        }
    }

    private static int Roll(int slot, int salt) => (int)(((uint)slot * 2654435761u ^ (uint)salt * 40503u) >> 8) & 0xffff;
}
