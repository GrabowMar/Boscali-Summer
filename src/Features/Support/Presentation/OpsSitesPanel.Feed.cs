using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Sprites;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Presentation;

/// <summary>
/// The part of the OPS page that shows the live satellite camera on the SPACE tab: link optics, zoom, infrared and night
/// views, lock on a contact, and the MOVE SAT button.
/// </summary>
internal sealed partial class OpsSitesPanel
{
    private const float FeedIntervalS = 1f / 12f;

    private OpsBadgeRow feedHeader;
    private AvControl moveSatButton;
    private AvControl linkButton;
    private AvButtons feedControls;
    private SatelliteFeed feed;
    private int linkedSatellite;
    private int feedZoom = 1;
    private byte linkedSide;
    private FeedLook feedLook = FeedLook.Eo;
    private bool feedExpanded;
    /// <summary>Start of the convoy lock the pilot has taken the optics away from.</summary>
    private float releasedLock = -1f;
    private float nextFeedSample;

    private bool FeedLinked => linkedSatellite != 0 && linkedSide == WarState.LocalSide;

    private void ComposeFeed(AvFlow page)
    {
        feedHeader = page.Add(new OpsBadgeRow(page.Content, leadingIcon: AvIcon.Camera, showBottomRule: false) { WordsAtLeast = 320f });
        moveSatButton = feedHeader.AddTrailing(new AvControl.Spec(MfdStrings.OpsPanel.MoveSat, OnMoveSatButton, AvButtonStyle.Default, AvIcon.CurrentLocation));
        linkButton = feedHeader.AddTrailing(new AvControl.Spec(MfdStrings.OpsPanel.LinkOptics, ToggleFeed, AvButtonStyle.Primary, AvIcon.Link));
        feed = page.Add(new SatelliteFeed(page.Content, OnFeedLeftClick, OnFeedRightClick));
        feed.SetExpanded(feedExpanded);
        feedControls = page.Buttons(
            new AvControl.Spec(MfdStrings.OpsPanel.EoDay, CycleFeedLook, icon: AvIcon.Eye),
            new AvControl.Spec("1x", CycleFeedZoom, icon: AvIcon.Focus2),
            new AvControl.Spec(MfdStrings.OpsPanel.Nadir, OnFeedCenterOrCycle, icon: AvIcon.Crosshair),
            new AvControl.Spec(MfdStrings.OpsPanel.Expand, ToggleFeedExpand, icon: AvIcon.Maximize));
        CloseFeed();
    }

    private bool HasOpticsTier2()
    {
        if (SupportFrontState.OpsWithoutFob) return true;
        return hasOwnBase && Authority.Clears(WarOpsFamily.Space, 2) &&
            TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) && pad.Alive && pad.Tier >= 2 &&
            pad.Phase != WarOpsSiteView.PhaseMoving;
    }

    private bool CanLink(out WarOpsSiteView sat)
    {
        if (!TryBestSite(WarOpsSiteKind.Satellite, out sat) || !WarState.Available || !sat.Alive || sat.Side != WarState.LocalSide)
            return false;
        if (OpsService.HasSpaceDenial(WarState.Snapshot.Effects, sat.Side, WarState.GameTime))
            return false;
        if (SupportFrontState.OpsWithoutFob)
            return true;
        return hasOwnBase && Authority.Clears(WarOpsFamily.Space, 1) &&
            TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) && pad.Alive && pad.Tier >= 1 &&
            pad.Phase != WarOpsSiteView.PhaseMoving;
    }

    private bool CanRepositionSat(in Ctx c, out string blockReason)
    {
        blockReason = null;
        if (c.Side == 0 || !WarState.Available) { blockReason = MfdStrings.OpsPanel.NoFaction; return false; }
        if (c.SpaceDenied) { blockReason = MfdStrings.OpsPanel.SpaceDenied; return false; }
        OpsService svc = OpsService.Active;
        if (svc == null || !svc.TryGetSatelliteSnapshot(c.Side, c.GameTime, out SupportSatSnapshot snap) || !snap.Alive)
        {
            blockReason = MfdStrings.OpsPanel.NoSatOnStation;
            return false;
        }
        if (snap.Burning) { blockReason = MfdStrings.OpsPanel.BurnInProgress; return false; }
        if (HasFallingRodOnSide(c.Side, c.GameTime)) { blockReason = MfdStrings.OpsPanel.RodDescending; return false; }
        if (!c.NoFob)
        {
            if (!hasOwnBase) { blockReason = MfdStrings.OpsPanel.FobRequiredShort; return false; }
            if (ownBase.Moving) { blockReason = MfdStrings.OpsPanel.FobOnTheMove; return false; }
            if (ownBase.Doctrine.Space < 1) { blockReason = MfdStrings.OpsPanel.SpaceL1Required; return false; }
            if (snap.BurnCooldownRemainingS > 0f)
            {
                blockReason = MfdStrings.OpsPanel.ThrustersCooling(Clock(snap.BurnCooldownRemainingS));
                return false;
            }
            float burnCost = SatRepositionCost(c.Side, c.NoFob);
            if (!c.CanAffordOp(burnCost))
            {
                blockReason = MfdStrings.Operations.NeedOp(
                    OpsEconomy.FormatOp(burnCost),
                    OpsEconomy.FormatOp(Mathf.Floor(c.OpBalance)));
                return false;
            }
        }
        return true;
    }

    private static bool HasFallingRodOnSide(byte side, float gameTime)
    {
        var sites = WarState.OpsSites;
        if (sites == null) return false;
        for (int i = 0; i < sites.Count; i++)
        {
            WarOpsSiteView s = sites[i];
            if (s.Side == side && s.Alive && s.ActiveAction == WarOpsActionId.TungstenRod &&
                s.Stage == 1 && gameTime < s.ActiveFrom + OpsOrders.DropSeconds)
                return true;
        }
        return false;
    }

    private void ToggleFeed()
    {
        CancelArmedAndPick(false);
        if (FeedLinked) CloseFeed();
        else if (CanLink(out WarOpsSiteView sat))
        {
            linkedSide = sat.Side;
            linkedSatellite = sat.Id;
            feedZoom = 1;
            feedLook = FeedLook.Eo;
            if (feed != null) feed.ResetGimbal();
            nextFeedSample = 0f;
            AvUiSound.Play(AvUiCue.Engage);
        }
        Refresh();
    }

    private void CloseFeed()
    {
        linkedSatellite = linkedSide = 0;
        feedZoom = 1;
        feedLook = FeedLook.Eo;
        if (feed != null && feed.Rect != null)
        {
            feed.Disconnect();
            feed.SetShown(false);
        }
        if (feedControls != null) feedControls.SetShown(false);
    }

    private void CycleFeedLook()
    {
        if (!FeedLinked) return;
        bool tier2 = HasOpticsTier2();
        if (!tier2)
        {
            feedLook = FeedLook.Eo;
            AvUiSound.Play(AvUiCue.Caution);
            if (HudBus.Bound) HudBus.Notice("support", HudTone.Info, MfdStrings.OpsPanel.FlirUnlockNote, null);
            return;
        }
        feedLook = feedLook == FeedLook.Eo ? FeedLook.WhiteHot : feedLook == FeedLook.WhiteHot ? FeedLook.Nvg : FeedLook.Eo;
        AvUiSound.Play(AvUiCue.Press);
        nextFeedSample = 0f;
        Refresh();
    }

    private void CycleFeedZoom()
    {
        if (!FeedLinked) return;
        int maxZoom = HasOpticsTier2() ? 8 : 4;
        feedZoom = feedZoom >= maxZoom ? 1 : feedZoom * 2;
        AvUiSound.Play(AvUiCue.Press);
        nextFeedSample = 0f;
        Refresh();
    }

    private void OnFeedCenterOrCycle()
    {
        if (!FeedLinked || feed == null) return;
        ReleaseLock();
        if (feed.IsSlewedOrLocked)
            feed.SnapToNadir();
        else if (HasOpticsTier2() && feed.ContactCount > 0)
            feed.CycleLockContact();
        else
            feed.SnapToNadir();
        AvUiSound.Play(AvUiCue.Press);
        nextFeedSample = 0f;
        Refresh();
    }

    private void ToggleFeedExpand()
    {
        feedExpanded = !feedExpanded;
        if (feed != null) feed.SetExpanded(feedExpanded);
        AvUiSound.Play(AvUiCue.Press);
        if (Console != null) Console.Page(TabSpace).Relayout();
        nextFeedSample = 0f;
        Refresh();
    }

    private void OnFeedLeftClick(float x, float z, UnitMapIcon hitContact)
    {
        if (!FeedLinked || feed == null) return;
        ReleaseLock();
        if (hitContact != null && HasOpticsTier2())
        {
            feed.LockContact(hitContact);
            AvUiSound.Play(AvUiCue.Press);
            nextFeedSample = 0f;
            return;
        }
        feed.SlewTo(x, z);
        AvUiSound.Play(AvUiCue.Press);
        nextFeedSample = 0f;
    }

    /// <summary>GMTI LOCK: the optics ride along with the convoy, until the pilot looks elsewhere.</summary>
    private static bool FollowsConvoy(in WarOpsSiteView sat) =>
        sat.ActiveAction == WarOpsActionId.MoverTracking && sat.Mode == 1 && sat.ActiveUntil > WarState.GameTime;

    private void ReleaseLock()
    {
        if (TryBestSite(WarOpsSiteKind.Satellite, out WarOpsSiteView sat) && FollowsConvoy(in sat)) releasedLock = sat.ActiveFrom;
    }

    private void OnFeedRightClick(float x, float z)
    {
        if (!FeedLinked) return;
        if (!armed || !OpsDefinitions.TryGetAction(armedId, out OpsActionDef def) || def.Family != WarOpsFamily.Space || armedId == WarOpsActionId.AsatLaunch)
            return;
        int zoneId = TryFindNearestZone(x, z, out WarZoneView zone) ? zone.Id : 0;
        Execute(armedId, zoneId, x, z);
    }

    private void BindFeed(in Ctx c)
    {
        bool ready = CanLink(out WarOpsSiteView sat);
        if (linkedSatellite != 0 && (!ready || !FeedLinked || sat.Id != linkedSatellite)) CloseFeed();
        bool linked = FeedLinked;
        if (!HasOpticsTier2())
        {
            if (feedLook != FeedLook.Eo) feedLook = FeedLook.Eo;
            if (feedZoom > 4) feedZoom = 4;
        }

        feed.SetShown(linked);
        feedControls.SetShown(linked);

        bool canMove = CanRepositionSat(in c, out string moveBlock);
        bool movingPick = pick == Pick.MoveSat;
        float burnCost = SatRepositionCost(c.Side, c.NoFob);
        string burnCostText = OpsEconomy.FormatOp(burnCost);
        string status = c.SpaceDenied ? MfdStrings.OpsPanel.SignalLostSpaceDenied
            : c.NoFob ? (ready ? SatelliteWhere(in c) : MfdStrings.OpsPanel.SatLinkStandby)
            : !hasOwnBase ? MfdStrings.OpsPanel.PlaceFobBeforeGroundStation
            : !Authority.Clears(WarOpsFamily.Space, 1) ? Authority.LockReason(WarOpsFamily.Space, 1)
            : !TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) || !pad.Alive || pad.Tier < 1 ? MfdStrings.OpsPanel.RequiresGroundStation
            : !ready ? MfdStrings.OpsPanel.WaitingSatUplink : SatelliteWhere(in c);
        if (linked)
            status += armed && OpsDefinitions.TryGetAction(armedId, out OpsActionDef armedDef) && armedDef.Family == WarOpsFamily.Space && armedId != WarOpsActionId.AsatLaunch
                ? MfdStrings.OpsPanel.FeedFireHint(armedDef.Label)
                : MfdStrings.OpsPanel.FeedSlewHint;

        OpsService svc = OpsService.Active;
        bool burning = svc != null && c.Side != 0 && svc.TryGetSatelliteSnapshot(c.Side, c.GameTime, out SupportSatSnapshot satSnap) && satSnap.Burning;
        bool dazzled = svc != null && c.Side != 0 && svc.TryGetSatelliteSnapshot(c.Side, c.GameTime, out satSnap) && satSnap.Dazzled;
        AvState headerState = burning || dazzled ? AvState.Caution : linked ? AvState.Ready : ready ? AvState.Info : AvState.Inert;

        feedHeader.Set(linked ? MfdStrings.OpsPanel.OpticsLive : MfdStrings.OpsPanel.OpticsTitle, status, null, headerState);
        bool relayout = SetButton(moveSatButton,
            movingPick ? MfdStrings.OpsPanel.Cancel : c.NoFob ? MfdStrings.OpsPanel.MoveSat : MfdStrings.OpsPanel.MoveSatCost(burnCostText),
            movingPick ? AvButtonStyle.Danger : AvButtonStyle.Default,
            movingPick || canMove,
            movingPick ? AvIcon.ArrowBackUp : AvIcon.CurrentLocation);
        AvTip.Set(moveSatButton.Rect,
            movingPick ? MfdStrings.OpsPanel.CancelSatRepositionTip
            : !canMove && !string.IsNullOrEmpty(moveBlock) ? moveBlock
            : c.NoFob ? MfdStrings.OpsPanel.RepositionNoFobTip
            : MfdStrings.OpsPanel.RepositionTip(burnCostText));
        relayout |= SetButton(linkButton,
            linked ? MfdStrings.OpsPanel.Unlink : MfdStrings.OpsPanel.LinkOptics,
            linked ? AvButtonStyle.Quiet : AvButtonStyle.Primary,
            ready,
            linked ? AvIcon.Unlink : AvIcon.Link);
        AvTip.Set(linkButton.Rect, linked ? MfdStrings.Tips.UnlinkOptics : MfdStrings.Tips.LinkOptics);
        if (relayout) feedHeader.Owner.RequestRelayout();

        if (!linked) return;
        UpdateFeedControlLabels();
        TickFeed();
    }

    private void UpdateFeedControlLabels()
    {
        if (feedControls == null) return;
        AvControl[] buttons = feedControls.Controls;
        bool tier2 = HasOpticsTier2();
        buttons[0].Label = feedLook == FeedLook.WhiteHot ? MfdStrings.OpsPanel.FlirWhot : feedLook == FeedLook.Nvg ? MfdStrings.OpsPanel.NvgSar : MfdStrings.OpsPanel.EoDay;
        buttons[0].SetStyle(feedLook != FeedLook.Eo ? AvButtonStyle.Primary : AvButtonStyle.Default);
        buttons[0].Interactable = true;

        buttons[1].Label = feedZoom.ToString(CultureInfo.InvariantCulture) + "x";
        buttons[1].SetStyle(feedZoom > 1 ? AvButtonStyle.Primary : AvButtonStyle.Default);

        bool slewed = feed != null && feed.IsSlewedOrLocked;
        buttons[2].Label = slewed ? MfdStrings.OpsPanel.Nadir : (tier2 && feed != null && feed.ContactCount > 0 ? MfdStrings.OpsPanel.Lock : MfdStrings.OpsPanel.Nadir);
        buttons[2].SetStyle(slewed ? AvButtonStyle.Primary : AvButtonStyle.Default);
        buttons[2].Interactable = slewed || (tier2 && feed != null && feed.ContactCount > 0);

        buttons[3].Label = feedExpanded ? MfdStrings.OpsPanel.Compact : MfdStrings.OpsPanel.Expand;
        buttons[3].SetStyle(feedExpanded ? AvButtonStyle.Primary : AvButtonStyle.Default);
    }

    private void TickFeed()
    {
        if (!FeedLinked || feed == null || feed.Rect == null || !feed.Rect.gameObject.activeInHierarchy) return;
        feed.SettleCamera();
        float now = Time.unscaledTime;
        if (now < nextFeedSample) return;
        nextFeedSample = now + FeedIntervalS;
        if (!CanLink(out WarOpsSiteView sat) || sat.Id != linkedSatellite) { CloseFeed(); return; }
        OpsService svc = OpsService.Active;
        SupportSatSnapshot snap = default;
        if (svc == null || !svc.TryGetSatelliteSnapshot(sat.Side, WarState.GameTime, out snap) || !snap.Alive)
        {
            CloseFeed();
            return;
        }
        string armedLabel = armed && OpsDefinitions.TryGetAction(armedId, out OpsActionDef armedDef) &&
                            armedDef.Family == WarOpsFamily.Space && armedId != WarOpsActionId.AsatLaunch
            ? armedDef.Label : null;
        if (FollowsConvoy(in sat) && sat.ActiveFrom != releasedLock) feed.SlewTo(sat.TargetX, sat.TargetZ);
        feed.Sample(in sat, in snap, feedLook, feedZoom, armedLabel);
        UpdateFeedControlLabels();
    }

    /// <summary>
    /// On-demand Live 3D Orbital Optics feed (NRO / KEYHOLE recon console).
    /// Renders a live top-down URP FeedCamera strictly while linked and visible; falls back to 2D map raster if unavailable.
    /// </summary>
    private sealed class SatelliteFeed : AvPart
    {
        private const int MaxTags = 6;
        private const int MaxProjectedContacts = 48;
        private const float FeedAspect = 16f / 9f;

        private readonly RawImage terrain;
        private readonly RawImage grain;
        private readonly Image ground;
        private readonly AvVector ink;
        private readonly TMP_Text topLeft, topRight, botLeft, botRight, scaleLabel, alertBanner;
        private readonly TMP_Text[] contactTags = new TMP_Text[MaxTags];

        private readonly UnitMapIcon[] visibleContacts = new UnitMapIcon[MaxProjectedContacts];
        private readonly Vector2[] visibleScreenPos = new Vector2[MaxProjectedContacts];
        private readonly Vector2[] placedTagPos = new Vector2[MaxTags];
        private int visibleContactCount;

        private FeedCamera feedCam;
        private bool feedCamExpanded;
        private int lastShootFrame = -1;
        private Rect activeUvRect = new Rect(0f, 0f, 1f, 1f);
        private UnitMapIcon lockedContact;
        private bool expanded;
        private bool hasLook;
        private float lookX, lookZ, targetLookX, targetLookZ;
        private float width, height;
        private float lastAglM = 7500f, lastFovDeg = 52f, lastElevM;
        private Vector2 fallbackOrigin;
        private float fallbackMpp = 100f;
        private bool using3d;
        private GameObject cachedMapImageObj;
        private Image cachedMapChart;

        internal int ContactCount => visibleContactCount;
        internal bool IsSlewedOrLocked => lockedContact != null || (hasLook && DistSq(targetLookX, targetLookZ, lastSatX, lastSatZ) > 90000f);
        private float lastSatX, lastSatZ;

        internal SatelliteFeed(RectTransform parent, Action<float, float, UnitMapIcon> onLeftClick, Action<float, float> onRightClick)
        {
            Rect = AvLay.Child(parent, "OPS orbital optics");
            ground = AvLay.Solid(Rect, "Backdrop", AvInk.Ground);
            AvLay.Fill(ground.rectTransform);

            terrain = AvLay.Child(Rect, "Live 3D optics").gameObject.AddComponent<RawImage>();
            AvLay.Fill(terrain.rectTransform);
            terrain.raycastTarget = true;

            grain = AvLay.Child(Rect, "Sensor grain").gameObject.AddComponent<RawImage>();
            AvLay.Fill(grain.rectTransform);
            grain.texture = FeedCamera.Noise();
            grain.raycastTarget = false;
            grain.enabled = false;

            AvHit.On(terrain).Click = e =>
            {
                if (e.dragging || width <= 1f || height <= 1f ||
                    !RectTransformUtility.ScreenPointToLocalPointInRectangle(Rect, e.position, e.pressEventCamera, out Vector2 p))
                    return;
                // Rect pivot is top-left (x in [0..width], y in [-height..0]). Convert to bottom-left px.
                float px = p.x;
                float py = height + p.y;
                if (py < 20f || py > height - 20f) return;
                ScreenToWorld(px, py, out float wx, out float wz);
                if (e.button == PointerEventData.InputButton.Left)
                {
                    UnitMapIcon hit = FindContactNear(px, py, 18f);
                    onLeftClick(wx, wz, hit);
                }
                else if (e.button == PointerEventData.InputButton.Right)
                {
                    onRightClick(wx, wz);
                }
            };

            ink = AvVector.Create(Rect, "Optics HUD", 1400);

            topLeft = AvText.Make(Rect, "TopLeft", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
            topRight = AvText.Make(Rect, "TopRight", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
            botLeft = AvText.Make(Rect, "BotLeft", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
            botRight = AvText.Make(Rect, "BotRight", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
            scaleLabel = AvText.Make(Rect, "Scale", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
            alertBanner = AvText.Make(Rect, "Alert", AvTextRole.Label, "", TextAlignmentOptions.Center);
            topLeft.raycastTarget = topRight.raycastTarget = botLeft.raycastTarget = botRight.raycastTarget = scaleLabel.raycastTarget = alertBanner.raycastTarget = false;
            AvText.Fit(topLeft, false);
            AvText.Fit(topRight, false);
            AvText.Fit(botLeft, false);
            AvText.Fit(botRight, false);
            AvText.Fit(scaleLabel, false);
            AvText.Fit(alertBanner, false);

            for (int i = 0; i < MaxTags; i++)
            {
                TMP_Text tag = AvText.Make(Rect, "ContactTag" + i, AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
                tag.raycastTarget = false;
                AvText.Fit(tag, false);
                tag.enabled = false;
                contactTags[i] = tag;
            }

            Restyle();
        }

        internal void SetExpanded(bool value)
        {
            expanded = value;
        }

        internal void ResetGimbal()
        {
            hasLook = false;
            lockedContact = null;
        }

        internal void SnapToNadir()
        {
            lockedContact = null;
            targetLookX = lastSatX;
            targetLookZ = lastSatZ;
            hasLook = true;
        }

        internal void SlewTo(float x, float z)
        {
            lockedContact = null;
            ClampToFootprint(lastSatX, lastSatZ, ref x, ref z);
            targetLookX = x;
            targetLookZ = z;
            hasLook = true;
        }

        internal void LockContact(UnitMapIcon contact)
        {
            lockedContact = contact;
            if (contact != null && contact.trackingInfo != null)
            {
                GlobalPosition p = contact.trackingInfo.lastKnownPosition;
                targetLookX = p.x;
                targetLookZ = p.z;
                hasLook = true;
            }
        }

        internal void CycleLockContact()
        {
            if (visibleContactCount == 0) { lockedContact = null; return; }
            int idx = Array.IndexOf(visibleContacts, lockedContact, 0, visibleContactCount);
            LockContact(visibleContacts[(idx + 1) % visibleContactCount]);
        }

        public override float Measure(float availableWidth)
        {
            if (expanded) return Mathf.Clamp(availableWidth * 0.62f, 240f, 304f);
            return Mathf.Clamp(availableWidth * 0.40f, 160f, 196f);
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            height = slot.H;
            AvLay.Place(topLeft, 16f, 0f, width * 0.50f - 16f, 20f);
            AvLay.Place(topRight, width * 0.50f, 0f, width * 0.50f - 8f, 20f);
            AvLay.Place(botLeft, 8f, height - 20f, width * 0.64f - 8f, 20f);
            AvLay.Place(botRight, width * 0.64f, height - 20f, width * 0.36f - 8f, 20f);
            AvLay.Place(scaleLabel, width - 92f, height - 42f, 84f, 16f);
            AvLay.Place(alertBanner, 24f, height * 0.5f - 12f, width - 48f, 24f);
        }

        public override void Restyle()
        {
            ground.color = AvInk.Ground;
            topLeft.color = AvInk.Ink;
            topRight.color = AvInk.Dim;
            botLeft.color = AvInk.Ink;
            botRight.color = AvInk.Key;
            scaleLabel.color = AvInk.Dim;
            alertBanner.color = AvInk.State(AvState.Caution);
            for (int i = 0; i < MaxTags; i++) contactTags[i].color = AvInk.Hostile;
        }

        internal void SettleCamera()
        {
            if (feedCam != null && Time.frameCount > lastShootFrame)
                feedCam.Idle();
        }

        internal void Disconnect()
        {
            if (feedCam != null)
            {
                feedCam.Idle();
                feedCam.Release();
                feedCam = null;
            }
            lastShootFrame = -1;
            activeUvRect = new Rect(0f, 0f, 1f, 1f);
            using3d = false;
            terrain.texture = null;
            terrain.enabled = false;
            grain.enabled = false;
            Array.Clear(visibleContacts, 0, visibleContacts.Length);
            visibleContactCount = 0;
            lockedContact = null;
            hasLook = false;
            cachedMapImageObj = null;
            cachedMapChart = null;
            alertBanner.enabled = false;
            for (int i = 0; i < MaxTags; i++) contactTags[i].enabled = false;
            ink.Buffer.Clear();
            ink.Commit();
        }

        internal void Sample(in WarOpsSiteView sat, in SupportSatSnapshot snap, FeedLook look, int zoom, string armedLabel)
        {
            if (width <= 1f || height <= 1f) return;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            Vector2 span = TheaterFrame.Resolve(map);
            float now = WarState.GameTime;

            lastSatX = snap.X;
            lastSatZ = snap.Z;

            if (!hasLook)
            {
                lookX = targetLookX = snap.X;
                lookZ = targetLookZ = snap.Z;
                hasLook = true;
            }

            // Follow locked contact if still observed and inside 30 km footprint
            if (lockedContact != null)
            {
                if (!Contact(lockedContact, out UnitMapIcon valid))
                {
                    lockedContact = null;
                }
                else
                {
                    GlobalPosition lp = valid.trackingInfo.lastKnownPosition;
                    if (DistSq(lp.x, lp.z, snap.X, snap.Z) <= OpsOrbit.FootprintM * OpsOrbit.FootprintM)
                    {
                        targetLookX = lp.x;
                        targetLookZ = lp.z;
                    }
                    else
                    {
                        lockedContact = null;
                    }
                }
            }

            // Keep gimbal target within satellite's 30 km footprint (drags smoothly along during burns)
            ClampToFootprint(snap.X, snap.Z, ref targetLookX, ref targetLookZ);
            float slewLerp = snap.Burning ? 0.55f : 0.35f;
            lookX = Mathf.Lerp(lookX, targetLookX, slewLerp);
            lookZ = Mathf.Lerp(lookZ, targetLookZ, slewLerp);

            // Sample terrain elevation under gimbal center
            float localGroundY = Datum.origin != null && PathfindingAgent.RaycastTerrain(new GlobalPosition(lookX, 0f, lookZ), out RaycastHit hit)
                ? hit.point.y : Datum.LocalSeaY;
            lastElevM = Mathf.Max(0f, localGroundY - Datum.LocalSeaY);

            ZoomOptics(zoom, out float aglM, out float fovDeg);
            lastAglM = aglM;
            lastFovDeg = fovDeg;

            // Render live 3D FeedCamera on demand (fallback to 2D raster if unavailable)
            using3d = TryShoot3D(look, aglM, fovDeg);
            float mpp;
            if (using3d)
            {
                float halfHeightM = aglM * Mathf.Tan(fovDeg * 0.5f * Mathf.Deg2Rad);
                float visibleWidthM = 2f * halfHeightM * FeedAspect * activeUvRect.width;
                mpp = visibleWidthM / width;
            }
            else
            {
                float frameWidthM = Mathf.Min(36000f, Mathf.Min(span.x, span.y * width / height)) / Mathf.Max(1, zoom);
                fallbackMpp = frameWidthM / width;
                mpp = fallbackMpp;
                Vector2 frameSize = new Vector2(width, height) * fallbackMpp;
                fallbackOrigin = Vector2.Max(-span * 0.5f, Vector2.Min(span * 0.5f - frameSize, new Vector2(lookX, lookZ) - frameSize * 0.5f));
                SetFallbackImage(map, span, frameSize);
            }

            // Animated sensor grain
            grain.enabled = true;
            float grainAlpha = snap.Burning || snap.Dazzled ? 0.22f : look == FeedLook.Eo ? 0.05f : 0.09f;
            grain.color = (look == FeedLook.Nvg ? AvInk.State(AvState.Ready) : AvInk.Ink).WithAlpha(grainAlpha);
            float uShift = (Time.unscaledTime * 3.7f) % 1f;
            float vShift = (Time.unscaledTime * 5.3f) % 1f;
            grain.uvRect = new Rect(uShift, vShift, width / 128f, height / 128f);

            // Draw HUD vectors
            AvQuadBuffer b = ink.Buffer;
            b.Clear();

            Rgba hudTint = (snap.Burning || snap.Dazzled ? AvInk.State(AvState.Caution) : look == FeedLook.Nvg ? AvInk.State(AvState.Ready) : AvInk.Key).ToRgba();
            Rgba scanTint = hudTint.WithAlpha(snap.Dazzled ? 0.11f : 0.045f);

            // Subtle horizontal scanlines
            for (float sy = 24f; sy < height - 22f; sy += 10f)
                AvStrokes.Fill(b, 0f, sy, width, 1f, scanTint);

            // Project observed hostile contacts inside 30 km footprint
            int samCount = DrawProjectedContacts(b, map, snap.X, snap.Z);

            // Draw any falling tungsten rods inside frame
            DrawFallingRods(b, now);

            // Outer L-brackets
            AvStrokes.Bracket(b, 5f, 23f, width - 10f, height - 46f, 11f, 1.5f, hudTint.WithAlpha(0.85f));

            // Center open-gap crosshair + stadia ticks
            float cx = width * 0.5f;
            float cy = height * 0.5f;
            float gap = 10f, arm = 24f;
            Rgba cross = hudTint.WithAlpha(0.88f);
            AvStrokes.Line(b, cx - arm, cy, cx - gap, cy, 1.3f, cross);
            AvStrokes.Line(b, cx + gap, cy, cx + arm, cy, 1.3f, cross);
            AvStrokes.Line(b, cx, cy - arm, cx, cy - gap, 1.3f, cross);
            AvStrokes.Line(b, cx, cy + gap, cx, cy + arm, 1.3f, cross);
            AvStrokes.Fill(b, cx - 1f, cy - 1f, 2f, 2f, cross);
            // Stadia sub-ticks
            AvStrokes.Line(b, cx - 17f, cy - 3f, cx - 17f, cy + 3f, 1f, cross.WithAlpha(0.6f));
            AvStrokes.Line(b, cx + 17f, cy - 3f, cx + 17f, cy + 3f, 1f, cross.WithAlpha(0.6f));
            AvStrokes.Line(b, cx - 3f, cy - 17f, cx + 3f, cy - 17f, 1f, cross.WithAlpha(0.6f));
            AvStrokes.Line(b, cx - 3f, cy + 17f, cx + 3f, cy + 17f, 1f, cross.WithAlpha(0.6f));

            // North compass pip at top-center
            float northY = height - 25f;
            AvStrokes.Line(b, cx - 5f, northY - 5f, cx, northY, 1.4f, cross);
            AvStrokes.Line(b, cx + 5f, northY - 5f, cx, northY, 1.4f, cross);

            // Calibrated ground scale bar (bottom-right above bottom strip)
            float targetMeters = mpp * 72f;
            float scaleMeters;
            string scaleText;
            if (targetMeters >= 1800f) { scaleMeters = 2000f; scaleText = MfdStrings.OpsPanel.Scale2Km; }
            else if (targetMeters >= 900f) { scaleMeters = 1000f; scaleText = MfdStrings.OpsPanel.Scale1Km; }
            else if (targetMeters >= 450f) { scaleMeters = 500f; scaleText = MfdStrings.OpsPanel.Scale500M; }
            else if (targetMeters >= 180f) { scaleMeters = 200f; scaleText = MfdStrings.OpsPanel.Scale200M; }
            else { scaleMeters = 100f; scaleText = MfdStrings.OpsPanel.Scale100M; }
            float scalePx = Mathf.Clamp(scaleMeters / Mathf.Max(0.1f, mpp), 24f, 96f);
            float sx1 = width - 10f;
            float sx0 = sx1 - scalePx;
            float sby = 25f;
            AvStrokes.Fill(b, sx0 - 4f, sby - 1f, scalePx + 8f, 18f, AvInk.Ground.WithAlpha(0.55f).ToRgba());
            AvStrokes.Line(b, sx0, sby, sx1, sby, 1.4f, cross);
            AvStrokes.Line(b, sx0, sby, sx0, sby + 4f, 1.2f, cross);
            AvStrokes.Line(b, sx1, sby, sx1, sby + 4f, 1.2f, cross);
            AvText.Set(scaleLabel, scaleText);

            // Top & bottom dark telemetry strips
            Rgba strip = AvInk.Ground.WithAlpha(0.86f).ToRgba();
            AvStrokes.Fill(b, 0f, height - 20f, width, 20f, strip);
            AvStrokes.Fill(b, 0f, 0f, width, 20f, strip);
            // Status beacon dot (top-left)
            Rgba dotColor = snap.Burning || snap.Dazzled ? AvInk.State(AvState.Caution).ToRgba() : using3d ? AvInk.State(AvState.Ready).ToRgba() : AvInk.State(AvState.Info).ToRgba();
            AvStrokes.Fill(b, 6f, height - 13f, 6f, 6f, dotColor);

            // Alert banner during burn or EW dazzle
            if (snap.Burning)
            {
                float rem = Mathf.Max(0f, snap.BurnRemainingS);
                AvStrokes.Fill(b, 20f, cy - 12f, width - 40f, 24f, AvInk.Ground.WithAlpha(0.82f).ToRgba());
                AvStrokes.Bracket(b, 20f, cy - 12f, width - 40f, 24f, 7f, 1.4f, AvInk.State(AvState.Caution).ToRgba());
                alertBanner.enabled = true;
                alertBanner.color = AvInk.State(AvState.Caution);
                AvText.Set(alertBanner, MfdStrings.OpsPanel.ThrusterBurnBanner(Clock(rem)));
            }
            else if (snap.Dazzled)
            {
                AvStrokes.Fill(b, 20f, cy - 12f, width - 40f, 24f, AvInk.Ground.WithAlpha(0.78f).ToRgba());
                AvStrokes.Bracket(b, 20f, cy - 12f, width - 40f, 24f, 7f, 1.2f, AvInk.State(AvState.Caution).ToRgba());
                alertBanner.enabled = true;
                alertBanner.color = AvInk.State(AvState.Caution);
                AvText.Set(alertBanner, MfdStrings.OpsPanel.EwDazzleBanner);
            }
            else
            {
                alertBanner.enabled = false;
            }

            ink.Commit();

            // Telemetry text readouts
            string callsign = sat.Side == 1 ? MfdStrings.OpsPanel.SatCallsignSide1 : sat.Side == 2 ? MfdStrings.OpsPanel.SatCallsignSide2 : MfdStrings.OpsPanel.SatCallsignOther;
            string stateTag = snap.Burning ? MfdStrings.OpsPanel.BurnTag(Clock(Mathf.Max(0f, snap.BurnRemainingS)))
                : snap.Dazzled ? MfdStrings.OpsPanel.TagEwDazzle
                : using3d ? MfdStrings.OpsPanel.TagLive : MfdStrings.OpsPanel.TagFallback2d;
            topLeft.color = snap.Burning || snap.Dazzled ? AvInk.State(AvState.Caution) : AvInk.Ink;
            AvText.Set(topLeft, callsign + " · " + stateTag);

            string modeTag = look == FeedLook.WhiteHot ? MfdStrings.OpsPanel.ModeTagFlir : look == FeedLook.Nvg ? MfdStrings.OpsPanel.ModeTagNvg : MfdStrings.OpsPanel.ModeTagEo;
            int dlPct = snap.Dazzled ? 42 : snap.Burning ? 74 : 98;
            AvText.Set(topRight, MfdStrings.OpsPanel.FeedTopRight(modeTag, zoom.ToString(CultureInfo.InvariantCulture), dlPct));

            string mgrs = OpsOrbit.FormatMgrs(lookX, lookZ);
            float slewDist = Mathf.Sqrt(DistSq(lookX, lookZ, snap.X, snap.Z));
            string slewText = lockedContact != null ? MfdStrings.OpsPanel.Lock
                : slewDist < 400f ? MfdStrings.OpsPanel.Nadir
                : MfdStrings.OpsPanel.SlewTag((slewDist / 1000f).ToString("0.0", CultureInfo.InvariantCulture));
            AvText.Set(botLeft, MfdStrings.OpsPanel.FeedBotLeft(mgrs, Mathf.RoundToInt(lastElevM), slewText));

            if (!string.IsNullOrEmpty(armedLabel))
            {
                botRight.color = AvInk.State(AvState.Caution);
                AvText.Set(botRight, MfdStrings.OpsPanel.RightClickFireTag(armedLabel.ToUpperInvariant()));
            }
            else
            {
                botRight.color = visibleContactCount > 0 ? AvInk.Hostile : AvInk.Dim;
                AvText.Set(botRight, MfdStrings.OpsPanel.FeedContacts(visibleContactCount.ToString(CultureInfo.InvariantCulture), samCount));
            }
        }

        private bool TryShoot3D(FeedLook look, float aglM, float fovDeg)
        {
            if (Application.isBatchMode || GameManager.IsHeadless || Datum.origin == null) return false;
            if (feedCam != null && feedCamExpanded != expanded)
            {
                feedCam.Idle();
                feedCam.Release();
                feedCam = null;
                lastShootFrame = -1;
            }
            if (feedCam == null)
            {
                int rtW = expanded ? 640 : 480;
                int rtH = expanded ? 360 : 270;
                feedCam = new FeedCamera("BoscaliOrbitalOptics", rtW, rtH, look, false)
                {
                    Fps = 0f,
                    NearClip = 40f,
                    FarClip = 25000f,
                    DisableFog = true,
                };
                feedCamExpanded = expanded;
            }
            feedCam.Look = look;
            feedCam.FieldOfView = fovDeg;
            Vector3 camWorld = new GlobalPosition(lookX, lastElevM + aglM, lookZ).ToLocalPosition();
            if (!feedCam.Shoot(camWorld, Quaternion.Euler(90f, 0f, 0f), Time.unscaledTime) || feedCam.Texture == null)
                return false;
            lastShootFrame = Time.frameCount;

            float widgetAspect = width / Mathf.Max(1f, height);
            if (widgetAspect > FeedAspect)
            {
                float vSpan = FeedAspect / widgetAspect;
                activeUvRect = new Rect(0f, (1f - vSpan) * 0.5f, 1f, vSpan);
            }
            else
            {
                float uSpan = widgetAspect / FeedAspect;
                activeUvRect = new Rect((1f - uSpan) * 0.5f, 0f, uSpan, 1f);
            }

            terrain.enabled = true;
            terrain.texture = feedCam.Texture;
            terrain.uvRect = activeUvRect;
            terrain.color = Color.white;
            return true;
        }

        private void SetFallbackImage(DynamicMap map, Vector2 span, Vector2 size)
        {
            Texture2D texture = SupportMapMode.SatelliteImage != null ? SupportMapMode.SatelliteImage.Invoke() : null;
            Vector4 uv = new Vector4(0f, 0f, 1f, 1f);
            if (texture == null)
            {
                if (map != null && map.mapImage != null)
                {
                    if (!ReferenceEquals(cachedMapImageObj, map.mapImage))
                    {
                        cachedMapImageObj = map.mapImage;
                        cachedMapChart = map.mapImage.GetComponent<Image>();
                    }
                }
                else
                {
                    cachedMapImageObj = null;
                    cachedMapChart = null;
                }
                if (cachedMapChart != null && cachedMapChart.sprite != null)
                {
                    texture = cachedMapChart.sprite.texture;
                    uv = DataUtility.GetOuterUV(cachedMapChart.sprite);
                }
            }
            terrain.enabled = texture != null;
            if (texture == null) return;
            terrain.texture = texture;
            terrain.color = Color.white.WithAlpha(0.88f);
            terrain.uvRect = new Rect(
                Mathf.Lerp(uv.x, uv.z, 0.5f + fallbackOrigin.x / span.x),
                Mathf.Lerp(uv.y, uv.w, 0.5f + fallbackOrigin.y / span.y),
                (uv.z - uv.x) * size.x / span.x,
                (uv.w - uv.y) * size.y / span.y);
        }

        private int DrawProjectedContacts(AvQuadBuffer b, DynamicMap map, float satX, float satZ)
        {
            int prev = visibleContactCount;
            visibleContactCount = 0;
            int samCount = 0;
            int tagsUsed = 0;
            for (int i = 0; i < MaxTags; i++) contactTags[i].enabled = false;
            if (map == null || map.HQ == null || map.mapIcons == null) return 0;

            Rgba hostile = AvInk.Hostile.ToRgba();
            Rgba outline = AvInk.Ground.ToRgba();
            Rgba locked = AvInk.State(AvState.Caution).ToRgba();
            float footSq = OpsOrbit.FootprintM * OpsOrbit.FootprintM;

            for (int i = 0; i < map.mapIcons.Count && visibleContactCount < MaxProjectedContacts; i++)
            {
                if (!Contact(map.mapIcons[i], out UnitMapIcon icon)) continue;
                GlobalPosition gp = icon.trackingInfo.lastKnownPosition;
                if (DistSq(gp.x, gp.z, satX, satZ) > footSq) continue;
                if (!WorldToScreen(gp, out float sx, out float sy)) continue;
                if (sx < 8f || sx > width - 8f || sy < 24f || sy > height - 24f) continue;

                visibleContacts[visibleContactCount] = icon;
                visibleScreenPos[visibleContactCount] = new Vector2(sx, sy);
                visibleContactCount++;

                bool isSam = IsSamOrRadar(icon.unit, out string tagText);
                if (isSam) samCount++;

                bool isLocked = icon == lockedContact;
                if (isLocked)
                {
                    AvStrokes.Bracket(b, sx - 10f, sy - 10f, 20f, 20f, 5f, 1.6f, locked);
                    AvStrokes.Diamond(b, sx, sy, 4f, 1.4f, locked);
                }
                else
                {
                    AvStrokes.Diamond(b, sx, sy, 4.5f, 2.8f, outline);
                    AvStrokes.Diamond(b, sx, sy, 4.5f, 1.4f, hostile);
                }

                if (tagsUsed < MaxTags && (isLocked || isSam || tagsUsed < 3))
                {
                    float tx = Mathf.Clamp(sx + 8f, 6f, width - 42f);
                    float ty = Mathf.Clamp(height - sy - 7f, 22f, height - 36f);
                    bool overlap = false;
                    if (!isLocked)
                    {
                        for (int t = 0; t < tagsUsed; t++)
                        {
                            if (Mathf.Abs(placedTagPos[t].x - tx) < 30f && Mathf.Abs(placedTagPos[t].y - ty) < 13f)
                            { overlap = true; break; }
                        }
                    }
                    if (!overlap)
                    {
                        placedTagPos[tagsUsed] = new Vector2(tx, ty);
                        TMP_Text tag = contactTags[tagsUsed++];
                        tag.enabled = true;
                        tag.color = isLocked ? AvInk.State(AvState.Caution) : AvInk.Hostile;
                        AvText.Set(tag, tagText);
                        AvLay.Place(tag, tx, ty, 38f, 14f);
                    }
                }
            }

            if (prev > visibleContactCount)
                Array.Clear(visibleContacts, visibleContactCount, prev - visibleContactCount);
            return samCount;
        }

        private void DrawFallingRods(AvQuadBuffer b, float now)
        {
            var sites = WarState.OpsSites;
            if (sites == null) return;
            Rgba rodColor = AvInk.State(AvState.Caution).ToRgba();
            for (int i = 0; i < sites.Count; i++)
            {
                WarOpsSiteView site = sites[i];
                if (!site.Alive || site.ActiveAction != WarOpsActionId.TungstenRod || site.Stage == 0 || site.ActiveUntil <= now) continue;
                float maxDropEnd = site.ActiveFrom + OpsOrders.DropSeconds + (site.Mode == 1 ? 2f * OpsOrbit.StarfallStaggerS : 0f);
                if (now >= maxDropEnd) continue;
                int rods = site.Mode == 1 ? 3 : 1;
                for (int r = 0; r < rods; r++)
                {
                    float rodImpactAt = site.ActiveFrom + OpsOrders.DropSeconds + (site.Mode == 1 ? r * OpsOrbit.StarfallStaggerS : 0f);
                    if (now >= rodImpactAt) continue;
                    float rem = Mathf.Clamp01((rodImpactAt - now) / OpsOrders.DropSeconds);
                    OpsOrbit.StarfallOffset(r, site.ActiveFrom, out float ox, out float oz);
                    GlobalPosition gp = new GlobalPosition(site.TargetX + ox, lastElevM, site.TargetZ + oz);
                    if (!WorldToScreen(gp, out float sx, out float sy)) continue;
                    if (sx < 8f || sx > width - 8f || sy < 24f || sy > height - 24f) continue;
                    float ringR = 7f + rem * 18f;
                    AvStrokes.Arc(b, sx, sy, ringR, 0f, 360f, 24, 1.5f, rodColor);
                    AvStrokes.Line(b, sx - 5f, sy, sx + 5f, sy, 1.3f, rodColor);
                    AvStrokes.Line(b, sx, sy - 5f, sx, sy + 5f, 1.3f, rodColor);
                }
            }
        }

        private bool WorldToScreen(GlobalPosition gp, out float sx, out float sy)
        {
            if (using3d && feedCam != null && Datum.origin != null)
            {
                if (!feedCam.WorldToViewport(gp.ToLocalPosition(), out Vector3 vp))
                {
                    sx = sy = 0f;
                    return false;
                }
                sx = ((vp.x - activeUvRect.x) / Mathf.Max(1e-4f, activeUvRect.width)) * width;
                sy = ((vp.y - activeUvRect.y) / Mathf.Max(1e-4f, activeUvRect.height)) * height;
                return true;
            }
            sx = (gp.x - fallbackOrigin.x) / fallbackMpp;
            sy = (gp.z - fallbackOrigin.y) / fallbackMpp;
            return true;
        }

        private void ScreenToWorld(float px, float py, out float wx, out float wz)
        {
            if (using3d)
            {
                float u = activeUvRect.x + (px / width) * activeUvRect.width;
                float v = activeUvRect.y + (py / height) * activeUvRect.height;
                float tanHalf = Mathf.Tan(lastFovDeg * 0.5f * Mathf.Deg2Rad);
                float slopeX = (u - 0.5f) * 2f * tanHalf * FeedAspect;
                float slopeZ = (v - 0.5f) * 2f * tanHalf;
                float camAltM = lastElevM + lastAglM;
                float dropM = lastAglM;
                wx = lookX + dropM * slopeX;
                wz = lookZ + dropM * slopeZ;
                if (Datum.origin != null)
                {
                    for (int iter = 0; iter < 2; iter++)
                    {
                        if (!PathfindingAgent.RaycastTerrain(new GlobalPosition(wx, 0f, wz), out RaycastHit hit)) break;
                        float elev = Mathf.Max(0f, hit.point.y - Datum.LocalSeaY);
                        dropM = Mathf.Clamp(camAltM - elev, 50f, lastAglM + 4000f);
                        wx = lookX + dropM * slopeX;
                        wz = lookZ + dropM * slopeZ;
                    }
                }
                return;
            }
            wx = fallbackOrigin.x + px * fallbackMpp;
            wz = fallbackOrigin.y + py * fallbackMpp;
        }

        private UnitMapIcon FindContactNear(float px, float py, float maxPx)
        {
            float bestSq = maxPx * maxPx;
            UnitMapIcon best = null;
            for (int i = 0; i < visibleContactCount; i++)
            {
                float dx = visibleScreenPos[i].x - px;
                float dy = visibleScreenPos[i].y - py;
                float d2 = dx * dx + dy * dy;
                if (d2 <= bestSq)
                {
                    bestSq = d2;
                    best = visibleContacts[i];
                }
            }
            return best;
        }

        private static void ClampToFootprint(float satX, float satZ, ref float x, ref float z)
        {
            float dx = x - satX;
            float dz = z - satZ;
            float d2 = dx * dx + dz * dz;
            float maxR = OpsOrbit.FootprintM;
            if (d2 > maxR * maxR)
            {
                float inv = maxR / Mathf.Sqrt(d2);
                x = satX + dx * inv;
                z = satZ + dz * inv;
            }
        }

        private static void ZoomOptics(int zoom, out float aglM, out float fovDeg)
        {
            switch (zoom)
            {
                case 2: aglM = 5600f; fovDeg = 30f; break;
                case 4: aglM = 4000f; fovDeg = 16f; break;
                case 8: aglM = 2800f; fovDeg = 8.5f; break;
                default: aglM = 7500f; fovDeg = 52f; break;
            }
        }

        // Only native visible icons with fresh observations qualify. Read lastKnownPosition, never a hidden transform.
        private static bool Contact(MapIcon icon, out UnitMapIcon track)
        {
            track = icon as UnitMapIcon;
            return track != null && track.iconImage != null && track.iconImage.isActiveAndEnabled && track.iconImage.color.a > 0.02f &&
                track.unit != null && !track.unit.disabled && track.trackingInfo != null && track.trackingInfo.Observed() &&
                DynamicMap.GetFactionMode(track.unit.NetworkHQ, true) == FactionMode.Enemy;
        }

        private static bool IsSamOrRadar(Unit unit, out string label)
        {
            if (unit is Ship) { label = MfdStrings.OpsPanel.TagShip; return false; }
            if (unit is Building) { label = MfdStrings.OpsPanel.TagBldg; return false; }
            if (unit != null && unit.definition != null)
            {
                string n = unit.definition.unitName ?? string.Empty;
                if (n.IndexOf("SAM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Stratolance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Boltstrike", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Linebreaker", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    label = MfdStrings.OpsPanel.TagSam;
                    return true;
                }
                if (n.IndexOf("Radar", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    label = MfdStrings.OpsPanel.TagRdr;
                    return true;
                }
                if (n.IndexOf("SPAAG", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("AAA", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    label = MfdStrings.OpsPanel.TagAaa;
                    return true;
                }
            }
            if (unit is GroundVehicle)
            {
                label = Mathf.Abs(unit.speed) > 1.5f ? MfdStrings.OpsPanel.TagMov : MfdStrings.OpsPanel.TagArm;
                return false;
            }
            label = MfdStrings.OpsPanel.TagTgt;
            return false;
        }
    }
}
