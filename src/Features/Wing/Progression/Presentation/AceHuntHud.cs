using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Progression.Presentation
{
    internal sealed class AceHuntHud : MonoBehaviour, ISceneService
    {
        private const float CardS = 7f, CloseM = 8000f, PortraitSize = 40f, PortraitGap = 8f;

        private enum Tone : byte { Ink, Bright, Caution, Warning }
        private struct Tinted { public Graphic Graphic; public Tone Tone; }
        private readonly System.Collections.Generic.List<Tinted> tinted = new System.Collections.Generic.List<Tinted>(16);

        private ISquadView squad;
        private RectTransform canvasRoot, root, card, marker;
        private CanvasGroup cardGroup;
        private TMP_FontAsset font;
        private Material fontMaterial;
        private TMP_Text header, callsign, skillText, lineText, markerLabel;
        private Image portrait;
        private AvVector cardLines, markerLines;

        private float headerW, callsignW, skillW, lineW, stickyContent, lastK;
        private bool aceHave;
        private int lineKey = int.MinValue;
        private string portraitKey, flight = "";
        private int shownHuntId = -1, distanceKey = int.MinValue, markerKey = int.MinValue;
        private bool shown, inLayer;
        private Aircraft aceUnit;
        private string aceHandle;
        private float aceMetres, screenWidth;
        private Color markerBase = Color.white;
        private EnemyWingView shownWing;
        private float introducedAt, nextRefresh;
        private readonly char[] scratch = new char[24];
        private string distance = "";

        public void Configure(ISquadView view) => squad = view;

        private void OnEnable() => HudLayer.Paint += OnPaint;

        private void OnDisable() => HudLayer.Paint -= OnPaint;

        private void Update()
        {
            if (Application.isBatchMode) return;
            float now = Time.unscaledTime;
            if (now >= nextRefresh)
            {
                nextRefresh = now + 0.25f;
                Refresh(now);
            }
            if (root == null || !root.gameObject.activeSelf) return;
            float k = canvasRoot.rect.height / 1080f;
            if (!(k > 0.01f)) return;
            if (k != lastK)
            {
                root.localScale = new Vector3(k, k, 1f);
                lastK = k;
            }
            screenWidth = canvasRoot.rect.width / k;
            Track();
            Animate(now);
        }

        private void Refresh(float now)
        {
            DynamicMap dynamicMap = SceneSingleton<DynamicMap>.i;
            Canvas map = dynamicMap != null ? dynamicMap.maximizedMapCanvas : null;
            if (BoscaliSummer.Core.Game.ForeignMods.HudOverlaysYielded || squad == null || !squad.HuntActive || squad.ActiveEnemyWingIndex < 0 ||
                map != null && map.isActiveAndEnabled ||
                !GameManager.GetLocalPlayer<Player>(out Player player) || player == null ||
                player.Aircraft == null || player.Aircraft.disabled || player.Aircraft.HasEjected() || !Ensure())
            {
                if (root != null) root.gameObject.SetActive(false);
                shown = false;
                TopCentre.CardUp = false;
                return;
            }
            if (shownHuntId != squad.ActiveHuntId)
            {
                shownHuntId = squad.ActiveHuntId;
                introducedAt = now;
                stickyContent = 0f;
            }
            root.gameObject.SetActive(true);
            Recolor();
            EnemyWingView wing = squad.GetEnemyWing(squad.ActiveEnemyWingIndex);
            if (shown && SameWing(shownWing, wing)) return;
            shown = true;
            shownWing = wing;
            string ace = wing.AceName ?? "UNKNOWN";
            int separator = ace.IndexOf(" / ", System.StringComparison.Ordinal);
            string name = separator < 0 ? ace : ace.Substring(0, separator);
            string handle = separator < 0 ? "UNIDENTIFIED" : ace.Substring(separator + 3);
            callsign.text = handle.ToUpperInvariant();
            skillText.text = (wing.Skill ?? "").ToUpperInvariant();
            callsignW = callsign.GetPreferredValues(callsign.text).x;
            skillW = skillText.text.Length > 0 ? skillText.GetPreferredValues(skillText.text).x : 0f;
            flight = AceHuntHudCopy.Flight(wing.WingName, wing.MembersAlive, wing.MemberCount);
            lineKey = int.MinValue;
            int faction = PortraitFactions.OpposingLocal;
            string key = ace + "|" + faction;
            if (portraitKey != key)
            {
                portraitKey = key;

                portrait.sprite = WingLink.PersonnelPortrait(name, separator < 0 ? "" : handle, PortraitRole.Pilot, faction);
                portrait.enabled = portrait.sprite != null;
            }
        }

        private static bool SameWing(EnemyWingView a, EnemyWingView b) =>
            a.Tier == b.Tier && a.MembersAlive == b.MembersAlive && a.MemberCount == b.MemberCount &&
            a.Returns == b.Returns && a.AbilityMask == b.AbilityMask &&
            a.Symbol == b.Symbol && a.WingName == b.WingName && a.AceName == b.AceName &&
            a.Skill == b.Skill && a.Status == b.Status;

        private bool Ensure()
        {
            bool layer = HudLayer.Enabled && HudLayer.Ensure();
            if (root != null)
            {
                if (layer == inLayer) return true;
                ResetForScene();
            }
            inLayer = layer;
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            Canvas canvas = hud != null && hud.iconLayer != null && hud.iconLayer.gameObject.activeInHierarchy ? hud.iconLayer.GetComponentInParent<Canvas>() : null;
            if (canvas == null) return false;
            canvasRoot = (RectTransform)canvas.transform;
            VanillaHudStyle.TryHudFont(out font, out fontMaterial);
            tinted.Clear();
            root = Holder(layer ? HudLayer.Motion : canvasRoot, "Boscali Ace Hunt", 0f, 0f, 0f, 0f);
            lastK = 0f;

            shown = false;
            portraitKey = null;
            distanceKey = markerKey = lineKey = int.MinValue;

            card = Holder(root, "Ace Card", 0f, 0f, TopCentre.Width, TopCentre.CardHeight);
            cardGroup = card.gameObject.AddComponent<CanvasGroup>();
            cardGroup.blocksRaycasts = false;
            cardLines = AvVector.Create(Holder(card, "Lines", 0f, 0f, 0f, 0f), "Lines", 16, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            portrait = ImageBox(card, 0f, 0f, PortraitSize);
            header = Label(card, "ENEMY ACE", TopCentre.LabelPt, HudStep.Label, Tone.Caution, false, true);
            headerW = header.GetPreferredValues(header.text).x;
            callsign = Label(card, "", TopCentre.NamePt, HudStep.Emphasis, Tone.Bright, false);
            skillText = Label(card, "", TopCentre.LabelPt, HudStep.Label, Tone.Ink, true, true);
            lineText = Label(card, "", TopCentre.DetailPt, HudStep.Body, Tone.Ink, false);
            lineText.overflowMode = TextOverflowModes.Ellipsis;

            marker = Holder(root, "Ace Marker", 0f, 0f, 0f, 0f);
            markerLines = AvVector.Create(marker, "Lines", 24, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            markerLabel = MarkerLabel(marker);
            marker.gameObject.SetActive(false);

            Recolor();
            return true;
        }

        private void Animate(float now)
        {
            if (TopCentre.LineUp && now - introducedAt < CardS) introducedAt += Time.unscaledDeltaTime;
            float t = now - introducedAt;
            float enter = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / TopCentre.EnterS));
            float exit = Mathf.Clamp01((t - CardS) / TopCentre.ExitS);
            bool cardUp = exit < 1f && !TopCentre.LineUp;
            if (card.gameObject.activeSelf != cardUp) card.gameObject.SetActive(cardUp);
            TopCentre.CardUp = cardUp;
            if (!cardUp) return;
            cardGroup.alpha = enter * (1f - exit);
            bool calm = AvFxDriver.ReducedMotion;
            header.alpha = calm || TopCentre.Lit(t, TopCentre.UrgentHz) || t >= TopCentre.OnsetS ? 1f : 0.15f;
            callsign.maxVisibleCharacters = calm ? 999 : Mathf.Clamp((int)(t / TopCentre.TypeS), 0, 999);

            float portraitW = portrait.enabled ? PortraitSize + PortraitGap : 0f;
            float row1 = headerW + TopCentre.WordGap + callsignW + (skillW > 0f ? TopCentre.CallGap + skillW : 0f);
            float content = portraitW + Mathf.Max(row1, lineW);
            if (content > stickyContent) stickyContent = content;
            float w = TopCentre.BoxWidth(stickyContent), h = TopCentre.CardHeight;
            float x = ModuleServices.TryGet(out IHudBoard board) && board.TryGetScreenBox(out float l, out float tp, out float r, out float b)
                ? TopCentre.LaneShift(Screen.width, Screen.height, w, TopCentre.LineTop - TopCentre.Lift, h, l, tp, r, b) : 0f;
            card.anchoredPosition = new Vector2(x, 540f - TopCentre.LineTop - h * 0.5f + TopCentre.Lift);
            card.sizeDelta = new Vector2(w, h);
            float left = -w * 0.5f + TopCentre.Pad, textLeft = left + portraitW, right = w * 0.5f - TopCentre.Pad;
            float row1Y = h * 0.5f - TopCentre.RowTop - TopCentre.RowHeight * 0.5f, row2Y = row1Y - TopCentre.RowHeight * 0.5f - 2f - HudType.BodyRow * 0.5f;
            if (portrait.enabled) { portrait.rectTransform.anchoredPosition = new Vector2(left + PortraitSize * 0.5f, 0f); }
            Place(header.rectTransform, textLeft, row1Y, headerW + 8f, TopCentre.LabelPt * 1.5f);
            Place(callsign.rectTransform, textLeft + headerW + TopCentre.WordGap, row1Y, callsignW + 8f, TopCentre.NamePt * 1.5f);
            Place(skillText.rectTransform, right, row1Y, skillW + 8f, TopCentre.LabelPt * 1.5f);
            Place(lineText.rectTransform, textLeft, row2Y, right - textLeft, TopCentre.DetailPt * 1.5f);

            AvQuadBuffer lines = cardLines.Buffer;
            lines.Clear();
            Rgba ink = VanillaHudStyle.Colours.Warning.ToRgba();
            const float flank = 40f, gap = 6f;
            float ruleY = row1Y, leftEdge = -w * 0.5f, rightEdge = w * 0.5f;
            AvStrokes.Fill(lines, leftEdge - flank, ruleY - 0.5f, flank + TopCentre.Pad - gap, 1f, ink.WithAlpha(HudInk.LineMid));
            AvStrokes.Fill(lines, rightEdge - TopCentre.Pad + gap, ruleY - 0.5f, flank + TopCentre.Pad - gap, 1f, ink.WithAlpha(HudInk.LineMid));
            cardLines.Commit();
        }

        private static void Place(RectTransform rect, float x, float y, float w, float h)
        {
            var p = new Vector2(x, y);
            if (rect.anchoredPosition != p) rect.anchoredPosition = p;
            var s = new Vector2(w, h);
            if (rect.sizeDelta != s) rect.sizeDelta = s;
        }

        private void Track()
        {
            CameraStateManager state = SceneSingleton<CameraStateManager>.i;
            Camera cam = state != null ? state.mainCamera : null;
            Aircraft ace = null, me = null;
            string handle = null;
            bool have = cam != null && squad != null && squad.TryAce(out ace, out handle) && GameManager.GetLocalAircraft(out me) && me != null;
            aceHave = have;
            if (!have)
            {
                if (marker.gameObject.activeSelf) marker.gameObject.SetActive(false);
                WriteLine(false);
                return;
            }
            float metres = Vector3.Distance(ace.transform.position, me.transform.position);
            AvUnits units = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric ? AvUnits.Metric : AvUnits.Imperial;
            int key = (int)(metres / 100f) * 2 + (units == AvUnits.Imperial ? 1 : 0);
            if (key != distanceKey)
            {
                distanceKey = key;
                distance = new string(scratch, 0, AvUnitTable.DistanceReading(scratch, 0, metres, units)).ToUpperInvariant();
            }
            WriteLine(true);
            aceUnit = ace; aceHandle = handle; aceMetres = metres;

            if (!inLayer || !HudLayer.Enabled) Paint(cam, default, false);
        }

        private void OnPaint(HudView view)
        {
            if (!inLayer || !HudLayer.Enabled || !aceHave || !view.Valid || aceUnit == null || root == null || !root.gameObject.activeSelf || !(lastK > 0.01f)) return;
            Paint(view.Cam, view, true);
        }

        private void WriteLine(bool known)
        {
            int key = known ? distanceKey : -1;
            if (key == lineKey) return;
            lineKey = key;
            string text = AceHuntHudCopy.Line(flight, known ? distance : null);
            lineText.text = text;
            lineW = text.Length > 0 ? lineText.GetPreferredValues(text).x : 0f;
        }

        private void Paint(Camera cam, HudView view, bool layer)
        {
            if (aceUnit == null) return;
            Vector3 world = aceUnit.transform.position;
            string handle = aceHandle;
            bool close = aceMetres <= CloseM;
            float hw = screenWidth * 0.5f, hh = 540f, margin = 60f, x, y;
            bool front;
            if (layer)
            {
                front = view.Project(world, out Vector2 c);
                x = c.x / lastK; y = c.y / lastK;
            }
            else
            {
                float k = 1080f / Mathf.Max(1f, Screen.height);
                Vector3 s = cam.WorldToScreenPoint(world);
                front = cam.transform.InverseTransformPoint(world).z > 0f;
                x = (s.x - Screen.width * 0.5f) * k; y = (s.y - Screen.height * 0.5f) * k;
            }
            bool onScreen = front && Mathf.Abs(x) < hw - margin && Mathf.Abs(y) < hh - margin;
            if (marker.gameObject.activeSelf != onScreen) marker.gameObject.SetActive(onScreen);
            if (!onScreen) return;
            var white = new Rgba(1f, 1f, 1f, 1f);

            Rgba ranged = HudInk.Range(markerBase.ToRgba(), aceMetres);
            Color ink = AvTheme.Unity(ranged);
            if (markerLines.color != ink) markerLines.color = ink;
            if (markerLabel.color != ink) markerLabel.color = ink;
            AvQuadBuffer b = markerLines.Buffer;
            b.Clear();
            float r = AvFxDriver.ReducedMotion ? 16f : 16f * (1f + 0.1f * Mathf.Sin(Time.unscaledTime * 2f * Mathf.PI));
            AvStrokes.Diamond(b, x, y, r, TopCentre.Stroke, white);
            AvStrokes.Diamond(b, x, y, r + 6f, TopCentre.Stroke, white.WithAlpha(close ? HudInk.LineMid : HudInk.LineLow));
            RectTransform label = markerLabel.rectTransform;
            label.pivot = new Vector2(0f, 0.5f);
            label.anchoredPosition = new Vector2(x + r + 14f, y);
            Words(handle);
            markerLines.Commit();
        }

        private void Words(string handle)
        {
            int key = distanceKey + shownHuntId * 7919;
            if (key == markerKey) return;
            markerKey = key;
            markerLabel.text = "ACE  " + (handle ?? "").ToUpperInvariant() + "  " + distance;
        }

        private static RectTransform Holder(RectTransform parent, string name, float x, float y, float w, float h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }

        private TMP_Text Label(RectTransform parent, string text, float size, HudStep step, Tone tone, bool rightAligned, bool bold = false)
        {
            TextMeshProUGUI label = HudText.Make(parent, "Label", font, fontMaterial, rightAligned ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft, size, TextOverflowModes.Ellipsis);
            RectTransform rect = label.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(rightAligned ? 1f : 0f, 0.5f);
            rect.sizeDelta = new Vector2(size * 12f, size * 1.5f);
            label.text = text;
            label.richText = false;
            label.characterSpacing = HudType.Tracking(step);
            if (HudType.Bold(step, bold)) label.fontStyle |= FontStyles.Bold;
            Tint(label, tone);
            return label;
        }

        private TMP_Text MarkerLabel(RectTransform parent)
        {
            TextMeshProUGUI label = HudText.Make(parent, "Label", font, fontMaterial, TextAlignmentOptions.MidlineLeft, TopCentre.LabelPt, TextOverflowModes.Ellipsis);
            RectTransform rect = label.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(320f, TopCentre.LabelPt * 1.5f);
            label.richText = false;
            label.characterSpacing = HudType.Tracking(HudStep.Label);
            label.fontStyle |= FontStyles.Bold;
            return label;
        }

        private static Image ImageBox(RectTransform parent, float x, float y, float size)
        {
            var go = new GameObject("Image", typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.preserveAspect = true;
            image.raycastTarget = false;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(size, size);
            return image;
        }

        private void Tint(Graphic graphic, Tone tone) => tinted.Add(new Tinted { Graphic = graphic, Tone = tone });

        private void Recolor()
        {
            VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
            if (markerLabel != null)
            {
                markerBase = palette.Warning;
                Material markerGlow = VanillaHudStyle.Glow(fontMaterial, markerBase);
                if (markerGlow != null && markerLabel.fontSharedMaterial != markerGlow) markerLabel.fontSharedMaterial = markerGlow;
            }
            for (int i = 0; i < tinted.Count; i++)
            {
                Tinted t = tinted[i];
                if (t.Graphic == null) continue;
                Color c = t.Tone == Tone.Warning ? palette.Alert : t.Tone == Tone.Caution ? palette.Warning : t.Tone == Tone.Bright ? VanillaHudStyle.InkHi : palette.AllClear;
                if (t.Graphic.color == c) continue;
                t.Graphic.color = c;
                if (t.Graphic is TMP_Text text)
                {
                    Material glow = VanillaHudStyle.Glow(fontMaterial, c);
                    if (glow != null && text.fontSharedMaterial != glow) text.fontSharedMaterial = glow;
                }
            }
        }

        public void ResetForScene()
        {
            if (root != null) Destroy(root.gameObject);
            root = card = marker = null;
            canvasRoot = null;
            tinted.Clear();
            portraitKey = null;
            shownHuntId = -1;
            distanceKey = markerKey = lineKey = int.MinValue;
            TopCentre.CardUp = false;
            aceHave = false;
            aceUnit = null;
            shown = false;
            introducedAt = 0f;
            nextRefresh = 0f;
            stickyContent = 0f;
        }

        private void OnDestroy() => ResetForScene();
    }

    internal static class AceHuntHudCopy
    {
        public static string Flight(string wingName, int alive, int members)
        {
            string wing = string.IsNullOrEmpty(wingName) ? "" : wingName.ToUpperInvariant();
            string up = members > 0 ? alive + "/" + members : "";
            return wing.Length > 0 && up.Length > 0 ? wing + " · " + up : wing + up;
        }

        public static string Line(string flight, string range)
        {
            string line = flight ?? "";
            if (!string.IsNullOrEmpty(range)) line += (line.Length > 0 ? " · " : "") + range;
            return line;
        }
    }
}
