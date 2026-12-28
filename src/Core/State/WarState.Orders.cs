using System;

namespace BoscaliSummer.Core.State;

/// <summary>
/// The part of the war access point for the commander: seat, orders to groups, fronts and air packages, production, focus
/// tree, doctrine, morale and contracts.
/// </summary>
internal static partial class WarState
{
    public static byte LocalSide { get { IWarCommandPort cmd = CommandSlot.Current; return cmd != null ? cmd.LocalSide : (byte)0; } }
    public static WarDoctrine ActiveDoctrine => GetDoctrine(LocalSide);

    public static WarCategoryProductionView ReadCategoryProduction(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0 ? cmd.ReadCategoryProduction(side) : default;
    }

    public static WarOrderResult AdjustCategoryAllocation(byte side, WarProductionCategory category, int deltaPoints)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0
            ? cmd.AdjustCategoryAllocation(side, category, deltaPoints)
            : new WarOrderResult(false, "Production unavailable");
    }

    public static WarEconomyTelemetryView ReadEconomyTelemetry(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0 ? cmd.ReadEconomyTelemetry(side) : default;
    }

    public static WarFocusTreeView ReadFocusTree(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0 ? cmd.ReadFocusTree(side) : default;
    }

    public static WarOrderResult StartFocus(byte side, int focusId)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0
            ? cmd.StartFocus(side, focusId)
            : new WarOrderResult(false, "Focus tree unavailable");
    }

    public static float GetMorale(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && side != 0 ? cmd.GetMorale(side) : 50f;
    }

    public static WarDoctrine GetDoctrine(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && side != 0 ? cmd.GetDoctrine(side) : WarDoctrine.None;
    }

    public static float GetOpsCostFactor(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && side != 0 ? cmd.GetOpsCostFactor(side) : 1f;
    }

    public static WarOrderResult SetDoctrine(byte side, WarDoctrine doctrine)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.SetDoctrine(side, doctrine);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarOrderResult AcceptContract(int contractId)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null ? cmd.AcceptContract(contractId) : new WarOrderResult(false, "War Spine not active");
    }

    public static WarOrderResult CancelContract(int contractId)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null ? cmd.CancelContract(contractId) : new WarOrderResult(false, "War Spine not active");
    }

    public static WarSeatView GetSeat(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null ? cmd.GetSeat(side) : new WarSeatView(side, false, string.Empty, 0UL, false, false);
    }

    public static WarOrderResult TakeSeat()
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null ? cmd.TakeSeat() : new WarOrderResult(false, "War Spine not active");
    }

    public static WarOrderResult ReleaseSeat()
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null ? cmd.ReleaseSeat() : new WarOrderResult(false, "War Spine not active");
    }

    public static WarOrderResult AppointSeat(ulong playerId)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null ? cmd.AppointSeat(playerId) : new WarOrderResult(false, "War Spine not active");
    }

    public static WarOrderResult SetSeatLocked(bool locked)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.SetSeatLocked(locked);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarStockpileUnitView[] ReadStockpile(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0
            ? (cmd.ReadStockpile(side) ?? Array.Empty<WarStockpileUnitView>())
            : Array.Empty<WarStockpileUnitView>();
    }

    public static WarGeneralView[] ReadGenerals(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0
            ? (cmd.ReadGenerals(side) ?? Array.Empty<WarGeneralView>())
            : Array.Empty<WarGeneralView>();
    }

    public static WarOrderResult DeployBrigade(
        WarBrigadeTemplate template, int spawnZoneId, int assignFrontId = 0, bool allowEmergencyBuy = false)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.DeployBrigade(template, spawnZoneId, assignFrontId, allowEmergencyBuy);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarOrderResult CommandBrigade(
        int brigadeId,
        WarBrigadeMission mission,
        int targetId = 0,
        WarBrigadeStance stance = WarBrigadeStance.Balanced,
        float microX = 0f,
        float microZ = 0f,
        int focusUnitId = 0)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.CommandBrigade(brigadeId, mission, targetId, stance, microX, microZ, focusUnitId);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        if (res.Accepted)
            ClearActivePreview();
        return res;
    }

    public static WarOrderResult RejoinFront(int brigadeId)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.RejoinFront(brigadeId);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarOrderResult DrawFrontLine(int frontIdOrZero, bool isFallback, WarPoint[] points)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.DrawFrontLine(frontIdOrZero, isFallback, points ?? Array.Empty<WarPoint>());
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        if (res.Accepted)
            ClearActivePreview();
        return res;
    }

    public static WarOrderResult DeleteFrontLine(int frontId)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.DeleteFrontLine(frontId);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarOrderResult AssignGeneral(int generalId, WarGeneralAttachmentKind kind, int targetId)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.AssignGeneral(generalId, kind, targetId);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarOrderResult FortifyZone(int zoneId)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.FortifyZone(zoneId);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarGroupTemplateStatusView[] ReadGroupTemplates(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0
            ? (cmd.ReadGroupTemplates(side) ?? Array.Empty<WarGroupTemplateStatusView>())
            : Array.Empty<WarGroupTemplateStatusView>();
    }

    public static WarOrderResult DeployGroup(
        WarGroupTemplate template, int spawnZoneId, int assignFrontId = 0, bool allowEmergencyBuy = false)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.DeployGroup(template, spawnZoneId, assignFrontId, allowEmergencyBuy);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarOrderResult CommandGroup(
        int groupId, WarGroupMission mission, int targetId = 0, WarGroupStance stance = WarGroupStance.Balanced) =>
        CommandGroups(new[] { groupId }, mission, targetId, stance);

    /// <summary>One order for several groups. A null mission or stance leaves each group's own unchanged.</summary>
    public static WarOrderResult CommandGroups(
        int[] groupIds, WarGroupMission? mission, int targetId = 0, WarGroupStance? stance = null)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.CommandGroups(groupIds, mission, targetId, stance);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        if (res.Accepted)
            ClearActivePreview();
        return res;
    }

    public static WarAirDoctrineView ReadAirDoctrine(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0
            ? cmd.ReadAirDoctrine(side)
            : new WarAirDoctrineView(side, WarAirPriority.Balanced, WarFormationSize.Flight4);
    }

    public static WarOrderResult LaunchAirPackage(
        WarAirPackageKind kind, int targetFrontId, int targetZoneId = 0, int baseZoneId = 0, WarFormationSize size = 0)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "Air command not active");
        WarOrderResult res = cmd.LaunchAirPackage(kind, targetFrontId, targetZoneId, baseZoneId, size);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        if (res.Accepted)
            ClearActivePreview();
        return res;
    }

    public static WarOrderResult SetAirDoctrine(byte side, WarAirPriority priority, WarFormationSize size)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "Air command not active");
        WarOrderResult res = cmd.SetAirDoctrine(side, priority, size);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarOrderResult ApplyEconomyPreset(byte side, WarEconomyPreset preset)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "Production unavailable");
        WarOrderResult res = cmd.ApplyEconomyPreset(side, preset);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarOrderPreview PreviewOrder(WarOrder order)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null ? cmd.PreviewOrder(order) : default;
    }

    public static WarOrderResult SubmitOrder(WarOrder order)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult result = cmd.SubmitOrder(order);
        if (!string.IsNullOrEmpty(result.CausalSentence))
            RecordCausalFeedback(result.CausalSentence, GameTime);
        if (result.Accepted)
            ClearActivePreview();
        return result;
    }

    public static void BindSeatAndOrders(
        Func<byte> onLocalSide,
        Func<byte, WarSeatView> onGetSeat,
        Func<WarOrderResult> onTakeSeat,
        Func<WarOrderResult> onReleaseSeat,
        Func<ulong, WarOrderResult> onAppointSeat,
        Func<WarOrder, WarOrderPreview> onPreviewOrder,
        Func<WarOrder, WarOrderResult> onSubmitOrder)
    {
        LegacyCommandOverlay o = EnsureLegacyCommand();
        o.localSide = onLocalSide;
        o.getSeat = onGetSeat;
        o.takeSeat = onTakeSeat;
        o.releaseSeat = onReleaseSeat;
        o.appointSeat = onAppointSeat;
        o.previewOrder = onPreviewOrder;
        o.submitOrder = onSubmitOrder;
    }

    public static void BindSeatAndOrders(
        Func<byte> onLocalSide,
        Func<byte, WarSeatView> onGetSeat,
        Func<WarOrderResult> onTakeSeat,
        Func<WarOrderResult> onReleaseSeat,
        Func<ulong, WarOrderResult> onAppointSeat,
        Func<bool, WarOrderResult> onSetSeatLocked,
        Func<WarOrder, WarOrderPreview> onPreviewOrder,
        Func<WarOrder, WarOrderResult> onSubmitOrder)
    {
        BindSeatAndOrders(onLocalSide, onGetSeat, onTakeSeat, onReleaseSeat, onAppointSeat, onPreviewOrder, onSubmitOrder);
        EnsureLegacyCommand().setSeatLocked = onSetSeatLocked;
    }

    public static void BindUnifiedLayers(
        Func<byte, float> onGetMorale,
        Func<byte, WarDoctrine> onGetDoctrine,
        Func<byte, WarDoctrine, WarOrderResult> onSetDoctrine,
        Func<byte, float> onGetOpsCostFactor,
        Func<int, WarOrderResult> onAcceptContract,
        Func<int, WarOrderResult> onCancelContract)
    {
        LegacyCommandOverlay o = EnsureLegacyCommand();
        o.getMorale = onGetMorale;
        o.getDoctrine = onGetDoctrine;
        o.setDoctrine = onSetDoctrine;
        o.getOpsCostFactor = onGetOpsCostFactor;
        o.acceptContract = onAcceptContract;
        o.cancelContract = onCancelContract;
    }
}
