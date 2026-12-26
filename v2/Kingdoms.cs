using System;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace DiplomacyCoopCompat
{
    // Kingdoms that are gone. Coop (seen in nightly 37af9f69) doesn't tell the PCs, so they would stay in every list there.
    internal static class Kingdoms
    {
        internal static readonly string[] Needed = { "TaleWorlds.CampaignSystem.Kingdom._isEliminated" };

        // On a player's PC: what the server sent.
        private static string _got = "";

        internal static string Read(ICoopLink link)
        {
            if (!CoopSession.OnServer)
                return _got;
            var ids = Kingdom.All.Where(kingdom => kingdom.IsEliminated).Select(kingdom => link.TryGetId(kingdom, out var id) ? id : null).Where(id => id != null);
            return string.Join("\n", ids.OrderBy(id => id, StringComparer.Ordinal));
        }

        // One this PC doesn't know is in no list here.
        internal static void Write(string text, ICoopLink link, bool tell)
        {
            var before = _got.Split('\n');
            _got = text;
            foreach (var id in SharedState.Lines(text).Select(line => line[0]))
            {
                if (!link.TryGet<Kingdom>(id, out var kingdom))
                    continue;
                typeof(Kingdom).GetField("_isEliminated", DiplomacyMod.Any).SetValue(kingdom, true);
                if (tell && !before.Contains(id))
                    InformationManager.DisplayMessage(new InformationMessage(kingdom.Name + " is no more."));
            }
        }
    }
}
