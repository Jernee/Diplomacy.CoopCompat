using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace DiplomacyCoopCompat
{
    // One click on a Diplomacy button. Who clicked is not in it: the server knows that from the connection.
    internal sealed class Request
    {
        // Target is a kingdom, a clan, or the fief to keep.
        // For a rebel faction Target is the clan that leads it, Amount is what it demands, and Name is its name.
        // For recruiting a clan into a faction, OtherId is that clan.
        internal string Kind, TargetId, SettlementId, Name, OtherId;
        internal int Amount;
        // The connection it came from, set on the server.
        internal object Who;
        // Matches the answer to this ask; 0 for a question reply.
        internal int Id;
    }

    // A Diplomacy button on a player's PC asks the server, which checks everything again and answers once.
    internal static class Requests
    {
        internal const string DeclareWar = "DeclareWar", MakePeace = "MakePeace", FormPact = "FormPact", BreakAlliance = "BreakAlliance",
            GrantFief = "GrantFief", DonateGold = "DonateGold", ReturnFief = "ReturnFief", KeepFief = "KeepFief",
            CreateFaction = "CreateFaction", JoinFaction = "JoinFaction", LeaveFaction = "LeaveFaction", RenameFaction = "RenameFaction",
            StartRebellion = "StartRebellion", GiveIn = "GiveIn", SendMessenger = "SendMessenger";
        internal const string NotTheRuler = "Only the ruler of your kingdom can do this.";
        internal const string PeaceWithAPlayer = "A player rules this kingdom. Use the game's own Propose button.";
        internal const string Busy = "The server is still busy with your last click.";
        internal const string NotSent = "The server could not be asked. Try again in a moment.";
        internal const string Failed = "The server could not do this. Its log says why.";
        private const string KingdomGone = "This kingdom is gone.", ClanGone = "This clan is not in your kingdom.";

        private const string WarRules = "Diplomacy.DiplomaticAction.WarPeace.DeclareWarConditions", PeaceRules = "Diplomacy.DiplomaticAction.WarPeace.MakePeaceConditions",
            PactRules = "Diplomacy.DiplomaticAction.NonAggressionPact.NonAggressionPactConditions", Costs = "Diplomacy.Costs.DiplomacyCostCalculator",
            Peace = "Diplomacy.DiplomaticAction.WarPeace.KingdomPeaceAction", Pact = "Diplomacy.DiplomaticAction.NonAggressionPact.FormNonAggressionPactAction",
            Agreements = "Diplomacy.DiplomaticAction.DiplomaticAgreementManager", Fief = "Diplomacy.Actions.GrantFiefAction", Gold = "Diplomacy.ViewModel.DonateGoldVM",
            Return = "Diplomacy.Actions.ReturnFiefAction", Traits = "Diplomacy.Character.PlayerCharacterTraitEventExperience";

        // Each button with what it uses of Diplomacy: without one of those names only this button is off.
        private static readonly Dictionary<string, (Func<Request, ICoopLink, Hero, string> Do, string[] Needed)> Buttons =
            new Dictionary<string, (Func<Request, ICoopLink, Hero, string>, string[])>
        {
            [DeclareWar] = (ForTheKingdom(War), new[]
            {
                WarRules + ".Instance", WarRules + ".CanApplyExceptions", Costs + ".DetermineCostForDeclaringWar", "Diplomacy.Costs.InfluenceCost.ApplyCost",
            }),
            [MakePeace] = (ForTheKingdom(EndWar), new[] { PeaceRules + ".Instance", PeaceRules + ".CanApplyExceptions", Peace + ".ApplyPeace" }),
            [FormPact] = (ForTheKingdom(MakePact), new[] { PactRules + ".Instance", PactRules + ".CanApplyExceptions", Pact + ".Apply", Agreements + ".HasNonAggressionPact" }),
            [BreakAlliance] = (ForTheKingdom(EndAlliance), new string[0]),
            [GrantFief] = (GiveFief, new[] { Fief + ".CanGrantFief", Fief + ".Apply" }),
            [DonateGold] = (GiveGold, new[] { Gold + ".IntValue", Gold + ".ExecutePropose" }),
            [ReturnFief] = (GiveBack, new[] { Return + ".CanReturnFief", Return + ".Apply" }),
            [KeepFief] = (Claim, new[] { Traits + ".FiefClaimed", Traits + ".Apply" }),
            [CreateFaction] = (Factions.Create, Factions.CreateNeeds),
            [JoinFaction] = (Factions.Join, Factions.JoinNeeds),
            [LeaveFaction] = (Factions.Leave, Factions.LeaveNeeds),
            [RenameFaction] = (Factions.Rename, Factions.RenameNeeds),
            [StartRebellion] = (Factions.Rebel, Factions.StartNeeds),
            [GiveIn] = (Factions.GiveIn, Factions.GiveInNeeds),
            [SendMessenger] = (Messengers.Send, Messengers.SendNeeds),
        };

        // For the answer to this player's last click.
        internal static bool Waiting { get; private set; }

        private static string _done;
        private static int _nextId, _waitingId, _unanswered;
        private static DateTime _waitUntil;

        private const int SecondsToAnswer = 30;
        internal const string NoAnswerInTime = "The server has not answered yet. Check whether it worked before you try again.";

        // The server makes a pact for a player who asked for it. Any other pact with a player's kingdom is stopped.
        internal static bool MakingPact { get; private set; }

        // The features the server runs, as it tells the players.
        internal static string On => string.Join(",", Buttons.Keys.Where(Runs));

        private static bool Knows(string kind) => kind != null && (Buttons.ContainsKey(kind) || Recruitment.Handles(kind));

        private static bool Runs(string kind) => Buttons.ContainsKey(kind) && LoaderRules.Missing(Buttons[kind].Needed, DiplomacyMod.Find).Count == 0;

        // On the server, with whatever a player's PC sent. A click always gets one answer, or that player's buttons would stay busy. An answer
        // to the server's own question only gets a word when it didn't count: a click on a button may still wait for its own.
        internal static void Handle(Request request, ICoopLink link)
        {
            var reason = TryDo(request, link);
            // Before the answer, so the page the player looks at already has it.
            if (reason == null)
                ModLog.Guard("the players did not get Diplomacy's changes", () => SharedState.SendChanges(link));
            if (request.Kind != Questions.Answer)
                link.Answer(request.Who, reason, request.Id);
            else if (reason != null)
                link.Tell(request.Who, reason);
        }

        private static string TryDo(Request request, ICoopLink link)
        {
            Hero player = null;
            try
            {
                using (var asPlayer = link.ActAs(request.Who, out player))
                {
                    if (asPlayer == null)
                    {
                        ModLog.Write("WARNING: a request came from someone who is no player and could not be handled.");
                        return Failed;
                    }
                    var reason = Do(request, link, player);
                    ModLog.Write(player.Name + " asked for " + Named(request.Kind) + ": " + (reason ?? "done."));
                    return reason;
                }
            }
            catch (Exception e)
            {
                ModLog.Write("WARNING: a player's request failed (" + (player?.Name?.ToString() ?? "unknown player") + "): " + e);
                return Failed;
            }
        }

        // For the log, which never repeats a word that came from outside.
        private static string Named(string kind)
        {
            if (kind == Questions.Answer)
                return "an answer to be counted";
            return Knows(kind) ? kind : "something this version doesn't know";
        }

        // With the player as Diplomacy's own main hero. Null when it was done, otherwise why not.
        internal static string Do(Request request, ICoopLink link, Hero player)
        {
            if (request.Kind == Questions.Answer)
                return Messengers.Owns(request.TargetId) ? Messengers.Answered(request, link, player) : Questions.Answered(request, player);
            if (Recruitment.Handles(request.Kind))
                return Recruitment.Do(request, link, player);
            return Runs(request.Kind) ? Buttons[request.Kind].Do(request, link, player) : Features.ServerOff;
        }

        // Not CoopLink.MayBePlayer, for which everyone is a player until the server's first hour: the click itself came from one of Coop's players.
        private static bool RuledByAPlayer(Kingdom kingdom, ICoopLink link) => kingdom.Leader != null && link.IsPlayer(kingdom.Leader);

        internal static bool IsRuler(Hero player) => player.Clan?.Kingdom != null && player.Clan.Kingdom.RulingClan == player.Clan && player.Clan.Leader == player;

        private static Func<Request, ICoopLink, Hero, string> ForTheKingdom(Func<Kingdom, Kingdom, ICoopLink, string> act) => (request, link, player) =>
        {
            if (!IsRuler(player))
                return NotTheRuler;
            if (!link.TryGet<Kingdom>(request.TargetId, out var other) || other == player.Clan.Kingdom)
                return KingdomGone;
            return act(player.Clan.Kingdom, other, link);
        };

        private static string War(Kingdom own, Kingdom other, ICoopLink link)
        {
            var reason = Refusal(WarRules, own, other);
            if (reason != null)
                return reason;
            var cost = DiplomacyMod.Call(Costs, "DetermineCostForDeclaringWar", own, true);
            DeclareWarAction.ApplyByKingdomDecision(own, other);
            if (!own.IsAtWarWith(other))
                return "The war could not be declared.";
            DiplomacyMod.CallOn(cost, "ApplyCost");
            return null;
        }

        private static string EndWar(Kingdom own, Kingdom other, ICoopLink link)
        {
            if (!own.IsAtWarWith(other))
                return "Your kingdom is not at war with this one.";
            if (RuledByAPlayer(other, link))
                return PeaceWithAPlayer;
            var reason = Refusal(PeaceRules, own, other);
            if (reason != null)
                return reason;
            // The tribute Diplomacy works out, the ruler pays, no question, and all of the costs: what its own button gives.
            DiplomacyMod.Call(Peace, "ApplyPeace", own, other, null, true, true, false);
            return own.IsAtWarWith(other) ? "The peace could not be made." : null;
        }

        private static string MakePact(Kingdom own, Kingdom other, ICoopLink link)
        {
            var reason = Refusal(PactRules, own, other);
            if (reason != null)
                return reason;
            if (!RuledByAPlayer(other, link))
                return FormPactNow(own, other, true);
            if (!OfferPact(own, other, link))
                return "The ruler of " + other.Name + " is not in the game now.";
            return other.Name + " got your offer. You hear from them if their ruler answers it.";
        }

        // The other ruler, a player, decides. False when they are not in the game.
        internal static bool OfferPact(Kingdom from, Kingdom to, ICoopLink link)
        {
            string Yes()
            {
                var reason = Refusal(PactRules, from, to, false) ?? FormPactNow(from, to, false);
                // Often about the one who asked: they pay.
                var failed = reason == null ? null : "The pact between " + from.Name + " and " + to.Name + " could not be made: " + reason;
                TellWhoAsked(from, failed ?? to.Name + " accepted your pact.", link);
                return failed;
            }
            void No() => TellWhoAsked(from, to.Name + " turned down your pact.", link);
            return Questions.Ask(link, Questions.PactOffer, from, to, "Non-Aggression Pact", from.Name + " offers your kingdom a non-aggression pact.", Yes, No);
        }

        private static void TellWhoAsked(Kingdom from, string answer, ICoopLink link)
        {
            if (RuledByAPlayer(from, link))
                link.Send(from.Leader, new Question { Title = "Non-Aggression Pact", Text = answer });
        }

        // Without thePlayerPays, who may be the one who said yes, the ruler of the kingdom that asked pays.
        private static string FormPactNow(Kingdom own, Kingdom other, bool thePlayerPays)
        {
            MakingPact = true;
            try { DiplomacyMod.Call(Pact, "Apply", own, other, thePlayerPays, false, null, false); }
            finally { MakingPact = false; }
            return (bool)DiplomacyMod.Call(Agreements, "HasNonAggressionPact", own, other, null) ? null : "The pact could not be made.";
        }

        // Diplomacy asks nobody and takes nothing for it. In co-op a member of the kingdom has the button too.
        private static string EndAlliance(Kingdom own, Kingdom other, ICoopLink link)
        {
            if (!own.IsAllyWith(other))
                return "Your kingdom has no alliance with this one.";
            Campaign.Current.GetCampaignBehavior<IAllianceCampaignBehavior>().EndAlliance(own, other);
            return own.IsAllyWith(other) ? "The alliance could not be ended." : null;
        }

        private static string GiveFief(Request request, ICoopLink link, Hero player)
        {
            if (!IsRuler(player))
                return NotTheRuler;
            if (!link.TryGet<Clan>(request.TargetId, out var clan) || clan.Kingdom != player.Clan.Kingdom)
                return ClanGone;
            // Diplomacy only offers the right ones, so it doesn't look at the fief again.
            if (!link.TryGet<Settlement>(request.SettlementId, out var fief) || !fief.IsFortification || fief.OwnerClan != player.Clan || fief.Town == null || fief.Town.IsOwnerUnassigned)
                return "You can't give this fief away.";
            var answer = new object[] { clan, null };
            if (!(bool)DiplomacyMod.Call(Fief, "CanGrantFief", answer))
                return (string)answer[1];
            DiplomacyMod.Call(Fief, "Apply", fief, clan);
            return fief.OwnerClan == clan ? null : "The fief could not be given.";
        }

        // Their own gold, so every player may do this, not only the ruler.
        private static string GiveGold(Request request, ICoopLink link, Hero player)
        {
            if (player.Clan?.Kingdom == null || !link.TryGet<Clan>(request.TargetId, out var clan) || clan.Kingdom != player.Clan.Kingdom)
                return ClanGone;
            if (request.Amount <= 0 || request.Amount > player.Gold)
                return "You don't have that much gold.";
            // Diplomacy's own window, never shown, works out the relation and the traits.
            var window = Activator.CreateInstance(DiplomacyMod.Find(Gold), clan, (Action)(() => { }));
            window.GetType().GetProperty("IntValue", DiplomacyMod.Any).SetValue(window, request.Amount);
            DiplomacyMod.CallOn(window, "ExecutePropose");
            return null;
        }

        // Diplomacy asks the other ruler nothing, so a player's kingdom may get a fief back too.
        private static string GiveBack(Request request, ICoopLink link, Hero player)
        {
            if (!link.TryGet<Kingdom>(request.TargetId, out var kingdom))
                return KingdomGone;
            if (!link.TryGet<Settlement>(request.SettlementId, out var fief) || !fief.IsFortification || fief.Town == null || fief.Town.IsOwnerUnassigned)
                return "You can't return this fief.";
            var answer = new object[] { fief, kingdom, null };
            if (!(bool)DiplomacyMod.Call(Return, "CanReturnFief", answer))
                return (string)answer[2];
            DiplomacyMod.Call(Return, "Apply", fief, kingdom);
            return fief.OwnerClan?.Kingdom == kingdom ? null : "The fief could not be returned.";
        }

        // The right of whoever took a town or castle to keep it, until the kingdom has voted or someone else attacks it.
        private static string Claim(Request request, ICoopLink link, Hero player)
        {
            if (!(bool)DiplomacyMod.Get(DiplomacyMod.Settings, SettingsValues.KeepFief))
                return Features.ServerOff;
            var clan = player.Clan;
            if (!link.TryGet<Settlement>(request.TargetId, out var fief) || fief.Town?.IsOwnerUnassigned != true || fief.LastAttackerParty == null
                || fief.LastAttackerParty.LeaderHero != player || clan?.Kingdom == null || clan.IsUnderMercenaryService || fief.OwnerClan?.Kingdom != clan.Kingdom)
                return "You can't claim this fief any more.";
            // It also ends the kingdom's vote on the fief.
            ChangeOwnerOfSettlementAction.ApplyByDefault(player, fief);
            DiplomacyMod.CallOn(DiplomacyMod.Find(Traits).GetField("FiefClaimed", DiplomacyMod.Any).GetValue(null), "Apply");
            return fief.OwnerClan == clan ? null : "The fief could not be claimed.";
        }

        // The first rule of Diplomacy's own that says no.
        private static string Refusal(string rules, Kingdom own, Kingdom other, bool thePlayerPays = true)
        {
            var type = DiplomacyMod.Find(rules);
            var reasons = type.GetMethod("CanApplyExceptions", DiplomacyMod.Any, null, new[] { typeof(Kingdom), typeof(Kingdom), typeof(bool), typeof(bool) }, null)
                .Invoke(DiplomacyMod.Get(type, null, "Instance"), new object[] { own, other, thePlayerPays, false });
            return ((IEnumerable)reasons).Cast<object>().FirstOrDefault()?.ToString();
        }

        // On the player's PC. A second click waits for the answer to the first. done is what the player reads when it worked,
        // for what the game itself says nothing about. False when the server was not asked. other is a second thing the ask is about, such as a clan.
        internal static bool Ask(string kind, object target, Settlement fief = null, int amount = 0, string done = null, string name = null, object other = null)
        {
            if (Waiting)
            {
                InformationManager.DisplayMessage(new InformationMessage(Busy));
                return false;
            }
            var link = CoopLink.Current;
            string id = null, settlement = null, otherId = null;
            if (link == null || !link.TryGetId(target, out id) || (fief != null && !link.TryGetId(fief, out settlement))
                || (other != null && !link.TryGetId(other, out otherId)))
            {
                ModLog.Write("WARNING: the server was not asked for " + kind + ": " + (link == null ? "there is no Coop session." : "Coop has no id for what it is about."));
                InformationManager.DisplayMessage(new InformationMessage(NotSent));
                return false;
            }
            (Waiting, _done, _waitingId, _waitUntil) = (true, done, ++_nextId, DateTime.UtcNow.AddSeconds(SecondsToAnswer));
            try
            {
                link.Ask(new Request { Kind = kind, TargetId = id, SettlementId = settlement, Amount = amount, Name = name, OtherId = otherId, Id = _waitingId });
            }
            catch (Exception e)
            {
                Reset();
                ModLog.Write("WARNING: the server could not be asked for " + kind + ": " + e);
                InformationManager.DisplayMessage(new InformationMessage(NotSent));
                return false;
            }
            return true;
        }

        // An ask whose answer says nothing. Its number is none a click gets, so a late answer is not taken for a button's.
        internal static int Unanswered => --_unanswered;

        internal static void Answered(string reason, int id = 0)
        {
            // An answer to an earlier click, or after the wait ran out, is not this click's.
            if (!Waiting || (id != 0 && id != _waitingId))
                return;
            Waiting = false;
            _waitingId = 0;
            if ((reason ?? _done) != null)
                InformationManager.DisplayMessage(new InformationMessage(reason ?? _done));
            if (reason == null)
                RefreshKingdomPage();
            // A refused ask may have followed what this PC showed before the server answered; read the server's list again.
            else if (PcSession.Active)
                ModLog.Guard("the server could not be asked for its state again", () => CoopLink.Current?.AskForState());
        }

        // On a player's PC. A click the server never answered stops looking busy after a while.
        internal static void Expire(DateTime now)
        {
            if (!Waiting || now < _waitUntil)
                return;
            Waiting = false;
            _waitingId = 0;
            InformationManager.DisplayMessage(new InformationMessage(NoAnswerInTime));
        }

        // A new or restored connection: an answer that is still open never comes.
        internal static void Reset() => (Waiting, _waitingId) = (false, 0);

        // By name: this DLL has no reference to the game's UI, which a server lacks.
        private static void RefreshKingdomPage() => ModLog.Guard("the kingdom page could not be refreshed", () =>
        {
            var screen = AccessTools.TypeByName("TaleWorlds.ScreenSystem.ScreenManager")?.GetProperty("TopScreen")?.GetValue(null);
            var page = screen == null ? null : AccessTools.Property(screen.GetType(), "DataSource")?.GetValue(screen);
            foreach (var (tab, refresh) in new[] { ("Diplomacy", "RefreshDiplomacyList"), ("Clan", "RefreshClan") })
            {
                var list = page == null ? null : AccessTools.Property(page.GetType(), tab)?.GetValue(page);
                if (list != null)
                    AccessTools.Method(list.GetType(), refresh)?.Invoke(list, null);
            }
        });
    }
}
