using System;
using TMPro;
using UnityEngine;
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
    private static readonly string[] Captions = { "EYES ONLY · FOUR ENCOUNTERS", "IT HEARS YOUR RADIO", "DO NOT LOOK BACK", "COUNT YOUR WINGMEN" };

    private sealed class Theme
    {
        public SpookBoss Boss;
        public string Name, Out, Idle;
        public AvIcon Icon;
        public Color Accent;
        public bool MultiplayerOk;
    }

    private static readonly Theme[] Monsters =
    {
        new Theme
        {
            Boss = SpookBoss.Kaiju, Name = "KAIJU", Icon = AvIcon.Activity, Out = "ACTIVE", Idle = "DORMANT",
            Accent = new Color32(224, 186, 108, 255), MultiplayerOk = true
        },
        new Theme
        {
            Boss = SpookBoss.FallenAce, Name = "FALLEN ACE", Icon = AvIcon.Plane, Out = "AIRBORNE", Idle = "MISSING",
            Accent = new Color32(137, 205, 226, 255), MultiplayerOk = false
        },
        new Theme
        {
            Boss = SpookBoss.HellsArmy, Name = SpookMenu.HellTitle, Icon = AvIcon.Flame, Out = "GATE OPEN", Idle = "SEALED",
            Accent = new Color32(246, 153, 111, 255), MultiplayerOk = false
        },
        new Theme
        {
            Boss = SpookBoss.Gigafly, Name = "GIGAFLY", Icon = AvIcon.Plane, Out = "BUZZING", Idle = "GROUNDED",
            Accent = new Color32(196, 202, 208, 255), MultiplayerOk = false
        }
    };

    public static void Build(int page, AvFlow flow, AvConsole av, SpookConsole console, Func<bool> kaijuAvailable, Func<bool> gigaflyAvailable)
    {
        AvCard containmentCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "INCIDENT CONTAINMENT"));
        AvFlow cf = containmentCard.Flow;
        AvSection section = cf.Section(AvIcon.Skull, "INCIDENT FILES", Captions[0]);
        AvRow recordRow = cf.Add(new AvRow(cf.Content));
        float resetArmedUntil = float.NegativeInfinity;
        int shownChain = -1;
        bool shownResetArmed = false;
        AvControl resetBtn = null;

        AvNote briefing = cf.Add(new AvNote(cf.Content, AvTextRole.Prose, emphasize: true));
        AvCellGrid switches = cf.Grid(1);
        AvCell gigaflyHangar = switches.Toggle(
            "GIGAFLY IN HANGARS",
            "Make the Gigafly flyable from airbase hangars",
            () => AircraftCapabilityState.Gigafly.HangarAvailable,
            on =>
            {
                if (!GameAccess.IsServer() || !gigaflyAvailable() || !AircraftCapabilityState.Gigafly.Available) return;
                SpookAudio.Play(SpookAudio.Stamp, .6f);
                AircraftCapabilityState.Gigafly.SetHangarAvailable(on);
                console.Say(on ? "GIGAFLY AVAILABLE IN HANGARS" : "GIGAFLY REMOVED FROM HANGARS", 3f);
            },
            AvIcon.Plane);
        console.RegisterMessage(page, cf, menu: true);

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
            bool armed = chain > 0 && now < resetArmedUntil;
            if (chain == shownChain && armed == shownResetArmed) return;
            shownChain = chain;
            shownResetArmed = armed;
            recordRow.Set(
                "CONTAINED " + chain + " / 4",
                chain == 4 ? "ALL FOUR ANOMALIES CONTAINED" : chain == 0 ? "NO CONTAINMENTS RECORDED" : "PERSISTENT DEFEAT RECORD",
                "",
                chain == 4 ? AvState.Ready : AvState.Info);
            resetBtn.Interactable = chain > 0;
            resetBtn.Label = armed ? "CONFIRM RESET" : "RESET RECORD";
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

        resetBtn = recordRow.AddTrailing(new AvControl.Spec("RESET RECORD", () =>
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
        }, AvButtonStyle.Quiet));

        av.PageChanged += changedPage => { if (changedPage == page) LoadDossiersIfVisible(); };
        refreshNow = Slow;
        Slow();
        flow.Ticker.Add(page, AvTickRate.Slow, Slow);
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

    private sealed class EvidenceCard : AvPart
    {
        private const float Pad = 12f, Gap = 8f, StatusHeight = 22f, RecordHeight = 18f, BadgeWidth = 86f, BadgeHeight = 20f;
        private readonly Theme theme;
        private readonly RawImage dossier;
        private readonly AvFrame actionBack;
        private readonly AvFrame modeBadgeFrame;
        private readonly TMP_Text status, modeBadgeText, record, telemetry, feedback, unavailable;
        private readonly AvControl spawn, send;
        private readonly string statusOut, statusOffline, statusIdle;
        private float feedbackUntil;
        private bool dossierLoaded, refreshed;
        private SpookBoss? shownActive;
        private bool shownBeaten, shownAvailable, shownHost, shownRemote, shownAirborne, shownKaijuBodyOut;
        private string shownTelemetry;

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

            actionBack = AvFrame.Add(Rect, "LiveActions", AvChamfer.Diagonal(6f));
            actionBack.Bracket = 6f;
            actionBack.Stroke = 1f;
            unavailable = Text("AssetUnavailable", AvTextRole.Prose, "", AvInk.Dim, 13f, wrap: true);
            unavailable.enabled = false;
            status = Text("Status", AvTextRole.DataStrong, "", theme.Accent, 13f, TextAlignmentOptions.MidlineLeft);

            modeBadgeFrame = AvLay.Framed(Rect, "ModeBadge", AvChamfer.Diagonal(3f), Color.clear, Color.clear);
            modeBadgeText = Text("ModeBadgeText", AvTextRole.Micro, theme.MultiplayerOk ? "MP OK" : "SOLO ONLY",
                AvInk.Ink, AvTypeScale.Floor, TextAlignmentOptions.Center);
            AvText.Fit(modeBadgeText, false);

            record = Text("Record", AvTextRole.Data, "", AvInk.Dim, AvTypeScale.Floor, TextAlignmentOptions.MidlineLeft);
            telemetry = Text("Telemetry", AvTextRole.ProseSmall, "", AvInk.Dim, 12f, TextAlignmentOptions.TopLeft, wrap: true);
            telemetry.enabled = false;

            spawn = AvControl.Make(Rect, new AvControl.Spec("SUMMON", summon, AvButtonStyle.Primary, theme.Icon));
            spawn.Accent = theme.Accent;
            send = AvControl.Make(Rect, new AvControl.Spec("BANISH", banish, AvButtonStyle.Quiet, AvIcon.X));
            send.Accent = theme.Accent;
            send.Help = "Sends this encounter away. Banishing does not record a defeat.";
            feedback = Text("Feedback", AvTextRole.Prose, "", theme.Accent, 13f, wrap: true);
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

        private TMP_Text Text(string name, AvTextRole role, string text, Color color, float size,
            TextAlignmentOptions align = TextAlignmentOptions.TopLeft, bool wrap = false)
        {
            TMP_Text t = AvText.Make(Rect, name, role, text, align, wrap);
            t.fontSize = Mathf.Max(AvTypeScale.Floor, size);
            t.color = color;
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
            return Mathf.Max(38f, Mathf.Max(spawn.PreferredHeight(w), send.PreferredHeight(w)));
        }

        private float FeedbackHeight(float width) => string.IsNullOrEmpty(feedback.text)
            ? 0f
            : Gap + AvText.Height(feedback, width - 2f * Pad);

        public override float Measure(float width) =>
            ImageHeight(width) + Gap + 2f * Pad + UnavailableHeight(width) + StatusHeight + 2f + RecordHeight + Gap +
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

            float statusWidth = Mathf.Max(40f, inner - BadgeWidth - Gap);
            AvLay.Place(status, Pad, y, statusWidth, StatusHeight);
            AvLay.Place(modeBadgeFrame.rectTransform, Pad + inner - BadgeWidth, y + (StatusHeight - BadgeHeight) * .5f, BadgeWidth, BadgeHeight);
            AvLay.Place(modeBadgeText, Pad + inner - BadgeWidth, y + (StatusHeight - BadgeHeight) * .5f, BadgeWidth, BadgeHeight);
            y += StatusHeight + 2f;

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
            Color surface = AvStyleHost.FuiFill("card", AvTheme.Surface);
            Color border = AvStyleHost.FuiBorder("card", AvTheme.Hairline);
            actionBack.Paint(surface, border);
            Color bracket = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
            if (actionBack.BracketColor != bracket)
            {
                actionBack.BracketColor = bracket;
                actionBack.SetVerticesDirty();
            }

            Color badgeInk = AvInk.State(theme.MultiplayerOk ? AvState.Ready : AvState.Caution);
            Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground);
            modeBadgeFrame.Paint(Color.Lerp(ground, badgeInk, 0.16f).WithAlpha(0.95f), badgeInk);
            modeBadgeText.color = AvInk.Ink;

            unavailable.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            feedback.color = AvInk.Ink;
            ApplyStateColors();
            spawn.Restyle();
            send.Restyle();
        }

        public void Say(string reply)
        {
            AvText.Set(feedback, reply);
            feedbackUntil = SpookConsole.Clock() + 6f;
            Changed();
        }

        private void ApplyStateColors()
        {
            Color dim = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            bool out_ = shownActive == theme.Boss;
            AvBind.Color(status, out_ ? AvInk.State(AvState.Caution) : shownAvailable ? AvInk.Ink : dim);
            AvBind.Color(record, shownBeaten ? AvInk.State(AvState.Ready) : dim);
            AvBind.Color(telemetry, out_ ? AvInk.State(AvState.Caution) : dim);
        }

        public void Refresh(SpookBoss? active, bool beaten, bool available, bool host, bool remoteClients, bool airborne,
            bool kaijuBodyOut, string liveTelemetry)
        {
            if (SpookConsole.Clock() >= feedbackUntil && AvText.Set(feedback, "")) Changed();

            bool out_ = active == theme.Boss;
            bool soloBlocked = !theme.MultiplayerOk && remoteClients;
            bool groundedBlocked = !theme.MultiplayerOk && !airborne;

            string sub = out_ && !string.IsNullOrEmpty(liveTelemetry) ? liveTelemetry
                : !host ? "HOST ONLY · Only the session host can summon."
                : !available ? (theme.Boss == SpookBoss.Gigafly ? "MODULE OFFLINE · Enable Gigafly airframe." : "MODULE OFFLINE · Enable Kaiju module.")
                : soloBlocked ? "SOLO ONLY · Unavailable with remote pilots connected."
                : groundedBlocked ? "GET AIRBORNE · Spawn into an aircraft first."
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
            AvBind.Text(record, beaten ? "DEFEAT ON FILE" : "NO DEFEAT RECORDED");

            bool hasSub = !string.IsNullOrEmpty(sub);
            telemetry.enabled = hasSub;
            if (AvText.Set(telemetry, sub)) Changed();
            ApplyStateColors();

            bool canSummon = host && available && !soloBlocked && !groundedBlocked;
            spawn.Label = !host ? "HOST ONLY"
                : !available ? "MODULE OFFLINE"
                : soloBlocked ? "SOLO ONLY"
                : groundedBlocked ? "GET AIRBORNE"
                : out_ ? "SUMMON AGAIN"
                : active.HasValue ? "REPLACE ACTIVE"
                : "SUMMON";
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

    private static int Roll(int slot, int salt) => (int)(((uint)slot * 2654435761u ^ (uint)salt * 40503u) >> 8) & 0xffff;
}
