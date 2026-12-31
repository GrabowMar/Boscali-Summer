using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation;

/// <summary>
/// Loads and caches the wing's packed icons and makes transparent aircraft silhouettes from the game's map icons for the
/// supply page and loadout cards.
/// </summary>
internal static class IconFactory
{
    private static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();
    private static readonly Dictionary<int, Sprite> aircraftCache = new Dictionary<int, Sprite>();
    private const int MaxIconBytes = 1 << 20;

    public static Sprite Get(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (cache.TryGetValue(key, out Sprite sprite)) return sprite;
        sprite = AssetStore.Sprite("WingCommand.Icons." + key + ".png", 100f, MaxIconBytes);
        if (sprite == null) WingLog.Logger?.LogWarning("Missing or invalid wing icon: " + key);
        return cache[key] = sprite;
    }

    public static Sprite Aircraft(AircraftDefinition definition)
    {
        Sprite source = null;
        if (definition != null)
        {
            if (definition.mapIcon != null) source = definition.mapIcon;
            else if (definition.friendlyIcon != null) source = definition.friendlyIcon;
        }
        return source == null ? Get("airframe") : TransparentGlyph(source);
    }

    private static Sprite TransparentGlyph(Sprite source)
    {
        int id = source.GetInstanceID();
        if (aircraftCache.TryGetValue(id, out Sprite cached) && cached != null) return cached;
        Sprite prepared = PrepareTransparentGlyph(source);
        if (prepared == null) prepared = source;
        aircraftCache[id] = prepared;
        return prepared;
    }

    private static Sprite PrepareTransparentGlyph(Sprite source)
    {
        if (!TryCopySpritePixels(source, out Texture2D copy)) return null;
        Color[] colors = copy.GetPixels();
        float[] rgba = new float[colors.Length * 4];
        for (int i = 0; i < colors.Length; i++)
        {
            Color c = colors[i];
            int o = i * 4;
            rgba[o] = c.r; rgba[o + 1] = c.g; rgba[o + 2] = c.b; rgba[o + 3] = c.a;
        }
        if (!GlyphKnockout.NeedsKnockout(rgba, copy.width, copy.height)) { UnityEngine.Object.Destroy(copy); return source; }
        GlyphKnockout.Apply(rgba, copy.width, copy.height);
        for (int i = 0; i < colors.Length; i++)
        {
            int o = i * 4;
            colors[i] = new Color(rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]);
        }
        copy.SetPixels(colors);
        copy.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        float pixelsPerUnit = source.pixelsPerUnit > 0f ? source.pixelsPerUnit : 100f;
        Sprite sprite = Sprite.Create(copy, new Rect(0f, 0f, copy.width, copy.height), new Vector2(0.5f, 0.5f),
            pixelsPerUnit, 0u, SpriteMeshType.Tight);
        sprite.name = source.name + "_WmcGlyph";
        sprite.hideFlags = copy.hideFlags = HideFlags.HideAndDontSave;
        copy.name = sprite.name;
        return sprite;
    }

    private static bool TryCopySpritePixels(Sprite sprite, out Texture2D copy)
    {
        copy = null;
        Texture2D source = sprite != null ? sprite.texture : null;
        if (source == null) return false;
        Rect region;
        try { region = sprite.textureRect; }
        catch (Exception e) { ModLog.WarnOnce("IconFactory.TextureRect", e); return false; }
        int x = Mathf.RoundToInt(region.x), y = Mathf.RoundToInt(region.y), w = Mathf.RoundToInt(region.width), h = Mathf.RoundToInt(region.height);
        if (w < 1 || h < 1) return false;
        if (source.isReadable)
        {
            try
            {
                Color[] pixels = source.GetPixels(x, y, w, h);
                copy = NewGlyphTexture(w, h, source.filterMode);
                copy.SetPixels(pixels);
                copy.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                return true;
            }
            catch (Exception e) { ModLog.WarnOnce("IconFactory.ReadPixels", e); if (copy != null) UnityEngine.Object.Destroy(copy); copy = null; return false; }
        }
        RenderTexture target = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture previous = RenderTexture.active;
        try
        {
            float texW = source.width, texH = source.height;
            if (texW < 1f || texH < 1f) return false;
            Graphics.Blit(source, target, new Vector2(region.width / texW, region.height / texH), new Vector2(region.x / texW, region.y / texH));
            RenderTexture.active = target;
            copy = NewGlyphTexture(w, h, source.filterMode);
            copy.ReadPixels(new Rect(0f, 0f, w, h), 0, 0, recalculateMipMaps: false);
            copy.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return true;
        }
        catch (Exception e) { ModLog.WarnOnce("IconFactory.BlitPixels", e); if (copy != null) UnityEngine.Object.Destroy(copy); copy = null; return false; }
        finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target); }
    }

    private static Texture2D NewGlyphTexture(int width, int height, FilterMode filter) =>
        new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false)
        { filterMode = filter, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };

    internal static void Clear()
    {
        foreach (Sprite s in cache.Values)
            if (s != null) { if (s.texture != null) UnityEngine.Object.Destroy(s.texture); UnityEngine.Object.Destroy(s); }
        cache.Clear();
        foreach (Sprite s in aircraftCache.Values)
            if (s != null && s.name != null && s.name.EndsWith("_WmcGlyph", StringComparison.Ordinal))
            { if (s.texture != null) UnityEngine.Object.Destroy(s.texture); UnityEngine.Object.Destroy(s); }
        aircraftCache.Clear();
    }
}

internal static class WingUi
{
    public static TMP_FontAsset Font { get; set; }
    public static void Clear() => Font = null;

    public static AvFrame Backdrop(RectTransform panel)
    {
        AvFrame f = AvLay.Framed(panel, "Backdrop", default, AvTheme.Ground, AvTheme.Unity(AvTokens.PanelEdge));
        AvLay.Fill(f.rectTransform);
        f.raycastTarget = true;
        f.rectTransform.SetAsFirstSibling();
        return f;
    }

    public static TMP_Text Label(RectTransform parent, string text, Rect rect, Color color, float size, FontStyles style,
        TextAlignmentOptions align)
    {
        AvTextRole role = size >= 19f ? AvTextRole.Title
            : size >= 15f ? AvTextRole.Head
            : size >= 13f ? AvTextRole.Prose
            : size >= 12f ? AvTextRole.ProseSmall : AvTextRole.Micro;
        TMP_Text label = AvText.Make(parent, "Label", role, text ?? "", align);
        if (Font != null) label.font = Font;
        label.fontStyle = style; label.characterSpacing = 0f;
        label.color = color; label.overflowMode = TextOverflowModes.Ellipsis;
        AvLay.Place(label.rectTransform, rect.x, -rect.y, rect.width, rect.height);
        return label;
    }

    public static AvFrame Panel(RectTransform parent, Rect rect, Color color)
    {
        AvFrame f = AvLay.Framed(parent, "Panel", AvChamfer.Diagonal(4f), color, Color.clear);
        AvLay.Place(f.rectTransform, rect.x, -rect.y, rect.width, rect.height);
        return f;
    }

    public static Image Rule(RectTransform parent, Rect rect, Color color) =>
        AvLay.Rule(parent, "Rule", rect.x, -rect.y, rect.width, rect.height, color);

    public static Image HitButton(RectTransform parent, Rect rect, Action onClick)
    {
        Image hit = AvLay.Solid(parent, "HitTarget", Color.clear);
        AvLay.Place(hit.rectTransform, rect.x, -rect.y, rect.width, rect.height);
        AvHit.On(hit).Click = e => { if (e.button == PointerEventData.InputButton.Left) onClick?.Invoke(); };
        return hit;
    }

    public static AvControl Button(RectTransform parent, string text, Rect rect, Action onClick)
    {
        AvControl b = AvControl.Make(parent, new AvControl.Spec(text, onClick));
        AvLay.Place(b.Rect, rect.x, -rect.y, rect.width, rect.height);
        return b;
    }
}

/// <summary>
/// The numbered who, order, where menu on the HUD, opened with Enter while the wing key is held; also runs saved profiles
/// and order letters, and arms the map when an order needs a place.
/// </summary>
internal static class WingCallLadder
{
    private enum WhereKind : byte { Threat, MyTarget, Here, Map }

    private struct WhereChoice
    {
        public WhereKind Kind;
        public uint Id;
        public string Label;
    }

    public const int MaxLines = 12, MaxWho = 13, MaxWhere = 8, PerDoPage = OrderGrid.Columns;
    public static readonly LadderState State = new LadderState();
    public static bool Open { get; private set; }
    public static int Version { get; private set; }

    private static readonly WingScope[] whoScope = new WingScope[MaxWho];
    private static readonly string[] whoLabel = new string[MaxWho];
    private static int whoCount, whereCount;
    private static string pickedWho;
    private static readonly WhereChoice[] where = new WhereChoice[MaxWhere];
    private static readonly ConfirmGate dismissGate = new ConfirmGate();
    private static readonly AckLine[] chips = new AckLine[AckFeed.MaxChips];
    private static readonly StringBuilder sb = new StringBuilder(96);
    private static readonly string numberOpen = "<color=#" + ColorUtility.ToHtmlStringRGB(AvTheme.Accent) + ">";

    public static void Close()
    {
        if (!Open && State.Step == LadderStep.Who && State.Who < 0) return;
        Open = false; pickedWho = null; State.Reset(); Version++;
    }

    public static void Begin() { Open = true; State.Reset(); Version++; }

    public static void Press(int digit)
    {
        if (!Open) return;
        LadderStep before = State.Step;
        int total = Total(before);
        LadderKind k = State.Press(digit, total, PerPage(before, total), NeedsWhere);
        if (before == LadderStep.Who && State.Step != LadderStep.Who && State.Who >= 0 && State.Who < whoCount)
            pickedWho = whoLabel[State.Who];
        switch (k)
        {
            case LadderKind.Close: Close(); return;
            case LadderKind.Send: Send(); break;
            case LadderKind.Moved: if (State.Step == LadderStep.Where && before != LadderStep.Where) BuildWhere(CellAt(State.Do)); break;
        }
        Version++;
    }

    private static bool NeedsWhere(int doIndex) => CellAt(doIndex).Input != GridInput.Now;

    private static int Total(LadderStep step)
    {
        switch (step)
        {
            case LadderStep.Who: BuildWho(); return whoCount;
            case LadderStep.Do: return OrderGrid.Rows * OrderGrid.Columns;
            default: return whereCount;
        }
    }

    private static int PerPage(LadderStep step, int total) => step == LadderStep.Do ? PerDoPage : LadderState.AutoPerPage(total);

    public static void RunOrderKey(int cellIndex)
    {
        if (cellIndex < 0 || cellIndex >= OrderGrid.Rows * OrderGrid.Columns) return;
        GridCell cell = CellAt(cellIndex);
        if (cell.Input != GridInput.Now)
        {
            if (!Ready(out string why)) { WingToast.Show(why); return; }
            Open = true; pickedWho = null; State.OpenAt(cellIndex, PerDoPage); BuildWhere(cell); Version++;
            return;
        }
        RunNow(cell, WingScope.Wing);
    }

    public static void RunStance(int slot)
    {
        if (!Ready(out string why)) { WingToast.Show(why); return; }
        Stance s = WmcStanceActions.Book.Slot(slot);
        if (s == null) { WingToast.Show("Stance slot " + (slot + 1) + " is empty"); return; }
        WmcStanceActions.Run(WingScope.Wing, s);
    }

    private static bool Helos()
    {
        WingService w = WingService.Instance;
        if (w == null) return false;
        bool any = false;
        foreach (WingMember m in w.Members)
        {
            if (m.Released || m.Aircraft == null) continue;
            if (m.Profile == null || m.Profile.Class == AirframeClass.FixedWing) return false;
            any = true;
        }
        return any;
    }

    private static GridCell CellAt(int index) => OrderGrid.At(index / OrderGrid.Columns, index % OrderGrid.Columns, Helos());

    private static void BuildWho()
    {
        whoCount = 0;
        whoScope[whoCount] = WingScope.Wing;
        whoLabel[whoCount++] = "WING";
        WingService w = WingService.Instance;
        if (w == null) return;
        int elements = 0;
        for (int e = 0; e < WingScope.MaxElements; e++) if (CountIn(w, e) > 0) elements++;
        if (elements > 1)
            for (int e = 0; e < WingScope.MaxElements && whoCount < MaxWho; e++)
                if (CountIn(w, e) > 0) { whoScope[whoCount] = WingScope.OfElement(e); whoLabel[whoCount++] = "ELEMENT " + ElementRoster.Letter(e); }
        foreach (WingMember m in w.Members)
        {
            if (whoCount >= MaxWho) break;
            if (m.Released || !m.Alive || m.Aircraft == null) continue;
            whoScope[whoCount] = WingScope.OfMembers(m.Aircraft.persistentID.Id);
            whoLabel[whoCount++] = "#" + m.Number;
        }
    }

    private static int CountIn(WingService w, int element)
    {
        int n = 0;
        foreach (WingMember m in w.Members) if (!m.Released && m.Alive && m.Aircraft != null && w.ElementOf(m) == element) n++;
        return n;
    }

    private static void BuildWhere(GridCell cell)
    {
        whereCount = 0;
        WingService w = WingService.Instance;
        if (cell.Order == GridOrder.Attack && w != null)
        {
            int n = w.Threats(out ThreatRow[] rows);
            for (int i = 0; i < n && whereCount < 5; i++)
                where[whereCount++] = new WhereChoice { Kind = WhereKind.Threat, Id = rows[i].Id, Label = WingThreatList.Text(rows[i]) };
            where[whereCount++] = new WhereChoice { Kind = WhereKind.MyTarget, Label = "MY TARGET" };
        }
        else if (OrderGrid.HasHere(cell.Order))
            where[whereCount++] = new WhereChoice { Kind = WhereKind.Here, Label = "HERE" };
        where[whereCount++] = new WhereChoice { Kind = WhereKind.Map, Label = "MAP CLICK" };
    }

    private static bool Ready(out string why)
    {
        why = WingNet.ClientOnly ? "Orders are host only for now" : WingService.Instance?.Selection == null ? "Wing Command is not ready" : null;
        return why == null;
    }

    private static void Send()
    {
        BuildWho();
        int who = 0;
        if (pickedWho != null)
        {
            who = -1;
            for (int i = 0; i < whoCount; i++) if (whoLabel[i] == pickedWho) { who = i; break; }
            if (who < 0)
            {
                WingToast.Show(pickedWho + " is no longer in the wing: order not sent");
                State.Reset(); pickedWho = null;
                return;
            }
        }
        WingScope scope = whoScope[who];
        GridCell cell = CellAt(State.Do);
        if (!Ready(out string why)) { WingToast.Show(why); return; }
        WingService w = WingService.Instance;
        string refusal = OrderGrid.Why(cell, true, w.Members.Count, scope.Kind != ScopeKind.Wing);
        if (refusal != null) { WingToast.Show(refusal); State.Reset(); return; }
        if (cell.Input == GridInput.Now) RunNow(cell, scope);
        else if (State.Where >= 0 && State.Where < whereCount) RunWhere(cell, scope, where[State.Where]);
        State.Reset(); pickedWho = null;
    }

    private static void RunWhere(GridCell cell, WingScope scope, WhereChoice at)
    {
        switch (at.Kind)
        {
            case WhereKind.Threat: WingOrders.Run(new WingOrder { Kind = OrderKind.Attack, Units = new[] { at.Id }, Scope = scope }); break;
            case WhereKind.MyTarget: WingCommands.AttackTarget(scope); break;
            case WhereKind.Here: if (cell.Order == GridOrder.Hold) WingCommands.HoldHere(scope); else WingCommands.OrbitHere(scope); break;
            default: ArmMap(cell, scope); break;
        }
    }

    private static void ArmMap(GridCell cell, WingScope scope)
    {
        WmcPanel panel = WmcPanel.Instance;
        if (panel == null || cell.Map == MapMode.Off) { WingToast.Show("Wing Command is not ready"); return; }
        if (!DynamicMap.mapMaximized || !panel.Visible) panel.Open();
        panel.FillContext();
        WmcContext c = panel.Context;
        WingService w = WingService.Instance;
        switch (scope.Kind)
        {
            case ScopeKind.Element:
                var ids = new List<uint>();
                foreach (WingMember m in w.Members) if (!m.Released && m.Alive && m.Aircraft != null && w.ElementOf(m) == scope.Element) ids.Add(m.Aircraft.persistentID.Id);
                c.Selection.SelectElement(scope.Element, ids);
                break;
            case ScopeKind.Members: c.Selection.SelectOnly(scope.Members[0]); break;
            default: c.Selection.Clear(); break;
        }
        c.Rescope();
        c.Map.Arm(c, cell.Map);
    }

    private static void RunNow(GridCell cell, WingScope scope)
    {
        if (!Ready(out string why)) { WingToast.Show(why); return; }
        string refusal = OrderGrid.Why(cell, true, WingService.Instance.Members.Count, scope.Kind != ScopeKind.Wing);
        if (refusal != null) { WingToast.Show(refusal); return; }
        switch (cell.Order)
        {
            case GridOrder.Detach: WingToast.Show("Select the wingmen to detach"); break;
            case GridOrder.Dismiss:
                if (!dismissGate.Press("dismiss", Time.unscaledTime)) { WingToast.Show("Release every wingman to the game's AI? Do it again"); return; }
                WingCommands.Dismiss();
                break;
            default: WingCommands.RunGrid(cell.Order, scope); break;
        }
    }

    public static int Lines(string[] into, float now)
    {
        int n = 0;
        if (!Open)
        {
            into[n++] = "WING KEY";
            for (int i = 0; i < StanceBook.Slots && n < into.Length - 3; i++)
            {
                Stance s = WmcStanceActions.Book.Slot(i);
                into[n++] = Key(i + 1) + (s != null ? s.Name : "-");
            }
            into[n++] = "KEY  ORDER     " + numberOpen + "ENTER</color>  LADDER";
            return Readback(into, n, now);
        }
        LadderStep step = State.Step;
        int total = Total(step), per = PerPage(step, total), page = State.Page, pages = LadderState.PageCount(total, per);
        into[n++] = Header(step, page, pages);
        int count = LadderState.OnPage(total, per, page);
        for (int i = 0; i < count && n < into.Length - 3; i++) into[n++] = Key(i + 1) + Choice(step, page * per + i);
        int more = LadderState.MoreDigit(total, per);
        if (more > 0) into[n++] = Key(more) + "MORE  " + (page + 1) + "/" + pages;
        into[n++] = Key(0) + (step == LadderStep.Who ? "CLOSE" : "BACK");
        return Readback(into, n, now);
    }

    private static int Readback(string[] into, int n, float now)
    {
        if (WingAcks.Feed.Chips(now, chips) > 0 && n < into.Length) into[n++] = chips[0].Chip();
        return n;
    }

    private static string Key(int digit) => numberOpen + digit + "</color>  ";

    private static string Header(LadderStep step, int page, int pages)
    {
        sb.Length = 0; sb.Append("WING");
        if (step == LadderStep.Who) return sb.Append(" > WHO").ToString();
        BuildWho();
        string who = State.Who >= 0 && State.Who < whoCount ? whoLabel[State.Who] : "WING";
        sb.Length = 0; sb.Append(who);
        if (step == LadderStep.Do) sb.Append(" > ").Append(OrderGrid.RowLabels[page]).Append(pages > 1 ? "  " + (page + 1) + "/" + pages : "");
        else sb.Append(" > ").Append(CellAt(State.Do).Label).Append(" > WHERE");
        return sb.ToString();
    }

    private static string Choice(LadderStep step, int index)
    {
        switch (step)
        {
            case LadderStep.Who: return index < whoCount ? whoLabel[index] : "";
            case LadderStep.Do: GridCell cell = CellAt(index); return cell.Label + (cell.Input != GridInput.Now ? " >" : "");
            default: return index < whereCount ? where[index].Label : "";
        }
    }
}

/// <summary>
/// Reads the held wing key (keyboard or joystick) each frame and turns the digits, order letters and Enter pressed with it
/// into Call Ladder steps, stances or orders.
/// </summary>
internal static class WingChordInput
{
    private static readonly KeyCode[] letterCodes = BuildLetterCodes();
    private static string hotasText;
    private static HotasBinding hotas;
    private static bool hotasBound;

    public static bool Held { get; private set; }
    public static void Release() => Held = false;
    public static bool Typing => WmcNameField.Typing || InputFieldChecker.InsideInputField || MapTool.Typing();

    public static void Tick(WingSettings s, bool typing)
    {
        bool held = !typing && (KeyHeld(s) || HotasHeld(s));
        if (!held) { if (Held) { Held = false; WingCallLadder.Close(); } return; }
        Held = true;
        KeyCode wingKey = s.KeyWing.Value.MainKey;
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            if (WingCallLadder.Open) WingCallLadder.Close(); else WingCallLadder.Begin();
            return;
        }
        for (int d = 0; d <= 9; d++)
        {
            if (!Input.GetKeyDown(KeyCode.Alpha0 + d) && !Input.GetKeyDown(KeyCode.Keypad0 + d)) continue;
            Chord c = ChordResolver.Resolve(true, typing, WingCallLadder.Open, (char)('0' + d));
            if (c.Kind == ChordKind.Ladder) WingCallLadder.Press(c.Index);
            else if (c.Kind == ChordKind.Stance) WingCallLadder.RunStance(c.Index);
        }
        string keys = ChordResolver.OrderKeys;
        for (int i = 0; i < keys.Length; i++)
        {
            if (letterCodes[i] == wingKey || !Input.GetKeyDown(letterCodes[i])) continue;
            Chord c = ChordResolver.Resolve(true, typing, WingCallLadder.Open, keys[i]);
            if (c.Kind == ChordKind.Order) WingCallLadder.RunOrderKey(c.Index);
        }
    }

    private static bool KeyHeld(WingSettings s) => s.KeyWing.Value.MainKey != KeyCode.None && s.KeyWing.Value.IsPressed();

    private static bool HotasHeld(WingSettings s)
    {
        string text = s.HotasWingKey.Value;
        if (text != hotasText) { hotasText = text; hotasBound = HotasBinding.TryParse(text, out hotas); }
        if (!hotasBound || !Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return false;
        var sticks = Rewired.ReInput.controllers.Joysticks;
        if (sticks == null) return false;
        for (int j = 0; j < sticks.Count; j++)
        {
            Rewired.Joystick stick = sticks[j];
            if (stick != null && hotas.Button <= stick.buttonCount && hotas.Matches(stick.name) && stick.GetButton(hotas.Button - 1)) return true;
        }
        return false;
    }

    private static KeyCode[] BuildLetterCodes()
    {
        string keys = ChordResolver.OrderKeys;
        var codes = new KeyCode[keys.Length];
        for (int i = 0; i < keys.Length; i++) codes[i] = keys[i] == ',' ? KeyCode.Comma : KeyCode.A + (keys[i] - 'A');
        return codes;
    }
}

/// <summary>
/// Polls the single-press wing key bindings and HOTAS joystick buttons every frame and runs the bound command, such as form
/// up, call wingman, go high or autopilot off; can log button numbers.
/// </summary>
internal sealed class WingHotkeys : IWingService
{
    public string Name => "Hotkeys";
    private HotasBinding[] bindings;
    private bool[] bound;
    private string[] parsed;
    private bool anyBound, reported;

    public void Activate() { }
    public void Deactivate() { WingCallLadder.Close(); WingChordInput.Release(); }
    public void FixedTick(float dt) { }

    public void Tick(float dt)
    {
        WingSettings s = WingSettings.Instance;
        bool paused = GameplayUI.GameIsPaused, typing = WingChordInput.Typing;
        WingChordInput.Tick(s, typing || paused);
        if (paused) return;
        if (typing) { TickHotas(s); return; }
        if (Down(s.KeyCallWingman)) WingCommands.Call(1);
        if (Down(s.KeyFormUp)) WingCommands.FormUp();
        if (Down(s.KeyNextShape)) WingCommands.NextShape();
        if (Down(s.KeyNextSpacing)) WingCommands.CycleSpacing();
        if (Down(s.KeyDismiss)) WingCommands.Dismiss();
        if (Down(s.KeyBuddyAttack)) WingCommands.BuddyAttack();
        if (Down(s.KeyNextField)) WingCommands.NextField();
        if (Down(s.KeyMoveAhead)) WingCommands.MoveAhead();
        if (Down(s.KeyWmc)) WmcPanel.Instance?.Open();
        TickHotas(s);
    }

    private static bool Down(ConfigEntry<KeyboardShortcut> key) => key.Value.MainKey != KeyCode.None && key.Value.IsDown();

    private void TickHotas(WingSettings s)
    {
        Parse(s);
        if (!anyBound && !s.HotasLogButtons.Value) return;
        if (!Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return;
        var joysticks = Rewired.ReInput.controllers.Joysticks;
        if (joysticks == null || joysticks.Count == 0) return;
        for (int j = 0; j < joysticks.Count; j++)
        {
            Rewired.Joystick stick = joysticks[j];
            if (stick == null) continue;
            if (s.HotasLogButtons.Value)
                for (int b = 0; b < stick.buttonCount; b++)
                    if (stick.GetButtonDown(b)) WingLog.Logger?.LogInfo($"[Hotas] {stick.name}: button {b + 1}");
            if (!anyBound) continue;
            for (int i = 0; i < bindings.Length; i++)
            {
                if (!bound[i] || bindings[i].Button > stick.buttonCount || !bindings[i].Matches(stick.name)) continue;
                if (stick.GetButtonDown(bindings[i].Button - 1)) Run(WingSettings.HotasCommands[i]);
            }
        }
    }

    private void Parse(WingSettings s)
    {
        int n = s.Hotas.Length;
        if (bindings == null) { bindings = new HotasBinding[n]; bound = new bool[n]; parsed = new string[n]; }
        for (int i = 0; i < n; i++)
        {
            string text = s.Hotas[i].Value.Value;
            if (text == parsed[i]) continue;
            parsed[i] = text;
            bound[i] = HotasBinding.TryParse(text, out bindings[i]);
            if (!bound[i] && !string.IsNullOrWhiteSpace(text))
                WingLog.Logger?.LogWarning($"[Hotas] {s.Hotas[i].Key} = \"{text}\" is not <device>:<button>; ignored");
            reported = false;
        }
        if (reported) return;
        reported = true; anyBound = false;
        for (int i = 0; i < n; i++) anyBound |= bound[i];
    }

    private static void Run(string command)
    {
        switch (command)
        {
            case "CallWingman": WingCommands.Call(1); break;
            case "FormUp": WingCommands.FormUp(); break;
            case "NextShape": WingCommands.NextShape(); break;
            case "NextSpacing": WingCommands.CycleSpacing(); break;
            case "Dismiss": WingCommands.Dismiss(); break;
            case "Engage": WingCommands.Engage(); break;
            case "Disengage": WingCommands.Disengage(); break;
            case "AttackTarget": WingCommands.AttackTarget(); break;
            case "Splash": WingCommands.Splash(); break;
            case "ClearMySix": WingCommands.ClearMySix(); break;
            case "BogeyDope": WingCommands.BogeyDope(); break;
            case "Rtb": WingCommands.Rtb(); break;
            case "OrbitHere": WingCommands.OrbitHere(); break;
            case "GoHigh": WingCommands.Stack(WingCommands.GoHighMetres, "Going high"); break;
            case "GoLow": WingCommands.Stack(WingCommands.GoLowMetres, "Going low"); break;
            case "Level": WingCommands.Stack(0f, "Level with you"); break;
            case "ApOff": WingCommands.Autopilot(AutopilotCommand.Off); break;
            default: throw new InvalidOperationException("unknown HOTAS command " + command);
        }
    }
}

/// <summary>
/// Draws the wing strip in the lower left of the HUD: formation, autopilot status, each wingman's phase, slot error and
/// bingo time, order acknowledgements, or the Call Ladder while the wing key is held.
/// </summary>
internal sealed class WingHudPanel : IWingService
{
    private const float Width = 250f, MaxWidth = 500f, LineHeight = 17f, Pad = 8f, ChipHeight = 18f;
    private const float LampSize = 6f, LampGap = 6f, BarWidth = 40f, BarHeight = 3f, BarColumn = BarWidth + 10f;
    private const float BarFullM = 400f, InSlotM = 60f, BingoWarnSeconds = 120f, ShadeMargin = 4f;
    private static readonly Vector2 Anchor = new Vector2(372f, 24f);

    public string Name => "HUD";

    private struct MemberSlot { public TMP_Text Text; public Image Lamp; public AvGaugeGraphic Bar; }
    private struct ChipSlot { public AvFrame Frame; public TMP_Text Text; }

    private RectTransform root;
    private Canvas canvas, hudCanvas;
    private CombatHUD canvasOwner;
    private Image background, rail;
    private AvVector chrome;
    private int chromeKey, ladderVersion = -1, shownMembers, look = -1;
    private string lastTitleName, lastTitlePattern, lastTitleText;
    private int lastTitleSpacing = -1, lastTitleInSlot = -1, lastTitleCount = -1;
    private TMP_Text title, autopilot;
    private readonly MemberSlot[] slots = new MemberSlot[FormationCatalog.MaxSlots];
    private readonly ChipSlot[] chipSlots = new ChipSlot[AckFeed.MaxChips];
    private readonly TMP_Text[] ladder = new TMP_Text[WingCallLadder.MaxLines];
    private readonly AckLine[] chips = new AckLine[AckFeed.MaxChips];
    private readonly string[] ladderLines = new string[WingCallLadder.MaxLines];
    private float nextRefresh, sizedHeight;
    private bool stripSized, ladderShown, boardShowsWing, shownBoardWing;

    public void Activate() => Reset();
    public void Deactivate() => Reset();
    public void FixedTick(float dt) { }

    public void Tick(float dt)
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        WingService wing = WingService.Instance;
        boardShowsWing = HudBus.ShowsWing;
        bool show = !ForeignMods.HudOverlaysYielded && hud != null &&
            WingHudShow.ShouldShow(hud.isActiveAndEnabled, wing != null ? wing.Members.Count : 0, boardShowsWing,
                CockpitState.Autopilot.Available && CockpitState.Autopilot.Engaged, WingChordInput.Held);
        if (!show) { AvLay.Show(root, false); return; }
        if (hud != canvasOwner) { canvasOwner = hud; hudCanvas = hud.GetComponentInParent<Canvas>(); }
        Canvas c = hudCanvas;
        if (c == null) return;
        if (root == null || canvas != c) { Reset(); Build(hud, c); }
        AvLay.Show(root, true);
        if (root.anchoredPosition != Anchor) root.anchoredPosition = Anchor;
        // A style switch restyles now, not at the next 0.2 s refresh.
        if (look != HudLooks.Version) { look = HudLooks.Version; AvBind.Color(background, HudPlate.NavyColor); nextRefresh = 0f; stripSized = false; }
        if (Time.unscaledTime < nextRefresh && ladderVersion == WingCallLadder.Version && ladderShown == WingChordInput.Held && shownBoardWing == boardShowsWing) return;
        nextRefresh = Time.unscaledTime + 0.2f;
        ladderVersion = WingCallLadder.Version; ladderShown = WingChordInput.Held; shownBoardWing = boardShowsWing;
        if (ladderShown) RefreshLadder();
        else Refresh(wing);
    }

    private void Build(CombatHUD hud, Canvas c)
    {
        TMP_Text template = hud.GetComponentInChildren<TMP_Text>(includeInactive: true);
        if (template != null) WingUi.Font = template.font;
        canvas = c;
        var go = new GameObject("WingCommand_HudPanel", typeof(RectTransform));
        root = go.GetComponent<RectTransform>();
        root.SetParent(c.transform, worldPositionStays: false);
        root.SetAsLastSibling();
        root.anchorMin = root.anchorMax = Vector2.zero;
        root.pivot = Vector2.zero;
        root.anchoredPosition = Anchor;

        background = HudSprites.Child(root, "Shade", null, sliced: false);
        background.rectTransform.offsetMin = new Vector2(-ShadeMargin, -ShadeMargin);
        background.rectTransform.offsetMax = new Vector2(ShadeMargin, ShadeMargin);
        background.color = HudPlate.NavyColor;
        chrome = AvVector.CreateHud(root, "Chrome", 24);
        chromeKey = 0;

        rail = WingUi.Rule(root, new Rect(0f, -4f, 2f, LineHeight * 2f), AvTheme.Accent);
        rail.raycastTarget = false;
        float inner = Width - Pad - 6f;
        title = WingUi.Label(root, "", new Rect(Pad, -3f, inner, LineHeight), AvTheme.Accent, NativeType.Label, FontStyles.Bold, TextAlignmentOptions.Left);
        autopilot = WingUi.Label(root, "", new Rect(Pad, -3f - LineHeight, inner, LineHeight), AvTheme.Dim, NativeType.Label, FontStyles.Normal, TextAlignmentOptions.Left);
        for (int i = 0; i < slots.Length; i++)
        {
            float y = -3f - LineHeight * (i + 2);
            Image lamp = Owned("Lamp", AvSprites.White);
            AvLay.Place(lamp.rectTransform, Pad, -(y - (LineHeight - LampSize) * 0.5f), LampSize, LampSize);
            var barGo = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(root, false);
            var bar = barGo.AddComponent<AvGaugeGraphic>();
            bar.Shape = AvGaugeShape.Bar;
            bar.raycastTarget = false;
            RectTransform t = bar.rectTransform;
            t.anchorMin = t.anchorMax = new Vector2(1f, 1f);
            t.pivot = new Vector2(1f, 0.5f);
            t.sizeDelta = new Vector2(BarWidth, BarHeight);
            t.anchoredPosition = new Vector2(-Pad, y - LineHeight * 0.5f);
            slots[i] = new MemberSlot
            {
                Text = WingUi.Label(root, "", new Rect(Pad + LampSize + LampGap, y, inner, LineHeight), AvInk.Ink, NativeType.Label, FontStyles.Normal, TextAlignmentOptions.Left),
                Lamp = lamp, Bar = bar,
            };
        }
        for (int i = 0; i < chipSlots.Length; i++)
        {
            AvFrame frame = WingUi.Panel(root, new Rect(Pad, 0f, 120f, ChipHeight), Color.clear);
            frame.raycastTarget = false; frame.Fill = false; frame.Stroke = 1f;
            frame.Bracket = 4f; frame.BracketColor = Color.clear;
            TMP_Text text = WingUi.Label(root, "", new Rect(Pad + 5f, 0f, inner - 10f, ChipHeight), AvInk.Ink, NativeType.Label, FontStyles.Bold, TextAlignmentOptions.Left);
            AvBind.Active(frame, false); AvBind.Active(text, false);
            chipSlots[i] = new ChipSlot { Frame = frame, Text = text };
        }
        for (int i = 0; i < ladder.Length; i++)
        {
            ladder[i] = WingUi.Label(root, "", new Rect(Pad, -3f - LineHeight * i, inner, LineHeight), AvInk.Ink, NativeType.Label, i == 0 ? FontStyles.Bold : FontStyles.Normal, TextAlignmentOptions.Left);
            ladder[i].color = i == 0 ? AvTheme.Accent : AvInk.Ink;
            AvBind.Active(ladder[i], false);
        }
    }

    private Image Owned(string name, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(root, false);
        Image image = go.GetComponent<Image>();
        image.sprite = sprite; image.raycastTarget = false;
        return image;
    }

    private static Color Ink => VanillaHudStyle.Ink;
    private static Color InkDim => VanillaHudStyle.InkDim;
    private static Color Caution => VanillaHudStyle.Caution;
    private static Color Danger => VanillaHudStyle.WarningRed;

    private static int Severity(string phase, string binding, float bingoSeconds) =>
        binding == "GCAS" || binding == "COLL" || phase == "DEFEND" ? 2
        : phase == "BEHIND" || phase == "RTB" || phase == "REFIT" || phase == "MNVR" || bingoSeconds < BingoWarnSeconds ? 1 : 0;

    private static Color LampColor(string phase, int severity) =>
        severity == 2 || phase == "FIGHT" ? Danger : severity == 1 ? Caution : phase == "SLOT" ? Ink : InkDim;

    private void Refresh(WingService wing)
    {
        AvBind.Color(background, HudPlate.NavyColor);
        SetLadder(false);
        bool changed = !stripSized;
        int n = wing != null && !boardShowsWing ? Mathf.Min(wing.Members.Count, slots.Length) : 0;
        shownMembers = n;
        int worst = 0, inSlot = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            MemberSlot s = slots[i];
            bool on = i < n;
            AvBind.Active(s.Lamp, on);
            AvBind.Active(s.Bar, on);
            if (!on) { changed |= AvBind.Text(s.Text, ""); continue; }
            WingMember m = wing.Members[i];
            bool behind = m.Brain.LastRejoin.FallingBehind;
            string phase = WingHudText.Duty(m.Engaged, m.Recovery != null, m.Recovery != null ? m.Recovery.Intent : RecoveryIntent.Rtb)
                           ?? (m.Settle != null ? WingHudText.Settle(m.Settle.Phase) : null)
                           ?? WingHudText.Phase(m.Brain.Mind.Current, behind);
            string binding = WingHudText.Binding(m.Brain.Pipeline.Report);
            WingFrame f = wing.FrameOf(m);
            float error = f != null && m.Brain.Slot < f.Count ? (f.Slots[m.Brain.Slot].Ref.Pos - m.Last.Pos).Length : 0f;
            float bingo = m.Bingo.SecondsToBingo;
            changed |= AvBind.Text(s.Text, WingHudText.Member(m.Seat, phase, error, binding, WingHudText.BingoTime(bingo)));
            int severity = Severity(phase, binding, bingo);
            worst = Mathf.Max(worst, severity);
            if (phase == "SLOT" && error < InSlotM) inSlot++;
            AvBind.Color(s.Text, severity == 2 ? Danger : severity == 1 ? Caution : Ink);
            FontStyles style = severity > 0 ? FontStyles.Bold : FontStyles.Normal;
            if (s.Text.fontStyle != style) s.Text.fontStyle = style;
            AvBind.Color(s.Lamp, LampColor(phase, severity));
            Color barColor = error < InSlotM ? Ink : error < BarFullM * 0.5f ? InkDim : Caution;
            Color trackColor = Color.Lerp(Color.black, barColor, 0.15f).WithAlpha(0.8f);
            if (s.Bar.FillColor != barColor || s.Bar.Track != trackColor)
            {
                s.Bar.FillColor = s.Bar.FillEnd = barColor;
                s.Bar.Track = trackColor;
                s.Bar.SetVerticesDirty();
            }
            s.Bar.Value = Mathf.Max(Mathf.Clamp01(error / BarFullM), 0.04f);
        }
        FormationSelection sel = wing?.Selection;
        string titleText;
        if (n > 0 && sel != null)
        {
            string fName = sel.Current.Name;
            int spacing = (int)sel.Spacing;
            string pattern = wing.Doctrine.PatternName;
            if (lastTitleCount != n || lastTitleInSlot != inSlot || lastTitleSpacing != spacing ||
                !string.Equals(lastTitleName, fName, StringComparison.Ordinal) ||
                !string.Equals(lastTitlePattern, pattern, StringComparison.Ordinal))
            {
                lastTitleCount = n;
                lastTitleInSlot = inSlot;
                lastTitleSpacing = spacing;
                lastTitleName = fName;
                lastTitlePattern = pattern;
                lastTitleText = $"{fName.ToUpperInvariant()}  {sel.Spacing.ToString().ToUpperInvariant()}  {pattern}  {inSlot}/{n} SLOT";
            }
            titleText = lastTitleText;
        }
        else
        {
            titleText = "AUTOPILOT";
        }
        changed |= AvBind.Text(title, titleText);
        changed |= AvBind.Text(autopilot, CockpitState.Autopilot.Available ? CockpitState.Autopilot.Status : "");
        Color lit = worst == 2 ? Danger : worst == 1 ? Caution : Ink;
        AvBind.Color(rail, lit); AvBind.Color(title, Ink); AvBind.Color(autopilot, Ink);
        float height = LineHeight * (2 + n) + 8f;
        int shown = WingAcks.Feed.Chips(Time.unscaledTime, chips);
        for (int i = 0; i < chipSlots.Length; i++)
        {
            ChipSlot c = chipSlots[i];
            bool on = i < shown;
            AvBind.Active(c.Frame, on); AvBind.Active(c.Text, on);
            if (!on) continue;
            Color state = chips[i].Accepted ? Ink : Danger;
            AvBind.Text(c.Text, chips[i].Chip()); AvBind.Color(c.Text, state);
            if (c.Frame.BracketColor != state) { c.Frame.BracketColor = state; c.Frame.SetVerticesDirty(); }
            float w = Mathf.Min(Width - Pad - 6f, c.Text.preferredWidth + 12f);
            AvBind.Place(c.Frame.rectTransform, Pad, height + 2f, w, ChipHeight);
            AvBind.Place(c.Text.rectTransform, Pad + 6f, height + 2f, w - 8f, ChipHeight);
            height += ChipHeight + 3f;
        }
        if (shown > 0) height += 3f;
        if (changed || height != sizedHeight) { Size(height); sizedHeight = height; }
        stripSized = true;
    }

    private void RefreshLadder()
    {
        SetLadder(true);
        int n = WingCallLadder.Lines(ladderLines, Time.unscaledTime);
        int shown = WingAcks.Feed.Chips(Time.unscaledTime, chips);
        for (int i = 0; i < ladder.Length; i++)
        {
            bool on = i < n;
            AvBind.Active(ladder[i], on);
            if (!on) continue;
            AvBind.Text(ladder[i], ladderLines[i]);
            bool readback = i == n - 1 && i > 0 && shown > 0 && ladderLines[i] == chips[0].Chip();
            AvBind.Color(ladder[i], i == 0 || !readback ? Ink : chips[0].Accepted ? Ink : Danger);
        }
        AvBind.Color(rail, Ink); stripSized = false; Size(LineHeight * n + 8f);
    }

    private void SetLadder(bool on)
    {
        AvBind.Active(title, !on); AvBind.Active(autopilot, !on);
        for (int i = 0; i < slots.Length; i++)
        {
            AvBind.Active(slots[i].Text, !on);
            if (on) { AvBind.Active(slots[i].Lamp, false); AvBind.Active(slots[i].Bar, false); }
        }
        if (!on) return;
        shownMembers = 0;
        for (int i = 0; i < chipSlots.Length; i++) { AvBind.Active(chipSlots[i].Frame, false); AvBind.Active(chipSlots[i].Text, false); }
    }

    private void Size(float height)
    {
        float need = 0f, rowNeed = 0f;
        Fit(title, ref need); Fit(autopilot, ref need);
        for (int i = 0; i < slots.Length; i++) Fit(slots[i].Text, ref rowNeed);
        for (int i = 0; i < ladder.Length; i++) Fit(ladder[i], ref need);
        if (shownMembers > 0) need = Mathf.Max(need, rowNeed + LampSize + LampGap + BarColumn);
        float w = Mathf.Clamp(need + Pad + 8f, Width, MaxWidth), inner = w - Pad - 6f;
        Inner(title, inner); Inner(autopilot, inner);
        for (int i = 0; i < slots.Length; i++) Inner(slots[i].Text, inner - LampSize - LampGap - BarColumn);
        for (int i = 0; i < ladder.Length; i++) Inner(ladder[i], inner);
        rail.rectTransform.sizeDelta = new Vector2(2f, height - 8f);
        root.sizeDelta = new Vector2(w, height);
        PaintChrome(w, height);
    }

    private void PaintChrome(float w, float height)
    {
        TMP_Text caption = ladderShown ? ladder[0] : title;
        bool shelf = caption != null && caption.gameObject.activeSelf && !string.IsNullOrEmpty(caption.text);
        float shelfY = height - 3f - LineHeight;
        Color ink = Ink;
        int key = (int)(w * 2f) * 7919 + (int)(height * 2f) * 31 + (shelf ? 104729 : 0) + ((Color32)ink).GetHashCode() + HudLooks.Version * 15485863;
        if (key == chromeKey) return;
        chromeKey = key;
        Rgba white = Color.white.ToRgba();
        AvQuadBuffer b = chrome.Buffer;
        b.Clear();
        if (shelf && w > Pad * 2f) AvStrokes.Line(b, Pad, shelfY, w - Pad, shelfY, HudStroke.Hairline, white);
        chrome.color = ink.WithAlpha(HudInk.LineMid);
        chrome.Commit();
    }

    private static void Fit(TMP_Text t, ref float need) { if (t != null && t.gameObject.activeSelf && !string.IsNullOrEmpty(t.text)) need = Mathf.Max(need, t.preferredWidth); }
    private static void Inner(TMP_Text t, float width) { if (t == null) return; RectTransform r = t.rectTransform; if (!Mathf.Approximately(r.sizeDelta.x, width)) r.sizeDelta = new Vector2(width, r.sizeDelta.y); }

    private void Reset()
    {
        if (root != null) UnityEngine.Object.Destroy(root.gameObject);
        root = null; chrome = null; chromeKey = 0; canvas = null; canvasOwner = null; hudCanvas = null;
        background = rail = null; title = autopilot = null;
        lastTitleCount = lastTitleInSlot = lastTitleSpacing = -1;
        lastTitleName = lastTitlePattern = lastTitleText = null;
        Array.Clear(slots, 0, slots.Length);
        Array.Clear(chipSlots, 0, chipSlots.Length);
        Array.Clear(ladder, 0, ladder.Length);
        nextRefresh = 0f; stripSized = false; ladderVersion = -1; shownMembers = 0;
    }
}

internal static class WingHudShow
{
    public static bool ShouldShow(bool hudUp, int members, bool boardShowsWing, bool autopilot, bool chordHeld) =>
        hudUp && ((members > 0 && !boardShowsWing) || autopilot || chordHeld);
}

/// <summary>
/// Draws helmet display marks in cockpit view: wingman numbers near the line of sight, chevrons on the wing's targets and
/// SAR diamonds on downed pilots; in practice only the host sees them.
/// </summary>
internal sealed class WingHmdMarkers : IWingService
{
    private const float CosLookCone = 0.81915204f; // 35 deg half-angle look cone
    private const int MaxMembers = 4, MaxTargetTicks = 8, MaxSarBeacons = 4;
    private static readonly string[] MemberNumbers = { "1", "2", "3", "4" };

    public string Name => "HmdMarkers";

    private readonly HudMarkerCanvas canvas = new HudMarkerCanvas();
    private readonly List<Aircraft> clientMembers = new List<Aircraft>(8);
    private readonly List<Unit> downedScratch = new List<Unit>(8);
    private readonly List<Unit> drawnTargets = new List<Unit>(MaxTargetTicks);
    private TMP_Text[] memberLabels, sarLabels;
    private AvVector vectors;
    private bool wanted, subscribed;
    private float nextDownedPoll;

    public void Activate()
    {
        Reset();
        if (!subscribed) { subscribed = true; HudLayer.Paint += OnPaint; }
    }

    public void Deactivate()
    {
        if (subscribed) { subscribed = false; HudLayer.Paint -= OnPaint; }
        Reset();
    }

    public void FixedTick(float dt) { }

    public void Tick(float dt)
    {
        if (!TryGetCockpitContext(out CameraStateManager camState, out Aircraft me) ||
            WingSettings.Instance == null || WingSettings.Instance.MapMarkers.Value == HighlightMode.Off)
        {
            Hide();
            return;
        }

        bool layer = HudLayer.Enabled && HudLayer.Ensure();
        if (canvas.Root != null && layer != canvas.InLayer) Reset();
        if (canvas.Root == null) Build(layer);
        if (canvas.Root == null) { wanted = false; return; }

        wanted = true;
        if (!canvas.InLayer) Render(camState.mainCamera, default, me);
    }

    private void OnPaint(HudView view)
    {
        if (!canvas.InLayer || !wanted || canvas.Root == null || !view.Valid || !HudLayer.Enabled) return;
        if (!TryGetCockpitContext(out _, out Aircraft me) ||
            WingSettings.Instance == null || WingSettings.Instance.MapMarkers.Value == HighlightMode.Off)
        {
            Hide();
            return;
        }
        canvas.FitToLayer(view);
        Render(view.Cam, view, me);
    }

    private static bool TryGetCockpitContext(out CameraStateManager camState, out Aircraft me)
    {
        camState = null;
        me = null;
        if (Application.isBatchMode || ForeignMods.HudOverlaysYielded || !CockpitOverlayGate.Open()) return false;
        camState = SceneSingleton<CameraStateManager>.i;
        if (camState == null || camState.currentState != camState.cockpitState || camState.mainCamera == null) return false;
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        me = hud != null ? hud.aircraft : null;
        return me != null && !me.disabled && !me.HasEjected();
    }

    private void Build(bool layer)
    {
        canvas.Create("WingCommand_HmdMarkers", null, layer);
        if (canvas.Root == null) return;
        bool nativeStyle = VanillaHudStyle.TryCockpit(out VanillaHudStyle.CockpitStyle style);
        TMP_FontAsset font = nativeStyle ? style.Font : null;
        Material material = nativeStyle ? style.FontMaterial : null;
        if (font == null && VanillaHudStyle.TryHudFont(out TMP_FontAsset hudFont, out Material hudMaterial))
        {
            font = hudFont;
            material = hudMaterial;
        }
        if (font == null) font = AvType.VanillaFallback;

        vectors = AvVector.Create(canvas.Root, "WingHmdVectors", 64);
        memberLabels = new TMP_Text[MaxMembers];
        for (int i = 0; i < MaxMembers; i++)
            memberLabels[i] = CreateTag(canvas.Root, "WingNum" + (i + 1), font, material, NativeType.Label, TextAlignmentOptions.MidlineLeft);

        sarLabels = new TMP_Text[MaxSarBeacons];
        for (int i = 0; i < MaxSarBeacons; i++)
            sarLabels[i] = CreateTag(canvas.Root, "WingSar" + i, font, material, NativeType.Label, TextAlignmentOptions.Bottom);
    }

    private static TMP_Text CreateTag(RectTransform parent, string name, TMP_FontAsset font, Material material, float size, TextAlignmentOptions align)
    {
        TextMeshProUGUI label = HudText.Make(parent, name, font, material, align, size, TextOverflowModes.Overflow);
        RectTransform rt = label.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(48f, 20f);
        label.richText = false;
        label.fontStyle = FontStyles.Bold;
        label.gameObject.SetActive(false);
        return label;
    }

    private void Render(Camera cam, HudView view, Aircraft me)
    {
        if (cam == null || canvas.Root == null) return;
        Color allClear = VanillaHudStyle.Colours.AllClear;
        Rgba allClearRgba = allClear.ToRgba();
        float halfW = canvas.Root.rect.width * 0.5f - 28f;
        float halfH = canvas.Root.rect.height * 0.5f - 28f;
        Vector3 eye = cam.transform.position;
        Vector3 fwd = cam.transform.forward;

        AvQuadBuffer buf = vectors != null ? vectors.Buffer : null;
        buf?.Clear();

        int shownMembers = 0;
        WingService w = WingService.Instance;
        if (w != null)
        {
            for (int i = 0; i < w.Members.Count && shownMembers < MaxMembers; i++)
            {
                WingMember m = w.Members[i];
                if (m.Released || !m.Alive || m.Aircraft == null || m.Aircraft.disabled || m.Number < 1 || m.Number > MaxMembers) continue;
                Vector3 pos = m.Aircraft.transform.position;
                if (!InCone(eye, fwd, pos) || !canvas.Project(cam, view, pos, out Vector2 local)) continue;
                if (Mathf.Abs(local.x) > halfW || Mathf.Abs(local.y) > halfH) continue;
                PlaceTag(memberLabels[shownMembers++], local + new Vector2(14f, 8f), MemberNumbers[m.Number - 1], allClear);
            }

            if (WingSettings.Instance != null && WingSettings.Instance.MapMarkers.Value == HighlightMode.WingAndTargets && buf != null)
            {
                Rgba hostile = VanillaHudStyle.Tokens.HostileRgba;
                drawnTargets.Clear();
                for (int i = 0; i < w.Members.Count && drawnTargets.Count < MaxTargetTicks; i++)
                {
                    WingMember m = w.Members[i];
                    if (m.Released || !m.Alive) continue;
                    Unit target = WingMarkers.TargetOf(m);
                    if (target == null || target.disabled || target.NetworkHQ == null || target.NetworkHQ == me.NetworkHQ || ContainsUnit(drawnTargets, target)) continue;
                    drawnTargets.Add(target);
                    if (!canvas.Project(cam, view, target.transform.position, out Vector2 local)) continue;
                    if (Mathf.Abs(local.x) > halfW || Mathf.Abs(local.y) > halfH) continue;
                    AvStrokes.Line(buf, local.x + 18f, local.y + 5f, local.x + 14f, local.y, 1.5f, hostile);
                    AvStrokes.Line(buf, local.x + 14f, local.y, local.x + 18f, local.y - 5f, 1.5f, hostile);
                }
            }
        }
        else if (WingRosterState.Count > 0)
        {
            WingRosterState.ResolveAircraft(clientMembers);
            for (int i = 0; i < clientMembers.Count && i < MaxMembers && shownMembers < MaxMembers; i++)
            {
                Aircraft wingman = clientMembers[i];
                if (wingman == null || wingman.disabled || ReferenceEquals(wingman, me)) continue;
                Vector3 pos = wingman.transform.position;
                if (!InCone(eye, fwd, pos) || !canvas.Project(cam, view, pos, out Vector2 local)) continue;
                if (Mathf.Abs(local.x) > halfW || Mathf.Abs(local.y) > halfH) continue;
                PlaceTag(memberLabels[shownMembers++], local + new Vector2(14f, 8f), MemberNumbers[i], allClear);
            }
        }

        if (Time.unscaledTime >= nextDownedPoll)
        {
            nextDownedPoll = Time.unscaledTime + 0.25f;
            downedScratch.Clear();
            WingSearchAndRescue.CollectDowned(downedScratch);
        }

        int shownSar = 0;
        for (int i = 0; i < downedScratch.Count && shownSar < MaxSarBeacons; i++)
        {
            Unit pilot = downedScratch[i];
            if (pilot == null || pilot.disabled) continue;
            if (me.NetworkHQ != null && pilot.NetworkHQ != null && pilot.NetworkHQ != me.NetworkHQ) continue;
            if (!canvas.Project(cam, view, pilot.transform.position, out Vector2 local)) continue;
            if (Mathf.Abs(local.x) > halfW || Mathf.Abs(local.y) > halfH) continue;
            if (buf != null) AvStrokes.Diamond(buf, local.x, local.y, 9f, 1.4f, allClearRgba);
            PlaceTag(sarLabels[shownSar++], local + new Vector2(0f, 13f), "SAR", allClear);
        }

        for (int i = shownMembers; memberLabels != null && i < memberLabels.Length; i++) AvBind.Active(memberLabels[i], false);
        for (int i = shownSar; sarLabels != null && i < sarLabels.Length; i++) AvBind.Active(sarLabels[i], false);
        if (vectors != null) vectors.Commit();
    }

    private static bool InCone(Vector3 eye, Vector3 fwd, Vector3 pos)
    {
        Vector3 to = pos - eye;
        float sqr = to.sqrMagnitude;
        return sqr >= 1f && Vector3.Dot(fwd, to) / Mathf.Sqrt(sqr) >= CosLookCone;
    }

    private static bool ContainsUnit(List<Unit> list, Unit unit)
    {
        for (int i = 0; i < list.Count; i++)
            if (ReferenceEquals(list[i], unit)) return true;
        return false;
    }

    private static void PlaceTag(TMP_Text label, Vector2 pos, string text, Color color)
    {
        if (label == null) return;
        AvBind.Active(label, true);
        AvBind.Text(label, text);
        AvBind.Color(label, color);
        RectTransform rt = label.rectTransform;
        if (rt.anchoredPosition != pos) rt.anchoredPosition = pos;
    }

    private void Hide()
    {
        wanted = false;
        if (memberLabels != null)
            for (int i = 0; i < memberLabels.Length; i++) AvBind.Active(memberLabels[i], false);
        if (sarLabels != null)
            for (int i = 0; i < sarLabels.Length; i++) AvBind.Active(sarLabels[i], false);
        if (vectors != null) { vectors.Buffer.Clear(); vectors.Commit(); }
    }

    private void Reset()
    {
        wanted = false;
        nextDownedPoll = 0f;
        downedScratch.Clear();
        drawnTargets.Clear();
        clientMembers.Clear();
        canvas.Clear();
        memberLabels = null;
        sarLabels = null;
        vectors = null;
    }
}

internal static class WingMapTint
{
    private static bool warned;

    public static void Restore(Unit unit)
    {
        if (unit == null || SceneSingleton<DynamicMap>.i == null) return;
        try { if (!DynamicMap.TryGetMapIcon(unit, out UnitMapIcon icon) || icon == null) return; icon.UpdateColor(); Apply(icon); }
        catch (Exception e) { Warn(e); }
    }

    public static void Reassert(Unit unit)
    {
        if (unit == null || SceneSingleton<DynamicMap>.i == null) return;
        try { if (DynamicMap.TryGetMapIcon(unit, out UnitMapIcon icon)) Apply(icon); }
        catch (Exception e) { Warn(e); }
    }

    private static void Warn(Exception e)
    {
        if (warned) return;
        warned = true;
        WingLog.Logger?.LogWarning("[Map] wing marks failed once (further failures are silent): " + e.Message);
    }

    internal static void Apply(UnitMapIcon icon)
    {
        if (icon == null || icon.iconImage == null) return;
        WingMarkers.Role role = WingMarkers.RoleOf(icon.unit, out int element, out int number);
        WmcPanel panel = WmcPanel.Instance;
        bool wmc = panel != null && panel.Visible;
        bool isPlayer = SceneSingleton<CombatHUD>.i != null && ReferenceEquals(SceneSingleton<CombatHUD>.i.aircraft, icon.unit);
        icon.iconImage.raycastTarget = MapSelectionPolicy.IconReceivesPointer(isPlayer, icon.isSelected, role == WingMarkers.Role.Member, wmc);
        HighlightMode mode = WingSettings.Instance != null ? WingSettings.Instance.MapMarkers.Value : HighlightMode.Off;
        bool selected = wmc && role == WingMarkers.Role.Member && icon.unit is Aircraft a && panel.Context.Selection.Contains(a.persistentID.Id);
        WingMapPresentation p = WingMapPresentation.Resolve(role == WingMarkers.Role.Member, role == WingMarkers.Role.Target,
            mode != HighlightMode.Off, mode == HighlightMode.WingAndTargets, wmc, selected, role == WingMarkers.Role.Downed);
        string status = role == WingMarkers.Role.Member ? (mode != HighlightMode.Off ? WingMarkers.Badge(element, number) : null)
            : role == WingMarkers.Role.Downed ? WingMarkers.DownedLabel(icon.unit) : null;
        WingMarkerBadge.Apply(icon.iconImage, p, WingMarkers.ColorOf(role, element), status);
    }
}

/// <summary>
/// Draws the coloured ring, selection brackets and element badge text around a wing icon on the map, keeping them upright
/// and the same screen size at any zoom.
/// </summary>
internal static class WingMarkerBadge
{
    private const string LayerObjectName = "WingCommand_BadgeLayer", RingObjectName = "WingCommand_MembershipRing";
    private const string SelectionObjectName = "WingCommand_SelectionBadge", StatusObjectName = "WingCommand_StatusLabel";
    private const float PollIntervalSeconds = 0.06f;
    private const int RingSegments = 24;

    private sealed class Slots
    {
        public RectTransform Layer;
        public Image Selection;
        public TMP_Text Status;
        public WingMapPresentation.OutlineKind Outline;
        public Color Color;
        public string StatusText;
        public bool CommandBrackets;
        public WingMapBadgeGeometry Geometry;
        public Vector3 LastHostScale;
        public Quaternion LastHostRot;
        public Quaternion LastCanvasRot;
        public Rect LastHostRect;
        public int LastProjRev = -1;
        public bool PoseDirty = true;
    }

    private static readonly Dictionary<Image, Slots> slots = new Dictionary<Image, Slots>();
    private static readonly List<Image> deadHosts = new List<Image>();
    private static MapOverlayHost ringHost;
    private static Transform ringParent;
    private static Material outlined;
    private static float nextTick;
    private static bool ringsDirty;

    internal static void Reset()
    {
        slots.Clear();
        deadHosts.Clear();
        if (ringHost != null) { ringHost.Destroy(); ringHost = null; }
        ringParent = null;
        nextTick = 0f;
        ringsDirty = false;
    }

    internal static void ReleaseMaterial()
    {
        Reset();
        if (outlined != null) { UnityEngine.Object.Destroy(outlined); outlined = null; }
    }

    private static Slots SlotsOf(Image host)
    {
        if (slots.TryGetValue(host, out Slots known)) return known;
        if (slots.Count > 512) PruneDead();
        Transform layer = host.transform.Find(LayerObjectName);
        if (layer != null)
        {
            Transform oldRing = layer.Find(RingObjectName);
            if (oldRing != null) { oldRing.gameObject.SetActive(false); UnityEngine.Object.Destroy(oldRing.gameObject); }
        }
        Transform selection = layer != null ? layer.Find(SelectionObjectName) : null;
        Transform status = layer != null ? layer.Find(StatusObjectName) : null;
        return slots[host] = new Slots
        {
            Layer = layer as RectTransform,
            Selection = selection != null ? selection.GetComponent<Image>() : null,
            Status = status != null ? status.GetComponent<TMP_Text>() : null,
        };
    }

    private static void PruneDead()
    {
        deadHosts.Clear();
        foreach (Image h in slots.Keys) if (h == null) deadHosts.Add(h);
        for (int i = 0; i < deadHosts.Count; i++) slots.Remove(deadHosts[i]);
        deadHosts.Clear();
    }

    public static void Apply(Image host, WingMapPresentation presentation, Color color, string status = null)
    {
        if (host == null) return;
        Slots known = SlotsOf(host);
        bool outlinedRing = presentation.Outline != WingMapPresentation.OutlineKind.None;
        bool wantLayer = presentation.CommandBrackets || (outlinedRing && !string.IsNullOrEmpty(status));
        bool sameState = known.Outline == presentation.Outline
            && known.Color == color
            && known.CommandBrackets == presentation.CommandBrackets
            && string.Equals(known.StatusText, status, StringComparison.Ordinal);

        if (sameState && (!wantLayer || known.Layer != null)) return;
        bool ringChanged = known.Outline != presentation.Outline || (outlinedRing && known.Color != color);
        known.Outline = presentation.Outline;
        known.Color = color;
        known.CommandBrackets = presentation.CommandBrackets;
        known.StatusText = status;

        if (!outlinedRing && !presentation.CommandBrackets)
        {
            AvBind.Active(known.Layer, false);
            AvBind.Active(known.Selection, false);
            AvBind.Active(known.Status, false);
            if (ringChanged) ringsDirty = true;
            return;
        }

        if (ringChanged) ringsDirty = true;
        if (!wantLayer)
        {
            AvBind.Active(known.Layer, false);
            AvBind.Active(known.Selection, false);
            AvBind.Active(known.Status, false);
            known.PoseDirty = true;
            return;
        }

        if (known.Layer == null)
        {
            var go = new GameObject(LayerObjectName, typeof(RectTransform));
            known.Layer = go.GetComponent<RectTransform>();
            known.Layer.SetParent(host.rectTransform, false);
        }
        AvBind.Active(known.Layer, true);
        EnsureSelection(known, presentation.CommandBrackets, color);
        EnsureStatus(known, status, color);
        if (!sameState) known.PoseDirty = true;
    }

    internal static void Tick(bool force = false)
    {
        if (slots.Count == 0)
        {
            if (ringHost != null) ringHost.SetVisible(false);
            return;
        }
        float now = Time.unscaledTime;
        if (!force && !ringsDirty && now < nextTick) return;
        nextTick = now + PollIntervalSeconds;

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        Transform iconLayer = map != null && map.iconLayer != null && map.iconLayer.gameObject.activeInHierarchy
            ? map.iconLayer.transform : null;

        AvVector ringVec = EnsureRingHost(iconLayer);
        AvQuadBuffer ringBuf = ringVec != null ? ringVec.Buffer : null;
        RectTransform vecRt = ringVec != null ? ringVec.rectTransform : null;
        float localPerPx = 0f;
        if (vecRt != null)
        {
            Canvas vecCanvas = ringHost.Canvas != null ? ringHost.Canvas.rootCanvas : null;
            Camera vecCam = vecCanvas != null && vecCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? vecCanvas.worldCamera : null;
            Vector2 v0 = ScreenPoint(vecRt, Vector2.zero, vecCam);
            float pxPerUnit = Vector2.Distance(v0, ScreenPoint(vecRt, Vector2.right, vecCam));
            localPerPx = 1f / Mathf.Max(0.0001f, pxPerUnit);
            ringBuf.Clear();
        }

        int projRev = WmcMapProjection.Revision;
        bool anyRing = false, named = DynamicMap.mapMaximized || MapTool.QuickMapActive || WmcPanel.Instance != null && WmcPanel.Instance.Visible;
        deadHosts.Clear();

        foreach (KeyValuePair<Image, Slots> kv in slots)
        {
            Image host = kv.Key;
            Slots slot = kv.Value;
            if (host == null) { deadHosts.Add(host); continue; }
            bool active = host.gameObject.activeInHierarchy &&
                (slot.Outline != WingMapPresentation.OutlineKind.None || slot.CommandBrackets);
            if (!active)
            {
                AvBind.Active(slot.Layer, false);
                continue;
            }

            bool needLayer = slot.CommandBrackets || !string.IsNullOrEmpty(slot.StatusText);
            if (needLayer && slot.Layer != null) AvBind.Active(slot.Layer, true);
            // On the small map the wing flies too close together for its names; the wing block has them.
            AvBind.Active(slot.Status, !string.IsNullOrEmpty(slot.StatusText) && (named || slot.Outline == WingMapPresentation.OutlineKind.Downed));

            Canvas canvas = host.canvas != null ? host.canvas.rootCanvas : null;
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector3 hostScale = host.transform.localScale;
            Quaternion hostRot = host.transform.rotation;
            Quaternion canvasRot = canvas != null ? canvas.transform.rotation : Quaternion.identity;
            Rect hostRect = host.rectTransform.rect;

            bool poseChanged = slot.PoseDirty
                || slot.LastProjRev != projRev
                || (slot.LastHostScale - hostScale).sqrMagnitude > 1e-6f
                || Quaternion.Angle(slot.LastHostRot, hostRot) > 0.05f
                || Quaternion.Angle(slot.LastCanvasRot, canvasRot) > 0.05f
                || slot.LastHostRect != hostRect;

            if (poseChanged)
            {
                slot.PoseDirty = false;
                slot.LastProjRev = projRev;
                slot.LastHostScale = hostScale;
                slot.LastHostRot = hostRot;
                slot.LastCanvasRot = canvasRot;
                slot.LastHostRect = hostRect;
                slot.Geometry = MeasureBadge(host, camera);

                if (needLayer && slot.Layer != null)
                {
                    CancelIconScale(hostScale, slot.Layer);
                    if (slot.Selection != null && slot.Selection.gameObject.activeSelf)
                    {
                        AlignToScreen(slot.Layer, slot.Selection.rectTransform, canvasRot, camera);
                        SetSizeDelta(slot.Selection.rectTransform, Vector2.one * (slot.Geometry.CommandHalfExtentPixels * 2f));
                    }
                    if (slot.Status != null && slot.Status.gameObject.activeSelf)
                    {
                        PlaceStatusLabel(slot.Layer, slot.Status, host, slot.Geometry, canvasRot, camera);
                    }
                }
            }

            if (slot.Outline != WingMapPresentation.OutlineKind.None && ringBuf != null && slot.Geometry.InnerRadiusPixels > 0f)
            {
                Vector3 centerLocal = vecRt.InverseTransformPoint(host.rectTransform.position);
                float midRadiusPx = (slot.Geometry.InnerRadiusPixels + slot.Geometry.OuterRadiusPixels) * 0.5f;
                AvStrokes.Ring(ringBuf, centerLocal.x, centerLocal.y, midRadiusPx * localPerPx,
                    RingSegments, WingMapBadgeGeometry.StrokePixels * localPerPx, slot.Color.ToRgba());
                anyRing = true;
            }
        }

        for (int i = 0; i < deadHosts.Count; i++) slots.Remove(deadHosts[i]);
        deadHosts.Clear();

        if (ringHost != null)
        {
            ringHost.SetVisible(anyRing);
            if (anyRing)
            {
                ringHost.ToFirst();
                ringHost.Vector.Commit();
            }
        }
        ringsDirty = false;
    }

    private static AvVector EnsureRingHost(Transform iconLayer)
    {
        if (iconLayer == null)
        {
            if (ringHost != null) ringHost.SetVisible(false);
            return null;
        }
        if (ringParent != iconLayer || ringHost == null || ringHost.Root == null)
        {
            if (ringHost != null) ringHost.Destroy();
            ringParent = iconLayer;
            ringHost = MapOverlayHost.Create((RectTransform)iconLayer, "WingCommand_RingLayer",
                interactive: false, vectorCapacity: 1024, firstSibling: true);
            if (ringHost != null && ringHost.Vector != null)
                AvLay.Fill(ringHost.Vector.rectTransform);
        }
        return ringHost != null ? ringHost.Vector : null;
    }

    private static void EnsureSelection(Slots known, bool selected, Color color)
    {
        Image badge = known.Selection;
        if (!selected) { AvBind.Active(badge, false); return; }
        if (badge == null)
        {
            var go = new GameObject(SelectionObjectName, typeof(RectTransform), typeof(Image));
            badge = go.GetComponent<Image>();
            badge.rectTransform.SetParent(known.Layer, worldPositionStays: false);
            badge.sprite = IconFactory.Get("selection");
            badge.preserveAspect = true;
            badge.raycastTarget = false;
            known.Selection = badge;
            known.PoseDirty = true;
        }
        AvBind.Active(badge, true);
        AvBind.Color(badge, Color.Lerp(color, Color.white, 0.65f).WithAlpha(1f));
    }

    private static void EnsureStatus(Slots known, string text, Color color)
    {
        TMP_Text label = known.Status;
        if (string.IsNullOrEmpty(text)) { AvBind.Active(label, false); return; }
        if (label == null)
        {
            label = AvText.Make(known.Layer, StatusObjectName, AvTextRole.Micro, "", TextAlignmentOptions.Center);
            label.fontStyle = FontStyles.Bold;
            label.raycastTarget = false; label.fontSharedMaterial = Outlined(label.fontSharedMaterial);
            SetSizeDelta(label.rectTransform, new Vector2(120f, 18f));
            known.Status = label;
            known.PoseDirty = true;
        }
        AvBind.Active(label, true);
        AvBind.Color(label, color);
        AvBind.Text(label, text);
    }

    private static Material Outlined(Material font)
    {
        if (outlined != null || font == null) return outlined != null ? outlined : font;
        outlined = new Material(font) { name = "WingCommand_BadgeOutline" };
        outlined.EnableKeyword(ShaderUtilities.Keyword_Outline);
        outlined.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.28f);
        outlined.SetColor(ShaderUtilities.ID_OutlineColor, AvTheme.Ground.WithAlpha(0.85f));
        outlined.SetFloat(ShaderUtilities.ID_FaceDilate, 0.12f);
        return outlined;
    }

    private static WingMapBadgeGeometry MeasureBadge(Image host, Camera camera)
    {
        Rect rect = host.rectTransform.rect;
        Vector2 origin = ScreenPoint(host.rectTransform, new Vector2(rect.xMin, rect.yMin), camera);
        return WingMapBadgeGeometry.ForIcon(
            Vector2.Distance(origin, ScreenPoint(host.rectTransform, new Vector2(rect.xMax, rect.yMin), camera)),
            Vector2.Distance(origin, ScreenPoint(host.rectTransform, new Vector2(rect.xMin, rect.yMax), camera)));
    }

    private static void PlaceStatusLabel(RectTransform layer, TMP_Text label, Image host, WingMapBadgeGeometry geometry, Quaternion canvasRot, Camera camera)
    {
        RectTransform rt = label.rectTransform;
        AlignToScreen(layer, rt, canvasRot, camera);
        SetSizeDelta(rt, new Vector2(120f, 18f));
        Vector3 wantedWorld = host.rectTransform.position + rt.up * ((geometry.OuterRadiusPixels + 9f) * rt.lossyScale.y);
        if ((rt.position - wantedWorld).sqrMagnitude > 1e-4f) rt.position = wantedWorld;
    }

    private static Vector2 ScreenPoint(RectTransform transform, Vector2 point, Camera camera) =>
        RectTransformUtility.WorldToScreenPoint(camera, transform.TransformPoint(point));

    private static void CancelIconScale(Vector3 hostScale, RectTransform layer)
    {
        SetAnchoredPosition(layer, Vector2.zero);
        var inv = new Vector3(1f / Mathf.Max(.0001f, hostScale.x), 1f / Mathf.Max(.0001f, hostScale.y), 1f / Mathf.Max(.0001f, hostScale.z));
        SetLocalScale(layer, inv);
    }

    private static void AlignToScreen(RectTransform layer, RectTransform badge, Quaternion canvasRot, Camera camera)
    {
        var half = new Vector2(0.5f, 0.5f);
        if (badge.anchorMin != half) badge.anchorMin = half;
        if (badge.anchorMax != half) badge.anchorMax = half;
        if (badge.pivot != half) badge.pivot = half;
        SetAnchoredPosition(badge, Vector2.zero);

        Vector3 pos = badge.position;
        Quaternion targetRot = canvasRot;
        float roll = ScreenRoll(pos, targetRot, camera);
        if (Mathf.Abs(roll) > 0.5f)
        {
            Quaternion upright = targetRot * Quaternion.Euler(0f, 0f, -roll);
            targetRot = Mathf.Abs(ScreenRoll(pos, upright, camera)) > 1f
                ? upright * Quaternion.Euler(0f, 0f, 2f * roll)
                : upright;
        }
        SetRotation(badge, targetRot);

        Quaternion localRot = Quaternion.Inverse(layer.rotation) * targetRot;
        Vector3 worldRight = layer.TransformVector(localRot * Vector3.right);
        Vector3 worldUp = layer.TransformVector(localRot * Vector3.up);
        Vector2 s0 = RectTransformUtility.WorldToScreenPoint(camera, pos);
        float scaleX = Vector2.Distance(s0, RectTransformUtility.WorldToScreenPoint(camera, pos + worldRight));
        float scaleY = Vector2.Distance(s0, RectTransformUtility.WorldToScreenPoint(camera, pos + worldUp));
        SetLocalScale(badge, new Vector3(1f / Mathf.Max(0.0001f, scaleX), 1f / Mathf.Max(0.0001f, scaleY), 1f));
    }

    private static float ScreenRoll(Vector3 worldPos, Quaternion rot, Camera camera)
    {
        Vector2 p0 = RectTransformUtility.WorldToScreenPoint(camera, worldPos);
        Vector2 pUp = RectTransformUtility.WorldToScreenPoint(camera, worldPos + rot * Vector3.up);
        Vector2 up = pUp - p0;
        return up.sqrMagnitude < 1e-8f ? 0f : Vector2.SignedAngle(Vector2.up, up);
    }

    private static void SetAnchoredPosition(RectTransform rt, Vector2 pos)
    {
        if ((rt.anchoredPosition - pos).sqrMagnitude > 1e-4f) rt.anchoredPosition = pos;
    }

    private static void SetLocalScale(RectTransform rt, Vector3 scale)
    {
        if ((rt.localScale - scale).sqrMagnitude > 1e-6f) rt.localScale = scale;
    }

    private static void SetRotation(RectTransform rt, Quaternion rot)
    {
        if (Quaternion.Angle(rt.rotation, rot) > 0.05f) rt.rotation = rot;
    }

    private static void SetSizeDelta(RectTransform rt, Vector2 size)
    {
        if ((rt.sizeDelta - size).sqrMagnitude > 1e-4f) rt.sizeDelta = size;
    }
}

/// <summary>
/// The list of map units to mark as wingman, wing target or downed pilot, with each one's colour and badge (element,
/// number, stance, low fuel, damage, rescue); filled on the host only.
/// </summary>
internal static class WingMarkers
{
    public enum Role { None, Member, Target, Downed }

    private struct Mark
    {
        public Unit Unit;
        public Role Role;
        public int Element, Number, GlyphMask;
        public string Label;
    }

    public static Color TargetColor => AvStyleHost.FuiColor("caution", AvTheme.RailCaution);
    public static Color DownedColor => AvStyleHost.FuiColor("danger", AvTheme.RailDanger);
    private static readonly List<Mark> marks = new List<Mark>(), previous = new List<Mark>();
    private static readonly List<Unit> downed = new List<Unit>();
    private static readonly string[,] badges = new string[ElementRoster.MaxElements, 40];
    private static readonly byte[] stanceAxes = new byte[Stance.AxisCount];
    private static float nextPoll;

    public static void Reset()
    {
        previous.Clear();
        previous.AddRange(marks);
        marks.Clear();
        foreach (Mark p in previous) Restore(p.Unit);
        previous.Clear();
        nextPoll = 0f;
    }

    public static void Tick(WingService w)
    {
        if (Time.unscaledTime < nextPoll) return;
        nextPoll = Time.unscaledTime + 0.25f;
        previous.Clear(); previous.AddRange(marks); marks.Clear();
        HighlightMode mode = WingSettings.Instance != null ? WingSettings.Instance.MapMarkers.Value : HighlightMode.Off;
        if (w != null)
        {
            if (mode != HighlightMode.Off)
            {
                downed.Clear(); WingSearchAndRescue.CollectDowned(downed);
                foreach (Unit u in downed) Add(u, Role.Downed, 0, 0);
            }
            foreach (WingMember m in w.Members) if (m.Aircraft != null && m.Alive && !m.Released) AddMember(w, m);
            if (mode == HighlightMode.WingAndTargets)
                foreach (WingMember m in w.Members) if (m.Alive && !m.Released) Add(TargetOf(m), Role.Target, 0, 0);
        }
        foreach (Mark p in previous) if (IndexOf(p.Unit) < 0) Restore(p.Unit);
        foreach (Mark m in marks) WingMapTint.Reassert(m.Unit);
    }

    private static void Add(Unit u, Role role, int element, int number)
    {
        if (u == null || u.disabled || IndexOf(u) >= 0) return;
        marks.Add(new Mark { Unit = u, Role = role, Element = element, Number = number });
    }

    private static void AddMember(WingService w, WingMember m)
    {
        int element = w.ElementOf(m);
        char stance = '\0';
        StanceDoctrine.FillAxes(w.DoctrineFor(m), stanceAxes);
        Stance st = WmcStanceActions.Matching(stanceAxes);
        if (st != null && !string.IsNullOrEmpty(st.Name)) stance = char.ToUpperInvariant(st.Name[0]);
        bool low = m.Bingo.Bingo || m.Bingo.Joker, sar = m.RescueTarget != null;
        int mask = BadgeGlyphs.Mask(stance, low, m.Damage.Damaged, sar);
        string label = null;
        foreach (Mark p in previous)
            if (ReferenceEquals(p.Unit, m.Aircraft) && p.GlyphMask == mask && p.Element == element && p.Number == m.Number) label = p.Label;
        if (label == null) label = BadgeGlyphs.Label(PlainBadge(element, m.Number), stance, low, m.Damage.Damaged, sar);
        Add(m.Aircraft, Role.Member, element, m.Number);
        int i = IndexOf(m.Aircraft);
        if (i < 0) return;
        Mark mk = marks[i]; mk.Label = label; mk.GlyphMask = mask; marks[i] = mk;
    }

    private static int IndexOf(Unit u) { for (int i = 0; i < marks.Count; i++) if (ReferenceEquals(marks[i].Unit, u)) return i; return -1; }

    internal static Unit TargetOf(WingMember m)
    {
        Unit t = m.AssignedTarget != null && !m.AssignedTarget.disabled ? m.AssignedTarget : m.StandingTarget;
        if (t != null && !t.disabled) return t;
        if (!m.Engaged || m.Aircraft == null || m.Aircraft.weaponManager == null) return null;
        List<Unit> list = m.Aircraft.weaponManager.GetTargetList();
        return list != null && list.Count > 0 ? list[0] : null;
    }

    public static Role RoleOf(Unit unit, out int element, out int number)
    {
        if (marks.Count == 0 || unit == null) { element = 0; number = 0; return Role.None; }
        int i = IndexOf(unit);
        element = i >= 0 ? marks[i].Element : 0;
        number = i >= 0 ? marks[i].Number : 0;
        return i >= 0 ? marks[i].Role : Role.None;
    }

    public static Color ColorOf(Role role, int element) =>
        role == Role.Member ? WmcMapOverlay.ElementColor(element) : role == Role.Downed ? DownedColor : TargetColor;

    public static string Badge(int element, int number)
    {
        foreach (Mark m in marks) if (m.Role == Role.Member && m.Element == element && m.Number == number && m.Label != null) return m.Label;
        return PlainBadge(element, number);
    }

    private static string PlainBadge(int element, int number) =>
        element < 0 || element >= ElementRoster.MaxElements || number < 0 || number >= badges.GetLength(1) ? null
        : badges[element, number] ?? (badges[element, number] = ElementRoster.Letter(element) + number);

    public static string DownedLabel(Unit unit)
    {
        WingPilot pilot = WingSearchAndRescue.PilotOf(unit as PilotDismounted);
        return pilot != null ? "SAR · " + pilot.Callsign : "SAR";
    }

    private static void Restore(Unit unit) => WingMapTint.Restore(unit);
}

internal static class BadgeGlyphs
{
    private static int cachedGen = -1;
    private static string fuel = "", damage = "", rescue = "";

    private static void Sync()
    {
        int gen = AvStyleHost.FuiGeneration;
        if (gen == cachedGen && fuel.Length > 0) return;
        cachedGen = gen;
        fuel = "<color=#" + ColorUtility.ToHtmlStringRGB(AvInk.State(AvState.Caution)) + ">F</color>";
        damage = "<color=#" + ColorUtility.ToHtmlStringRGB(AvInk.State(AvState.Danger)) + ">D</color>";
        rescue = "<color=#" + ColorUtility.ToHtmlStringRGB(AvInk.State(AvState.Info)) + ">S</color>";
    }

    public static string Label(string badge, char stance, bool lowFuel, bool damaged, bool sar)
    {
        Sync();
        string letters = (stance != '\0' && stance != ' ' ? stance.ToString() : "") + (lowFuel ? fuel : "") + (damaged ? damage : "") + (sar ? rescue : "");
        return letters.Length == 0 ? badge : (badge ?? "") + " " + letters;
    }

    public static int Mask(char stance, bool lowFuel, bool damaged, bool sar) =>
        stance | (lowFuel ? 1 << 16 : 0) | (damaged ? 1 << 17 : 0) | (sar ? 1 << 18 : 0);
}
