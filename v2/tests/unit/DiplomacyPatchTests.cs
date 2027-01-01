extern alias DiplomacyHarness;
using System.Reflection;
using DiplomacyHarness::Diplomacy;
using DiplomacyHarness::Diplomacy.Actions;
using DiplomacyHarness::Diplomacy.CampaignBehaviors;
using DiplomacyHarness::Diplomacy.CivilWar;
using DiplomacyHarness::Diplomacy.CivilWar.Actions;
using DiplomacyHarness::Diplomacy.CivilWar.Factions;
using DiplomacyHarness::Diplomacy.CivilWar.Scoring;
using DiplomacyHarness::Diplomacy.DiplomaticAction;
using DiplomacyHarness::Diplomacy.DiplomaticAction.WarPeace;
using DiplomacyHarness::Diplomacy.Events;
using DiplomacyHarness::Diplomacy.Messengers;
using DiplomacyHarness::Diplomacy.PatchTools;
using DiplomacyHarness::Diplomacy.ViewModel;
using DiplomacyHarness::Diplomacy.ViewModelMixin;
using DiplomacyHarness::Diplomacy.WarExhaustion;
using DiplomacyHarness::Diplomacy.WarExhaustion.EventRecords;
using DiplomacyHarness::DiplomacyCoopCompat;
using DiplomacyHarness::GameInterface.Services.MapEvents;
using DiplomacyHarness::TaleWorlds.CampaignSystem;
using DiplomacyHarness::TaleWorlds.CampaignSystem.Actions;
using DiplomacyHarness::TaleWorlds.CampaignSystem.CampaignBehaviors;
using DiplomacyHarness::TaleWorlds.CampaignSystem.Conversation;
using DiplomacyHarness::TaleWorlds.CampaignSystem.Election;
using DiplomacyHarness::TaleWorlds.CampaignSystem.Encounters;
using DiplomacyHarness::TaleWorlds.CampaignSystem.GameComponents;
using DiplomacyHarness::TaleWorlds.CampaignSystem.Party;
using DiplomacyHarness::TaleWorlds.CampaignSystem.Settlements;
using DiplomacyHarness::TaleWorlds.Core;
using DiplomacyHarness::TaleWorlds.Library;
using DiplomacyHarness::TaleWorlds.Localization;
using Harmony = HarmonyLib.Harmony;

namespace DiplomacyCoopCompat.Tests;

// The module's real patches on stand ins with Diplomacy's names.
public sealed class DiplomacyPatchTests : IDisposable
{
    private const BindingFlags Any = DiplomacyMod.Any;
    private readonly Harmony _harmony = new("diplomacy-patch-tests");
    private readonly FakeLink _link = new();

    public DiplomacyPatchTests()
    {
        (CoopSession.OnServer, CoopSession.OnPlayerPc, CoopSession.HasApi, CoopSession.HostsHere) = (false, false, true, false);
        (Settings.Instance, Features.On, PcSession.Notice, PcSession.Broken, Clan.PlayerClan) = (new Settings(), null, null, false, null);
        (DiplomacyMod.Find, CoopLink.Current, CoopLink.PlayersAreBack, MaintainInfluenceBehavior.BestBuyer) = (Find, _link, true, null);
        InformationManager.Shown.Clear();
        InformationManager.Asked.Clear();
        Debug.Printed.Clear();
        DiplomaticAgreementManager.Instance.Agreements.Clear();
        FiefProvenanceManager.Instance._ownershipHistory.Clear();
        CooldownManager.LastFiefReturnTime.Clear();
        ExpansionismManager.Instance._expansionism.Clear();
        Settlement.All.Clear();
        (Hero.MainHero, CampaignTime.Now) = (new Hero(), CampaignTime.Milliseconds(0));
        (KingdomTruceItemVMMixin.Own, KingdomTruceItemVMMixin.Other, DeclareWarAction.Blocked) = (KingdomNamed("own"), KingdomNamed("other"), false);
        Requests.Reset();
        Questions.Forget();
        RebelFactionManager.Instance = new RebelFactionManager();
        FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        Recruitment.Forget();
        Recruitment.Clock = () => DateTime.UtcNow;
        MobileParty.All.Clear();
        Messengers.SyncData(new Store());
        (MessengerManager.Hours, MessengerManager.OnTheMap, MBRandom.RandomFloat, PlayerEncounter.Current) = (10, true, 1, null);
        (ConversationPartyTracker.Instance, CampaignTime.HoursInDay) = (new ConversationPartyTracker(), 24);
        ConversationPartyHold.Held.Clear();
        ConversationPartyHold.For.Clear();
        CampaignMapConversation.With.Clear();
        (WarExhaustionManager.Instance, WarExhaustionBehavior.Broken, KingdomPeaceAction.NoChoice) = (null, false, false);
        KingdomPeaceAction.Ends = default;
        (InformationManager.WindowOpen, Campaign.Current) = (false, new Campaign());
        KingdomPeaceAction.Accepted.Clear();
        CooldownManager.TurnedDown.Clear();
        DiplomacyEvents.MapBar.Clear();
        Kingdom.All.Clear();
        Kingdoms.Write("", _link, false);
        if (PatchManager.CampaignInstance != null)
            PatchManager.RemoveCampaignPatches();
    }

    public void Dispose()
    {
        _harmony.UnpatchAll(_harmony.Id);
        PcSession.End();
        CoopSession.OnServer = CoopSession.OnPlayerPc = CoopSession.HostsHere = false;
        CoopLink.Current = null;
    }

    [Fact]
    public void Every_name_the_module_uses_has_a_stand_in() =>
        Assert.Empty(LoaderRules.Missing(LoaderRules.PcNeeds, Find));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void In_single_player_every_patch_does_nothing(bool api)
    {
        CoopSession.HasApi = api;
        var before = CallAll();
        Assert.Equal(before.Count, before.Count(line => line.Contains(" ran ")));

        Patch();

        Assert.Equal(before, CallAll());
        Assert.Empty(InformationManager.Shown);
        Assert.Null(PcSession.Notice);
        Assert.True(Settings.Instance.EnableWarExhaustion);
        Assert.All(PatchManager.MainInstance.Patches, patch => Assert.True(patch.Applied));
    }

    [Fact]
    public void In_a_session_a_players_PC_runs_none_of_Diplomacys_own_changes()
    {
        CoopSession.OnPlayerPc = true;
        Patch();

        var ran = CallAll().Where(line => line.Contains(" ran ")).Select(line => line.Split(' ')[0]);

        // The pact, peace and fief calls have no way in on a PC: their button is blocked and their daily part doesn't run.
        // Neither have the war exhaustion's five and the clan's daily step: their RegisterEvents, which aren't in this list, never ran.
        // The end of a civil war hasn't either: the game's own abdication, which would call it, asks the server.
        Assert.Equal(["CivilWarBehavior.DailyTickClan", "FactionNameInquiry.Show", "FactionRecruitmentBehavior.AskForSupport", "FactionRecruitmentBehavior.EndConversation", "FiefProvenanceManager.GetDispossessedClan", "FormNonAggressionPactAction.ApplyInternal", "FormNonAggressionPactAction.AssessCosts", "GiveGoldToClanAction.GiveGoldToClan", "HasAuthorityCondition.ApplyCondition",
            "KingdomPeaceAction.ApplyPeaceInternal", "KingdomTruceItemVMMixin.UpdateActionAvailability", "KingdomTruceItemVMMixin.UpdateReturnFiefAvailability",
            "KingdomWarItemVMMixin.UpdateActionAvailability", "MaintainInfluenceBehavior.GetBestFiefBarter", "MaintainInfluenceBehavior.GetGoldValueForFief",
            "RebelFaction.EnforceFailure", "RebelFaction.EnforceSuccess", "RebelFaction.get_FactionStrength", "RebelFaction.get_LoyalistStrength", "RebelFactionsVM.RefreshValues",
            "SubModule.OnGameStart", "UIBehavior.RegisterEvents", "WarExhaustionBehavior.OnDailyTick", "WarExhaustionBehavior.OnHeroKilled",
            "WarExhaustionBehavior.OnMapEventEnded", "WarExhaustionBehavior.OnPrisonerTaken", "WarExhaustionBehavior.OnRaidCompleted"], ran.Order());
        // One line for each blocked button and the settings page, never silence. The windows' own buttons did ask, about a clan Coop has no id for.
        Assert.Equal(11, InformationManager.Shown.Count(line => line != Requests.NotSent));
        Assert.Contains(Requests.NotSent, InformationManager.Shown);
        Assert.All(InformationManager.Shown, Assert.NotEmpty);
    }

    [Fact]
    public void On_the_server_only_messengers_the_map_bar_the_ruler_check_peace_and_writing_settings_change()
    {
        CoopSession.OnServer = true;
        Patch();
        string[] Skipped() => CallAll().Where(line => !line.Contains(" ran ")).Select(line => line.Split(' ')[0]).ToArray();

        Assert.Equal(["UIBehavior.RegisterEvents", "MessengerBehavior.RegisterEvents", "KingdomPeaceAction.ApplyPeaceInternal", "BaseJsonSettingsFormat.Save", "FactionNameInquiry.Show", "FactionRecruitmentManager.IsPledgeValid"], Skipped());
        // CallAll's kingdom is now a player's.
        _link.PlayersOnly = true;
        Assert.Equal(["UIBehavior.RegisterEvents", "MessengerBehavior.RegisterEvents", "KingdomPeaceAction.ApplyPeaceInternal", "BaseJsonSettingsFormat.Save", "FactionNameInquiry.Show", "FactionRecruitmentManager.IsPledgeValid", "FormNonAggressionPactAction.AssessCosts", "FormNonAggressionPactAction.ApplyInternal"], Skipped());
    }

    [Fact]
    public void The_server_leaves_the_heir_of_a_player_who_died_as_ruler_to_the_player()
    {
        CoopSession.OnServer = true;
        Patch();
        var kingdom = new Kingdom { RulingClan = new Clan() };
        bool Repairs() => (bool)Find("Diplomacy.CampaignBehaviors.KingdomRulerRepairBehavior")!.GetMethod("EnsureRuler", Any)!.Invoke(null, [kingdom])!;

        // The stand-in for Diplomacy's own repair always says true.
        kingdom.Leader.IsAlive = false;
        Assert.True(Repairs());
        // A save loads, and Coop doesn't have its players back yet.
        CoopLink.PlayersAreBack = false;
        Assert.False(Repairs());
        CoopLink.PlayersAreBack = true;
        _link.Players.Add(kingdom.Leader);
        Assert.False(Repairs());
        // The heir the player took over.
        kingdom.RulingClan.Leader = new Hero();
        Assert.True(Repairs());
    }

    [Fact]
    public void The_server_never_plays_a_captured_players_clan_in_a_civil_war()
    {
        CoopSession.OnServer = true;
        Patch();
        Clan players = new(), lords = new();
        _link.Players.Add(players);
        int StepsOf(Clan clan)
        {
            Ran.Names.Clear();
            Call(new CivilWarBehavior(), "DailyTickClan", clan);
            return Ran.Names.Count;
        }

        Assert.Equal((0, 1), (StepsOf(players), StepsOf(lords)));
        // A save loads, and nobody knows yet who is a player.
        CoopLink.PlayersAreBack = false;
        Assert.Equal(0, StepsOf(lords));
    }

    [Fact]
    public void The_server_never_sells_a_fief_to_or_of_a_players_clan_by_itself()
    {
        CoopSession.OnServer = true;
        Patch();
        var behavior = new MaintainInfluenceBehavior();
        Clan clan = new(), seller = new();
        MaintainInfluenceBehavior.BestBuyer = clan;
        var arguments = new object?[] { seller, null };

        Assert.NotNull(Call(behavior, "GetBestFiefBarter", arguments));
        Assert.Equal(1000, Call(behavior, "GetGoldValueForFief", clan, null));

        _link.Players.Add(clan);
        Assert.Null(Call(behavior, "GetBestFiefBarter", arguments));
        Assert.Null(arguments[1]);
        Assert.Equal(int.MinValue, Call(behavior, "GetGoldValueForFief", clan, null));

        // Also the clan of a captured player, whom the game doesn't count as a player.
        _link.Players.Clear();
        _link.Players.Add(seller);
        Assert.Null(Call(behavior, "GetBestFiefBarter", arguments));
        Assert.Null(arguments[1]);

        // Without the addon nobody knows who is a player.
        CoopLink.Current = null;
        Assert.Null(Call(behavior, "GetBestFiefBarter", new Clan(), null));
    }

    [Fact]
    public void A_server_that_runs_no_Diplomacy_says_so_instead_of_leaving_players_waiting()
    {
        StartSession();

        Assert.False(SharedState.Receive(SharedState.Off(), _link));

        Assert.False(Settings.Instance.EnableWarExhaustion);
        Assert.Equal(Features.ServerOff, Features.WhyOff("DeclareWar"));
        Assert.Equal(Features.NoServer, PcSession.Notice);
        Assert.True(PcSession.Active);
    }

    [Fact]
    public void The_players_own_settings_file_is_not_written_while_the_servers_values_are_in_use()
    {
        CoopSession.OnPlayerPc = true;
        Patch();
        var format = new DiplomacyHarness::MCM.Implementation.BaseJsonSettingsFormat();
        bool Saved(object settings)
        {
            Ran.Names.Clear();
            Call(format, "Save", settings, null, null);
            return Ran.Names.Count > 0;
        }

        Assert.True(Saved(Settings.Instance));
        StartGame();
        Assert.False(Saved(Settings.Instance));
        // The settings save asks for state.
        Assert.Equal((1, 1), (_link.Asked, InformationManager.Shown.Count));
        Assert.True(Saved("another mod's settings"));
        PcSession.End();
        Assert.True(Saved(Settings.Instance));
    }

    [Fact]
    public void The_buttons_are_grey_with_the_reason()
    {
        CoopSession.OnPlayerPc = true;
        Patch();

        var truce = new KingdomTruceItemVMMixin();
        Call(truce, "UpdateActionAvailability");
        Call(truce, "UpdateReturnFiefAvailability");
        Assert.False(truce.IsDirectActionEnabled || truce.IsNonAggressionPactAvailable || truce.IsReturnFiefAvailable);
        Assert.Equal((Features.NoAnswer, Features.NoAnswer, Features.NoAnswer), (truce.DirectActionHint.Text, truce.NonAggressionPactHint.Text, truce.ReturnFiefHint.Text));

        // Diplomacy leaves breaking an alliance open to every member.
        Features.On = Requests.On.Split(',');
        KingdomTruceItemVMMixin.Own.Allies.Add(KingdomTruceItemVMMixin.Other);
        Clan.PlayerClan = new Clan { Kingdom = KingdomTruceItemVMMixin.Own };
        Call(truce, "UpdateActionAvailability");
        Assert.Equal((false, Requests.NotTheRuler), (truce.IsDirectActionEnabled, truce.DirectActionHint.Text));
        Clan.PlayerClan = KingdomTruceItemVMMixin.Own.RulingClan;
        Call(truce, "UpdateActionAvailability");
        Call(truce, "UpdateReturnFiefAvailability");
        Assert.True(truce.IsDirectActionEnabled && truce.IsNonAggressionPactAvailable && truce.IsReturnFiefAvailable);

        // A player who rules is asked for a pact. For peace there is the game's own vote.
        _link.Players.Add(KingdomTruceItemVMMixin.Other.Leader);
        var war = new KingdomWarItemVMMixin();
        Call(truce, "UpdateActionAvailability");
        Call(war, "UpdateActionAvailability");
        Assert.Equal((true, true), (truce.IsDirectActionEnabled, truce.IsNonAggressionPactAvailable));
        Assert.Equal((false, Requests.PeaceWithAPlayer), (war.IsDirectActionEnabled, war.DirectActionHint.Text));

        CoopSession.HasApi = false;
        Call(war, "UpdateActionAvailability");
        Assert.Equal((false, Features.OffIn019), (war.IsDirectActionEnabled, war.DirectActionHint.Text));
    }

    [Fact]
    public void A_button_needs_a_new_Coop_an_answer_and_the_servers_yes()
    {
        Assert.Equal(Features.NoAnswer, Features.WhyOff("DeclareWar"));
        Features.On = ["Pacts"];
        Assert.Equal(Features.ServerOff, Features.WhyOff("DeclareWar"));
        Features.On = ["Pacts", "DeclareWar"];
        Assert.Null(Features.WhyOff("DeclareWar"));
        CoopSession.HasApi = false;
        Assert.Equal(Features.OffIn019, Features.WhyOff("DeclareWar"));
    }

    [Theory]
    [InlineData(true, false, true, false)] // another clan of the player's own kingdom
    [InlineData(true, true, true, true)] // its ruler
    [InlineData(false, false, true, true)] // a kingdom the player isn't in
    [InlineData(true, false, false, true)] // the kingdom's own vote, not a button
    public void Only_the_ruler_acts_for_a_players_kingdom(bool own, bool ruler, bool button, bool allowed)
    {
        CoopSession.OnPlayerPc = true;
        Patch();
        var kingdom = new Kingdom { RulingClan = new Clan() };
        Clan.PlayerClan = ruler ? kingdom.RulingClan : new Clan();
        Clan.PlayerClan.Kingdom = own ? kingdom : null;

        var arguments = new object?[] { kingdom, null, null, button, false };
        Assert.Equal(allowed, Call(new DiplomacyHarness::Diplomacy.DiplomaticAction.GenericConditions.HasAuthorityCondition(), "ApplyCondition", arguments));
        Assert.Equal(allowed, arguments[2] == null);
    }

    [Fact]
    public void The_players_own_settings_come_back_after_the_session()
    {
        CoopSession.OnPlayerPc = true;
        Patch();
        (Settings.Instance.DailyChanceToStartCivilWar, Settings.Instance.EnableFiefFirstRight) = (0.7f, false);

        StartGame();

        // The question about a taken fief and the war exhaustion are only there when they were on at the start, and the server's answer comes later.
        Assert.Equal((true, true), (SubModule.WarExhaustionAtStart, SubModule.KeepFiefAtStart));
        Assert.All(SettingsValues.Unbuilt, name => Assert.Equal(0, Convert.ToDouble(typeof(Settings).GetProperty(name)!.GetValue(Settings.Instance))));
        Assert.True(Settings.Instance.EnableInfluenceDecay);
        Assert.Null(PcSession.Notice);

        PcSession.End();
        Assert.Equal((true, 0.7f, false), (Settings.Instance.EnableWarExhaustion, Settings.Instance.DailyChanceToStartCivilWar, Settings.Instance.EnableFiefFirstRight));
    }

    // A game hosted from the game's own menu owns the world, and Diplomacy's changed peace vote would do nothing there.
    [Theory]
    [InlineData(false, false, Features.OffIn019)]
    [InlineData(true, true, Features.NoServer)]
    public void On_Coop_019_and_for_a_host_in_the_game_Diplomacys_rules_are_off_and_back_in_single_player(bool api, bool host, string notice)
    {
        (CoopSession.OnPlayerPc, CoopSession.HasApi, CoopSession.HostsHere) = (true, api, host);
        Patch();

        Assert.Empty(StartGame().Models);
        Assert.All(PatchManager.MainInstance.Patches, patch => Assert.False(patch.Applied));
        Assert.Null(PatchManager.CampaignInstance);
        // Diplomacy still adds the part, so a host's save keeps its values. Nothing on the screen shows it.
        Assert.Equal((true, false), (SubModule.WarExhaustionAtStart, Settings.Instance.EnableWarExhaustion));
        Assert.Equal(notice, PcSession.Notice);
        Assert.Equal(api ? Features.ServerOff : Features.OffIn019, Features.WhyOff("DeclareWar"));

        // The settings page says it too. Coop throws when a host asks a server, and 0.1.9 has no addon to ask with.
        if (!api)
            CoopLink.Current = null;
        Assert.True((bool)Call(new DiplomacyHarness::MCM.Implementation.BaseJsonSettingsFormat(), "Save", Settings.Instance, "", "")!);
        Assert.Equal((notice, 0), (InformationManager.Shown.Last(), _link.Asked));

        // The session is gone and no game end was seen.
        CoopSession.OnPlayerPc = CoopSession.HostsHere = false;
        PcSession.Notice = null;
        Assert.Single(StartGame().Models);
        Assert.All(PatchManager.MainInstance.Patches, patch => Assert.True(patch.Applied));
        Assert.NotNull(PatchManager.CampaignInstance);
        Assert.True(Settings.Instance.EnableWarExhaustion);
        Assert.Null(PcSession.Notice);
    }

    [Fact]
    public void A_name_this_Diplomacy_lacks_is_reported_and_the_rest_still_goes_in()
    {
        CoopSession.OnPlayerPc = true;
        DiplomacyMod.Find = name => name.EndsWith("KingdomClanVMMixin") ? null! : Find(name);

        var failed = Patches.Apply(_harmony, CoopSession.OnServer);

        Assert.Equal(["Diplomacy.ViewModelMixin.KingdomClanVMMixin.GrantFief", "Diplomacy.ViewModelMixin.KingdomClanVMMixin.DonateGold"], failed);
        PcSession.Broken = true;
        StartGame();
        Assert.StartsWith("Diplomacy Coop Compat doesn't fit", PcSession.Notice);
    }

    [Fact]
    public void A_joining_PC_gets_the_servers_settings_and_pacts_and_then_only_changes()
    {
        var server = new Settings { DeclareWarInfluenceCost = 7, InfluenceDecayPercentage = 0.1f, MaxShownBreakdownEntries = 1 };
        Pact("empire", "vlandia", 5000);
        var full = Server(server, SharedState.Full);
        Assert.Contains("empire|vlandia|1000|5000", full.Parts["Pacts"]);

        // The PC still has an old pact and its own settings.
        Pacts("aserai", "vlandia");
        StartSession();
        Assert.False(SharedState.Receive(Changes("", 1), _link)); // too early, the full one comes
        Assert.Null(Features.On);
        Assert.False(SharedState.Receive(full, _link));
        Assert.Equal((7, 0.1f, 35), (Settings.Instance.DeclareWarInfluenceCost, Settings.Instance.InfluenceDecayPercentage, Settings.Instance.MaxShownBreakdownEntries));
        Assert.Equal(["empire vlandia 5000"], PactList());
        Assert.NotNull(Features.On);
        Assert.Empty(InformationManager.Shown);

        // An hour later one pact is over and a new one is there.
        Pacts("aserai", "empire");
        var change = Server(server, SharedState.Changes);
        Pacts("empire", "vlandia");
        Assert.False(SharedState.Receive(change, _link));
        Assert.Equal(["aserai empire 2000"], PactList());
        Assert.Equal(["aserai and empire made a non-aggression pact.", "The non-aggression pact of empire and vlandia is over."], InformationManager.Shown);

        PcSession.End();
        Assert.Equal(500, Settings.Instance.DeclareWarInfluenceCost);
    }

    [Fact]
    public void The_hourly_push_holds_only_what_changed_and_once_a_day_the_check_number()
    {
        var settings = new Settings();
        Pacts("empire", "vlandia");
        Server(settings, SharedState.Changes);

        for (var hour = 1; hour < 24; hour++)
            Assert.Null(Server(settings, SharedState.Changes));
        var daily = Server(settings, SharedState.Changes);
        Assert.Equal((0, false), (daily.Parts.Count, daily.Full));

        Pacts();
        var none = Server(settings, SharedState.Changes);
        Assert.Equal(["Pacts "], none.Parts.Select(part => part.Key + " " + part.Value));
        Assert.NotEqual(daily.Check, none.Check);

        settings.DeclareWarInfluenceCost++;
        var changed = Server(settings, SharedState.Changes);
        Assert.Equal(["Settings"], changed.Parts.Keys);
        Assert.Contains("DeclareWarInfluenceCost=501", changed.Parts["Settings"]);
        Assert.DoesNotContain("MaxShownBreakdownEntries", changed.Parts["Settings"]);
    }

    [Fact]
    public void A_PC_that_missed_something_or_got_a_broken_push_asks_for_everything_once()
    {
        Pacts("empire", "vlandia");
        var full = Server(new Settings(), SharedState.Full);
        StartSession();
        SharedState.Receive(full, _link);

        Assert.True(SharedState.Receive(Changes(null, full.Check + 1), _link));
        Assert.False(SharedState.Receive(new Push { Parts = full.Parts, On = "", Check = full.Check + 1, Full = true }, _link));
        Assert.NotNull(Features.On);

        // A kingdom this PC doesn't have yet.
        Assert.True(SharedState.Receive(Changes(full.Parts["Pacts"] + "\nempire|rebels|1|2", 0), _link));
        Assert.Equal(["empire vlandia 2000"], PactList());

        // One it can't use: grey buttons, and nothing else counts until the full one it asked for is there.
        Assert.True(SharedState.Receive(Changes("empire|vlandia|x|y", 0), _link));
        Assert.Null(Features.On);
        Assert.False(SharedState.Receive(Changes("empire|vlandia|x|y", 0), _link));
        Assert.False(SharedState.Receive(full, _link));
        Assert.NotNull(Features.On);
        Assert.Equal(["empire vlandia 2000"], PactList());

        // A full one it can't use would only come again.
        full.Parts["Pacts"] = "empire|vlandia|x|y";
        Assert.False(SharedState.Receive(full, _link));
        Assert.Null(Features.On);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_click_that_never_reached_the_server_is_not_silent_and_blocks_nothing(bool session)
    {
        CoopLink.Current = session ? _link : null;
        Assert.False(Requests.Ask(Requests.MakePeace, session ? new Kingdom() : KingdomTruceItemVMMixin.Other));
        Assert.Equal([Requests.NotSent], InformationManager.Shown);
        Assert.Contains("the server was not asked for MakePeace", Assert.Single(Debug.Printed));
        Assert.False(Requests.Waiting);
    }

    // On the server, from a player's PC: the ruler of "own" is at "pc", and this is what goes back.
    private List<string> Handled(string kind, string target, int amount = 0, string from = "pc", string? fails = null)
    {
        var (own, _, ruler) = Ruler();
        own.RulingClan.Influence = 500;
        _link.Connections["pc"] = ruler;
        SharedState.Changes(_link);
        // So the players miss something.
        Settings.Instance.DeclareWarInfluenceCost++;
        _link.Happened.Clear();
        _link.Fails = fails;
        Requests.Handle(new Request { Kind = kind, TargetId = target, Amount = amount, Who = from }, _link);
        return _link.Happened;
    }

    [Fact]
    public void A_click_that_was_done_is_answered_once_and_after_the_changes()
    {
        CoopSession.OnServer = true;
        Assert.Equal(["itself again", "changes Settings", "answer pc: done"], Handled("DeclareWar", "other"));
    }

    [Fact]
    public void A_click_that_was_refused_is_answered_once_and_sends_no_changes()
    {
        CoopSession.OnServer = true;
        Assert.Equal(["itself again", "answer pc: This kingdom is gone."], Handled("DeclareWar", "gone"));
        Assert.Equal(["itself again", "answer pc: " + Features.ServerOff], Handled("Anything", "other"));
        Assert.Contains("asked for something this version doesn't know", Debug.Printed[^1]);
    }

    [Fact]
    public void A_click_that_failed_is_answered_once_too()
    {
        CoopSession.OnServer = true;
        Assert.Equal(["itself again", "answer pc: " + Requests.Failed], Handled("DeclareWar", "other", fails: "TryGet"));
        // Someone whose hero is not in the game yet.
        Assert.Equal(["answer nobody: " + Requests.Failed], Handled("DeclareWar", "other", from: "nobody"));
        // Done, but the changes could not be sent.
        Assert.Equal(["itself again", "answer pc: done"], Handled("DeclareWar", "other", fails: "SendToAll"));
    }

    [Fact]
    public void An_answer_to_the_servers_question_only_gets_a_word_when_it_did_not_count()
    {
        CoopSession.OnServer = true;
        var (own, other, _) = Ruler();
        Assert.Equal(["itself again", "tell pc: This offer is no longer there."], Handled(Questions.Answer, "Pact|other|own|0", 1));
        Assert.True(Questions.Ask(_link, Questions.PactOffer, other, own, "Pact", "Yes?", () => null!, () => { }));
        Assert.Equal(["itself again", "changes Settings"], Handled(Questions.Answer, Newest()!, 1));
    }

    [Fact]
    public void The_first_hour_brings_the_players_back_and_moves_changes_and_messengers()
    {
        // Talks left open end before the changes go out, so a resolved record reaches the players in the same hour.
        Assert.Equal(["sent Messenger Arrived", "changes Settings"], Hour(null));
        Assert.True(CoopLink.PlayersAreBack);
    }

    [Theory]
    [InlineData("SendToAll", "sent Messenger Arrived", "the players did not get Diplomacy's changes")]
    [InlineData("Send", "changes Settings", "Diplomacy's messengers did not move this hour")]
    public void An_error_in_one_step_of_the_hour_stops_neither_the_other_nor_the_game(string fails, string still, string logged)
    {
        Assert.Equal([still], Hour(fails));
        Assert.Contains(logged, Assert.Single(Debug.Printed));
    }

    [Fact]
    public void A_server_without_the_addon_says_so_once()
    {
        (CoopSession.OnServer, CoopLink.Current, CoopLink.PlayersAreBack) = (true, null, false);
        var step = new HourlyStep();
        step.Run();
        step.Run();
        Assert.True(CoopLink.PlayersAreBack);
        Assert.StartsWith("[Diplomacy.CoopCompat] WARNING: Coop did not load Diplomacy.CoopCompat.CoopAddon.dll", Assert.Single(Debug.Printed));
    }

    // One hour on a server that just loaded its save, with a changed setting and a messenger that arrives.
    private List<string> Hour(string? fails)
    {
        var (sender, _) = Apart();
        Assert.Null(Do("SendMessenger", "lord", sender));
        SharedState.Changes(_link);
        Settings.Instance.DeclareWarInfluenceCost++;
        CampaignTime.Now = CampaignTime.Milliseconds(11 * 3600000L);
        CoopLink.PlayersAreBack = false;
        Debug.Printed.Clear();
        _link.Happened.Clear();
        _link.Fails = fails;
        new HourlyStep().Run();
        return _link.Happened;
    }

    [Fact]
    public void A_click_on_declare_war_asks_the_server_once_until_it_answers()
    {
        StartSession();
        Features.On = Requests.On.Split(',');
        var truce = new KingdomTruceItemVMMixin();
        Call(truce, "UpdateActionAvailability");
        Assert.Equal((true, ""), (truce.IsDirectActionEnabled, truce.DirectActionHint.Text));

        truce.ExecuteDirectAction();
        truce.ExecuteDirectAction();
        Assert.Equal(["DeclareWar other"], _link.Requested);
        Assert.Equal([Requests.Busy], InformationManager.Shown);
        InformationManager.Shown.Clear();

        Requests.Answered("not enough influence");
        Assert.Equal(["not enough influence"], InformationManager.Shown);
        truce.ExecuteDirectAction();
        Requests.Answered(null);
        Assert.Equal((2, 1), (_link.Requested.Count, InformationManager.Shown.Count));

        // A server that has it off is not asked.
        Features.On = [""];
        truce.ExecuteDirectAction();
        Assert.Equal((2, 2), (_link.Requested.Count, InformationManager.Shown.Count));
        Assert.Empty(KingdomTruceItemVMMixin.Own.Enemies);
    }

    [Fact]
    public void Every_other_button_asks_the_server_too_and_changes_nothing_itself()
    {
        StartSession();
        Features.On = Requests.On.Split(',');
        Kingdom own = KingdomTruceItemVMMixin.Own, other = KingdomTruceItemVMMixin.Other;
        Clan.PlayerClan = own.RulingClan;
        void Answer(string? shown)
        {
            InformationManager.Shown.Clear();
            Requests.Answered(null);
            Assert.Equal(shown == null ? [] : [shown], InformationManager.Shown);
        }

        new KingdomWarItemVMMixin().ExecuteDirectAction();
        Answer(null);
        new KingdomTruceItemVMMixin().ProposeNonAggressionPact();
        Answer(null);
        own.Allies.Add(other);
        new KingdomTruceItemVMMixin().ExecuteDirectAction();
        Answer(null);
        Assert.Contains(other, own.Allies);

        // The windows open, ask once and close.
        Ran.Names.Clear();
        new KingdomClanVMMixin().GrantFief();
        new EncyclopediaHeroPageVMMixin().GrantFief();
        new KingdomClanVMMixin().DonateGold();
        Assert.Equal(3, Ran.Names.Count);
        var clan = new Clan { Name = "clan" };
        var closed = 0;
        var fief = new GrantFiefVM { _targetHero = new Hero { Clan = clan }, _onComplete = () => closed++ };
        (_link.Things["clan"], _link.Things["town"], fief.SelectedSettlementItem.Settlement.Name) = (clan, fief.SelectedSettlementItem.Settlement, "town");
        fief.OnGrantFief();
        fief.OnGrantFief();
        Assert.Equal(1, closed);
        Answer("town now belongs to clan.");
        var gold = new DonateGoldVM(clan, () => closed++);
        Call(gold, "ExecutePropose");
        Assert.Equal(2, closed); // nothing to give
        gold.IntValue = 300;
        Call(gold, "ExecutePropose");
        Answer("clan received your 300 gold.");
        Assert.Equal((3, 0), (closed, clan.Leader.Gold));

        new KingdomTruceItemVMMixin().ExecuteReturnFief();
        var back = new ReturnFiefVM { _targetKingdom = other, _onComplete = () => closed++ };
        (_link.Things["castle"], back.SelectedSettlementItem.Settlement.Name) = (back.SelectedSettlementItem.Settlement, "castle");
        back.OnGrantFief();
        back.OnGrantFief();
        Assert.Equal(4, closed);
        Answer("castle was returned to other.");

        Assert.Equal(["MakePeace other", "FormPact other", "BreakAlliance other", "GrantFief clan town", "DonateGold clan 300", "ReturnFief other castle"], _link.Requested);
        Assert.Equal(4, Ran.Names.Count);
    }

    [Fact]
    public void The_server_checks_a_request_again_and_takes_the_cost_only_for_a_war_that_started()
    {
        CoopSession.OnServer = true;
        Kingdom own = KingdomNamed("own"), other = KingdomNamed("other");
        var ruler = own.RulingClan.Leader;
        (ruler.Clan, own.RulingClan.Kingdom, own.RulingClan.Influence) = (own.RulingClan, own, 150);
        Clan.PlayerClan = own.RulingClan;
        var member = new Hero();
        member.Clan = new Clan { Kingdom = own, Leader = member, Influence = 900 };
        var companion = new Hero { Clan = own.RulingClan };

        Assert.Equal(Requests.NotTheRuler, Do("DeclareWar", "other", member));
        Assert.Equal(Requests.NotTheRuler, Do("DeclareWar", "other", companion));
        Assert.Equal(Requests.NotTheRuler, Do("DeclareWar", "other", new Hero()));
        Assert.Equal(Features.ServerOff, Do("Anything", "other", ruler));
        Assert.Equal("This kingdom is gone.", Do("DeclareWar", "gone", ruler));
        Assert.Equal("This kingdom is gone.", Do("DeclareWar", "own", ruler));
        DeclareWarAction.Blocked = true;
        Assert.Equal("The war could not be declared.", Do("DeclareWar", "other", ruler));
        Assert.Equal((150, 0), (own.RulingClan.Influence, own.Enemies.Count));

        DeclareWarAction.Blocked = false;
        Assert.Null(Do("DeclareWar", "other", ruler));
        Assert.Equal((50, true), (own.RulingClan.Influence, own.IsAtWarWith(other)));
        Assert.Equal("already at war", Do("DeclareWar", "other", ruler));
        KingdomNamed("third");
        Assert.Equal("not enough influence", Do("DeclareWar", "third", ruler));
        Assert.Equal(50, own.RulingClan.Influence);
    }

    [Fact]
    public void The_server_makes_peace_and_pacts_with_AI_kingdoms_and_ends_alliances()
    {
        CoopSession.OnServer = true;
        Patch();
        var (own, other, ruler) = Ruler();
        KingdomNamed("players");
        _link.Players.UnionWith([ruler, own.RulingClan, KingdomNamed("players").Leader]);
        // A restarted server whose time still stands, where the module's own rules take everyone for a player.
        CoopLink.PlayersAreBack = false;
        var member = new Hero { Clan = new Clan { Kingdom = own } };
        foreach (var kind in new[] { "MakePeace", "FormPact", "BreakAlliance" })
            Assert.Equal(Requests.NotTheRuler, Do(kind, "other", member));

        Assert.Equal("Your kingdom is not at war with this one.", Do("MakePeace", "other", ruler));
        own.Enemies.UnionWith([other, KingdomNamed("players")]);
        Assert.Equal(Requests.PeaceWithAPlayer, Do("MakePeace", "players", ruler));
        own.RulingClan.Influence = 50;
        Assert.Equal("not enough influence", Do("MakePeace", "other", ruler));
        own.RulingClan.Influence = 300;
        Assert.Null(Do("MakePeace", "other", ruler));
        Assert.Equal((200, false, true), (own.RulingClan.Influence, own.IsAtWarWith(other), own.IsAtWarWith(KingdomNamed("players"))));

        // The rule that stops every other pact with a player's kingdom lets this one through, and only this one.
        Assert.Null(Do("FormPact", "other", ruler));
        Assert.Equal((100, false), (own.RulingClan.Influence, Requests.MakingPact));
        Assert.Equal(["own other 2000"], PactList());
        Assert.Equal("already a pact", Do("FormPact", "other", ruler));

        Assert.Equal("Your kingdom has no alliance with this one.", Do("BreakAlliance", "other", ruler));
        own.Allies.Add(other);
        Assert.Null(Do("BreakAlliance", "other", ruler));
        Assert.Empty(own.Allies);
        Assert.Equal(100, own.RulingClan.Influence);
    }

    [Fact]
    public void The_server_gives_only_the_rulers_own_fiefs_and_only_gold_the_player_has()
    {
        CoopSession.OnServer = true;
        var (own, _, ruler) = Ruler();
        Clan vassal = new() { Kingdom = own }, foreign = new() { Kingdom = KingdomNamed("other") };
        var town = new Settlement { OwnerClan = own.RulingClan };
        var member = new Hero { Clan = vassal, Gold = 500 };
        (_link.Things["vassal"], _link.Things["foreign"], _link.Things["ruling"], _link.Things["town"]) = (vassal, foreign, own.RulingClan, town);

        Assert.Equal(Requests.NotTheRuler, Do("GrantFief", "vassal", member, "town"));
        Assert.Equal("This clan is not in your kingdom.", Do("GrantFief", "foreign", ruler, "town"));
        Assert.Equal("your own clan", Do("GrantFief", "ruling", ruler, "town"));
        const string NotThisOne = "You can't give this fief away.";
        Assert.Equal(NotThisOne, Do("GrantFief", "vassal", ruler));
        town.Town.IsOwnerUnassigned = true;
        Assert.Equal(NotThisOne, Do("GrantFief", "vassal", ruler, "town"));
        (town.Town.IsOwnerUnassigned, town.IsFortification) = (false, false);
        Assert.Equal(NotThisOne, Do("GrantFief", "vassal", ruler, "town"));
        town.IsFortification = true;
        Assert.Null(Do("GrantFief", "vassal", ruler, "town"));
        Assert.Same(vassal, town.OwnerClan);
        Assert.Equal(NotThisOne, Do("GrantFief", "vassal", ruler, "town"));

        foreach (var amount in new[] { 0, -5, 501 })
            Assert.Equal("You don't have that much gold.", Do("DonateGold", "ruling", member, amount: amount));
        Assert.Equal("This clan is not in your kingdom.", Do("DonateGold", "foreign", member, amount: 5));
        Assert.Equal("This clan is not in your kingdom.", Do("DonateGold", "ruling", new Hero(), amount: 5));
        Assert.Equal(0, ruler.Gold);
        ruler.IsCommander = true;
        Assert.Null(Do("DonateGold", "ruling", member, amount: 500));
        Assert.Equal(500, ruler.Gold);
    }

    // To the game a player's clan is a minor faction and a new player no commander, so Diplomacy takes them for mercenaries and gives their share of the gold to nobody.
    [Fact]
    public void Another_players_clan_gets_fiefs_and_gold_like_any_clan_of_the_kingdom()
    {
        CoopSession.OnServer = true;
        Patch();
        var (own, other, ruler) = Ruler();
        Clan player = new() { Kingdom = own, IsMinorFaction = true };
        Settlement town = new() { OwnerClan = own.RulingClan, Name = "town" }, castle = new() { OwnerClan = own.RulingClan, Name = "castle" };
        (_link.Things["player"], _link.Things["town"], _link.Things["castle"]) = (player, town, castle);
        ruler.Gold = 1000;
        FiefProvenanceManager.Instance._ownershipHistory["castle"] = [new(other, player, own, own.RulingClan, CampaignTime.Milliseconds(9), true)];

        // A minor clan of the game's own stays one.
        Assert.Equal("mercenaries", Do("GrantFief", "player", ruler, "town"));
        Assert.Null(Do("DonateGold", "player", ruler, amount: 100));
        Assert.Equal(0, player.Leader.Gold);
        Assert.Null(FiefProvenanceManager.Instance.GetDispossessedClan(castle, other));

        _link.Players.Add(player);
        Assert.Null(Do("DonateGold", "player", ruler, amount: 100));
        Assert.Equal(100, player.Leader.Gold);
        player.IsUnderMercenaryService = true;
        Assert.Equal("mercenaries", Do("GrantFief", "player", ruler, "town"));
        player.IsUnderMercenaryService = false;
        Assert.Null(Do("GrantFief", "player", ruler, "town"));
        Assert.Same(player, town.OwnerClan);
        // Back to the player who lost it, not to that kingdom's ruler.
        player.Kingdom = other;
        Assert.Null(Do("ReturnFief", "other", ruler, "castle"));
        Assert.Same(player, castle.OwnerClan);
    }

    [Fact]
    public void A_players_PC_offers_another_players_clan_a_fief()
    {
        CoopSession.OnPlayerPc = true;
        Features.On = Requests.On.Split(',');
        Patch();
        var clan = new Clan { IsMinorFaction = true };
        Assert.False(GrantFiefAction.CanGrantFief(clan, out _));
        _link.Players.Add(clan);
        Assert.True(GrantFiefAction.CanGrantFief(clan, out _));
        CoopSession.OnPlayerPc = false;
        Assert.False(GrantFiefAction.CanGrantFief(clan, out _)); // single player
    }

    [Fact]
    public void Only_the_player_who_led_the_capture_is_asked_to_keep_the_fief_and_only_once()
    {
        StartSession();
        var town = new Settlement { Name = "town", LastAttackerParty = new MobileParty { LeaderHero = new Hero() } };
        _link.Things["town"] = town;
        var behavior = new KeepFiefAfterSiegeBehavior();
        int Asked()
        {
            Call(behavior, "ShowKeepFiefInquiry", town);
            return InformationManager.Asked.Count;
        }

        Features.On = Requests.On.Split(',');
        Assert.Equal(0, Asked()); // another player's capture
        // Coop can give a party a new object after a battle, so only its leader counts.
        town.LastAttackerParty = new MobileParty { LeaderHero = Hero.MainHero };
        Settings.Instance.EnableFiefFirstRight = false;
        Assert.Equal(0, Asked()); // the server's setting
        Settings.Instance.EnableFiefFirstRight = true;
        Features.On = [""];
        Assert.Equal(0, Asked()); // a server without it
        Features.On = Requests.On.Split(',');
        Assert.Equal(1, Asked());
        Assert.Equal(1, Asked()); // the menu opens again
        Assert.Equal("town: Keep it? str_yes/str_no", InformationManager.Asked[0].Text);
        Assert.Null(InformationManager.Asked[0].No);

        // No Yes while the server still works on another click, because it would be lost.
        Assert.Empty(_link.Requested);
        Assert.True(Requests.Ask(Requests.MakePeace, KingdomTruceItemVMMixin.Other));
        Assert.Equal((false, "The server is still busy with your last click."), InformationManager.Asked[0].YesEnabled());
        Requests.Answered(null);
        Assert.Equal((true, ""), InformationManager.Asked[0].YesEnabled()); // the game shows the text on a working Yes too
        InformationManager.Asked[0].Yes();
        Assert.Equal(["MakePeace other", "KeepFief town"], _link.Requested);
        Requests.Answered(null);
        Assert.Equal(["town now belongs to your clan."], InformationManager.Shown);

        // Lost and taken again.
        CampaignTime.Now = CampaignTime.Milliseconds(2 * 86400000);
        Assert.Equal(2, Asked());
        Assert.DoesNotContain("KeepFiefAfterSiegeBehavior.ShowKeepFiefInquiry", Ran.Names);
    }

    [Fact]
    public void The_server_lets_only_the_captor_keep_a_fief_nobody_has_yet()
    {
        CoopSession.OnServer = true;
        var (own, other, ruler) = Ruler();
        var captor = new Hero { Clan = new Clan { Kingdom = own } };
        var town = new Settlement { OwnerClan = own.RulingClan, LastAttackerParty = new MobileParty { LeaderHero = captor } };
        town.Town.IsOwnerUnassigned = true;
        (_link.Things["town"], _link.Things["village"]) = (town, new Settlement { Town = null });
        const string TooLate = "You can't claim this fief any more.";
        void Refused(string reason, Hero? player = null, string fief = "town")
        {
            Assert.Equal(reason, Do("KeepFief", fief, player ?? captor));
            Assert.Same(own.RulingClan, town.OwnerClan);
        }

        Refused(TooLate, ruler);
        Refused(TooLate, fief: "village");
        Refused(TooLate, fief: "gone");
        Settings.Instance.EnableFiefFirstRight = false;
        Refused(Features.ServerOff);
        Settings.Instance.EnableFiefFirstRight = true;
        captor.Clan.IsUnderMercenaryService = true;
        Refused(TooLate);
        (captor.Clan.IsUnderMercenaryService, captor.Clan.Kingdom) = (false, other);
        Refused(TooLate);
        captor.Clan.Kingdom = null;
        Refused(TooLate);
        (captor.Clan.Kingdom, town.Town.IsOwnerUnassigned) = (own, false);
        Refused(TooLate);
        (town.Town.IsOwnerUnassigned, town.LastAttackerParty) = (true, null!);
        Refused(TooLate);

        town.LastAttackerParty = new MobileParty { LeaderHero = captor };
        Ran.Names.Clear();
        Assert.Null(Do("KeepFief", "town", captor));
        Assert.Same(captor.Clan, town.OwnerClan);
        Assert.Equal(["PlayerCharacterTraitEventExperience.Apply"], Ran.Names);
        Assert.Equal(TooLate, Do("KeepFief", "town", captor));
    }

    [Fact]
    public void A_castle_can_be_given_and_a_fief_with_no_town_component_is_refused_without_a_crash()
    {
        CoopSession.OnServer = true;
        var (own, _, ruler) = Ruler();
        var vassal = new Clan { Kingdom = own };
        var castle = new Settlement { OwnerClan = own.RulingClan, IsFortification = true, IsTown = false };
        var bare = new Settlement { OwnerClan = own.RulingClan, IsFortification = true, IsTown = false, Town = null! };
        (_link.Things["vassal"], _link.Things["castle"], _link.Things["bare"]) = (vassal, castle, bare);
        Assert.Equal("You can't give this fief away.", Do("GrantFief", "vassal", ruler, "bare"));
        Assert.Null(Do("GrantFief", "vassal", ruler, "castle"));
        Assert.Same(vassal, castle.OwnerClan);
    }

    [Fact]
    public void A_broken_PC_ignores_the_servers_state()
    {
        PcSession.Broken = true;
        StartSession();
        Assert.StartsWith("Diplomacy Coop Compat doesn't fit", PcSession.Notice);
        var full = Server(new Settings { DeclareWarInfluenceCost = 7 }, SharedState.Full);
        Assert.False(SharedState.Receive(full, _link));
        Assert.NotNull(Features.On);
        Assert.Empty(Features.On);
        Assert.Equal(new Settings().DeclareWarInfluenceCost, Settings.Instance.DeclareWarInfluenceCost);
    }

    [Fact]
    public void An_answer_for_another_click_is_ignored_and_a_lost_answer_times_out()
    {
        StartSession();
        Assert.True(Requests.Ask(Requests.MakePeace, KingdomTruceItemVMMixin.Other, done: "done"));
        var id = _link.RequestIds[^1];
        Assert.NotEqual(0, id);
        // A stale id or an answer after the time out changes nothing.
        Requests.Answered("late", id + 100);
        Assert.True(Requests.Waiting);
        Requests.Expire(System.DateTime.UtcNow.AddSeconds(31));
        Assert.False(Requests.Waiting);
        Assert.Equal([Requests.NoAnswerInTime], InformationManager.Shown);
        // A late real answer after the timeout is ignored too.
        Requests.Answered("late", id);
        Assert.Equal([Requests.NoAnswerInTime], InformationManager.Shown);
        Assert.True(Requests.Ask(Requests.MakePeace, KingdomTruceItemVMMixin.Other, done: "done"));
        var next = _link.RequestIds[^1];
        Assert.NotEqual(id, next);
        Requests.Answered(null, next);
        Assert.False(Requests.Waiting);
    }

    [Fact]
    public void A_big_integer_setting_is_read_whole()
    {
        var file = "{\"DeclareWarInfluenceCost\": 123456789}";
        SettingsValues.ReadFile(Settings.Instance, file);
        Assert.Equal(123456789, Settings.Instance.DeclareWarInfluenceCost);
    }

    [Fact]
    public void A_players_vassal_in_a_battle_holds_the_civil_war_too()
    {
        var (own, lead, member) = Rebels();
        var faction = Found(new AbdicationFaction(lead), member);
        // Neither the clan nor its leader is a player: a player hero in the clan is in a battle.
        var vassalPlayer = new Hero { Clan = member, PartyBelongedTo = new MobileParty { MapEvent = "battle" } };
        member.Heroes.Add(vassalPlayer);
        _link.Players.Add(vassalPlayer);
        Assert.True(Factions.PlayerInBattle(faction, _link));
        vassalPlayer.PartyBelongedTo = null;
        Assert.False(Factions.PlayerInBattle(faction, _link));
    }

    [Fact]
    public void The_server_returns_only_a_fief_Diplomacy_lets_go()
    {
        CoopSession.OnServer = true;
        var (own, other, ruler) = Ruler();
        var town = new Settlement { OwnerClan = own.RulingClan };
        _link.Things["town"] = town;
        other.RulingClan.Kingdom = other;

        Assert.Equal("This kingdom is gone.", Do("ReturnFief", "gone", ruler, "town"));
        Assert.Equal("You can't return this fief.", Do("ReturnFief", "other", ruler));
        town.Town.IsOwnerUnassigned = true;
        Assert.Equal("You can't return this fief.", Do("ReturnFief", "other", ruler, "town"));
        town.Town.IsOwnerUnassigned = false;
        Assert.Null(Do("ReturnFief", "other", ruler, "town"));
        Assert.Same(other.RulingClan, town.OwnerClan);
        Assert.Equal("not your fief", Do("ReturnFief", "other", ruler, "town"));
    }

    [Fact]
    public void A_players_PC_gets_who_held_the_players_fiefs_before_and_how_far_each_kingdom_grew()
    {
        Kingdom empire = KingdomNamed("empire"), vlandia = KingdomNamed("vlandia");
        Clan player = new(), lord = new();
        (_link.Things["player"], _link.Things["lord"]) = (player, lord);
        _link.Players.Add(player);
        (Settlement.All["town"], Settlement.All["castle"]) = (new Settlement { OwnerClan = player }, new Settlement { OwnerClan = lord });
        var history = FiefProvenanceManager.Instance._ownershipHistory;
        history["town"] = [new(empire, lord, vlandia, player, CampaignTime.Milliseconds(9), true), new(null!, null!, empire, lord, CampaignTime.Milliseconds(3), false)];
        history["castle"] = [new(vlandia, player, empire, lord, CampaignTime.Milliseconds(5), true)];
        (CooldownManager.LastFiefReturnTime["town"], CooldownManager.LastFiefReturnTime["castle"]) = (CampaignTime.Milliseconds(7), CampaignTime.Milliseconds(8));
        ExpansionismManager.Instance._expansionism[empire] = 12.3f;
        CoopSession.OnServer = true;
        var full = Server(new Settings(), SharedState.Full);
        CoopSession.OnServer = false;
        Assert.Equal("town|empire|lord|vlandia|player|9|1\ntown|||empire|lord|3|0\ntown|7", full.Parts["Fiefs"]);

        history.Clear();
        CooldownManager.LastFiefReturnTime.Clear();
        ExpansionismManager.Instance._expansionism.Clear();
        history["old"] = [];
        StartSession();
        Assert.False(SharedState.Receive(full, _link));

        Assert.Equal(["town"], history.Keys);
        var last = history["town"][0];
        Assert.Equal((empire, lord, vlandia, player, 9d, true), (last.PreviousKingdom, last.PreviousOwnerClan, last.NewKingdom, last.NewOwnerClan, last.TransferDate.ToMilliseconds, last.ByConquest));
        Assert.Null(history["town"][1].PreviousKingdom);
        Assert.Equal(["town 7"], CooldownManager.LastFiefReturnTime.Select(fief => fief.Key + " " + fief.Value.ToMilliseconds));
        Assert.Equal(12.3f, ExpansionismManager.Instance._expansionism[empire]);
        // Both sides count the same number, so the PC doesn't ask again.
        Assert.False(SharedState.Receive(Changes(null, full.Check), _link));
    }

    [Fact]
    public void A_Diplomacy_without_the_war_rules_only_loses_that_button()
    {
        Assert.Equal("DeclareWar,MakePeace,FormPact,BreakAlliance,GrantFief,DonateGold,ReturnFief,KeepFief,CreateFaction,JoinFaction,LeaveFaction,RenameFaction,StartRebellion,GiveIn,SendMessenger", Requests.On);
        DiplomacyMod.Find = name => name.EndsWith("DeclareWarConditions") ? null! : Find(name);

        Assert.Equal("MakePeace,FormPact,BreakAlliance,GrantFief,DonateGold,ReturnFief,KeepFief,CreateFaction,JoinFaction,LeaveFaction,RenameFaction,StartRebellion,GiveIn,SendMessenger", Requests.On);
        Assert.Empty(LoaderRules.Missing(LoaderRules.PcNeeds, DiplomacyMod.Find));
        Assert.Equal(Features.ServerOff, Do("DeclareWar", "other", new Hero()));
    }

    [Fact]
    public void Every_PC_gets_each_wars_scores_and_entries_also_when_it_orders_the_two_sides_the_other_way()
    {
        var (empire, vlandia, hero) = (KingdomNamed("empire"), KingdomNamed("vlandia"), new Hero { Name = "Derthert" });
        (empire.Id, vlandia.Id) = (0, 1);
        _link.Things["hero"] = hero;
        _link.Things["town"] = new Settlement { Name = "Pravend" };
        War(empire, vlandia, new WarExhaustionRecord(100, 40.5f, WarExhaustionRecord.VictoriousFactionType.Faction2, WarExhaustionRecord.ActiveQuestState.HadActiveQuest, false),
            new SiegeRecord(CampaignTime.Milliseconds(5000), (Settlement)_link.Things["town"], 1, 10.25f, 0, 0, new TextObject("a|b\nc"), new TextObject("garrison"), true),
            new HeroPerishedRecord(CampaignTime.Milliseconds(6000), hero, 0, 0, 1, 5, HeroPerishedRecord.Detail.Battle),
            new OccupiedRecord(CampaignTime.Milliseconds(6500), 0, 0, 1, 20, empire, vlandia),
            // Coop has no id for this one.
            new HeroPerishedRecord(CampaignTime.Milliseconds(7000), new Hero(), 0, 0, 1, 5, HeroPerishedRecord.Detail.Battle));
        var full = Server(new Settings(), SharedState.Full);
        Assert.Equal(["War|empire|vlandia"], full.Parts.Keys.Where(name => name.StartsWith("War")));

        StartSession();
        // The behavior that makes it at the start of a game. The save the PC loaded had another war in it.
        var pc = WarExhaustionManager.Instance = new WarExhaustionManager { _warExhaustionScores = { ["old"] = default } };
        Assert.False(SharedState.Receive(full, _link));
        Assert.Equal(["100 40.5 Faction2 HadActiveQuest"], pc._warExhaustionScores.Values.Select(score => score.ToString()));
        Assert.Equal(["0.5 0.75 None None"], pc._warExhaustionRates.Values.Select(rate => rate.ToString()));
        Assert.Equal(["siege 5000 1 10.25 0 0 Pravend [a|b\nc] [garrison] True", "death 6000 0 0 1 5 Derthert Battle", "occupied 6500 0 0 1 20 empire vlandia False"], pc._warExhaustionEventRecords["0+1"].Select(entry => entry.ToString()!));
        Assert.Equal(["empire vlandia"], DiplomacyEvents.MapBar);

        (empire.Id, vlandia.Id) = (9, 1);
        Assert.False(SharedState.Receive(full, _link));
        Assert.Equal(["40.5 100 Faction1 HadActiveQuest"], pc._warExhaustionScores.Values.Select(score => score.ToString()));
        Assert.Equal(["0.75 0.5 None None"], pc._warExhaustionRates.Values.Select(rate => rate.ToString()));
        Assert.Equal(["siege 5000 0 0 1 10.25 Pravend [garrison] [a|b\nc] True", "death 6000 1 5 0 0 Derthert Battle", "occupied 6500 1 20 0 0 vlandia empire False"], pc._warExhaustionEventRecords["1+9"].Select(entry => entry.ToString()!));

        // A hero this PC doesn't have: the entry is missing, and it doesn't ask for everything again.
        _link.Things.Remove("hero");
        full.Full = false;
        Assert.False(SharedState.Receive(full, _link));
        Assert.Equal(2, pc._warExhaustionEventRecords["1+9"].Count);
    }

    [Fact]
    public void Only_a_war_that_changed_is_sent_again_and_one_that_is_over_goes_from_every_PC()
    {
        var (empire, vlandia, aserai) = (KingdomNamed("empire"), KingdomNamed("vlandia"), KingdomNamed("aserai"));
        (empire.Id, vlandia.Id, aserai.Id) = (0, 1, 2);
        WarExhaustionRecord Score(float first) => new(first, 0, default, default(WarExhaustionRecord.ActiveQuestState), false);
        War(empire, vlandia, Score(1));
        var server = War(aserai, empire, Score(2));
        var settings = new Settings();
        var full = Server(settings, SharedState.Full);
        Server(settings, SharedState.Changes);
        StartSession();
        var pc = WarExhaustionManager.Instance = new WarExhaustionManager();
        SharedState.Receive(full, _link);
        Assert.Equal(2, pc._warExhaustionScores.Count);

        WarExhaustionManager.Instance = server;
        server._warExhaustionScores["0+2"] = Score(3);
        empire.Enemies.Clear();
        vlandia.Enemies.Clear();
        empire.Enemies.Add(aserai);
        var change = Server(settings, SharedState.Changes);
        Assert.Equal(["War|empire|aserai", "War|empire|vlandia"], change.Parts.Keys.Order());
        WarExhaustionManager.Instance = pc;
        Assert.False(SharedState.Receive(change, _link));
        Assert.Equal(["0+2 3 0 None None"], pc._warExhaustionScores.Select(score => score.Key + " " + score.Value));
        Assert.Equal((1, 1), (pc._warExhaustionRates.Count, pc._warExhaustionEventRecords.Count));

        // A host who switched it off.
        WarExhaustionManager.Instance = server;
        settings.EnableWarExhaustion = false;
        Assert.DoesNotContain(Server(settings, SharedState.Full).Parts.Keys, name => name.StartsWith("War"));
    }

    [Fact]
    public void Only_what_has_no_co_op_part_stays_off()
    {
        Settings settings = new() { PlayerDiplomacyControl = true }, before = new() { PlayerDiplomacyControl = true };
        SettingsValues.TurnOffUnbuilt(settings);
        Assert.Equal(["PlayerDiplomacyControl"],
            SettingsValues.All(settings).Where(p => !Equals(p.GetValue(settings), p.GetValue(before))).Select(p => p.Name));
        Assert.False(settings.PlayerDiplomacyControl);
        // Recruitment is off only when the host's file says so; the server's value reaches each PC with the other settings.
        Assert.True(settings.EnablePlayerFactionRecruitment);
        Assert.Contains("EnablePlayerFactionRecruitment=1", SettingsValues.Write(new Settings()));
    }

    [Fact]
    public void Every_PC_hears_once_that_a_kingdom_is_gone()
    {
        var (own, gone, _) = Ruler();
        Kingdom.All.AddRange([own, gone, new Kingdom { Name = "unknown to Coop", IsEliminated = true }]);
        gone.IsEliminated = CoopSession.OnServer = true;
        Assert.Equal("other", Kingdoms.Read(_link));

        (CoopSession.OnServer, gone.IsEliminated) = (false, false);
        InformationManager.Shown.Clear();
        Kingdoms.Write("no such kingdom\nother", _link, true);
        Kingdoms.Write("no such kingdom\nother", _link, true);
        Assert.Equal((true, false), (gone.IsEliminated, own.IsEliminated));
        Assert.Equal(["other is no more."], InformationManager.Shown);
        Assert.Equal("no such kingdom\nother", Kingdoms.Read(_link));

        // Also when Coop told this PC first that the kingdom is gone.
        Kingdoms.Write("", _link, false);
        InformationManager.Shown.Clear();
        Assert.True(gone.IsEliminated);
        Kingdoms.Write("other", _link, true);
        Assert.Equal(["other is no more."], InformationManager.Shown);

        // Someone who just joined gets no old news.
        gone.IsEliminated = false;
        Kingdoms.Write("other", _link, false);
        Assert.True(gone.IsEliminated);
        Assert.Single(InformationManager.Shown);
    }

    [Fact]
    public void A_vote_for_the_peace_that_ends_the_kingdom_is_finished()
    {
        CoopSession.OnServer = true;
        Patch();
        var (own, other, _) = Ruler();
        var vote = new MakePeaceKingdomDecision { Kingdom = own, FactionToMakePeaceWith = other };
        int Price() => new DefaultClanPoliticsModel().GetInfluenceRequiredToOverrideKingdomDecision(null!, null!, vote);
        Assert.EndsWith(" made peace", vote.GetChosenOutcomeText().ToString());
        Assert.Equal(90, Price());

        // The game takes the ruler away when it ends a kingdom.
        own.IsEliminated = true;
        Assert.Equal(90, Price());
        own.RulingClan = null;
        Assert.Equal(0, Price());
        Assert.Equal("own made peace with other and is no more.", vote.GetChosenOutcomeText().ToString());
    }

    [Fact]
    public void A_clan_leaves_the_kingdom_that_ends_only_once()
    {
        CoopSession.OnServer = true;
        Patch();
        ChangeKingdomAction.Left.Clear();
        var clan = Ruler().Own.RulingClan;
        ChangeKingdomAction.ApplyByLeaveKingdom(clan);
        ChangeKingdomAction.ApplyByLeaveKingdom(clan);
        Assert.Equal(["own"], ChangeKingdomAction.Left);
    }

    [Fact]
    public void An_error_in_the_counting_does_not_stop_the_end_of_a_battle()
    {
        CoopSession.OnServer = WarExhaustionBehavior.Broken = true;
        Patch();
        Call(new WarExhaustionBehavior(), "OnMapEventEnded");
        Assert.Contains("WarExhaustionBehavior.OnMapEventEnded", Ran.Names);
    }

    [Fact]
    public void The_bar_on_the_map_waits_until_the_server_said_whether_it_counts()
    {
        CoopSession.OnPlayerPc = true;
        Patch();
        Ran.Names.Clear();
        Call(new UIBehavior(), "AddUIElements", 0f);
        Assert.Empty(Ran.Names);
        Features.On = [];
        Call(new UIBehavior(), "AddUIElements", 0f);
        Assert.Single(Ran.Names);
    }

    // On the server: another kingdom loses its war against this player's.
    private (Kingdom Own, Kingdom Loser, Hero Ruler) WonByAPlayer()
    {
        CoopSession.OnServer = true;
        Patch();
        var (own, loser, ruler) = Ruler();
        (ruler.Name, loser.Leader.Clan) = ("Player", loser.RulingClan);
        _link.Players.UnionWith([ruler, own.RulingClan]);
        return (own, loser, ruler);
    }

    // What Diplomacy does every day of that war.
    private static void Offer(Kingdom loser, Kingdom own, params Town[] fiefs)
    {
        loser.Enemies.Add(own);
        PeaceWith(loser, own, fiefs: fiefs);
    }

    [Fact]
    public void Only_the_player_who_rules_decides_on_an_offer_of_peace()
    {
        var (own, loser, ruler) = WonByAPlayer();
        Offer(loser, own);
        var offer = Assert.Single(_link.Sent);
        Assert.Equal((ruler, "other gives up"), (offer.To, offer.Question.Text));
        Assert.StartsWith("Peace|other|own|", offer.Question.Id);
        Assert.Equal((Questions.PeaceOffer, "other", "own"), (offer.Question.Kind, offer.Question.From, offer.Question.To));

        Assert.NotNull(Reply(offer.Question.Id, true, new Hero { Clan = own.RulingClan }));
        Assert.NotNull(Reply("Peace|other|own", true, ruler));
        Assert.NotNull(Reply(null, true, ruler));
        Assert.Empty(KingdomPeaceAction.Accepted);
        Assert.True(loser.IsAtWarWith(own));
    }

    [Fact]
    public void After_a_no_the_war_goes_on_and_the_next_days_bring_no_new_offer()
    {
        var (own, loser, ruler) = WonByAPlayer();
        Offer(loser, own);
        Assert.Null(Reply(Newest(), false, ruler));
        Assert.True(loser.IsAtWarWith(own));
        Offer(loser, own);
        Assert.Single(_link.Sent);

        // Diplomacy's own time to wait is over.
        var first = Newest();
        CooldownManager.TurnedDown.Clear();
        Offer(loser, own);
        Assert.NotEqual(first, Newest());
    }

    [Fact]
    public void A_yes_is_for_the_offer_they_read_without_a_fief_that_is_not_theirs_to_give_any_more()
    {
        var (own, loser, ruler) = WonByAPlayer();
        Town kept = new(), sold = new();
        loser.Fiefs.Add(kept);
        Offer(loser, own, kept, sold);
        var first = Newest();
        for (var day = 1; day <= 4; day++)
        {
            CampaignTime.Now = Day(day);
            Offer(loser, own, kept, kept);
            Assert.Equal(first, Newest());
        }

        Assert.Null(Reply(first, true, ruler));
        Assert.Equal(["other own cost 7 1"], KingdomPeaceAction.Accepted);
        Assert.False(loser.IsAtWarWith(own));
        // A second yes does nothing.
        Assert.NotNull(Reply(first, true, ruler));
        Assert.Single(KingdomPeaceAction.Accepted);
    }

    [Fact]
    public void A_yes_does_not_count_for_a_later_war()
    {
        var (own, loser, ruler) = WonByAPlayer();
        Offer(loser, own);
        var old = Newest();
        // Offered again.
        CampaignTime.Now = Day(3);
        Offer(loser, own);
        Assert.NotNull(Reply(old, true, ruler));
        // Not offered again.
        loser.Stance.WarStartDate = Day(4);
        Assert.NotNull(Reply(Newest(), true, ruler));
        Assert.True(loser.IsAtWarWith(own));
        // The war is over without them.
        Offer(loser, own);
        loser.Enemies.Clear();
        Assert.NotNull(Reply(Newest(), true, ruler));
        Assert.Empty(KingdomPeaceAction.Accepted);
    }

    [Fact]
    public void A_yes_does_not_count_when_another_kingdom_would_end_than_they_read()
    {
        var (own, loser, ruler) = WonByAPlayer();
        Offer(loser, own);
        KingdomPeaceAction.Ends.KingdomMakingPeace = true;
        Assert.NotNull(Reply(Newest(), true, ruler));
        Assert.True(loser.IsAtWarWith(own));

        // Their own kingdom would end, and they read it.
        KingdomPeaceAction.Ends = new EliminationOnPeace { OtherKingdom = true };
        Offer(loser, own);
        Assert.EndsWith("\n\nYour own kingdom ends with this peace.", _link.Sent[^1].Question.Text);
        KingdomPeaceAction.Ends = default;
        Assert.NotNull(Reply(Newest(), true, ruler));
        Assert.True(loser.IsAtWarWith(own));
    }

    [Fact]
    public void Without_the_ruler_in_the_game_the_war_goes_on()
    {
        var (own, loser, ruler) = WonByAPlayer();
        _link.Offline.Add(ruler);
        Offer(loser, own);
        Assert.True(loser.IsAtWarWith(own));
        Assert.Empty(KingdomPeaceAction.Accepted);
    }

    [Fact]
    public void A_peace_that_a_vote_or_a_button_decided_asks_nobody()
    {
        var (own, loser, _) = WonByAPlayer();
        loser.Enemies.Add(own);
        PeaceWith(loser, own, decided: true);
        Assert.Single(KingdomPeaceAction.Accepted);
        Assert.Empty(_link.Sent);
    }

    [Fact]
    public void A_kingdom_at_its_limit_gets_peace_at_once_and_a_player_who_rules_it_hears_why()
    {
        CoopSession.OnServer = true;
        Patch();
        var (own, other, ruler) = Ruler();
        // Two AI kingdoms: nobody hears anything.
        KingdomNamed("a").Enemies.Add(other);
        PeaceWith(KingdomNamed("a"), other);
        Assert.Empty(_link.Sent);
        Assert.False(KingdomNamed("a").IsAtWarWith(other));

        _link.Players.UnionWith([ruler, own.RulingClan]);
        own.Enemies.Add(other);
        PeaceWith(own, other);
        Assert.False(own.IsAtWarWith(other));
        var news = Assert.Single(_link.Sent);
        Assert.Equal((ruler, null, "Defeat", "you lost to other"), (news.To, news.Question.Id, news.Question.Title, news.Question.Text));

        // The winner is at its own limit too, so it has no choice either.
        KingdomPeaceAction.NoChoice = true;
        other.Enemies.Add(own);
        PeaceWith(other, own);
        Assert.False(other.IsAtWarWith(own));
        Assert.Equal((null, "other gives up\n\nno choice"), (_link.Sent[1].Question.Id, _link.Sent[1].Question.Text));
    }

    [Fact]
    public void A_pact_with_a_players_kingdom_waits_for_that_player()
    {
        CoopSession.OnServer = true;
        Patch();
        var (own, other, ruler) = Ruler();
        var players = KingdomNamed("players");
        (players.Leader.Clan, players.RulingClan.Kingdom) = (players.RulingClan, players);
        _link.Players.UnionWith([ruler, own.RulingClan, players.Leader, players.RulingClan]);
        own.RulingClan.Influence = 300;

        // From an AI kingdom.
        void Daily() => DiplomacyHarness::Diplomacy.DiplomaticAction.NonAggressionPact.AbstractDiplomaticAction.Apply(other, players);
        Daily();
        Assert.Empty(PactList());
        Assert.Equal("other offers your kingdom a non-aggression pact.", Assert.Single(_link.Sent).Question.Text);
        Assert.Null(Reply(Newest(), false, players.Leader));
        Assert.Single(_link.Sent);
        Daily();
        Assert.Null(Reply(Newest(), true, players.Leader));
        Assert.Equal(2, _link.Sent.Count);
        Assert.Equal(["other players 2000"], PactList());

        // From a player: the button tells them the other one was asked, and every answer comes back.
        Pacts();
        Assert.StartsWith("players got your offer", Do("FormPact", "players", ruler));
        Assert.Equal((300, 0), (own.RulingClan.Influence, PactList().Count));
        Assert.Null(Reply(Newest(), false, players.Leader));
        Assert.Equal((ruler, "players turned down your pact."), (_link.Sent[^1].To, _link.Sent[^1].Question.Text));
        Do("FormPact", "players", ruler);
        var read = Newest();
        // Asked again days later, while the other one still reads it.
        CampaignTime.Now = Day(3);
        Do("FormPact", "players", ruler);
        Assert.Equal(read, Newest());
        Assert.Null(Reply(read, true, players.Leader));
        Assert.Equal((ruler, "players accepted your pact."), (_link.Sent[^1].To, _link.Sent[^1].Question.Text));
        Pacts();
        Do("FormPact", "players", ruler);
        Pacts("own", "players");
        const string Failed = "The pact between own and players could not be made: already a pact";
        Assert.Equal(Failed, Reply(Newest(), true, players.Leader));
        Assert.Equal((ruler, Failed), (_link.Sent[^1].To, _link.Sent[^1].Question.Text));
        _link.Offline.Add(players.Leader);
        Pacts();
        Assert.Equal("The ruler of players is not in the game now.", Do("FormPact", "players", ruler));

        // Coop calls a captured player no human player, so their kingdom would offer pacts by itself.
        var before = _link.Sent.Count;
        DiplomacyHarness::Diplomacy.DiplomaticAction.NonAggressionPact.AbstractDiplomaticAction.Apply(own, other);
        Assert.Equal((before, 0), (_link.Sent.Count, PactList().Count));
    }

    [Fact]
    public void A_players_PC_shows_one_question_at_a_time_on_the_map_and_sends_each_answer_once()
    {
        var question = new Question { Id = "Peace|a|b", Title = "Peace", Text = "old", Kind = Questions.PeaceOffer, From = "a", To = "b" };
        RuledByThisPlayer("b");
        Questions.Received(question);
        Questions.ShowNext();
        Assert.Empty(InformationManager.Asked); // no session

        StartSession();
        Questions.Received(question);
        Campaign.Current.ConversationManager.IsConversationInProgress = true;
        Questions.ShowNext();
        Assert.Empty(InformationManager.Asked);
        Campaign.Current.ConversationManager.IsConversationInProgress = false;
        // Sent again a day later, before the player saw it.
        Questions.Received(question);
        Questions.Received(new Question { Title = "News", Text = "you lost" });
        Questions.ShowNext();
        InformationManager.WindowOpen = true;
        var asked = Assert.Single(InformationManager.Asked);
        Assert.StartsWith("Peace: old", asked.Text);
        Assert.Equal((true, 120f), (asked.HasNo, asked.Seconds));
        // And again while it is on the screen.
        Questions.Received(question);
        Questions.ShowNext();
        Assert.Single(InformationManager.Asked);

        asked.TooLate();
        Assert.Equal(["Answer Peace|a|b"], _link.Requested);
        InformationManager.WindowOpen = false;
        Questions.ShowNext();
        Assert.Equal((2, false, 0f), (InformationManager.Asked.Count, InformationManager.Asked[1].HasNo, InformationManager.Asked[1].Seconds));
        InformationManager.Asked[1].Yes();
        Assert.Single(_link.Requested);
        Questions.ShowNext();
        Assert.Equal(2, InformationManager.Asked.Count);

        Questions.Received(question);
        Questions.ShowNext();
        InformationManager.Asked[2].Yes();
        Assert.Equal("Answer Peace|a|b 1", _link.Requested[^1]);
        // Left the game with one unread.
        Questions.Received(question);
        StartGame();
        Questions.ShowNext();
        Assert.Equal(3, InformationManager.Asked.Count);
    }

    private static readonly Dictionary<string, Action<DiplomacyPatchTests, Kingdom, Kingdom>> Meanwhile = new()
    {
        ["nothing"] = (_, _, _) => { },
        ["gave up the throne"] = (_, own, _) => own.RulingClan = new Clan(),
        ["left the kingdom"] = (_, _, _) => Hero.MainHero.Clan.Kingdom = null,
        ["rules another kingdom"] = (test, _, maker) => maker.Enemies.Add(test.RuledByThisPlayer("new")),
        ["peace"] = (_, _, maker) => maker.Enemies.Clear(),
        ["ended"] = (_, _, maker) => maker.IsEliminated = true,
    };

    [Theory]
    [InlineData("Peace", "nothing", true)]
    [InlineData("Peace", "gave up the throne", false)]
    [InlineData("Peace", "left the kingdom", false)]
    [InlineData("Peace", "peace", false)]
    [InlineData("Peace", "ended", false)]
    [InlineData("Pact", "peace", true)] // two kingdoms at peace make a pact
    [InlineData("Pact", "gave up the throne", false)]
    [InlineData("Pact", "ended", false)]
    [InlineData("Pact", "rules another kingdom", false)]
    [InlineData("Peace", "rules another kingdom", false)]
    public void An_offer_that_is_over_before_the_ruler_saw_it_never_shows(string kind, string meanwhile, bool shows)
    {
        var own = RuledByThisPlayer("own");
        var maker = KingdomNamed("maker");
        Kingdom.All.AddRange([own, maker]);
        own.Enemies.Add(maker);
        maker.Enemies.Add(own);
        StartSession();
        Questions.Received(new Question { Id = "1", Title = kind, Text = "Do you accept?", Kind = kind, From = "maker", To = "own" });
        // The kingdom page is open.
        InformationManager.WindowOpen = true;
        Questions.ShowNext();
        Assert.Empty(InformationManager.Asked);

        Meanwhile[meanwhile](this, own, maker);
        InformationManager.WindowOpen = false;

        Assert.Equal(shows ? [kind + ": Do you accept?"] : [], News());
        Assert.Empty(_link.Requested);
    }

    private Kingdom RuledByThisPlayer(string id)
    {
        var kingdom = KingdomNamed(id);
        (Hero.MainHero, kingdom.RulingClan.Kingdom) = (Leading(kingdom.RulingClan), kingdom);
        return kingdom;
    }

    // One war as the server counted it, with rates of 0.5 and 0.75.
    private static WarExhaustionManager War(Kingdom first, Kingdom second, WarExhaustionRecord score, params WarExhaustionEventRecord[] entries)
    {
        var manager = WarExhaustionManager.Instance ??= new WarExhaustionManager();
        var key = new WarExhaustionManager.Kingdoms(first, second).Key;
        manager._warExhaustionScores[key] = score;
        manager._warExhaustionRates[key] = new WarExhaustionRecord(0.5f, 0.75f, default, default(WarExhaustionRecord.ActiveQuestState), false);
        manager._warExhaustionEventRecords[key] = [.. entries];
        Kingdom.All.AddRange(new[] { first, second }.Except(Kingdom.All));
        first.Enemies.Add(second);
        second.Enemies.Add(first);
        return manager;
    }

    // Diplomacy's last step to a peace, with a tribute of 7.
    private static void PeaceWith(Kingdom maker, Kingdom other, bool decided = false, params Town[] fiefs) =>
        typeof(KingdomPeaceAction).GetMethod("ApplyPeaceInternal", Any)!.Invoke(null, [maker, other, false, decided, "cost", 7, fiefs.ToList(), true, KingdomPeaceAction.Ends]);

    private static CampaignTime Day(int day) => CampaignTime.Milliseconds(day * 86400000L);

    // The id of the last question that was sent.
    private string? Newest() => _link.Sent.FindLast(sent => sent.Question.Id != null).Question.Id;

    private string? Reply(string? offer, bool yes, Hero player) => Do(Questions.Answer, offer!, player, amount: yes ? 1 : 0);

    [Fact]
    public void A_player_founds_joins_renames_and_leaves_a_faction_by_Diplomacys_own_rules()
    {
        var (own, lead, member) = Rebels();
        const string NotAMember = "Only the leader of a clan in a kingdom can do this.", BadName = "A faction can't have this name.", Gone = "This faction is gone.";
        string? Create(Hero player, string? name = "Free Men", int demand = 1) => Do("CreateFaction", "lead", player, amount: demand, name: name);

        Assert.Equal(NotAMember, Create(new Hero()));
        Assert.Equal(NotAMember, Create(new Hero { Clan = lead }));
        Assert.Equal(NotAMember, Create(Leading(new Clan())));
        Assert.All(new[] { null, "", " ", new string('a', 101), "a|b", "a\nb", "{a}", "<a>" }, name => Assert.Equal(BadName, Create(lead.Leader, name)));
        Assert.Equal(BadName, Create(lead.Leader, demand: 7));
        Assert.Equal("a ruler", Create(own.Leader));
        Assert.Empty(FactionList());

        Assert.Null(Create(lead.Leader));
        Assert.Equal("only one", Create(member.Leader));
        Assert.Equal((-100, 0), (lead.Influence, member.Influence));
        Assert.Equal(["Free Men Abdication lead: lead"], FactionList());

        Assert.Equal(Gone, Do("JoinFaction", "lead", member.Leader));
        Assert.Equal(Gone, Do("JoinFaction", "member", member.Leader, amount: 1));
        Assert.Equal("another kingdom", Do("JoinFaction", "lead", Leading(new Clan { Kingdom = KingdomNamed("other") }), amount: 1));
        Assert.Equal("Your clan is not in this faction.", Do("LeaveFaction", "lead", member.Leader, amount: 1));
        Assert.Null(Do("JoinFaction", "lead", member.Leader, amount: 1));
        Assert.Equal("already in it", Do("JoinFaction", "lead", member.Leader, amount: 1));

        Assert.Equal("Only the clan that leads this faction can do this.", Do("RenameFaction", "lead", member.Leader, amount: 1, name: "Mine"));
        Assert.Equal(BadName, Do("RenameFaction", "lead", lead.Leader, amount: 1, name: "a|b"));
        Assert.Null(Do("RenameFaction", "lead", lead.Leader, amount: 1, name: "The Just"));
        Assert.Equal(["The Just Abdication lead: lead member"], FactionList());

        Assert.Null(Do("LeaveFaction", "lead", lead.Leader, amount: 1));
        Assert.Equal(["made up Abdication member: member"], FactionList());
        Assert.Null(Do("LeaveFaction", "member", member.Leader, amount: 1));
        Assert.Empty(FactionList());
    }

    [Fact]
    public void A_rebellion_needs_its_leader_enough_strength_and_no_player_of_it_in_a_battle()
    {
        var (own, lead, member) = Rebels();
        var faction = Found(new AbdicationFaction(lead), member);
        (own.CurrentTotalStrength, lead.CurrentTotalStrength, member.CurrentTotalStrength) = (100, 30, 20.3f);
        string? Rebel(Clan clan) => Do("StartRebellion", "lead", clan.Leader, amount: 1);

        Assert.Equal("Only the clan that leads this faction can do this.", Rebel(member));
        // Diplomacy shows both sides as 50, and its button is grey.
        Assert.Equal("Your faction is not strong enough yet.", Rebel(lead));
        member.CurrentTotalStrength = 40;
        member.Leader.PartyBelongedTo = new MobileParty { MapEvent = "battle" };
        // An AI clan in a battle is Diplomacy's own business.
        Assert.False(Factions.PlayerInBattle(faction, _link));
        _link.Players.Add(member);
        Assert.Equal("A player of this faction is in a battle. Try again after it.", Rebel(lead));
        // The same for the day an AI clan begins it.
        StartRebellionAction.Apply(faction);
        Assert.False(faction.AtWar);

        member.Leader.PartyBelongedTo.MapEvent = null;
        Assert.Null(Rebel(lead));
        Assert.True(faction.AtWar);
        Assert.Equal("The rebellion has already begun.", Do("LeaveFaction", "lead", member.Leader, amount: 1));
    }

    [Fact]
    public void Only_the_ruler_gives_in_and_only_to_rebels_who_want_the_throne()
    {
        var (own, lead, member) = Rebels();
        Found(new SecessionFaction(lead)).StartRebellion(new Kingdom());
        Assert.Equal(Requests.NotTheRuler, Do("GiveIn", "own", member.Leader));
        Assert.Equal("No rebels fight for your throne.", Do("GiveIn", "own", own.Leader));
        RebelFactionManager.Instance = new RebelFactionManager();
        FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        Recruitment.Forget();
        StartRebellionAction.Apply(Found(new AbdicationFaction(lead)));
        Assert.NotEqual(own, lead.Kingdom);

        // A rebel who is a player can't change sides in the middle of a battle.
        _link.Players.Add(lead);
        lead.Leader.PartyBelongedTo = new MobileParty { MapEvent = "battle" };
        Assert.Equal("A player of this faction is in a battle. Try again after it.", Do("GiveIn", "own", own.Leader));
        lead.Leader.PartyBelongedTo.MapEvent = null;
        Assert.Null(Do("GiveIn", "own", own.Leader));
        Assert.Equal(own, lead.Kingdom);
        Assert.Empty(FactionList());
        Assert.Equal("No rebels fight for your throne.", Do("GiveIn", "own", own.Leader));
    }

    [Fact]
    public void Every_PC_gets_the_factions_with_the_servers_strengths_and_the_news_of_a_civil_war()
    {
        var (own, lead, member) = Rebels();
        (own.CurrentTotalStrength, lead.CurrentTotalStrength) = (1000, 300.4f);
        (Clan.PlayerClan, CampaignTime.Now) = (member, Day(1));
        var faction = Found(new AbdicationFaction(lead), member);
        faction.Rename(new TextObject("{=!}Free Men"));
        var server = RebelFactionManager.Instance;
        var founded = Server(new Settings(), SharedState.Full);
        Assert.Equal("Faction|own|1|lead||0|86400000|300|700|lead,member|Free Men", founded.Parts["Factions"]);

        // What a PC counts by itself is wrong.
        CoopSession.OnServer = false;
        _harmony.UnpatchAll(_harmony.Id);
        StartSession();
        var pc = RebelFactionManager.Instance = new RebelFactionManager();
        lead.CurrentTotalStrength = 5;
        Assert.False(SharedState.Receive(founded, _link));
        Assert.Equal(["Free Men Abdication lead: lead member"], FactionList());
        var got = Assert.Single(pc.RebelFactions[own]);
        Assert.Equal((300f, 700f, Day(1), false), (got.FactionStrength, got.LoyalistStrength, got.DateStarted, got.AtWar));
        Assert.Empty(News()); // from before this player came

        // The war begins.
        var window = new RebelFactionsVM();
        window.RefreshValues();
        RebelFactionManager.Instance = server;
        var rebels = _link.Kingdoms["rebels"] = new Kingdom { Name = "rebels" };
        faction.StartRebellion(rebels);
        var party = new MobileParty { Party = { Owner = lead.Leader } };
        MobileParty.All.AddRange([party, new MobileParty()]);
        lead.Kingdom = rebels;
        rebels.Settlements.Add(new Settlement());
        var war = Server(new Settings(), SharedState.Full);
        war.Full = false;
        RebelFactionManager.Instance = pc;
        Ran.Names.Clear();
        Assert.False(SharedState.Receive(war, _link));
        Assert.Contains("RebelFactionsVM.RefreshValues", Ran.Names);
        GC.KeepAlive(window);
        Assert.Equal(["Civil War: A civil war has broken out in own. lead leads the rebels, Free Men. They demand Abdication."], News());
        Assert.Equal((1, 1), (party.Party.Redrawn, rebels.Settlements[0].Party.Redrawn));
        Assert.Same(rebels, Assert.Single(pc.RebelFactions[own]).RebelKingdom);

        // And ends.
        (RebelFactionManager.Instance, CampaignTime.Now, CoopSession.OnServer, CoopSession.OnPlayerPc) = (server, Day(3), true, false);
        _harmony.UnpatchAll(_harmony.Id);
        Patch();
        faction.EnforceSuccess();
        Kingdom.All.Add(rebels);
        var over = Server(new Settings(), SharedState.Full);
        Assert.Equal(("rebels", "Dead|rebels\nLast|own|259200000|1"), (over.Parts["Kingdoms"], over.Parts["Factions"]));
        over.Full = false;
        rebels.IsEliminated = false;
        (RebelFactionManager.Instance, CoopSession.OnServer, CoopSession.OnPlayerPc) = (pc, false, true);
        Assert.False(SharedState.Receive(over, _link));
        Assert.Equal(["Civil War: own has lost its civil war to Free Men, and its ruler gives up the throne. You won."], News());
        Assert.Equal((0, rebels, Day(3)), (FactionList().Count, pc.DeadRebelKingdoms.Single(), pc.LastCivilWar[own]));
        Assert.True(rebels.IsEliminated);
    }

    [Fact]
    public void A_crushed_rebellion_a_new_kingdom_and_a_new_faction_are_told_to_the_right_players()
    {
        var (own, lead, member) = Rebels();
        var rebels = _link.Kingdoms["rebels"] = new Kingdom { Name = "rebels" };
        Clan.PlayerClan = member;
        CoopSession.OnServer = false;
        StartSession();
        List<string> Told(string before, string after)
        {
            Factions.Write(before, _link, false);
            Factions.Write(after, _link, true);
            return News();
        }
        const string War = "Faction|own|0|lead|rebels|1|5|3|7|lead|Free Men", Peace = "Faction|own|0|lead||0|5|3|7|lead|Free Men";

        Assert.Equal(["Civil War: own has crushed the rebellion of Free Men."], Told(War, "Last|own|9|0"));
        Assert.Equal(["Civil War: own has lost its civil war. rebels is now a kingdom of its own."], Told(War, "Last|own|9|1\nLast|rebels|9|"));
        // Also when Coop has not told this PC yet that their kingdom is gone.
        Assert.Equal(["Civil War: own has lost its civil war to Free Men, and its ruler gives up the throne."], Told(War.Replace("|own|0|", "|own|1|"), "Dead|rebels\nLast|own|9|1"));
        Assert.False(rebels.IsEliminated);
        // A vote for another ruler ended it.
        Assert.Equal(["Civil War: The civil war in own is over."], Told(War, "Last|own|9|"));
        Assert.Equal(["Rebel Faction: lead has founded a rebel faction in own, Free Men. They demand Secession."], Told("", Peace));
        InformationManager.Shown.Clear();
        _link.Things["third"] = new Clan { Name = "third" };
        Assert.Empty(Told(Peace, Peace.Replace("|lead|Free", "|lead,member,third|Free")));
        Assert.Equal(["third has joined Free Men."], InformationManager.Shown);
        // Another kingdom's factions are its own business, its wars are not.
        member.Kingdom = KingdomNamed("other");
        Assert.Empty(Told("", Peace));
        Assert.Single(Told(Peace, War));
    }

    [Fact]
    public void A_PC_that_lacks_a_clan_of_a_faction_asks_for_everything_again()
    {
        var (_, lead, member) = Rebels();
        Found(new SecessionFaction(lead), member);
        var push = Server(new Settings(), SharedState.Full);
        CoopSession.OnServer = false;
        StartSession();
        SharedState.Receive(push, _link);
        push.Full = false;
        Assert.False(SharedState.Receive(push, _link));

        _link.Things.Remove("member");
        Assert.True(SharedState.Receive(push, _link));
        Assert.NotNull(Features.On);
        Assert.Equal(["made up Secession lead: lead"], FactionList());
    }

    [Fact]
    public void A_civil_war_does_not_end_while_a_player_among_the_rebels_is_in_a_battle()
    {
        var (own, rebels, party) = CivilWarOfTwoPlayers();
        var other = KingdomNamed("other");
        party.MapEvent = "battle";
        void Peace(Kingdom maker, bool decided = false)
        {
            maker.Enemies.Add(own);
            PeaceWith(maker, own, decided);
        }

        Peace(rebels);
        Peace(rebels, decided: true);
        Assert.Empty(_link.Sent);
        Assert.Empty(KingdomPeaceAction.Accepted);
        // Another war of theirs can end.
        Peace(other, decided: true);
        Assert.Single(KingdomPeaceAction.Accepted);

        // The battle began while the ruler still read the offer.
        party.MapEvent = null;
        Peace(rebels);
        party.MapEvent = "battle";
        Assert.Equal("A player among the rebels is in a battle. You get this offer again after it.", Reply(Newest(), true, own.Leader));
        Assert.True(rebels.IsAtWarWith(own));
        party.MapEvent = null;
        Peace(rebels);
        Assert.Null(Reply(Newest(), true, own.Leader));
        Assert.False(rebels.IsAtWarWith(own));
    }

    // A player rules the old kingdom, and another one leads its rebels.
    private (Kingdom Own, Kingdom Rebels, MobileParty Party) CivilWarOfTwoPlayers()
    {
        var (own, lead, _) = Rebels();
        var rebels = KingdomNamed("rebels");
        var faction = Found(new SecessionFaction(lead));
        faction.AtWar = true;
        typeof(RebelFaction).GetProperty("RebelKingdom")!.SetValue(faction, rebels);
        _link.Players.UnionWith([lead, own.Leader]);
        lead.Leader.PartyBelongedTo = new MobileParty();
        return (own, rebels, lead.Leader.PartyBelongedTo);
    }

    [Fact]
    public void An_open_offer_stays_the_same_one_after_days_of_a_rebels_battle()
    {
        var (own, rebels, party) = CivilWarOfTwoPlayers();
        rebels.Enemies.Add(own);
        PeaceWith(rebels, own);
        var offer = Newest();
        foreach (var day in new[] { 1, 2, 3 })
        {
            CampaignTime.Now = Day(day);
            party.MapEvent = day < 3 ? "battle" : null;
            PeaceWith(rebels, own);
        }
        Assert.Equal(offer, Newest());
        Assert.Null(Reply(offer, true, own.Leader));
    }

    private sealed class BrokenWindow : ViewModel
    {
        public override void RefreshValues() => throw new InvalidOperationException("no window");
    }

    [Fact]
    public void A_factions_window_that_breaks_keeps_the_buttons_and_asks_for_nothing()
    {
        var (_, lead, _) = Rebels();
        Found(new SecessionFaction(lead));
        var push = Server(new Settings(), SharedState.Full);
        CoopSession.OnServer = false;
        StartSession();
        var window = new BrokenWindow();
        Factions.Showing(window);
        Assert.False(SharedState.Receive(push, _link));
        push.Full = false;
        Assert.False(SharedState.Receive(push, _link));
        Assert.NotNull(Features.On);
        Assert.Contains("the factions window could not be refreshed", Debug.Printed[^1]);
        GC.KeepAlive(window);
    }

    // The same on the PC of the player who leads the member.
    private (Kingdom Own, Clan Lead, Clan Member) RebelsOnAPc()
    {
        var rebels = Rebels();
        CoopSession.OnServer = false;
        StartSession();
        Clan.PlayerClan = rebels.Member;
        Features.On = Requests.On.Split(',');
        return rebels;
    }

    [Fact]
    public void The_factions_window_opens_only_when_the_server_runs_it_and_says_why_it_does_not()
    {
        RebelsOnAPc();
        Ran.Names.Clear();
        InformationManager.Shown.Clear();
        Features.On = null;
        new KingdomManagementVMMixin().ExecuteShowFactions();
        Features.On = ["DeclareWar"];
        new EncyclopediaFactionPageVMMixin().OpenFactions();
        Assert.Empty(Ran.Names);
        Assert.Equal([Features.NoAnswer, Features.ServerOff], InformationManager.Shown);

        Features.On = Requests.On.Split(',');
        new KingdomManagementVMMixin().ExecuteShowFactions();
        new EncyclopediaFactionPageVMMixin().OpenFactions();
        Assert.Equal(2, Ran.Names.Count);
    }

    [Fact]
    public void Every_button_of_the_factions_window_asks_the_server_and_changes_nothing_itself()
    {
        var (_, lead, member) = RebelsOnAPc();
        var faction = Found(new AbdicationFaction(lead));
        var window = new RebelFactionItemVM(faction);
        void Answer(string? shown = null)
        {
            InformationManager.Shown.Clear();
            Requests.Answered(null);
            Assert.Equal(shown == null ? [] : [shown], InformationManager.Shown);
        }

        window.OnJoin();
        Answer("You joined made up.");
        window.OnLeave();
        Answer("You left made up.");
        var mine = new SecessionFaction(member);
        mine.Rename(new TextObject("{=!}Mine"));
        CreateFactionAction.Apply(mine);
        Answer();
        window.OnRename();
        FactionNameInquiry.Named(new TextObject("{=!}The Just"));
        Answer("Your faction is now called The Just.");
        StartRebellionAction.Apply(faction);
        Answer();
        Assert.Equal(["made up Abdication lead: lead"], FactionList());
        Assert.Equal(["JoinFaction lead 1", "LeaveFaction lead 1", "CreateFaction member 'Mine'", "RenameFaction lead 1 'The Just'", "StartRebellion lead 1"], _link.Requested);
    }

    [Fact]
    public void A_ruler_who_gives_up_asks_the_server_only_when_rebels_fight_for_the_throne()
    {
        var (own, lead, _) = RebelsOnAPc();
        var faction = Found(new AbdicationFaction(lead));
        // The game's own button. Without such a war it stays the game's.
        var game = new KingdomManager();
        game.AbdicateTheThrone(own);
        Assert.Equal(1, game.GaveUp);
        faction.AtWar = true;
        game.AbdicateTheThrone(own);
        Assert.Equal(1, game.GaveUp);
        // The answer is still open.
        InformationManager.Shown.Clear();
        new RebelFactionItemVM(faction).OnJoin();
        Assert.Equal([Requests.Busy], InformationManager.Shown);
        Assert.Equal(["GiveIn own"], _link.Requested);

        // A server that runs no civil wars can't end this one, so the game's own way has to stay.
        Features.On = ["DeclareWar"];
        game.AbdicateTheThrone(own);
        Assert.Equal(2, game.GaveUp);
        CoopSession.OnPlayerPc = false;
        game.AbdicateTheThrone(own);
        Assert.Equal(3, game.GaveUp);
    }

    [Fact]
    public void A_player_recruits_a_clan_from_the_talk_and_only_the_server_changes_anything()
    {
        var (_, lead, member) = RebelsOnAPc();
        _link.Players.Add(lead);
        (Clan.PlayerClan, Hero.MainHero, lead.Influence, CampaignTime.Now) = (lead, lead.Leader, 100, Day(1));
        var faction = Found(new AbdicationFaction(lead));
        var manager = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        void Answer() => Requests.Answered(null);

        // Until the server has answered, the talk refuses instead of changing anything on this PC.
        Features.On = null;
        Assert.False(RecruitFactionSupportAction.TryAskForSupport(member, faction, out var reason));
        Assert.Equal(Features.NoAnswer, reason.ToString());
        Assert.Null(RecruitFactionSupportAction.TryBeginPersuasion(member, faction, out _));
        Assert.Empty(_link.Requested);
        // A server that answered with no feature at all runs no Diplomacy either.
        Features.On = [""];
        Assert.False(RecruitFactionSupportAction.TryAskForSupport(member, faction, out reason));
        Assert.Equal(Features.NoAnswer, reason.ToString());
        Features.On = ["DeclareWar"];

        // Below the score, Diplomacy's own refusal, and nothing goes to the server.
        member.CurrentTotalStrength = 50;
        Assert.False(RecruitFactionSupportAction.TryAskForSupport(member, faction, out reason));
        Assert.Equal("I am not ready to support your demand. You will have to convince me.", reason.ToString());
        Assert.Empty(_link.Requested);

        // At the score the clan joins on the server's word; the lord's reply already reads the pledge days.
        member.CurrentTotalStrength = 100;
        Assert.True(RecruitFactionSupportAction.TryAskForSupport(member, faction, out reason));
        Assert.Equal(["RecruitAsk lead 1 other member"], _link.Requested);
        Assert.Contains(member, faction.Clans);
        var promised = Assert.Single(manager._records);
        Assert.True(promised.Resolved);
        Assert.True(promised.PledgeUntil.ToDays > CampaignTime.Now.ToDays);
        Assert.Equal(30, manager.GetPledgeDaysRemaining(member, faction));
        Answer();
        faction.RemoveClan(member);

        // Making the case: the server charges the influence and records the attempt, not this PC.
        _link.Requested.Clear();
        manager = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        (member.CurrentTotalStrength, lead.Influence) = (80, 100);
        var attempt = RecruitFactionSupportAction.TryBeginPersuasion(member, faction, out reason);
        Assert.NotNull(attempt);
        Assert.Equal(["RecruitBegin lead 1 other member"], _link.Requested);
        Assert.Equal(100, lead.Influence);
        Assert.True(manager.IsPendingAttempt(attempt));
        Answer();

        // Persuaded: the server is told; the local record shows the pledge at once.
        _link.Requested.Clear();
        Assert.True(RecruitFactionSupportAction.TryCompletePersuasion(attempt, true, out reason));
        Assert.Equal(["RecruitComplete lead 1 other member"], _link.Requested);
        Assert.True(attempt.Resolved);
        Assert.True(attempt.PledgeUntil.ToDays > CampaignTime.Now.ToDays);
        Assert.Contains(member, faction.Clans);
        Assert.Equal(30, manager.GetPledgeDaysRemaining(member, faction));
        Answer();

        // Not persuaded: the attempt ends on the server and the lord says so.
        _link.Requested.Clear();
        manager = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        faction.RemoveClan(member);
        (member.CurrentTotalStrength, lead.Influence) = (80, 100);
        attempt = RecruitFactionSupportAction.TryBeginPersuasion(member, faction, out reason);
        Answer();
        _link.Requested.Clear();
        Assert.False(RecruitFactionSupportAction.TryCompletePersuasion(attempt, false, out reason));
        Assert.Equal("You have not convinced me. My clan will not join your faction.", reason.ToString());
        Assert.Equal(["RecruitCancel lead 1 other member"], _link.Requested);
        Assert.False(manager.IsPendingAttempt(attempt));

        // Leaving the talk after making the case ends it on the server too.
        manager = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        (member.CurrentTotalStrength, lead.Influence) = (80, 100);
        attempt = RecruitFactionSupportAction.TryBeginPersuasion(member, faction, out reason);
        Answer();
        _link.Requested.Clear();
        Call(new FactionRecruitmentBehavior { _attempt = attempt }, "EndConversation");
        Assert.Equal(["RecruitCancel lead 1 other member"], _link.Requested);
        Assert.False(manager.IsPendingAttempt(attempt));

        // Diplomacy's daily cleanup would decide these on this PC; the server's list does.
        var expired = manager.StartAttempt(member, faction, 0f, -1f, -1f);
        expired.Resolve(false);
        Ran.Names.Clear();
        manager.Cleanup();
        Assert.DoesNotContain("FactionRecruitmentManager.Cleanup", Ran.Names);
        Assert.Contains(expired, manager._records);
    }

    [Fact]
    public void Finishing_the_talk_before_the_answer_to_make_the_case_arrives_still_completes()
    {
        var (_, lead, member) = RebelsOnAPc();
        _link.Players.Add(lead);
        (Clan.PlayerClan, Hero.MainHero, lead.Influence, CampaignTime.Now) = (lead, lead.Leader, 100, Day(1));
        Features.On = ["DeclareWar"];
        var faction = Found(new AbdicationFaction(lead));
        var manager = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        member.CurrentTotalStrength = 80;
        var attempt = RecruitFactionSupportAction.TryBeginPersuasion(member, faction, out _);
        Assert.True(Requests.Waiting);
        Assert.Equal(["RecruitBegin lead 1 other member"], _link.Requested);

        // No answer to Begin yet: this click is the newer one and replaces it.
        Assert.True(RecruitFactionSupportAction.TryCompletePersuasion(attempt, true, out var reason));
        Assert.Equal(["RecruitBegin lead 1 other member", "RecruitComplete lead 1 other member"], _link.Requested);
        Assert.True(Requests.Waiting);
        Assert.Equal(30, manager.GetPledgeDaysRemaining(member, faction));

        // The late answer to Begin is not taken for this click's.
        Requests.Answered(null, 1);
        Assert.True(Requests.Waiting);
        Requests.Answered(null);
        Assert.False(Requests.Waiting);
    }

    [Fact]
    public void The_server_charges_the_influence_keeps_the_pledge_and_refuses_by_Diplomacys_rules()
    {
        var (_, lead, member) = Rebels();
        (Clan.PlayerClan, Hero.MainHero, lead.Influence, CampaignTime.Now) = (lead, lead.Leader, 100, Day(1));
        var faction = Found(new AbdicationFaction(lead));
        var manager = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        string? Ask() => Do("RecruitAsk", "lead", lead.Leader, amount: 1, other: "member");
        string? Begin() => Do("RecruitBegin", "lead", lead.Leader, amount: 1, other: "member");
        string? Complete() => Do("RecruitComplete", "lead", lead.Leader, amount: 1, other: "member");
        string? Cancel() => Do("RecruitCancel", "lead", lead.Leader, amount: 1, other: "member");

        Assert.Equal("This faction is gone.", Do("RecruitAsk", "member", lead.Leader, amount: 1, other: "member"));
        Assert.Equal("This clan is no longer here.", Do("RecruitAsk", "lead", lead.Leader, amount: 1, other: "nobody"));
        member.CurrentTotalStrength = 50;
        Assert.Equal("I am not ready to support your demand. You will have to convince me.", Ask());
        Assert.DoesNotContain(member, faction.Clans);

        // Only the leader of the clan that leads the faction recruits.
        Assert.Equal("Only the clan that leads this faction can do this.", Do("RecruitAsk", "lead", member.Leader, amount: 1, other: "member"));
        // Another player's clan is never recruited without that player.
        _link.Players.Add(member);
        Assert.Equal("You can't recruit another player's clan.", Ask());
        _link.Players.Remove(member);

        // At the score the clan joins for free and is pledged.
        member.CurrentTotalStrength = 100;
        Assert.Null(Ask());
        Assert.Contains(member, faction.Clans);
        var pledged = Assert.Single(manager._records);
        Assert.True(pledged.Resolved);
        Assert.Equal(15 * 86400000d, pledged.CooldownUntil.ToMilliseconds, 3);
        Assert.Equal(31 * 86400000d, pledged.PledgeUntil.ToMilliseconds, 3);
        Assert.Contains("more days", Ask());

        // Below the score: the attempt charges the influence once and Complete joins a persuaded clan.
        manager = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        faction.RemoveClan(member);
        member.CurrentTotalStrength = 80;
        Assert.Null(Begin());
        Assert.Equal(75, lead.Influence);
        Assert.Contains("already making your case", Begin());
        Assert.Equal(75, lead.Influence);
        // Another player can't finish or end this leader's attempt.
        Assert.Equal("Only the clan that leads this faction can do this.", Do("RecruitComplete", "lead", member.Leader, amount: 1, other: "member"));
        Assert.Equal("Only the clan that leads this faction can do this.", Do("RecruitCancel", "lead", member.Leader, amount: 1, other: "member"));
        Assert.True(manager.HasPendingAttempt(member));
        Assert.Null(Complete());
        Assert.Contains(member, faction.Clans);
        var persuaded = Assert.Single(manager._records);
        Assert.True(persuaded.Resolved);
        Assert.Contains("more days", Complete());

        // Too little influence, or a clan too opposed: Diplomacy's own words and nothing charged.
        manager = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        faction.RemoveClan(member);
        member.CurrentTotalStrength = 60;
        Assert.Contains("too opposed", Begin());
        member.CurrentTotalStrength = 80;
        lead.Influence = 10;
        Assert.Equal("Not enough influence!", Begin());
        Assert.Equal(10, lead.Influence);
        Assert.Empty(manager._records);

        // A talk that fails or is left open ends on the server.
        (lead.Influence, member.CurrentTotalStrength) = (100, 80);
        Assert.Null(Begin());
        Assert.Null(Cancel());
        Assert.False(manager.HasPendingAttempt(member));
        Assert.DoesNotContain(member, faction.Clans);

        // The cooldown began with that attempt, so a fresh one is needed to begin again.
        manager = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        var clock = new DateTime(2027, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        Recruitment.Clock = () => clock;
        Assert.Null(Begin());
        Assert.Equal("Only the clan that leads this faction can do this.", Do("RecruitCancel", "lead", member.Leader, amount: 1, other: "member"));
        // A talk still being read is not ended after a few minutes.
        clock = clock.AddMinutes(5);
        Recruitment.Hour();
        Assert.True(manager.HasPendingAttempt(member));
        // One left open is ended in real time, not campaign time.
        clock = clock.AddMinutes(6);
        Recruitment.Hour();
        Assert.DoesNotContain(manager._records, record => !record.Resolved);
        Assert.DoesNotContain(member, faction.Clans);
    }

    [Fact]
    public void A_pledge_survives_the_servers_daily_cleanup_for_any_players_faction()
    {
        // The recruiting player's own Clan.PlayerClan; on the dedicated server it is the server's own hero instead.
        var (_, lead, member) = Rebels();
        _link.Players.Add(lead);
        (Clan.PlayerClan, Hero.MainHero, lead.Influence, CampaignTime.Now) = (lead, lead.Leader, 100, Day(1));
        var faction = Found(new AbdicationFaction(lead));
        var manager = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        member.CurrentTotalStrength = 100;
        Assert.Null(Do("RecruitAsk", "lead", lead.Leader, amount: 1, other: "member"));
        Assert.Contains(member, faction.Clans);

        // No player is at the keyboard: Clan.PlayerClan is somebody else, as it is on the server between requests.
        Clan.PlayerClan = new Clan { Kingdom = KingdomNamed("other") };
        Hero.MainHero = Clan.PlayerClan.Leader;
        manager.Cleanup();

        var record = Assert.Single(manager._records);
        Assert.True(record.PledgeUntil.ToDays > CampaignTime.Now.ToDays);
        Assert.Same(faction, manager.GetPledgedFaction(member));
        Assert.Equal(30, manager.GetPledgeDaysRemaining(member, faction));
    }

    [Fact]
    public void A_finished_rebellions_cooldown_does_not_break_the_state_and_other_players_see_the_pledge()
    {
        var (own, lead, member) = Rebels();
        _link.Players.Add(lead);
        (Clan.PlayerClan, Hero.MainHero, lead.Influence, CampaignTime.Now) = (lead, lead.Leader, 100, Day(1));
        var faction = Found(new AbdicationFaction(lead));
        var manager = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        member.CurrentTotalStrength = 100;
        Assert.Null(Do("RecruitAsk", "lead", lead.Leader, amount: 1, other: "member"));

        // The faction ends while the cooldown still runs; the server keeps the record and sends it without a faction.
        RebelFactionManager.Of(own).Remove(faction);
        var full = Server(new Settings(), SharedState.Full);
        var recruitment = full.Parts["Recruitment"];
        Assert.Contains("Record|member||0|1|0|1296000000|0|", recruitment);
        Assert.DoesNotContain("Score|", recruitment);

        // Player 2's PC: receives the list, then the factions are rebuilt. The cooldown stays and the check number matches.
        CoopSession.OnServer = false;
        _harmony.UnpatchAll(_harmony.Id);
        StartSession();
        var pc = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        RebelFactionManager.Instance = new RebelFactionManager();
        Assert.False(SharedState.Receive(full, _link));
        var dead = Assert.Single(pc._records);
        Assert.Equal((member, null, true), (dead.Clan, dead.Faction, dead.Resolved));
        Assert.Equal(14, pc.GetCooldownDaysRemaining(member));

        // A factions-only push with the same text must not wipe that record.
        var refresh = new Push { Parts = new() { ["Factions"] = full.Parts["Factions"] }, On = full.On, Check = full.Check };
        Assert.False(SharedState.Receive(refresh, _link));
        Assert.Single(pc._records);
    }

    [Fact]
    public void Completing_after_a_faction_push_pledges_against_the_current_faction()
    {
        var (own, lead, member) = Rebels();
        _link.Players.Add(lead);
        (Clan.PlayerClan, Hero.MainHero, lead.Influence, CampaignTime.Now) = (lead, lead.Leader, 100, Day(1));
        Found(new AbdicationFaction(lead));
        FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        var factionsText = Server(new Settings(), SharedState.Full).Parts["Factions"];
        void Answer() => Requests.Answered(null);

        CoopSession.OnServer = false;
        _harmony.UnpatchAll(_harmony.Id);
        StartSession();
        Features.On = ["DeclareWar"];
        var pc = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        RebelFactionManager.Instance = new RebelFactionManager();
        Factions.Write(factionsText, _link, false);
        var first = Assert.Single(RebelFactionManager.Instance.RebelFactions[own]);
        member.CurrentTotalStrength = 80;
        var attempt = RecruitFactionSupportAction.TryBeginPersuasion(member, first, out _);
        Assert.NotNull(attempt);
        Assert.Same(first, attempt.Faction);
        Answer();
        Assert.NotNull(Factions.FactionFor(lead, 1));

        // A push during the talk: new faction objects, and the pending record points at the new one. The talk's record does not.
        Factions.Write(factionsText, _link, false);
        var current = Assert.Single(RebelFactionManager.Instance.RebelFactions[own]);
        Assert.NotSame(first, current);
        Recruitment.Write("Record|member|lead|1|0|0|" + SharedState.Stamp(CampaignTime.DaysFromNow(14)) + "|0|25", _link);
        Assert.Same(current, Assert.Single(pc._records).Faction);

        // The player wins: the pledge lands on the faction the PC has now, so the lord's reply reads the days.
        Assert.True(RecruitFactionSupportAction.TryCompletePersuasion(attempt, true, out _));
        Assert.Contains(member, current.Clans);
        Assert.Equal(30, pc.GetPledgeDaysRemaining(member, current));
    }

    [Fact]
    public void A_clan_without_a_leader_does_not_break_the_servers_recruitment_list()
    {
        var (own, lead, member) = Rebels();
        _link.Players.Add(lead);
        (Clan.PlayerClan, Hero.MainHero, lead.Influence, CampaignTime.Now) = (lead, lead.Leader, 100, Day(1));
        Found(new AbdicationFaction(lead));
        FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        var orphan = new Clan { Name = "orphan", Kingdom = own, Leader = null };
        own.Clans.Add(orphan);
        var full = Server(new Settings(), SharedState.Full);
        Assert.Contains("Score|lead|1|member|", full.Parts["Recruitment"]);
        Assert.DoesNotContain("orphan", full.Parts["Recruitment"]);
    }

    [Fact]
    public void A_talk_open_during_a_faction_push_keeps_pointing_at_the_servers_faction()
    {
        var (_, lead, member) = Rebels();
        (Clan.PlayerClan, Hero.MainHero, lead.Influence, CampaignTime.Now) = (lead, lead.Leader, 100, Day(1));
        var faction = Found(new AbdicationFaction(lead));
        var old = faction;
        var full = Server(new Settings(), SharedState.Full);

        CoopSession.OnServer = false;
        _harmony.UnpatchAll(_harmony.Id);
        StartSession();
        Features.On = ["DeclareWar"];
        var behavior = new FactionRecruitmentBehavior();
        Call(behavior, "AskForSupport");
        behavior._faction = old;
        RebelFactionManager.Instance = new RebelFactionManager();
        Assert.False(SharedState.Receive(full, _link));
        var current = Assert.Single(RebelFactionManager.Instance.RebelFactions[old.ParentKingdom]);
        Assert.NotSame(old, current);
        Assert.Same(current, behavior._faction);
    }

    [Fact]
    public void A_pending_record_kept_on_a_PC_still_pledges_for_the_configured_days()
    {
        var (_, lead, member) = Rebels();
        _link.Players.Add(lead);
        (Clan.PlayerClan, Hero.MainHero, lead.Influence, CampaignTime.Now) = (lead, lead.Leader, 100, Day(1));
        Found(new AbdicationFaction(lead));
        FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        member.CurrentTotalStrength = 80;
        Assert.Null(Do("RecruitBegin", "lead", lead.Leader, amount: 1, other: "member"));
        var mid = Server(new Settings(), SharedState.Full);
        Assert.StartsWith("Record|member|lead|1|0|0|1296000000|0|25", mid.Parts["Recruitment"]);

        CoopSession.OnServer = false;
        _harmony.UnpatchAll(_harmony.Id);
        StartSession();
        var pc = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        RebelFactionManager.Instance = new RebelFactionManager();
        Assert.False(SharedState.Receive(mid, _link));
        var pending = Assert.Single(pc._records);
        Assert.False(pending.Resolved);

        // A pledge made locally from this record reads the configured 30 days, not a date in the past.
        DiplomacyMod.CallOn(pending, "Resolve", true);
        Assert.True(pending.PledgeUntil.ToDays > CampaignTime.Now.ToDays + 29);
    }

    [Fact]
    public void Every_PC_gets_the_cooldowns_and_pledges_and_keeps_them_on_the_servers_factions()
    {
        var (own, lead, member) = Rebels();
        _link.Players.Add(lead);
        (Clan.PlayerClan, Hero.MainHero, lead.Influence, CampaignTime.Now) = (lead, lead.Leader, 100, Day(1));
        Found(new AbdicationFaction(lead));
        FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        member.CurrentTotalStrength = 80;
        Assert.Null(Do("RecruitBegin", "lead", lead.Leader, amount: 1, other: "member"));
        Assert.Null(Do("RecruitComplete", "lead", lead.Leader, amount: 1, other: "member"));
        var full = Server(new Settings(), SharedState.Full);
        Assert.Equal("Record|member|lead|1|1|1|1296000000|2678400000|25\nScore|lead|1|lead|0\nScore|lead|1|member|80", full.Parts["Recruitment"]);

        CoopSession.OnServer = false;
        _harmony.UnpatchAll(_harmony.Id);
        StartSession();
        var pc = FactionRecruitmentManager.Instance = new FactionRecruitmentManager();
        RebelFactionManager.Instance = new RebelFactionManager();
        Assert.False(SharedState.Receive(full, _link));
        var got = Assert.Single(pc._records);
        var before = Assert.Single(RebelFactionManager.Instance.RebelFactions[own]);
        Assert.Same(before, got.Faction);
        Assert.Equal((member, true, 14, 30), (got.Clan, got.Resolved, pc.GetCooldownDaysRemaining(member), pc.GetPledgeDaysRemaining(member, before)));

        // The PC's own strength numbers differ; the score it counts and shows is the server's.
        member.CurrentTotalStrength = 5;
        Assert.Equal(80, RebelFactionScoringModel.GetDemandScore(member, before).ResultNumber);
        Assert.Equal(30, pc.GetPledgeDaysRemaining(member, before));

        // Another push of the factions makes new faction objects; the pledge and the score must still be the server's.
        var refresh = new Push { Parts = new() { ["Factions"] = full.Parts["Factions"] }, On = full.On, Check = full.Check };
        Assert.False(SharedState.Receive(refresh, _link));
        var after = Assert.Single(RebelFactionManager.Instance.RebelFactions[own]);
        Assert.NotSame(before, after);
        Assert.Same(after, Assert.Single(pc._records).Faction);
        Assert.Equal(30, pc.GetPledgeDaysRemaining(member, after));
        Assert.Equal(80, RebelFactionScoringModel.GetDemandScore(member, after).ResultNumber);
    }

    // On the server: a kingdom with its ruler's clan and two more.
    private (Kingdom Own, Clan Lead, Clan Member) Rebels()
    {
        CoopSession.OnServer = true;
        Patch();
        var (own, _, _) = Ruler();
        Clan lead = new() { Name = "lead", Kingdom = own }, member = new() { Name = "member", Kingdom = own };
        Leading(lead);
        Leading(member);
        own.Clans.AddRange([lead, member]);
        (_link.Things["lead"], _link.Things["member"]) = (lead, member);
        return (own, lead, member);
    }

    private static Hero Leading(Clan clan)
    {
        clan.Leader.Clan = clan;
        return clan.Leader;
    }

    private static RebelFaction Found(RebelFaction faction, params Clan[] members)
    {
        foreach (var clan in members)
            faction.AddClan(clan);
        RebelFactionManager.Of(faction.ParentKingdom).Add(faction);
        return faction;
    }

    private static List<string> FactionList() => RebelFactionManager.Instance.RebelFactions.Values.SelectMany(list => list)
        .Select(faction => $"{faction.Name} {faction.RebelDemandType} {faction.SponsorClan.Name}: {string.Join(" ", faction.Clans.Select(clan => clan.Name))}").ToList();

    // What the player reads next on the map, without the buttons.
    private static List<string> News()
    {
        InformationManager.Asked.Clear();
        for (var shown = -1; shown < InformationManager.Asked.Count;)
        {
            shown = InformationManager.Asked.Count;
            Questions.ShowNext();
        }
        return InformationManager.Asked.Select(asked => asked.Text[..asked.Text.LastIndexOf(' ')]).ToList();
    }

    [Fact]
    public void A_messenger_needs_the_servers_yes()
    {
        var (_, lord) = Apart();
        (CoopSession.OnServer, CoopSession.OnPlayerPc) = (false, true);
        Patch();
        Features.On = ["DeclareWar"];
        Assert.False(MessengerManager.CanSendMessengerWithCost(lord, null, out var why));
        Assert.Equal(Features.ServerOff, why.ToString());
        new EncyclopediaHeroPageVMMixin(lord).SendMessenger();
        Assert.Equal([Features.ServerOff], InformationManager.Shown);
        Assert.Empty(_link.Requested);
    }

    [Fact]
    public void A_messenger_costs_its_sender_and_arrives_only_for_them()
    {
        var (sender, lord) = Apart();
        Assert.Equal("Nobody knows where to find them.", Do("SendMessenger", "nobody", sender));
        sender.Gold = 99;
        Assert.Equal("Not enough gold!", Do("SendMessenger", "lord", sender));
        sender.Gold = 250;
        lord.IsActive = false;
        Assert.Equal("Nobody knows where to find Derthert.", Do("SendMessenger", "lord", sender));
        Assert.Equal(250, sender.Gold);
        lord.IsActive = true;
        _link.Players.Add(lord);
        Assert.Equal("You can't send a messenger to another player.", Do("SendMessenger", "lord", sender));
        Assert.Equal(250, sender.Gold);
        _link.Players.Clear();

        Assert.Null(Do("SendMessenger", "lord", sender));
        Assert.Equal(150, sender.Gold);
        Assert.Empty(After(9));
        lord.PartyBelongedTo.MapEvent = "battle";
        Assert.Empty(After(11));
        lord.PartyBelongedTo.MapEvent = null;
        _link.Offline.Add(sender);
        Assert.Empty(After(12));
        _link.Offline.Clear();
        var arrived = Assert.Single(After(13));
        Assert.Equal((sender, "Your messenger has reached Derthert. Do you want to talk to them now? If you decline, the messenger goes home."), (arrived.To, arrived.Question.Text));
        // Until they answer, the same one.
        Assert.Equal(arrived.Question.Id, Assert.Single(After(14)).Question.Id);

        Assert.Equal("This messenger is no longer there.", Reply(arrived.Question.Id, true, new Hero()));
        Assert.Null(Reply(arrived.Question.Id, false, sender));
        Assert.Empty(After(15));
        Assert.Equal("This messenger is no longer there.", Reply(arrived.Question.Id, true, sender));
        Assert.Empty(ConversationPartyHold.Held);
    }

    [Fact]
    public void A_messenger_never_takes_longer_than_the_servers_limit()
    {
        var (sender, _) = Apart();
        MessengerManager.Hours = 500;
        Assert.Null(Do("SendMessenger", "lord", sender));
        Assert.Empty(After(71));
        Assert.Single(After(73));
    }

    [Fact]
    public void A_messenger_can_have_an_accident_on_the_way_or_find_the_lord_dead_or_a_player()
    {
        var (sender, lord) = Apart();
        Assert.Null(Do("SendMessenger", "lord", sender));
        MBRandom.RandomFloat = 0;
        Settings.Instance.EnableMessengerAccidents = false;
        Assert.Empty(After(1));
        Settings.Instance.EnableMessengerAccidents = true;
        Assert.Equal(("The messenger got lost.", null), Told(After(2)));
        Assert.Empty(After(20));

        Assert.Null(Do("SendMessenger", "lord", sender));
        // They have arrived: no accident any more.
        Assert.NotNull(Told(After(31)).Id);
        lord.IsAlive = false;
        Assert.Equal(("Derthert is dead. Your messenger came back.", null), Told(After(32)));
        Assert.Empty(After(33));

        // A player who died goes on as their heir.
        lord.IsAlive = true;
        Assert.Null(Do("SendMessenger", "lord", sender));
        _link.Players.Add(lord);
        Assert.Equal(("Derthert is another player now. Your messenger came back.", null), Told(After(34)));
        _link.Players.Clear();
        Assert.Empty(After(50));

        static (string, string? Id) Told(List<(Hero To, Question Question)> sent) => (Assert.Single(sent).Question.Text, sent[0].Question.Id);
    }

    [Fact]
    public void The_server_holds_the_lords_party_until_the_talk_is_over()
    {
        var (sender, lord) = Apart();
        string? Answer(string id, int amount, object who) => Requests.Do(new Request { Kind = Questions.Answer, TargetId = id, Amount = amount, Who = who }, _link, sender);
        string Arrival(int hour)
        {
            var sentAt = CampaignTime.Now;
            Assert.Null(Do("SendMessenger", "lord", sender));
            var id = Assert.Single(After(hour)).Question.Id;
            // Back to when it was sent: a messenger that is still on the road cannot be answered.
            CampaignTime.Now = sentAt;
            Assert.Equal("This messenger is no longer there.", Answer(id, 1, "connection"));
            Assert.False(ConversationPartyHold.Held.ContainsKey("connection"));
            CampaignTime.Now = CampaignTime.Milliseconds(hour * 3600000L);
            return id;
        }

        var first = Arrival(11);
        Assert.Null(Answer(first, 1, "connection"));
        Assert.Equal(("the lord's party", "the player's party"), ConversationPartyHold.Held["connection"]);
        // Only the one who holds it lets go, and only of this talk.
        Assert.Null(Answer(first, 2, "other"));
        Assert.Null(Answer("Messenger|0|lord", 2, "connection"));
        Assert.Single(ConversationPartyHold.Held);
        Assert.Null(Answer(first, 2, "connection"));
        Assert.Empty(ConversationPartyHold.Held);

        // Another player talks to them.
        ConversationPartyHold.Held["other"] = ("the lord's party", "the other player's party");
        Assert.Equal("You can talk to Derthert, but you can't make a deal with them this time.", Answer(Arrival(22), 1, "connection"));
        Answer(first, 2, "connection");
        Assert.Equal(["other"], ConversationPartyHold.Held.Keys);

        // In an army it is the army's leader who stops. A lord without a party has nothing to stop.
        ConversationPartyHold.Held.Clear();
        lord.PartyBelongedTo.AttachedTo = new MobileParty();
        _link.Things["the army"] = lord.PartyBelongedTo.AttachedTo.Party;
        Assert.Null(Answer(Arrival(33), 1, "connection"));
        Assert.Equal("the army", ConversationPartyHold.Held["connection"].Party);
        ConversationPartyHold.Held.Clear();
        lord.PartyBelongedTo = null;
        Assert.Null(Answer(Arrival(44), 1, "connection"));
        Assert.Empty(ConversationPartyHold.Held);
    }

    private static readonly Dictionary<string, Action<DiplomacyPatchTests, MobileParty>> LordIs = new()
    {
        ["in a player's army"] = (test, party) =>
        {
            party.AttachedTo = new MobileParty();
            test._link.Things["the army"] = party.AttachedTo.Party;
            test._link.Players.Add(party.AttachedTo);
        },
        ["in a player's party"] = (test, party) => test._link.Players.Add(party),
        ["in a battle since then"] = (_, party) => party.MapEvent = "battle",
        ["already held for them"] = (_, _) =>
            (ConversationPartyHold.Held["connection"], ConversationPartyHold.For["connection"]) = (("the lord's party", "the player's party"), "Coop's own talk"),
    };

    [Theory]
    [InlineData("in a player's army")]
    [InlineData("in a player's party")]
    [InlineData("in a battle since then")]
    [InlineData("already held for them")]
    public void The_server_leaves_the_party_alone(string lordIs)
    {
        var (sender, lord) = Apart();
        Assert.Null(Do("SendMessenger", "lord", sender));
        var id = Assert.Single(After(11)).Question.Id;
        LordIs[lordIs](this, lord.PartyBelongedTo);
        var held = ConversationPartyHold.Held.Count;

        string? Answer(int amount) => Requests.Do(new Request { Kind = Questions.Answer, TargetId = id, Amount = amount, Who = "connection" }, _link, sender);
        Assert.Equal(held == 1 ? null : "You can talk to Derthert, but you can't make a deal with them this time.", Answer(1));
        Assert.Equal(held, ConversationPartyHold.Held.Count);
        Assert.Null(Answer(2));
        Assert.Equal(held, ConversationPartyHold.Held.Count);
    }

    [Fact]
    public void Messengers_are_in_the_save()
    {
        var (sender, _) = Apart();
        var save = new Store { IsLoading = false };
        Messengers.SyncData(save);
        Assert.Equal(0, save.Count);
        Assert.Null(Do("SendMessenger", "lord", sender));
        Messengers.SyncData(save);
        // Another world, without any.
        Messengers.SyncData(new Store());
        Assert.Empty(After(11));
        save.IsLoading = true;
        Messengers.SyncData(save);
        Assert.Equal(sender, Assert.Single(After(12)).To);
        // A new game whose save has nothing of ours.
        Messengers.Forget();
        Assert.Empty(After(13));
        // Only its text, because it needs the real game.
        Assert.Contains("Messengers.Forget();", SourceFiles.Method(SourceFiles.Read("ServerLoader.cs"), "internal static void OnGameStart("));
    }

    // The same on the PC of the player who sent it, and what the server asks them when the messenger arrives.
    private (Hero Lord, Question Arrival) ApartOnAPc()
    {
        var (_, lord) = Apart();
        (CoopSession.OnServer, CoopSession.OnPlayerPc) = (false, true);
        Patch();
        StartGame();
        PcSession.Begin(campaign: true);
        Features.On = Requests.On.Split(',');
        return (lord, new Question { Id = "Messenger|1|lord", Title = "Messenger Arrived", Text = "Talk?", From = "lord" });
    }

    [Fact]
    public void The_button_for_a_messenger_asks_the_server()
    {
        var (lord, _) = ApartOnAPc();
        Assert.True(MessengerManager.CanSendMessengerWithCost(lord, null, out _));
        new EncyclopediaHeroPageVMMixin(lord).SendMessenger();
        Requests.Answered(null);
        Assert.Equal(["Your messenger is on the way to Derthert."], InformationManager.Shown);
        Assert.Equal(["SendMessenger lord"], _link.Requested);
    }

    [Fact]
    public void A_messenger_waits_until_the_player_is_free_and_other_news_does_not_wait_for_it()
    {
        var (_, arrival) = ApartOnAPc();
        // In a town, say.
        MessengerManager.OnTheMap = false;
        Questions.Received(arrival);
        Questions.Received(new Question { Title = "Peace", Text = "It is over." });
        Assert.Equal(["Peace: It is over."], News());
        MessengerManager.OnTheMap = true;
        Assert.Equal(["Messenger Arrived: Talk?"], News());
        Assert.Equal(0, InformationManager.Asked[^1].Seconds);
    }

    [Fact]
    public void A_yes_while_the_lord_can_not_talk_keeps_the_messenger_waiting()
    {
        var (lord, arrival) = ApartOnAPc();
        Questions.Received(arrival);
        Assert.Single(News());
        lord.PartyBelongedTo.MapEvent = "battle";
        InformationManager.Asked[^1].Yes();
        lord.PartyBelongedTo.MapEvent = null;
        // Or another player goes on as that lord.
        _link.Players.Add(lord);
        InformationManager.Asked[^1].Yes();
        Assert.Empty(_link.Requested);
        Assert.Empty(CampaignMapConversation.With);

        // The server asks again.
        _link.Players.Remove(lord);
        Questions.Received(arrival);
        Assert.Single(News());
    }

    [Fact]
    public void The_talk_opens_after_a_yes_and_the_server_hears_when_it_is_over()
    {
        var (lord, arrival) = ApartOnAPc();
        Questions.Received(arrival);
        Assert.Single(News());
        InformationManager.Asked[^1].Yes();
        Assert.Equal(["Answer Messenger|1|lord 1"], _link.Requested);
        Assert.Equal((lord.CharacterObject, lord.PartyBelongedTo.Party), (CampaignMapConversation.With[0].Character, CampaignMapConversation.With[0].Party));

        // The server asked once more before it had the answer.
        Questions.Received(arrival);
        Assert.Empty(News());
        Assert.Single(_link.Requested);
        Campaign.Current.ConversationManager.IsConversationInProgress = false;
        Assert.Empty(News());
        Assert.Equal(["Answer Messenger|1|lord 1", "Answer Messenger|1|lord 2"], _link.Requested);
    }

    [Fact]
    public void A_talk_through_a_messenger_leaves_no_meeting_and_offers_no_army()
    {
        var (_, arrival) = ApartOnAPc();
        var lines = new LordConversationsCampaignBehavior();
        bool Line(string name, params object?[] arguments) => (bool)typeof(LordConversationsCampaignBehavior).GetMethod(name, Any)!.Invoke(lines, arguments)!;
        Questions.Received(arrival);
        Assert.Single(News());
        InformationManager.Asked[^1].Yes();

        // What the game's own talk takes for granted: a meeting to leave, and an army near enough to join.
        PlayerEncounter.LeaveEncounter = true;
        object?[] hint = [null];
        Assert.False(Line("conversation_lord_join_army_on_clickable_condition", hint));
        Assert.Equal("You can't do this through a messenger.", hint[0]!.ToString());
        Assert.False(Line("player_ask_to_join_players_army_on_condition"));

        Campaign.Current.ConversationManager.IsConversationInProgress = false;
        Assert.Empty(News());
        Assert.True(Line("player_ask_to_join_players_army_on_condition"));
        PlayerEncounter.Current = new PlayerEncounter();
        PlayerEncounter.LeaveEncounter = true;
        Assert.True(PlayerEncounter.LeaveEncounter);
    }

    // On the server: a player with a party and a lord far away with one.
    private (Hero Sender, Hero Lord) Apart()
    {
        CoopSession.OnServer = true;
        Hero sender = new() { Gold = 1000, PartyBelongedTo = new MobileParty() }, lord = new() { Name = "Derthert", PartyBelongedTo = new MobileParty() };
        Hero.MainHero = sender;
        (_link.Things["lord"], _link.Things["the lord's party"], _link.Things["the player's party"]) = (lord, lord.PartyBelongedTo.Party, sender.PartyBelongedTo.Party);
        return (sender, lord);
    }

    // What the server sends in the hour that begins so long after the start.
    private List<(Hero To, Question Question)> After(int hours)
    {
        CampaignTime.Now = CampaignTime.Milliseconds(hours * 3600000L);
        _link.Sent.Clear();
        Messengers.Hour(_link);
        return [.. _link.Sent];
    }

    private sealed class Store : IDataStore
    {
        private readonly Dictionary<string, object> _records = [];
        public int Count => _records.Count;
        public bool IsLoading { get; set; } = true;
        public bool SyncData<T>(string key, ref T data)
        {
            if (!IsLoading)
                _records.Add(key, data!);
            else if (_records.TryGetValue(key, out var value))
                data = (T)value;
            else
                return false;
            return true;
        }
    }

    [Fact]
    public void Without_a_session_a_push_changes_nothing()
    {
        Pacts("empire", "vlandia");
        Assert.False(SharedState.Receive(new Push { Parts = new() { ["Settings"] = "DeclareWarInfluenceCost=1", ["Pacts"] = "" }, On = "DeclareWar", Full = true }, _link));
        Assert.Equal((500, 1), (Settings.Instance.DeclareWarInfluenceCost, PactList().Count));
        Assert.Null(Features.On);
    }

    private static Push Changes(string? pacts, int check) => new() { Parts = pacts == null ? new() : new() { ["Pacts"] = pacts }, On = "", Check = check };

    private string? Do(string kind, string target, Hero player, string? fief = null, int amount = 0, string? name = null, string? other = null) =>
        Requests.Do(new Request { Kind = kind, TargetId = target, SettlementId = fief, Amount = amount, Name = name, OtherId = other }, _link, player);

    // The player of a request rules their own kingdom.
    private (Kingdom Own, Kingdom Other, Hero Ruler) Ruler()
    {
        var own = KingdomNamed("own");
        (own.RulingClan.Kingdom, own.Leader.Clan, Clan.PlayerClan) = (own, own.RulingClan, own.RulingClan);
        return (own, KingdomNamed("other"), own.Leader);
    }

    private void StartSession()
    {
        CoopSession.OnPlayerPc = true;
        Patch();
        StartGame();
    }

    // Reads as the server does, with its settings in place of this PC's.
    private Push Server(Settings settings, Func<ICoopLink, Push> read)
    {
        var (own, server) = (Settings.Instance, CoopSession.OnServer);
        (Settings.Instance, CoopSession.OnServer) = (settings, true);
        try { return read(_link); }
        finally { (Settings.Instance, CoopSession.OnServer) = (own, server); }
    }

    private Kingdom KingdomNamed(string id) =>
        _link.Kingdoms.TryGetValue(id, out var known) ? known : _link.Kingdoms[id] = new Kingdom { Name = id, Id = _link.Kingdoms.Count, RulingClan = new Clan() };

    private void Pacts(params string[] pair)
    {
        DiplomaticAgreementManager.Instance.Agreements.Clear();
        if (pair.Length > 0)
            Pact(pair[0], pair[1], 2000);
    }

    private void Pact(string first, string second, long end) => DiplomaticAgreementManager.RegisterAgreement(null!, null!,
        new NonAggressionPactAgreement(CampaignTime.Milliseconds(1000), CampaignTime.Milliseconds(end), KingdomNamed(first), KingdomNamed(second)));

    private static List<string> PactList() => DiplomaticAgreementManager.Instance.Agreements.Values.SelectMany(list => list)
        .Select(pact => $"{pact.Factions.Faction1.Name} {pact.Factions.Faction2.Name} {pact.EndDate.ToMilliseconds}").Order().ToList();

    private void Patch()
    {
        Assert.Empty(Patches.Apply(_harmony, CoopSession.OnServer));
    }

    internal sealed class FakeLink : ICoopLink
    {
        internal readonly HashSet<object> Players = [];
        internal readonly Dictionary<string, Kingdom> Kingdoms = [];
        internal readonly Dictionary<string, object> Things = [];
        internal bool PlayersOnly;
        internal int Asked;
        internal readonly List<string> Requested = [];
        internal readonly List<int> RequestIds = [];
        internal readonly HashSet<Hero> Offline = [];
        internal readonly List<(Hero To, Question Question)> Sent = [];
        // The players by their connection, and what the server did, in order.
        internal readonly Dictionary<object, Hero> Connections = [];
        internal readonly List<string> Happened = [];
        // The call that throws.
        internal string? Fails;

        private void Did(string call, string? happened)
        {
            if (Fails == call)
                throw new InvalidOperationException(call);
            if (happened != null)
                Happened.Add(happened);
        }

        private sealed class Acting(FakeLink link) : IDisposable
        {
            public void Dispose() => link.Happened.Add("itself again");
        }

        bool ICoopLink.TryGetId(object thing, out string id) => (id = Kingdoms.FirstOrDefault(k => k.Value == thing).Key ?? Things.FirstOrDefault(t => t.Value == thing).Key) != null;
        bool ICoopLink.TryGet<T>(string id, out T found)
        {
            Did("TryGet", null);
            return (found = (id == null ? null : Kingdoms.TryGetValue(id, out var kingdom) ? kingdom as T : Things.TryGetValue(id, out var thing) ? thing as T : null)!) != null;
        }
        bool ICoopLink.IsPlayer(object heroOrClan) => PlayersOnly || Players.Contains(heroOrClan);
        void ICoopLink.SendToAll(Push push) => Did("SendToAll", "changes " + string.Join(",", push.Parts.Keys));
        IDisposable ICoopLink.ActAs(object connection, out Hero player) => Connections.TryGetValue(connection, out player!) ? new Acting(this) : null!;
        void ICoopLink.Answer(object connection, string reason, int id) => Happened.Add($"answer {connection}: {reason ?? "done"}");
        void ICoopLink.Tell(object connection, string text) => Happened.Add($"tell {connection}: {text}");
        void ICoopLink.AskForState() => Asked++;
        bool ICoopLink.Send(Hero player, Question question)
        {
            Did("Send", "sent " + question.Title);
            if (!Offline.Contains(player))
                Sent.Add((player, question));
            return !Offline.Contains(player);
        }
        void ICoopLink.Ask(Request request)
        {
            RequestIds.Add(request.Id);
            Requested.Add(request.Kind + " " + request.TargetId + (request.SettlementId == null ? "" : " " + request.SettlementId) + (request.Amount == 0 ? "" : " " + request.Amount)
                + (request.Name == null ? "" : " '" + request.Name + "'") + (request.OtherId == null ? "" : " other " + request.OtherId));
        }
    }

    internal static Type Find(string name) => typeof(Settings).Assembly.GetType(name)!;

    private static CampaignGameStarter StartGame()
    {
        var starter = new CampaignGameStarter();
        Call(new SubModule(), "OnGameStart", new Game { GameType = new Campaign() }, starter);
        return starter;
    }

    // Calls every patched method once: "type.method ran result, out values, what the button shows".
    private static List<string> CallAll()
    {
        InformationManager.Shown.Clear();
        var kingdom = new Kingdom { RulingClan = new Clan() };
        Clan.PlayerClan = new Clan { Kingdom = kingdom };
        return Patches.Targets.SelectMany(target =>
        {
            var type = Find(target[..target.LastIndexOf('.')]);
            return type.GetMethods(Any | BindingFlags.DeclaredOnly).Where(method => method.Name == target[(target.LastIndexOf('.') + 1)..]).Select(method =>
            {
                Ran.Names.Clear();
                var on = method.IsStatic ? null : type.IsAbstract ? new SecessionFaction(Clan.PlayerClan) : Activator.CreateInstance(type, true);
                object?[] arguments = method.GetParameters().Select(p => p.ParameterType == typeof(Kingdom) ? kingdom
                    : p.ParameterType == typeof(Game) ? new Game { GameType = new Campaign() }
                    : p.ParameterType == typeof(RebelFaction) ? new SecessionFaction(Clan.PlayerClan)
                    : p.ParameterType == typeof(IGameStarter) ? new CampaignGameStarter()
                    : p.ParameterType == typeof(List<Town>) ? new List<Town>()
                    : p.Name == "settings" ? Settings.Instance : p.ParameterType == typeof(bool) ? (object)true : null).ToArray();
                var result = method.Invoke(on, arguments);
                var name = type.Name + "." + method.Name;
                var outs = method.GetParameters().Where(p => p.IsOut).Select(p => arguments[p.Position]?.ToString());
                var shows = type.GetProperties().Where(p => p.PropertyType == typeof(bool) && on != null).Select(p => p.GetValue(on)?.ToString());
                return name + (Ran.Names.SequenceEqual([name]) ? " ran " : " skipped ") + string.Join(", ", outs.Concat(shows).Prepend(result?.ToString()));
            });
        }).ToList();
    }

    private static object? Call(object on, string method, params object?[] arguments) => on.GetType().GetMethod(method, Any)!.Invoke(on, arguments);
}
