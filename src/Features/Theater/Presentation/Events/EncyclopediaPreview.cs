using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Theater.Presentation.Events;

/// <summary>
/// Off-screen orthographic 3D scale model turntable for Encyclopedia unit recognition cards.
/// Zero physics/colliders, LOD0 only, fog disabled while rendering, drag-to-orbit + preset angles.
/// </summary>
internal sealed class EncyclopediaPreview
{
    public enum PresetView : byte { ThreeQuarter = 0, Port = 1, Plan = 2, HeadOn = 3 }

    private const int PreviewLayer = 31;
    private const int MeshLimit = 256;
    private const float Margin = 1.15f;
    private static readonly Vector3 Park = new Vector3(0f, -4000f, 0f);

    private readonly RawImage output;
    private readonly RenderTexture texture;
    private readonly Camera cam;
    private readonly Light keyLight;
    private GameObject model;
    private GameObject loadedPrefab;
    private Bounds bounds;
    private float yaw = 315f, pitch = 22f, aspect = 2f;
    private PresetView currentPreset = PresetView.ThreeQuarter;
    private bool usingPreset = true;

    public float SpanMetres { get; private set; }
    public bool HasModel => model != null;
    public PresetView? ActivePreset => usingPreset ? currentPreset : null;

    public string AngleReadout => usingPreset
        ? currentPreset switch
        {
            PresetView.Port => "PORT · 270°",
            PresetView.Plan => "PLAN · +90°",
            PresetView.HeadOn => "HEAD-ON · 000°",
            _ => "3-QTR · 315°",
        }
        : "BRG " + Mathf.RoundToInt(yaw).ToString("000", CultureInfo.InvariantCulture) + "° · EL " +
          Mathf.RoundToInt(pitch).ToString("+0;-0;0", CultureInfo.InvariantCulture) + "°";

    public EncyclopediaPreview(RawImage target, int texW = 768, int texH = 384)
    {
        output = target;
        texture = new RenderTexture(texW, texH, 16, RenderTextureFormat.ARGB32)
        {
            name = "BoscaliEncyclopediaPreview",
            antiAliasing = 4,
            useMipMap = false,
        };
        texture.Create();
        if (!FxRtPool.Own(texture))
        {
            texture.Release();
            UnityEngine.Object.Destroy(texture);
            texture = null;
        }
        if (output != null) output.texture = texture;

        var camGo = new GameObject("EncyclopediaPreviewCamera", typeof(Camera));
        cam = camGo.GetComponent<Camera>();
        cam.enabled = false;
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.cullingMask = 1 << PreviewLayer;
        cam.targetTexture = texture;

        var lightGo = new GameObject("EncyclopediaPreviewLight", typeof(Light));
        keyLight = lightGo.GetComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.55f;
        keyLight.color = Color.white;
        keyLight.cullingMask = 1 << PreviewLayer;
    }

    public bool Load(GameObject prefab, bool resetAngle = true)
    {
        if (ReferenceEquals(prefab, loadedPrefab) && model != null)
        {
            if (resetAngle) Look(PresetView.ThreeQuarter);
            else Render();
            return true;
        }

        ClearModel();
        loadedPrefab = prefab;
        SpanMetres = 0f;
        if (prefab == null || texture == null) return false;

        var excluded = new HashSet<Renderer>();
        foreach (LODGroup group in prefab.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
                foreach (Renderer r in lods[i].renderers)
                    if (r != null) excluded.Add(r);
        }

        Renderer[] source = prefab.GetComponentsInChildren<Renderer>(true);
        if (!CopyMeshes(prefab.transform, source, excluded, activeOnly: true) &&
            !CopyMeshes(prefab.transform, source, excluded, activeOnly: false))
        {
            ClearModel();
            loadedPrefab = null;
            return false;
        }

        if (resetAngle) Look(PresetView.ThreeQuarter);
        else Render();
        return true;
    }

    public void Look(PresetView preset)
    {
        currentPreset = preset;
        usingPreset = true;
        yaw = preset switch
        {
            PresetView.HeadOn => 0f,
            PresetView.ThreeQuarter => 315f,
            _ => 270f,
        };
        pitch = preset switch
        {
            PresetView.Plan => 89.5f,
            PresetView.ThreeQuarter => 22f,
            _ => 0f,
        };
        Render();
    }

    public void Orbit(float deltaYawDeg, float deltaPitchDeg)
    {
        if (model == null) return;
        usingPreset = false;
        yaw = Mathf.Repeat(yaw + deltaYawDeg, 360f);
        pitch = Mathf.Clamp(pitch + deltaPitchDeg, -35f, 89.5f);
        Render();
    }

    public void SetAspect(float next)
    {
        next = Mathf.Clamp(next, 0.5f, 6f);
        if (Mathf.Abs(next - aspect) < 0.01f) return;
        aspect = next;
        Render();
    }

    public void Render()
    {
        if (texture == null || model == null || cam == null) return;
        float yawRad = yaw * Mathf.Deg2Rad;
        float pitchRad = pitch * Mathf.Deg2Rad;
        var flat = new Vector3(Mathf.Sin(yawRad), 0f, Mathf.Cos(yawRad));
        Vector3 toCam = flat * Mathf.Cos(pitchRad) + Vector3.up * Mathf.Sin(pitchRad);
        Quaternion look = Quaternion.LookRotation(-toCam, pitch > 88.5f ? -flat : Vector3.up);

        Vector3 right = look * Vector3.right;
        Vector3 up = look * Vector3.up;
        Vector3 e = bounds.extents;
        float halfW = 0f, halfH = 0f;
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
            halfW = Mathf.Max(halfW, Mathf.Abs(Vector3.Dot(corner, right)));
            halfH = Mathf.Max(halfH, Mathf.Abs(Vector3.Dot(corner, up)));
        }

        float size = Mathf.Max(0.05f, Mathf.Max(halfH, halfW / aspect) * Margin);
        float radius = Mathf.Max(0.05f, e.magnitude);
        cam.orthographicSize = size;
        cam.aspect = aspect;
        cam.transform.SetPositionAndRotation(bounds.center + toCam * (radius + 1f), look);
        cam.nearClipPlane = 0.01f;
        cam.farClipPlane = radius * 2f + 2f;
        cam.backgroundColor = AvInk.Inert.WithAlpha(1f);

        keyLight.transform.rotation = look * Quaternion.Euler(30f, 26f, 0f);
        keyLight.color = Color.Lerp(Color.white, AvInk.Ink, 0.25f);

        bool prevFog = RenderSettings.fog;
        RenderSettings.fog = false;
        try { cam.Render(); }
        finally { RenderSettings.fog = prevFog; }
        SpanMetres = size * 2f * aspect;
    }

    private bool CopyMeshes(Transform root, Renderer[] source, HashSet<Renderer> excluded, bool activeOnly)
    {
        ClearModel();
        model = new GameObject("EncyclopediaMeshCopy");
        model.layer = PreviewLayer;
        model.transform.position = Park;
        bool hasBounds = false;
        int copied = 0;

        for (int i = 0; i < source.Length; i++)
        {
            Renderer r = source[i];
            if (r == null || !r.enabled || excluded.Contains(r) || copied >= MeshLimit) continue;
            if (activeOnly && !ActiveUnder(r.transform, root)) continue;

            Mesh mesh = r is SkinnedMeshRenderer skin ? skin.sharedMesh
                : r.TryGetComponent(out MeshFilter mf) ? mf.sharedMesh : null;
            if (mesh == null || mesh.vertexCount == 0) continue;

            Material[] mats = r.sharedMaterials;
            bool anyMat = false;
            for (int m = 0; m < mats.Length; m++)
                if (mats[m] != null) { anyMat = true; break; }
            if (!anyMat) continue;

            var part = new GameObject("Part", typeof(MeshFilter), typeof(MeshRenderer));
            part.layer = PreviewLayer;
            part.transform.SetParent(model.transform, false);
            part.transform.SetLocalPositionAndRotation(
                root.InverseTransformPoint(r.transform.position),
                Quaternion.Inverse(root.rotation) * r.transform.rotation);

            Vector3 rScale = root.lossyScale;
            Vector3 pScale = r.transform.lossyScale;
            part.transform.localScale = new Vector3(
                pScale.x / Mathf.Max(0.0001f, Mathf.Abs(rScale.x)),
                pScale.y / Mathf.Max(0.0001f, Mathf.Abs(rScale.y)),
                pScale.z / Mathf.Max(0.0001f, Mathf.Abs(rScale.z)));

            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer copy = part.GetComponent<MeshRenderer>();
            copy.sharedMaterials = mats;
            copy.shadowCastingMode = ShadowCastingMode.Off;
            copy.receiveShadows = false;

            if (!hasBounds) { bounds = copy.bounds; hasBounds = true; }
            else bounds.Encapsulate(copy.bounds);
            copied++;
        }

        return hasBounds;
    }

    private static bool ActiveUnder(Transform part, Transform root)
    {
        for (Transform t = part; t != null && t != root; t = t.parent)
            if (!t.gameObject.activeSelf) return false;
        return true;
    }

    private void ClearModel()
    {
        if (model == null) return;
        model.SetActive(false);
        UnityEngine.Object.Destroy(model);
        model = null;
    }

    public void Dispose()
    {
        ClearModel();
        loadedPrefab = null;
        SpanMetres = 0f;
        if (output != null) output.texture = null;
        if (cam != null) cam.targetTexture = null;
        if (texture != null)
        {
            FxRtPool.Disown(texture);
            texture.Release();
            UnityEngine.Object.Destroy(texture);
        }
        if (keyLight != null)
        {
            keyLight.enabled = false;
            UnityEngine.Object.Destroy(keyLight.gameObject);
        }
        if (cam != null) UnityEngine.Object.Destroy(cam.gameObject);
    }
}

/// <summary>
/// Interactive Kit v2 3D model turntable plate with mouse-drag orbit, angle &amp; scale readouts,
/// and 4 orthographic preset buttons.
/// </summary>
internal sealed class EncyclopediaPreviewPlate : AvPart
{
    private const float ControlBarH = 26f;
    private static readonly string[] PresetLabels = { "3-QTR", "PORT", "PLAN", "HEAD-ON" };

    private readonly float plateHeight;
    private readonly AvFrame frame;
    private readonly Image plateBack;
    private readonly RawImage raw;
    private readonly TMP_Text emptyLabel, angleLabel, spanLabel, dragHint;
    private readonly AvControl[] presetBtns = new AvControl[4];
    private readonly EncyclopediaPreview preview;

    public EncyclopediaPreviewPlate(RectTransform parent, string name, float height, int texW = 768, int texH = 384)
    {
        plateHeight = height;
        Rect = AvLay.Child(parent, name);

        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f;
        frame.Stroke = 1f;
        frame.Bracket = 4f;
        AvLay.Fill(frame.rectTransform);

        plateBack = AvLay.Solid(Rect, "Back", AvTheme.SurfaceSunken);
        var rawGo = new GameObject("Render", typeof(RectTransform), typeof(CanvasRenderer));
        rawGo.transform.SetParent(Rect, false);
        raw = rawGo.AddComponent<RawImage>();
        raw.raycastTarget = true;

        var dragger = rawGo.AddComponent<OrbitDragHandler>();
        dragger.OnOrbit = OnDragOrbit;

        preview = new EncyclopediaPreview(raw, texW, texH);

        emptyLabel = AvText.Make(Rect, "Empty", AvTextRole.Micro, "NO 3D PLATE AVAILABLE", TextAlignmentOptions.Center);
        angleLabel = AvText.Make(Rect, "Angle", AvTextRole.Micro, string.Empty, TextAlignmentOptions.TopLeft);
        spanLabel = AvText.Make(Rect, "Span", AvTextRole.Micro, string.Empty, TextAlignmentOptions.TopRight);
        dragHint = AvText.Make(Rect, "DragHint", AvTextRole.Micro, "DRAG TO ORBIT", TextAlignmentOptions.BottomRight);
        emptyLabel.raycastTarget = angleLabel.raycastTarget = spanLabel.raycastTarget = dragHint.raycastTarget = false;

        for (int i = 0; i < 4; i++)
        {
            var view = (EncyclopediaPreview.PresetView)i;
            presetBtns[i] = AvControl.Make(Rect, new AvControl.Spec(PresetLabels[i], () => SetPreset(view), AvButtonStyle.Quiet));
            presetBtns[i].SingleLine();
            presetBtns[i].Cue = AvUiCue.Press;
        }

        Restyle();
        SyncReadouts();
    }

    public void ShowUnit(EncyclopediaUnitRecord unit, bool resetAngle = true)
    {
        bool ok = unit != null && preview.Load(unit.Prefab, resetAngle);
        raw.enabled = ok;
        AvBind.Active(emptyLabel, !ok);
        SyncReadouts();
    }

    public void RefreshRender() => preview.Render();

    public void Dispose() => preview.Dispose();

    private void SetPreset(EncyclopediaPreview.PresetView view)
    {
        preview.Look(view);
        SyncReadouts();
    }

    private void OnDragOrbit(Vector2 delta)
    {
        if (!preview.HasModel) return;
        preview.Orbit(delta.x * 0.55f, delta.y * 0.42f);
        SyncReadouts();
    }

    private void SyncReadouts()
    {
        bool has = preview.HasModel;
        AvText.Set(angleLabel, has ? preview.AngleReadout : string.Empty);
        AvText.Set(spanLabel, has && preview.SpanMetres > 0.1f
            ? "FRAME " + preview.SpanMetres.ToString("0.0", CultureInfo.InvariantCulture) + " M"
            : string.Empty);
        AvBind.Active(dragHint, has);
        EncyclopediaPreview.PresetView? active = preview.ActivePreset;
        for (int i = 0; i < presetBtns.Length; i++)
        {
            presetBtns[i].Interactable = has;
            presetBtns[i].Latched = has && active.HasValue && (int)active.Value == i;
        }
    }

    public override float Measure(float width) => plateHeight + ControlBarH + 6f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float innerW = Mathf.Max(20f, s.W - 2f);
        AvLay.Place(plateBack.rectTransform, 1f, 1f, innerW, plateHeight);
        AvLay.Place(raw.rectTransform, 1f, 1f, innerW, plateHeight);
        AvLay.Place(emptyLabel.rectTransform, 8f, (plateHeight - 20f) * 0.5f, innerW - 16f, 20f);
        AvLay.Place(angleLabel.rectTransform, 8f, 6f, innerW * 0.55f, 16f);
        AvLay.Place(spanLabel.rectTransform, innerW * 0.45f, 6f, innerW * 0.55f - 8f, 16f);
        AvLay.Place(dragHint.rectTransform, innerW * 0.5f, plateHeight - 19f, innerW * 0.5f - 8f, 16f);

        preview.SetAspect(innerW / Mathf.Max(20f, plateHeight));
        SyncReadouts();

        float btnY = plateHeight + 4f;
        float gap = 3f;
        float btnW = (innerW - 6f - gap * 3f) * 0.25f;
        for (int i = 0; i < 4; i++)
            AvLay.Place(presetBtns[i].Rect, 4f + i * (btnW + gap), btnY, btnW, ControlBarH - 2f);
    }

    public override void Restyle()
    {
        frame.Paint(AvInk.Inert, AvInk.Hairline);
        frame.BracketColor = AvInk.Key;
        plateBack.color = AvInk.Inert;
        emptyLabel.color = AvInk.Dim;
        angleLabel.color = AvInk.Key;
        spanLabel.color = AvInk.Dim;
        dragHint.color = AvInk.Dim.WithAlpha(0.75f);
        for (int i = 0; i < presetBtns.Length; i++) presetBtns[i].Restyle();
        preview.Render();
    }

    private sealed class OrbitDragHandler : MonoBehaviour, IPointerDownHandler, IDragHandler
    {
        public Action<Vector2> OnOrbit;
        public void OnPointerDown(PointerEventData eventData) { }
        public void OnDrag(PointerEventData eventData) => OnOrbit?.Invoke(eventData.delta);
    }
}

/// <summary>
/// Comparative telemetry bar grid for Encyclopedia unit recognition cards.
/// Displays 1 or 2 columns of shelf-normalized progress bars with exact value, unit, and rank (#1/N).
/// </summary>
internal sealed class EncyclopediaSpecGrid : AvPart
{
    private const int MaxRows = 8;
    private const float RowH = 26f;
    private const float RowGap = 4f;
    private const float ColGap = 14f;

    private readonly bool twoColumns;
    private readonly TMP_Text[] labels = new TMP_Text[MaxRows];
    private readonly TMP_Text[] values = new TMP_Text[MaxRows];
    private readonly TMP_Text[] ranks = new TMP_Text[MaxRows];
    private readonly Image[] tracks = new Image[MaxRows];
    private readonly Image[] fills = new Image[MaxRows];
    private readonly float[] shares = new float[MaxRows];
    private int count;
    private AvSlot lastSlot;

    public EncyclopediaSpecGrid(RectTransform parent, string name, bool twoColumnLayout)
    {
        twoColumns = twoColumnLayout;
        Rect = AvLay.Child(parent, name);
        for (int i = 0; i < MaxRows; i++)
        {
            labels[i] = AvText.Make(Rect, "L" + i, AvTextRole.Micro, string.Empty, TextAlignmentOptions.TopLeft, false);
            values[i] = AvText.Make(Rect, "V" + i, AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.TopRight, false);
            ranks[i] = AvText.Make(Rect, "R" + i, AvTextRole.Micro, string.Empty, TextAlignmentOptions.TopRight, false);
            labels[i].overflowMode = TextOverflowModes.Ellipsis;
            AvText.Fit(values[i], false);
            AvText.Fit(ranks[i], false);
            tracks[i] = AvLay.Solid(Rect, "T" + i, AvTheme.Hairline);
            fills[i] = AvLay.Solid(Rect, "F" + i, Color.clear);
            SetRowActive(i, false);
        }
        Restyle();
    }

    public void Bind(EncyclopediaLibrary lib, int shelf, EncyclopediaUnitRecord unit, int maxItems = MaxRows)
    {
        int prev = count;
        count = 0;
        if (unit != null && unit.Figures != null)
        {
            int limit = Mathf.Min(Mathf.Min(MaxRows, maxItems), unit.Figures.Length);
            for (int i = 0; i < limit; i++)
            {
                EncyclopediaFigure fig = unit.Figures[i];
                AvText.Set(labels[i], fig.Label);
                AvText.Set(values[i], fig.Unit.Length > 0 ? fig.Text + " " + fig.Unit : fig.Text);
                AvText.Set(ranks[i], lib.Rank(shelf, i, fig.Value));
                shares[i] = lib.Share(shelf, i, fig.Value);
                SetRowActive(i, true);
                count++;
            }
        }
        for (int i = count; i < MaxRows; i++) SetRowActive(i, false);
        if (prev != count) Changed();
        else if (lastSlot.W > 20f) Place(lastSlot);
    }

    private void SetRowActive(int i, bool active)
    {
        AvBind.Active(labels[i], active);
        AvBind.Active(values[i], active);
        AvBind.Active(ranks[i], active);
        AvBind.Active(tracks[i], active);
        AvBind.Active(fills[i], active);
    }

    public override float Measure(float width)
    {
        if (count <= 0) return 0f;
        int cols = twoColumns && width >= 460f ? 2 : 1;
        int rows = (count + cols - 1) / cols;
        return rows * RowH + Mathf.Max(0, rows - 1) * RowGap;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s;
        if (count <= 0) return;
        int cols = twoColumns && s.W >= 460f ? 2 : 1;
        float colW = cols == 2 ? (s.W - ColGap) * 0.5f : s.W;
        int rowsPerCol = (count + cols - 1) / cols;

        for (int i = 0; i < count; i++)
        {
            int col = cols == 2 ? i / rowsPerCol : 0;
            int row = cols == 2 ? i % rowsPerCol : i;
            float x = col * (colW + ColGap);
            float y = row * (RowH + RowGap);

            float rankW = string.IsNullOrEmpty(ranks[i].text) ? 0f : 40f;
            float valW = 86f;
            float labW = Mathf.Max(40f, colW - valW - rankW - 6f);
            AvLay.Place(labels[i].rectTransform, x, y, labW, 16f);
            AvLay.Place(values[i].rectTransform, x + colW - rankW - valW - 2f, y, valW, 16f);
            AvLay.Place(ranks[i].rectTransform, x + colW - rankW, y + 1f, rankW, 15f);

            float barY = y + 19f;
            AvLay.Place(tracks[i].rectTransform, x, barY, colW, 3f);
            AvLay.Place(fills[i].rectTransform, x, barY, colW * shares[i], 3f);
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < MaxRows; i++)
        {
            labels[i].color = AvInk.Dim;
            values[i].color = AvInk.Ink;
            ranks[i].color = AvInk.Key;
            tracks[i].color = AvInk.Hairline.WithAlpha(0.55f);
            fills[i].color = AvInk.Select;
        }
    }
}
