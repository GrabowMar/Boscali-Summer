using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Features.Hud.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed class TapeHud
    {
        private static readonly AccessTools.FieldRef<FlightHud, RawImage> CompassRef = FieldRefs.OrNull<FlightHud, RawImage>("compass");

        private const float TickRise = 0f;
        private const float ChevronStroke = HudStroke.Standard;

        private sealed class Slot
        {
            public RectTransform Holder;
            public AvVector Shape;
            public ScopeText Text;
            public int Beyond = 2;
            public float X = float.NaN, Y = float.NaN;
        }

        private RectTransform canvasRoot, root;
        private Camera ownCam, tapeCam;
        private RawImage compass;
        private CanvasGroup group;
        private readonly Slot[] slots = new Slot[TapeLayout.MaxMarks + 1];
        private readonly TapeMarkSet marks = new TapeMarkSet();
        private readonly string[] heardLabels = new string[TapeLayout.MaxMarks];
        private readonly Vector3[] corners = new Vector3[4];
        private int heardCount, drawnSig = int.MinValue;
        private bool heardPrimed, on, dirty, tapeOk;
        private Transform own;
        private float lastK, jitterDeg, alpha = 1f;
        private Color drawnAlert, drawnCaution, drawnHi, drawnInk;
        private TapeFrame tape;

        public float Boot = 1f;

        internal Transform Root => root;
        internal bool Shown => root != null && root.gameObject.activeSelf;
        internal int MarkCount => marks.Count;
        internal bool TapeFound => tapeOk;

        internal string Describe()
        {
            var s = new System.Text.StringBuilder(96);
            s.Append("tape ").Append(tapeOk ? "ok cx=" + tape.CentreX.ToString("0.#") + " y=" + tape.TickY.ToString("0.#") + " ppd=" + tape.PxPerDeg.ToString("0.###") + " half=" + tape.HalfRangeDeg.ToString("0.#") : "none");
            float heading = own != null ? own.eulerAngles.y : 0f;
            for (int i = 0; i < marks.Count; i++)
            {
                TapeMark m = marks[i];
                float x = TapeBearings.X(m.Abs - heading + jitterDeg, tape, out int beyond);
                s.Append(" | ").Append(m.Label).Append(" abs=").Append(m.Abs.ToString("0")).Append(" x=").Append(x.ToString("0.#")).Append(" beyond=").Append(beyond).Append(m.Low ? " low" : "");
            }
            return s.ToString();
        }

        public void ApplyFx(float a)
        {
            alpha = a;
            if (group != null && group.alpha != a) group.alpha = a;
        }

        public void ApplyGlitch(float jitter) => jitterDeg = jitter;

        public bool Ensure()
        {
            if (root != null && canvasRoot != null) return true;
            root = null;
            if (!NativeRefs.HudCanvas(out _, out Canvas canvas)) return false;
            canvasRoot = (RectTransform)canvas.transform;
            ownCam = CameraOf(canvas);
            VanillaHudStyle.TryHudFont(out TMPro.TMP_FontAsset font, out Material fontMaterial);
            root = CombatAlerts.Holder(BoscaliSummer.Core.Ui.HudLayer.Ensure() ? BoscaliSummer.Core.Ui.HudLayer.Motion : canvasRoot, "BoscaliTape");
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.interactable = group.blocksRaycasts = false;
            group.alpha = alpha;
            for (int i = 0; i < slots.Length; i++)
            {
                var s = new Slot { Holder = CombatAlerts.Holder(root, i < TapeLayout.MaxMarks ? "Mark" : "Sweep") };
                s.Shape = AvVector.Create(s.Holder, "Shape", 8, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
                s.Text = new ScopeText(s.Holder, font, fontMaterial);
                s.Holder.gameObject.SetActive(false);
                slots[i] = s;
            }
            root.gameObject.SetActive(false);
            compass = null;
            lastK = 0f;
            drawnSig = int.MinValue;
            return true;
        }

        private static Camera CameraOf(Canvas canvas)
        {
            Canvas top = canvas.rootCanvas;
            return top.renderMode == RenderMode.ScreenSpaceOverlay ? null : top.worldCamera;
        }

        public void Read(bool show, Aircraft aircraft)
        {
            on = show && aircraft != null;
            if (!on) { heardPrimed = false; marks.Clear(); return; }
            own = aircraft.transform;
            float heading = own.eulerAngles.y;
            marks.Clear();
            if (!tapeOk) { HearNew(); return; }
            if (ScopeFeeds.TryRead(out ThreatScope threat))
            {
                for (int i = 0; i < threat.MissileCount; i++)
                {
                    ThreatMissile m = threat.Missiles[i];
                    if (!m.Live) continue;
                    marks.Add(heading + m.BearingDeg, TapeTone.Warning, TapeLabels.Missile(m.Number), float.IsNaN(m.TtiS) ? 90f : Mathf.Min(m.TtiS, 90f));
                }
                for (int i = 0; i < threat.EmitterCount; i++)
                {
                    ThreatEmitter e = threat.Emitters[i];
                    marks.Add(heading + e.BearingDeg, TapeTone.Caution, e.Lock ? "LOCK" : "SPK", e.Lock ? 100f : 300f + Mathf.Min(e.RangeM * 0.001f, 99f));
                }
            }
            if (ModuleServices.TryGet(out ISquadView squad) && !(squad is Object gone && gone == null) && squad.HuntActive && squad.TryAce(out Aircraft ace, out _) && ace != null)
            {
                Vector3 d = ace.transform.position - own.position;
                marks.Add(TapeBearings.CompassBearing(d.x, d.z), TapeTone.Caution, "ACE", 200f);
            }
            if (ScopeFeeds.TryRead(out DockScope dock)) marks.Add(heading + dock.TankerBearingDeg, TapeTone.Hi, "TKR", 400f);
            if (ScopeFeeds.TryRead(out ApproachScope approach) && approach.HasBearing) marks.Add(heading + approach.BearingDeg, TapeTone.Hi, approach.Pad ? "PAD" : "RWY", 410f);
            if (ScopeFeeds.TryRead(out ObjectiveScope objective) && objective.HasMarker)
                marks.Add(TapeBearings.CompassBearing(objective.X - objective.OwnX, objective.Z - objective.OwnZ), TapeTone.Hi, "OBJ", 500f);
            if (ModuleServices.TryGet(out ILandingZone zone) && !(zone is Object lost && lost == null) && zone.HasLocal && zone.TryGetLocal(out GlobalPosition at))
            {
                Vector3 d = at - aircraft.GlobalPosition();
                marks.Add(TapeBearings.CompassBearing(d.x, d.z), TapeTone.Hi, "LZ", 520f);
            }
            marks.Resolve(heading, tape);
            HearNew();
        }

        private void HearNew()
        {
            bool fresh = false;
            int used = 0;
            for (int i = 0; i < marks.Count && !fresh; i++)
            {
                bool found = false;
                for (int j = 0; j < heardCount && !found; j++)
                    if ((used & (1 << j)) == 0 && ReferenceEquals(heardLabels[j], marks[i].Label)) { used |= 1 << j; found = true; }
                fresh = !found;
            }
            for (int i = 0; i < marks.Count; i++) heardLabels[i] = marks[i].Label;
            heardCount = marks.Count;
            if (fresh && heardPrimed && Boot >= 1f) BoscaliSummer.Core.Fx.VisorSound.Play(BoscaliSummer.Core.Fx.VisorClip.Caret);
            heardPrimed = true;
        }

        public void Frame()
        {
            if (root == null) return;
            float k = canvasRoot.rect.height / 1080f;
            if (k > 0.01f && k != lastK) { root.localScale = new Vector3(k, k, 1f); lastK = k; }
            tapeOk = on && lastK > 0.01f && Measure(out tape);
            bool show = tapeOk;
            if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
            if (!show) return;
            float heading = own != null ? own.eulerAngles.y : 0f;
            VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
            Color alert = palette.Alert, caution = palette.Warning, hi = VanillaHudStyle.InkHi, ink = palette.AllClear;
            bool booting = Boot < 1f;
            int shown = booting ? 0 : marks.Count;
            int sig = marks.Signature() * 31 + shown;
            bool repaint = dirty || sig != drawnSig || alert != drawnAlert || caution != drawnCaution || hi != drawnHi || ink != drawnInk;
            drawnSig = sig; drawnAlert = alert; drawnCaution = caution; drawnHi = hi; drawnInk = ink;
            dirty = false;
            for (int i = 0; i < TapeLayout.MaxMarks; i++)
            {
                Slot s = slots[i];
                if (i >= shown) { if (s.Holder.gameObject.activeSelf) s.Holder.gameObject.SetActive(false); s.Beyond = 2; continue; }
                TapeMark m = marks[i];
                float x = TapeBearings.X(m.Abs - heading + jitterDeg, tape, out int beyond);
                if (!s.Holder.gameObject.activeSelf) s.Holder.gameObject.SetActive(true);
                Place(s, x, tape.TickY);
                Color tone = m.Tone == TapeTone.Warning ? alert : m.Tone == TapeTone.Caution ? caution : hi;
                if (repaint || beyond != s.Beyond)
                {
                    s.Beyond = beyond;
                    Shape(s, beyond, m.Tone);
                    s.Shape.color = tone;
                    s.Text.Begin();
                    bool nav = m.Tone == TapeTone.Hi;
                    s.Text.Draw(System.MemoryExtensions.AsSpan(m.Label), m.LabelDx, m.Low ? TapeLayout.LowLabelDrop : TapeLayout.LabelDrop, HudType.Label, ScopeAlign.Center, nav ? ink : tone, !nav);
                    s.Text.End();
                }
            }

            Slot sweep = slots[TapeLayout.MaxMarks];
            bool sweeping = booting && Boot > 0f;
            if (sweep.Holder.gameObject.activeSelf != sweeping) sweep.Holder.gameObject.SetActive(sweeping);
            if (sweeping)
            {
                float x = tape.CentreX + (Boot * 2f - 1f) * tape.HalfRangeDeg * tape.PxPerDeg;
                Place(sweep, x, tape.TickY);
                if (sweep.Beyond != 0) { sweep.Beyond = 0; Shape(sweep, 0, TapeTone.Warning); sweep.Shape.color = hi; }
            }
        }

        private static void Place(Slot s, float x, float y)
        {
            if (s.X == x && s.Y == y) return;
            s.X = x; s.Y = y;
            s.Holder.anchoredPosition = new Vector2(x, y);
        }

        private static void Shape(Slot s, int beyond, TapeTone tone)
        {
            AvQuadBuffer b = s.Shape.Buffer;
            b.Clear();
            Rgba white = new Rgba(1f, 1f, 1f, 1f);
            float top = -TapeLayout.TriGap, bottom = top - TapeLayout.TriDepth, mid = (top + bottom) * 0.5f, h = TapeLayout.TriHalf;
            if (beyond != 0)
            {
                AvStrokes.Chevron(b, beyond * TapeLayout.ChevronOut * 0.5f, mid, TapeLayout.ChevronSize, beyond > 0 ? 0f : 180f, ChevronStroke, white);
            }
            else if (tone == TapeTone.Warning) b.Add(0f, top, -h, bottom, 0f, bottom + 2.5f, h, bottom, white, white, white, white);
            else if (tone == TapeTone.Caution) AvStrokes.Diamond(b, 0f, mid, h * 0.95f, ChevronStroke, white);
            else
            {
                AvStrokes.Line(b, 0f, top, -h, bottom, ChevronStroke, white);
                AvStrokes.Line(b, 0f, top, h, bottom, ChevronStroke, white);
            }
            s.Shape.Commit();
        }

        private bool Measure(out TapeFrame f)
        {
            f = default;
            if (compass == null)
            {
                compass = NativeRefs.Get(CompassRef, SceneSingleton<FlightHud>.i);
                if (compass == null) return false;
                tapeCam = CameraOf(compass.canvas);
            }
            if (!compass.isActiveAndEnabled || compass.canvasRenderer.GetInheritedAlpha() < 0.05f) return false;
            compass.rectTransform.GetWorldCorners(corners);
            if (!Local(corners[0], out Vector2 bl) || !Local(corners[2], out Vector2 tr)) return false;
            float width = (tr.x - bl.x) / lastK, deg = compass.uvRect.width * 360f;
            if (!(width > 20f) || !(deg > 5f) || !(deg <= 360f)) return false;
            f.CentreX = (bl.x + tr.x) * 0.5f / lastK;
            f.PxPerDeg = width / deg;
            f.HalfRangeDeg = deg * 0.5f;
            f.TickY = bl.y / lastK + TickRise;
            return true;
        }

        private bool Local(Vector3 world, out Vector2 local)
        {
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(tapeCam, world);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRoot, screen, ownCam, out local)) return false;
            local -= canvasRoot.rect.center;
            return true;
        }

        public void Hide()
        {
            on = false;
            if (root != null) root.gameObject.SetActive(false);
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root.gameObject);
            root = null;
            canvasRoot = null;
            group = null;
            compass = null;
            on = false;
        }
    }
}
