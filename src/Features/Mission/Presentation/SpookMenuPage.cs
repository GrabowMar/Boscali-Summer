using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

internal static class SpookMenuPage
{
    private static readonly string[] Captions = { "eyes only · four encounters", "it hears your radio", "do not look back", "count your wingmen" };

    private sealed class Theme
    {
        public SpookBoss Boss;
        public string Name, Out, Idle;
        public AvIcon Icon;
        public AvState AccentState;
        public bool MultiplayerOk;
    }

    private static readonly Theme[] Monsters =
    {
        new Theme
        {
            Boss = SpookBoss.Kaiju, Name = "KAIJU", Icon = AvIcon.Activity, Out = "ACTIVE", Idle = "DORMANT",
            AccentState = AvState.Caution, MultiplayerOk = true
        },
        new Theme
        {
            Boss = SpookBoss.FallenAce, Name = "FALLEN ACE", Icon = AvIcon.Plane, Out = "AIRBORNE", Idle = "MISSING",
            AccentState = AvState.Info, MultiplayerOk = false
        },
        new Theme
        {
            Boss = SpookBoss.HellsArmy, Name = SpookMenu.HellTitle, Icon = AvIcon.Flame, Out = "GATE OPEN", Idle = "SEALED",
            AccentState = AvState.Danger, MultiplayerOk = false
        },
        new Theme
        {
            Boss = SpookBoss.Gigafly, Name = "GIGAFLY", Icon = AvIcon.Plane, Out = "BUZZING", Idle = "GROUNDED",
            AccentState = AvState.Ready, MultiplayerOk = false
        }
    };

    public static void Build(int page, AvFlow flow, AvConsole av, SpookConsole console, Func<bool> kaijuAvailable, Func<bool> gigaflyAvailable)
    {
        AvSection section = flow.Section(AvIcon.Skull, "Incident files", Captions[0]);
        float resetArmedUntil = float.NegativeInfinity;
        int shownChain = -1;
        bool shownResetArmed = false;
        int shownBeatenMask = -1;
        Action resetAction = null;
        ContainmentLedgerCard ledgerCard = flow.Add(new ContainmentLedgerCard(flow.Content, () => resetAction?.Invoke()));
        AvControl resetBtn = ledgerCard.ResetButton;

        AvNote briefing = flow.Add(new AvNote(flow.Content, AvTextRole.Prose, emphasize: true));
        HangarToggleRow gigaflyHangar = flow.Add(new HangarToggleRow(
            flow.Content,
            "Gigafly in hangars",
            "Make the Gigafly flyable from airbase hangars",
            () => AircraftCapabilityState.Gigafly.HangarAvailable,
            on =>
            {
                if (!GameAccess.IsServer() || !gigaflyAvailable() || !AircraftCapabilityState.Gigafly.Available) return;
                SpookAudio.Play(SpookAudio.Stamp, .6f);
                AircraftCapabilityState.Gigafly.SetHangarAvailable(on);
                console.Say(on ? "GIGAFLY AVAILABLE IN HANGARS" : "GIGAFLY REMOVED FROM HANGARS", 3f);
            },
            AvIcon.Plane));
        var cards = new EvidenceCard[Monsters.Length];
        Action refreshNow = null;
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
                chain == 4 ? "All four anomalies contained" : chain == 0 ? "No containments recorded" : "Persistent defeat record",
                armed);
            resetBtn.Interactable = chain > 0;
            resetBtn.Label = armed ? "Confirm reset" : "Reset record";
            resetBtn.SetStyle(armed ? AvButtonStyle.Danger : AvButtonStyle.Quiet);
            resetBtn.Help = chain == 0
                ? "No defeats on file."
                : armed
                    ? "Click again within 4 seconds to clear all Spooktober defeat records."
                    : "Clears your persistent Spooktober defeat record (two-click confirm).";
        }

        void LoadDossiersIfVisible()
        {
            if (av.CurrentPage != page) return;
            for (int i = 0; i < cards.Length; i++) cards[i].EnsureDossier();
        }

        float lastSlow = float.NegativeInfinity;
        int whisperedSlot = -1;
        bool shownHangarInit = false, shownHangarInteractable = false, shownHangarOn = false, shownHangarHost = false, shownHangarReady = false;

        void Slow()
        {
            float now = SpookConsole.Clock();
            bool opened = now - lastSlow > 1.5f;
            if (opened && lastSlow > float.NegativeInfinity) SpookAudio.Menu(SpookAudio.File, flow.Content, .7f);
            lastSlow = now;
            int slot = (int)(now / 6f);
            bool creepy = Roll(slot, 1) % 4 == 0;
            section.SetCaption(creepy ? Captions[1 + Roll(slot, 2) % 3] : Captions[0]);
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
            string activeTelemetry = active.HasValue ? ReadActiveTelemetry(active.Value) : null;

            briefing.Set(!host
                ? "Only the host can summon or banish. Kaiju defeats count for every pilot; the other three are solo only."
                : remoteClients
                    ? "Remote pilot connected: KAIJU works in multiplayer; Fallen Ace, Hell's Army and Gigafly are solo only."
                    : "Summon ahead of your aircraft. Kaiju works in MP; the other three are solo only. One encounter at a time.");

            bool gigaReady = gigaflyAvailable() && AircraftCapabilityState.Gigafly.Available;
            bool gigaOn = AircraftCapabilityState.Gigafly.HangarAvailable;
            bool gigaInteractable = host && gigaReady;
            if (!shownHangarInit || gigaInteractable != shownHangarInteractable || gigaOn != shownHangarOn ||
                host != shownHangarHost || gigaReady != shownHangarReady)
            {
                shownHangarInit = true;
                shownHangarInteractable = gigaInteractable;
                shownHangarOn = gigaOn;
                shownHangarHost = host;
                shownHangarReady = gigaReady;
                gigaflyHangar.Interactable = gigaInteractable;
                gigaflyHangar.Help = !host
                    ? "Only the host can change Gigafly hangar availability."
                    : !gigaReady
                        ? "Enable the Gigafly airframe module to offer it in hangars."
                        : "Switch ON to make the Gigafly selectable at airbase hangars; OFF hides it from hangars.";
                gigaflyHangar.Refresh();
            }

            for (int i = 0; i < Monsters.Length; i++)
            {
                Theme theme = Monsters[i];
                bool kaiju = theme.Boss == SpookBoss.Kaiju;
                bool available = kaiju ? kaijuAvailable() : theme.Boss != SpookBoss.Gigafly || gigaflyAvailable();
                cards[i].Refresh(active, progress.Beaten(theme.Boss), available, host, remoteClients, airborne,
                    kaiju && SpookBosses.KaijuBodyOut, active == theme.Boss ? activeTelemetry : null);
            }
        }

        resetAction = () =>
        {
            float now = SpookConsole.Clock();
            SpookProgress progress = SpookStore.Current;
            if (progress.ChainLevel == 0)
            {
                resetArmedUntil = float.NegativeInfinity;
                console.Say("NO DEFEATS ON FILE TO RESET.", 3f);
                return;
            }
            if (now < resetArmedUntil)
            {
                resetArmedUntil = float.NegativeInfinity;
                progress.Reset();
                SpookStore.Save();
                SpookAudio.Play(SpookAudio.Stamp, .7f);
                console.Say("ENCOUNTER RECORD CLEARED (0 / 4).", 3f);
                Slow();
            }
            else
            {
                resetArmedUntil = now + 4f;
                SpookAudio.Play(SpookAudio.File, .6f);
                console.Say("CLICK CONFIRM RESET WITHIN 4 S TO CLEAR RECORD.", 4f);
                SyncRecordHeader(now, progress);
            }
        };

        av.PageChanged += changedPage => { if (changedPage == page) LoadDossiersIfVisible(); };
        refreshNow = Slow;
        Slow();
        flow.Ticker.Add(page, AvTickRate.Slow, Slow);
        console.RegisterMessage(page, flow, menu: true);
        av.Orders(page,
            "Only the host summons. Kaiju works in multiplayer; Fallen Ace, Hell's Army and Gigafly are solo only.",
            "One monster on the field at a time. A new summon banishes the last.",
            "Banishing is not a kill.",
            "If the radio says your name, do not answer. Report it.");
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
            frame.Radius = 4f;
            AvLay.Fill(frame.rectTransform);

            iconBack = AvLay.Framed(Rect, "IconBack", default, Color.clear, Color.clear, 1f);
            iconBack.Radius = 3f;
            icon = AvIcons.Make(iconBack.rectTransform, AvIcon.Skull, IconSize, Color.white);

            title = AvText.Make(Rect, "Title", AvTextRole.Head, "Contained 0 / 4", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(title, false);
            sub = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, "No containments recorded", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(sub, false);

            for (int i = 0; i < pips.Length; i++)
            {
                pips[i] = AvLay.Framed(Rect, "Pip " + i, default, Color.clear, Color.clear, 0f);
                pips[i].Radius = 2f;
            }

            ResetButton = AvControl.Make(Rect, new AvControl.Spec("Reset record", onReset, AvButtonStyle.Quiet));
            ResetButton.SingleLine();
            Restyle();
        }

        public void Set(int nextChain, int nextMask, string subText, bool isArmed)
        {
            chain = nextChain;
            beatenMask = nextMask;
            armed = isArmed;
            AvText.Set(title, "Contained " + chain + " / 4");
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

            RectTransform art = AvLay.Child(Rect, "Dossier");
            dossier = art.gameObject.AddComponent<RawImage>();
            dossier.raycastTarget = false;
            dossier.enabled = false;
            AvBind.Active(dossier, false);

            actionBack = AvLay.Framed(Rect, "LiveActions", default, Color.clear, Color.clear, 1f);
            actionBack.Radius = 4f;

            statusBarFrame = AvLay.Framed(Rect, "StatusBar", default, Color.clear, Color.clear, 1f);
            statusBarFrame.Radius = 3f;

            unavailable = MakeText("AssetUnavailable", AvTextRole.Prose, "", wrap: true);
            unavailable.enabled = false;
            status = MakeText("Status", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineLeft);

            modeBadgeFrame = AvLay.Framed(Rect, "ModeBadge", default, Color.clear, Color.clear, 1f);
            modeBadgeFrame.Radius = 3f;
            modeBadgeText = MakeText("ModeBadgeText", AvTextRole.Micro, theme.MultiplayerOk ? "MP OK" : "SOLO ONLY", TextAlignmentOptions.Center);

            record = MakeText("Record", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
            telemetry = MakeText("Telemetry", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, wrap: true);
            telemetry.enabled = false;

            spawn = AvControl.Make(Rect, new AvControl.Spec("Summon", summon, AvButtonStyle.Primary, theme.Icon));
            send = AvControl.Make(Rect, new AvControl.Spec("Banish", banish, AvButtonStyle.Danger, AvIcon.X));
            send.Help = "Sends this encounter away. Banishing does not record a defeat.";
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
                AvText.Set(unavailable, theme.Name + " · DOSSIER IMAGE UNAVAILABLE");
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
            : width * (2f / 3f);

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
            ImageHeight(width) + Gap + 2f * Pad + UnavailableHeight(width) + StatusBarHeight + 4f + RecordHeight + Gap +
            TelemetryHeight(width) + ButtonHeight(width) + FeedbackHeight(width);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float w = s.W, imageHeight = ImageHeight(w), actionTop = imageHeight + Gap, inner = w - 2f * Pad;
            if (dossier != null) AvLay.Place(dossier.rectTransform, 0f, 0f, w, imageHeight);
            AvLay.Place(actionBack.rectTransform, 0f, actionTop, w, s.H - actionTop);
            float y = actionTop + Pad, missing = UnavailableHeight(w);
            AvLay.Place(unavailable, Pad, y, inner, Mathf.Max(0f, missing - Gap));
            y += missing;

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
            AvLay.Place(feedback, Pad, y + bh + Gap, inner, Mathf.Max(0f, FeedbackHeight(w) - Gap));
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
            AvBind.Text(record, beaten ? "Defeat on file" : "No defeat recorded");

            bool hasSub = !string.IsNullOrEmpty(sub);
            telemetry.enabled = hasSub;
            if (AvText.Set(telemetry, sub)) Changed();
            ApplyStateColors();

            bool canSummon = host && available && !soloBlocked && !groundedBlocked;
            spawn.Label = !host ? "Host only"
                : !available ? "Module offline"
                : soloBlocked ? "Solo only"
                : groundedBlocked ? "Get airborne"
                : out_ ? "Summon again"
                : active.HasValue ? "Replace active"
                : "Summon";
            spawn.Interactable = canSummon;
            spawn.Help = !host ? "Only the host can summon."
                : !available ? (theme.Boss == SpookBoss.Gigafly ? "Enable the Gigafly airframe to summon this encounter." : "Enable the Kaiju module to summon this encounter.")
                : soloBlocked ? "This encounter is solo-only and cannot run while remote pilots are connected."
                : groundedBlocked ? "Spawn into an aircraft before summoning this encounter."
                : active.HasValue ? "Replaces the active monster and starts this encounter ahead of your aircraft."
                : "Summons this encounter ahead of your aircraft.";
            send.Interactable = host && (out_ || kaijuBodyOut);
        }
    }

    private sealed class HangarToggleRow : AvPart
    {
        private const float PadX = 12f, PadY = 10f, IconSize = 18f, PillW = 46f, PillH = 22f, Gap = 10f;
        private readonly AvFrame frame, pill;
        private readonly TMP_Text icon, title, sub, pillText;
        private readonly Func<bool> get;
        private readonly AvHit hit;
        private bool on, hover, pressed, interactable = true;
        private int styledKey = -1, styledGen = -1;
        private string lastHelp;
        private AvHelpTip helpTip;

        public HangarToggleRow(RectTransform parent, string titleText, string subText, Func<bool> get, Action<bool> set, AvIcon glyph)
        {
            this.get = get;
            Rect = AvLay.Child(parent, "Toggle " + titleText);
            frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
            frame.Radius = 4f;
            AvLay.Fill(frame.rectTransform);

            icon = AvIcons.Make(Rect, glyph, IconSize, Color.white);
            title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(title, false);
            sub = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, subText ?? "", TextAlignmentOptions.TopLeft, true);

            pill = AvLay.Framed(Rect, "StatusPill", default, Color.clear, Color.clear, 1f);
            pill.Radius = PillH * 0.5f;
            pillText = AvText.Make(pill.rectTransform, "Text", AvTextRole.Micro, "OFF", TextAlignmentOptions.Center);
            AvText.Fit(pillText, false);

            hit = AvHit.On(frame);
            hit.Hover = h => { hover = h; Restyle(); };
            hit.Press = p => { pressed = p; Restyle(); };
            hit.Click = e =>
            {
                if (e.button != PointerEventData.InputButton.Left || !interactable) return;
                set?.Invoke(!on);
                Refresh();
            };
            Refresh();
        }

        public bool Interactable
        {
            get => interactable;
            set { if (interactable == value) return; interactable = value; hit.Interactable = value; Restyle(); }
        }

        public string Help
        {
            set
            {
                if (lastHelp == value) return;
                lastHelp = value;
                if (helpTip == null) helpTip = AvHelpTip.Attach(frame.gameObject, value, title);
                else helpTip.Text = value;
            }
        }

        public void Refresh()
        {
            bool now = get != null && get();
            if (now != on)
            {
                on = now;
                AvText.Set(pillText, on ? "ON" : "OFF");
            }
            Restyle();
        }

        public override float Measure(float width)
        {
            float tx = PadX + IconSize + Gap;
            float textW = Mathf.Max(80f, width - tx - Gap - PillW - PadX);
            float h = 18f + 2f + AvText.Height(sub, textW);
            return Mathf.Max(52f, h + 2f * PadY);
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float tx = PadX + IconSize + Gap;
            float textW = Mathf.Max(80f, s.W - tx - Gap - PillW - PadX);
            float sh = AvText.Height(sub, textW);
            float contentH = 18f + 2f + sh;
            float top = (s.H - contentH) * 0.5f;
            AvLay.Place(icon.rectTransform, PadX, (s.H - IconSize) * 0.5f, IconSize, IconSize);
            AvLay.Place(title.rectTransform, tx, top, textW, 18f);
            AvLay.Place(sub.rectTransform, tx, top + 20f, textW, sh);
            AvLay.Place(pill.rectTransform, s.W - PadX - PillW, (s.H - PillH) * 0.5f, PillW, PillH);
            AvLay.Fill(pillText.rectTransform);
        }

        public override void Restyle()
        {
            int key = (on ? 1 : 0) | (interactable ? 2 : 0) | (hover ? 4 : 0) | (pressed ? 8 : 0);
            int gen = AvStyleHost.FuiGeneration;
            if (key == styledKey && gen == styledGen) return;
            styledKey = key;
            styledGen = gen;

            Color s0 = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground).WithAlpha(1f);
            Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
            Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
            Color cy = AvInk.Select;
            Color ink = AvInk.Ink;
            Color dim = AvInk.Dim;
            Color muted = AvInk.Muted;

            Color cardFill = !interactable ? s2 : pressed ? s0 : hover ? s3 : s2;
            frame.Paint(cardFill, Color.clear);
            title.color = interactable ? ink : muted;
            sub.color = interactable ? dim : muted;
            icon.color = on && interactable ? cy : muted;

            if (on && interactable)
            {
                Color pillFill = cy.WithAlpha(0.18f);
                Color eff = Color.Lerp(cardFill, pillFill, pillFill.a);
                Color onInk = AvTheme.Unity(AvThemes.Lift(cy.ToRgba(), eff.ToRgba()));
                pill.Paint(pillFill, cy.WithAlpha(0.65f));
                pillText.color = onInk;
            }
            else
            {
                Color offBg = s0;
                Color offEdge = AvStyleHost.FuiColor("frame", AvTheme.Frame).WithAlpha(interactable ? 0.85f : 0.65f);
                Color rawOffInk = interactable ? Color.Lerp(AvInk.Dim, AvInk.Ink, 0.55f) : AvInk.Dim;
                Color offInk = AvTheme.Unity(AvThemes.Lift(rawOffInk.ToRgba(), offBg.ToRgba()));
                pill.Paint(offBg, offEdge);
                pillText.color = offInk;
            }
        }
    }

    private static int Roll(int slot, int salt) => (int)(((uint)slot * 2654435761u ^ (uint)salt * 40503u) >> 8) & 0xffff;
}
