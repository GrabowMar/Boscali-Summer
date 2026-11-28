using UnityEngine;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed partial class WmcStudio
    {
        private void Open(int entry)
        {
            if (entry < 0 || entry >= entries.Count) return;
            Entry e = entries[entry];
            if (!draftNew && string.Equals(e.Callsign, selected, System.StringComparison.OrdinalIgnoreCase)) return;
            if (Dirty && !rowGate.Press(e.Callsign, Time.unscaledTime))
            {
                WingToast.Show(StudioWords.UnsavedAsk);
                return;
            }
            WmcNameField.BlurAny();
            Select(e);
            WmcPanel.Instance?.Refresh();
        }

        private void NewPilot()
        {
            WmcNameField.BlurAny();
            draft = PilotStudio.Generate(rng.Next, Taken);
            draftStart = draft.Clone();
            selected = null;
            draftOriginal = null;
            draftLive = null;
            draftNew = true;
            NewDraft();
            WmcPanel.Instance?.Refresh();
        }

        private void Clone()
        {
            if (draft == null) return;
            ReadFields();
            WmcNameField.BlurAny();
            string callsign = WingSavedPilots.Store.CloneName(draft.Callsign, WingPilotRoster.ContainsCallsign);
            CustomPilotRecord copy = draft.Clone(callsign);
            copy.DialogueTag = PilotStudio.TagAfterRename(draft.Callsign, callsign, draft.DialogueTag);
            draft = copy;
            draftStart = copy.Clone();
            selected = null;
            draftOriginal = null;
            draftLive = null;
            draftNew = true;
            NewDraft();

            cloned = true;
            WmcPanel.Instance?.Refresh();
        }

        private void Delete()
        {
            if (draftNew || draftOriginal == null) return;
            string callsign = draftOriginal;
            if (!deleteGate.Press(callsign, Time.unscaledTime))
            {
                WingToast.Show(StudioWords.DeleteAsk(callsign));
                pickerKey = int.MinValue;
                WmcPanel.Instance?.Refresh();
                return;
            }
            if (!WingSavedPilots.Delete(callsign, out string why)) problem = why;
            else WingToast.Show("Deleted " + callsign + " from the saved pilots");
            WmcPanel.Instance?.Refresh();
        }

        private void Import()
        {
            WingSavedPilots.Import(out int added, out int skipped, out int files);
            WingToast.Show(StudioWords.ImportToast(added, skipped, files));
            WmcPanel.Instance?.Refresh();
        }

        private void Export()
        {
            bool ok = WingSavedPilots.Export(out int n);
            WingToast.Show(ok ? StudioWords.ExportToast(n) : "EXPORT failed: see the log");
        }

        private void ToggleMe()
        {
            if (draft == null || draftNew || draftOriginal == null || WingSavedPilots.IsMe(draftOriginal)) return;
            WingSavedPilots.SetMe(draftOriginal);
            WingToast.Show("You fly as " + draftOriginal);
            WmcPanel.Instance?.Refresh();
        }

        private void LoadPng()
        {
            if (draft == null) return;
            ReadFields();
            WmcNameField.BlurAny();
            string source = FileDialog.OpenImage("Portrait for " + draft.Callsign, WingSavedPilots.PortraitFolder);
            if (source == null) return;
            if (WingSavedPilots.LoadPortrait(draft.Callsign, source, out string why)) WingToast.Show("Portrait loaded for " + draft.Callsign);
            else problem = why;
            studioKey = int.MinValue;
            WmcPanel.Instance?.Refresh();
        }

        private void SavePng()
        {
            if (draft == null) return;
            ReadFields();
            WmcNameField.BlurAny();
            System.IO.Directory.CreateDirectory(WingSavedPilots.PortraitFolder);
            string from = PilotPortrait.FromFile(draft.Callsign) != null || draftNew || draftOriginal == null ? draft.Callsign : draftOriginal;
            string target = FileDialog.SavePng("Save the portrait of " + draft.Callsign, WingSavedPilots.PortraitFolder, draft.Callsign + "_portrait.png");
            if (target == null) return;
            if (WingSavedPilots.SavePortrait(from, draft.Selection, target, out string why)) WingToast.Show("Portrait saved: " + System.IO.Path.GetFileName(target));
            else problem = why;
            WmcPanel.Instance?.Refresh();
        }

        private void ClearPng()
        {
            if (draft == null) return;
            bool cleared = WingSavedPilots.ClearPortrait(draft.Callsign) | (!draftNew && draftOriginal != null && WingSavedPilots.ClearPortrait(draftOriginal));
            if (cleared) WingToast.Show("PNG portrait dropped: the stepped look is back");
            studioKey = int.MinValue;
            WmcPanel.Instance?.Refresh();
        }

        private void RecruitOrDischarge()
        {
            if (client || draft == null || recruitReason != null) return;
            WingPilot live = draftNew ? null : draftLive;
            if (live == null)
            {
                CustomPilotRecord stored = draftOriginal != null ? WingSavedPilots.Store.Find(draftOriginal) : null;
                WingPilot joined = stored != null ? WingPilotRoster.Enlist(stored) : null;
                WingToast.Show(joined != null ? "Recruited " + joined.Callsign + " for this mission" : "Could not recruit " + draft.Callsign);
                WmcPanel.Instance?.Refresh();
                return;
            }
            if (!dischargeGate.Press(live.Callsign, Time.unscaledTime))
            {
                WingToast.Show("Discharge " + live.Callsign + " from this mission? Press DISCHARGE again");
                recordKey = int.MinValue;
                WmcPanel.Instance?.Refresh();
                return;
            }
            WingToast.Show(WingPilotRoster.RemoveFromSquadron(live) ? "Discharged " + live.Callsign + " from this mission"
                : "Could not discharge " + live.Callsign);
            WmcPanel.Instance?.Refresh();
        }
    }
}
