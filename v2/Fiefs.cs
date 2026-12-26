using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace DiplomacyCoopCompat
{
    // Who held each fief of a player's clan before, newest first, and when it was last handed back, as text with one line each.
    // Diplomacy's Return Fief works out from this where a fief can go and what the gesture is worth.
    internal static class Fiefs
    {
        private const string History = "Diplomacy.FiefProvenanceManager", Record = "Diplomacy.FiefOwnershipRecord", Cooldowns = "Diplomacy.CooldownManager";

        internal static readonly string[] Needed =
        {
            History + ".Instance", History + "._ownershipHistory", Cooldowns + ".LastFiefReturnTime", Record + ".PreviousKingdom", Record + ".PreviousOwnerClan",
            Record + ".NewKingdom", Record + ".NewOwnerClan", Record + ".TransferDate", Record + ".ByConquest",
        };

        internal static string Read(ICoopLink link)
        {
            string Id(object record, string side) => DiplomacyMod.Get(record, side) is object thing && link.TryGetId(thing, out var id) ? id : "";
            // A PC holds only what the server sent.
            bool Wanted(string fief) => !CoopSession.OnServer || Settlement.Find(fief)?.OwnerClan is Clan owner && link.IsPlayer(owner);
            IDictionary records = Records(), returned = Returned();
            var changes = records.Keys.Cast<string>().Where(Wanted).SelectMany(fief => ((IEnumerable)records[fief]).Cast<object>().Select(record => string.Join("|",
                fief, Id(record, "PreviousKingdom"), Id(record, "PreviousOwnerClan"), Id(record, "NewKingdom"), Id(record, "NewOwnerClan"),
                SharedState.Stamp(DiplomacyMod.Get(record, "TransferDate")), (bool)DiplomacyMod.Get(record, "ByConquest") ? "1" : "0")));
            var dates = returned.Keys.Cast<string>().Where(Wanted).Select(fief => fief + "|" + SharedState.Stamp(returned[fief]));
            // Keeps the order of one fief's own lines.
            return string.Join("\n", changes.Concat(dates).OrderBy(line => line.Split('|')[0], StringComparer.Ordinal));
        }

        internal static void Write(string text, ICoopLink link)
        {
            T Known<T>(string id) where T : class => link.TryGet<T>(id, out var thing) ? thing : null;
            IDictionary records = Records(), returned = Returned();
            records.Clear();
            returned.Clear();
            foreach (var line in SharedState.Lines(text))
            {
                if (line.Length == 2)
                {
                    returned[line[0]] = SharedState.Time(line[1]);
                    continue;
                }
                if (!records.Contains(line[0]))
                    records[line[0]] = Activator.CreateInstance(records.GetType().GetGenericArguments()[1]);
                ((IList)records[line[0]]).Add(Activator.CreateInstance(DiplomacyMod.Find(Record),
                    Known<Kingdom>(line[1]), Known<Clan>(line[2]), Known<Kingdom>(line[3]), Known<Clan>(line[4]), SharedState.Time(line[5]), line[6] == "1"));
            }
        }

        private static IDictionary Records() => DiplomacyMod.Field<IDictionary>(DiplomacyMod.Get(DiplomacyMod.Find(History), null, "Instance"), "_ownershipHistory");

        private static IDictionary Returned() => (IDictionary)DiplomacyMod.Get(DiplomacyMod.Find(Cooldowns), null, "LastFiefReturnTime");
    }
}
