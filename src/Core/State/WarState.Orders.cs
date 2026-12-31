using System;

namespace BoscaliSummer.Core.State;

internal static partial class WarState
{
    public static byte LocalSide { get { IWarCommandPort cmd = CommandSlot.Current; return cmd != null ? cmd.LocalSide : (byte)0; } }

    public static WarCategoryProductionView ReadCategoryProduction(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0 ? cmd.ReadCategoryProduction(side) : default;
    }

    public static WarEconomyTelemetryView ReadEconomyTelemetry(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0 ? cmd.ReadEconomyTelemetry(side) : default;
    }

    public static float GetOpsCostFactor(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && side != 0 ? cmd.GetOpsCostFactor(side) : 1f;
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

    public static WarGroupTemplateStatusView[] ReadGroupTemplates(byte side)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0
            ? (cmd.ReadGroupTemplates(side) ?? Array.Empty<WarGroupTemplateStatusView>())
            : Array.Empty<WarGroupTemplateStatusView>();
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

    public static WarOrderResult LockSeat(bool locked)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.LockSeat(locked);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarOrderResult DeployGroupInSector(
        WarGroupTemplate template, int sectorId, bool allowEmergencyBuy = false)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.DeployGroupInSector(template, sectorId, allowEmergencyBuy);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static WarOrderResult CommandGroupsToSector(
        int[] groupIds, int sectorId, WarSectorOrderKind order, WarGroupStance? stance = null)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.CommandGroupsToSector(groupIds, sectorId, order, stance);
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

    public static WarOrderResult FortifySector(int sectorId)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd == null)
            return new WarOrderResult(false, "War Spine not active");
        WarOrderResult res = cmd.FortifySector(sectorId);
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

    public static WarOrderResult AdjustProduction(byte side, string outputKey, int delta)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0
            ? cmd.AdjustProduction(side, outputKey, delta)
            : new WarOrderResult(false, "Production unavailable");
    }

    public static WarOrderResult SetCategoryAllocation(byte side, WarProductionCategory category, int deltaPoints)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.Available && side != 0
            ? cmd.SetCategoryAllocation(side, category, deltaPoints)
            : new WarOrderResult(false, "Production unavailable");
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

    public static void RequestResync()
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd != null) cmd.RequestResync();
    }

    // Transitional shims delegating into LegacyCommandOverlay.
    public static void BindSeatAndOrders(
        Func<byte> onLocalSide,
        Func<byte, WarSeatView> onGetSeat,
        Func<WarOrderResult> onTakeSeat,
        Func<WarOrderResult> onReleaseSeat,
        Func<ulong, WarOrderResult> onAppointSeat,
        Func<bool, WarOrderResult> onLockSeat = null)
    {
        LegacyCommandOverlay o = EnsureLegacyCommand();
        o.localSide = onLocalSide;
        o.getSeat = onGetSeat;
        o.takeSeat = onTakeSeat;
        o.releaseSeat = onReleaseSeat;
        o.appointSeat = onAppointSeat;
        o.lockSeat = onLockSeat;
    }

    public static void UnbindSeatAndOrders()
    {
        if (legacyCommand != null)
        {
            legacyCommand.localSide = null;
            legacyCommand.getSeat = null;
            legacyCommand.takeSeat = null;
            legacyCommand.releaseSeat = null;
            legacyCommand.appointSeat = null;
            legacyCommand.lockSeat = null;
        }
        ResetCausal();
    }
}
