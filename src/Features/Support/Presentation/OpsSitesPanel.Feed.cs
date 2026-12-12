using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Sprites;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Presentation;

internal sealed partial class OpsSitesPanel
{
    private enum FeedView { Sector, Pass, Track }

    private OpsBadgeRow feedHeader;
    private AvControl linkButton;
    private AvButtons feedControls;
    private SatelliteFeed feed;
    private FeedView feedView;
    private int linkedSatellite, feedZone, feedZoom = 1;
    private byte linkedSide;
    private float nextFeedSample;

    private bool FeedLinked => linkedSatellite != 0 && linkedSide == WarState.LocalSide;

    private void ComposeFeed(AvFlow page)
    {
        feedHeader = page.Add(new OpsBadgeRow(page.Content, leadingIcon: AvIcon.Camera, showBottomRule: false));
        linkButton = feedHeader.AddTrailing(new AvControl.Spec("LINK", ToggleFeed, AvButtonStyle.Primary, AvIcon.Link));
        feed = page.Add(new SatelliteFeed(page.Content, SelectFeedZone));
        feedControls = page.Buttons(
            new AvControl.Spec("SECTOR", () => ShowFeedView(FeedView.Sector), icon: AvIcon.Target),
            new AvControl.Spec("PASS", () => ShowFeedView(FeedView.Pass), icon: AvIcon.Satellite),
            new AvControl.Spec("TRACK", () => ShowFeedView(FeedView.Track), icon: AvIcon.Truck),
            new AvControl.Spec("1x", () => { feedZoom = feedZoom == 4 ? 1 : feedZoom * 2; nextFeedSample = 0f; Refresh(); }, icon: AvIcon.Focus2));
        CloseFeed();
    }

    private bool CanLink(out WarOpsSiteView sat)
    {
        return TryBestSite(WarOpsSiteKind.Satellite, out sat) && WarState.Available && sat.Alive && sat.Side == WarState.LocalSide &&
            hasOwnBase && Authority.Clears(WarOpsFamily.Space, 2) &&
            TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) && pad.Alive && pad.Tier >= 2 &&
            pad.Phase != WarOpsSiteView.PhaseMoving && !HasSpaceDenial(WarState.Snapshot.Effects, sat.Side, WarState.GameTime);
    }

    private void ToggleFeed()
    {
        CancelArmedAndPick(false);
        if (FeedLinked) CloseFeed();
        else if (CanLink(out WarOpsSiteView sat))
        {
            linkedSide = sat.Side;
            linkedSatellite = sat.Id;
            feedZone = selectedZoneId;
            feedView = selectedZoneId == 0 ? FeedView.Pass : FeedView.Sector;
            nextFeedSample = 0f;
        }
        Refresh();
    }

    private void CloseFeed()
    {
        linkedSatellite = linkedSide = 0;
        feedZoom = 1;
        feedView = FeedView.Sector;
        if (feed != null && feed.Rect != null)
        {
            feed.Disconnect();
            feed.SetShown(false);
        }
        feedControls?.SetShown(false);
    }

    private void SelectFeedZone(float x, float z)
    {
        if (!FeedLinked || !TryFindNearestZone(x, z, out WarZoneView zone)) return;
        // A click in the image only changes the selected zone, even while a map order is armed.
        CancelArmedAndPick(false);
        selectedZoneId = zone.Id;
        ShowFeedView(FeedView.Sector);
    }

    private void ShowFeedView(FeedView view)
    {
        if (view == FeedView.Track) feed.NextMover();
        feedView = view;
        nextFeedSample = 0f;
        Refresh();
    }

    private void BindFeed(in Ctx c)
    {
        bool ready = CanLink(out WarOpsSiteView sat);
        if (linkedSatellite != 0 && (!ready || !FeedLinked || sat.Id != linkedSatellite)) CloseFeed();
        bool linked = FeedLinked;
        feed.SetShown(linked);
        feedControls.SetShown(linked);
        string status = !hasOwnBase ? "Found a FOB to build a Tracking Array" :
            c.SpaceDenied ? "Signal lost · Space denied" :
            !Authority.Clears(WarOpsFamily.Space, 2) ? Authority.LockReason(WarOpsFamily.Space, 2) :
            !TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) || !pad.Alive || pad.Tier < 2 ? "Requires Tracking Array · Space L2" :
            !ready ? "Waiting for satellite uplink" : SatelliteWhere(in c);
        if (linked) status += " · Click image to select a sector";
        feedHeader.Set(linked ? "Satellite image · Linked" : "Satellite image", status, null,
            linked ? AvState.Ready : ready ? AvState.Info : AvState.Inert);
        if (SetButton(linkButton, linked ? "UNLINK" : "LINK", linked ? AvButtonStyle.Quiet : AvButtonStyle.Primary,
                ready, linked ? AvIcon.Unlink : AvIcon.Link)) feedHeader.Owner.RequestRelayout();
        if (!linked) return;
        if (feedZone != selectedZoneId)
        {
            feedZone = selectedZoneId;
            feedView = c.HasTarget ? FeedView.Sector : FeedView.Pass;
            nextFeedSample = 0f;
        }
        AvControl[] buttons = feedControls.Controls;
        buttons[0].Interactable = c.HasTarget;
        buttons[3].Label = feedZoom + "x";
        TickFeed();
    }

    private void TickFeed()
    {
        if (!FeedLinked || Time.unscaledTime < nextFeedSample || feed.Rect == null || !feed.Rect.gameObject.activeInHierarchy) return;
        nextFeedSample = Time.unscaledTime + .2f;
        if (!CanLink(out WarOpsSiteView sat) || sat.Id != linkedSatellite) { CloseFeed(); return; }
        TryGetSelectedZone(out WarZoneView zone);
        feed.Sample(in sat, in zone, ref feedView, feedZoom);
        AvControl[] buttons = feedControls.Controls;
        for (int i = 0; i < 3; i++)
            buttons[i].SetStyle(i == (int)feedView ? AvButtonStyle.Primary : AvButtonStyle.Default);
        buttons[2].Interactable = feed.MoverCount > (feedView == FeedView.Track ? 1 : 0);
        buttons[2].Label = feedView == FeedView.Track && feed.MoverCount > 1 ? "NEXT" : "TRACK";
    }

    /// <summary>North-up imagery with the local faction's reported tracks. No second world camera or GPU readback.</summary>
    private sealed class SatelliteFeed : AvPart
    {
        private readonly RawImage terrain;
        private readonly Image ground;
        private readonly AvVector ink;
        private readonly TMP_Text signal, detail;
        private readonly UnitMapIcon[] movers = new UnitMapIcon[24];
        private readonly Vector2[] exposure = new Vector2[64];
        private UnitMapIcon following;
        private int moverCount, exposureCount;
        private float exposureTime = -1f;
        private float width, height, metresPerPixel;
        private Vector2 origin;
        internal int MoverCount => moverCount;

        internal SatelliteFeed(RectTransform parent, Action<float, float> select)
        {
            Rect = AvLay.Child(parent, "OPS satellite image");
            ground = AvLay.Solid(Rect, "Backdrop", AvInk.Ground);
            AvLay.Fill(ground.rectTransform);
            terrain = AvLay.Child(Rect, "North-up image").gameObject.AddComponent<RawImage>();
            AvLay.Fill(terrain.rectTransform);
            AvHit.On(terrain).Click = e =>
            {
                if (e.button != PointerEventData.InputButton.Left || e.dragging ||
                    !RectTransformUtility.ScreenPointToLocalPointInRectangle(Rect, e.position, e.pressEventCamera, out Vector2 p)) return;
                if (p.y < -height + 20f) return;
                select(origin.x + p.x * metresPerPixel, origin.y + (height + p.y) * metresPerPixel);
            };
            ink = AvVector.Create(Rect, "Downlink tracks", 640);
            signal = AvText.Make(Rect, "Signal", AvTextRole.Label);
            detail = AvText.Make(Rect, "Footprint", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
            signal.raycastTarget = detail.raycastTarget = false;
            AvText.Fit(signal, false);
            AvText.Fit(detail, false);
            Restyle();
        }

        public override float Measure(float availableWidth) => Mathf.Clamp(availableWidth * .36f, 130f, 190f);

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            height = slot.H;
            AvLay.Place(signal, 18f, height - 20f, width * .58f - 18f, 20f);
            AvLay.Place(detail, width * .58f, height - 20f, width * .42f - 8f, 20f);
        }

        public override void Restyle()
        {
            ground.color = AvInk.Ground;
            detail.color = AvInk.Ink;
        }

        internal void Disconnect()
        {
            terrain.texture = null;
            terrain.enabled = false;
            Array.Clear(movers, 0, movers.Length);
            moverCount = 0;
            exposureTime = -1f;
            exposureCount = 0;
            following = null;
            ink.Buffer.Clear();
            ink.Commit();
        }

        internal void NextMover()
        {
            if (moverCount == 0) return;
            int current = Array.IndexOf(movers, following, 0, moverCount);
            following = movers[(current + 1) % moverCount];
        }

        internal void Sample(in WarOpsSiteView sat, in WarZoneView zone, ref FeedView view, int zoom)
        {
            if (width <= 0f || height <= 0f) return;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            Vector2 span = TheaterFrame.Resolve(map);
            float time = WarState.GameTime;
            bool over = OpsOrbit.GroundPoint(sat.Side, time, span.x, span.y, out float sx, out float sz);
            bool imaging = sat.ActiveUntil > time && sat.Stage != 1 &&
                (sat.ActiveAction == WarOpsActionId.MoverTracking || sat.ActiveAction == WarOpsActionId.ReconPass);
            bool gmti = imaging && sat.ActiveAction == WarOpsActionId.MoverTracking;
            bool still = imaging && !gmti && sat.Mode == 1;
            Vector2 task = new Vector2(sat.TargetX, sat.TargetZ);
            float radius = gmti ? 12000f : still ? 18000f : 9000f;
            if (zone.X == task.x && zone.Z == task.y) radius = Mathf.Max(zone.RadiusM, radius);
            SampleMovers(map, gmti, task, radius);
            if (still && exposureTime != sat.ActiveFrom)
            {
                // Preserve a single sighting across zoom and pan. Joining after the frame never reveals later positions.
                exposureTime = sat.ActiveFrom;
                exposureCount = time - sat.ActiveFrom <= 2f ? CaptureFrame(map, task, radius) : 0;
            }
            Vector2 center = new Vector2(zone.X, zone.Z);
            if (view == FeedView.Sector && gmti && sat.Mode == 1 && (center - task).sqrMagnitude <= radius * radius)
                center = task;
            if (view == FeedView.Track && following == null) view = FeedView.Sector;
            if (view == FeedView.Track)
            {
                GlobalPosition p = following.trackingInfo.lastKnownPosition;
                center = new Vector2(p.x, p.z);
            }
            else if (view == FeedView.Pass && over) center = new Vector2(sx, sz);

            float frameWidth = Mathf.Min(48000f, Mathf.Min(span.x, span.y * width / height)) / zoom;
            metresPerPixel = frameWidth / width;
            Vector2 size = new Vector2(width, height) * metresPerPixel;
            origin = Vector2.Max(-span * .5f, Vector2.Min(span * .5f - size, center - size * .5f));
            bool covered = over && DistSq(sx, sz, center.x, center.y) <= OpsOrbit.FootprintM * OpsOrbit.FootprintM;
            bool sweep = imaging && view != FeedView.Pass && (center - task).sqrMagnitude <= radius * radius;
            bool live = covered || sweep;
            bool available = SetImage(map, span, size, live);
            AvQuadBuffer b = ink.Buffer;
            b.Clear();
            int count = available && live ? DrawContacts(b, map, sweep && still,
                sweep ? task : new Vector2(sx, sz), sweep ? radius : OpsOrbit.FootprintM) : 0;
            Vector2 focus = (center - origin) / metresPerPixel;
            Rgba key = (live ? AvInk.Key : AvInk.Dim).ToRgba();
            AvStrokes.Bracket(b, 5f, 24f, width - 10f, height - 29f, 11f, 1.5f, key);
            if (available && (view != FeedView.Pass || over) && focus.x > 13f && focus.x < width - 13f && focus.y > 33f && focus.y < height - 13f)
                AvStrokes.Bracket(b, focus.x - 12f, focus.y - 12f, 24f, 24f, 6f, 1.5f, key);
            AvStrokes.Fill(b, 0f, 0f, width, 20f, AvInk.Ground.WithAlpha(.96f).ToRgba());
            AvStrokes.Fill(b, 7f, 7f, 6f, 6f, (available && live ? AvInk.State(AvState.Ready) : AvInk.Muted).ToRgba());
            ink.Commit();
            signal.color = available && live ? AvInk.Ink : AvInk.Dim;
            string label = !available ? "IMAGE UNAVAILABLE" : view == FeedView.Track ? "GMTI · FOLLOWING" :
                view == FeedView.Pass && !over ? "BELOW HORIZON" : sweep ? gmti ? "GMTI" : still ? "WIDE FRAME" : "RECON" : live ? "LIVE" : "BASE MAP";
            AvText.Set(signal, available && live ? label + "  /  " + count + (count == 1 ? " CONTACT" : " CONTACTS") : label);
            float wait = !live && zone.Id != 0 ? OpsOrbit.SecondsUntilOverhead(sat.Side, time, span.x, span.y, zone.X, zone.Z) : -1f;
            AvText.Set(detail, wait > 0f ? "PASS IN " + Clock(wait) : "N UP  /  " + Km(frameWidth));
        }

        private bool SetImage(DynamicMap map, Vector2 span, Vector2 size, bool live)
        {
            Texture2D texture = SupportMapMode.SatelliteImage?.Invoke();
            Vector4 uv = new Vector4(0f, 0f, 1f, 1f);
            if (texture == null)
            {
                Image chart = map != null && map.mapImage != null ? map.mapImage.GetComponent<Image>() : null;
                if (chart != null && chart.sprite != null)
                {
                    texture = chart.sprite.texture;
                    uv = DataUtility.GetOuterUV(chart.sprite);
                }
            }
            terrain.enabled = texture != null;
            if (texture == null) return false;
            terrain.texture = texture;
            terrain.color = Color.white.WithAlpha(live ? 1f : .52f);
            terrain.uvRect = new Rect(Mathf.Lerp(uv.x, uv.z, .5f + origin.x / span.x),
                Mathf.Lerp(uv.y, uv.w, .5f + origin.y / span.y), (uv.z - uv.x) * size.x / span.x, (uv.w - uv.y) * size.y / span.y);
            return true;
        }

        // Only native visible icons with fresh observations qualify. Read lastKnownPosition, never a hidden transform.
        private static bool Contact(MapIcon icon, out UnitMapIcon track)
        {
            track = icon as UnitMapIcon;
            return track != null && track.iconImage != null && track.iconImage.isActiveAndEnabled && track.iconImage.color.a > .02f &&
                track.unit != null && !track.unit.disabled && track.trackingInfo != null && track.trackingInfo.Observed() &&
                DynamicMap.GetFactionMode(track.unit.NetworkHQ, true) == FactionMode.Enemy;
        }

        private void SampleMovers(DynamicMap map, bool gmti, Vector2 target, float radius)
        {
            int previous = moverCount;
            moverCount = 0;
            if (gmti && map != null && map.HQ != null && map.mapIcons != null)
                for (int i = 0; i < map.mapIcons.Count && moverCount < movers.Length; i++)
                {
                    if (!Contact(map.mapIcons[i], out UnitMapIcon icon) || !(icon.unit is GroundVehicle) || Mathf.Abs(icon.unit.speed) < 1.5f) continue;
                    GlobalPosition p = icon.trackingInfo.lastKnownPosition;
                    if (DistSq(p.x, p.z, target.x, target.y) <= radius * radius) movers[moverCount++] = icon;
                }
            if (previous > moverCount) Array.Clear(movers, moverCount, previous - moverCount);
            // A sweep refresh takes up to five seconds. Hold the last fix between reports without sampling the unit.
            if (Array.IndexOf(movers, following, 0, moverCount) < 0 &&
                (!gmti || following == null || following.trackingInfo == null || Time.timeSinceLevelLoad - following.trackingInfo.lastSpottedTime > 6f ||
                 following.trackingInfo.Observed())) following = null;
        }

        private int CaptureFrame(DynamicMap map, Vector2 target, float radius)
        {
            if (map == null || map.HQ == null || map.mapIcons == null) return 0;
            int count = 0;
            for (int i = 0; i < map.mapIcons.Count && count < exposure.Length; i++)
            {
                if (!Contact(map.mapIcons[i], out UnitMapIcon icon)) continue;
                GlobalPosition p = icon.trackingInfo.lastKnownPosition;
                if (DistSq(p.x, p.z, target.x, target.y) <= radius * radius) exposure[count++] = new Vector2(p.x, p.z);
            }
            return count;
        }

        private int DrawContacts(AvQuadBuffer b, DynamicMap map, bool frozen, Vector2 target, float radius)
        {
            if (map == null || map.HQ == null || map.mapIcons == null) return 0;
            int count = 0;
            Rgba outline = AvInk.Ground.ToRgba(), hostile = AvInk.Hostile.ToRgba();
            int candidates = frozen ? exposureCount : map.mapIcons.Count;
            for (int i = 0; i < candidates && count < 64; i++)
            {
                Vector2 pos;
                if (frozen) pos = exposure[i];
                else
                {
                    if (!Contact(map.mapIcons[i], out UnitMapIcon icon)) continue;
                    GlobalPosition p = icon.trackingInfo.lastKnownPosition;
                    pos = new Vector2(p.x, p.z);
                    if ((pos - target).sqrMagnitude > radius * radius) continue;
                }
                float x = (pos.x - origin.x) / metresPerPixel, y = (pos.y - origin.y) / metresPerPixel;
                if (x < 6f || x > width - 6f || y < 26f || y > height - 6f) continue;
                AvStrokes.Diamond(b, x, y, 4f, 3f, outline);
                AvStrokes.Diamond(b, x, y, 4f, 1.5f, hostile);
                count++;
            }
            return count;
        }
    }
}
