using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace DiplomacyCoopCompat
{
    // A messenger to a lord far away. The server keeps each one with the player who sent it, which Diplomacy's own list has no place for, and tells
    // only that player when it arrives. The talk then opens on their PC, on the map and without the meeting that a lord on the road has.
    internal static class Messengers
    {
        // Starts the id of an arrival. After it come its number and the lord.
        private const string Mark = "Messenger|";
        private const string Rules = "Diplomacy.Messengers.MessengerManager", Costs = "Diplomacy.Costs.DiplomacyCostCalculator";
        // What a player answers to an arrival, besides 0 for no and 1 for yes.
        private const int TalkIsOver = 2;
        // Diplomacy's own chance, for each day on the way.
        private const float DailyAccident = 0.005f;

        internal static readonly string[] SendNeeds =
        {
            Rules + ".CanSendMessengerWithCost", Rules + ".GetHourToArrive", Costs + ".DetermineCostForSendingMessenger", "Diplomacy.Costs.GoldCost.ApplyCost",
        };

        internal static readonly string[] Needed = SendNeeds.Concat(new[]
        {
            Rules + ".IsTargetHeroAvailableNow", Rules + ".IsPlayerHeroAvailable", Rules + ".Accidents",
            "Diplomacy.Settings.EnableMessengerAccidents", "Diplomacy.Settings.MessengerTravelTime",
        }).ToArray();

        private sealed class Trip
        {
            internal readonly int Number = ++_last;
            internal Hero From, To;
            internal CampaignTime Arrives;
        }

        // On the server.
        private static readonly List<Trip> Trips = new List<Trip>();
        private static int _last;

        // On a player's PC: the arrival they said yes to while its talk is open, and the last one they answered.
        private static string _talk, _answered;

        internal static bool Talking => _talk != null;

        internal static bool Owns(string id) => id?.StartsWith(Mark, StringComparison.Ordinal) == true;

        // With the world's save. A world without messengers is saved as if this weren't here.
        internal static void SyncData(IDataStore store)
        {
            if (store.IsLoading)
                Trips.Clear();
            else if (Trips.Count == 0)
                return;
            var from = Trips.Select(trip => trip.From).ToList();
            var to = Trips.Select(trip => trip.To).ToList();
            var arrives = Trips.Select(trip => trip.Arrives).ToList();
            store.SyncData("messengersFrom", ref from);
            store.SyncData("messengersTo", ref to);
            store.SyncData("messengersArrive", ref arrives);
            if (store.IsLoading)
                Trips.AddRange(from.Zip(to, (sender, lord) => (sender, lord)).Zip(arrives, (who, when) => new Trip { From = who.sender, To = who.lord, Arrives = when }));
        }

        // On the server, with the player as Diplomacy's own main hero.
        internal static string Send(Request request, ICoopLink link, Hero player)
        {
            if (!link.TryGet<Hero>(request.TargetId, out var lord))
                return "Nobody knows where to find them.";
            if (link.IsPlayer(lord))
                return "You can't send a messenger to another player.";
            var cost = DiplomacyMod.Call(Costs, "DetermineCostForSendingMessenger", lord);
            // The one of the two that also says why not.
            var check = new[] { lord, cost, null };
            var rule = DiplomacyMod.Find(Rules).GetMethods(DiplomacyMod.Any).Single(m => m.Name == "CanSendMessengerWithCost" && m.GetParameters().Length == check.Length);
            if (!(bool)rule.Invoke(null, check))
                return check[2].ToString();
            // Diplomacy would first put a wanderer nobody has met yet into the world.
            if (!lord.IsActive)
                return "Nobody knows where to find " + lord.Name + ".";
            var mostDays = (int)DiplomacyMod.Get(DiplomacyMod.Settings, "MessengerTravelTime");
            var hours = Math.Min((int)DiplomacyMod.Call(Rules, "GetHourToArrive", lord), CampaignTime.HoursInDay * mostDays);
            DiplomacyMod.CallOn(cost, "ApplyCost");
            // shortcut: the time is fixed when it leaves, so a lord who rides away doesn't make it longer. Diplomacy follows them hour by hour.
            Trips.Add(new Trip { From = player, To = lord, Arrives = CampaignTime.HoursFromNow(hours) });
            return null;
        }

        // Every hour on the server. Whoever is away hears of it when they are back.
        internal static void Hour(ICoopLink link)
        {
            foreach (var trip in Trips.ToList())
            {
                bool Tell(string text) => link.Send(trip.From, new Question { Title = "Messenger", Text = text });
                if (trip.From?.IsAlive != true || trip.To == null)
                {
                    // shortcut: an heir doesn't get the messenger of the hero they go on from, when players ask for it.
                    ModLog.Write("A messenger is gone: " + (trip.To == null ? "whoever it was for" : "whoever sent it to " + trip.To.Name) + " no longer lives.");
                    Trips.Remove(trip);
                }
                else if (!trip.To.IsAlive || link.IsPlayer(trip.To))
                {
                    if (Tell(trip.To.Name + (trip.To.IsAlive ? " is another player now." : " is dead.") + " Your messenger came back."))
                        Trips.Remove(trip);
                }
                else if (!trip.Arrives.IsPast)
                {
                    if (HasAccident() && Tell(Accident(trip.To)))
                        Trips.Remove(trip);
                }
                // Asked again every hour until they answer. A PC that still has it does nothing with it.
                else if (Free(trip.To) && link.TryGetId(trip.To, out var lord))
                    link.Send(trip.From, new Question
                    {
                        Id = Id(trip, lord), Title = "Messenger Arrived", From = lord,
                        Text = "Your messenger has reached " + trip.To.Name + ". Do you want to talk to them now? If you decline, the messenger goes home.",
                    });
            }
        }

        private static bool HasAccident() =>
            (bool)DiplomacyMod.Get(DiplomacyMod.Settings, "EnableMessengerAccidents") && MBRandom.RandomFloat < DailyAccident / CampaignTime.HoursInDay;

        private static string Accident(Hero lord)
        {
            var all = (List<string>)DiplomacyMod.Find(Rules).GetField("Accidents", DiplomacyMod.Any).GetValue(null);
            return new TextObject(all[MBRandom.RandomInt(all.Count)], new Dictionary<string, object> { ["HERO_NAME"] = lord.Name }).ToString();
        }

        private static string Id(Trip trip, string lord) => Mark + trip.Number + "|" + lord;

        // On the server. Null when the answer counted.
        internal static string Answered(Request answer, ICoopLink link, Hero player)
        {
            if (answer.Amount == TalkIsOver)
            {
                // With the id, so it lets go only of what this very talk holds.
                try
                {
                    var end = Holder?.GetMethod("EndEngagement", new[] { Tracker, typeof(object), typeof(string), typeof(bool) });
                    if (end != null && Held() is object tracker)
                        end.Invoke(null, new[] { tracker, answer.Who, answer.TargetId, true });
                }
                catch (Exception e)
                {
                    ModLog.Write("WARNING: the talk could not be ended: " + e);
                }
                return null;
            }
            // Only a messenger that has arrived, whose lord is alive and not a player's, can be answered.
            var trip = Trips.FirstOrDefault(t => t.From == player && t.To != null && t.To.IsAlive && t.Arrives.IsPast && !link.IsPlayer(t.To)
                && link.TryGetId(t.To, out var lord) && Id(t, lord) == answer.TargetId);
            if (trip == null)
                return "This messenger is no longer there.";
            Trips.Remove(trip);
            if (answer.Amount != 1 || Hold(answer, player, trip.To, link))
                return null;
            return "You can talk to " + trip.To.Name + ", but you can't make a deal with them this time.";
        }

        // Coop only takes a deal from a player who holds that lord's party, as it does for every talk on the road. When the player leaves the game it lets go by itself.
        private static bool Hold(Request answer, Hero player, Hero lord, ICoopLink link)
        {
            var party = lord.PartyBelongedTo?.AttachedTo ?? lord.PartyBelongedTo;
            if (party == null)
                return true;
            // The lord can ride with a player, whose party never stops for someone else's talk. And a battle can have begun since they said yes.
            if (link.IsPlayer(party) || !Free(lord))
                return false;
            var holder = Holder;
            var trackerType = Tracker;
            if (holder == null || trackerType == null || player.PartyBelongedTo == null
                || !link.TryGetId(player.PartyBelongedTo.Party, out var own) || !link.TryGetId(party.Party, out var theirs))
                return false;
            try
            {
                if (!(Held() is object tracker))
                    return false;
                var isEngager = trackerType.GetMethod("IsEngagerParty", DiplomacyMod.Any);
                var tryEngage = holder.GetMethod("TryEngage", DiplomacyMod.Any);
                if (isEngager == null || tryEngage == null)
                    return false;
                // Coop already holds it for this player, and lets go by itself.
                if ((bool)isEngager.Invoke(tracker, new object[] { theirs, own }))
                    return true;
                return (bool)tryEngage.Invoke(null, new[] { tracker, answer.Who, own, party, theirs, false, answer.TargetId });
            }
            catch (Exception e)
            {
                ModLog.Write("WARNING: the messenger could not be held: " + e);
                return false;
            }
        }

        private static Type Holder => AccessTools.TypeByName("GameInterface.Services.MapEvents.ConversationPartyHold");

        private static Type Tracker => AccessTools.TypeByName("GameInterface.Services.MapEvents.ConversationPartyTracker");

        private static object Held() => Tracker?.GetProperty("Instance", DiplomacyMod.Any)?.GetValue(null);

        private static bool Free(Hero lord) => (bool)DiplomacyMod.Call(Rules, "IsTargetHeroAvailableNow", lord);

        // On a player's PC from here on. Diplomacy's own rule: on the map, on land, in no menu, battle or talk.
        internal static bool CanTalk => (bool)DiplomacyMod.Call(Rules, "IsPlayerHeroAvailable");

        // The server can ask once more before it has the answer.
        internal static bool IsAnswered(string id) => id == _answered;

        internal static void Reply(Question arrival, bool yes)
        {
            var link = CoopLink.Current;
            if (link == null)
                return;
            var canOpen = link.TryGet<Hero>(arrival.From, out var lord) && CanTalk && Free(lord) && !link.IsPlayer(lord);
            // No answer, so the server asks again within the hour.
            if (yes && !canOpen)
            {
                InformationManager.DisplayMessage(new InformationMessage("You can't talk right now. Your messenger waits."));
                return;
            }
            _answered = arrival.Id;
            link.Ask(new Request { Kind = Questions.Answer, TargetId = arrival.Id, Amount = yes ? 1 : 0 });
            if (!yes)
                return;
            _talk = arrival.Id;
            CampaignMapConversation.OpenConversation(new ConversationCharacterData(CharacterObject.PlayerCharacter, PartyBase.MainParty, noHorse: true),
                new ConversationCharacterData(lord.CharacterObject, lord.PartyBelongedTo?.Party, noHorse: true));
        }

        // Every frame on the map.
        internal static void Tick()
        {
            if (_talk == null || Campaign.Current?.ConversationManager.IsConversationInProgress == true)
                return;
            CoopLink.Current?.Ask(new Request { Kind = Questions.Answer, TargetId = _talk, Amount = TalkIsOver });
            _talk = null;
        }

        // A new game, on the server or on a PC. The game reads our part of a save only when there is one.
        internal static void Forget()
        {
            Trips.Clear();
            (_talk, _answered) = (null, null);
        }
    }
}
