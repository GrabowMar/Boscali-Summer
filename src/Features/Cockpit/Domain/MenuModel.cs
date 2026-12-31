using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Cockpit.Domain;
    internal enum MenuKind : byte { Action, Toggle, Cycle, Submenu, Picker, Danger }

    internal enum MenuTone : byte { Normal, Active, Caution, Danger, Dim }

    internal readonly struct MenuFace
    {
        public MenuFace(string label, string state, string desc, string toast = null, MenuTone tone = MenuTone.Normal)
        {
            Label = label; State = state; Desc = desc; Toast = toast; Tone = tone;
        }

        public string Label { get; }
        public string State { get; }
        public string Desc { get; }

        public string Toast { get; }
        public MenuTone Tone { get; }
    }

    /// <summary>
    /// One entry in a radial menu category (action, toggle, value cycle, submenu, pick, or danger run by a hold or second
    /// press) with its texts, icon, blocked reason and the code it runs.
    /// </summary>
    internal sealed class MenuRow
    {
        public const string GoneText = "UNAVAILABLE";

        private MenuRow(string id, MenuKind kind) { Id = id; Kind = kind; }

        public string Id { get; }
        public MenuKind Kind { get; }

        public string Group = null;

        public int Index = -1;

        public MenuFace Face;

        public MenuFace OnFace;
        public bool IsOn;
        public string Icon;

        public string IconOn;

        public string Verb;

        public string Ping;

        public bool Checkbox;

        public bool ArmedPip;

        public string HoldLabel;

        public string WarnIcon;

        public string Blocked;

        public bool Gone;

        public string[] Values;
        public int ValueIndex;
        public string Lead;
        public string StatePrefix;
        public string ToastPrefix;

        public bool Selected;
        public string StateSelected;

        public bool Hatched;

        public string Context;
        private string tailFor, tail;
        public string HintNoun;
        public bool Iconless;
        public bool CloseOnRun;
        public bool Pinned;
        public string Pill;
        public string PreviewNote;
        public bool PreviewWarn;
        public object NativeIcon;
        public List<MenuRow> Children;
        /// <summary>The children come and go: a refresh takes the new list whole.</summary>
        public bool DynamicChildren;

        public Action Run;

        public static MenuRow Action(string id, string icon, string label, string state, string desc, string toast = null, MenuTone tone = MenuTone.Normal) =>
            new MenuRow(id, MenuKind.Action) { Icon = icon, Face = new MenuFace(label, state, desc, toast, tone) };

        public static MenuRow Toggle(string id, string icon, bool on, MenuFace whenOff, MenuFace whenOn, bool checkbox = true) =>
            new MenuRow(id, MenuKind.Toggle) { Icon = icon, IsOn = on, Face = whenOff, OnFace = whenOn, Checkbox = checkbox };

        public static MenuRow Cycle(string id, string icon, string lead, string statePrefix, string[] values, int index, string toastPrefix = null) =>
            new MenuRow(id, MenuKind.Cycle) { Icon = icon, Lead = lead, StatePrefix = statePrefix, Values = values, ValueIndex = index, ToastPrefix = toastPrefix };

        public static MenuRow Submenu(string id, string icon, string label, string state, string desc, string context, string hintNoun,
            List<MenuRow> children, bool iconless = false) =>
            new MenuRow(id, MenuKind.Submenu)
            {
                Icon = icon, Face = new MenuFace(label, state, desc), Context = context, HintNoun = hintNoun, Children = children, Iconless = iconless,
            };

        public static MenuRow Pick(string id, string icon, string label, string state, string stateSelected, bool selected, string desc,
            string toast, MenuTone tone = MenuTone.Normal, bool hatched = false) =>
            new MenuRow(id, MenuKind.Picker)
            {
                Icon = icon, Face = new MenuFace(label, state, desc, toast, tone), StateSelected = stateSelected, Selected = selected, Hatched = hatched,
            };

        public static MenuRow Danger(string id, string icon, string warnIcon, string label, string state, string desc, string holdLabel, string toast) =>
            new MenuRow(id, MenuKind.Danger)
            {
                Icon = icon, WarnIcon = warnIcon, Face = new MenuFace(label, state, desc, toast, MenuTone.Caution), HoldLabel = holdLabel,
            };

        private MenuFace Current => Kind == MenuKind.Toggle && IsOn ? OnFace : Face;

        public string Value => Values != null && Values.Length > 0 ? Values[ValueIndex % Values.Length] : "";
        public string NextValue => Values != null && Values.Length > 0 ? Values[(ValueIndex + 1) % Values.Length] : "";

        private string[] cycValues;
        private int cycIndex;
        private string cycLead, cycPrefix, cycLabel, cycState, cycDesc;

        private void Cycled()
        {
            if (cycLabel != null && cycValues == Values && cycIndex == ValueIndex && (object)cycLead == Lead && (object)cycPrefix == StatePrefix) return;
            cycValues = Values; cycIndex = ValueIndex; cycLead = Lead; cycPrefix = StatePrefix;
            cycLabel = Lead + " " + NextValue; cycState = StatePrefix + Value; cycDesc = Value + " → " + NextValue;
        }

        public string Label
        {
            get
            {
                if (Kind != MenuKind.Cycle) return Current.Label;
                Cycled();
                return cycLabel;
            }
        }

        public string State
        {
            get
            {
                if (IsBlocked) return BlockedText;
                if (Kind == MenuKind.Cycle) { Cycled(); return cycState; }
                if (Kind == MenuKind.Picker && Selected && StateSelected != null) return StateSelected;
                return Current.State;
            }
        }

        public string Desc
        {
            get
            {
                if (Kind != MenuKind.Cycle) return Current.Desc;
                Cycled();
                return cycDesc;
            }
        }

        /// <summary>The label of a row that opens more.</summary>
        public string MoreLabel => subFor != null && ReferenceEquals(subFor, Label) ? subLabel : subLabel = (subFor = Label) + " \u203a";
        private string subFor, subLabel;

        public string IconNow => Kind == MenuKind.Toggle && IsOn && IconOn != null ? IconOn : Icon;

        public MenuTone ToneNow => IsBlocked ? MenuTone.Dim : Current.Tone;

        public string ToastText() =>
            Kind == MenuKind.Cycle ? (ToastPrefix ?? StatePrefix) + NextValue : Current.Toast ?? Current.Label;

        public static readonly MenuRow BackRow = Action("back", "back", "BACK", "", "RETURN TO THE PREVIOUS LEVEL");

        public string ContextTail
        {
            get
            {
                if (Context == null) return null;
                if (!ReferenceEquals(tailFor, Context))
                {
                    tailFor = Context;
                    int dot = Context.LastIndexOf(" · ", StringComparison.Ordinal);
                    tail = dot >= 0 ? Context.Substring(dot + 3) : Context;
                }
                return tail;
            }
        }

        public bool IsBlocked => Blocked != null || Gone;
        public string BlockedText => Blocked ?? GoneText;
        public bool NeedsHold => HoldLabel != null;

        public void CopyLiveFrom(MenuRow fresh)
        {
            Face = fresh.Face; OnFace = fresh.OnFace; IsOn = fresh.IsOn; Icon = fresh.Icon; IconOn = fresh.IconOn;
            Verb = fresh.Verb; Ping = fresh.Ping; Checkbox = fresh.Checkbox; ArmedPip = fresh.ArmedPip; HoldLabel = fresh.HoldLabel;
            WarnIcon = fresh.WarnIcon; Blocked = fresh.Blocked; Gone = false;
            Values = fresh.Values; ValueIndex = fresh.ValueIndex; Lead = fresh.Lead; StatePrefix = fresh.StatePrefix; ToastPrefix = fresh.ToastPrefix;
            Selected = fresh.Selected; StateSelected = fresh.StateSelected; Hatched = fresh.Hatched;
            Context = fresh.Context; HintNoun = fresh.HintNoun; Iconless = fresh.Iconless;
            CloseOnRun = fresh.CloseOnRun; Pinned = fresh.Pinned; Pill = fresh.Pill; PreviewNote = fresh.PreviewNote; PreviewWarn = fresh.PreviewWarn; NativeIcon = fresh.NativeIcon;
            Run = fresh.Run; Index = fresh.Index;
            if (Children == null || fresh.Children == null) return;
            if (!DynamicChildren) { ReconcileList(Children, fresh.Children); return; }
            Children.Clear();
            Children.AddRange(fresh.Children);
        }

        internal static void ReconcileList(List<MenuRow> rows, List<MenuRow> freshRows)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                MenuRow twin = Find(freshRows, rows[i].Id);
                if (twin != null) rows[i].CopyLiveFrom(twin);
                else rows[i].MarkGone();
            }
        }

        private void MarkGone()
        {
            Gone = true;
            if (Children != null)
                foreach (MenuRow child in Children) child.MarkGone();
        }

        internal static MenuRow Find(List<MenuRow> rows, string id)
        {
            for (int i = 0; i < rows.Count; i++) if (rows[i].Id == id) return rows[i];
            return null;
        }
    }

    internal sealed class MenuCategory
    {
        public MenuCategory(string id, string label, float angleDeg, string key, string icon)
        {
            Id = id; Label = label; Angle = angleDeg; Key = key; Icon = icon;
        }

        public string Id { get; }
        public string Label { get; }

        public string Crumb => crumb ??= Label + " › ";

        /// <summary>The first name of a pair such as "Comms & radio", for a cell too narrow for both.</summary>
        public string Short => brief ??= Label.IndexOf(" & ", StringComparison.Ordinal) is > 0 and var cut ? Label.Substring(0, cut) : Label;

        public float Angle { get; }

        public string Key { get; }
        public string Icon { get; }

        public string Context = "";
        private string crumb, brief;
        public bool Available = true;

        public string Reason = "";
        public string EmptyTitle = "";
        public string EmptyBody = "";

        public string Badge = "";

        public bool BadgeShow;
        public bool BadgeAlert;

        public bool Iconless;
        public string HubNote = "";
        public bool HubWarn;
        public List<MenuRow> Rows = new List<MenuRow>();

        internal void CopyLiveFrom(MenuCategory fresh)
        {
            Context = fresh.Context; EmptyTitle = fresh.EmptyTitle; EmptyBody = fresh.EmptyBody; Reason = fresh.Reason;
            Badge = fresh.Badge; BadgeShow = fresh.BadgeShow; BadgeAlert = fresh.BadgeAlert; Iconless = fresh.Iconless;
            HubNote = fresh.HubNote; HubWarn = fresh.HubWarn;

            Available = fresh.Available && Rows.Count > 0;
            MenuRow.ReconcileList(Rows, fresh.Rows);
        }
    }

    /// <summary>
    /// Content of the open radial menu: aircraft name and categories, refreshed in place while open so the ring keeps its keys
    /// and angles and added pages wait for the next open.
    /// </summary>
    internal sealed class MenuModel
    {
        public const int BadgeChars = 8;

        public string AircraftName = "";
        public readonly List<MenuCategory> Categories = new List<MenuCategory>(10);

        public MenuCategory Category(string id)
        {
            for (int i = 0; i < Categories.Count; i++) if (Categories[i].Id == id) return Categories[i];
            return null;
        }

        public void Reconcile(MenuModel fresh)
        {
            AircraftName = fresh.AircraftName;
            // Keys and angles belong to the ring created at open. Newly available pages join on the next open.
            for (int i = 0; i < Categories.Count; i++)
            {
                MenuCategory cat = Categories[i];
                MenuCategory twin = fresh.Category(cat.Id);
                if (twin != null) cat.CopyLiveFrom(twin);
            }
        }
    }
