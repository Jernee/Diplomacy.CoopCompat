using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace DiplomacyCoopCompat
{
    // Makes Diplomacy safe in Bannerlord Coop (built against Coop 0.1.6 and 0.1.7, Diplomacy 1.5.3 to 1.5.5).
    //
    // How Coop works: the server runs the campaign. Vanilla actions (declare war, make peace,
    // give a settlement, gold, relations) are blocked on players' PCs and replayed from the
    // server. Players' requests only reach the server through vanilla paths (kingdom decisions,
    // the vanilla gift fief popup, alliances). Diplomacy's own state (pacts, cooldowns, rebel
    // factions, war exhaustion) is only copied to a player when they join, then drifts.
    //
    // So, only while a co-op session is running:
    // - Both sides: war exhaustion, civil wars/rebel factions, kingdom elimination and
    //   "keep fief after siege" are off. Messengers are off.
    // - Players' PCs: Diplomacy's direct buttons (declare war, make peace, break alliance,
    //   non-aggression pact, grant fief, donate gold, rebel factions) are greyed out with a
    //   reason, since they would only change that PC. Diplomacy's background logic does not
    //   run there; the server's copy decides.
    // - Server: Diplomacy questions meant for "the player" are answered in code, because
    //   nobody can click them on a server.
    // Single player and the main menu are untouched.
    public sealed class SubModule : MBSubModuleBase
    {
        private const string HarmonyId = "coodsz.diplomacy.coopcompat";
        private static readonly object Gate = new object();
        private static bool _patched;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            AppDomain.CurrentDomain.AssemblyLoad += (_, e) => TryPatch(e.LoadedAssembly);
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                TryPatch(assembly);
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                TryPatch(assembly);
            Coop.ModulesLoaded();
            // A method that names a Coop type fails at JIT time when Coop is not loaded (single player),
            // which is why every Coop-facing call sits inside a try/catch.
            try { CoopNet.Sync(); }
            catch { }
        }

        internal static Assembly DiplomacyAssembly;

        // The game thread, every frame: the bridge follows Coop's session, and the mirror pushes or
        // asks from here, never from the network thread.
        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            try
            {
                CoopNet.Sync();
                WarExhaustionSync.Tick();
            }
            catch (Exception ex)
            {
                Log("Coop tick failed: " + (ex.InnerException ?? ex).Message);
            }
        }

        // The host's own MCM setting, so a client shows war exhaustion only if the host wants it.
        internal static bool WarExhaustionEnabledByHost()
        {
            try
            {
                var settings = TypeIn(DiplomacyAssembly, "Diplomacy.Settings");
                var property = settings == null ? null : AccessTools.Property(settings, "EnableWarExhaustion");
                return property == null || (bool)property.GetValue(null, null);
            }
            catch
            {
                return true;
            }
        }

        private static void TryPatch(Assembly assembly)
        {
            if (_patched || assembly == null || !IsDiplomacy(assembly))
                return;
            lock (Gate)
            {
                if (_patched)
                    return;
                _patched = true;
            }
            DiplomacyAssembly = assembly;

            try
            {
                var count = Patches.Apply(new Harmony(HarmonyId), assembly);
                Log("Diplomacy coop patch ready (" + count + " hooks on " + assembly.GetName().Name + ").");
            }
            catch (Exception ex)
            {
                Log("Diplomacy coop patch could not hook Diplomacy: " + ex.Message);
            }
        }

        // The Diplomacy module loader picks one DLL per game version, e.g.
        // Bannerlord.Diplomacy.1.4.8 or Bannerlord.Diplomacy.v1.4.8 (Fork).
        private static bool IsDiplomacy(Assembly assembly)
        {
            string name;
            try { name = assembly.GetName().Name ?? ""; }
            catch { return false; }
            return name.StartsWith("Bannerlord.Diplomacy.", StringComparison.Ordinal)
                && TypeIn(assembly, "Diplomacy.Settings") != null;
        }

        // Assembly.GetType still throws when the type needs a DLL that can't load (a dedicated
        // server has no UI DLLs), even with throwOnError false. Nothing here may throw into the
        // game's module loading, so a type that can't load counts as missing.
        internal static Type TypeIn(Assembly assembly, string typeName)
        {
            try { return assembly.GetType(typeName, false); }
            catch { return null; }
        }

        internal static void Log(string text)
        {
            try { Debug.Print("[Diplomacy.CoopCompat] " + text); }
            catch { }
        }
    }

    // Reads Coop's own state live, so a second session in the same process is seen and a session that
    // ends stops counting as one.
    //
    // InSession comes from GameInterface.ContainerProvider.TryGetContainer, the accessor Coop's own
    // patches use; IsServer from Common.ModInformation.IsServer. If the probe fails the answer stays
    // "no session": an unknown Coop build then leaves Diplomacy exactly as it is in single player,
    // which is far better than switching the mod off on a host that is supposed to run it.
    internal static class Coop
    {
        private static bool _probed;
        private static bool _coopLoaded;
        private static MethodInfo _tryGetContainer;
        private static PropertyInfo _isServer;
        private static DateTime _nextProbe = DateTime.MinValue;

        public static bool InSession
        {
            get
            {
                Probe();
                if (!_coopLoaded || _tryGetContainer == null)
                    return false;

                var args = new object[] { null };
                try { return _tryGetContainer.Invoke(null, args) is bool found && found; }
                catch { return false; }
            }
        }

        public static bool IsServer
        {
            get
            {
                Probe();
                try { return _isServer != null && (bool)_isServer.GetValue(null, null); }
                catch { return false; }
            }
        }

        public static bool OnPlayerPc => InSession && !IsServer;
        public static bool OnServer => InSession && IsServer;

        // Every module's DLLs are loaded by now; probe again if the first attempt was too early.
        public static void ModulesLoaded() => Probe();

        private static void Probe()
        {
            if (_probed)
                return;
            if (DateTime.UtcNow < _nextProbe)
                return;
            _nextProbe = DateTime.UtcNow.AddSeconds(5);

            Type container = null, info = null;
            var coop = false;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name;
                try { name = assembly.GetName().Name ?? ""; }
                catch { continue; }

                if (name == "GameInterface")
                {
                    coop = true;
                    container ??= SubModule.TypeIn(assembly, "GameInterface.ContainerProvider");
                }
                else if (name == "Coop.Core" || (name == "Coop" && SubModule.TypeIn(assembly, "Coop.CoopMod") != null))
                {
                    coop = true;
                }
                else if (name == "Common")
                {
                    info ??= SubModule.TypeIn(assembly, "Common.ModInformation");
                }
            }

            if (!coop || container == null)
            {
                if (!coop)
                    SubModule.Log("Coop is not loaded; Diplomacy is unmodified.");
                else
                    SubModule.Log("Coop's ContainerProvider was not found; Diplomacy is left unmodified.");
                _probed = true;
                _coopLoaded = false;
                return;
            }

            try
            {
                foreach (var method in container.GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (method.Name == "TryGetContainer" && method.GetParameters().Length == 1
                        && method.GetParameters()[0].ParameterType.IsByRef)
                    {
                        _tryGetContainer = method;
                        break;
                    }
                }
            }
            catch { _tryGetContainer = null; }

            try { _isServer = info == null ? null : AccessTools.Property(info, "IsServer"); }
            catch { _isServer = null; }

            _coopLoaded = _tryGetContainer != null && _isServer != null;
            _probed = true;
            if (!_coopLoaded)
                SubModule.Log("Coop's session state could not be read; Diplomacy is left unmodified.");
        }
    }

    internal static class Patches
    {
        public const string MessengerReason = "Messengers don't work in co-op. Go and talk to the lord in person.";
        public const string VoteReason = "Proposes it to your kingdom. The kingdom votes and the host applies the result.";

        public const string PactReason = "Non-aggression pacts don't work in co-op yet.";
        public const string BreakAllianceReason = "Breaking an alliance isn't supported in co-op yet. Ask the other kingdom to end it.";
        public const string GrantFiefReason = "In co-op, give fiefs with Kingdom > Fiefs > Gift.";
        public const string ReturnFiefReason = "Returning fiefs doesn't work in co-op yet.";
        public const string DonateGoldReason = "Donating gold doesn't work in co-op yet.";
        public const string FactionsReason = "Rebel factions and civil wars are off in co-op.";

        private static MethodInfo _acceptPeace;
        private static MethodInfo _peaceProposalSent;
        private static PropertyInfo _eventsInstance;
        private static Assembly _diplomacy;

        public static int Apply(Harmony harmony, Assembly diplomacy)
        {
            var count = 0;
            _diplomacy = diplomacy;

            // Both sides: features Coop can't sync.
            var settings = SubModule.TypeIn(diplomacy, "Diplomacy.Settings");
            // War exhaustion is on in every co-op session: the server computes it, the PCs render the
            // server's numbers from a snapshot (WarExhaustionSync). Leaving the local setting off on a
            // PC would remove the panel, so the session pins it.
            count += Postfix(harmony, settings, "get_EnableWarExhaustion", nameof(WarExhaustionFollowsHost));
            count += Postfix(harmony, settings, "get_EnableFiefFirstRight", nameof(FalseInSession));
            count += Postfix(harmony, settings, "get_EnableKingdomElimination", nameof(FalseInSession));
            // Diplomacy 1.5.4+: "Return Fief" hands a settlement back from the diplomacy screen, which would
            // only change that PC. Off in a session; the button is hidden while this setting reads false.
            count += Postfix(harmony, settings, "get_EnableFiefReturn", nameof(FalseInSession));
            count += Postfix(harmony, settings, "get_DailyChanceToStartRebelFaction", nameof(ZeroInSession));
            count += Postfix(harmony, settings, "get_DailyChanceToStartCivilWar", nameof(ZeroInSession));

            count += PatchMessengers(harmony, diplomacy);

            // Players' PCs: Diplomacy's war and peace buttons become proposals the server votes on.
            // Coop cannot run DeclareWarAction / MakePeaceAction on a client (it drops them and waits
            // for the server), but Kingdom.AddDecision IS a supported client request: its prefix sends
            // DecisionAdded and the server resolves one vote for everyone. So the button only has to
            // ask for the vanilla decision instead of applying the action locally.
            var truce = SubModule.TypeIn(diplomacy, "Diplomacy.ViewModelMixin.KingdomTruceItemVMMixin");
            count += Postfix(harmony, truce, "UpdateActionAvailability", nameof(TruceNapButtonOff));
            count += Prefix(harmony, truce, "ExecuteDirectAction", nameof(TruceActionAsProposal));
            count += Prefix(harmony, truce, "ProposeNonAggressionPact", nameof(BlockPact));
            count += Prefix(harmony, truce, "ExecuteReturnFief", nameof(BlockReturnFief));

            var war = SubModule.TypeIn(diplomacy, "Diplomacy.ViewModelMixin.KingdomWarItemVMMixin");
            count += Prefix(harmony, war, "ExecuteDirectAction", nameof(WarActionAsProposal));

            // Both buttons only ever open a vote now, so their tooltip says that.
            count += Postfix(harmony, truce, "UpdateActionAvailability", nameof(VoteButtonHint));
            count += Postfix(harmony, war, "UpdateActionAvailability", nameof(VoteButtonHint));

            count += Prefix(harmony, SubModule.TypeIn(diplomacy, "Diplomacy.Actions.GrantFiefAction"), "CanGrantFief", nameof(CannotGrantFief));
            count += Prefix(harmony, SubModule.TypeIn(diplomacy, "Diplomacy.ViewModelMixin.KingdomClanVMMixin"), "GrantFief", nameof(BlockGrantFief));
            count += Prefix(harmony, SubModule.TypeIn(diplomacy, "Diplomacy.ViewModelMixin.EncyclopediaHeroPageVMMixin"), "GrantFief", nameof(BlockGrantFief));
            count += Prefix(harmony, SubModule.TypeIn(diplomacy, "Diplomacy.ViewModelMixin.KingdomClanVMMixin"), "DonateGold", nameof(BlockDonateGold));
            count += Prefix(harmony, SubModule.TypeIn(diplomacy, "Diplomacy.ViewModelMixin.KingdomManagementVMMixin"), "ExecuteShowFactions", nameof(BlockFactions));

            // Players' PCs: Diplomacy's background logic stays on the server. Their saved data
            // (SyncData) still loads, so nothing is lost when the save goes back to single player.
            foreach (var behavior in new[] { "KingdomRulerRepairBehavior", "CivilWarBehavior", "DiplomaticAgreementBehavior",
                         "ExpansionismBehavior", "CooldownBehavior", "KeepFiefAfterSiegeBehavior", "WarExhaustionBehavior",
                         "FiefProvenanceBehavior", "FactionRecruitmentBehavior" })
                count += Prefix(harmony, SubModule.TypeIn(diplomacy, "Diplomacy.CampaignBehaviors." + behavior), "RegisterEvents", nameof(SkipOnPlayerPc));
            count += Prefix(harmony, SubModule.TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.KingdomRulerRepairBehavior"), "EnsureRuler", nameof(NoRulerRepairOnPlayerPc));

            // Server: answer questions nobody can click.
            var peace = SubModule.TypeIn(diplomacy, "Diplomacy.DiplomaticAction.WarPeace.KingdomPeaceAction");
            _acceptPeace = peace == null ? null : Safe(() => AccessTools.Method(peace, "AcceptPeace"));
            var events = SubModule.TypeIn(diplomacy, "Diplomacy.Events.DiplomacyEvents");
            _eventsInstance = events == null ? null : Safe(() => AccessTools.Property(events, "Instance"));
            _peaceProposalSent = events == null ? null : Safe(() => AccessTools.Method(events, "OnPeaceProposalSent"));
            if (_acceptPeace != null)
                count += Prefix(harmony, peace, "NotifyPlayerOfPeace", nameof(ServerAcceptsForcedPeace));
            else
                SubModule.Log("KingdomPeaceAction.AcceptPeace was not found; forced peace is left alone.");
            count += Prefix(harmony, peace, "CreatePeaceInquiry", nameof(ServerDeclinesPeaceOffer));
            count += Prefix(harmony, SubModule.TypeIn(diplomacy, "Diplomacy.DiplomaticAction.NonAggressionPact.FormNonAggressionPactAction"), "ShowPlayerInquiry", nameof(SkipOnServer));
            count += Prefix(harmony, SubModule.TypeIn(diplomacy, "Diplomacy.DiplomaticAction.NonAggressionPactAgreement"), "NotifyExpired", nameof(SkipOnServer));

            // War exhaustion last, and separately guarded: it is the only part that needs Coop's own
            // assemblies, and a failure there must not cost the hooks above.
            try
            {
                WarExhaustionSync.Apply(harmony,
                    SubModule.TypeIn(diplomacy, "Diplomacy.WarExhaustion.WarExhaustionManager"),
                    SubModule.TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.WarExhaustionBehavior"));
            }
            catch (Exception ex)
            {
                SubModule.Log("War exhaustion sync disabled: " + (ex.InnerException ?? ex).Message);
            }

            return count;
        }

        private static int PatchMessengers(Harmony harmony, Assembly diplomacy)
        {
            var messengers = SubModule.TypeIn(diplomacy, "Diplomacy.Messengers.MessengerManager");
            if (messengers == null)
            {
                SubModule.Log("Diplomacy.Messengers.MessengerManager was not found.");
                return 0;
            }

            var count = 0;
            foreach (var method in DeclaredMethods(messengers).Where(m => m.Name == "CanSendMessengerWithCost"))
            {
                try
                {
                    var parameters = method.GetParameters();
                    var withReason = parameters.Length == 3 && parameters[2].ParameterType.IsByRef
                        && parameters[2].Name == "exception"
                        && parameters[2].ParameterType.GetElementType() == typeof(TextObject);
                    if (parameters.Length == 3 && !withReason)
                    {
                        SubModule.Log("MessengerManager.CanSendMessengerWithCost has an unknown shape; left alone.");
                        continue;
                    }

                    harmony.Patch(method, prefix: new HarmonyMethod(typeof(Patches), withReason ? nameof(CannotSendMessengerWithReason) : nameof(CannotSendMessenger)));
                    count++;
                }
                catch (Exception ex)
                {
                    SubModule.Log("MessengerManager.CanSendMessengerWithCost could not be hooked: " + ex.Message);
                }
            }

            count += Prefix(harmony, messengers, "SendMessengerWithCost", nameof(NoSend));
            count += Prefix(harmony, messengers, "SendMessenger", nameof(NoSend));
            count += Prefix(harmony, messengers, "UpdateMessengerPositions", nameof(SkipInSession));
            count += Prefix(harmony, messengers, "StartDialogue", nameof(SkipInSession));
            return count;
        }

        // A member lookup that throws counts as missing, so the hooks after it still go in.
        private static T Safe<T>(Func<T> lookup) where T : class
        {
            try { return lookup(); }
            catch { return null; }
        }

        // A type whose methods name a DLL the server doesn't have throws here; skip just that type.
        private static MethodInfo[] DeclaredMethods(Type type)
        {
            try { return AccessTools.GetDeclaredMethods(type).ToArray(); }
            catch (Exception ex)
            {
                SubModule.Log(type.Name + " could not be read: " + ex.Message);
                return new MethodInfo[0];
            }
        }

        private static int Prefix(Harmony harmony, Type type, string methodName, string patch) => Hook(harmony, type, methodName, patch, true);
        private static int Postfix(Harmony harmony, Type type, string methodName, string patch) => Hook(harmony, type, methodName, patch, false);

        private static int Hook(Harmony harmony, Type type, string methodName, string patch, bool prefix)
        {
            if (type == null)
            {
                SubModule.Log("A Diplomacy type for " + methodName + " was not found; left alone.");
                return 0;
            }

            var hooked = 0;
            foreach (var method in DeclaredMethods(type).Where(m => m.Name == methodName))
            {
                try
                {
                    var hook = new HarmonyMethod(typeof(Patches), patch);
                    if (prefix)
                        harmony.Patch(method, prefix: hook);
                    else
                        harmony.Patch(method, postfix: hook);
                    hooked++;
                }
                catch (Exception ex)
                {
                    SubModule.Log(type.Name + "." + methodName + " could not be hooked: " + ex.Message);
                }
            }

            if (hooked == 0)
                SubModule.Log(type.Name + "." + methodName + " was not found; left alone.");
            return hooked;
        }

        private static void Tell(string text)
        {
            try { InformationManager.DisplayMessage(new InformationMessage(text)); }
            catch { }
        }

        // ---- Both sides ----

        // A player's PC shows war exhaustion only if the host enabled it; the host keeps its own answer.
        private static void WarExhaustionFollowsHost(ref bool __result)
        {
            if (!Coop.OnPlayerPc)
                return;
            __result = WarExhaustionSync.HostEnabled;
        }

        private static void FalseInSession(ref bool __result)
        {
            if (Coop.InSession)
                __result = false;
        }

        private static void TrueInSession(ref bool __result)
        {
            if (Coop.InSession)
                __result = true;
        }

        private static void ZeroInSession(ref float __result)
        {
            if (Coop.InSession)
                __result = 0f;
        }

        private static bool SkipInSession() => !Coop.InSession;

        // CanSendMessengerWithCost(Hero targetHero, GoldCost diplomacyCost)
        private static bool CannotSendMessenger(ref bool __result)
        {
            if (!Coop.InSession)
                return true;
            __result = false;
            return false;
        }

        // CanSendMessengerWithCost(Hero targetHero, GoldCost diplomacyCost, out TextObject exception)
        // The reason shows as the greyed-out button's tooltip.
        private static bool CannotSendMessengerWithReason(ref bool __result, ref TextObject exception)
        {
            if (!Coop.InSession)
                return true;
            exception = new TextObject(MessengerReason);
            __result = false;
            return false;
        }

        private static bool NoSend()
        {
            if (!Coop.InSession)
                return true;
            Tell(MessengerReason);
            return false;
        }

        // ---- Players' PCs ----

        // NAP stays unavailable: a pact is Diplomacy state that Coop never replicates, so it would
        // only exist on the PC that signed it. War and peace are now proposals voted by the whole
        // kingdom, so those buttons stay enabled.
        private static void TruceNapButtonOff(object __instance)
        {
            if (!Coop.OnPlayerPc)
                return;
            SetButton(__instance, "IsNonAggressionPactAvailable", "NonAggressionPactHint", PactReason);
        }

        // Diplomacy advertises a direct action and its price. In a session the button only opens a
        // kingdom vote, so the tooltip says that instead.
        private static void VoteButtonHint(object __instance)
        {
            if (!Coop.InSession)
                return;

            try
            {
                var hintType = SubModule.TypeIn(SubModule.DiplomacyAssembly, "Diplomacy.Compat.HintViewModel");
                var create = hintType?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "Create" && m.GetParameters().Length == 1
                                         && m.GetParameters()[0].ParameterType == typeof(string));
                if (create == null)
                    return;

                var hint = create.Invoke(null, new object[] { VoteReason });
                __instance.GetType().GetProperty("DirectActionHint")?.SetValue(__instance, hint, null);
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not set the vote hint: " + ex.Message);
            }
        }

        // Diplomacy's truce item button: "Declare War", or "Break Alliance" while allied.
        private static bool TruceActionAsProposal(object __instance)
        {
            if (!Coop.InSession)
                return true;

            if (HasAlliance(__instance))
            {
                Tell(BreakAllianceReason);
                return false;
            }

            var kingdom = KingdomField(__instance, "_faction1");
            var other = KingdomField(__instance, "_faction2");
            if (kingdom == null || other == null)
                return false;

            ProposeWar(kingdom, other);
            Refresh(__instance);
            return false;
        }

        // Diplomacy's war item button: "Make Peace".
        private static bool WarActionAsProposal(object __instance)
        {
            if (!Coop.InSession)
                return true;

            var kingdom = KingdomField(__instance, "_faction1");
            var other = KingdomField(__instance, "_faction2");
            if (kingdom == null || other == null)
                return false;

            ProposePeace(kingdom, other);
            Refresh(__instance);
            return false;
        }

        // Kingdom.AddDecision reaches the server from a client (Coop's KingdomInterface.AddDecisionPrefix
        // publishes DecisionAdded), and the server's vote manager resolves the outcome for everyone, so
        // this is the one war/peace request path that works without a message of our own.
        private static void ProposeWar(Kingdom kingdom, Kingdom other)
        {
            var proposer = Clan.PlayerClan;
            if (proposer == null || proposer.Kingdom != kingdom)
            {
                Tell("You are not a member of this kingdom, so you cannot propose war.");
                return;
            }

            if (IsMercenary(proposer))
            {
                Tell("A mercenary clan cannot propose war.");
                return;
            }

            if (kingdom.IsAtWarWith(other))
            {
                Tell("Your kingdom is already at war with " + other.Name + ".");
                return;
            }

            if (HasDecisionAgainst(kingdom, other, peace: false))
            {
                Tell("A war proposal is already before the kingdom.");
                return;
            }

            try
            {
                kingdom.AddDecision(new DeclareWarDecision(proposer, other), false);
                Tell("War proposed. Your kingdom votes on it.");
            }
            catch (Exception ex)
            {
                SubModule.Log("Declare war proposal failed: " + (ex.InnerException ?? ex).Message);
                Tell("The war proposal could not be made.");
            }
        }

        private static void ProposePeace(Kingdom kingdom, Kingdom other)
        {
            var proposer = Clan.PlayerClan;
            if (proposer == null || proposer.Kingdom != kingdom)
            {
                Tell("You are not a member of this kingdom, so you cannot propose peace.");
                return;
            }

            if (IsMercenary(proposer))
            {
                Tell("A mercenary clan cannot propose peace.");
                return;
            }

            if (!kingdom.IsAtWarWith(other))
            {
                Tell("Your kingdom is not at war with " + other.Name + ".");
                return;
            }

            if (HasDecisionAgainst(kingdom, other, peace: true))
            {
                Tell("A peace proposal is already before the kingdom.");
                return;
            }

            try
            {
                // Diplomacy's own peace terms (reparations, tribute, fief returns) are applied by its
                // MakePeaceKingdomDecision patch when the server resolves the vote; only the daily
                // tribute has to travel with the proposal, as the mod's peace UI computes it today.
                var decision = new MakePeaceKingdomDecision(proposer, other, Tribute(kingdom, other),
                    (int)CampaignTime.DaysInYear * 5);
                kingdom.AddDecision(decision, false);
                Tell("Peace proposed. Your kingdom votes on it.");
            }
            catch (Exception ex)
            {
                SubModule.Log("Peace proposal failed: " + (ex.InnerException ?? ex).Message);
                Tell("The peace proposal could not be made.");
            }
        }

        private static readonly HashSet<string> _missingFields = new HashSet<string>();

        private static Kingdom KingdomField(object viewModel, string fieldName)
        {
            try
            {
                var field = AccessTools.Field(viewModel.GetType(), fieldName);
                if (field == null)
                {
                    if (_missingFields.Add(viewModel.GetType().Name + "." + fieldName))
                        SubModule.Log(viewModel.GetType().Name + "." + fieldName + " was not found; the war/peace buttons stay inert.");
                    return null;
                }

                return field.GetValue(viewModel) as Kingdom;
            }
            catch { return null; }
        }

        private static bool IsMercenary(object clan)
        {
            try { return AccessTools.Property(clan.GetType(), "IsMercenary")?.GetValue(clan, null) is bool mercenary && mercenary; }
            catch { return false; }
        }

        // Vanilla refuses a second decision of the same kind against the same kingdom; mirrored here so
        // a player gets that answer before sending anything.
        private static bool HasDecisionAgainst(Kingdom kingdom, Kingdom other, bool peace)
        {
            try
            {
                var decisions = AccessTools.Property(kingdom.GetType(), "UnresolvedDecisions")?.GetValue(kingdom, null) as IEnumerable;
                if (decisions == null)
                    return false;

                var wanted = peace ? "MakePeaceKingdomDecision" : "DeclareWarDecision";
                foreach (var decision in decisions)
                {
                    if (decision == null || decision.GetType().Name != wanted)
                        continue;
                    if (ReferenceEquals(AccessTools.Property(decision.GetType(), "Kingdom")?.GetValue(decision, null), other))
                        return true;
                }
            }
            catch
            {
            }

            return false;
        }

        private static bool HasAlliance(object viewModel)
        {
            try
            {
                var model = AccessTools.Property(viewModel.GetType(), "ViewModel")?.GetValue(viewModel, null);
                var property = model == null ? null : AccessTools.Property(model.GetType(), "HasAlliance");
                return property != null && property.GetValue(model, null) is bool allied && allied;
            }
            catch { return false; }
        }

        private static void Refresh(object viewModel)
        {
            try { AccessTools.Method(viewModel.GetType(), "OnRefresh")?.Invoke(viewModel, null); }
            catch (Exception ex) { SubModule.Log("Could not refresh the diplomacy item: " + ex.Message); }
        }

        // Diplomacy.Helpers.TributeHelper.GetDailyTribute(kingdom, otherKingdom); 0 if the mod moved it.
        private static int Tribute(Kingdom kingdom, Kingdom other)
        {
            var type = _diplomacy == null ? null : SubModule.TypeIn(_diplomacy, "Diplomacy.Helpers.TributeHelper");
            var method = type == null ? null : Safe(() => AccessTools.Method(type, "GetDailyTribute"));
            if (method == null)
                return 0;
            try { return (int)method.Invoke(null, new object[] { kingdom, other }); }
            catch { return 0; }
        }

        // Greys a Diplomacy button out and puts the reason in its tooltip. The tooltip type
        // (HintViewModel) is read from the property so this DLL needs no extra game reference.
        private static void SetButton(object viewModel, string enabledProperty, string hintProperty, string reason)
        {
            try
            {
                var type = viewModel.GetType();
                AccessTools.Property(type, enabledProperty)?.SetValue(viewModel, false, null);
                var hint = AccessTools.Property(type, hintProperty);
                var value = hint == null ? null : NewHint(hint.PropertyType, reason);
                if (value != null)
                    hint.SetValue(viewModel, value, null);
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not grey out " + enabledProperty + ": " + ex.Message);
            }
        }

        private static object NewHint(Type hintType, string reason)
        {
            var constructor = hintType.GetConstructors()
                .FirstOrDefault(c => c.GetParameters().Length > 0 && c.GetParameters()[0].ParameterType == typeof(TextObject)
                    && c.GetParameters().Skip(1).All(p => p.IsOptional));
            if (constructor == null)
                return null;
            var args = constructor.GetParameters().Select((p, i) => i == 0 ? new TextObject(reason) : p.DefaultValue).ToArray();
            return constructor.Invoke(args);
        }

        private static bool BlockPact() => Block(PactReason);
        private static bool BlockGrantFief() => Block(GrantFiefReason);
        private static bool BlockReturnFief() => Block(ReturnFiefReason);
        private static bool BlockDonateGold() => Block(DonateGoldReason);
        private static bool BlockFactions() => Block(FactionsReason);

        private static bool Block(string reason)
        {
            if (!Coop.InSession)
                return true;
            Tell(reason);
            return false;
        }

        // CanGrantFief(Clan targetClan, out string reason)
        private static bool CannotGrantFief(ref bool __result, ref string reason)
        {
            if (!Coop.InSession)
                return true;
            reason = GrantFiefReason;
            __result = false;
            return false;
        }

        private static bool SkipOnPlayerPc() => !Coop.OnPlayerPc;

        // EnsureRuler(Kingdom kingdom): on a player's PC only report, never change who rules.
        // Diplomacy also calls this from its Kingdom.AddDecision patch.
        private static bool NoRulerRepairOnPlayerPc(Kingdom kingdom, ref bool __result)
        {
            if (!Coop.OnPlayerPc)
                return true;
            __result = kingdom?.Leader?.IsAlive == true;
            return false;
        }

        // ---- Server ----

        private static bool SkipOnServer() => !Coop.OnServer;

        // NotifyPlayerOfPeace(...) is an OK-only notice: the peace happens either way.
        private static bool ServerAcceptsForcedPeace(object[] __args)
        {
            if (!Coop.OnServer)
                return true;
            try
            {
                // (kingdomMakingPeace, otherKingdom, isATie, diplomacyCost, tribute, fiefsToBeReturned, hasFiefsRemaining, shouldBeDestroyed)
                _acceptPeace.Invoke(null, new[] { __args[0], __args[1], __args[3], __args[4], __args[5], __args[7] });
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not apply peace on the server: " + (ex.InnerException ?? ex).Message);
            }
            return false;
        }

        // CreatePeaceInquiry(...) asks a player kingdom to accept an AI peace offer. Nobody can
        // answer on a server, so it is declined; players still make peace with vanilla proposals.
        private static bool ServerDeclinesPeaceOffer(object[] __args)
        {
            if (!Coop.OnServer)
                return true;
            try
            {
                var events = _eventsInstance?.GetValue(null, null);
                if (events != null)
                    _peaceProposalSent?.Invoke(events, new[] { __args[0] });
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not decline a peace offer on the server: " + (ex.InnerException ?? ex).Message);
            }
            return false;
        }
    }
}
