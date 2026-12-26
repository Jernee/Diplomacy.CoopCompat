using System;
using System.Reflection;

namespace DiplomacyCoopCompat
{
    // Diplomacy and MCM by name. Diplomacy has one DLL per game version, so neither is a reference of this DLL.
    internal static class DiplomacyMod
    {
        internal const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        internal static Func<string, Type> Find;

        internal static object Settings => Get(Find("Diplomacy.Settings"), null, "Instance");

        internal static object Get(object on, string property) => Get(on.GetType(), on, property);

        internal static object Get(Type type, object on, string property) => type.GetProperty(property, Any).GetValue(on);

        internal static T Field<T>(object of, string name) => (T)of.GetType().GetField(name, Any).GetValue(of);

        // A static method. What it gives back through an "out" is in the array of arguments, when the caller made one.
        internal static object Call(string type, string method, params object[] arguments) => Find(type).GetMethod(method, Any).Invoke(null, arguments);

        internal static object CallOn(object on, string method, params object[] arguments) => on.GetType().GetMethod(method, Any).Invoke(on, arguments);
    }
}
