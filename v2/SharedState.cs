using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;

namespace DiplomacyCoopCompat
{
    // What a player's PC needs of the server's Diplomacy: all of it when a player joins, then what changed.
    internal static class SharedState
    {
        // After so many checks in a row without a change the players get the check number alone.
        private const int MostQuietChecks = 24;

        private static readonly (string Name, Func<ICoopLink, string> Read, Action<string, ICoopLink, bool> Write)[] Parts =
        {
            ("Settings", link => SettingsValues.Write(DiplomacyMod.Settings), (text, link, tell) => SettingsValues.Set(DiplomacyMod.Settings, text)),
            ("Pacts", Pacts.Read, Pacts.Write),
            ("Fiefs", Fiefs.Read, (text, link, tell) => Fiefs.Write(text, link)),
            ("Expansionism", Expansionism.Read, (text, link, tell) => Expansionism.Write(text, link)),
            ("Kingdoms", Kingdoms.Read, Kingdoms.Write),
            (nameof(Factions), Factions.Read, Factions.Write),
            (nameof(Recruitment), Recruitment.Read, (text, link, tell) => Recruitment.Write(text, link)),
        };

        private static Dictionary<string, string> _sent = new Dictionary<string, string>();
        private static int _quietChecks;

        internal static Push Full(ICoopLink link)
        {
            var parts = Read(link);
            return new Push { Parts = parts, On = Requests.On, Check = CheckNumber(parts), Full = true };
        }

        // From a server that doesn't run Diplomacy, such as one started from the game's own menu.
        internal static Push Off() => new Push { Parts = new Dictionary<string, string>(), On = "", Full = true };

        // On the server, every hour and after a request that was done.
        internal static void SendChanges(ICoopLink link)
        {
            if (Changes(link) is Push push)
                link.SendToAll(push);
        }

        // A new campaign in this process: nothing sent before counts.
        internal static void Forget()
        {
            _sent.Clear();
            _quietChecks = 0;
        }

        // Since the last call. Null when no player's PC needs anything. The first one after a start has all of it.
        internal static Push Changes(ICoopLink link)
        {
            var push = Full(link);
            push.Full = false;
            var changed = push.Parts.Where(part => !_sent.TryGetValue(part.Key, out var sent) || sent != part.Value).ToDictionary(part => part.Key, part => part.Value);
            // A war that is over.
            foreach (var gone in _sent.Keys.Where(name => !push.Parts.ContainsKey(name)))
                changed[gone] = "";
            if (changed.Count == 0 && ++_quietChecks < MostQuietChecks)
                return null;
            _quietChecks = 0;
            _sent = push.Parts;
            push.Parts = changed;
            return push;
        }

        // On a player's PC. True when it has to ask the server for all of it.
        internal static bool Receive(Push push, ICoopLink link)
        {
            // Changes that arrive while this PC still loads are in the full one it gets right after.
            // A broken PC stays off whatever the server sends.
            if (PcSession.Broken || !PcSession.Active || (!push.Full && Features.On == null))
                return false;
            var needsAll = !Use(push, link);
            if (push.Parts.ContainsKey(nameof(Factions)) || push.Parts.ContainsKey(nameof(Recruitment)))
                Factions.RefreshWindow();
            // One that got all of it and still differs would only get the same again.
            return needsAll && !push.Full;
        }

        // False when this PC doesn't have what the server has after it.
        private static bool Use(Push push, ICoopLink link)
        {
            try
            {
                // A click already in the air is not lost because the full one arrives after it.
                var firstState = Features.On == null;
                foreach (var part in Parts)
                    if (push.Parts.TryGetValue(part.Name, out var text))
                        part.Write(text, link, Features.On != null);
                // The factions were made anew: the records of who is pledged to which, and the talk's, must point at them.
                if (push.Parts.ContainsKey(nameof(Factions)))
                {
                    if (push.Parts.ContainsKey(nameof(Recruitment)))
                        Recruitment.Rebind();
                    else
                        Recruitment.Rewrite(link);
                }
                Wars.Write(push, link);
                Features.On = push.On.Split(',');
                if (push.Full && firstState)
                    Requests.Reset();
                if (push.Full && push.Parts.Count == 0)
                {
                    PcSession.Notice = Features.NoServer;
                    SettingsValues.HideWarExhaustion();
                    return true;
                }
                if (CheckNumber(Read(link)) == push.Check)
                    return true;
                if (push.Full)
                    ModLog.Write("This PC's Diplomacy still differs from the server's.");
                return false;
            }
            catch (Exception e)
            {
                // Grey buttons until the next full one.
                Features.On = null;
                ModLog.Write("What the server sent of Diplomacy could not be used: " + e);
                return false;
            }
        }

        // The parts are text with one thing a line and a | between its fields. The last field has the rest when there are more.
        internal static IEnumerable<string[]> Lines(string text, int mostFields = int.MaxValue) =>
            text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(new[] { '|' }, mostFields));

        internal static string Stamp(object time) => ((long)((CampaignTime)time).ToMilliseconds).ToString(CultureInfo.InvariantCulture);

        internal static CampaignTime Time(string stamp) => CampaignTime.Milliseconds(long.Parse(stamp, CultureInfo.InvariantCulture));

        private static Dictionary<string, string> Read(ICoopLink link) =>
            Parts.Select(part => new KeyValuePair<string, string>(part.Name, part.Read(link))).Concat(Wars.Read(link)).ToDictionary(part => part.Key, part => part.Value);

        // string.GetHashCode differs between the server's .NET and the game's.
        private static int CheckNumber(Dictionary<string, string> parts)
        {
            var all = string.Join("\n\n", parts.OrderBy(part => part.Key, StringComparer.Ordinal).Select(part => part.Key + "\n" + part.Value));
            return all.Aggregate(17, (sum, letter) => unchecked(sum * 31 + letter));
        }
    }
}
