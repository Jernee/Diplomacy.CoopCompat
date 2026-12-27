using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;

namespace DiplomacyCoopCompat
{
    // What the module needs from a running Coop session. The Coop addon fills it in, on Coop builds that load addons.
    internal interface ICoopLink
    {
        bool TryGetId(object thing, out string id);
        bool TryGet<T>(string id, out T found) where T : class;
        // A hero, clan or party of a player, connected or not.
        bool IsPlayer(object theirs);

        // On a player's PC, to the server.
        void AskForState();
        void Ask(Request request);

        // The rest is the server's.
        void SendToAll(Push push);
        // False when they are not in the game.
        bool Send(Hero player, Question question);
        // Until it is disposed, that player is the game's own main hero. Null when the connection has no player or Diplomacy doesn't run.
        IDisposable ActAs(object connection, out Hero player);
        // To a click on a button. Null when it was done.
        void Answer(object connection, string reason, int id);
        // One line on that player's screen.
        void Tell(object connection, string text);
    }

    internal static class CoopLink
    {
        internal static ICoopLink Current;

        // Coop gives a loaded save its players back only after the game has loaded it. True from the server's first hour on.
        internal static bool PlayersAreBack;

        // Without the addon, or while a save loads, nobody knows who is a player, so everyone counts as one and Diplomacy
        // leaves them alone.
        internal static bool MayBePlayer(object heroOrClan) => heroOrClan != null && (!PlayersAreBack || Current?.IsPlayer(heroOrClan) != false);
    }

    // What the server tells the players' PCs. A part that is not there did not change.
    internal sealed class Push
    {
        internal Dictionary<string, string> Parts;
        // The features the server runs, with commas between them.
        internal string On;
        // Of all parts, so a PC that missed something notices.
        internal int Check;
        internal bool Full;
    }
}
