using System;
using System.Reflection;
using HarmonyLib;

namespace BoscaliSummer.Core.Game;

internal static class Reflect
{
    public static FieldInfo Field(Type type, string name) =>
        type == null || string.IsNullOrEmpty(name) ? null : AccessTools.Field(type, name);

    public static MethodInfo TryMethod(Type type, string name, Type[] parameters = null)
    {
        if (type == null || string.IsNullOrEmpty(name)) return null;
        // A game update that adds an overload makes an untyped lookup throw, which would take down its whole GameRefs class.
        try { return parameters == null ? AccessTools.Method(type, name) : AccessTools.Method(type, name, parameters); }
        catch (AmbiguousMatchException ex)
        {
            ModLog.WarnOnce("Reflect.TryMethod:" + type.Name + "." + name, ex);
            return null;
        }
    }

    public static AccessTools.FieldRef<object, T> FieldRef<T>(Type type, string name)
    {
        if (type == null || string.IsNullOrEmpty(name)) return null;
        try { return AccessTools.FieldRefAccess<T>(type, name); }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Reflect.FieldRef:" + type.Name + "." + name, ex);
            return null;
        }
    }
}
