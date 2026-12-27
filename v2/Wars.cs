using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Localization;

namespace DiplomacyCoopCompat
{
    // The war exhaustion of each war, counted on the server only. One part of the shared state for each war, so a battle doesn't send
    // all wars again. The first line has both scores and rates, and each line after it one entry of the war's details page.
    internal static class Wars
    {
        private const string Prefix = "War|", Behavior = "Diplomacy.WarExhaustion.", Entries = Behavior + "EventRecords.";
        private const string Manager = Behavior + "WarExhaustionManager", Pair = Manager + "+Kingdoms", Score = Behavior + "WarExhaustionRecord";
        private const string Events = "Diplomacy.Events.DiplomacyEvents", Changed = "Diplomacy.Events.WarExhaustionInitializedEvent";
        private static readonly string[] ScoreValues = { "Faction1Value", "Faction2Value", "VictoriousFaction", "QuestState" };

        internal static readonly string[] Needed = new[]
        {
            Manager + ".Instance", Manager + "._warExhaustionScores", Manager + "._warExhaustionRates", Manager + "._warExhaustionEventRecords",
            Pair + ".Key", Pair + ".ReversedKeyOrder", Entries + "WarExhaustionEventRecord._eventDate",
            Events + ".Instance", Events + ".OnWarExhaustionInitialized", Changed + ".Kingdom",
        }.Concat(ScoreValues.Select(value => Score + "." + value)).ToArray();

        // On a player's PC: what it got for each war. The check number is made from this, so an entry this PC can't show doesn't make
        // it ask for everything again and again.
        private static readonly Dictionary<string, string> Got = new Dictionary<string, string>();

        internal static IEnumerable<KeyValuePair<string, string>> Read(ICoopLink link) => CoopSession.OnServer ? Count(link) : Got;

        // On a player's PC. An empty text is a war that is over.
        internal static void Write(Push push, ICoopLink link)
        {
            var wars = push.Parts.Where(part => part.Key.StartsWith(Prefix, StringComparison.Ordinal)).ToList();
            if (push.Full)
                Got.Clear();
            var manager = Instance();
            if (push.Full && manager != null)
                foreach (var table in Tables(manager))
                    table.Clear();
            foreach (var war in wars)
            {
                Got.Remove(war.Key);
                var ids = war.Key.Split('|');
                // A kingdom this PC doesn't know yet: the check number is off then, and it asks again.
                if (!link.TryGet<Kingdom>(ids[1], out var first) || !link.TryGet<Kingdom>(ids[2], out var second))
                    continue;
                if (war.Value.Length > 0)
                    Got[war.Key] = war.Value;
                if (manager == null)
                    continue;
                Set(manager, first, second, war.Value, link);
                // Diplomacy's bar on the map reads all of it again.
                var events = DiplomacyMod.Get(DiplomacyMod.Find(Events), null, "Instance");
                DiplomacyMod.CallOn(events, "OnWarExhaustionInitialized", Activator.CreateInstance(DiplomacyMod.Find(Changed), first, second));
            }
        }

        // Null when the game started without this part.
        private static object Instance() => DiplomacyMod.Get(DiplomacyMod.Find(Manager), null, "Instance");

        // The scores, the rates and the entries, each by the war's key.
        private static IDictionary[] Tables(object manager) =>
            new[] { "_warExhaustionScores", "_warExhaustionRates", "_warExhaustionEventRecords" }.Select(name => DiplomacyMod.Field<IDictionary>(manager, name)).ToArray();

        // Diplomacy's key of a war. Side 1 is the kingdom with the lower id, which can be another one on another PC.
        private static string Key(Kingdom first, Kingdom second, out bool reversed)
        {
            var pair = Activator.CreateInstance(DiplomacyMod.Find(Pair), first, second);
            reversed = (bool)DiplomacyMod.Get(pair, "ReversedKeyOrder");
            return (string)DiplomacyMod.Get(pair, "Key");
        }

        private static Dictionary<string, string> Count(ICoopLink link)
        {
            var wars = new Dictionary<string, string>();
            if (!(bool)DiplomacyMod.Get(DiplomacyMod.Settings, SettingsValues.WarExhaustion) || !(Instance() is object manager))
                return wars;
            var tables = Tables(manager);
            var kingdoms = Kingdom.All.Where(kingdom => !kingdom.IsEliminated).ToList();
            foreach (var one in kingdoms)
                foreach (var other in kingdoms)
                {
                    if (!one.IsAtWarWith(other))
                        continue;
                    var key = Key(one, other, out var reversed);
                    if (reversed || !tables[0].Contains(key) || !link.TryGetId(one, out var first) || !link.TryGetId(other, out var second))
                        continue;
                    var score = tables[0][key];
                    var numbers = ScoreValues.Select(name => Number(DiplomacyMod.Get(score, name)))
                        .Concat(ScoreValues.Take(2).Select(name => Number(tables[1].Contains(key) ? DiplomacyMod.Get(tables[1][key], name) : 1f)));
                    var entries = tables[2].Contains(key) ? ((IEnumerable)tables[2][key]).Cast<object>() : new object[0];
                    var lines = entries.Select(entry => Line(entry, link)).Where(line => line != null);
                    wars[Prefix + first + "|" + second] = string.Join("\n", lines.Prepend(string.Join("|", numbers)));
                }
            return wars;
        }

        private static void Set(object manager, Kingdom first, Kingdom second, string text, ICoopLink link)
        {
            var tables = Tables(manager);
            var key = Key(first, second, out var reversed);
            foreach (var table in tables)
                table.Remove(key);
            if (text.Length == 0)
                return;
            var lines = text.Split('\n');
            var numbers = lines[0].Split('|').Select(number => int.Parse(number, CultureInfo.InvariantCulture)).ToArray();
            var victor = numbers[2];
            if (reversed)
            {
                (numbers[0], numbers[1], numbers[4], numbers[5]) = (numbers[1], numbers[0], numbers[5], numbers[4]);
                victor = (victor & 1) << 1 | victor >> 1;
            }
            tables[0][key] = Record(numbers[0], numbers[1], victor, numbers[3]);
            tables[1][key] = Record(numbers[4], numbers[5], 0, 0);
            var entries = (IList)Activator.CreateInstance(tables[2].GetType().GetGenericArguments()[1]);
            foreach (var line in lines.Skip(1))
                if (Entry(line, reversed, link) is object entry)
                    entries.Add(entry);
            tables[2][key] = entries;
        }

        private static object Record(int side1, int side2, int victor, int quest)
        {
            var type = DiplomacyMod.Find(Score);
            // Not limited again: the server did that. With limits a war that is still on during a quest would lose points.
            return type.GetConstructors(DiplomacyMod.Any).Single(c => c.GetParameters().Length == 5 && c.GetParameters()[3].ParameterType.IsEnum).Invoke(new[]
            {
                SettingsValues.Decimal(side1), SettingsValues.Decimal(side2), Enum.ToObject(type.GetProperty("VictoriousFaction").PropertyType, victor),
                Enum.ToObject(type.GetProperty("QuestState").PropertyType, quest), false,
            });
        }

        // An entry's own fields in a fixed order. There are nine kinds of entries, and each only holds numbers, dates, names and things of the game.
        private static List<FieldInfo> Values(Type entry)
        {
            var fields = new List<FieldInfo>();
            for (var type = entry; type != null && type != typeof(object); type = type.BaseType)
                fields.AddRange(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
            return fields.OrderBy(field => field.Name, StringComparer.Ordinal).ToList();
        }

        // Null for an entry about something Coop has no id for.
        private static string Line(object entry, ICoopLink link)
        {
            var line = new List<string> { entry.GetType().Name };
            foreach (var field in Values(entry.GetType()))
            {
                var value = field.GetValue(entry);
                if (value == null)
                    line.Add("");
                else if (value is CampaignTime)
                    line.Add(SharedState.Stamp(value));
                else if (value is TextObject name)
                    line.Add("=" + Uri.EscapeDataString(name.ToString()));
                else if (field.FieldType.IsValueType)
                    line.Add(Number(value));
                else if (link.TryGetId(value, out var id))
                    line.Add(id);
                else
                    return null;
            }
            return string.Join("|", line);
        }

        // Null for an entry about something this PC doesn't have. The score already counts it.
        private static object Entry(string line, bool reversed, ICoopLink link)
        {
            var parts = line.Split('|');
            var type = DiplomacyMod.Find(Entries + parts[0]);
            // A record kind this PC's Diplomacy doesn't have: the score already counts it.
            if (type == null)
                return null;
            var fields = Values(type);
            if (fields.Count == 0 || parts.Length != fields.Count + 1)
                return null;
#if NET8_0_OR_GREATER
            var entry = RuntimeHelpers.GetUninitializedObject(type);
#else
            var entry = FormatterServices.GetUninitializedObject(type);
#endif
            for (var i = 0; i < fields.Count; i++)
            {
                // The names of what belongs to one side have its number in them.
                var field = reversed ? fields.Find(f => string.Equals(f.Name, SwapSide(fields[i].Name), StringComparison.OrdinalIgnoreCase)) : fields[i];
                // A field with no partner on the other side: leave it empty rather than crash the page.
                if (field == null)
                    continue;
                var text = parts[i + 1];
                if (text.Length == 0)
                    continue;
                if (field.FieldType == typeof(CampaignTime))
                    field.SetValue(entry, SharedState.Time(text));
                else if (field.FieldType == typeof(TextObject))
                    field.SetValue(entry, new TextObject("{=!}" + Uri.UnescapeDataString(text.Substring(1))));
                else if (field.FieldType.IsValueType)
                    field.SetValue(entry, SettingsValues.Value(field.FieldType, int.Parse(text, CultureInfo.InvariantCulture)));
                else if (link.TryGet<object>(text, out var thing) && field.FieldType.IsInstanceOfType(thing))
                    field.SetValue(entry, thing);
                else
                    return null;
            }
            return entry;
        }

        private static string Number(object value) => SettingsValues.Bits(value).ToString(CultureInfo.InvariantCulture);

        // The name of the same field on the other side of the war, whatever its case.
        private static string SwapSide(string name) =>
            name.IndexOf("faction1", StringComparison.OrdinalIgnoreCase) >= 0
                ? Regex.Replace(name, "(faction)1", "${1}2", RegexOptions.IgnoreCase)
                : Regex.Replace(name, "(faction)2", "${1}1", RegexOptions.IgnoreCase);
    }
}
