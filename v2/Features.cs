using System.Collections.Generic;

namespace DiplomacyCoopCompat
{
    // Why a Diplomacy button is grey on a player's PC.
    internal static class Features
    {
        internal const string OffIn019 = "Diplomacy is off in this co-op game. It needs a newer Coop than this one (with Coop.Api).";
        internal const string NoAnswer = "Waiting for the server's Diplomacy. Its buttons work once it has answered.";
        internal const string ServerOff = "The server has this part of Diplomacy switched off.";

        internal const string NoServer = "Diplomacy is off in this co-op game. It only runs on the dedicated server.";

        // The parts the server runs, as it told this PC. Null until it has.
        internal static ICollection<string> On;

        // Null when the button may be used.
        internal static string WhyOff(string feature) =>
            !CoopSession.HasApi ? OffIn019
            : On == null ? NoAnswer
            : On.Contains(feature) ? null : ServerOff;
    }
}
