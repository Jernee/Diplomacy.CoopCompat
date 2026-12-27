using System;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace DiplomacyCoopCompat
{
    // Diplomacy in Bannerlord Coop. The server runs Diplomacy and decides; players' PCs show it. See ServerLoader for the
    // server's start, Patches for what a player's PC may not do itself, and PcSession for its settings during a session.
    public sealed class SubModule : MBSubModuleBase
    {
        private bool _done;
        private static DateTime _nextAsk = DateTime.MinValue;
        private static int _askDelay = 3;

        // Every module's DLLs are loaded by now.
        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            if (_done)
                return;
            _done = true;
            var harmony = new Harmony("coodsz.diplomacy.coopcompat");
            if (CoopSession.OnServer)
            {
                try { ServerLoader.Start(harmony); }
                catch (Exception e) { ServerLoader.Refuse(e); }
                return;
            }

            // Diplomacy's own loader picks one DLL per game version, such as Bannerlord.Diplomacy.1.5.7.
            var diplomacy = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
                assembly.GetName().Name.StartsWith("Bannerlord.Diplomacy.", StringComparison.Ordinal) && assembly.GetType("Diplomacy.Settings") != null);
            if (diplomacy == null)
            {
                ModLog.Write("Diplomacy is not loaded, nothing to do.");
                return;
            }
            // MCM's DLL is where Diplomacy's settings page comes from.
            var mcm = diplomacy.GetType("Diplomacy.Settings").BaseType.Assembly;
            DiplomacyMod.Find = name => diplomacy.GetType(name) ?? mcm.GetType(name);
            var problems = LoaderRules.Missing(LoaderRules.PcNeeds, DiplomacyMod.Find);
            problems.AddRange(Patches.Apply(harmony, server: false));
            PcSession.Broken = problems.Count > 0;
            ModLog.Write("Ready for " + diplomacy.GetName().Name + (problems.Count == 0 ? "." : ", but these are missing: " + string.Join(", ", problems.Distinct())));
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);
            if (!ServerLoader.Started || !(game.GameType is Campaign))
                return;
            try { ServerLoader.OnGameStart(game, gameStarterObject); }
            catch (Exception e) { ServerLoader.Refuse(e); }
        }

        protected override void OnApplicationTick(float dt)
        {
            // The server can end the player's kingdom while its page is open, and that page reads the kingdom every frame.
            if (PcSession.Active && GameStateManager.Current?.ActiveState is KingdomState && Clan.PlayerClan?.Kingdom == null)
                GameStateManager.Current.PopState(0);
            // Most buttons are on the kingdom page, not the map: the timeout has to run there too.
            if (PcSession.Active)
                Requests.Expire(DateTime.UtcNow);
            if (!(PcSession.Active || PcSession.Notice != null) || !(GameStateManager.Current?.ActiveState is MapState))
                return;
            // Coop loads behind its loading screen while the map already runs, after a new character and while a player catches up.
            if (LoadingWindow.IsLoadingWindowActive)
                return;
            if (PcSession.Active && Features.On != null)
                (_askDelay, _nextAsk) = (3, DateTime.MinValue);
            // A missed or failed full state leaves the buttons waiting: ask again, backing off up to a minute.
            if (PcSession.Active && !PcSession.Broken && Features.On == null && CoopSession.HasApi && !CoopSession.HostsHere && DateTime.UtcNow >= _nextAsk)
            {
                _nextAsk = DateTime.UtcNow.AddSeconds(_askDelay);
                _askDelay = Math.Min(_askDelay * 2, 60);
                ModLog.Guard("the server could not be asked for Diplomacy's state", () => CoopLink.Current?.AskForState());
            }
            Questions.ShowNext();
            if (PcSession.Notice == null)
                return;
            InformationManager.DisplayMessage(new InformationMessage(PcSession.Notice));
            PcSession.Notice = null;
        }

        public override void OnGameEnd(Game game)
        {
            base.OnGameEnd(game);
            PcSession.End();
            (_askDelay, _nextAsk) = (3, DateTime.MinValue);
        }
    }
}
