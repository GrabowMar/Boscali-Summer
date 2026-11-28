using System;
using System.Reflection;
using HarmonyLib;

namespace BoscaliSummer.Core.Game
{
    internal static class NativeRpc
    {
        internal static MethodBase Find(Type type, string prefix) =>
            AccessTools.FirstMethod(type, method => method.Name.StartsWith(prefix, StringComparison.Ordinal));

        internal static MethodBase KillMessage() => Find(typeof(MessageManager), "UserCode_RpcKillMessage_");
    }
}
