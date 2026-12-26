using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace DiplomacyCoopCompat
{
    // Diplomacy's non-aggression pacts as text, one line each: both kingdoms' Coop ids, the start and the end.
    internal static class Pacts
    {
        private const string Manager = "Diplomacy.DiplomaticAction.DiplomaticAgreementManager", Pact = "Diplomacy.DiplomaticAction.NonAggressionPactAgreement";

        internal static readonly string[] Needed =
        {
            Manager + ".Instance", Manager + ".Agreements", Manager + ".RegisterAgreement", Pact + ".StartDate", Pact + ".EndDate", Pact + ".Factions",
            "Diplomacy.FactionPair.Faction1", "Diplomacy.FactionPair.Faction2",
        };

        // The same pacts always give the same text, on every PC. An ended pact may be in it for up to an hour: Diplomacy
        // looks at the end itself.
        internal static string Read(ICoopLink link)
        {
            var lines = new List<string>();
            foreach (var pact in All().Values.Cast<IEnumerable>().SelectMany(list => list.Cast<object>()))
            {
                var pair = DiplomacyMod.Get(pact, "Factions");
                if (!link.TryGetId(DiplomacyMod.Get(pair, "Faction1"), out var first) || !link.TryGetId(DiplomacyMod.Get(pair, "Faction2"), out var second))
                    continue;
                var ids = new[] { first, second }.OrderBy(id => id, StringComparer.Ordinal);
                var dates = new[] { "StartDate", "EndDate" }.Select(date => SharedState.Stamp(DiplomacyMod.Get(pact, date)));
                lines.Add(string.Join("|", ids.Concat(dates)));
            }
            return string.Join("\n", lines.OrderBy(line => line, StringComparer.Ordinal));
        }

        // Replaces this PC's pacts with the server's. With tell, the player reads which are new and which are over.
        internal static void Write(string text, ICoopLink link, bool tell)
        {
            var before = Pairs(Read(link));
            All().Clear();
            foreach (var line in SharedState.Lines(text))
            {
                // A kingdom this PC doesn't know yet: the check number is off then, and it asks again.
                if (!link.TryGet<Kingdom>(line[0], out var first) || !link.TryGet<Kingdom>(line[1], out var second))
                    continue;
                var pact = Activator.CreateInstance(DiplomacyMod.Find(Pact), SharedState.Time(line[2]), SharedState.Time(line[3]), first, second);
                DiplomacyMod.Call(Manager, "RegisterAgreement", first, second, pact);
            }
            if (!tell)
                return;
            var after = Pairs(text);
            Tell(after.Except(before), link, "{0} and {1} made a non-aggression pact.");
            Tell(before.Except(after), link, "The non-aggression pact of {0} and {1} is over.");
        }

        private static IDictionary All() => (IDictionary)DiplomacyMod.Get(DiplomacyMod.Get(DiplomacyMod.Find(Manager), null, "Instance"), "Agreements");

        private static HashSet<string> Pairs(string text) => new HashSet<string>(SharedState.Lines(text).Select(line => line[0] + "|" + line[1]));

        private static void Tell(IEnumerable<string> pairs, ICoopLink link, string text)
        {
            foreach (var pair in pairs.Select(pair => pair.Split('|')))
                if (link.TryGet<Kingdom>(pair[0], out var first) && link.TryGet<Kingdom>(pair[1], out var second))
                    InformationManager.DisplayMessage(new InformationMessage(string.Format(text, first.Name, second.Name)));
        }
    }
}
