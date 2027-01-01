using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.BarterSystem.Barterables;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

// The members of Diplomacy that the module patches or uses, with their real names and arguments. Each notes that it ran.
namespace Diplomacy
{
    internal static class Ran
    {
        internal static readonly List<string> Names = new List<string>();
        internal static void Note(object type, [CallerMemberName] string name = null) => Names.Add((type as System.Type ?? type.GetType()).Name + "." + name);
    }

    internal sealed class Settings
    {
        public string Id => "DiplomacySettings_v1.2";
        public static Settings Instance { get; set; } = new Settings();
        public bool EnableWarExhaustion { get; set; } = true;
        public bool EnableFiefFirstRight { get; set; } = true;
        public bool EnableFiefReturn { get; set; } = true;
        public bool EnableKingdomElimination { get; set; } = true;
        public bool EnablePlayerFactionRecruitment { get; set; } = true;
        public int FactionRecruitmentInfluenceCost { get; set; } = 25;
        public int FactionRecruitmentPersuasionBonus { get; set; } = 25;
        public int FactionRecruitmentCooldownInDays { get; set; } = 14;
        public int FactionRecruitmentPledgeInDays { get; set; } = 30;
        public bool EnableFactionRecruitmentRelationshipEffect { get; set; } = true;
        public int FactionRecruitmentRelationshipEffect { get; set; } = 25;
        public bool PlayerDiplomacyControl { get; set; }
        public float DailyChanceToStartRebelFaction { get; set; } = 0.05f;
        public float DailyChanceToJoinRebelFaction { get; set; } = 0.1f;
        public float DailyChanceToStartCivilWar { get; set; } = 0.1f;
        public int MaxShownBreakdownEntries { get; set; } = 35;
        public bool EnableInfluenceDecay { get; set; } = true;
        public int DeclareWarInfluenceCost { get; set; } = 500;
        public int FactionTendency { get; internal set; }
        public float InfluenceDecayPercentage { get; set; } = 2f;
        public bool EnableMessengerAccidents { get; set; } = true;
        public int MessengerTravelTime { get; set; } = 3;
    }

    internal sealed class DiplomacyModel : GameModel { }

    internal sealed class SubModule
    {
        internal static bool WarExhaustionAtStart, KeepFiefAtStart;

        private void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            Ran.Note(this);
            WarExhaustionAtStart = Settings.Instance.EnableWarExhaustion;
            KeepFiefAtStart = Settings.Instance.EnableFiefFirstRight;
            PatchTools.PatchManager.ApplyCampaignPatches();
            ((CampaignGameStarter)gameStarterObject).AddModel(new DiplomacyModel());
        }
    }
}

namespace Diplomacy.PatchTools
{
    internal abstract class PatchClass
    {
        public class Patch
        {
            public bool Applied = true;
            public void Apply(Harmony harmony) => Applied = harmony.Id == "main";
            public void Remove(Harmony harmony) => Applied = harmony.Id != "main";
        }
    }

    internal sealed class PatchManager
    {
        public static PatchManager MainInstance { get; private set; } = new PatchManager();
        public static PatchManager CampaignInstance { get; private set; }
        public IReadOnlyList<PatchClass.Patch> Patches { get; } = new[] { new PatchClass.Patch(), new PatchClass.Patch() };
        public Harmony Harmony { get; } = new Harmony("main");
        public static void ApplyCampaignPatches() => CampaignInstance ??= new PatchManager();
        public static void RemoveCampaignPatches() => CampaignInstance = null;
    }
}

namespace Diplomacy.CampaignBehaviors
{
    internal abstract class Behavior
    {
        public abstract void RegisterEvents();
    }

    internal sealed class KingdomRulerRepairBehavior : Behavior
    {
        public override void RegisterEvents() => Ran.Note(this);

        public static bool EnsureRuler(Kingdom kingdom)
        {
            Ran.Note(typeof(KingdomRulerRepairBehavior));
            return true;
        }
    }

    internal sealed class CivilWarBehavior : Behavior
    {
        public override void RegisterEvents() => Ran.Note(this);
        private void DailyTickClan(Clan clan) => Ran.Note(this);
    }

    internal sealed class DiplomaticAgreementBehavior : Behavior { public override void RegisterEvents() => Ran.Note(this); }
    internal sealed class ExpansionismBehavior : Behavior { public override void RegisterEvents() => Ran.Note(this); }
    internal sealed class CooldownBehavior : Behavior { public override void RegisterEvents() => Ran.Note(this); }
    internal sealed class FiefProvenanceBehavior : Behavior { public override void RegisterEvents() => Ran.Note(this); }
    internal sealed class FactionRecruitmentBehavior : Behavior
    {
        internal object _faction, _target, _attempt, _response;
        public override void RegisterEvents() => Ran.Note(this);
        private void AskForSupport() => Ran.Note(this);
        private void EndConversation() => Ran.Note(this);
    }

    internal sealed class MaintainInfluenceBehavior : Behavior
    {
        public static Clan BestBuyer;
        public override void RegisterEvents() => Ran.Note(this);

        private FiefBarterable GetBestFiefBarter(Clan ownerClan, out Clan otherClan)
        {
            Ran.Note(this);
            otherClan = BestBuyer;
            return new FiefBarterable();
        }

        private static int GetGoldValueForFief(Clan buyerClan, object settlement)
        {
            Ran.Note(typeof(MaintainInfluenceBehavior));
            return 1000;
        }
    }

    internal sealed class MessengerBehavior : Behavior { public override void RegisterEvents() => Ran.Note(this); }

    internal sealed class WarExhaustionBehavior : Behavior
    {
        public static bool Broken;
        public override void RegisterEvents() => Ran.Note(this);
        private void OnDailyTick() => Ran.Note(this);
        private void OnRaidCompleted() => Ran.Note(this);
        private void OnPrisonerTaken() => Ran.Note(this);
        private void OnHeroKilled() => Ran.Note(this);

        private void OnMapEventEnded()
        {
            Ran.Note(this);
            if (Broken)
                throw new InvalidOperationException("a side without a leader");
        }
    }

    internal sealed class UIBehavior : Behavior
    {
        public override void RegisterEvents() => Ran.Note(this);
        private void AddUIElements(float dt) => Ran.Note(this);
    }

    internal sealed class KeepFiefAfterSiegeBehavior
    {
        private void ShowKeepFiefInquiry(Settlement settlement) => Ran.Note(this);
        private TextObject GetKeepFiefText(Settlement settlement) => new TextObject("Keep it?");
    }
}

namespace Diplomacy.Character
{
    internal class PlayerCharacterTraitEventExperience
    {
        public static readonly PlayerCharacterTraitEventExperience FiefClaimed = new PlayerCharacterTraitEventExperience();
        public void Apply() => Ran.Note(this);
    }
}

namespace Diplomacy
{
    internal sealed class FiefOwnershipRecord
    {
        public Kingdom PreviousKingdom { get; }
        public Clan PreviousOwnerClan { get; }
        public Kingdom NewKingdom { get; }
        public Clan NewOwnerClan { get; }
        public CampaignTime TransferDate { get; }
        public bool ByConquest { get; }

        public FiefOwnershipRecord(Kingdom previousKingdom, Clan previousOwnerClan, Kingdom newKingdom, Clan newOwnerClan, CampaignTime transferDate, bool byConquest) =>
            (PreviousKingdom, PreviousOwnerClan, NewKingdom, NewOwnerClan, TransferDate, ByConquest) = (previousKingdom, previousOwnerClan, newKingdom, newOwnerClan, transferDate, byConquest);
    }

    internal sealed class FiefProvenanceManager
    {
        internal Dictionary<string, List<FiefOwnershipRecord>> _ownershipHistory = new Dictionary<string, List<FiefOwnershipRecord>>();
        public static FiefProvenanceManager Instance { get; internal set; } = new FiefProvenanceManager();

        public Clan GetDispossessedClan(Settlement settlement, Kingdom kingdom)
        {
            Ran.Note(this);
            var clan = settlement != null && _ownershipHistory.TryGetValue(settlement.Name, out var history) ? history[0].PreviousOwnerClan : null;
            return clan == null || clan.IsMinorFaction ? null : clan;
        }
    }

    internal sealed class CooldownManager
    {
        internal static Dictionary<string, CampaignTime> LastFiefReturnTime { get; } = new Dictionary<string, CampaignTime>();
        internal static readonly HashSet<Kingdom> TurnedDown = new HashSet<Kingdom>();
        public static bool HasPeaceProposalCooldownWithPlayerKingdom(Kingdom kingdom) => TurnedDown.Contains(kingdom);
    }

    internal sealed class ExpansionismManager
    {
        internal Dictionary<Kingdom, float> _expansionism = new Dictionary<Kingdom, float>();
        public static ExpansionismManager Instance { get; internal set; } = new ExpansionismManager();
    }
}

namespace Diplomacy
{
    internal struct FactionPair
    {
        internal Kingdom Faction1 { get; set; }
        internal Kingdom Faction2 { get; set; }
    }
}

namespace Diplomacy.DiplomaticAction
{
    internal abstract class DiplomaticAgreement
    {
        public CampaignTime StartDate { get; protected set; }
        public CampaignTime EndDate { get; protected set; }
        public FactionPair Factions { get; set; }
    }

    internal sealed class NonAggressionPactAgreement : DiplomaticAgreement
    {
        public NonAggressionPactAgreement(CampaignTime startdate, CampaignTime endDate, Kingdom kingdom, Kingdom otherKingdom)
        {
            (StartDate, EndDate) = (startdate, endDate);
            Factions = new FactionPair { Faction1 = kingdom, Faction2 = otherKingdom };
        }
    }

    internal sealed class DiplomaticAgreementManager
    {
        public static DiplomaticAgreementManager Instance { get; internal set; } = new DiplomaticAgreementManager();
        public Dictionary<FactionPair, List<DiplomaticAgreement>> Agreements { get; } = new Dictionary<FactionPair, List<DiplomaticAgreement>>();
        public static void RegisterAgreement(Kingdom kingdom, Kingdom otherKingdom, DiplomaticAgreement diplomaticAgreement) =>
            Instance.Agreements[diplomaticAgreement.Factions] = new List<DiplomaticAgreement> { diplomaticAgreement };

        public static bool HasNonAggressionPact(Kingdom kingdom, Kingdom otherKingdom, out NonAggressionPactAgreement pactAgreement)
        {
            pactAgreement = Instance.Agreements.TryGetValue(new FactionPair { Faction1 = kingdom, Faction2 = otherKingdom }, out var pacts) ? pacts.OfType<NonAggressionPactAgreement>().First() : null;
            return pactAgreement != null;
        }
    }
}

namespace Diplomacy.DiplomaticAction.NonAggressionPact
{
    internal sealed class NonAggressionPactConditions
    {
        public static NonAggressionPactConditions Instance { get; } = new NonAggressionPactConditions();

        public List<TextObject> CanApplyExceptions(object item, bool forcePlayerCosts = true, bool bypassCosts = false) => null;

        public List<TextObject> CanApplyExceptions(Kingdom kingdom, Kingdom otherKingdom, bool forcePlayerCosts = false, bool bypassCosts = false) =>
            DiplomaticAgreementManager.HasNonAggressionPact(kingdom, otherKingdom, out _) ? new List<TextObject> { new TextObject("already a pact") } : new List<TextObject>();
    }

    internal abstract class AbstractDiplomaticAction
    {
        public static void Apply(Kingdom kingdom, Kingdom otherKingdom, bool forcePlayerCharacterCosts = false, bool bypassCosts = false, float? customDurationInDays = null, bool queryPlayer = true)
        {
            var action = new FormNonAggressionPactAction();
            action.AssessCosts(kingdom, otherKingdom, forcePlayerCharacterCosts);
            action.ApplyInternal(kingdom, otherKingdom, customDurationInDays);
        }
    }

    internal sealed class FormNonAggressionPactAction : AbstractDiplomaticAction
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void ApplyInternal(Kingdom proposingKingdom, Kingdom otherKingdom, float? customDurationInDays)
        {
            Ran.Note(this);
            DiplomaticAgreementManager.RegisterAgreement(proposingKingdom, otherKingdom,
                new NonAggressionPactAgreement(CampaignTime.Milliseconds(1000), CampaignTime.Milliseconds(2000), proposingKingdom, otherKingdom));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void AssessCosts(Kingdom proposingKingdom, Kingdom otherKingdom, bool forcePlayerCharacterCosts)
        {
            Ran.Note(this);
            if (forcePlayerCharacterCosts)
                Clan.PlayerClan.Influence -= 100;
        }
    }
}

namespace MCM.Implementation
{
    internal sealed class BaseJsonSettingsFormat
    {
        public bool Save(object settings, object directory, string filename)
        {
            Diplomacy.Ran.Note(this);
            return false;
        }
    }
}

namespace Diplomacy.Costs
{
    internal sealed class InfluenceCost
    {
        private readonly Clan _clan;
        public InfluenceCost(Clan clan) => _clan = clan;
        public void ApplyCost() => _clan.Influence -= 100;
    }

    internal static class DiplomacyCostCalculator
    {
        public static InfluenceCost DetermineCostForDeclaringWar(Kingdom kingdom, bool forcePlayerCharacterCosts = false) =>
            new InfluenceCost(forcePlayerCharacterCosts ? Clan.PlayerClan : null);

        public static GoldCost DetermineCostForSendingMessenger(Hero hero) => new GoldCost();
    }

    // The main hero pays 100.
    internal sealed class GoldCost
    {
        public void ApplyCost() => Hero.MainHero.Gold -= 100;
    }
}

namespace Diplomacy.DiplomaticAction.WarPeace
{
    internal sealed class DeclareWarConditions
    {
        public static DeclareWarConditions Instance { get; } = new DeclareWarConditions();

        public List<TextObject> CanApplyExceptions(object item, bool forcePlayerCosts = true, bool bypassCosts = false) => null;

        public List<TextObject> CanApplyExceptions(Kingdom kingdom, Kingdom otherKingdom, bool forcePlayerCosts = false, bool bypassCosts = false)
        {
            var reasons = new List<TextObject>();
            if (kingdom.IsAtWarWith(otherKingdom))
                reasons.Add(new TextObject("already at war"));
            if (forcePlayerCosts && !bypassCosts && Clan.PlayerClan.Influence < 100)
                reasons.Add(new TextObject("not enough influence"));
            return reasons;
        }
    }

    internal sealed class MakePeaceConditions
    {
        public static MakePeaceConditions Instance { get; } = new MakePeaceConditions();

        public List<TextObject> CanApplyExceptions(object item, bool forcePlayerCosts = true, bool bypassCosts = false) => null;

        public List<TextObject> CanApplyExceptions(Kingdom kingdom, Kingdom otherKingdom, bool forcePlayerCosts = false, bool bypassCosts = false) =>
            forcePlayerCosts && Clan.PlayerClan.Influence < 100 ? new List<TextObject> { new TextObject("not enough influence") } : new List<TextObject>();
    }

    public struct EliminationOnPeace
    {
        public bool KingdomMakingPeace, OtherKingdom;
    }

    internal sealed class KingdomPeaceAction
    {
        public static void ApplyPeace(Kingdom kingdomMakingPeace, Kingdom otherKingdom, int? dailyTribute = null, bool forcePlayerCharacterCosts = false,
            bool skipPlayerPrompts = false, bool skipBasicCosts = false)
        {
            Ran.Note(typeof(KingdomPeaceAction));
            // Without the prompts skipped, Diplomacy only opens a window.
            if (!skipPlayerPrompts || !kingdomMakingPeace.Enemies.Remove(otherKingdom) || !forcePlayerCharacterCosts || skipBasicCosts)
                return;
            Clan.PlayerClan.Influence -= 100;
        }

        internal static bool NoChoice;
        internal static EliminationOnPeace Ends;
        public static EliminationOnPeace ShouldKingdomsBeDestroyed(Kingdom kingdomMakingPeace, Kingdom otherKingdom) => Ends;

        internal static readonly List<string> Accepted = new List<string>();

        private static void ApplyPeaceInternal(Kingdom kingdomMakingPeace, Kingdom otherKingdom, bool isATie, bool skipPlayerPrompts, object diplomacyCost, int dailyPeaceTributeToPay,
            List<Town> fiefsToBeReturned, bool hasFiefsRemaining, EliminationOnPeace shouldBeDestroyed) => Ran.Note(typeof(KingdomPeaceAction));

        private static void AcceptPeace(Kingdom kingdomMakingPeace, Kingdom otherKingdom, object diplomacyCost, int dailyPeaceTributeToPay, List<Town> fiefsToBeReturned, EliminationOnPeace shouldBeDestroyed)
        {
            kingdomMakingPeace.Enemies.Remove(otherKingdom);
            Accepted.Add($"{kingdomMakingPeace.Name} {otherKingdom.Name} {diplomacyCost} {dailyPeaceTributeToPay} {fiefsToBeReturned.Count}");
        }

        private static (bool, string) IsDeclineAvailable(Kingdom kingdomMakingPeace, Kingdom otherKingdom) => (!NoChoice, NoChoice ? "no choice" : "");

        private static string GetPeaceInquiryText(Kingdom kingdomMakingPeace, Kingdom otherKingdom, bool isATie, object diplomacyCost, int dailyPeaceTributeToPay, List<Town> fiefsToBeReturned,
            bool hasFiefsRemaining, EliminationOnPeace shouldBeDestroyed) => kingdomMakingPeace.Name + " gives up";

        private static void GetNotificationInquiryTitleAndBody(Kingdom kingdomMakingPeace, Kingdom otherKingdom, bool isATie, object diplomacyCost, int dailyPeaceTributeToPay, List<Town> fiefsToBeReturned,
            bool hasFiefsRemaining, EliminationOnPeace shouldBeDestroyed, out TextObject inquiryBody, out TextObject inquiryTitle) =>
            (inquiryBody, inquiryTitle) = (new TextObject("you lost to " + otherKingdom.Name), new TextObject("Defeat"));
    }
}

namespace Diplomacy.Events
{
    internal readonly struct WarExhaustionInitializedEvent
    {
        public Kingdom Kingdom { get; }
        public Kingdom OtherKingdom { get; }
        public WarExhaustionInitializedEvent(Kingdom kingdom, Kingdom otherKingdom) => (Kingdom, OtherKingdom) = (kingdom, otherKingdom);
    }

    internal sealed class DiplomacyEvents
    {
        public static DiplomacyEvents Instance { get; } = new DiplomacyEvents();
        internal static readonly List<string> MapBar = new List<string>();
        internal void OnWarExhaustionInitialized(WarExhaustionInitializedEvent war) => MapBar.Add(war.Kingdom.Name + " " + war.OtherKingdom.Name);
        internal void OnPeaceProposalSent(Kingdom kingdom) => CooldownManager.TurnedDown.Add(kingdom);
    }
}

namespace Diplomacy.WarExhaustion
{
    internal readonly struct WarExhaustionRecord
    {
        [Flags] public enum VictoriousFactionType : byte { None = 0, Faction1 = 1, Faction2 = 2, Both = 3 }
        public enum ActiveQuestState : byte { None, HadActiveQuest, HasActiveQuest }

        public float Faction1Value { get; }
        public float Faction2Value { get; }
        public VictoriousFactionType VictoriousFaction { get; }
        public ActiveQuestState QuestState { get; }

        // Diplomacy has this one too.
        public WarExhaustionRecord(float faction1Value, float faction2Value, VictoriousFactionType victoriousFaction, bool hasActiveQuest, bool considerRangeLimits = true) => throw new InvalidOperationException();

        internal WarExhaustionRecord(float faction1Value, float faction2Value, VictoriousFactionType victoriousFaction, ActiveQuestState activeQuest, bool considerRangeLimits = true)
        {
            // Diplomacy limits the scores again when asked to.
            if (considerRangeLimits)
                throw new InvalidOperationException("limited twice");
            (Faction1Value, Faction2Value, VictoriousFaction, QuestState) = (faction1Value, faction2Value, victoriousFaction, activeQuest);
        }

        public override string ToString() => $"{Faction1Value} {Faction2Value} {VictoriousFaction} {QuestState}";
    }

    internal sealed class WarExhaustionManager
    {
        internal sealed class Kingdoms
        {
            public string Key { get; }
            public bool ReversedKeyOrder { get; }

            public Kingdoms(Kingdom kingdom1, Kingdom kingdom2)
            {
                ReversedKeyOrder = kingdom1.Id > kingdom2.Id;
                Key = ReversedKeyOrder ? kingdom2.Id + "+" + kingdom1.Id : kingdom1.Id + "+" + kingdom2.Id;
            }
        }

        internal Dictionary<string, WarExhaustionRecord> _warExhaustionScores = new Dictionary<string, WarExhaustionRecord>(), _warExhaustionRates = new Dictionary<string, WarExhaustionRecord>();
        internal Dictionary<string, List<EventRecords.WarExhaustionEventRecord>> _warExhaustionEventRecords = new Dictionary<string, List<EventRecords.WarExhaustionEventRecord>>();
        public static WarExhaustionManager Instance { get; internal set; }
    }
}

namespace Diplomacy.WarExhaustion.EventRecords
{
    internal abstract class WarExhaustionEventRecord
    {
        protected readonly CampaignTime _eventDate;
        protected readonly int _faction1Value, _faction2Value;
        protected readonly float _faction1ExhaustionValue, _faction2ExhaustionValue;

        protected WarExhaustionEventRecord(CampaignTime eventDate, int faction1Value, float faction1ExhaustionValue, int faction2Value, float faction2ExhaustionValue) =>
            (_eventDate, _faction1Value, _faction1ExhaustionValue, _faction2Value, _faction2ExhaustionValue) = (eventDate, faction1Value, faction1ExhaustionValue, faction2Value, faction2ExhaustionValue);

        public override string ToString() => $"{_eventDate.ToMilliseconds} {_faction1Value} {_faction1ExhaustionValue} {_faction2Value} {_faction2ExhaustionValue}";
    }

    internal sealed class SiegeRecord : WarExhaustionEventRecord
    {
        private readonly Settlement _eventRelatedSettlement;
        private readonly TextObject _faction1RelatedPartyName, _faction2RelatedPartyName;
        private readonly bool _yieldsDiminishingReturns;

        public SiegeRecord(CampaignTime date, Settlement settlement, int value1, float exhaustion1, int value2, float exhaustion2, TextObject party1, TextObject party2, bool diminished) : base(date, value1, exhaustion1, value2, exhaustion2) =>
            (_eventRelatedSettlement, _faction1RelatedPartyName, _faction2RelatedPartyName, _yieldsDiminishingReturns) = (settlement, party1, party2, diminished);

        public override string ToString() => $"siege {base.ToString()} {_eventRelatedSettlement?.Name} [{_faction1RelatedPartyName}] [{_faction2RelatedPartyName}] {_yieldsDiminishingReturns}";
    }

    internal sealed class OccupiedRecord : WarExhaustionEventRecord
    {
        private readonly Kingdom _faction1, _faction2;
        private readonly bool _yieldsDiminishingReturns = false;

        public OccupiedRecord(CampaignTime date, int value1, float exhaustion1, int value2, float exhaustion2, Kingdom faction1, Kingdom faction2) : base(date, value1, exhaustion1, value2, exhaustion2) =>
            (_faction1, _faction2) = (faction1, faction2);

        public override string ToString() => $"occupied {base.ToString()} {_faction1?.Name} {_faction2?.Name} {_yieldsDiminishingReturns}";
    }

    internal sealed class HeroPerishedRecord : WarExhaustionEventRecord
    {
        internal enum Detail { None, Murdered, Battle = 4 }

        private readonly Hero _hero;
        private readonly Detail _deathDetail;

        public HeroPerishedRecord(CampaignTime date, Hero hero, int value1, float exhaustion1, int value2, float exhaustion2, Detail detail) : base(date, value1, exhaustion1, value2, exhaustion2) => (_hero, _deathDetail) = (hero, detail);

        public override string ToString() => $"death {base.ToString()} {_hero.Name} {_deathDetail}";
    }
}

namespace Diplomacy.DiplomaticAction.GenericConditions
{
    internal sealed class HasAuthorityCondition
    {
        public bool ApplyCondition(Kingdom kingdom, Kingdom otherKingdom, out TextObject textObject, bool forcePlayerCosts = false, bool bypassCosts = false)
        {
            Ran.Note(this);
            textObject = null;
            return true;
        }
    }
}

namespace Diplomacy.Patches
{
    internal sealed class MBBannerEditorGauntletScreenPatch
    {
        private static bool SetColorsPrefix(Clan ____clan, object ____bannerEditorLayer)
        {
            Ran.Note(typeof(MBBannerEditorGauntletScreenPatch));
            return false;
        }
    }
}

namespace Diplomacy.Actions
{
    internal sealed class GrantFiefAction
    {
        public static bool CanGrantFief(Clan targetClan, out string reason)
        {
            Ran.Note(typeof(GrantFiefAction));
            reason = targetClan == null ? null : targetClan == Clan.PlayerClan ? "your own clan" : targetClan.IsMinorFaction || targetClan.IsUnderMercenaryService ? "mercenaries" : null;
            return reason == null;
        }

        public static void Apply(Settlement settlement, Clan grantedClan) => settlement.OwnerClan = grantedClan;
    }

    internal static class GiveGoldToClanAction
    {
        internal static void ApplyFromHeroToClan(Clan clan, int amount) => GiveGoldToClan(amount, clan);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void GiveGoldToClan(int gold, Clan clan)
        {
            Ran.Note(typeof(GiveGoldToClanAction));
            if (clan?.Leader.IsCommander == true)
                clan.Leader.Gold += gold;
        }
    }

    internal sealed class ReturnFiefAction
    {
        public static bool CanReturnFief(Settlement settlement, Kingdom targetKingdom, out string reason)
        {
            reason = settlement.OwnerClan != Clan.PlayerClan ? "not your fief" : null;
            return reason == null;
        }

        public static void Apply(Settlement settlement, Kingdom targetKingdom) => settlement.OwnerClan = FiefProvenanceManager.Instance.GetDispossessedClan(settlement, targetKingdom) ?? targetKingdom.RulingClan;
    }
}

namespace Diplomacy.CivilWar
{
    internal sealed class RebelFactionManager
    {
        public static RebelFactionManager Instance { get; internal set; } = new RebelFactionManager();
        public Dictionary<Kingdom, List<Factions.RebelFaction>> RebelFactions { get; private set; } = new Dictionary<Kingdom, List<Factions.RebelFaction>>();
        public List<Kingdom> DeadRebelKingdoms { get; private set; } = new List<Kingdom>();
        public Dictionary<Kingdom, CampaignTime> LastCivilWar { get; private set; } = new Dictionary<Kingdom, CampaignTime>();

        public static List<Factions.RebelFaction> Of(Kingdom kingdom) => Instance.RebelFactions.TryGetValue(kingdom, out var factions) ? factions : Instance.RebelFactions[kingdom] = new List<Factions.RebelFaction>();

        public static void DestroyRebelFaction(Factions.RebelFaction rebelFaction, bool rebelKingdomSurvived = false)
        {
            if (rebelFaction.AtWar)
            {
                Instance.LastCivilWar[rebelFaction.ParentKingdom] = CampaignTime.Now;
                if (rebelKingdomSurvived)
                    Instance.LastCivilWar[rebelFaction.RebelKingdom] = CampaignTime.Now;
                else
                    Instance.DeadRebelKingdoms.Add(rebelFaction.RebelKingdom);
            }
            Of(rebelFaction.ParentKingdom).Remove(rebelFaction);
        }
    }

    internal static class FactionNameInquiry
    {
        internal static Action<TextObject> Named;
        public static void ShowForFaction(TextObject currentName, Action<TextObject> onNamed) => Show(null, null, currentName, onNamed, true);

        public static void Show(TextObject title, TextObject description, TextObject currentName, Action<TextObject> onNamed, bool canCancel)
        {
            Ran.Note(typeof(FactionNameInquiry));
            Named = onNamed;
        }
    }

    // Diplomacy's records of recruitment attempts: cooldown from the start, pledge on success.
    internal sealed class FactionRecruitmentRecord
    {
        private readonly Clan _clan;
        private readonly Hero _leader;
        private readonly Factions.RebelFaction _faction;
        private readonly CampaignTime _cooldownUntil;
        private CampaignTime _pledgeUntil;
        private bool _resolved;
        private readonly float _bonus;
        private readonly float _pledgeDuration;

        public Clan Clan => _clan;
        public Hero Leader => _leader;
        public Factions.RebelFaction Faction => _faction;
        public CampaignTime CooldownUntil => _cooldownUntil;
        public CampaignTime PledgeUntil => _pledgeUntil;
        public float Bonus => _bonus;
        public bool Resolved => _resolved;

        public FactionRecruitmentRecord(Clan clan, Factions.RebelFaction faction, float bonus, float cooldownDays, float pledgeDays)
        {
            (_clan, _leader, _faction, _bonus, _pledgeDuration) = (clan, clan?.Leader, faction, bonus, pledgeDays);
            _cooldownUntil = CampaignTime.DaysFromNow(cooldownDays);
        }

        public void Resolve(bool pledged)
        {
            _resolved = true;
            if (pledged)
                _pledgeUntil = CampaignTime.DaysFromNow(_pledgeDuration);
        }

        public void EndPledge() => _pledgeUntil = CampaignTime.Zero;
    }

    internal sealed class FactionRecruitmentManager
    {
        internal List<FactionRecruitmentRecord> _records = new List<FactionRecruitmentRecord>();
        public static FactionRecruitmentManager Instance { get; internal set; } = new FactionRecruitmentManager();

        public int GetCooldownDaysRemaining(Clan clan)
        {
            var record = _records.FirstOrDefault(r => r.Clan == clan);
            return record == null ? 0 : Math.Max(0, (int)Math.Ceiling(record.CooldownUntil.ToDays - CampaignTime.Now.ToDays));
        }

        public int GetPledgeDaysRemaining(Clan clan, Factions.RebelFaction faction)
            => HasActivePledge(clan, faction) ? (int)Math.Ceiling(_records.First(r => r.Clan == clan && r.Faction == faction).PledgeUntil.ToDays - CampaignTime.Now.ToDays) : 0;

        public bool HasActivePledge(Clan clan, Factions.RebelFaction faction) => GetPledgedFaction(clan) == faction;

        public Factions.RebelFaction GetPledgedFaction(Clan clan)
        {
            var record = _records.FirstOrDefault(r => r.Clan == clan);
            return record != null && record.PledgeUntil.ToDays > CampaignTime.Now.ToDays && IsPledgeValid(record) ? record.Faction : null;
        }

        // Diplomacy's own check, which asks for the recruiting player's Clan.PlayerClan.
        private static bool IsPledgeValid(FactionRecruitmentRecord record)
        {
            Ran.Note(typeof(FactionRecruitmentManager));
            if (record == null)
                return false;
            var clan = record.Clan;
            var faction = record.Faction;
            return faction != null && !faction.ParentKingdom.IsEliminated && clan.Leader == record.Leader && !clan.IsMinorFaction
                   && faction.Clans.Contains(clan) && faction.SponsorClan == Clan.PlayerClan
                   && RebelFactionManager.Of(faction.ParentKingdom).Contains(faction)
                   && Actions.JoinFactionAction.IsEligibleMember(clan, faction);
        }

        public bool HasPendingAttempt(Clan clan) => _records.Any(r => r.Clan == clan && !r.Resolved);

        public FactionRecruitmentRecord StartAttempt(Clan clan, Factions.RebelFaction faction, float bonus, float cooldownDays, float pledgeDays)
        {
            _records.RemoveAll(r => r.Clan == clan);
            var record = new FactionRecruitmentRecord(clan, faction, bonus, cooldownDays, pledgeDays);
            _records.Add(record);
            return record;
        }

        public bool IsPendingAttempt(FactionRecruitmentRecord record) => record != null && !record.Resolved && _records.Contains(record);

        public void Cleanup()
        {
            Ran.Note(typeof(FactionRecruitmentManager));
            foreach (var record in _records.Where(r => !IsPledgeValid(r)))
                record.EndPledge();
            _records.RemoveAll(r => r.Resolved && r.CooldownUntil.ToDays <= CampaignTime.Now.ToDays && r.PledgeUntil.ToDays <= CampaignTime.Now.ToDays);
        }
    }
}

namespace Diplomacy.CivilWar.Scoring
{
    internal sealed class RebelFactionScoringModel
    {
        public const float RequiredScore = 100f;
        public static ExplainedNumber GetDemandScore(Clan clan, Factions.RebelFaction rebelFaction) => new ExplainedNumber(clan?.CurrentTotalStrength ?? 0f);
    }
}

namespace Diplomacy.CivilWar.Factions
{
    public enum RebelDemandType { Secession, Abdication }

    internal abstract class RebelFaction
    {
        private List<Clan> _participatingClans;
        public Clan SponsorClan { get; private set; }
        public Kingdom ParentKingdom { get; private set; }
        public Kingdom RebelKingdom { get; private set; }
        public bool AtWar { get; set; }
        public CampaignTime DateStarted { get; private set; }
        public TextObject Name { get; private set; }
        public Dictionary<Town, Clan> OriginalFiefOwners { get; private set; }
        public abstract RebelDemandType RebelDemandType { get; }
        public List<Clan> Clans => new List<Clan>(_participatingClans);
        public TextObject DemandDescription => new TextObject("They demand " + RebelDemandType + ".");

        public float FactionStrength
        {
            get
            {
                Ran.Note(typeof(RebelFaction), "get_FactionStrength");
                return _participatingClans.Sum(clan => clan.CurrentTotalStrength);
            }
        }

        public float LoyalistStrength
        {
            get
            {
                Ran.Note(typeof(RebelFaction), "get_LoyalistStrength");
                return ParentKingdom.CurrentTotalStrength - _participatingClans.Sum(clan => clan.CurrentTotalStrength);
            }
        }

        protected RebelFaction(Clan sponsorClan)
        {
            (_participatingClans, SponsorClan, ParentKingdom, DateStarted) = (new List<Clan> { sponsorClan }, sponsorClan, sponsorClan.Kingdom, CampaignTime.Now);
            (Name, OriginalFiefOwners) = (new TextObject("made up"), new Dictionary<Town, Clan>());
        }

        public void StartRebellion(Kingdom rebelKingdom) => (AtWar, RebelKingdom) = (true, rebelKingdom);

        public void Rename(TextObject name) => Name = name;

        public void AddClan(Clan clan)
        {
            if (clan != null && !_participatingClans.Contains(clan))
                _participatingClans.Add(clan);
        }

        public void RemoveClan(Clan clan)
        {
            if (!_participatingClans.Contains(clan))
                return;
            if (_participatingClans.Count == 1)
            {
                RebelFactionManager.DestroyRebelFaction(this);
                return;
            }
            _participatingClans.Remove(clan);
            if (clan == SponsorClan)
                (SponsorClan, Name) = (_participatingClans[0], new TextObject("made up"));
        }

        public virtual void EnforceFailure()
        {
            Ran.Note(typeof(RebelFaction));
            Home();
        }

        public void EnforceSuccess()
        {
            Ran.Note(typeof(RebelFaction));
            ApplyDemand();
        }

        protected abstract void ApplyDemand();

        // The rebels' clans go back and their kingdom is gone.
        protected void Home()
        {
            foreach (var clan in Clans)
                clan.Kingdom = ParentKingdom;
            if (RebelKingdom != null)
                RebelKingdom.IsEliminated = true;
            RebelFactionManager.DestroyRebelFaction(this);
        }

        protected TextObject GetPlayerParticipationText(bool success) => new TextObject(!_participatingClans.Contains(Clan.PlayerClan) ? "" : success ? "You won." : "You lost.");
    }

    internal sealed class SecessionFaction : RebelFaction
    {
        public SecessionFaction(Clan sponsorClan) : base(sponsorClan) { }
        public override RebelDemandType RebelDemandType => RebelDemandType.Secession;
        protected override void ApplyDemand() => RebelFactionManager.DestroyRebelFaction(this, true);
    }

    internal sealed class AbdicationFaction : RebelFaction
    {
        public AbdicationFaction(Clan sponsorClan) : base(sponsorClan) { }
        public override RebelDemandType RebelDemandType => RebelDemandType.Abdication;
        protected override void ApplyDemand() => Home();
    }
}

namespace Diplomacy.CivilWar.Actions
{
    using Factions;
    using Diplomacy.CivilWar.Scoring;

    internal sealed class CreateFactionAction
    {
        public static void Apply(RebelFaction rebelFaction)
        {
            Ran.Note(typeof(CreateFactionAction));
            RebelFactionManager.Of(rebelFaction.ParentKingdom).Add(rebelFaction);
            rebelFaction.SponsorClan.Influence -= 100;
        }

        public static bool CanApply(Clan clan, RebelDemandType? demandType, out TextObject reason) => (reason = CanApply(clan, demandType).FirstOrDefault()) == null;

        public static IEnumerable<TextObject> CanApply(Clan clan, RebelDemandType? demandType)
        {
            if (clan == clan.Kingdom.RulingClan)
                yield return new TextObject("a ruler");
            if (demandType == RebelDemandType.Abdication && RebelFactionManager.Of(clan.Kingdom).Any(faction => faction.RebelDemandType == RebelDemandType.Abdication))
                yield return new TextObject("only one");
        }
    }

    internal sealed class JoinFactionAction
    {
        internal static bool IsEligibleMember(Clan clan, RebelFaction rebelFaction) =>
            clan != null && rebelFaction != null && clan.Kingdom == rebelFaction.ParentKingdom && !clan.IsMinorFaction && !clan.IsUnderMercenaryService;

        public static bool CanApply(Clan clan, RebelFaction rebelFaction, out TextObject reason) => (reason = CanApply(clan, rebelFaction).FirstOrDefault()) == null;

        public static IEnumerable<TextObject> CanApply(Clan clan, RebelFaction rebelFaction)
        {
            if (clan.Kingdom != rebelFaction.ParentKingdom)
                yield return new TextObject("another kingdom");
            if (rebelFaction.Clans.Contains(clan))
                yield return new TextObject("already in it");
        }
    }

    internal sealed class StartRebellionAction
    {
        public static void Apply(RebelFaction rebelFaction)
        {
            Ran.Note(typeof(StartRebellionAction));
            var rebels = new Kingdom { Name = rebelFaction.Name + " (Rebels)", RulingClan = rebelFaction.SponsorClan };
            rebelFaction.StartRebellion(rebels);
            foreach (var clan in rebelFaction.Clans)
                clan.Kingdom = rebels;
        }
    }

    // Player recruitment as Diplomacy 1.5.4 wrote it: the score is the clan's strength, the pledge keeps a clan in its faction.
    internal static class RecruitFactionSupportAction
    {
        public static bool CanRecruit(Clan clan, RebelFaction faction, out TextObject reason, bool checkCooldown = true)
        {
            reason = TextObject.GetEmpty();
            if (!Settings.Instance!.EnablePlayerFactionRecruitment)
                reason = new TextObject("Player faction recruitment is disabled.");
            else if (faction.SponsorClan != Clan.PlayerClan || faction.SponsorClan.Leader != Hero.MainHero)
                reason = new TextObject("You must lead this faction to recruit supporters.");
            else if (faction.AtWar || RebelFactionManager.Of(faction.ParentKingdom).Any(f => f.AtWar))
                reason = new TextObject("Recruitment is only available while your faction is gathering support.");
            else if (clan == null || clan.Leader == null)
                reason = new TextObject("This clan has no leader to approach.");
            else if (clan.Kingdom != faction.ParentKingdom)
                reason = new TextObject("This clan belongs to a different kingdom.");
            else if (clan.IsMinorFaction)
                reason = new TextObject("Minor factions cannot be recruited into a rebel faction.");
            else if (clan.Leader.IsPrisoner)
                reason = new TextObject("This clan's leader is a prisoner and cannot pledge support.");
            else if (checkCooldown && FactionRecruitmentManager.Instance!.HasPendingAttempt(clan))
                reason = new TextObject("You are already making your case to this clan.");
            else if (checkCooldown && FactionRecruitmentManager.Instance!.GetCooldownDaysRemaining(clan) > 0)
                reason = new TextObject("You must wait " + FactionRecruitmentManager.Instance!.GetCooldownDaysRemaining(clan) + " more days before approaching this clan again.");
            else if (!JoinFactionAction.CanApply(clan, faction, out var joinReason))
                reason = joinReason;
            return reason.IsEmpty();
        }

        public static float GetSupport(Clan clan, RebelFaction faction) => RebelFactionScoringModel.GetDemandScore(clan, faction).ResultNumber;

        public static bool CanSeekSupport(float score, out TextObject reason)
        {
            reason = TextObject.GetEmpty();
            if (score >= RebelFactionScoringModel.RequiredScore)
                return true;
            return score + Settings.Instance!.FactionRecruitmentPersuasionBonus >= RebelFactionScoringModel.RequiredScore && CanPay(out reason);
        }

        public static bool CanSeekSupport(Clan clan, RebelFaction faction, out TextObject reason) =>
            CanRecruit(clan, faction, out reason) && CanSeekSupport(GetSupport(clan, faction), out reason);

        private static bool CanPay(out TextObject reason)
        {
            reason = TextObject.GetEmpty();
            if (Clan.PlayerClan.Influence >= Settings.Instance!.FactionRecruitmentInfluenceCost)
                return true;
            reason = new TextObject("Not enough influence!");
            return false;
        }

        public static bool CanPersuade(Clan clan, RebelFaction faction, out TextObject reason)
        {
            reason = TextObject.GetEmpty();
            if (!CanRecruit(clan, faction, out reason))
                return false;
            var score = GetSupport(clan, faction);
            if (score >= RebelFactionScoringModel.RequiredScore)
                reason = new TextObject("This clan already supports your demand. Ask for its support directly.");
            else if (score + Settings.Instance!.FactionRecruitmentPersuasionBonus < RebelFactionScoringModel.RequiredScore)
                reason = new TextObject("This clan is too opposed to your demand. Improve its reasons to support you before trying persuasion.");
            else
                return CanPay(out reason);
            return reason.IsEmpty();
        }

        public static bool TryAskForSupport(Clan clan, RebelFaction faction, out TextObject reason)
        {
            Ran.Note(typeof(RecruitFactionSupportAction));
            reason = TextObject.GetEmpty();
            if (!CanRecruit(clan, faction, out reason))
                return false;
            if (GetSupport(clan, faction) < RebelFactionScoringModel.RequiredScore)
            {
                reason = new TextObject("I am not ready to support your demand. You will have to convince me.");
                return false;
            }
            var record = FactionRecruitmentManager.Instance!.StartAttempt(clan, faction, 0f,
                Settings.Instance!.FactionRecruitmentCooldownInDays, Settings.Instance!.FactionRecruitmentPledgeInDays);
            faction.AddClan(clan);
            record.Resolve(true);
            return true;
        }

        public static FactionRecruitmentRecord TryBeginPersuasion(Clan clan, RebelFaction faction, out TextObject reason)
        {
            Ran.Note(typeof(RecruitFactionSupportAction));
            reason = TextObject.GetEmpty();
            if (!CanPersuade(clan, faction, out reason))
                return null;
            Clan.PlayerClan.Influence -= Settings.Instance!.FactionRecruitmentInfluenceCost;
            return FactionRecruitmentManager.Instance!.StartAttempt(clan, faction, Settings.Instance!.FactionRecruitmentPersuasionBonus,
                Settings.Instance!.FactionRecruitmentCooldownInDays, Settings.Instance!.FactionRecruitmentPledgeInDays);
        }

        public static bool TryCompletePersuasion(FactionRecruitmentRecord record, bool persuaded, out TextObject reason)
        {
            Ran.Note(typeof(RecruitFactionSupportAction));
            reason = new TextObject("You have not convinced me. My clan will not join your faction.");
            if (record == null || !FactionRecruitmentManager.Instance!.IsPendingAttempt(record))
                return false;
            record.Resolve(false);
            if (!CanRecruit(record.Clan, record.Faction, out var refusal, checkCooldown: false) || record.Clan.Leader != record.Leader)
            {
                reason = refusal.IsEmpty() ? new TextObject("Circumstances have changed. This clan can no longer be recruited.") : refusal;
                return false;
            }
            if (!persuaded || GetSupport(record.Clan, record.Faction) + record.Bonus < RebelFactionScoringModel.RequiredScore)
                return false;
            record.Faction.AddClan(record.Clan);
            record.Resolve(true);
            return true;
        }
    }
}

namespace Diplomacy.Patches
{
    internal sealed class RebelKingdomPatches
    {
        private static bool HandleThroneAbdication(Kingdom kingdom)
        {
            Ran.Note(typeof(RebelKingdomPatches));
            return true;
        }
    }
}

namespace Diplomacy.ViewModel
{
    internal sealed class RebelFactionsVM : TaleWorlds.Library.ViewModel
    {
        public override void RefreshValues() => Ran.Note(this);
    }

    internal sealed class RebelFactionItemVM : TaleWorlds.Library.ViewModel
    {
        public RebelFactionItemVM() : this(new CivilWar.Factions.SecessionFaction(new Clan { Kingdom = new Kingdom() })) { }
        public RebelFactionItemVM(CivilWar.Factions.RebelFaction rebelFaction) => RebelFaction = rebelFaction;
        public CivilWar.Factions.RebelFaction RebelFaction { get; }

        public void OnJoin()
        {
            Ran.Note(this);
            RebelFaction.AddClan(Clan.PlayerClan);
        }

        public void OnLeave()
        {
            Ran.Note(this);
            RebelFaction.RemoveClan(Clan.PlayerClan);
        }

        public void OnRename() => Ran.Note(this);
    }
}

namespace Diplomacy.Messengers
{
    internal sealed class MessengerManager
    {
        internal static int Hours = 10;
        internal static bool OnTheMap = true;
        private static readonly List<string> Accidents = new List<string> { "The messenger got lost." };

        public static int GetHourToArrive(Hero hero) => Hours;
        public static bool IsTargetHeroAvailableNow(Hero targetHero) => targetHero.PartyBelongedTo?.MapEvent == null;
        private static bool IsPlayerHeroAvailable() => OnTheMap;

        public static bool CanSendMessengerWithCost(Hero targetHero, Costs.GoldCost diplomacyCost)
        {
            Ran.Note(typeof(MessengerManager));
            return true;
        }

        public static bool CanSendMessengerWithCost(Hero targetHero, Costs.GoldCost diplomacyCost, out TextObject exception)
        {
            Ran.Note(typeof(MessengerManager));
            exception = targetHero == null || Hero.MainHero.Gold >= 100 ? null : new TextObject("Not enough gold!");
            return exception == null;
        }
    }
}

namespace Diplomacy.ViewModel
{
    internal sealed class GrantFiefItemVM
    {
        public Settlement Settlement { get; internal set; } = new Settlement();
    }

    internal sealed class GrantFiefVM
    {
        internal Hero _targetHero = new Hero { Clan = new Clan() };
        internal Action _onComplete = () => { };
        public GrantFiefItemVM SelectedSettlementItem { get; } = new GrantFiefItemVM();
        public void OnGrantFief() => Ran.Note(this);
    }

    internal sealed class ReturnFiefVM
    {
        internal Kingdom _targetKingdom = new Kingdom();
        internal Action _onComplete = () => { };
        public GrantFiefItemVM SelectedSettlementItem { get; } = new GrantFiefItemVM();
        public void OnGrantFief() => Ran.Note(this);
    }

    internal sealed class DonateGoldVM
    {
        private readonly Clan _clan;
        private readonly Action _onFinalize;
        public DonateGoldVM() : this(new Clan(), () => { }) { }
        public DonateGoldVM(Clan clan, Action onFinalize) => (_clan, _onFinalize) = (clan, onFinalize);
        public int IntValue { get; set; }

        private void ExecutePropose()
        {
            Ran.Note(this);
            if (IntValue > 0)
                Actions.GiveGoldToClanAction.ApplyFromHeroToClan(_clan, IntValue);
            _onFinalize();
        }
    }
}

namespace Diplomacy.ViewModelMixin
{
    internal sealed class HintViewModel
    {
        public readonly string Text;
        public HintViewModel() => Text = "";
        public HintViewModel(TextObject hintText, string uniqueName = null) => Text = hintText.ToString();
    }

    internal sealed class KingdomTruceItemVMMixin
    {
        private readonly Kingdom _faction1 = Own, _faction2 = Other;
        public static Kingdom Own = new Kingdom(), Other = new Kingdom();
        public bool IsDirectActionEnabled { get; set; }
        public HintViewModel DirectActionHint { get; set; }
        public bool IsNonAggressionPactAvailable { get; set; }
        public HintViewModel NonAggressionPactHint { get; set; }
        public bool IsReturnFiefAvailable { get; set; }
        public HintViewModel ReturnFiefHint { get; set; }

        private void UpdateActionAvailability()
        {
            Ran.Note(this);
            IsDirectActionEnabled = IsNonAggressionPactAvailable = true;
            DirectActionHint = NonAggressionPactHint = new HintViewModel();
        }

        // Diplomacy's own refresh calls it after the other one.
        private void UpdateReturnFiefAvailability()
        {
            Ran.Note(this);
            IsReturnFiefAvailable = true;
            ReturnFiefHint = new HintViewModel();
        }

        public void ExecuteDirectAction() => Ran.Note(this);
        public void ProposeNonAggressionPact() => Ran.Note(this);
        public void ExecuteReturnFief() => Ran.Note(this);
    }

    internal sealed class KingdomWarItemVMMixin
    {
        private readonly Kingdom _faction2 = KingdomTruceItemVMMixin.Other;
        public bool IsDirectActionEnabled { get; set; }
        public HintViewModel DirectActionHint { get; set; }

        private void UpdateActionAvailability()
        {
            Ran.Note(this);
            IsDirectActionEnabled = true;
            DirectActionHint = new HintViewModel();
        }

        public void ExecuteDirectAction() => Ran.Note(this);
    }

    internal sealed class KingdomClanVMMixin
    {
        public void GrantFief() => Ran.Note(this);
        public void DonateGold() => Ran.Note(this);
    }

    internal sealed class EncyclopediaHeroPageVMMixin
    {
        private readonly Hero _hero;
        public EncyclopediaHeroPageVMMixin() : this(new Hero()) { }
        internal EncyclopediaHeroPageVMMixin(Hero hero) => _hero = hero;
        public void GrantFief() => Ran.Note(this);
        public void SendMessenger() => Ran.Note(this);
    }

    internal sealed class KingdomManagementVMMixin { public void ExecuteShowFactions() => Ran.Note(this); }
    internal sealed class EncyclopediaFactionPageVMMixin { public void OpenFactions() => Ran.Note(this); }
}
