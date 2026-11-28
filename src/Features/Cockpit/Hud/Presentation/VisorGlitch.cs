using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal static class VisorGlitch
    {
        public const string UiShader = "NOA/UI/VisorGlitch";
        private static readonly int FxId = Shader.PropertyToID("_BH_Fx"), Tear0Id = Shader.PropertyToID("_BH_Tear0"), Tear1Id = Shader.PropertyToID("_BH_Tear1"), Tear2Id = Shader.PropertyToID("_BH_Tear2"),
            ChromaId = Shader.PropertyToID("_BH_Chroma"), DropId = Shader.PropertyToID("_BH_Drop"), BarsId = Shader.PropertyToID("_BH_Bars"), Calm0Id = Shader.PropertyToID("_BH_Calm0"), Calm1Id = Shader.PropertyToID("_BH_Calm1");
        private static readonly Vector4 NoRect = new Vector4(2f, 2f, -1f, -1f);
        private static readonly Vector3[] corners = new Vector3[4];
        private static readonly List<Transform> roots = new List<Transform>(8);
        private static readonly List<Graphic> graphics = new List<Graphic>(512);
        private static Material ui;
        private static float nextResolve, nextScan;
        private static bool live, dirty;
        private static RectTransform calmPage;

        internal static bool Disabled { get; private set; }

        internal static void SetDisabled(bool disabled)
        {
            if (Disabled == disabled) return;
            Disabled = disabled;
            Off();
            if (ui != null)
            {
                for (int r = 0; r < roots.Count; r++)
                {
                    if (roots[r] == null) continue;
                    roots[r].GetComponentsInChildren(true, graphics);
                    for (int i = 0; i < graphics.Count; i++) if (IsLineArt(graphics[i]) && graphics[i].material == ui) graphics[i].material = null;
                }
                graphics.Clear();
                nextScan = 0f;
                dirty = true;
            }
            BoscaliSummer.Core.Game.VanillaHudStyle.UseStockText(disabled);
        }

        public static bool Ready
        {
            get
            {
                if (Disabled) return false;
                if (ui != null) return true;
                if (Time.unscaledTime < nextResolve) return false;
                nextResolve = Time.unscaledTime + 5f;
                Shader shader = AvBundle.Shader(UiShader);
                if (shader == null || AvBundle.Shader(BoscaliSummer.Core.Game.VanillaHudStyle.GlitchTextShader) == null) return false;
                ui = new Material(shader) { name = "Boscali visor glitch", hideFlags = HideFlags.HideAndDontSave };
                return true;
            }
        }

        internal static Material LineArt => ui;

        public static void Attach(Transform root)
        {
            if (root == null || roots.Contains(root)) return;
            roots.Add(root);
            dirty = true;
        }

        public static void Rescan() => dirty = true;

        private static bool IsLineArt(Graphic graphic) =>
            graphic != null && !(graphic is TMP_Text) && !(graphic is TMP_SubMeshUI) &&
            graphic.GetComponentInParent<VisorGlitchExempt>() == null;

        public static void Scan(float now)
        {
            if (!Ready || (!dirty && !live) || now < nextScan) return;
            nextScan = now + 0.5f;
            dirty = false;
            Material stock = Graphic.defaultGraphicMaterial;
            for (int r = roots.Count - 1; r >= 0; r--)
            {
                Transform root = roots[r];
                if (root == null) { roots.RemoveAt(r); continue; }
                root.GetComponentsInChildren(true, graphics);
                for (int i = 0; i < graphics.Count; i++)
                {
                    Graphic g = graphics[i];
                    if (!IsLineArt(g)) continue;
                    if (g.material == stock) g.material = ui;
                }
            }
            graphics.Clear();
        }

        public static void Drive(VisorFx fx)
        {
            if (!Ready) return;
            if (!fx.Glitching)
            {
                if (live) { Shader.SetGlobalVector(FxId, Vector4.zero); live = false; }
                return;
            }
            if (!live) nextScan = 0f;
            live = true;
            ApplyCalm();
            float[] t = fx.Tear;
            Shader.SetGlobalVector(FxId, new Vector4(1f, fx.Clock, fx.Seed, 0f));
            Shader.SetGlobalVector(Tear0Id, new Vector4(t[0], t[1], t[2], t[3]));
            Shader.SetGlobalVector(Tear1Id, new Vector4(t[4], t[5], t[6], t[7]));
            Shader.SetGlobalVector(Tear2Id, new Vector4(t[8], t[9], t[10], t[11]));
            Shader.SetGlobalVector(ChromaId, new Vector4(fx.Split, fx.Fine, fx.Roll, 0f));
            Shader.SetGlobalVector(DropId, new Vector4(fx.DropDensity, fx.DropFloor, fx.Flick, fx.Seed * 0.37f));
            Shader.SetGlobalVector(BarsId, new Vector4(fx.BarStrength, fx.BarPos, fx.BarGap, fx.BarJitter));
        }

        private static readonly Vector4 CentreCalm = new Vector4(0.31f, 0.10f, 0.71f, 0.62f);

        public static void SetCalm(RectTransform scopePage) => calmPage = scopePage;

        private static void ApplyCalm()
        {
            Shader.SetGlobalVector(Calm0Id, CentreCalm);
            Shader.SetGlobalVector(Calm1Id, ScreenRect(calmPage));
        }

        private static Vector4 ScreenRect(RectTransform rt)
        {
            if (rt == null || !rt.gameObject.activeInHierarchy || Screen.width <= 0) return NoRect;
            rt.GetWorldCorners(corners);
            float w = Screen.width, h = Screen.height;
            return new Vector4(corners[0].x / w, 1f - corners[1].y / h, corners[2].x / w, 1f - corners[0].y / h);
        }

        private static Material staticMat;
        private static GameObject staticGo;

        public static void ShowStatic(bool on)
        {
            if (!Ready) return;
            if (!on)
            {
                if (staticGo != null && staticGo.activeSelf) staticGo.SetActive(false);
                return;
            }
            if (staticGo == null)
            {
                if (!NativeRefs.HudCanvas(out _, out Canvas canvas)) return;
                if (staticMat == null)
                {
                    staticMat = new Material(ui) { name = "Boscali visor static", hideFlags = HideFlags.HideAndDontSave };
                    staticMat.SetFloat("_BH_Static", 1f);
                }
                staticGo = new GameObject("BoscaliVisorStatic", typeof(RectTransform), typeof(CanvasRenderer), typeof(VisorStaticGraphic));
                var rt = (RectTransform)staticGo.transform;
                rt.SetParent(canvas.transform, false);
                rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero; rt.localScale = Vector3.one;
                Graphic g = staticGo.GetComponent<Graphic>();
                g.raycastTarget = false;
                g.material = staticMat;
            }
            if (!staticGo.activeSelf) staticGo.SetActive(true);
            Transform tr = staticGo.transform;
            if (tr.parent != null && tr.GetSiblingIndex() != tr.parent.childCount - 1) tr.SetAsLastSibling();
        }

        public static void Off()
        {
            if (live) { Shader.SetGlobalVector(FxId, Vector4.zero); live = false; }
            if (staticGo != null && staticGo.activeSelf) staticGo.SetActive(false);
        }
    }

    internal sealed class VisorGlitchExempt : MonoBehaviour { }

    internal sealed class VisorStaticGraphic : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            var v = UIVertex.simpleVert;
            v.color = Color.white;
            v.position = new Vector3(r.xMin, r.yMin); vh.AddVert(v);
            v.position = new Vector3(r.xMin, r.yMax); vh.AddVert(v);
            v.position = new Vector3(r.xMax, r.yMax); vh.AddVert(v);
            v.position = new Vector3(r.xMax, r.yMin); vh.AddVert(v);
            vh.AddTriangle(0, 1, 2);
            vh.AddTriangle(2, 3, 0);
        }
    }
}
