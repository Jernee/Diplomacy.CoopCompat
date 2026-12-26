using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;

namespace DiplomacyCoopCompat
{
    // How much each kingdom has grown by conquest, one "kingdom|number" a line. It counts in a pact's score, and Return Fief lowers it.
    internal static class Expansionism
    {
        private const string Manager = "Diplomacy.ExpansionismManager";

        internal static readonly string[] Needed = { Manager + ".Instance", Manager + "._expansionism" };

        internal static string Read(ICoopLink link)
        {
            var all = All();
            return string.Join("\n", all.Keys.Cast<object>()
                .Select(kingdom => link.TryGetId(kingdom, out var id) ? id + "|" + SettingsValues.Bits(all[kingdom]).ToString(CultureInfo.InvariantCulture) : null)
                .Where(line => line != null).OrderBy(line => line, StringComparer.Ordinal));
        }

        internal static void Write(string text, ICoopLink link)
        {
            var all = All();
            all.Clear();
            foreach (var line in SharedState.Lines(text))
                if (link.TryGet<Kingdom>(line[0], out var kingdom))
                    all[kingdom] = SettingsValues.Decimal(int.Parse(line[1], CultureInfo.InvariantCulture));
        }

        private static IDictionary All() => DiplomacyMod.Field<IDictionary>(DiplomacyMod.Get(DiplomacyMod.Find(Manager), null, "Instance"), "_expansionism");
    }
}
