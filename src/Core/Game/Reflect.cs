using System;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;

namespace BoscaliSummer.Core.Game;

/// <summary>
/// Looks up private fields, properties and methods of the game and turns them into fast delegates; returns null when a game
/// update removed one, and logs failed access once.
/// </summary>
internal static class Reflect
{
    public static FieldInfo Field(Type type, string name) =>
        type == null || string.IsNullOrEmpty(name) ? null : AccessTools.Field(type, name);

    public static PropertyInfo Property(Type type, string name) =>
        type == null || string.IsNullOrEmpty(name) ? null : AccessTools.Property(type, name);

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

    public static AccessTools.FieldRef<object, TField> FieldRef<TField>(Type type, string name)
    {
        if (type == null || string.IsNullOrEmpty(name)) return null;
        try { return AccessTools.FieldRefAccess<TField>(type, name); }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Reflect.FieldRef:" + type.Name + "." + name, ex);
            return null;
        }
    }

    public static AccessTools.FieldRef<TTarget, TField> FieldRef<TTarget, TField>(string name) where TTarget : class
    {
        if (string.IsNullOrEmpty(name)) return null;
        try { return AccessTools.FieldRefAccess<TTarget, TField>(name); }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Reflect.FieldRef:" + typeof(TTarget).Name + "." + name, ex);
            return null;
        }
    }

    public static AccessTools.FieldRef<TTarget, TField> FieldRef<TTarget, TField>(FieldInfo field) where TTarget : class
    {
        if (field == null) return null;
        try { return AccessTools.FieldRefAccess<TTarget, TField>(field); }
        catch (Exception ex)
        {
            string owner = field.DeclaringType != null ? field.DeclaringType.Name : typeof(TTarget).Name;
            ModLog.WarnOnce("Reflect.FieldRef:" + owner + "." + field.Name, ex);
            return null;
        }
    }

    public static TDelegate OpenDelegate<TDelegate>(MethodInfo method) where TDelegate : Delegate
    {
        if (method == null) return null;
        try { return (TDelegate)Delegate.CreateDelegate(typeof(TDelegate), method); }
        catch (Exception ex)
        {
            string owner = method.DeclaringType != null ? method.DeclaringType.Name : "?";
            ModLog.WarnOnce("Reflect.OpenDelegate:" + owner + "." + method.Name, ex);
            return null;
        }
    }

    public static Action<TTarget> OpenAction<TTarget>(MethodInfo method) where TTarget : class
    {
        if (method == null) return null;
        try
        {
            if (method.ReturnType == typeof(void))
                return (Action<TTarget>)Delegate.CreateDelegate(typeof(Action<TTarget>), method);
            ParameterExpression target = Expression.Parameter(typeof(TTarget), "t");
            return Expression.Lambda<Action<TTarget>>(Expression.Call(target, method), target).Compile();
        }
        catch (Exception ex)
        {
            string owner = method.DeclaringType != null ? method.DeclaringType.Name : typeof(TTarget).Name;
            ModLog.WarnOnce("Reflect.OpenAction:" + owner + "." + method.Name, ex);
            return null;
        }
    }

    public static Action<TTarget, TArg> OpenAction<TTarget, TArg>(MethodInfo method) where TTarget : class
    {
        if (method == null) return null;
        try
        {
            if (method.ReturnType == typeof(void))
                return (Action<TTarget, TArg>)Delegate.CreateDelegate(typeof(Action<TTarget, TArg>), method);
            ParameterExpression target = Expression.Parameter(typeof(TTarget), "t");
            ParameterExpression arg = Expression.Parameter(typeof(TArg), "a");
            return Expression.Lambda<Action<TTarget, TArg>>(Expression.Call(target, method, arg), target, arg).Compile();
        }
        catch (Exception ex)
        {
            string owner = method.DeclaringType != null ? method.DeclaringType.Name : typeof(TTarget).Name;
            ModLog.WarnOnce("Reflect.OpenAction:" + owner + "." + method.Name, ex);
            return null;
        }
    }
}
