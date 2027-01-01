using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.BarterSystem.Barterables;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using static DiplomacyCoopCompat.Patches.Kind;

namespace DiplomacyCoopCompat
{
    // Diplomacy changes the world directly, and in co-op only the server may do that. So on a player's PC in a session its
    // hourly and daily parts don't run and its buttons are grey or ask the server. Every patch does nothing in single player.
    internal static class Patches
    {
        internal enum Side { Pc, Server, Both }

        // Not Harmony's own enum: the server's game reads all types of a module before it can find Harmony, and one that holds a value of
        // Harmony's ends the server.
        internal enum Kind { Prefix, Postfix, Transpiler, Finalizer }

        private const string Behaviors = "Diplomacy.CampaignBehaviors.", Mixins = "Diplomacy.ViewModelMixin.", Windows = "Diplomacy.ViewModel.";

        private static readonly (string Target, Side Side, Kind Kind, string Patch)[] Hooks =
        {
            ("Diplomacy.SubModule.OnGameStart", Side.Pc, Prefix, nameof(BeforeGameStart)),
            ("Diplomacy.SubModule.OnGameStart", Side.Pc, Postfix, nameof(GameStartedPostfix)),

            // Their saved data (SyncData) still loads, so nothing is lost. MidSettlementRepairBehavior stays: it only fills a
            // value that both sides work out alike.
            (Behaviors + "KingdomRulerRepairBehavior.RegisterEvents", Side.Pc, Prefix, nameof(NotOnPc)),
            (Behaviors + "CivilWarBehavior.RegisterEvents", Side.Pc, Prefix, nameof(NotOnPc)),
            (Behaviors + "DiplomaticAgreementBehavior.RegisterEvents", Side.Pc, Prefix, nameof(NotOnPc)),
            (Behaviors + "ExpansionismBehavior.RegisterEvents", Side.Pc, Prefix, nameof(NotOnPc)),
            (Behaviors + "CooldownBehavior.RegisterEvents", Side.Pc, Prefix, nameof(NotOnPc)),
            (Behaviors + "FiefProvenanceBehavior.RegisterEvents", Side.Pc, Prefix, nameof(NotOnPc)),
            // Faction recruitment's dialogue registers on the PC: the talk runs there, and its changes go to the server.
            (Behaviors + "MaintainInfluenceBehavior.RegisterEvents", Side.Pc, Prefix, nameof(NotOnPc)),
            (Behaviors + "WarExhaustionBehavior.RegisterEvents", Side.Pc, Prefix, nameof(NotOnPc)),
            // A battle's end calls these before the game's own listeners, and an error in one would stop those.
            (Behaviors + "WarExhaustionBehavior.OnDailyTick", Side.Server, Finalizer, nameof(OnlyLogFinalizer)),
            (Behaviors + "WarExhaustionBehavior.OnRaidCompleted", Side.Server, Finalizer, nameof(OnlyLogFinalizer)),
            (Behaviors + "WarExhaustionBehavior.OnMapEventEnded", Side.Server, Finalizer, nameof(OnlyLogFinalizer)),
            (Behaviors + "WarExhaustionBehavior.OnPrisonerTaken", Side.Server, Finalizer, nameof(OnlyLogFinalizer)),
            (Behaviors + "WarExhaustionBehavior.OnHeroKilled", Side.Server, Finalizer, nameof(OnlyLogFinalizer)),
            // The bar on the map: a server has no map screen, and a PC first has to hear whether the server counts it.
            (Behaviors + "UIBehavior.RegisterEvents", Side.Server, Prefix, nameof(NotOnServer)),
            (Behaviors + "UIBehavior.AddUIElements", Side.Pc, Prefix, nameof(OnceTheServerAnswered)),
            // Off on the server too: a messenger's arrival opens a talk with the server's own hero. Messengers.cs does its work there.
            (Behaviors + "MessengerBehavior.RegisterEvents", Side.Both, Prefix, nameof(NotInCoop)),
            // Diplomacy also calls this from its patch on the game's Kingdom.AddDecision.
            // On the server it must not pick the heir of a player who died as a ruler: Coop asks the player.
            (Behaviors + "KingdomRulerRepairBehavior.EnsureRuler", Side.Both, Prefix, nameof(OnlyReportRuler)),

            ("Diplomacy.DiplomaticAction.WarPeace.KingdomPeaceAction.ApplyPeace", Side.Pc, Prefix, nameof(NotOnPc)),
            // A dedicated server answers every question with yes by itself.
            ("Diplomacy.DiplomaticAction.WarPeace.KingdomPeaceAction.ApplyPeaceInternal", Side.Server, Prefix, nameof(ThePlayerIsAskedForPeace)),
            // The game's own Done button runs instead, the way Coop knows it.
            ("Diplomacy.Patches.MBBannerEditorGauntletScreenPatch.SetColorsPrefix", Side.Pc, Prefix, nameof(GameBannerDone)),
            // Every player's hero counts as a human player's in Coop, so a member would pass for the ruler.
            ("Diplomacy.DiplomaticAction.GenericConditions.HasAuthorityCondition.ApplyCondition", Side.Both, Postfix, nameof(OnlyTheRulerPostfix)),

            // MCM would write the server's settings into the player's own file, and on a server its defaults over a host's file
            // with a mistake in it, before this module can refuse the file.
            ("MCM.Implementation.BaseJsonSettingsFormat.Save", Side.Both, Prefix, nameof(OwnFileStays)),

            // Rebel factions and civil wars. Coop doesn't send how strong a clan is, so a PC shows the server's numbers.
            ("Diplomacy.CivilWar.Factions.RebelFaction.get_FactionStrength", Side.Pc, Prefix, nameof(RebelsAsCounted)),
            ("Diplomacy.CivilWar.Factions.RebelFaction.get_LoyalistStrength", Side.Pc, Prefix, nameof(LoyalistsAsCounted)),
            ("Diplomacy.CivilWar.Factions.RebelFaction.EnforceSuccess", Side.Server, Postfix, nameof(EndedPostfix)),
            ("Diplomacy.CivilWar.Factions.RebelFaction.EnforceFailure", Side.Server, Postfix, nameof(EndedPostfix)),
            ("Diplomacy.CivilWar.Actions.CreateFactionAction.Apply", Side.Pc, Prefix, nameof(AskToCreateFaction)),
            ("Diplomacy.CivilWar.Actions.StartRebellionAction.Apply", Side.Both, Prefix, nameof(AskToRebel)),
            // It would ask the server's own window for the name of a player's new kingdom. Its ruler can rename it on the Kingdom page.
            ("Diplomacy.CivilWar.FactionNameInquiry.Show", Side.Server, Prefix, nameof(NotOnServer)),
            // Ends the war on the PC when its ruler gives up the throne. AskToGiveIn asks the server.
            ("Diplomacy.Patches.RebelKingdomPatches.HandleThroneAbdication", Side.Pc, Prefix, nameof(OnlyTheServerEndsIt)),
            (Windows + "RebelFactionsVM.RefreshValues", Side.Pc, Postfix, nameof(FactionsShownPostfix)),
            (Windows + "RebelFactionItemVM.OnJoin", Side.Pc, Prefix, nameof(AskToJoinFaction)),
            (Windows + "RebelFactionItemVM.OnLeave", Side.Pc, Prefix, nameof(AskToLeaveFaction)),
            (Windows + "RebelFactionItemVM.OnRename", Side.Pc, Prefix, nameof(AskToRenameFaction)),
            // Player recruitment. Diplomacy's talk with a lord runs on the PC; the server charges the influence, keeps the records
            // and joins the clan.
            ("Diplomacy.CivilWar.FactionRecruitmentManager.Cleanup", Side.Pc, Prefix, nameof(RecruitmentCleanupOnPc)),
            // Diplomacy's own check asks for the recruiting player's own Clan.PlayerClan; the server and other players' PCs are not that.
            ("Diplomacy.CivilWar.FactionRecruitmentManager.IsPledgeValid", Side.Both, Prefix, nameof(RecruitmentPledgeValid)),
            ("Diplomacy.CivilWar.Actions.RecruitFactionSupportAction.TryAskForSupport", Side.Pc, Prefix, nameof(RecruitmentAsk)),
            ("Diplomacy.CivilWar.Actions.RecruitFactionSupportAction.TryBeginPersuasion", Side.Pc, Prefix, nameof(RecruitmentBegin)),
            ("Diplomacy.CivilWar.Actions.RecruitFactionSupportAction.TryCompletePersuasion", Side.Pc, Prefix, nameof(RecruitmentComplete)),
            (Behaviors + "FactionRecruitmentBehavior.AskForSupport", Side.Pc, Prefix, nameof(RecruitmentTalking)),
            (Behaviors + "FactionRecruitmentBehavior.EndConversation", Side.Pc, Prefix, nameof(RecruitmentTalkEnded)),

            // No faction or civil war for a player's clan and no pact with a player's kingdom without that player, and a clan sells a fief
            // to pay for its lost influence. Diplomacy asks the game who is a player, and for Coop a captured player is none: their party
            // has no leader then. In civil wars Diplomacy also leaves minor factions alone, so that one only counts for a player whose
            // clan is none, such as an heir in a lord's clan.
            (Behaviors + "CivilWarBehavior.DailyTickClan", Side.Server, Prefix, nameof(PlayersChooseTheirFaction)),
            ("Diplomacy.DiplomaticAction.NonAggressionPact.FormNonAggressionPactAction.AssessCosts", Side.Server, Prefix, nameof(NotWithAPlayer)),
            ("Diplomacy.DiplomaticAction.NonAggressionPact.FormNonAggressionPactAction.ApplyInternal", Side.Server, Prefix, nameof(ThePlayerIsAskedForThePact)),
            (Behaviors + "MaintainInfluenceBehavior.GetGoldValueForFief", Side.Server, Prefix, nameof(PlayersBidLast)),
            (Behaviors + "MaintainInfluenceBehavior.GetBestFiefBarter", Side.Server, Postfix, nameof(NoSaleWithAPlayerPostfix)),

            // To the game a player's clan is a minor faction, and Diplomacy gives those no fief, as mercenaries. It shares gold among a clan's
            // commanders, and a new player is none. In single player that clan is never the one that gets something.
            ("Diplomacy.Actions.GrantFiefAction.CanGrantFief", Side.Both, Transpiler, nameof(PlayersAreNotMinorTranspiler)),
            ("Diplomacy.FiefProvenanceManager.GetDispossessedClan", Side.Both, Transpiler, nameof(PlayersAreNotMinorTranspiler)),
            ("Diplomacy.Actions.GiveGoldToClanAction.GiveGoldToClan", Side.Server, Prefix, nameof(ThePlayerGetsTheGold)),

            (Mixins + "KingdomTruceItemVMMixin.UpdateActionAvailability", Side.Pc, Postfix, nameof(TruceButtonsPostfix)),
            (Mixins + "KingdomTruceItemVMMixin.UpdateReturnFiefAvailability", Side.Pc, Postfix, nameof(ReturnFiefButtonPostfix)),
            (Mixins + "KingdomWarItemVMMixin.UpdateActionAvailability", Side.Pc, Postfix, nameof(WarButtonPostfix)),
            (Mixins + "KingdomTruceItemVMMixin.ExecuteDirectAction", Side.Pc, Prefix, nameof(AskFromPeace)),
            (Mixins + "KingdomWarItemVMMixin.ExecuteDirectAction", Side.Pc, Prefix, nameof(AskForPeace)),
            (Mixins + "KingdomTruceItemVMMixin.ProposeNonAggressionPact", Side.Pc, Prefix, nameof(AskForPact)),
            (Mixins + "KingdomTruceItemVMMixin.ExecuteReturnFief", Side.Pc, Prefix, nameof(OpenReturnFief)),
            (Mixins + "KingdomClanVMMixin.GrantFief", Side.Pc, Prefix, nameof(OpenGrantFief)),
            (Mixins + "EncyclopediaHeroPageVMMixin.GrantFief", Side.Pc, Prefix, nameof(OpenGrantFief)),
            (Mixins + "KingdomClanVMMixin.DonateGold", Side.Pc, Prefix, nameof(OpenDonateGold)),
            (Windows + "GrantFiefVM.OnGrantFief", Side.Pc, Prefix, nameof(AskToGrantFief)),
            (Windows + "DonateGoldVM.ExecutePropose", Side.Pc, Prefix, nameof(AskToDonate)),
            (Windows + "ReturnFiefVM.OnGrantFief", Side.Pc, Prefix, nameof(AskToReturnFief)),
            (Behaviors + "KeepFiefAfterSiegeBehavior.ShowKeepFiefInquiry", Side.Pc, Prefix, nameof(AskToKeepFief)),
            (Mixins + "KingdomManagementVMMixin.ExecuteShowFactions", Side.Pc, Prefix, nameof(OpenFactions)),
            (Mixins + "EncyclopediaFactionPageVMMixin.OpenFactions", Side.Pc, Prefix, nameof(OpenFactions)),
            ("Diplomacy.Actions.GrantFiefAction.CanGrantFief", Side.Pc, Prefix, nameof(CannotGrantFief)),
            ("Diplomacy.Messengers.MessengerManager.CanSendMessengerWithCost", Side.Pc, Prefix, nameof(CannotSendMessenger)),
            (Mixins + "EncyclopediaHeroPageVMMixin.SendMessenger", Side.Pc, Prefix, nameof(AskToSendMessenger)),
        };

        // The last fief this player was asked about, and the day.
        private static (Settlement Fief, double Day) _askedToKeep;

        internal static IEnumerable<string> Targets => Hooks.Select(hook => hook.Target).Distinct();

        // Used by the patches besides the methods they change.
        internal static readonly string[] Fields =
        {
            Mixins + "KingdomTruceItemVMMixin._faction1", Mixins + "KingdomTruceItemVMMixin._faction2", Mixins + "KingdomWarItemVMMixin._faction2",
            Windows + "GrantFiefVM.SelectedSettlementItem", Windows + "GrantFiefVM._targetHero", Windows + "GrantFiefVM._onComplete", Windows + "GrantFiefItemVM.Settlement",
            Windows + "DonateGoldVM.IntValue", Windows + "DonateGoldVM._clan", Windows + "DonateGoldVM._onFinalize",
            Windows + "ReturnFiefVM.SelectedSettlementItem", Windows + "ReturnFiefVM._targetKingdom", Windows + "ReturnFiefVM._onComplete",
            Behaviors + "KeepFiefAfterSiegeBehavior.GetKeepFiefText", Mixins + "EncyclopediaHeroPageVMMixin._hero", Windows + "RebelFactionItemVM.RebelFaction",
            "Diplomacy.CivilWar.FactionNameInquiry.ShowForFaction",
            Mixins + "KingdomTruceItemVMMixin.IsDirectActionEnabled", Mixins + "KingdomTruceItemVMMixin.DirectActionHint",
            Mixins + "KingdomTruceItemVMMixin.IsNonAggressionPactAvailable", Mixins + "KingdomTruceItemVMMixin.NonAggressionPactHint",
            Mixins + "KingdomTruceItemVMMixin.IsReturnFiefAvailable", Mixins + "KingdomTruceItemVMMixin.ReturnFiefHint",
            Mixins + "KingdomWarItemVMMixin.IsDirectActionEnabled", Mixins + "KingdomWarItemVMMixin.DirectActionHint",
        };

        // Returns what could not be patched.
        internal static List<string> Apply(Harmony harmony, bool server)
        {
            var failed = new List<string>();
            void Try(string target, Action patch)
            {
                try { patch(); }
                catch (Exception e)
                {
                    failed.Add(target);
                    ModLog.Write(target + " could not be patched: " + (e.InnerException ?? e).Message);
                }
            }
            // Its two GetDemandScore overloads can't go in the table above: only the one with a faction is patched.
            if (!server)
                Try("Diplomacy.CivilWar.Scoring.RebelFactionScoringModel.GetDemandScore", () =>
                {
                    var method = DiplomacyMod.Find("Diplomacy.CivilWar.Scoring.RebelFactionScoringModel").GetMethods(DiplomacyMod.Any)
                        .Single(other => other.Name == "GetDemandScore" && other.GetParameters().Length == 2);
                    harmony.Patch(method, new HarmonyMethod(typeof(Patches), nameof(RecruitmentDemandScore)));
                });
            // The game's own talk with a lord takes for granted that they met on the map, or are near enough to join an army.
            if (!server)
            {
                Try("PlayerEncounter.LeaveEncounter", () => harmony.Patch(AccessTools.PropertySetter(typeof(PlayerEncounter), nameof(PlayerEncounter.LeaveEncounter)),
                    new HarmonyMethod(typeof(Patches), nameof(OnlyIfTheyMet))));
                foreach (var line in new[] { "conversation_lord_join_army_on_clickable_condition", "player_ask_to_join_players_army_on_condition" })
                    Try("LordConversationsCampaignBehavior." + line, () => harmony.Patch(AccessTools.Method(typeof(LordConversationsCampaignBehavior), line),
                        new HarmonyMethod(typeof(Patches), nameof(NoArmyFromAfar))));
            }
            // The game's own. First, because Coop's patch on it would only change the ruler.
            if (!server)
                Try("KingdomManager.AbdicateTheThrone", () => harmony.Patch(AccessTools.Method(typeof(KingdomManager), nameof(KingdomManager.AbdicateTheThrone)),
                    new HarmonyMethod(typeof(Patches), nameof(AskToGiveIn)) { priority = Priority.First }));
            // Diplomacy ends a kingdom by sending its clans away one by one. Once no player's clan is left in it, the game sends the rest away
            // itself, and a clan that leaves again breaks a listener of the game that asks for its old kingdom.
            if (server)
                Try("ChangeKingdomAction.ApplyByLeaveKingdom", () => harmony.Patch(AccessTools.Method(typeof(ChangeKingdomAction), nameof(ChangeKingdomAction.ApplyByLeaveKingdom)),
                    new HarmonyMethod(typeof(Patches), nameof(OnlyIfItHasAKingdom))));
            // The peace a kingdom votes for can end that kingdom before the vote is over. It has no ruler then, and these two parts of the
            // game read the ruler: the error stops everything that comes after them.
            if (server)
            {
                Try("DefaultClanPoliticsModel.GetInfluenceRequiredToOverrideKingdomDecision", () => harmony.Patch(AccessTools.Method(typeof(DefaultClanPoliticsModel),
                    nameof(DefaultClanPoliticsModel.GetInfluenceRequiredToOverrideKingdomDecision)), new HarmonyMethod(typeof(Patches), nameof(NoPriceOnceTheKingdomEnded))));
                Try("MakePeaceKingdomDecision.GetChosenOutcomeText", () => harmony.Patch(AccessTools.Method(typeof(MakePeaceKingdomDecision),
                    nameof(MakePeaceKingdomDecision.GetChosenOutcomeText)), new HarmonyMethod(typeof(Patches), nameof(PeaceOfAnEndedKingdom))));
            }
            foreach (var hook in Hooks.Where(hook => hook.Side == Side.Both || hook.Side == (server ? Side.Server : Side.Pc)))
                Try(hook.Target, () =>
                {
                    var dot = hook.Target.LastIndexOf('.');
                    string type = hook.Target.Substring(0, dot), name = hook.Target.Substring(dot + 1);
                    var methods = AccessTools.GetDeclaredMethods(DiplomacyMod.Find(type)).Where(method => method.Name == name).ToList();
                    if (methods.Count == 0)
                        throw new MissingMethodException("not found");
                    var patch = new HarmonyMethod(typeof(Patches), hook.Patch);
                    HarmonyMethod For(Kind kind) => hook.Kind == kind ? patch : null;
                    foreach (var method in methods)
                        harmony.Patch(method, For(Prefix), For(Postfix), For(Transpiler), For(Finalizer));
                });
            return failed;
        }

        private static void BeforeGameStart(Game game) => PcSession.Begin(game.GameType is Campaign);

        private static void GameStartedPostfix(IGameStarter gameStarterObject) => PcSession.Started(gameStarterObject);

        private static bool NotOnPc() => !CoopSession.OnPlayerPc;

        private static bool NotOnServer() => !CoopSession.OnServer;

        private static bool OnceTheServerAnswered() => !CoopSession.OnPlayerPc || Features.On != null;

        private static Exception OnlyLogFinalizer(Exception __exception, MethodBase __originalMethod)
        {
            if (__exception != null)
                ModLog.Write("WARNING: Diplomacy's war exhaustion missed something (" + __originalMethod.Name + "): " + __exception);
            return null;
        }

        private static bool ThePlayerIsAskedForPeace(object[] __args)
        {
            if (!CoopSession.OnServer)
                return true;
            try
            {
                Questions.MakePeace(__args);
            }
            catch (Exception e)
            {
                // Never let this escape into Diplomacy's daily tick; the original would run an unsafe server popup.
                ModLog.Write("WARNING: the peace offer could not be handled: " + e);
            }
            return false;
        }

        private static bool NotInCoop() => !CoopSession.OnServer && !CoopSession.OnPlayerPc;

        private static bool OnlyReportRuler(Kingdom kingdom, ref bool __result)
        {
            var leader = kingdom?.Leader;
            // With no leader yet, the ruling clan decides who the heir is: a player's ruling clan still waits for the player.
            if (!CoopSession.OnPlayerPc && !(CoopSession.OnServer && leader?.IsAlive != true
                && (CoopLink.MayBePlayer(leader) || CoopLink.MayBePlayer(kingdom?.RulingClan))))
                return true;
            __result = leader?.IsAlive == true;
            return false;
        }

        private static bool GameBannerDone(ref bool __result)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            __result = true;
            return false;
        }

        private static void OnlyTheRulerPostfix(Kingdom kingdom, ref TextObject textObject, bool forcePlayerCosts, ref bool __result)
        {
            if (!__result || !forcePlayerCosts || NotInCoop() || kingdom == null || Clan.PlayerClan?.Kingdom != kingdom || kingdom.RulingClan == Clan.PlayerClan)
                return;
            textObject = new TextObject(Requests.NotTheRuler);
            __result = false;
        }

        private static bool OwnFileStays(object settings, ref bool __result)
        {
            if (CoopSession.OnServer)
            {
                __result = true;
                return false;
            }
            if (!PcSession.Active || settings.GetType().FullName != "Diplomacy.Settings")
                return true;
            var message = "In co-op the server's Diplomacy settings are used. Yours are back when you leave.";
            if (PcSession.Broken)
                message = PcSession.Problem;
            else if (!CoopSession.HasApi)
                message = Features.OffIn019;
            else if (CoopSession.HostsHere)
                message = Features.NoServer;
            InformationManager.DisplayMessage(new InformationMessage(message));
            if (!CoopSession.HostsHere && !PcSession.Broken)
                CoopLink.Current?.AskForState();
            __result = true;
            return false;
        }

        private static bool NotWithAPlayer(Kingdom proposingKingdom, Kingdom otherKingdom) =>
            !CoopSession.OnServer || Requests.MakingPact || !CoopLink.MayBePlayer(proposingKingdom.Leader) && !CoopLink.MayBePlayer(otherKingdom.Leader);

        private static bool ThePlayerIsAskedForThePact(Kingdom proposingKingdom, Kingdom otherKingdom)
        {
            if (NotWithAPlayer(proposingKingdom, otherKingdom))
                return true;
            if (CoopLink.Current != null && !CoopLink.MayBePlayer(proposingKingdom.Leader))
                Requests.OfferPact(proposingKingdom, otherKingdom, CoopLink.Current);
            return false;
        }

        private static bool PlayersChooseTheirFaction(Clan clan) => !CoopSession.OnServer || !CoopLink.MayBePlayer(clan);

        private static bool PlayersBidLast(Clan buyerClan, ref int __result)
        {
            if (!CoopSession.OnServer || !CoopLink.MayBePlayer(buyerClan))
                return true;
            __result = int.MinValue;
            return false;
        }

        private static void NoSaleWithAPlayerPostfix(Clan ownerClan, ref FiefBarterable __result, ref Clan otherClan)
        {
            if (!CoopSession.OnServer || (!CoopLink.MayBePlayer(ownerClan) && !CoopLink.MayBePlayer(otherClan)))
                return;
            __result = null;
            otherClan = null;
        }

        private static IEnumerable<CodeInstruction> PlayersAreNotMinorTranspiler(IEnumerable<CodeInstruction> instructions) =>
            instructions.MethodReplacer(AccessTools.PropertyGetter(typeof(Clan), nameof(Clan.IsMinorFaction)), AccessTools.Method(typeof(Patches), nameof(CountsAsMinor)));

        private static bool CountsAsMinor(Clan clan) => clan.IsMinorFaction && (NotInCoop() || CoopLink.Current?.IsPlayer(clan) != true);

        private static bool ThePlayerGetsTheGold(int gold, Clan clan)
        {
            if (!CoopSession.OnServer || clan?.Leader == null || CoopLink.Current?.IsPlayer(clan) != true)
                return true;
            GiveGoldAction.ApplyBetweenCharacters(null, clan.Leader, gold);
            return false;
        }

        private static void TruceButtonsPostfix(object __instance)
        {
            if (!CoopSession.OnPlayerPc)
                return;
            Grey(__instance, "IsDirectActionEnabled", "DirectActionHint", WhyNotFromPeace(__instance, out _));
            Grey(__instance, "IsNonAggressionPactAvailable", "NonAggressionPactHint", WhyNoPact());
        }

        private static void ReturnFiefButtonPostfix(object __instance)
        {
            if (CoopSession.OnPlayerPc)
                Grey(__instance, "IsReturnFiefAvailable", "ReturnFiefHint", Features.WhyOff(Requests.ReturnFief));
        }

        private static void WarButtonPostfix(object __instance)
        {
            if (CoopSession.OnPlayerPc)
                Grey(__instance, "IsDirectActionEnabled", "DirectActionHint", WhyNoPeace(__instance));
        }

        private static Kingdom Other(object item) => DiplomacyMod.Field<Kingdom>(item, "_faction2");

        private static bool RuledByAPlayer(object item)
        {
            var other = item == null ? null : Other(item);
            return other?.Leader != null && CoopLink.Current?.IsPlayer(other.Leader) == true;
        }

        // The same button declares war or, with an ally, breaks the alliance. Diplomacy leaves that one open to every member.
        private static string WhyNotFromPeace(object item, out string kind)
        {
            var own = DiplomacyMod.Field<Kingdom>(item, "_faction1");
            var allied = own.IsAllyWith(Other(item));
            kind = allied ? Requests.BreakAlliance : Requests.DeclareWar;
            return Features.WhyOff(kind) ?? (allied && own.RulingClan != Clan.PlayerClan ? Requests.NotTheRuler : null);
        }

        private static string WhyNoPeace(object item) => Features.WhyOff(Requests.MakePeace) ?? (RuledByAPlayer(item) ? Requests.PeaceWithAPlayer : null);

        private static string WhyNoPact() => Features.WhyOff(Requests.FormPact);

        private static bool AskFromPeace(object __instance)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            var reason = WhyNotFromPeace(__instance, out var kind);
            return AskOrTell(reason, kind, __instance);
        }

        private static bool AskForPeace(object __instance) => !CoopSession.OnPlayerPc || AskOrTell(WhyNoPeace(__instance), Requests.MakePeace, __instance);

        private static bool AskForPact(object __instance) => !CoopSession.OnPlayerPc || AskOrTell(WhyNoPact(), Requests.FormPact, __instance);

        private static bool AskOrTell(string reason, string kind, object item)
        {
            if (reason == null)
                Requests.Ask(kind, Other(item));
            else
                InformationManager.DisplayMessage(new InformationMessage(reason));
            return false;
        }

        private static bool OpenGrantFief() => Opens(Requests.GrantFief);

        private static bool OpenDonateGold() => Opens(Requests.DonateGold);

        private static bool OpenReturnFief() => Opens(Requests.ReturnFief);

        private static bool OpenFactions() => Opens(Requests.StartRebellion);

        private static bool Opens(string feature)
        {
            var reason = CoopSession.OnPlayerPc ? Features.WhyOff(feature) : null;
            if (reason != null)
                InformationManager.DisplayMessage(new InformationMessage(reason));
            return reason == null;
        }

        // The window closes once the server is asked, and the answer comes as a message.
        private static bool AskToGrantFief(object __instance)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            var fief = (Settlement)DiplomacyMod.Get(DiplomacyMod.Get(__instance, "SelectedSettlementItem"), "Settlement");
            var clan = DiplomacyMod.Field<Hero>(__instance, "_targetHero").Clan;
            if (Requests.Ask(Requests.GrantFief, clan, fief, done: fief.Name + " now belongs to " + clan.Name + "."))
                DiplomacyMod.Field<Action>(__instance, "_onComplete")();
            return false;
        }

        private static bool AskToDonate(object __instance)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            var clan = DiplomacyMod.Field<Clan>(__instance, "_clan");
            var gold = (int)DiplomacyMod.Get(__instance, "IntValue");
            if (gold <= 0 || Requests.Ask(Requests.DonateGold, clan, amount: gold, done: clan.Name + " received your " + gold + " gold."))
                DiplomacyMod.Field<Action>(__instance, "_onFinalize")();
            return false;
        }

        private static bool AskToReturnFief(object __instance)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            var fief = (Settlement)DiplomacyMod.Get(DiplomacyMod.Get(__instance, "SelectedSettlementItem"), "Settlement");
            var kingdom = DiplomacyMod.Field<Kingdom>(__instance, "_targetKingdom");
            if (Requests.Ask(Requests.ReturnFief, kingdom, fief, done: fief.Name + " was returned to " + kingdom.Name + "."))
                DiplomacyMod.Field<Action>(__instance, "_onComplete")();
            return false;
        }

        // Diplomacy's question with the server behind the Yes. Every player counts as the human player in co-op, so the others
        // who fought there would be asked too, and Coop opens the menu behind it again once the server has answered.
        private static bool AskToKeepFief(object __instance, Settlement settlement)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            var today = CampaignTime.Now.ToDays;
            if (Features.WhyOff(Requests.KeepFief) != null || !(bool)DiplomacyMod.Get(DiplomacyMod.Settings, SettingsValues.KeepFief)
                || settlement.LastAttackerParty?.LeaderHero != Hero.MainHero || (_askedToKeep.Fief == settlement && Math.Abs(today - _askedToKeep.Day) < 1))
                return false;
            _askedToKeep = (settlement, today);
            var text = DiplomacyMod.CallOn(__instance, "GetKeepFiefText", settlement);
            InformationManager.ShowInquiry(new InquiryData(settlement.Name.ToString(), text.ToString(), true, true,
                GameTexts.FindText("str_yes").ToString(), GameTexts.FindText("str_no").ToString(),
                () => Requests.Ask(Requests.KeepFief, settlement, done: settlement.Name + " now belongs to your clan."), null,
                isAffirmativeOptionEnabled: () => (!Requests.Waiting, Requests.Waiting ? Requests.Busy : "")));
            return false;
        }

        // The tooltip's type comes from the property, so this DLL needs no reference to the game's UI, which a server lacks.
        private static void Grey(object button, string enabled, string hint, string reason)
        {
            if (reason == null)
                return;
            AccessTools.Property(button.GetType(), enabled).SetValue(button, false);
            var tooltip = AccessTools.Property(button.GetType(), hint);
            var create = tooltip.PropertyType.GetConstructors().First(c => c.GetParameters().FirstOrDefault()?.ParameterType == typeof(TextObject));
            tooltip.SetValue(button, create.Invoke(create.GetParameters().Select((p, i) => i == 0 ? new TextObject(reason) : p.DefaultValue).ToArray()));
        }

        private static bool RebelsAsCounted(object __instance, ref float __result)
        {
            if (!CoopSession.OnPlayerPc || !Factions.Counted(__instance, out var strengths))
                return true;
            __result = strengths.Rebels;
            return false;
        }

        private static bool LoyalistsAsCounted(object __instance, ref float __result)
        {
            if (!CoopSession.OnPlayerPc || !Factions.Counted(__instance, out var strengths))
                return true;
            __result = strengths.Loyalists;
            return false;
        }

        private static void EndedPostfix(object __instance, MethodBase __originalMethod)
        {
            if (CoopSession.OnServer)
                Factions.Ended(__instance, __originalMethod.Name == "EnforceSuccess");
        }

        private static void FactionsShownPostfix(object __instance)
        {
            if (CoopSession.OnPlayerPc)
                Factions.Showing(__instance);
        }

        private static bool RecruitmentCleanupOnPc() => Recruitment.NoCleanupOnPc();

        private static bool RecruitmentAsk(Clan clan, object faction, ref TextObject reason, ref bool __result) =>
            Recruitment.AskThroughServer(clan, faction, ref reason, ref __result);

        private static bool RecruitmentBegin(Clan clan, object faction, ref TextObject reason, ref object __result) =>
            Recruitment.BeginThroughServer(clan, faction, ref reason, ref __result);

        private static bool RecruitmentComplete(object record, bool persuaded, ref TextObject reason, ref bool __result) =>
            Recruitment.CompleteThroughServer(record, persuaded, ref reason, ref __result);

        private static bool RecruitmentTalkEnded(object __instance) => Recruitment.EndedThroughServer(__instance);

        private static bool RecruitmentTalking(object __instance) => Recruitment.Talking(__instance);

        private static bool RecruitmentPledgeValid(object record, ref bool __result) => Recruitment.PledgeValidOn(record, ref __result);

        private static bool RecruitmentDemandScore(Clan clan, object rebelFaction, ref ExplainedNumber __result) =>
            Recruitment.DemandScore(clan, rebelFaction, ref __result);

        private static bool AskToCreateFaction(object rebelFaction)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            Factions.Ask(Requests.CreateFaction, rebelFaction, Factions.Name(rebelFaction));
            return false;
        }

        // On the server also for the AI clans' own rebellion.
        private static bool AskToRebel(object rebelFaction)
        {
            if (CoopSession.OnServer)
                return !Factions.PlayerInBattle(rebelFaction, CoopLink.Current);
            if (!CoopSession.OnPlayerPc)
                return true;
            Factions.Ask(Requests.StartRebellion, rebelFaction);
            return false;
        }

        private static bool AskToJoinFaction(object __instance) => AskAbout(__instance, Requests.JoinFaction, "You joined ");

        private static bool AskToLeaveFaction(object __instance) => AskAbout(__instance, Requests.LeaveFaction, "You left ");

        private static bool AskAbout(object window, string kind, string done)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            var faction = DiplomacyMod.Get(window, "RebelFaction");
            Factions.Ask(kind, faction, done: done + Factions.Name(faction) + ".");
            return false;
        }

        private static bool AskToRenameFaction(object __instance)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            var faction = DiplomacyMod.Get(__instance, "RebelFaction");
            void Named(TextObject name) => Factions.Ask(Requests.RenameFaction, faction, name.ToString(), "Your faction is now called " + name + ".");
            DiplomacyMod.Call("Diplomacy.CivilWar.FactionNameInquiry", "ShowForFaction", DiplomacyMod.Get(faction, "Name"), (Action<TextObject>)Named);
            return false;
        }

        private static bool OnlyTheServerEndsIt(ref bool __result)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            __result = true;
            return false;
        }

        private static bool AskToGiveIn(Kingdom kingdom)
        {
            if (!CoopSession.OnPlayerPc || CoopSession.HostsHere || Features.WhyOff(Requests.GiveIn) != null || Factions.ForTheThrone(kingdom) == null)
                return true;
            Requests.Ask(Requests.GiveIn, kingdom);
            return false;
        }

        private static bool OnlyIfItHasAKingdom(Clan clan) => clan.Kingdom != null;

        private static bool EndedWithoutARuler(Kingdom kingdom) => kingdom.IsEliminated && kingdom.RulingClan == null;

        // What the ruler pays for going against the vote.
        private static bool NoPriceOnceTheKingdomEnded(KingdomDecision decision, ref int __result)
        {
            if (!EndedWithoutARuler(decision.Kingdom))
                return true;
            __result = 0;
            return false;
        }

        // The line in the game's log.
        private static bool PeaceOfAnEndedKingdom(MakePeaceKingdomDecision __instance, ref TextObject __result)
        {
            if (!EndedWithoutARuler(__instance.Kingdom))
                return true;
            __result = new TextObject("{=!}" + __instance.Kingdom.Name + " made peace with " + __instance.FactionToMakePeaceWith.Name + " and is no more.");
            return false;
        }

        private static bool CannotGrantFief(ref bool __result, ref string reason)
        {
            if (!CoopSession.OnPlayerPc || Features.WhyOff(Requests.GrantFief) is not string off)
                return true;
            reason = off;
            __result = false;
            return false;
        }

        // Two methods, one with "out TextObject exception" as its third argument, shown as the grey button's tooltip.
        private static bool CannotSendMessenger(ref bool __result, object[] __args)
        {
            if (!CoopSession.OnPlayerPc || Features.WhyOff(Requests.SendMessenger) is not string off)
                return true;
            if (__args.Length > 2)
                __args[2] = new TextObject(off);
            __result = false;
            return false;
        }

        private static bool AskToSendMessenger(object __instance)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            var lord = DiplomacyMod.Field<Hero>(__instance, "_hero");
            if (Opens(Requests.SendMessenger))
                Requests.Ask(Requests.SendMessenger, lord, done: "Your messenger is on the way to " + lord.Name + ".");
            return false;
        }

        private static bool OnlyIfTheyMet() => !Messengers.Talking || PlayerEncounter.Current != null;

        // The first of the two lines has "out TextObject hint", the reason why it is grey.
        private static bool NoArmyFromAfar(ref bool __result, object[] __args)
        {
            if (!Messengers.Talking)
                return true;
            if (__args.Length > 0)
                __args[0] = new TextObject("You can't do this through a messenger.");
            __result = false;
            return false;
        }
    }
}
