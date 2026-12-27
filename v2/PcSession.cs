using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;

namespace DiplomacyCoopCompat
{
    // Diplomacy on a player's PC from the start of a co-op game to its end. The player's own settings and, where Diplomacy
    // is off for the whole game, its own patches are back afterwards.
    internal static class PcSession
    {
        private const string Problem = "Diplomacy Coop Compat doesn't fit this version of Diplomacy. Some of its buttons may only change your PC.";

        private static Dictionary<PropertyInfo, object> _own;
        private static bool _patchesOff;

        // Some name of Diplomacy is missing on this PC.
        internal static bool Broken;

        // The settings object holds the session's values, not the player's own.
        internal static bool Active => _own != null;

        // One line for the player, shown when the map is there.
        internal static string Notice;

        // What this file uses by name.
        internal static readonly string[] Needed =
        {
            "Diplomacy.Settings.Instance", "Diplomacy.PatchTools.PatchManager.MainInstance", "Diplomacy.PatchTools.PatchManager.Harmony",
            "Diplomacy.PatchTools.PatchManager.Patches", "Diplomacy.PatchTools.PatchManager.RemoveCampaignPatches",
            "Diplomacy.PatchTools.PatchClass+Patch.Apply", "Diplomacy.PatchTools.PatchClass+Patch.Remove",
        };

        // Before Diplomacy's own game start, which reads its settings to choose its parts.
        internal static void Begin(bool campaign)
        {
            End();
            Questions.Forget();
            if (!campaign || !CoopSession.OnPlayerPc)
                return;
            Try(() =>
            {
                Features.On = null;
                Requests.Reset();
                Notice = Broken ? Problem : null;
                var settings = DiplomacyMod.Settings;
                _own = SettingsValues.All(settings).ToDictionary(p => p, p => p.GetValue(settings));
                SettingsValues.TurnOffUnbuilt(settings);
                if (!Broken && CoopSession.HasApi && !CoopSession.HostsHere)
                {
                    // Diplomacy only adds these two parts at the start of a game. The server's own values come later.
                    foreach (var part in _own.Keys.Where(p => p.Name == SettingsValues.KeepFief || p.Name == SettingsValues.WarExhaustion))
                        part.SetValue(settings, true);
                    // The server may have sent its state before this PC could take it: ask now that it can.
                    CoopLink.Current?.AskForState();
                    return;
                }
                // The server runs no Diplomacy, or this PC doesn't fit this Diplomacy: its rules must not change what this PC
                // shows or works out either.
                Features.On = new string[0];
                Notice = Broken ? Problem : (CoopSession.HasApi ? Features.NoServer : Features.OffIn019);
                _patchesOff = true;
                MainPatches("Remove");
            });
        }

        internal static void Started(IGameStarter starter)
        {
            if (!_patchesOff)
                return;
            Try(() =>
            {
                DiplomacyMod.Call("Diplomacy.PatchTools.PatchManager", "RemoveCampaignPatches");
                var diplomacy = DiplomacyMod.Find("Diplomacy.Settings").Assembly;
                ((List<GameModel>)starter.Models).RemoveAll(model => model.GetType().Assembly == diplomacy);
            });
            // Not before Diplomacy has added its parts: without this one, a host in the game's own menu would save the campaign without its values.
            Try(SettingsValues.HideWarExhaustion);
        }

        // At the end of every game, and before the next one starts.
        internal static void End()
        {
            Try(() =>
            {
                var own = _own;
                _own = null;
                if (own != null)
                {
                    var settings = DiplomacyMod.Settings;
                    foreach (var value in own)
                        value.Key.SetValue(settings, value.Value);
                }
            });
            if (!_patchesOff)
                return;
            _patchesOff = false;
            Try(() => MainPatches("Apply"));
        }

        private static void MainPatches(string method)
        {
            var main = DiplomacyMod.Get(DiplomacyMod.Find("Diplomacy.PatchTools.PatchManager"), null, "MainInstance");
            var harmony = DiplomacyMod.Get(main, "Harmony");
            foreach (var patch in (IEnumerable)DiplomacyMod.Get(main, "Patches"))
                DiplomacyMod.CallOn(patch, method, harmony);
        }

        // Never stops the game's own start or end.
        private static void Try(Action action)
        {
            try { action(); }
            catch (Exception e)
            {
                Notice = Problem;
                ModLog.Write("Diplomacy could not be prepared for this game: " + e);
            }
        }
    }
}
