using System;
using HarmonyLib;

namespace BoscaliSummer.Core.Util
{
    internal static class FieldRefs
    {
        public static AccessTools.FieldRef<T, F> OrNull<T, F>(string name)
        {
            try { return AccessTools.FieldRefAccess<T, F>(name); }
            catch (Exception) { return null; }
        }
    }
}
