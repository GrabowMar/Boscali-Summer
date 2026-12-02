using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal sealed partial class SettingsMfdPanel
    {
        private void BuildConsoles(RectTransform body, float height)
        {
            clientCon = BuildConsole(body, height, false);
            clientCon.PageChanged += _ => CancelMaintenance();
            serverCon = BuildConsole(body, height, true);
            ApplyMode(lastServerMode);
        }

        private AvConsole BuildConsole(RectTransform body, float height, bool server)
        {
            AvConsole c = AvConsole.Build(body, server ? "SET.SERVER" : "SET", "SETTINGS", server ? 1 : 6, AvTokens.PanelWidth, height);

            var mode = new ModeSwitch(c.Root, SwitchMode);
            c.HeaderBand(mode);

            if (server) BuildServerPage(c.Page(SRules), SRules);
            else
            {
                AvTabBar tabs = c.Tabs(
                    (AvIcon.Typography, "PANELS"),
                    (AvIcon.Map2, "MAP"),
                    (AvIcon.Target, "HUD"),
                    (AvIcon.Eye, "VISUALS"),
                    (AvIcon.Gauge, "PERF"),
                    (AvIcon.DeviceFloppy, "SAVES"));
                TabHelp.Apply(tabs,
                    "How every MFD panel looks: colour scheme, screen finish, panel motion and sound, and which screens the bezel offers.",
                    "Map console layout, terrain, contacts, mouse handling, backdrop and the news ticker.",
                    "Keys, the TAC BOARD, the visor terrain ghost, flight aids, comms notices and the radial target presets.",
                    "What you feel and see: head motion, shakes, glare, pilot body, cockpit sound, sky, rain, sea, world effects and colour grade. Compat mod links close the page.",
                    "One-click quality presets, client work budgets and maintenance. Factory reset requires a game restart.",
                    "Save the battle as it stands and load it later. Single player only.");
                BuildPanelsPage(c.Page(CPanels), CPanels);
                BuildMapPage(c.Page(CMap), CMap);
                BuildHudPage(c.Page(CHud), CHud);
                BuildVisualsPage(c.Page(CVisuals), CVisuals);
                BuildPerformancePage(c.Page(CPerf), CPerf);
                BuildSavesPage(c.Page(PSaves), PSaves);
            }

            ApplyOrders(c, server);
            c.Ticker.Add(-1, AvTickRate.Slow, () => RefreshChrome(c, mode, server));
            c.Finish();
            return c;
        }

        private void SwitchMode(bool server)
        {
            if (serverMode == server || clientCon == null || serverCon == null) return;
            ApplyMode(server);
        }

        private void ApplyMode(bool server)
        {
            CancelMaintenance();
            serverMode = lastServerMode = server;
            clientCon.Root.gameObject.SetActive(!server);
            serverCon.Root.gameObject.SetActive(server);
            con = server ? serverCon : clientCon;
            con.Ticker.TickNow();
        }

        private sealed class ModeSwitch : AvPart
        {
            private readonly AvControl pilot, server;
            private readonly TMP_Text serverGlyph;
            private bool lockedIcon;

            public ModeSwitch(RectTransform parent, Action<bool> pick)
            {
                Rect = AvLay.Child(parent, "Mode");
                AvLay.Nest(Rect, true);
                pilot = AvControl.Make(Rect, new AvControl.Spec("THIS PILOT", () => pick(false), AvButtonStyle.Default, AvIcon.User));
                server = AvControl.Make(Rect, new AvControl.Spec("SERVER", () => pick(true), AvButtonStyle.Default, AvIcon.Database));
                pilot.Help = "Settings for your own machine: panels, map, HUD, visuals and performance. " +
                             "Saved automatically and never shared.";
                server.Help = "Rules of this game. Host-authoritative: the host can change them, " +
                              "everyone else sees them locked.";
                Transform glyph = server.transform.Find("Icon " + AvIcon.Database);
                serverGlyph = glyph != null ? glyph.GetComponent<TMP_Text>() : null;
            }

            public void Set(bool serverMode, bool host)
            {
                pilot.Latched = !serverMode;
                server.Latched = serverMode;

                bool locked = !host;
                if (serverGlyph != null && locked != lockedIcon)
                {
                    lockedIcon = locked;
                    AvIcons.Set(serverGlyph, locked ? AvIcon.Lock : AvIcon.Database, AvGridTokens.IconInline);
                }
            }

            public override float Measure(float width)
            {
                float half = AvFlowMath.ColumnWidth(width, 2, AvGridTokens.Gap);
                return Mathf.Max(AvGridTokens.ToolCell, Mathf.Max(pilot.PreferredHeight(half), server.PreferredHeight(half)));
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float half = AvFlowMath.ColumnWidth(s.W, 2, AvGridTokens.Gap);
                AvLay.Place(pilot.Rect, 0f, 0f, half, s.H);
                AvLay.Place(server.Rect, half + AvGridTokens.Gap, 0f, half, s.H);
            }

            public override void Restyle()
            {
                pilot.Restyle();
                server.Restyle();
            }
        }
    }
}
