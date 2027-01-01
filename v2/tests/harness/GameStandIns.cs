using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.Core;

namespace TaleWorlds.Library
{
    public static class Common
    {
        public static string ConfigName = "Win64_Shipping_Client";
    }

    public static class Debug
    {
        public static readonly List<string> Printed = new List<string>();
        public static void Print(string text) => Printed.Add(text);
    }

    public class ViewModel
    {
        public virtual void RefreshValues() { }
    }

    public sealed class InformationMessage
    {
        public InformationMessage(string information) => Information = information;
        public string Information { get; }
    }

    public sealed class InquiryData
    {
        public readonly string Text;
        public readonly Action Yes, No, TooLate;
        public readonly float Seconds;
        public readonly bool HasNo;
        public readonly Func<(bool, string)> YesEnabled;

        public InquiryData(string titleText, string text, bool isAffirmativeOptionShown, bool isNegativeOptionShown, string affirmativeText, string negativeText,
            Action affirmativeAction, Action negativeAction, string soundEventPath = "", float expireTime = 0f, Action timeoutAction = null, Func<(bool, string)> isAffirmativeOptionEnabled = null) =>
            (Text, Yes, No, YesEnabled, TooLate, Seconds, HasNo) = (titleText + ": " + text + " " + affirmativeText + "/" + negativeText, affirmativeAction, negativeAction, isAffirmativeOptionEnabled,
                timeoutAction, expireTime, isNegativeOptionShown);
    }

    public static class InformationManager
    {
        public static readonly List<string> Shown = new List<string>();
        public static readonly List<InquiryData> Asked = new List<InquiryData>();
        public static bool WindowOpen;
        public static bool IsAnyInquiryActive() => WindowOpen;
        public static void HideInquiry() => WindowOpen = false;
        public static void DisplayMessage(InformationMessage message) => Shown.Add(message.Information);
        public static void ShowInquiry(InquiryData data, bool pauseGameActiveState = false, bool prioritize = false) => Asked.Add(data);
    }
}

namespace TaleWorlds.Localization
{
    public sealed class TextObject
    {
        private readonly string _text;
        public TextObject(string value = "", Dictionary<string, object> attributes = null) => _text = value;
        public static TextObject GetEmpty() => new TextObject();
        public bool IsEmpty() => string.IsNullOrEmpty(_text);
        // The game drops this mark for a text without a translation.
        public override string ToString() => _text.StartsWith("{=!}") ? _text.Substring(4) : _text;
    }
}

namespace TaleWorlds.Core
{
    public abstract class GameType { }

    public sealed class Game
    {
        public GameType GameType;
    }

    public abstract class GameModel { }

    public static class MBRandom
    {
        public static float RandomFloat = 1;
        public static int RandomInt(int maxValue) => 0;
    }

    public static class GameTexts
    {
        public static Localization.TextObject FindText(string id, string variation = null) => new Localization.TextObject(id);
    }

    public interface IGameStarter
    {
        IEnumerable<GameModel> Models { get; }
    }
}

namespace TaleWorlds.CampaignSystem
{
    public sealed class Campaign : GameType, IAllianceCampaignBehavior
    {
        public static Campaign Current = new Campaign();
        public Conversations ConversationManager = new Conversations();
        public T GetCampaignBehavior<T>() where T : class => this as T;
        public void EndAlliance(Kingdom kingdom1, Kingdom kingdom2) => kingdom1.Allies.Remove(kingdom2);
    }

    public sealed class Conversations
    {
        public bool IsConversationInProgress;
    }

    public sealed class CampaignGameStarter : IGameStarter
    {
        private readonly List<GameModel> _models = new List<GameModel>();
        public IEnumerable<GameModel> Models => _models;
        public void AddModel(GameModel model) => _models.Add(model);
    }

    public struct CampaignTime
    {
        public static CampaignTime Now;
        public double ToMilliseconds { get; private set; }
        public double ToDays => ToMilliseconds / 86400000;
        public static int HoursInDay = 24;
        public bool IsPast => Now.ToMilliseconds > ToMilliseconds;
        public static CampaignTime Zero => new CampaignTime();
        public static CampaignTime HoursFromNow(float hours) => new CampaignTime { ToMilliseconds = Now.ToMilliseconds + hours * 3600000 };
        public static CampaignTime DaysFromNow(float days) => new CampaignTime { ToMilliseconds = Now.ToMilliseconds + days * 86400000 };
        public static CampaignTime Milliseconds(long value) => new CampaignTime { ToMilliseconds = value };
    }

    public sealed class KingdomManager
    {
        public int GaveUp;
        public void AbdicateTheThrone(Kingdom kingdom) => GaveUp++;
    }

    public interface IDataStore
    {
        bool IsLoading { get; }
        bool SyncData<T>(string key, ref T data);
    }

    public sealed class CharacterObject
    {
        public static CharacterObject PlayerCharacter = new CharacterObject();
    }

    public sealed class Hero
    {
        public readonly CharacterObject CharacterObject = new CharacterObject();
        public bool IsActive = true;
        public Party.MobileParty PartyBelongedTo;
        public static Hero MainHero;
        public string Name = "";
        public bool IsAlive = true;
        public Clan Clan;
        public int Gold;
        public bool IsCommander;
        public bool IsPrisoner;
    }

    public sealed class Clan
    {
        public static Clan PlayerClan;
        public string Name;
        public Hero Leader = new Hero();
        public List<Hero> Heroes = new List<Hero>();
        public Kingdom Kingdom;
        public float Influence;
        public bool IsUnderMercenaryService;
        public bool IsMinorFaction { get; set; }
        public float CurrentTotalStrength;
    }

    public sealed class StanceLink
    {
        public CampaignTime WarStartDate { get; set; }
    }

    public struct ExplainedNumber
    {
        public ExplainedNumber(float baseNumber, bool includeDescriptions = false, TaleWorlds.Localization.TextObject baseText = null) => ResultNumber = baseNumber;
        public float ResultNumber { get; }
        public override string ToString() => ResultNumber.ToString();
    }

    public sealed class Kingdom
    {
        public static readonly List<Kingdom> All = new List<Kingdom>();
        public string Name;
        public readonly List<Clan> Clans = new List<Clan>();
        public string StringId => Name;
        // In the game an object's number, by which Diplomacy orders the two sides of a war.
        public int Id;
        private bool _isEliminated;
        public bool IsEliminated { get => _isEliminated; set => _isEliminated = value; }
        public float CurrentTotalStrength;
        public readonly List<Settlements.Settlement> Settlements = new List<Settlements.Settlement>();
        public readonly List<Settlements.Town> Fiefs = new List<Settlements.Town>();
        public Clan RulingClan;
        public readonly HashSet<Kingdom> Allies = new HashSet<Kingdom>(), Enemies = new HashSet<Kingdom>();
        public bool IsAllyWith(Kingdom other) => Allies.Contains(other);
        public bool IsAtWarWith(Kingdom other) => Enemies.Contains(other);
        // One for all: no test has two wars of one kingdom that began on different days.
        public readonly StanceLink Stance = new StanceLink();
        public StanceLink GetStanceWith(Kingdom other) => Stance;
        public Hero Leader => RulingClan?.Leader;
    }
}

namespace TaleWorlds.CampaignSystem.CampaignBehaviors
{
    public interface IAllianceCampaignBehavior
    {
        void EndAlliance(Kingdom kingdom1, Kingdom kingdom2);
    }

    public class LordConversationsCampaignBehavior
    {
        private bool conversation_lord_join_army_on_clickable_condition(out Localization.TextObject hint)
        {
            hint = null;
            return true;
        }

        private bool player_ask_to_join_players_army_on_condition() => true;
    }
}

namespace TaleWorlds.CampaignSystem.Election
{
    public abstract class KingdomDecision
    {
        public Kingdom Kingdom;
    }

    public class MakePeaceKingdomDecision : KingdomDecision
    {
        public Kingdom FactionToMakePeaceWith;
        public Localization.TextObject GetChosenOutcomeText() => new Localization.TextObject(Kingdom.Leader.CharacterObject + " made peace");
    }
}

namespace TaleWorlds.CampaignSystem.GameComponents
{
    public class DefaultClanPoliticsModel
    {
        public int GetInfluenceRequiredToOverrideKingdomDecision(object popularOption, object overridingOption, Election.KingdomDecision decision) => decision.Kingdom.RulingClan.Leader == null ? 0 : 90;
    }
}

namespace TaleWorlds.CampaignSystem.Encounters
{
    public sealed class PlayerEncounter
    {
        public static PlayerEncounter Current;
        internal bool Left;
        public static bool LeaveEncounter
        {
            get => Current.Left;
            set => Current.Left = value;
        }
    }
}

namespace TaleWorlds.CampaignSystem.Conversation
{
    public sealed class ConversationCharacterData
    {
        public readonly CharacterObject Character;
        public readonly Party.PartyBase Party;
        public ConversationCharacterData(CharacterObject character, Party.PartyBase party = null, bool noHorse = false) => (Character, Party) = (character, party);
    }

    public static class CampaignMapConversation
    {
        public static readonly List<ConversationCharacterData> With = new List<ConversationCharacterData>();
        public static void OpenConversation(ConversationCharacterData playerCharacterData, ConversationCharacterData conversationPartnerData)
        {
            With.Add(conversationPartnerData);
            Campaign.Current.ConversationManager.IsConversationInProgress = true;
        }
    }
}

// Coop's own hold on a party that a player talks to.
namespace GameInterface.Services.MapEvents
{
    internal sealed class ConversationPartyTracker
    {
        internal static ConversationPartyTracker Instance { get; set; }
        public bool IsEngagerParty(string partyId, string engagerPartyId) => ConversationPartyHold.Held.Values.Contains((partyId, engagerPartyId));
    }

    internal static class ConversationPartyHold
    {
        // The party and who talks to it, and the talk it is for.
        internal static readonly Dictionary<object, (string Party, string By)> Held = new Dictionary<object, (string, string)>();
        internal static readonly Dictionary<object, string> For = new Dictionary<object, string>();

        public static bool TryEngage(ConversationPartyTracker tracker, object engagerKey, string engagerPartyId, TaleWorlds.CampaignSystem.Party.MobileParty party, string partyId, bool engagerIsDefender, string requestId = null)
        {
            if (Held.Values.Any(held => held.Party == partyId))
                return false;
            (Held[engagerKey], For[engagerKey]) = ((partyId, engagerPartyId), requestId);
            return true;
        }

        public static void EndEngagement(ConversationPartyTracker tracker, object engagerKey) => throw new NotSupportedException();
        public static void EndEngagement(ConversationPartyTracker tracker, object engagerKey, string requestId, bool requireRequestIdMatch)
        {
            if (requireRequestIdMatch && For.TryGetValue(engagerKey, out var held) && held == requestId)
                Held.Remove(engagerKey);
        }
    }
}

namespace TaleWorlds.CampaignSystem.Party
{
    public sealed class PartyBase
    {
        public static PartyBase MainParty = new PartyBase();
        public Hero Owner;
        public int Redrawn;
        public void SetVisualAsDirty() => Redrawn++;
    }

    public sealed class MobileParty
    {
        public static readonly List<MobileParty> All = new List<MobileParty>();
        public PartyBase Party = new PartyBase();
        public object MapEvent;
        public MobileParty AttachedTo;
        public Hero LeaderHero;
    }
}

namespace TaleWorlds.CampaignSystem.Settlements
{
    public sealed class Town
    {
        public bool IsOwnerUnassigned;
    }

    public sealed class Settlement
    {
        public static readonly Dictionary<string, Settlement> All = new Dictionary<string, Settlement>();
        public static Settlement Find(string idString) => All.TryGetValue(idString, out var found) ? found : null;
        public string Name = "";
        public Party.PartyBase Party = new Party.PartyBase();
        public Party.MobileParty LastAttackerParty;
        public bool IsFortification = true;
        // Like the game: a castle has IsFortification true and IsTown false, and still a Town component.
        public bool IsTown = true;
        public Clan OwnerClan;
        public Town Town = new Town();
    }
}

namespace TaleWorlds.CampaignSystem.Actions
{
    public static class ChangeKingdomAction
    {
        public static readonly List<string> Left = new List<string>();
        public static void ApplyByLeaveKingdom(Clan clan, bool showNotification = true)
        {
            Left.Add(clan.Kingdom.Name);
            clan.Kingdom = null;
        }
    }

    public static class ChangeOwnerOfSettlementAction
    {
        public static void ApplyByDefault(Hero hero, Settlements.Settlement settlement) => (settlement.OwnerClan, settlement.Town.IsOwnerUnassigned) = (hero.Clan, false);
    }

    public static class GiveGoldAction
    {
        public static void ApplyBetweenCharacters(Hero giverHero, Hero recipientHero, int amount, bool disableNotification = false) => recipientHero.Gold += amount;
    }

    public static class DeclareWarAction
    {
        public static bool Blocked;

        public static void ApplyByKingdomDecision(Kingdom faction1, Kingdom faction2)
        {
            if (!Blocked)
                faction1.Enemies.Add(faction2);
        }
    }
}

namespace TaleWorlds.CampaignSystem.BarterSystem.Barterables
{
    public sealed class FiefBarterable { }
}
