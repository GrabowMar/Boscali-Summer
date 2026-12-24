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

    private static readonly Theme[] AllMonsters =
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
        },
        new Theme
        {
            Boss = SpookBoss.Christmas, FileLabel = MfdStrings.Extras.SantaFile, Name = ChristmasRules.Title, Icon = AvIcon.Star, Out = "ON THE LOOSE", Idle = "ASLEEP",
            AccentState = AvState.Danger, MultiplayerOk = false
        }
    };

    private static readonly Theme[] Monsters = Array.FindAll(AllMonsters, m => m.Boss != SpookBoss.Kaiju || KaijuAssets.Shipped);

    public static void Build(int page, AvFlow flow, AvConsole av, SpookConsole console, Func<bool> kaijuAvailable, Func<bool> gigaflyAvailable)
    {
        flow.Section(AvIcon.Skull, MfdStrings.Extras.IncidentFiles, Monsters.Length + " anomaly dossiers");
        float resetArmedUntil = float.NegativeInfinity;
        int shownChain = -1;
        bool shownResetArmed = false;
        int shownBeatenMask = -1;
        Action resetAction = null;
        ContainmentLedgerCard ledgerCard = flow.Add(new ContainmentLedgerCard(flow.Content, () => resetAction?.Invoke()));
        AvControl resetBtn = ledgerCard.ResetButton;

        var cards = new EvidenceCard[Monsters.Length];
        Action refreshNow = null;

        for (int i = 0; i < Monsters.Length; i++)
        {
            Theme theme = Monsters[i];
            cards[i] = flow.Add(new EvidenceCard(flow.Content, theme,
                () =>
                {
                    SpookAudio.Play(SpookAudio.Stamp);
                    string reply = SpookBosses.Spawn(theme.Boss);
                    console.Say(reply, 6f);
                    refreshNow?.Invoke();
                },
                () =>
                {
                    if (SpookBosses.Active != theme.Boss && !(theme.Boss == SpookBoss.Kaiju && SpookBosses.KaijuBodyOut)) return;
                    SpookAudio.Play(SpookAudio.Stamp, .6f);
                    string reply = SpookBosses.Dismiss();
                    console.Say(reply, 6f);
                    refreshNow?.Invoke();
                }));
        }

        void SyncRecordHeader(float now, SpookProgress progress)
        {
            if (resetArmedUntil > float.NegativeInfinity && now >= resetArmedUntil)
                resetArmedUntil = float.NegativeInfinity;
            // Counts listed encounters only: an old save may hold a kaiju win that this build does not show.
            int chain = 0;
            int beatenMask = 0;
            for (int i = 0; i < Monsters.Length; i++)
                if (progress.Beaten(Monsters[i].Boss)) { beatenMask |= 1 << i; chain++; }
            bool armed = chain > 0 && now < resetArmedUntil;
            if (chain == shownChain && armed == shownResetArmed && beatenMask == shownBeatenMask) return;
            shownChain = chain;
            shownResetArmed = armed;
            shownBeatenMask = beatenMask;
            ledgerCard.Set(chain, beatenMask,
                chain == Monsters.Length ? MfdStrings.Extras.AllAnomaliesContained : chain == 0 ? MfdStrings.Extras.NoContainmentsRecorded : MfdStrings.Extras.PersistentDefeatRecord,
                armed);
            resetBtn.Interactable = chain > 0;
            resetBtn.Label = armed ? MfdStrings.Extras.ConfirmReset : MfdStrings.Extras.ResetRecord;
            resetBtn.SetStyle(armed ? AvButtonStyle.Danger : AvButtonStyle.Quiet);
        }

        void LoadDossiersIfVisible()
        {
            if (av.CurrentPage != page || flow.Content == null || !flow.Content.gameObject.activeInHierarchy) return;
            for (int i = 0; i < cards.Length; i++)
                cards[i].EnsureDossier();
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
            string activeTelemetry = active.HasValue ? ReadActiveTelemetry(active.Value) : null;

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
                console.Say(MfdStrings.Extras.NoDefeatsOnFileToReset, 3f);
                return;
            }
            if (now < resetArmedUntil)
            {
                resetArmedUntil = float.NegativeInfinity;
                progress.Reset();
                SpookStore.Save();
                SpookAudio.Play(SpookAudio.Stamp, .7f);
                console.Say(MfdStrings.Extras.EncounterRecordCleared, 3f);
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
    }

    private static string ReadActiveTelemetry(SpookBoss boss)
    {
        bool ok = boss == SpookBoss.Kaiju ? KaijuDirector.TryReadHud(out string title, out string detail, out _, out _)
            : boss == SpookBoss.HellsArmy ? HellGate.TryReadHud(out title, out detail, out _, out _)
            : boss == SpookBoss.FallenAce ? FallenAce.TryReadHud(out title, out detail, out _, out _)
            : boss == SpookBoss.Christmas ? ChristmasBoss.TryReadHud(out title, out detail, out _, out _)
            : GigaflyBoss.TryReadHud(out title, out detail, out _, out _);
        if (!ok) return null;
        return !string.IsNullOrEmpty(detail) ? detail : title;
    }

    private static Texture2D Dossier(SpookBoss boss)
    {
        string file = boss == SpookBoss.Kaiju ? "kaiju" : boss == SpookBoss.FallenAce ? "ace" : boss == SpookBoss.Gigafly ? "gigafly"
            : boss == SpookBoss.Christmas ? "santa" : "hell";
        Texture2D texture = AssetStore.Texture("BoscaliSummer.Spooktober.Dossiers." + file + ".png",
            mipChain: true, linear: false, maxBytes: 16 << 20);
        if (texture != null) texture.filterMode = FilterMode.Trilinear;
        return texture;
    }

    private sealed class ContainmentLedgerCard : AvPart
    {
        private const float PadX = 12f, PadY = 8f, IconSize = 18f, BtnW = 112f, BtnH = 32f, PipH = 4f, PipGap = 4f;
        private readonly AvFrame frame, iconBack;
        private readonly AvFrame[] pips = new AvFrame[Monsters.Length];
        private readonly TMP_Text icon, title;
        private int chain, beatenMask, styledGen = -1;
        private bool armed;

        public readonly AvControl ResetButton;

        public ContainmentLedgerCard(RectTransform parent, Action onReset)
        {
            Rect = AvLay.Child(parent, "ContainmentLedger");
            frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
            frame.Radius = 0f;
            AvLay.Fill(frame.rectTransform);

            iconBack = AvLay.Framed(Rect, "IconBack", default, Color.clear, Color.clear, 0f);
            iconBack.Radius = 0f;
            icon = AvIcons.Make(iconBack.rectTransform, AvIcon.Skull, IconSize, Color.white);

            title = AvText.Make(Rect, "Title", AvTextRole.Title, MfdStrings.Extras.Contained0, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(title, false);

            for (int i = 0; i < pips.Length; i++)
            {
                pips[i] = AvLay.Framed(Rect, "Pip " + i, default, Color.clear, Color.clear, 0f);
                pips[i].Radius = 0f;
            }

            ResetButton = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Extras.ResetRecord, onReset, AvButtonStyle.Quiet));
            ResetButton.SingleLine();
            AvTip.Set(ResetButton.Rect, "Clear the defeat record for all encounters.");
            Restyle();
        }

        public void Set(int nextChain, int nextMask, string subText, bool isArmed)
        {
            chain = nextChain;
            beatenMask = nextMask;
            armed = isArmed;
            AvText.Set(title, MfdStrings.Extras.Contained(chain));
            AvTip.Set(Rect, subText);
            styledGen = -1;
            Restyle();
        }

        public override float Measure(float width) => PadY * 2f + BtnH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float box = 36f;
            AvLay.Place(iconBack.rectTransform, PadX, (s.H - box) * 0.5f, box, box);
            AvLay.Fill(icon.rectTransform);

            float tx = PadX + box + 10f;
            float btnW = Mathf.Min(BtnW, s.W * 0.32f);
            float tw = Mathf.Max(60f, s.W - tx - btnW - PadX - 10f);
            AvLay.Place(title.rectTransform, tx, PadY, tw, 18f);

            float pipY = PadY + 24f;
            float pipW = AvFlowMath.ColumnWidth(tw, pips.Length, PipGap);
            for (int i = 0; i < pips.Length; i++)
                AvLay.Place(pips[i].rectTransform, tx + i * (pipW + PipGap), pipY, pipW, PipH);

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
            Color accent = armed ? AvInk.State(AvState.Danger)
                : chain == Monsters.Length ? AvInk.State(AvState.Ready)
                : chain > 0 ? AvInk.Select : AvInk.State(AvState.Info);

            frame.Paint(s2, Color.clear);
            iconBack.Paint(s0, Color.clear);
            iconBack.SetBottomBar(2f, accent);
            icon.color = accent;
            title.color = AvInk.Ink;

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
        private const float Pad = 8f, Gap = 6f, StatusBarHeight = 24f, SealHeight = 22f, BadgeWidth = 78f, BadgeHeight = 18f, ThumbMaxWidth = 148f, FallbackThumbHeight = 94f;
        private readonly Theme theme;
        private readonly RawImage dossier;
        private readonly AvFrame actionBack, statusBarFrame, modeBadgeFrame, artFrame, sealFrame;
        private readonly TMP_Text status, modeBadgeText, sealIcon, record, telemetry, unavailable;
        private readonly AvControl spawn, send;
        private readonly string statusOut, statusOffline, statusIdle;
        private bool dossierLoaded, refreshed;
        private SpookBoss? shownActive;
        private bool shownBeaten, shownAvailable, shownHost, shownRemote, shownAirborne, shownKaijuBodyOut, shownSealed;
        private string shownTelemetry;
        private int styledGen = -1;

        public EvidenceCard(RectTransform parent, Theme theme, Action summon, Action banish)
        {
            this.theme = theme;
            statusOut = theme.Name + " · " + theme.Out;
            statusOffline = theme.Name + " · MODULE OFFLINE";
            statusIdle = theme.Name + " · " + theme.Idle;
            Rect = AvLay.Child(parent, "Evidence " + theme.Name);

            actionBack = AvLay.Framed(Rect, "LiveActions", default, Color.clear, Color.clear, 0f);
            actionBack.Radius = 0f;

            artFrame = AvLay.Framed(Rect, "ArtFrame", default, Color.clear, Color.clear, 1f);
            artFrame.Radius = 0f;
            artFrame.Recessed = true;

            RectTransform art = AvLay.Child(Rect, "Dossier");
            dossier = art.gameObject.AddComponent<RawImage>();
            dossier.raycastTarget = false;
            dossier.enabled = false;
            AvBind.Active(dossier, false);

            statusBarFrame = AvLay.Framed(Rect, "StatusBar", default, Color.clear, Color.clear, 0f);
            statusBarFrame.Radius = 0f;

            unavailable = MakeText("AssetUnavailable", AvTextRole.ProseSmall, "", TextAlignmentOptions.Center, wrap: true);
            unavailable.enabled = false;
            status = MakeText("Status", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);

            modeBadgeFrame = AvLay.Framed(Rect, "ModeBadge", default, Color.clear, Color.clear, 0f);
            modeBadgeFrame.Radius = 0f;
            modeBadgeText = MakeText("ModeBadgeText", AvTextRole.Label, theme.MultiplayerOk ? MfdStrings.Extras.MpOk : MfdStrings.Extras.SoloOnly, TextAlignmentOptions.Center);

            sealFrame = AvLay.Framed(Rect, "DefeatSeal", default, Color.clear, Color.clear, 0f);
            sealFrame.Radius = 0f;
            sealIcon = AvIcons.Make(Rect, AvIcon.Circle, 13f, Color.white);
            record = MakeText("Record", AvTextRole.Label, "", TextAlignmentOptions.MidlineLeft);

            telemetry = MakeText("Telemetry", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, wrap: true);
            telemetry.enabled = false;

            spawn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Extras.Summon, summon, AvButtonStyle.Primary, theme.Icon));
            spawn.SingleLine();
            send = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Extras.Banish, banish, AvButtonStyle.Danger, AvIcon.X));
            send.SingleLine();
            AvTip.Set(artFrame.rectTransform, theme.FileLabel + " reconnaissance dossier.");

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
            if (!wrap) AvText.Fit(t, false);
            t.raycastTarget = false;
            return t;
        }

        private static float InnerWidth(float width) => Mathf.Max(1f, width - 2f * Pad);
        private static float ThumbWidth(float inner) => Mathf.Min(ThumbMaxWidth, inner * 0.38f);

        private float ThumbHeight(float thumbW) => dossier != null && dossier.texture != null
            ? Mathf.Clamp(thumbW * dossier.texture.height / Mathf.Max(1f, dossier.texture.width), 72f, 128f)
            : FallbackThumbHeight;

        private float TelemetryHeight(float rightW) => !telemetry.enabled || string.IsNullOrEmpty(telemetry.text)
            ? 0f
            : AvText.Height(telemetry, rightW) + Gap;

        private float ButtonHeight(float rightW)
        {
            float w = (rightW - Gap) * .5f;
            return Mathf.Max(32f, Mathf.Max(spawn.PreferredHeight(w), send.PreferredHeight(w)));
        }

        public override float Measure(float width)
        {
            float inner = InnerWidth(width);
            float thumbW = ThumbWidth(inner);
            float thumbH = ThumbHeight(thumbW);
            float rightW = Mathf.Max(1f, inner - thumbW - Gap);
            float rightH = SealHeight + Gap + TelemetryHeight(rightW) + ButtonHeight(rightW);
            return 2f * Pad + StatusBarHeight + 6f + Mathf.Max(thumbH, rightH);
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float w = s.W, inner = InnerWidth(w), y = Pad;
            AvLay.Place(actionBack.rectTransform, 0f, 0f, w, s.H);

            AvLay.Place(statusBarFrame.rectTransform, Pad, y, inner, StatusBarHeight);
            float statusWidth = Mathf.Max(40f, inner - BadgeWidth - 20f);
            AvLay.Place(status, Pad + 10f, y, statusWidth, StatusBarHeight);
            float badgeX = Pad + inner - BadgeWidth - 6f;
            float badgeY = y + (StatusBarHeight - BadgeHeight) * .5f;
            AvLay.Place(modeBadgeFrame.rectTransform, badgeX, badgeY, BadgeWidth, BadgeHeight);
            AvLay.Place(modeBadgeText, badgeX, badgeY, BadgeWidth, BadgeHeight);
            y += StatusBarHeight + 6f;

            float thumbW = ThumbWidth(inner);
            float thumbH = ThumbHeight(thumbW);
            float rightX = Pad + thumbW + Gap;
            float rightW = Mathf.Max(1f, inner - thumbW - Gap);
            float teleH = TelemetryHeight(rightW);
            float bh = ButtonHeight(rightW);
            float bodyH = Mathf.Max(thumbH, SealHeight + Gap + teleH + bh);

            AvLay.Place(artFrame.rectTransform, Pad, y, thumbW, thumbH);
            AvLay.Place(dossier.rectTransform, Pad + 1f, y + 1f, Mathf.Max(1f, thumbW - 2f), Mathf.Max(1f, thumbH - 2f));
            AvLay.Place(unavailable, Pad + 6f, y + 6f, Mathf.Max(1f, thumbW - 12f), Mathf.Max(1f, thumbH - 12f));

            AvLay.Place(sealFrame.rectTransform, rightX, y, rightW, SealHeight);
            AvLay.Place(sealIcon.rectTransform, rightX + 7f, y + (SealHeight - 13f) * .5f, 13f, 13f);
            AvLay.Place(record, rightX + 25f, y, Mathf.Max(1f, rightW - 31f), SealHeight);

            if (teleH > 0f)
                AvLay.Place(telemetry, rightX, y + SealHeight + Gap, rightW, Mathf.Max(0f, teleH - Gap));

            float btnY = y + bodyH - bh;
            float bw = (rightW - Gap) * .5f;
            AvLay.Place(spawn.Rect, rightX, btnY, bw, bh);
            AvLay.Place(send.Rect, rightX + bw + Gap, btnY, bw, bh);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen != styledGen)
            {
                styledGen = gen;
                Color s0 = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
                Color s1 = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
                Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
                actionBack.Paint(s1, Color.clear);
                statusBarFrame.Paint(s2, Color.clear);
                artFrame.Paint(s0, AvInk.Hairline.WithAlpha(.55f));
                Color badgeInk = theme.MultiplayerOk ? AvInk.State(AvState.Ready) : AvInk.Dim;
                modeBadgeFrame.Paint(Color.Lerp(s2, badgeInk, .14f), Color.clear);
                AvBind.Color(modeBadgeText, badgeInk);
                AvBind.Color(unavailable, AvInk.Dim);
            }
            ApplyStateColors();
            spawn.Restyle();
            send.Restyle();
        }

        private void ApplyStateColors()
        {
            bool out_ = shownActive == theme.Boss;
            Color s0 = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
            Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
            Color accent = AvInk.State(theme.AccentState);
            Color barCol = out_ ? AvInk.State(AvState.Caution) : shownAvailable ? AvInk.Select : AvInk.Muted;
            statusBarFrame.SetLeftBar(3f, barCol);
            AvBind.Color(status, !out_ && shownAvailable ? AvInk.Ink : barCol);

            Color sealCol = shownBeaten ? AvInk.State(AvState.Ready) : AvInk.Muted;
            sealFrame.Paint(shownBeaten ? Color.Lerp(s2, sealCol, .16f) : s0, Color.clear);
            sealFrame.SetLeftBar(shownBeaten ? 3f : 2f, sealCol);
            AvIcons.Set(sealIcon, shownBeaten ? AvIcon.CircleCheck : AvIcon.Circle, 13f);
            AvBind.Color(sealIcon, shownBeaten ? sealCol : AvInk.Dim);
            AvBind.Color(record, shownBeaten ? sealCol : AvInk.Dim);

            AvBind.Color(telemetry, out_ ? accent : AvInk.Dim);
        }

        public void Refresh(SpookBoss? active, bool beaten, bool available, bool host, bool remoteClients, bool airborne,
            bool kaijuBodyOut, string liveTelemetry)
        {
            bool out_ = active == theme.Boss;
            bool soloBlocked = !theme.MultiplayerOk && remoteClients;
            bool groundedBlocked = !theme.MultiplayerOk && !airborne;
            bool sealedInHell = HellDimension.Inside;

            string blocked = sealedInHell ? HellGate.SealedMessage
                : !host ? "Only the session host can summon."
                : !available ? (theme.Boss == SpookBoss.Gigafly ? "Module offline · enable Gigafly airframe." : "Module offline · enable Kaiju module.")
                : soloBlocked ? "Unavailable with remote pilots connected."
                : groundedBlocked ? "Enter an aircraft first."
                : null;

            if (refreshed && active == shownActive && beaten == shownBeaten && available == shownAvailable &&
                host == shownHost && remoteClients == shownRemote && airborne == shownAirborne &&
                kaijuBodyOut == shownKaijuBodyOut && sealedInHell == shownSealed && liveTelemetry == shownTelemetry) return;

            refreshed = true;
            shownActive = active;
            shownBeaten = beaten;
            shownAvailable = available;
            shownHost = host;
            shownRemote = remoteClients;
            shownAirborne = airborne;
            shownKaijuBodyOut = kaijuBodyOut;
            shownSealed = sealedInHell;
            shownTelemetry = liveTelemetry;

            AvBind.Text(status, out_ && !sealedInHell ? statusOut : !available ? statusOffline : statusIdle);
            AvBind.Text(record, beaten ? "CONTAINED · DEFEAT ON FILE" : "UNCONTAINED · NO DEFEAT");

            bool hasTelemetry = out_ && !string.IsNullOrEmpty(liveTelemetry);
            telemetry.enabled = hasTelemetry;
            if (AvText.Set(telemetry, hasTelemetry ? liveTelemetry : "")) Changed();
            ApplyStateColors();

            bool canSummon = blocked == null;
            AvTip.Set(spawn.Rect, !canSummon ? blocked
                : active.HasValue ? "Replace the active encounter with " + theme.Name + "."
                : "Start the " + theme.Name + " encounter.");
            spawn.Label = sealedInHell ? "SEALED"
                : !host ? MfdStrings.Extras.HostOnlyLabel
                : !available ? MfdStrings.Extras.ModuleOffline
                : soloBlocked ? MfdStrings.Extras.SoloOnlyLabel
                : groundedBlocked ? MfdStrings.Extras.GetAirborne
                : out_ ? MfdStrings.Extras.SummonAgain
                : active.HasValue ? MfdStrings.Extras.ReplaceActive
                : MfdStrings.Extras.Summon;
            spawn.Interactable = canSummon;
            AvTip.Set(send.Rect, sealedInHell ? HellGate.SealedMessage : "End the encounter without recording a defeat.");
            send.Interactable = !sealedInHell && host && (out_ || kaijuBodyOut);
        }
    }

    private static int Roll(int slot, int salt) => (int)(((uint)slot * 2654435761u ^ (uint)salt * 40503u) >> 8) & 0xffff;
}
