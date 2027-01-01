using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace DiplomacyCoopCompat
{
    // Rebel factions and civil wars. The server keeps Diplomacy's list and starts and ends the wars; every PC gets the list as text,
    // one line each, and shows the news about it. Kingdoms, clans that change sides, wars and colours reach the PCs through Coop.
    internal static class Factions
    {
        private const string Folder = "Diplomacy.CivilWar.", Manager = Folder + "RebelFactionManager", Faction = Folder + "Factions.RebelFaction";
        private const string CreateRules = Folder + "Actions.CreateFactionAction", JoinRules = Folder + "Actions.JoinFactionAction",
            Start = Folder + "Actions.StartRebellionAction";
        private const int LongestName = 100;
        private const string NotAMember = "Only the leader of a clan in a kingdom can do this.", Gone = "This faction is gone.",
            NotTheLeader = "Only the clan that leads this faction can do this.", TooLate = "The rebellion has already begun.",
            InBattle = "A player of this faction is in a battle. Try again after it.", BadName = "A faction can't have this name.";

        internal static readonly string[] Needed = new[] { "Instance", "RebelFactions", "DeadRebelKingdoms", "LastCivilWar" }.Select(name => Manager + "." + name)
            .Concat(new[] { "_participatingClans", "SponsorClan", "ParentKingdom", "RebelKingdom", "AtWar", "DateStarted", "Name", "OriginalFiefOwners", "RebelDemandType",
                "FactionStrength", "LoyalistStrength", "DemandDescription", "GetPlayerParticipationText" }.Select(name => Faction + "." + name)).ToArray();

        internal static readonly string[] CreateNeeds = { CreateRules + ".CanApply", CreateRules + ".Apply", Faction + ".Rename" },
            JoinNeeds = { JoinRules + ".CanApply", Faction + ".AddClan" }, LeaveNeeds = { Faction + ".RemoveClan" }, RenameNeeds = { Faction + ".Rename" },
            StartNeeds = { Start + ".Apply" }, GiveInNeeds = { Faction + ".EnforceSuccess" };

        // The three kinds of lines.
        private const string FactionLine = "Faction", DeadLine = "Dead", LastLine = "Last";

        // On a player's PC: what the server sent, both strengths it counted for each faction, and Diplomacy's window.
        private static string _got = "";
        private static readonly Dictionary<object, (float Rebels, float Loyalists)> Strengths = new Dictionary<object, (float, float)>();
        private static WeakReference _window;

        // How a kingdom's last civil war ended, and when.
        private static readonly Dictionary<Kingdom, (string When, bool RebelsWon)> Endings = new Dictionary<Kingdom, (string, bool)>();

        internal static string Read(ICoopLink link) => CoopSession.OnServer ? List(link) : _got;

        private static string List(ICoopLink link)
        {
            string Id(object thing) => thing != null && link.TryGetId(thing, out var id) ? id : "";
            string Whole(object faction, string number) => ((long)Math.Round((float)DiplomacyMod.Get(faction, number))).ToString(CultureInfo.InvariantCulture);
            // FactionFrom reads it.
            string Line(object faction) => string.Join("|", FactionLine, Id(Parent(faction)), Demand(faction).ToString(CultureInfo.InvariantCulture),
                Id(Sponsor(faction)), Id(Rebels(faction)), AtWar(faction) ? "1" : "0", SharedState.Stamp(DiplomacyMod.Get(faction, "DateStarted")),
                Whole(faction, "FactionStrength"), Whole(faction, "LoyalistStrength"), string.Join(",", Clans(faction).Select(Id)), Name(faction).Replace("\n", " "));
            string Ending(Kingdom kingdom, string when)
            {
                if (!Endings.TryGetValue(kingdom, out var ending) || ending.When != when)
                    return "";
                return ending.RebelsWon ? "1" : "0";
            }
            var last = Last();
            var lines = All().Select(Line).Concat(Dead().Cast<Kingdom>().Select(kingdom => DeadLine + "|" + Id(kingdom))).ToList();
            foreach (var kingdom in last.Keys.Cast<Kingdom>())
            {
                var when = SharedState.Stamp(last[kingdom]);
                lines.Add(string.Join("|", LastLine, Id(kingdom), when, Ending(kingdom, when)));
            }
            return string.Join("\n", lines.OrderBy(line => line, StringComparer.Ordinal));
        }

        // Looks up ids and remembers whether this PC had all of them. An empty id is nothing, not something missing.
        private sealed class Names
        {
            private readonly ICoopLink _link;
            internal bool AllKnown = true;

            internal Names(ICoopLink link) => _link = link;

            internal T Get<T>(string id) where T : class
            {
                if (_link.TryGet<T>(id, out var thing))
                    return thing;
                AllKnown &= id.Length == 0;
                return null;
            }
        }

        // Replaces this PC's factions with the server's. With tell, the player reads what is new.
        internal static void Write(string text, ICoopLink link, bool tell)
        {
            var names = new Names(link);
            var before = All();
            IDictionary factions = Lists(), last = Last();
            factions.Clear();
            Dead().Clear();
            last.Clear();
            Strengths.Clear();
            Endings.Clear();
            // A name can have the mark between the fields in it, and it is the last of a faction's 11.
            foreach (var parts in SharedState.Lines(text, 11))
            {
                var kingdom = names.Get<Kingdom>(parts[1]);
                if (kingdom == null)
                    continue;
                if (parts[0] == DeadLine)
                    Dead().Add(kingdom);
                else if (parts[0] == LastLine)
                    SetEnding(last, kingdom, when: parts[2], rebelsWon: parts[3]);
                else if (FactionFrom(parts, kingdom, names) is object faction)
                {
                    if (!factions.Contains(kingdom))
                        factions[kingdom] = Activator.CreateInstance(factions.GetType().GetGenericArguments()[1]);
                    ((IList)factions[kingdom]).Add(faction);
                }
            }
            // With a clan or kingdom this PC doesn't know yet the check number is off, and it asks again.
            _got = names.AllKnown ? text : "";
            if (tell)
                Tell(before, All());
        }

        // Empty when a vote for another ruler ended the war.
        private static void SetEnding(IDictionary last, Kingdom kingdom, string when, string rebelsWon)
        {
            last[kingdom] = SharedState.Time(when);
            if (rebelsWon.Length > 0)
                Endings[kingdom] = (when, rebelsWon == "1");
        }

        // Null when this PC doesn't know the clan that leads it.
        private static object FactionFrom(string[] parts, Kingdom kingdom, Names names)
        {
            string demand = parts[2], leader = parts[3], rebels = parts[4], atWar = parts[5], started = parts[6], strength = parts[7], loyalists = parts[8],
                clans = parts[9], name = parts[10];
            var sponsor = names.Get<Clan>(leader);
            if (sponsor == null)
                return null;
            // Its constructor would make up a name and look at where the clan is now.
#if NET8_0_OR_GREATER
            var faction = RuntimeHelpers.GetUninitializedObject(Class(int.Parse(demand, CultureInfo.InvariantCulture)));
#else
            var faction = FormatterServices.GetUninitializedObject(Class(int.Parse(demand, CultureInfo.InvariantCulture)));
#endif
            void Set(string property, object value) => DiplomacyMod.Find(Faction).GetProperty(property, DiplomacyMod.Any).SetValue(faction, value);
            Set("ParentKingdom", kingdom);
            Set("SponsorClan", sponsor);
            Set("RebelKingdom", names.Get<Kingdom>(rebels));
            Set("AtWar", atWar == "1");
            Set("DateStarted", SharedState.Time(started));
            Set("Name", new TextObject("{=!}" + name));
            Set("OriginalFiefOwners", new Dictionary<Town, Clan>());
            var members = clans.Split(',').Select(names.Get<Clan>).Where(clan => clan != null).ToList();
            Members.SetValue(faction, members);
            Strengths[faction] = (long.Parse(strength, CultureInfo.InvariantCulture), long.Parse(loyalists, CultureInfo.InvariantCulture));
            return faction;
        }

        // Diplomacy's window, when it is open, shows the new list.
        internal static void RefreshWindow() => ModLog.Guard("the factions window could not be refreshed", () => (_window?.Target as ViewModel)?.RefreshValues());

        private static void Tell(List<object> before, List<object> after)
        {
            foreach (var faction in after)
                TellOfNew(faction, before.FirstOrDefault(old => Same(old, faction)));
            foreach (var faction in before.Where(faction => AtWar(faction) && !after.Any(other => Same(faction, other))))
                TellOfEnd(faction);
        }

        // Each part makes new objects, so by what a faction never changes.
        private static bool Same(object one, object other) =>
            Parent(one) == Parent(other) && Demand(one) == Demand(other) && Equals(DiplomacyMod.Get(one, "DateStarted"), DiplomacyMod.Get(other, "DateStarted"));

        private static void Say(string title, string text) => Questions.Received(new Question { Title = title, Text = text.TrimEnd() });

        // old is what this PC had of the same faction, or null.
        private static void TellOfNew(object faction, object old)
        {
            var parent = Parent(faction);
            var own = parent == Clan.PlayerClan?.Kingdom;
            if (AtWar(faction) && (old == null || !AtWar(old)))
            {
                Say("Civil War", "A civil war has broken out in " + parent.Name + ". " + Sponsor(faction).Name + " leads the rebels, " + Name(faction) + ". "
                    + DiplomacyMod.Get(faction, "DemandDescription"));
                Redraw(Rebels(faction));
            }
            else if (old == null && own)
                Say("Rebel Faction", Sponsor(faction).Name + " has founded a rebel faction in " + parent.Name + ", " + Name(faction) + ". "
                    + DiplomacyMod.Get(faction, "DemandDescription"));
            else if (old != null && own)
                foreach (var clan in Clans(faction).Except(Clans(old)).Where(clan => clan != Clan.PlayerClan))
                    InformationManager.DisplayMessage(new InformationMessage(clan.Name + " has joined " + Name(faction) + "."));
        }

        private static void TellOfEnd(object faction)
        {
            Kingdom parent = Parent(faction), rebels = Rebels(faction);
            if (Endings.TryGetValue(parent, out var ending))
                Say("Civil War", Outcome(faction, ending.RebelsWon) + " " + DiplomacyMod.CallOn(faction, "GetPlayerParticipationText", ending.RebelsWon));
            else
                Say("Civil War", "The civil war in " + parent.Name + " is over.");
            if (rebels?.IsEliminated == false)
                Redraw(rebels);
        }

        private static string Outcome(object faction, bool rebelsWon)
        {
            Kingdom parent = Parent(faction), rebels = Rebels(faction);
            if (!rebelsWon)
                return parent.Name + " has crushed the rebellion of " + Name(faction) + ".";
            if (!WantTheThrone(faction) && rebels != null)
                return parent.Name + " has lost its civil war. " + rebels.Name + " is now a kingdom of its own.";
            return parent.Name + " has lost its civil war to " + Name(faction) + ", and its ruler gives up the throne.";
        }

        // Coop sends a kingdom's new colours, but the parties and towns already on the map keep the old ones.
        private static void Redraw(Kingdom kingdom)
        {
            if (kingdom == null)
                return;
            foreach (var party in MobileParty.All.Where(party => party.Party?.Owner?.Clan?.Kingdom == kingdom))
                party.Party.SetVisualAsDirty();
            foreach (var settlement in kingdom.Settlements)
                settlement.Party?.SetVisualAsDirty();
        }

        internal static void Showing(object window) => _window = new WeakReference(window);

        // The strengths of a faction this PC got from the server. Coop doesn't send how strong a clan is.
        internal static bool Counted(object faction, out (float Rebels, float Loyalists) strengths) => Strengths.TryGetValue(faction, out strengths);

        // On the server, right after Diplomacy ended a civil war.
        internal static void Ended(object faction, bool rebelsWon) => Endings[Parent(faction)] = (SharedState.Stamp(CampaignTime.Now), rebelsWon);

        // A new campaign in this process: nothing from the last one.
        internal static void Forget() => Endings.Clear();

        // The faction a leading clan and a demand name. Null when there is none.
        internal static object FactionFor(Clan sponsor, int demand) =>
            sponsor == null ? null : All().FirstOrDefault(faction => Sponsor(faction) == sponsor && Demand(faction) == demand);

        internal static object FactionFor(ICoopLink link, string sponsorClanId, int demand) =>
            link != null && link.TryGet<Clan>(sponsorClanId, out var sponsor) ? FactionFor(sponsor, demand) : null;

        internal static Clan SponsorOf(object faction) => Sponsor(faction);

        internal static int DemandOf(object faction) => Demand(faction);

        internal static bool Contains(object faction) => faction != null && All().Contains(faction);

        internal static List<object> Every() => All();

        // What a player's request says about a faction. A clan leads at most one of each kind.
        internal static bool Ask(string kind, object faction, string name = null, string done = null) =>
            Requests.Ask(kind, Sponsor(faction), amount: Demand(faction), name: name, done: done);

        internal static string Create(Request request, ICoopLink link, Hero player)
        {
            var clan = player.Clan;
            if (clan?.Kingdom == null || clan.Leader != player)
                return NotAMember;
            var kind = Class(request.Amount);
            if (kind == null || !Allowed(request.Name))
                return BadName;
            var reason = Refusal(CreateRules, clan, Enum.ToObject(Demands, request.Amount));
            if (reason != null)
                return reason;
            var faction = Activator.CreateInstance(kind, clan);
            DiplomacyMod.CallOn(faction, "Rename", new TextObject("{=!}" + request.Name));
            DiplomacyMod.Call(CreateRules, "Apply", faction);
            return All().Contains(faction) ? null : "The faction could not be founded.";
        }

        internal static string Join(Request request, ICoopLink link, Hero player) => With(request, link, player, false, faction =>
        {
            var reason = Refusal(JoinRules, player.Clan, faction);
            if (reason == null)
                DiplomacyMod.CallOn(faction, "AddClan", player.Clan);
            return reason;
        });

        internal static string Leave(Request request, ICoopLink link, Hero player) => With(request, link, player, false, faction =>
        {
            if (!Clans(faction).Contains(player.Clan))
                return "Your clan is not in this faction.";
            DiplomacyMod.CallOn(faction, "RemoveClan", player.Clan);
            return null;
        });

        internal static string Rename(Request request, ICoopLink link, Hero player) => With(request, link, player, true, faction =>
        {
            if (!Allowed(request.Name))
                return BadName;
            DiplomacyMod.CallOn(faction, "Rename", new TextObject("{=!}" + request.Name));
            return null;
        });

        internal static string Rebel(Request request, ICoopLink link, Hero player) => With(request, link, player, true, faction =>
        {
            // Only Diplomacy's button looks at the strengths.
            if (Math.Round((float)DiplomacyMod.Get(faction, "FactionStrength")) <= Math.Round((float)DiplomacyMod.Get(faction, "LoyalistStrength")))
                return "Your faction is not strong enough yet.";
            if (PlayerInBattle(faction, link))
                return InBattle;
            DiplomacyMod.Call(Start, "Apply", faction);
            return AtWar(faction) ? null : "The rebellion could not begin.";
        });

        // The ruler gives the rebels what they fight for. Their clans come back first, so they vote on the new ruler too.
        internal static string GiveIn(Request request, ICoopLink link, Hero player)
        {
            var kingdom = player.Clan?.Kingdom;
            if (!Requests.IsRuler(player))
                return Requests.NotTheRuler;
            var faction = ForTheThrone(kingdom);
            if (faction == null)
                return "No rebels fight for your throne.";
            if (PlayerInBattle(faction, link))
                return InBattle;
            DiplomacyMod.CallOn(faction, "EnforceSuccess");
            return ForTheThrone(kingdom) == null ? null : "The war could not be ended.";
        }

        // The rebels at war with this kingdom who want another ruler.
        internal static object ForTheThrone(Kingdom kingdom) =>
            All().FirstOrDefault(faction => Parent(faction) == kingdom && AtWar(faction) && WantTheThrone(faction));

        private static bool WantTheThrone(object faction) => faction.GetType() == DiplomacyMod.Find(Folder + "Factions.AbdicationFaction");

        // A clan can't change sides in the middle of its battle. Diplomacy starts a rebellion of AI clans on another day then.
        internal static bool PlayerInBattle(object faction, ICoopLink link) =>
            link != null && Clans(faction).Any(clan => clan != null &&
                ((link.IsPlayer(clan) && clan.Leader?.PartyBelongedTo?.MapEvent != null)
                 || (clan.Heroes ?? Enumerable.Empty<Hero>()).Any(hero => hero != null && link.IsPlayer(hero) && hero.PartyBelongedTo?.MapEvent != null)));

        // A peace between a kingdom and its rebels ends their war, so the rebels' clans change sides.
        internal static bool RebelInBattle(Kingdom one, Kingdom other, ICoopLink link) => All().Any(faction => AtWar(faction)
            && ((Parent(faction) == one && Rebels(faction) == other) || (Parent(faction) == other && Rebels(faction) == one)) && PlayerInBattle(faction, link));

        // The faction a request is about, before its war. With leads, only for the clan that leads it.
        private static string With(Request request, ICoopLink link, Hero player, bool leads, Func<object, string> act)
        {
            if (player.Clan?.Kingdom == null || player.Clan.Leader != player)
                return NotAMember;
            if (!link.TryGet<Clan>(request.TargetId, out var sponsor))
                return Gone;
            var faction = All().FirstOrDefault(one => Sponsor(one) == sponsor && Demand(one) == request.Amount);
            if (faction == null)
                return Gone;
            if (AtWar(faction))
                return TooLate;
            if (leads && sponsor != player.Clan)
                return NotTheLeader;
            return act(faction);
        }

        // Diplomacy's own window has checked it already. This is only for what would break a line or the text on the other PCs.
        private static bool Allowed(string name) =>
            !string.IsNullOrWhiteSpace(name) && name.Length <= LongestName && !name.Any(letter => char.IsControl(letter) || "{}<>|".IndexOf(letter) >= 0);

        // The first of Diplomacy's own rules that says no.
        private static string Refusal(string rules, params object[] arguments)
        {
            var rule = DiplomacyMod.Find(rules).GetMethods(DiplomacyMod.Any).Single(method => method.Name == "CanApply" && method.GetParameters().Length == 2);
            return ((IEnumerable)rule.Invoke(null, arguments)).Cast<object>().FirstOrDefault()?.ToString();
        }

        // The enum of what a faction can want.
        private static Type Demands => DiplomacyMod.Find(Faction).GetProperty("RebelDemandType", DiplomacyMod.Any).PropertyType;

        // Null for a demand this Diplomacy doesn't have.
        private static Type Class(int demand) => Enum.GetName(Demands, demand) is string name ? DiplomacyMod.Find(Folder + "Factions." + name + "Faction") : null;

        private static List<object> All() => Lists().Values.Cast<IEnumerable>().SelectMany(list => list.Cast<object>()).ToList();

        private static object Instance => DiplomacyMod.Get(DiplomacyMod.Find(Manager), null, "Instance");

        private static IDictionary Lists() => (IDictionary)DiplomacyMod.Get(Instance, "RebelFactions");

        private static IList Dead() => (IList)DiplomacyMod.Get(Instance, "DeadRebelKingdoms");

        private static IDictionary Last() => (IDictionary)DiplomacyMod.Get(Instance, "LastCivilWar");

        private static Kingdom Parent(object faction) => (Kingdom)DiplomacyMod.Get(faction, "ParentKingdom");

        private static Kingdom Rebels(object faction) => (Kingdom)DiplomacyMod.Get(faction, "RebelKingdom");

        private static Clan Sponsor(object faction) => (Clan)DiplomacyMod.Get(faction, "SponsorClan");

        private static bool AtWar(object faction) => (bool)DiplomacyMod.Get(faction, "AtWar");

        internal static string Name(object faction) => DiplomacyMod.Get(faction, "Name").ToString();

        private static int Demand(object faction) => Convert.ToInt32(DiplomacyMod.Get(faction, "RebelDemandType"), CultureInfo.InvariantCulture);

        private static FieldInfo Members => DiplomacyMod.Find(Faction).GetField("_participatingClans", DiplomacyMod.Any);

        // A copy: Diplomacy changes the list itself.
        private static List<Clan> Clans(object faction) => ((IEnumerable)Members.GetValue(faction)).Cast<Clan>().ToList();
    }
}
