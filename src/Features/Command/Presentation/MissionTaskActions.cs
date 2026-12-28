using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The Abort or Release button under a faction job on the Missions page, with its second click to confirm and the line that
/// shows the host's answer.
/// </summary>
internal sealed class MissionTaskActions : AvPart
{
    private readonly AvControl close;
    private readonly TMP_Text feedback;
    private readonly Action refresh;
    private SecondaryObjectiveView entry;
    private bool fresh, pending, confirm, lastAlertTone;
    private string result="";

    internal MissionTaskActions(RectTransform parent,Action refresh)
    {
        this.refresh=refresh;
        Rect=AvLay.Child(parent,"Mission actions");
        close=AvControl.Make(Rect,new AvControl.Spec(MfdStrings.Mission.ReleaseUpper,Cancel,AvButtonStyle.Quiet));
        feedback=AvText.Make(Rect,"Action feedback",AvTextRole.ProseSmall,"",TextAlignmentOptions.TopLeft,true);
        feedback.raycastTarget=false;
        Restyle();
    }

    internal void Set(SecondaryObjectiveView objective,bool isFresh,bool isPending,string actionResult)
    {
        if(entry?.Id!=objective?.Id||entry?.IsActive!=objective?.IsActive)confirm=false;
        entry=objective;fresh=isFresh;pending=isPending;result=actionResult??"";
        if(!fresh||pending)confirm=false;
        bool hasBriefing=entry?.Tasking!=null;
        close.Label=entry?.IsActive==true?confirm?MfdStrings.Mission.ConfirmAbort:MfdStrings.Mission.Abort:MfdStrings.Mission.ReleaseUpper;
        close.Interactable=fresh&&!pending&&hasBriefing&&(entry.IsOffered||entry.IsActive);
        close.Armed=confirm;
        string msg = !fresh ? MfdStrings.Mission.HostReportUnavailableJobActionsAreDisabled
            : entry != null && !hasBriefing ? MfdStrings.Mission.HostBriefingUnavailableRefreshTheJobBoard
            : pending ? MfdStrings.Mission.WaitingForHostAcknowledgment
            : confirm ? AbortMessage()
            : !string.IsNullOrWhiteSpace(result) ? MfdStrings.Mission.HostResponse(JobCard.Clean(result))
            : entry?.IsActive == true ? MfdStrings.Mission.AcceptanceIsSharedHudSelectionBelongsTo
            : MfdStrings.Mission.PaidWhenTheHostConfirmsCompletion;
        if (AvBind.Text(feedback, msg)) Changed();
        bool alertTone = confirm || pending;
        if (alertTone != lastAlertTone) { lastAlertTone = alertTone; Restyle(); }
    }

    internal bool CancelConfirmation()
    {if(!confirm)return false;confirm=false;refresh?.Invoke();return true;}

    private void Cancel()
    {
        if (SecondaryObjectivesState.Available && SecondaryObjectivesState.IsFresh &&
            !SecondaryObjectivesState.IsActionPending && SecondaryObjectivesState.Objectives != null)
        {
            SecondaryObjectiveView current = null;
            foreach (SecondaryObjectiveView task in SecondaryObjectivesState.Objectives)
                if (task != null && task.Id == entry?.Id) current = task;
            if (current?.Tasking != null)
            {
                if (current.IsActive && !confirm) { confirm = true; refresh?.Invoke(); return; }
                if (current.IsActive || current.IsOffered) SecondaryObjectivesState.RequestCancel(current.Id);
            }
        }
        confirm = false; refresh?.Invoke();
    }
    private string AbortMessage()=>string.IsNullOrWhiteSpace(entry?.Tasking?.AbortConsequence)
        ?MfdStrings.Mission.AbortThisFactionSAcceptedJobThe
        :MfdStrings.Mission.AbortThisFactionSAcceptedJob(JobCard.Clean(entry.Tasking.AbortConsequence));

    public override float Measure(float width)=>40+AvText.Height(feedback,width)+8;
    public override void Place(AvSlot s)
    {
        base.Place(s);
        AvLay.Place(close.Rect,0,0,s.W*.43f,32);
        AvLay.Place(feedback.rectTransform,0,40,s.W,AvText.Height(feedback,s.W));
    }
    public override void Restyle()
    {feedback.color=AvStyleHost.FuiColor(confirm||pending?"caution":"ink-dim",confirm||pending?AvTheme.RailCaution:AvTheme.Dim);close.Restyle();}
}
