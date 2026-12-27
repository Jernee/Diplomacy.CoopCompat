using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace DiplomacyCoopCompat
{
    // The switches and numbers of Diplomacy's settings object, read and set by name.
    internal static class SettingsValues
    {
        internal const string KeepFief = "EnableFiefFirstRight", WarExhaustion = "EnableWarExhaustion";

        // Parts of Diplomacy that have no co-op part. They stay off in every session, whatever the host's file
        // says, or they would ask the server's own hero, or change only one PC.
        internal static readonly string[] Unbuilt = { "EnablePlayerFactionRecruitment", "PlayerDiplomacyControl" };

        // Each player's own: how much Diplomacy shows, nothing the server works with.
        private static readonly string[] Personal = { "EnableWarExhaustionCampaignMapWidget", "EnableWarExhaustionDebugMessages", "MaxShownBreakdownEntries" };

        // The values both sides must have alike, one "Name=value" a line. A decimal number goes as its bits, so it can't round.
        internal static string Write(object settings) =>
            string.Join("\n", All(settings).Where(p => !Personal.Contains(p.Name))
                .Select(p => p.Name + "=" + Bits(p.GetValue(settings)).ToString(CultureInfo.InvariantCulture)));

        internal static void Set(object settings, string text)
        {
            var values = text.Split('\n').Select(line => line.Split('=')).ToDictionary(line => line[0], line => int.Parse(line[1], CultureInfo.InvariantCulture));
            foreach (var property in All(settings).Where(p => !Personal.Contains(p.Name)))
                if (values.TryGetValue(property.Name, out var bits))
                    property.SetValue(settings, Value(property.PropertyType, bits));
        }

        internal static float Decimal(int bits) => BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);

        // A switch, a whole or decimal number, or one of an enum.
        internal static int Bits(object value)
        {
            if (value is bool on)
                return on ? 1 : 0;
            if (value is float number)
                return BitConverter.ToInt32(BitConverter.GetBytes(number), 0);
            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        internal static object Value(Type type, int bits)
        {
            if (type == typeof(bool))
                return bits != 0;
            if (type == typeof(float))
                return Decimal(bits);
            return type.IsEnum ? Enum.ToObject(type, bits) : bits;
        }

        // On a player's PC when nobody counts it, so no bar on the map that stays at 0.
        internal static void HideWarExhaustion() => All(DiplomacyMod.Settings).Single(p => p.Name == WarExhaustion).SetValue(DiplomacyMod.Settings, false);

        internal static void TurnOffUnbuilt(object settings)
        {
            foreach (var property in All(settings).Where(p => Unbuilt.Contains(p.Name)))
                property.SetValue(settings, Activator.CreateInstance(property.PropertyType));
        }

        internal static IReadOnlyList<PropertyInfo> All(object settings) =>
            settings.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(p => p.CanWrite && (p.PropertyType == typeof(bool) || p.PropertyType == typeof(int) || p.PropertyType == typeof(float)))
                .OrderBy(p => p.Name, StringComparer.Ordinal).ToList();

        // Every value from the file, and Diplomacy's default for one the file doesn't have. Its settings library would skip a
        // value it can't read and all after it without a word, so a typo in the host's file stops the start instead.
        internal static void ReadFile(object settings, string json)
        {
            if (!Regex.IsMatch(json, @"^\s*\{.*\}\s*$", RegexOptions.Singleline))
                throw new RefusedException("it is not a settings file");
            var file = new Dictionary<string, string>();
            foreach (Match line in Regex.Matches(json, @"""(\w+)""\s*:\s*(""[^""]*""|[^,}\r\n]*)"))
                file[line.Groups[1].Value] = line.Groups[2].Value.Trim();
            var defaults = Activator.CreateInstance(settings.GetType(), true);
            foreach (var property in All(settings))
                property.SetValue(settings, file.TryGetValue(property.Name, out var text) ? Parse(property, text) : property.GetValue(defaults));
        }

        private static object Parse(PropertyInfo property, string text)
        {
            if (property.PropertyType == typeof(bool) && bool.TryParse(text, out var on))
                return on;
            if (property.PropertyType == typeof(int))
            {
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole))
                    return whole;
                // "500.0" is accepted, but nothing the int cannot hold or that rounds.
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var real)
                    && !double.IsNaN(real) && !double.IsInfinity(real)
                    && real >= int.MinValue && real <= int.MaxValue && real == Math.Truncate(real))
                    return (int)real;
            }
            if (property.PropertyType == typeof(float) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                && !float.IsNaN(number) && !float.IsInfinity(number))
                return number;
            throw new RefusedException(property.Name + " has the value " + (text.Length == 0 ? "(nothing)" : text));
        }
    }
}
