using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal sealed partial class SettingsMfdPanel
    {
        // A page index. CCompat (also 5) is a section bucket on the VISUALS page, never a page.
        private const int PSaves = 5;
        private const int SaveRows = 8;

        // The LOAD or delete press waiting for its second, confirming press: 'L' or 'D', then the save key.
        private string savesArmed;

        private void BuildSavesPage(AvFlow flow, int page)
        {
            string[] saves = BattleSaves.List();
            float nextList = 0f;
            string result = null;
            AvState resultState = AvState.Inert;
            Action refresh = null;

            flow.Section(AvIcon.DeviceFloppy, "BATTLE SAVES", "SINGLE PLAYER");
            var note = flow.Add(new AvNote(flow.Content));
            AvControl save = flow.Buttons(new AvControl.Spec("SAVE BATTLE", () =>
            {
                bool ok = BattleSaves.Save(out result);
                resultState = ok ? AvState.Ready : AvState.Caution;
                Echo(ok ? "Battle saved." : result);
                savesArmed = null;
                nextList = 0f;
                refresh();
            }, AvButtonStyle.Default, AvIcon.DeviceFloppy)).Controls[0];

            flow.Section(AvIcon.History, "SAVED", "NEWEST FIRST");
            var rows = new AvRow[SaveRows];
            var loads = new AvControl[SaveRows];
            var deletes = new AvControl[SaveRows];
            for (int n = 0; n < SaveRows; n++)
            {
                int i = n;
                rows[i] = new AvRow(flow.Content);
                void Press(char action)
                {
                    if (i >= saves.Length) return;
                    string key = saves[i], id = action + key;
                    if (savesArmed != id) { savesArmed = id; refresh(); return; }
                    savesArmed = null;
                    bool ok;
                    if (action == 'L') ok = BattleSaves.Load(key, out result);
                    else result = (ok = BattleSaves.Delete(key)) ? "Save deleted." : "That save could not be deleted.";
                    resultState = ok ? AvState.Ready : AvState.Caution;
                    Echo(result);
                    nextList = 0f;
                    refresh();
                }
                deletes[i] = rows[i].AddTrailing(new AvControl.Spec("", () => Press('D'), AvButtonStyle.Quiet, AvIcon.Trash));
                loads[i] = rows[i].AddTrailing(new AvControl.Spec("LOAD", () => Press('L'), AvButtonStyle.Quiet));
                flow.Add(rows[i]);
            }

            void Refresh()
            {
                if (Time.unscaledTime >= nextList)
                {
                    nextList = Time.unscaledTime + 5f;
                    saves = BattleSaves.List();
                }
                string blocked = BattleSaves.Blocked;
                save.Interactable = blocked == null;
                save.Help = blocked ?? "Write the battle as it stands to a new save. Older saves are kept.";
                string armed = savesArmed != null && Array.IndexOf(saves, savesArmed.Substring(1)) >= 0 ? savesArmed : savesArmed = null;
                note.Set(armed != null
                        ? armed[0] == 'L'
                            ? "Press LOAD again to leave this battle and load " + BattleSaves.Title(armed.Substring(1)) + ". Unsaved progress is lost."
                            : "Press delete again to remove " + BattleSaves.Title(armed.Substring(1)) + " for good."
                        : result ?? blocked ?? (saves.Length == 0
                            ? "No saves yet. A save keeps units, fuel, funds, score, airbases and destroyed map buildings. Objectives start over, weapons are reloaded."
                            : "A save keeps units, fuel, funds, score, airbases and destroyed map buildings. Objectives start over, weapons are reloaded."),
                    armed != null ? AvState.Caution : result != null ? resultState : AvState.Inert);
                for (int i = 0; i < SaveRows; i++)
                {
                    bool has = i < saves.Length;
                    rows[i].SetShown(has);
                    if (!has) continue;
                    string key = saves[i];
                    bool loadArmed = armed == 'L' + key, deleteArmed = armed == 'D' + key;
                    rows[i].Set(BattleSaves.Title(key), BattleSaves.When(key), "", loadArmed || deleteArmed ? AvState.Caution : AvState.Info);
                    rows[i].Armed = loadArmed || deleteArmed;
                    loads[i].Interactable = blocked == null;
                    loads[i].Label = loadArmed ? "CONFIRM" : "LOAD";
                    loads[i].Help = blocked ?? "Leave this battle and load this save. Asks once more first.";
                    deletes[i].Help = "Delete this save. Asks once more first.";
                }
            }

            refresh = Refresh;
            Refresh();
            flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
        }
    }
}
