using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.TheaterOps.Domain;

namespace BoscaliSummer.Features.TheaterOps.Runtime
{
    internal static class GroundProbe
    {
        internal static int AdvanceRan, AdvanceGround, AdvanceEnrolled, AdvanceReplaced;

        internal static int AdvanceUnassigned, AdvanceNoFront, AdvanceStale;

        internal static int DeliveryRan, DeliveryReplaced, DepotRewrites, AirbaseSkips;

        internal static int SlotFallbacks, SlotMarches, FrameHold, FrameNoFront;
    }

}
