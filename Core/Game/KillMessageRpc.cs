using System.Reflection;
using HarmonyLib;

namespace BoscaliSummer.Core.Game
{
    internal static class KillMessageRpc
    {
        internal static MethodBase Target() => AccessTools.FirstMethod(typeof(MessageManager),
            method => method.Name.StartsWith("UserCode_RpcKillMessage_"));
    }
}
