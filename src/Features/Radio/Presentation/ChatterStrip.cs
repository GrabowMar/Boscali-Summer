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
    private const int Rows = 5;

    private float width = HudZones.WideLog;
    private float Width => width;
    private float left = LeftHudStack.Left;
    private const float Indent = LeftHudStack.Inset, ShelfHeight = 24f, RowGap = 8f, MaxHeight = HudZones.CommsHeight;
    private const float LingerSeconds = 4f, FadeSeconds = 0.7f, CharsPerSecond = 55f;

    private struct Row
    {
        public TextMeshProUGUI Text;
        public float Shown, Until, Height;
        public int Head, Length;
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
    private TextMeshProUGUI shelf, channel, prompt;
    private Image shelfLine, promptTrack, promptBar;
    private readonly Image[] ticks = new Image[Rows];

    private int paintedChannel = -1;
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
    private float paintedTop = LeftHudStack.CommsTop;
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
        used = 0; paintedChannel = -1; face = null; faceMaterial = null; dirty = true; promptKeyValid = false;
        shelf = Label("Shelf", LeftHudStack.HeaderSize);
        shelf.fontStyle = FontStyles.Bold;
        shelf.text = "COMMS";
        shelf.color = VanillaHudStyle.InkDim;
        channel = Label("Channel", LeftHudStack.HeaderSize);
        channel.alignment = TextAlignmentOptions.TopRight;
        channel.color = VanillaHudStyle.InkDim;
        shelfLine = AvLay.Solid(StaticRoot, "ShelfLine", Color.clear);
        for (int i = 0; i < Rows; i++) ticks[i] = AvLay.Solid(StaticRoot, "Tick" + i, Color.clear);
        prompt = Label("Prompt", LeftHudStack.BodySize);
        promptTrack = AvLay.Solid(StaticRoot, "PromptTrack", Color.clear);
        promptBar = AvLay.Solid(StaticRoot, "PromptBar", Color.clear);
        for (int i = 0; i < Rows; i++)
        {
            TextMeshProUGUI text = Label("Row" + i, LeftHudStack.BodySize);
            text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Truncate;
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
        if (shelf == null || channel == null || prompt == null || shelfLine == null || promptTrack == null || promptBar == null) return false;
        for (int i = 0; i < Rows; i++)
            if (rows[i].Text == null || ticks[i] == null) return false;
        return true;
    }

    private void DestroyLooseWidgets()
    {
        DestroyWidget(shelf); shelf = null;
        DestroyWidget(channel); channel = null;
        DestroyWidget(prompt); prompt = null;
        DestroyWidget(shelfLine); shelfLine = null;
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
            Move(shelf); Move(channel); Move(prompt);
            for (int i = 0; i < Rows; i++) Move(rows[i].Text);
            Move(shelfLine); Move(promptTrack); Move(promptBar);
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
        text.enableKerning = false;
        text.richText = true;
        return text;
    }

    public void Show(in ChatterAired line)
    {
        Mount();
        if (!HasWidgets()) return;
        RefreshFace();
        if (used == Rows)
        {
            int victim = Victim(used);
            if (ChatterShed.Rank(line.Scripted, line.Priority) < Rank(rows[victim])) return;
            Drop(victim);
        }
        ChatterChannel lineChannel = ChatterChannels.Of(line.Net, line.Character, line.Event);
        bool enemy = lineChannel == ChatterChannel.Enemy, emergency = line.Priority == ChatterPriority.Emergency;
        string tag = Tag(lineChannel), who = Plain(line.Speaker).ToUpperInvariant();
        string heading = tag + "  " + who + (string.IsNullOrEmpty(line.Role) ? "" : " / " + Plain(line.Role).ToUpperInvariant());

        sb.Clear();
        sb.Append("<size=86%><b><color=#").Append(enemy ? Hex(VanillaHudStyle.Caution) : Hex(VanillaHudStyle.InkDim)).Append('>').Append(tag).Append("</color></b>  <color=#").Append(Hex(VanillaHudStyle.InkDim)).Append('>').Append(heading, tag.Length + 2, heading.Length - tag.Length - 2).Append("</color></size>\n");
        sb.Append("<color=#").Append(emergency || enemy ? Hex(VanillaHudStyle.Caution) : Hex(VanillaHudStyle.Ink)).Append('>');
        if (enemy) sb.Append("« ");
        sb.Append(Plain(line.Text).ToUpperInvariant());
        if (enemy) sb.Append(" »");
        sb.Append("</color>");

        ref Row row = ref rows[used++];
        string text = sb.ToString();
        row.Text.text = text;
        row.Head = heading.Length + 1;
        row.Length = text.Length;
        row.Text.maxVisibleCharacters = row.Head;
        row.Height = Mathf.Max(36f, row.Text.GetPreferredValues(text, Width - Indent - 8f, 0f).y + 2f);
        row.Scripted = line.Scripted;
        row.Priority = line.Priority;
        row.Shown = Clock(row);
        row.Until = row.Shown + line.Seconds + (line.Scripted ? 0f : LingerSeconds);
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
        string inkDim = Hex(VanillaHudStyle.InkDim);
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
        for (int i = used - 1; i >= 0; i--)
            if (Clock(rows[i]) > rows[i].Until + FadeSeconds) Drop(i);

        bool visible = !ForeignMods.HudOverlaysYielded && used > 0 && !DynamicMap.mapMaximized && (flying || HasScripted());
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
        Alpha = LeftHudStack.BootAlpha;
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
        float column = HudZones.ColumnWidth(Screen.width / (float)Mathf.Max(1, Screen.height) * 1080f);
        if (column != width) { width = column; Rewrap(); }
        float canvasHeight = Screen.height / Mathf.Max(0.1f, ScaleFactor);
        // Nothing moved: no re-placing. Rows animate only while revealing or fading, the prompt while it is up.
        if (dirty || promptOn || canvasHeight != paintedHeight || Top() != paintedTop || Animating()) Paint(canvasHeight);
    }

    private bool Animating()
    {
        for (int i = 0; i < used; i++)
        {
            float now = Clock(rows[i]);
            if (now > rows[i].Until || rows[i].Head + (now - rows[i].Shown) * CharsPerSecond < rows[i].Length) return true;
        }
        return false;
    }

    private float Top() =>
        Mathf.Max(LeftHudStack.CommsTop, LeftHudStack.NativeFeedBottomPx > 0f ? LeftHudStack.NativeFeedBottomPx / Mathf.Max(0.1f, ScaleFactor) + 16f : 0f);

    private void Paint(float canvasHeight)
    {
        float top = Top();
        float y = canvasHeight - top;
        bool geometryDirty = dirty || canvasHeight != paintedHeight || top != paintedTop;
        Color frame = VanillaHudStyle.Ink;
        frame.a = HudInk.LineMid;

        ChatterChannel live = rows[used - 1].Channel;
        if ((int)live != paintedChannel)
        {
            paintedChannel = (int)live;
            AvBind.Text(channel, Tag(live) + " " + Frequency(live));
        }

        if (geometryDirty)
        {
            PlaceHud(shelf.rectTransform, left, y - 16f, 60f, 20f);
            PlaceHud(channel.rectTransform, left + Width - 148f, y - 16f, 148f, 20f);
            SetBar(shelfLine, left, y - 15f, Width, 1f, frame);
        }

        float cursor = y - ShelfHeight - 4f;
        for (int i = 0; i < used; i++)
        {
            ref Row row = ref rows[i];
            cursor -= row.Height;
            if (geometryDirty) PlaceHud(row.Text.rectTransform, left + Indent, cursor, Width - Indent - 8f, row.Height);
            cursor -= RowGap;

            float now = Clock(row);
            bool revealing = row.Text.maxVisibleCharacters < row.Length;
            bool fading = now > row.Until;
            if (!geometryDirty && !revealing && !fading) continue;

            int vis = Mathf.Min(row.Length, row.Head + (int)((now - row.Shown) * CharsPerSecond));
            if (row.Text.maxVisibleCharacters != vis) row.Text.maxVisibleCharacters = vis;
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
        for (int i = 0; i < used; i++) rows[i].Height = Mathf.Max(36f, rows[i].Text.GetPreferredValues(rows[i].Text.text, Width - Indent - 8f, 0f).y + 2f);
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
        TMP_FontAsset next = LeftHudStack.Font != null ? LeftHudStack.Font : AvType.Face(AvFace.Mono);
        Material material = LeftHudStack.FontMaterial;
        if (face == next && faceMaterial == material) return;
        face = next; faceMaterial = material;
        dirty = true;
        shelf.font = channel.font = prompt.font = face;
        shelf.fontSharedMaterial = channel.fontSharedMaterial = prompt.fontSharedMaterial = material != null ? material : face.material;
        float advance = AvLabelPool.MeasureFont(face).Advance;
        float scale = 0.65f / Mathf.Clamp(advance, 0.25f, 1.5f);
        shelf.fontSize = channel.fontSize = LeftHudStack.HeaderSize * scale;
        prompt.fontSize = LeftHudStack.BodySize * scale;
        for (int i = 0; i < Rows; i++)
        {
            TextMeshProUGUI text = rows[i].Text;
            text.font = face;
            text.fontSharedMaterial = material != null ? material : face.material;
            text.fontSize = LeftHudStack.BodySize * scale;
            if (i < used) rows[i].Height = Mathf.Max(36f, text.GetPreferredValues(text.text, Width - Indent - 8f, 0f).y + 2f);
        }
    }

    public void Clear()
    {
        for (int i = 0; i < Rows; i++) if (rows[i].Text != null) AvBind.Text(rows[i].Text, "");
        used = 0;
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

    private static string Frequency(ChatterChannel channel)
    {
        switch (channel)
        {
            case ChatterChannel.Awacs: return "364.200";
            case ChatterChannel.Tower: return "118.700";
            case ChatterChannel.Command: return "SATCOM 1";
            case ChatterChannel.Ground: return "30.550 FM";
            case ChatterChannel.Naval: return "8.992 HF";
            case ChatterChannel.Enemy: return "9.4 GHZ";
            case ChatterChannel.Allied: return "255.400";
            default: return "251.000";
        }
    }

    private static string Hex(Color c)
    {
        Color32 c32 = c;
        int key = (c32.r << 16) | (c32.g << 8) | c32.b;
        if (hexCache.TryGetValue(key, out string hex)) return hex;
        if (hexCache.Count >= 64) hexCache.Clear();
        hex = ColorUtility.ToHtmlStringRGB(c);
        hexCache[key] = hex;
        return hex;
    }
}
