using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace DiplomacyCoopCompat
{
    // Something the server asks one player. Without an id it only tells them, and nothing comes back.
    internal sealed class Question
    {
        // The id only says which question an answer is for.
        internal string Id, Title, Text;
        // For an offer: what it is, and the ids of the kingdom that makes it and of the one that is asked. A messenger only has From, the
        // Coop id of the lord they reached.
        internal string Kind, From, To;
    }

    // An offer of peace or of a pact to a kingdom that a player rules. That player answers, nobody else, and until then nothing changes.
    internal static class Questions
    {
        internal const string Answer = "Answer";
        internal const string PeaceOffer = "Peace", PactOffer = "Pact";
        private const string OfferGone = "This offer is no longer there.";
        // With the question on the screen. Then it counts as a no. A messenger waits.
        private const float SecondsToAnswer = 120;

        private const string Peace = "Diplomacy.DiplomaticAction.WarPeace.KingdomPeaceAction", Events = "Diplomacy.Events.DiplomacyEvents";

        internal static readonly string[] Needed =
        {
            Peace + ".AcceptPeace", Peace + ".IsDeclineAvailable", Peace + ".GetPeaceInquiryText", Peace + ".GetNotificationInquiryTitleAndBody",
            Peace + ".ShouldKingdomsBeDestroyed", "Diplomacy.DiplomaticAction.WarPeace.EliminationOnPeace.OtherKingdom",
            "Diplomacy.CooldownManager.HasPeaceProposalCooldownWithPlayerKingdom", Events + ".Instance", Events + ".OnPeaceProposalSent",
        };

        // On the server: an offer that waits for its answer, and the day it was last made.
        private sealed class Offer
        {
            internal Question What;
            internal Kingdom Asked;
            internal double Day;
            internal Func<string> Yes;
            internal Action No;
        }

        // By what is offered. The number in a question's id is never used twice.
        private static readonly Dictionary<string, Offer> Open = new Dictionary<string, Offer>();
        private static int _offers;

        // On a player's PC: what they have not seen yet, and the one on the screen.
        private static readonly List<Question> Waiting = new List<Question>();
        private static string _onScreen;

        // The arguments of Diplomacy's last step to a peace, with all it worked out.
        private sealed class PeaceTerms
        {
            internal readonly Kingdom Maker, Other;
            // Nobody is to be asked.
            internal readonly bool IsDecided;
            // The ones that go back.
            internal readonly IList Fiefs;
            // Only handed on. KeepsFiefs is whether the maker has any left, and Ends says which of the two kingdoms ends with this peace.
            internal readonly object IsATie, Cost, DailyTribute, KeepsFiefs, Ends;

            internal PeaceTerms(object[] arguments)
            {
                (Maker, Other, IsATie, IsDecided) = ((Kingdom)arguments[0], (Kingdom)arguments[1], arguments[2], (bool)arguments[3]);
                (Cost, DailyTribute, Fiefs, KeepsFiefs, Ends) = (arguments[4], arguments[5], (IList)arguments[6], arguments[7], arguments[8]);
            }

            internal double WarStart => Maker.GetStanceWith(Other).WarStartDate.ToDays;

            internal bool EndsTheOther => DiplomacyMod.Field<bool>(Ends, "OtherKingdom");

            internal void Accept() => DiplomacyMod.Call(Peace, "AcceptPeace", Maker, Other, Cost, DailyTribute, Fiefs, Ends);
        }

        // On the server, in place of that step.
        internal static void MakePeace(object[] arguments)
        {
            var terms = new PeaceTerms(arguments);
            // Diplomacy tries it again the next day. An offer that still waits for its answer stays the same one until then.
            if (Factions.RebelInBattle(terms.Maker, terms.Other, CoopLink.Current))
            {
                if (Open.TryGetValue(Key(PeaceOffer, terms.Maker, terms.Other), out var waiting))
                    waiting.Day = CampaignTime.Now.ToDays;
                ModLog.Write("No peace between " + terms.Maker.Name + " and " + terms.Other.Name + " today: a player among the rebels is in a battle.");
                return;
            }
            // A vote or a button: this peace is decided already.
            if (terms.IsDecided)
            {
                terms.Accept();
                return;
            }
            var offer = OfferText(terms);
            if (offer == null)
            {
                Agree(terms, null);
                return;
            }
            var (mayDecline, why) = ((bool, string))DiplomacyMod.Call(Peace, "IsDeclineAvailable", terms.Maker, terms.Other);
            if (!mayDecline)
                Agree(terms, offer + "\n\n" + why);
            else if (!(bool)DiplomacyMod.Call("Diplomacy.CooldownManager", "HasPeaceProposalCooldownWithPlayerKingdom", terms.Maker))
                AskForPeace(terms, offer);
        }

        // What the other ruler reads. Null when that is no player.
        private static string OfferText(PeaceTerms terms)
        {
            if (!CoopLink.MayBePlayer(terms.Other.Leader))
                return null;
            var text = (string)DiplomacyMod.Call(Peace, "GetPeaceInquiryText",
                terms.Maker, terms.Other, terms.IsATie, terms.Cost, terms.DailyTribute, terms.Fiefs, terms.KeepsFiefs, terms.Ends);
            // Diplomacy's text only says it of the other kingdom.
            return text != null && terms.EndsTheOther ? text + "\n\nYour own kingdom ends with this peace." : text;
        }

        private static void AskForPeace(PeaceTerms terms, string text)
        {
            var war = terms.WarStart;
            // The question says which kingdom ends with this peace. When that has changed, it isn't what they read any more.
            bool IsWhatTheyRead() => terms.WarStart == war && Equals(DiplomacyMod.Call(Peace, "ShouldKingdomsBeDestroyed", terms.Maker, terms.Other), terms.Ends);
            string Yes()
            {
                if (Factions.RebelInBattle(terms.Maker, terms.Other, CoopLink.Current))
                    return "A player among the rebels is in a battle. You get this offer again after it.";
                return IsWhatTheyRead() && Agree(terms, null) ? null : OfferGone;
            }
            void No() => DiplomacyMod.CallOn(DiplomacyMod.Get(DiplomacyMod.Find(Events), null, "Instance"), "OnPeaceProposalSent", terms.Maker);
            if (!Ask(CoopLink.Current, PeaceOffer, terms.Maker, terms.Other, "Peace Proposal", text, Yes, No, 2))
                ModLog.Write(terms.Maker.Name + " offered peace, but the ruler of " + terms.Other.Name + " is not in the game. The war goes on.");
        }

        // Both rulers hear of it when they are players: the one who gave up, and the other one when they had no choice.
        private static bool Agree(PeaceTerms terms, string toTheOther)
        {
            if (!terms.Maker.IsAtWarWith(terms.Other))
                return false;
            // A question can stay open for days.
            for (var i = terms.Fiefs.Count - 1; i >= 0; i--)
                if (!terms.Maker.Fiefs.Contains((Town)terms.Fiefs[i]))
                    terms.Fiefs.RemoveAt(i);
            // Before the peace, which can end one of the two kingdoms.
            Hero loser = terms.Maker.Leader, winner = terms.Other.Leader;
            var defeat = CoopLink.MayBePlayer(loser) ? Defeat(terms) : null;
            terms.Accept();
            if (terms.Maker.IsAtWarWith(terms.Other))
                return false;
            if (defeat != null)
                CoopLink.Current?.Send(loser, defeat);
            if (toTheOther != null)
                CoopLink.Current?.Send(winner, new Question { Title = "Peace", Text = toTheOther });
            return true;
        }

        // What Diplomacy tells a ruler who gave up.
        private static Question Defeat(PeaceTerms terms)
        {
            // The text and the title come back in the last two.
            var arguments = new object[] { terms.Maker, terms.Other, terms.IsATie, terms.Cost, terms.DailyTribute, terms.Fiefs, terms.KeepsFiefs, terms.Ends, null, null };
            DiplomacyMod.Call(Peace, "GetNotificationInquiryTitleAndBody", arguments);
            object text = arguments[8], title = arguments[9];
            return text == null ? null : new Question { Title = title.ToString(), Text = text.ToString() };
        }

        private static string Key(string kind, Kingdom from, Kingdom to) => kind + "|" + from.StringId + "|" + to.StringId;

        // On the server. False when the ruler of the kingdom that is asked is not in the game. After so many days without the same offer, it is a new one.
        internal static bool Ask(ICoopLink link, string kind, Kingdom from, Kingdom to, string title, string text, Func<string> yes, Action no, double days = double.MaxValue)
        {
            var key = Key(kind, from, to);
            // Diplomacy offers peace again every day, with other fiefs each time. Until it is answered the first offer stays, so a yes is for
            // what they read and the time to answer runs out.
            var today = CampaignTime.Now.ToDays;
            var isNew = !Open.TryGetValue(key, out var offer) || today - offer.Day > days;
            if (isNew)
            {
                var question = new Question { Id = key + "|" + ++_offers, Title = title, Text = text, Kind = kind, From = from.StringId, To = to.StringId };
                Open[key] = offer = new Offer { What = question, Asked = to, Yes = yes, No = no };
            }
            offer.Day = today;
            // Sent again too: they may have been away. A PC that still has it does nothing with it.
            if (link?.Send(to.Leader, offer.What) != true)
            {
                Open.Remove(key);
                return false;
            }
            if (isNew)
                ModLog.Write("Asked " + to.Leader.Name + ": " + offer.What.Id);
            return true;
        }

        // On the server. Null when the answer counted.
        internal static string Answered(Request answer, Hero player)
        {
            var key = Open.Keys.FirstOrDefault(open => Open[open].What.Id == answer.TargetId);
            if (key == null || Open[key].Asked.Leader != player)
                return OfferGone;
            var offer = Open[key];
            Open.Remove(key);
            ModLog.Write(player.Name + " said " + (answer.Amount == 1 ? "yes" : "no") + ": " + answer.TargetId);
            if (answer.Amount == 1)
                return offer.Yes();
            offer.No();
            return null;
        }

        // On a player's PC.
        internal static void Received(Question question)
        {
            if (!PcSession.Active || (question.Id != null && Messengers.IsAnswered(question.Id)))
                return;
            if (question.Id == null || (question.Id != _onScreen && Waiting.All(waiting => waiting.Id != question.Id)))
                Waiting.Add(question);
        }

        // Every frame on the map, so never in a battle, over a talk or over another window.
        internal static void ShowNext()
        {
            Messengers.Tick();
            if (InformationManager.IsAnyInquiryActive() || Campaign.Current?.ConversationManager.IsConversationInProgress != false)
                return;
            // The game can take a window away without an answer.
            _onScreen = null;
            Waiting.RemoveAll(IsOver);
            var question = Waiting.FirstOrDefault(waiting => !Messengers.Owns(waiting.Id) || Messengers.CanTalk);
            if (question == null)
                return;
            Waiting.Remove(question);
            _onScreen = question.Id;
            Show(question);
        }

        private static void Show(Question question)
        {
            bool asks = question.Id != null, isMessenger = Messengers.Owns(question.Id);
            void Say(bool yes)
            {
                _onScreen = null;
                if (isMessenger)
                    Messengers.Reply(question, yes);
                else if (asks)
                    CoopLink.Current?.Ask(new Request { Kind = Answer, TargetId = question.Id, Amount = yes ? 1 : 0 });
            }
            var accept = new TextObject(asks ? "{=3fTqLwkC}Accept" : "{=oHaWR73d}Ok").ToString();
            var decline = new TextObject("{=cOgmdp9e}Decline").ToString();
            InformationManager.ShowInquiry(new InquiryData(question.Title, question.Text, true, asks, accept, decline,
                () => Say(true), () => Say(false), "", asks && !isMessenger ? SecondsToAnswer : 0, () => Say(false)));
        }

        // An offer can wait for hours behind the kingdom page. The server would turn an answer down when the player no longer rules the
        // kingdom it was for, the war is over or the other kingdom is gone. A kingdom this PC doesn't know never drops one.
        private static bool IsOver(Question question)
        {
            if (question.Kind == null)
                return false;
            Kingdom Known(string id) => Kingdom.All.FirstOrDefault(kingdom => kingdom.StringId == id);
            Kingdom own = Hero.MainHero?.Clan?.Kingdom, maker = Known(question.From), asked = Known(question.To);
            if (own?.Leader != Hero.MainHero || (asked != null && asked != own))
                return true;
            var warIsOver = question.Kind == PeaceOffer && maker?.IsAtWarWith(own) == false;
            return warIsOver || maker?.IsEliminated == true;
        }

        // A new game. The server asks again.
        internal static void Forget()
        {
            Open.Clear();
            Waiting.Clear();
            _onScreen = null;
            Messengers.Forget();
        }
    }
}
