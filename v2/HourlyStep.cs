namespace DiplomacyCoopCompat
{
    // What the server does for the players every hour of the campaign. ServerLoader runs it from the game's own hourly event, where an
    // error would stop every listener that comes after it, so each step has its own guard.
    internal sealed class HourlyStep
    {
        private bool _warned;

        internal void Run()
        {
            CoopLink.PlayersAreBack = true;
            var link = CoopLink.Current;
            if (link != null)
            {
                ModLog.Guard("the players did not get Diplomacy's changes", () => SharedState.SendChanges(link));
                ModLog.Guard("Diplomacy's messengers did not move this hour", () => Messengers.Hour(link));
            }
            else if (!_warned)
            {
                _warned = true;
                ModLog.Write("WARNING: Coop did not load Diplomacy.CoopCompat.CoopAddon.dll, so for the players Diplomacy's buttons stay off, "
                    + "and no AI kingdom makes pacts or has rebel factions.");
            }
        }
    }
}
