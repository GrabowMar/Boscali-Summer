using System;
using System.Reflection;
using HarmonyLib;

namespace BoscaliSummer.Core.Game;

internal static class Reflect
{
    public static FieldInfo Field(Type type, string name) =>
        type == null || string.IsNullOrEmpty(name) ? null : AccessTools.Field(type, name);

    public static PropertyInfo Property(Type type, string name) =>
        type == null || string.IsNullOrEmpty(name) ? null : AccessTools.Property(type, name);

    public static MethodInfo TryMethod(Type type, string name, Type[] parameters = null) =>
        type == null || string.IsNullOrEmpty(name)
            ? null
            : parameters == null
                ? AccessTools.Method(type, name)
                : AccessTools.Method(type, name, parameters);

    public static bool TryField<T>(object target, string name, out T value)
    {
        value = default;
        if (target == null) return false;
        FieldInfo field = Field(target.GetType(), name);
        if (field == null) return false;
        object raw = field.GetValue(target);
        if (raw is T typed)
        {
            value = typed;
            return true;
        }
        return raw == null && !typeof(T).IsValueType;
    }

    public static bool TryStaticField<T>(Type type, string name, out T value)
    {
        value = default;
        FieldInfo field = Field(type, name);
        if (field == null || !field.IsStatic) return false;
        object raw = field.GetValue(null);
        if (raw is T typed)
        {
            value = typed;
            return true;
        }
        return raw == null && !typeof(T).IsValueType;
    }

    public static bool TryProperty<T>(object target, string name, out T value)
    {
        value = default;
        if (target == null) return false;
        PropertyInfo prop = Property(target.GetType(), name);
        if (prop == null || !prop.CanRead) return false;
        object raw = prop.GetValue(target);
        if (raw is T typed)
        {
            value = typed;
            return true;
        }
        return raw == null && !typeof(T).IsValueType;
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
