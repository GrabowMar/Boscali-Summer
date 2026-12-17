using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Radio.Presentation;

internal sealed class ChatterStrip
{
    private const int Rows = 3, Parked = 3;

    private float width = HudZones.WideLog;
    private float Width => width;
    private float left = LeftHudStack.Left;
    private const float Indent = LeftHudStack.Inset, ShelfHeight = 0f, RowGap = 8f, MaxHeight = HudZones.CommsHeight;
    private const float FadeSeconds = 0.7f;

    private struct Row
    {
        public TextMeshProUGUI Text;
        public float Shown, Until, Height;
        public ChatterChannel Channel;
        public ChatterPriority Priority;
        public bool Scripted;
    }

    private AvHudHost host;
    private GameObject holderGo;
    private RectTransform holder, dataRoot, staticRoot;
    private Canvas holderCanvas;
    private CanvasGroup holderGroup;
    private bool inLayer, shown, subscribed, dirty = true;
    private float paintedHeight = -1f;
    private float ownScale = 1f;
    private readonly Row[] rows = new Row[Rows];
    private TextMeshProUGUI shelf, prompt;
    private Image plate, promptTrack, promptBar;
    private readonly Image[] ticks = new Image[Rows];
    private readonly ChatterAired[] parked = new ChatterAired[Parked];
    private int parkedCount, look = -1;

    private const float PromptHeight = 34f;
    private bool promptOn;
    private float promptFill;
    private bool promptKeyValid, lastPromptOpen;
    private string lastYesKey, lastNoKey, lastEcho, lastInkHi, lastInkDim, lastInk;
    private readonly StringBuilder sb = new StringBuilder(320);
    private int used;
    private TMP_FontAsset face;
    private Material faceMaterial;
    private readonly Transform parent;
    private float paintedTop = HudZones.Margin;
    private static readonly Dictionary<int, string> hexCache = new Dictionary<int, string>(16);

    public ChatterStrip(Transform parent)
    {
        this.parent = parent;
        Mount();
        RefreshFace();
        SetVisible(false);
        subscribed = true;
        HudLayer.Paint += OnPaint;
    }

    private void Build()
    {
        used = 0; face = null; faceMaterial = null; dirty = true; promptKeyValid = false;
        shelf = Label("Shelf", LeftHudStack.HeaderSize);
        shelf.fontStyle = FontStyles.Bold;
        shelf.overflowMode = TextOverflowModes.Overflow;
        shelf.text = "COMMS";
        shelf.color = VanillaHudStyle.InkDim;
        shelf.gameObject.SetActive(false);
        plate = AvLay.Solid(StaticRoot, "Plate", HudPlate.NavyColor);
        for (int i = 0; i < Rows; i++) ticks[i] = AvLay.Solid(StaticRoot, "Tick" + i, Color.clear);
        prompt = Label("Prompt", LeftHudStack.BodySize);
        promptTrack = AvLay.Solid(StaticRoot, "PromptTrack", Color.clear);
        promptBar = AvLay.Solid(StaticRoot, "PromptBar", Color.clear);
        for (int i = 0; i < Rows; i++)
        {
            TextMeshProUGUI text = Label("Row" + i, LeftHudStack.BodySize);
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Overflow;
            rows[i].Text = text;
        }
    }

    private float ScaleFactor => ownScale;
    private RectTransform DataRoot => host != null ? host.Data : dataRoot;
    private RectTransform StaticRoot => host != null ? host.Static : staticRoot;

    private void SetVisible(bool visible)
    {
        if (host != null && host.Canvas != null) host.SetVisible(visible);
        else if (holderCanvas != null && holderCanvas.enabled != visible) holderCanvas.enabled = visible;
    }

    private float Alpha
    {
        set
        {
            CanvasGroup g = host != null ? host.Group : holderGroup;
            AvBind.Alpha(g, value);
        }
    }

    private bool HasWidgets()
    {
        if (shelf == null || prompt == null || plate == null || promptTrack == null || promptBar == null) return false;
        for (int i = 0; i < Rows; i++)
            if (rows[i].Text == null || ticks[i] == null) return false;
        return true;
    }

    private void DestroyLooseWidgets()
    {
        DestroyWidget(shelf); shelf = null;
        DestroyWidget(prompt); prompt = null;
        DestroyWidget(plate); plate = null;
        DestroyWidget(promptTrack); promptTrack = null;
        DestroyWidget(promptBar); promptBar = null;
        for (int i = 0; i < Rows; i++)
        {
            DestroyWidget(rows[i].Text); rows[i].Text = null;
            DestroyWidget(ticks[i]); ticks[i] = null;
        }
    }

    private static void DestroyWidget(Component component)
    {
        if (component != null) Object.Destroy(component.gameObject);
    }

    private void Mount()
    {
        bool want = HudLayer.Enabled && HudLayer.Ensure();
        bool containerAlive = want
            ? holderGo != null && holder != null && dataRoot != null && staticRoot != null && holder.parent == HudLayer.Data
            : host != null && host.Root != null && host.Canvas != null;
        if (want == inLayer && containerAlive && HasWidgets()) return;

        AvHudHost oldHost = host;
        GameObject oldHolder = holderGo;
        inLayer = want;
        host = null;
        holderGo = null; holder = dataRoot = staticRoot = null;
        holderCanvas = null; holderGroup = null;
        if (want)
        {
            holderGo = new GameObject("Boscali / Chatter", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            holder = (RectTransform)holderGo.transform;
            holder.SetParent(HudLayer.Data, false);
            holder.anchorMin = holder.anchorMax = holder.pivot = Vector2.zero;
            holderCanvas = holderGo.GetComponent<Canvas>();
            holderCanvas.overrideSorting = false;
            holderGroup = holderGo.GetComponent<CanvasGroup>();
            holderGroup.blocksRaycasts = false;
            holderGroup.interactable = false;
            staticRoot = Layer("Static");
            dataRoot = Layer("Data");
        }
        else host = AvHudHost.Create("Boscali / Chatter", parent, 3);

        if (HasWidgets())
        {
            Move(shelf); Move(prompt);
            for (int i = 0; i < Rows; i++) Move(rows[i].Text);
            Move(plate); Move(promptTrack); Move(promptBar);
            for (int i = 0; i < Rows; i++) Move(ticks[i]);
        }
        else
        {
            DestroyLooseWidgets();
            Build();
        }

        oldHost?.Destroy();
        if (oldHolder != null) Object.Destroy(oldHolder);
        dirty = true;
        SetVisible(false);
    }

    private RectTransform Layer(string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
        var rt = (RectTransform)go.transform;
        rt.SetParent(holder, false);
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        go.GetComponent<Canvas>().overrideSorting = false;
        return rt;
    }

    private void Move(TextMeshProUGUI text) => text.rectTransform.SetParent(DataRoot, false);
    private void Move(Image image) => image.rectTransform.SetParent(StaticRoot, false);

    private TextMeshProUGUI Label(string name, float size)
    {
        TextMeshProUGUI text = AvText.Make(DataRoot, name, AvTextRole.DataStrong, "", TextAlignmentOptions.TopLeft);
        text.isTextObjectScaleStatic = false;
        text.characterSpacing = HudType.Tracking(HudType.StepOf(size));
        text.fontSize = size;
        text.fontStyle = FontStyles.Normal;
        text.fontFeatures.Remove(UnityEngine.TextCore.OTL_FeatureTag.kern);
        text.richText = true;
        return text;
    }

    // A warning banner holds the comms: lines wait (newest three) and air in order once it clears.
    public void Show(in ChatterAired line)
    {
        if (!TopCentre.WarningUp && parkedCount == 0) { Air(line); return; }
        if (parkedCount == Parked) { System.Array.Copy(parked, 1, parked, 0, Parked - 1); parkedCount--; }
        parked[parkedCount++] = line;
    }

    private static int Cap => TacBoardState.Declutter == BoardDeclutter.Lean ? 2 : Rows;

    private void Air(in ChatterAired line)
    {
        Mount();
        if (!HasWidgets()) return;
        RefreshFace();
        if (used >= Cap)
        {
            int victim = Victim(used);
            if (ChatterShed.Rank(line.Scripted, line.Priority) < Rank(rows[victim])) return;
            Drop(victim);
        }
        ChatterChannel lineChannel = ChatterChannels.Of(line.Net, line.Character, line.Event);
        bool enemy = lineChannel == ChatterChannel.Enemy, emergency = line.Priority == ChatterPriority.Emergency;
        string tag = Tag(lineChannel), who = Plain(line.Speaker), body = Plain(line.Text), role = Plain(line.Role);
        // The header adds only what the words do not say: an AWACS call opens with its callsign and carries its BRA.
        if (who.Length > 0 && body.IndexOf(who, System.StringComparison.OrdinalIgnoreCase) >= 0) who = "";
        if (role.Length > 0 && body.IndexOf(role, System.StringComparison.OrdinalIgnoreCase) >= 0) role = "";
        string detail = role.Length == 0 ? who : who.Length == 0 ? role : who + " / " + role;
        // Default keeps the old visor's capitals (and its mono face, RefreshFace).
        if (HudLooks.Default) { detail = detail.ToUpperInvariant(); body = body.ToUpperInvariant(); }
        HudTokens ink = VanillaHudStyle.Tokens;

        sb.Clear();
        sb.Append("<size=86%><b><color=#").Append(Hex(enemy ? ink.Caution : ink.Dim)).Append('>').Append(tag).Append("</color></b>  <color=#").Append(Hex(ink.Dim)).Append('>').Append(detail).Append("</color></size>\n");
        sb.Append("<color=#").Append(Hex(emergency || enemy ? ink.Caution : ink.Ink)).Append('>');
        if (enemy) sb.Append("« ");
        sb.Append(body);
        if (enemy) sb.Append(" »");
        sb.Append("</color>");

        ref Row row = ref rows[used++];
        string text = sb.ToString();
        row.Text.overflowMode = TextOverflowModes.Overflow;
        row.Text.text = text;
        row.Text.maxVisibleCharacters = int.MaxValue;
        Vector2 preferred = row.Text.GetPreferredValues(text, Width - Indent - 8f, 0f);
        row.Height = Mathf.Max(36f, preferred.y + 6f);
        row.Scripted = line.Scripted;
        row.Priority = line.Priority;
        row.Shown = Clock(row);
        // line.Seconds covers the speech and, for a question, its answer window: the words stay up while the prompt asks.
        row.Until = row.Shown + Mathf.Max(line.Seconds, Mathf.Clamp(body.Length / 15f, 5f, 14f));
        row.Channel = lineChannel;
        dirty = true;

        while (used > 1 && Height() > MaxHeight) DropOldest();
    }

    public void Question(bool open, float left, float window, string yesKey, string noKey, string echo)
    {
        bool on = open || !string.IsNullOrEmpty(echo);
        if (on != promptOn) dirty = true;
        promptOn = on;
        if (!promptOn)
        {
            AvBind.Text(prompt, "");
            promptKeyValid = false;
            return;
        }
        Mount();
        if (!HasWidgets()) return;
        promptFill = open && window > 0f ? Mathf.Clamp01(left / window) : 0f;
        while (used > 1 && Height() > MaxHeight) DropOldest();

        string inkHi = Hex(VanillaHudStyle.InkHi);
        string inkDim = Hex(VanillaHudStyle.Tokens.Dim);
        string ink = Hex(VanillaHudStyle.Ink);
        if (!promptKeyValid || lastPromptOpen != open || lastYesKey != yesKey || lastNoKey != noKey || lastEcho != echo ||
            lastInkHi != inkHi || lastInkDim != inkDim || lastInk != ink)
        {
            promptKeyValid = true;
            lastPromptOpen = open;
            lastYesKey = yesKey;
            lastNoKey = noKey;
            lastEcho = echo;
            lastInkHi = inkHi;
            lastInkDim = inkDim;
            lastInk = ink;

            sb.Clear();
            if (open)
            {
                sb.Append("<color=#").Append(inkHi).Append(">YES</color> <color=#").Append(inkDim).Append("><size=86%>[").Append(Plain(yesKey)).Append("]</size></color>     ")
                  .Append("<color=#").Append(ink).Append(">NO</color> <color=#").Append(inkDim).Append("><size=86%>[").Append(Plain(noKey)).Append("]</size></color>");
            }
            else
                sb.Append("<color=#").Append(inkDim).Append("><size=86%>ANSWER</size></color>  <color=#")
                  .Append(echo == "YES" ? inkHi : echo == "NO" ? ink : inkDim).Append('>').Append(echo).Append("</color>");
            AvBind.Text(prompt, sb.ToString());
        }
    }

    private float Height()
    {
        float h = ShelfHeight + (promptOn ? PromptHeight : 0f);
        for (int i = 0; i < used; i++) h += rows[i].Height + RowGap;
        return h;
    }

    private void DropOldest() => Drop(Victim(used - 1));

    private int Victim(int count)
    {
        int victim = 0;
        for (int i = 1; i < count; i++)
            if (Rank(rows[i]) < Rank(rows[victim])) victim = i;
        return victim;
    }

    public void Tick(bool flying)
    {
        if (parkedCount > 0 && !TopCentre.WarningUp)
        {
            int n = parkedCount;
            parkedCount = 0;
            for (int i = 0; i < n; i++) Air(parked[i]);
        }
        for (int i = used - 1; i >= 0; i--)
            if (Clock(rows[i]) > rows[i].Until + FadeSeconds) Drop(i);
        while (used > Cap) DropOldest();

        bool visible = !ForeignMods.HudOverlaysYielded && used > 0 && !DynamicMap.mapMaximized && (flying || HasScripted()) && TacBoardState.Declutter != BoardDeclutter.Minimal;
        Mount();
        shown = visible;
        if (!visible) { SetVisible(false); LeftHudStack.CommsBottom = 0f; dirty = true; return; }

        if (!inLayer) Layout(default);
    }

    private void OnPaint(HudView view)
    {
        if (!inLayer || !HudLayer.Enabled || !shown || used <= 0 || holder == null || !HasWidgets() || !view.Valid) return;
        Layout(view);
    }

    private void Layout(HudView view)
    {
        SetVisible(true);
        if (look != HudLooks.Version && plate != null) { look = HudLooks.Version; plate.color = HudPlate.NavyColor; dirty = true; }
        Alpha = LeftHudStack.BootAlpha * (TopCentre.WarningUp ? 0.6f : 1f);
        RefreshFace();
        float fit = Mathf.Max(0.1f, Mathf.Min(Screen.width / 1920f, Screen.height / 1080f));
        float step = Mathf.Max(0.85f, Screen.height / 1080f) / fit;
        if (host != null) { host.Refresh(step); ownScale = host.ScaleFactor; }
        else
        {
            ownScale = Mathf.Max(0.1f, fit * step);
            Vector3 targetScale = Vector3.one * (ownScale / Mathf.Max(0.01f, view.Scale));
            if (holder.localScale != targetScale) holder.localScale = targetScale;
            Vector2 targetSize = new Vector2(Screen.width / ownScale, Screen.height / ownScale);
            if (holder.sizeDelta != targetSize) holder.sizeDelta = targetSize;
            Vector2 targetPos = new Vector2(LeftHudStack.ShiftX, LeftHudStack.ShiftY);
            if (holder.anchoredPosition != targetPos) holder.anchoredPosition = targetPos;
        }

        float nextLeft = LeftHudStack.Left + HudFraming.Inset(Screen.width, Screen.height, TacBoardState.Span) / ownScale;
        if (left != nextLeft) { left = nextLeft; dirty = true; }
        // The plate, inset included, stays within 480 px.
        float column = Mathf.Min(HudZones.ColumnWidth(Screen.width / (float)Mathf.Max(1, Screen.height) * 1080f), 480f - LeftHudStack.Left);
        if (column != width) { width = column; Rewrap(); }
        float canvasHeight = Screen.height / Mathf.Max(0.1f, ScaleFactor);
        // Nothing moved: no re-placing. Rows animate only while fading, the prompt while it is up.
        if (dirty || promptOn || canvasHeight != paintedHeight || Top() != paintedTop || Animating()) Paint(canvasHeight);
    }

    private bool Animating()
    {
        for (int i = 0; i < used; i++)
            if (Clock(rows[i]) > rows[i].Until) return true;
        return false;
    }

    // Default: the mod's event log replaces the game's message bar, so comms start under the log.
    private float Top() => HudLooks.Default
        ? Mathf.Max(LeftHudStack.CommsTop, LeftHudStack.NativeFeedBottomPx > 0f ? LeftHudStack.NativeFeedBottomPx / Mathf.Max(0.1f, ScaleFactor) + 16f : 0f)
        : LeftHudStack.NativeFeedBottomPx > 0f ? LeftHudStack.NativeFeedBottomPx / Mathf.Max(0.1f, ScaleFactor) + 6f : HudZones.Margin;

    private void Paint(float canvasHeight)
    {
        float top = Top();
        float y = canvasHeight - top;
        bool geometryDirty = dirty || canvasHeight != paintedHeight || top != paintedTop;
        Color frame = VanillaHudStyle.Ink;
        frame.a = HudInk.LineMid;

        // Height() is the rows plus RowGap each, so the plate keeps 4 px above the first row and below the last.
        if (geometryDirty) PlaceHud(plate.rectTransform, left - LeftHudStack.Left, y - Height(), LeftHudStack.Left + Width, Height());

        float cursor = y - ShelfHeight - 4f;
        for (int i = 0; i < used; i++)
        {
            ref Row row = ref rows[i];
            cursor -= row.Height;
            if (geometryDirty) PlaceHud(row.Text.rectTransform, left + Indent, cursor, Width - Indent - 8f, row.Height);
            cursor -= RowGap;

            float now = Clock(row);
            bool fading = now > row.Until;
            if (!geometryDirty && !fading) continue;

            float alpha = fading ? Mathf.Clamp01(1f - (now - row.Until) / FadeSeconds) : 1f;
            if (!Mathf.Approximately(row.Text.alpha, alpha)) row.Text.alpha = alpha;

            Color tick = row.Channel == ChatterChannel.Enemy || row.Priority == ChatterPriority.Emergency ? VanillaHudStyle.Caution : i == used - 1 ? VanillaHudStyle.InkHi : VanillaHudStyle.InkDim;
            tick.a *= alpha;
            if (geometryDirty) SetBar(ticks[i], left + 3f, cursor + RowGap + row.Height - 13f, 3f, 12f, tick);
            else AvBind.Color(ticks[i], tick);
        }
        if (geometryDirty)
            for (int i = used; i < Rows; i++) SetBar(ticks[i], 0f, 0f, 0f, 0f, Color.clear);

        if (promptOn)
        {
            float barWidth = Width - Indent - 8f;
            cursor -= PromptHeight - RowGap;
            if (geometryDirty)
            {
                PlaceHud(prompt.rectTransform, left + Indent, cursor + 6f, barWidth, PromptHeight - 8f);
                if (prompt.maxVisibleCharacters != 99999) prompt.maxVisibleCharacters = 99999;
                if (!Mathf.Approximately(prompt.alpha, 1f)) prompt.alpha = 1f;
            }
            Color track = frame;
            track.a = promptFill > 0f ? HudInk.LineLow : 0f;
            SetBar(promptTrack, left + Indent, cursor + 2f, barWidth, 2f, track);
            Color fill = promptFill > 0.33f ? VanillaHudStyle.Ink : VanillaHudStyle.Caution;
            fill.a = promptFill > 0f ? 0.9f : 0f;
            SetBar(promptBar, left + Indent, cursor + 2f, barWidth * promptFill, 2f, fill);
        }
        else if (geometryDirty)
        {
            SetBar(promptTrack, 0f, 0f, 0f, 0f, Color.clear);
            SetBar(promptBar, 0f, 0f, 0f, 0f, Color.clear);
        }
        if (geometryDirty) LeftHudStack.CommsBottom = top + Height();
        paintedTop = top;
        paintedHeight = canvasHeight;
        dirty = false;
    }

    private void Rewrap()
    {
        dirty = true;
        for (int i = 0; i < used; i++)
        {
            TextMeshProUGUI text = rows[i].Text;
            rows[i].Height = Mathf.Max(36f, text.GetPreferredValues(text.text, Width - Indent - 8f, 0f).y + 6f);
        }
    }

    private static float Clock(in Row row) => row.Scripted ? Time.time : Time.unscaledTime;
    private static int Rank(in Row row) => ChatterShed.Rank(row.Scripted, row.Priority);
    private bool HasScripted() { for (int i = 0; i < used; i++) if (rows[i].Scripted) return true; return false; }
    private static string Plain(string text) => (text ?? "").Replace('<', '‹').Replace('>', '›');

    private void Drop(int index)
    {
        TextMeshProUGUI recycled = rows[index].Text;
        recycled.text = "";
        dirty = true;
        for (int i = index + 1; i < used; i++) rows[i - 1] = rows[i];
        rows[--used] = new Row { Text = recycled };
    }

    private static void PlaceHud(RectTransform rt, float x, float y, float width, float height)
    {
        if (rt.anchorMin == Vector2.zero && rt.anchorMax == Vector2.zero && rt.pivot == Vector2.zero &&
            Mathf.Approximately(rt.anchoredPosition.x, x) && Mathf.Approximately(rt.anchoredPosition.y, y) &&
            Mathf.Approximately(rt.sizeDelta.x, width) && Mathf.Approximately(rt.sizeDelta.y, height))
            return;
        AvHudHost.Place(rt, x, y, width, height);
    }

    private static void SetBar(Image image, float x, float y, float width, float height, Color colour)
    {
        PlaceHud(image.rectTransform, x, y, width, height);
        AvBind.Color(image, colour);
    }

    private void RefreshFace()
    {
        if (!HasWidgets()) return;
        // The game's message-bar face (LiberationSans) once its MessageUI is up, so the comms read as its twin.
        TMP_FontAsset next = null;
        Material material = null;
        bool vanilla = !HudLooks.Default && VanillaHudStyle.TryMessageFont(out next, out material);
        if (!vanilla)
        {
            next = LeftHudStack.Font != null ? LeftHudStack.Font : AvType.Face(AvFace.Mono);
            material = LeftHudStack.FontMaterial;
        }
        if (face == next && faceMaterial == material) return;
        face = next; faceMaterial = material;
        dirty = true;
        if (material == null) material = face.material;
        float spacing = vanilla ? 0f : HudType.Tracking(HudType.StepOf(LeftHudStack.BodySize));
        shelf.font = prompt.font = face;
        shelf.fontSharedMaterial = prompt.fontSharedMaterial = material;
        prompt.characterSpacing = spacing;
        prompt.fontSize = LeftHudStack.BodySize;
        for (int i = 0; i < Rows; i++)
        {
            TextMeshProUGUI text = rows[i].Text;
            text.font = face;
            text.fontSharedMaterial = material;
            text.characterSpacing = spacing;
            text.fontSize = LeftHudStack.BodySize;
            if (i < used) rows[i].Height = Mathf.Max(36f, text.GetPreferredValues(text.text, Width - Indent - 8f, 0f).y + 6f);
        }
    }

    public void Clear()
    {
        for (int i = 0; i < Rows; i++) if (rows[i].Text != null) AvBind.Text(rows[i].Text, "");
        used = parkedCount = 0;
        promptOn = false;
        promptKeyValid = false;
        AvBind.Text(prompt, "");
        LeftHudStack.CommsBottom = 0f;
        shown = false;
        dirty = true;
        SetVisible(false);
    }

    public void ClearScripted()
    {
        int kept = 0;
        for (int i = 0; i < parkedCount; i++) if (!parked[i].Scripted) parked[kept++] = parked[i];
        parkedCount = kept;
        for (int i = used - 1; i >= 0; i--) if (rows[i].Scripted) Drop(i);
        if (used == 0) Clear();
        else LeftHudStack.CommsBottom = paintedTop + Height();
    }

    public void Destroy()
    {
        if (subscribed) { subscribed = false; HudLayer.Paint -= OnPaint; }
        Clear();
        host?.Destroy();
        if (holderGo != null) Object.Destroy(holderGo);
        host = null;
        holderGo = null; holder = dataRoot = staticRoot = null;
        holderCanvas = null; holderGroup = null;
    }

    public static string Tag(ChatterChannel channel)
    {
        switch (channel)
        {
            case ChatterChannel.Awacs: return "AWACS";
            case ChatterChannel.Tower: return "TWR";
            case ChatterChannel.Command: return "CMD";
            case ChatterChannel.Ground: return "GND";
            case ChatterChannel.Naval: return "NAVY";
            case ChatterChannel.Enemy: return "SIGINT";
            case ChatterChannel.Allied: return "ALLY";
            default: return "FLT";
        }
    }

    private static string Hex(Color c)
    {
        // RGBA: the dim token carries its tier in alpha, which a six-digit tag would drop.
        Color32 c32 = c;
        int key = (c32.r << 24) | (c32.g << 16) | (c32.b << 8) | c32.a;
        if (hexCache.TryGetValue(key, out string hex)) return hex;
        if (hexCache.Count >= 64) hexCache.Clear();
        hex = ColorUtility.ToHtmlStringRGBA(c);
        hexCache[key] = hex;
        return hex;
    }
}
