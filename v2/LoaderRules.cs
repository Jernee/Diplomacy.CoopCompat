using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace DiplomacyCoopCompat
{
    // The parts of the server's Diplomacy start that need no game, so the unit tests run them.
    internal static class LoaderRules
    {
        internal const string SettingsFileName = "DiplomacySettings_v1.2.json";

        // Used on both sides.
        private static IEnumerable<string> Shared =>
            SettingsValues.Unbuilt.Concat(new[] { SettingsValues.KeepFief, SettingsValues.WarExhaustion }).Select(name => "Diplomacy.Settings." + name)
                .Concat(Pacts.Needed).Concat(Fiefs.Needed).Concat(Expansionism.Needed).Concat(Kingdoms.Needed).Concat(Factions.Needed).Concat(Wars.Needed)
                .Concat(Questions.Needed).Concat(Messengers.Needed).Concat(Recruitment.Needed).Concat(Patches.Targets).Concat(Patches.Fields);

        // What a player's PC uses.
        internal static IEnumerable<string> PcNeeds => PcSession.Needed.Concat(Shared);

        // One missing name stops the server: no campaign may run on half of Diplomacy. It includes what only the PCs use, so
        // the host hears of a Diplomacy that doesn't fit before any player joins.
        internal static IEnumerable<string> ServerNeeds => ServerStart.Concat(PcNeeds).Distinct();

        private static readonly string[] ServerStart =
        {
            "Diplomacy.SubModule.Instance", "Diplomacy.SubModule.Log", "Diplomacy.SubModule.MainHarmonyDomain", "Diplomacy.SubModule.OnGameStart",
            "Diplomacy.LogFactory.Get", "Diplomacy.Settings.Instance",
            "Diplomacy.PatchTools.PatchManager.ApplyMainPatches", "Diplomacy.PatchTools.PatchManager.MainInstance", "Diplomacy.PatchTools.PatchManager.Patches",
            "MCM.MCMSubModule.OnSubModuleLoad", "MCM.MCMSubModule.OnBeforeInitialModuleScreenSetAsRoot",
            "MCM.Internal.MCMImplementationSubModule.OnSubModuleLoad", "MCM.Internal.MCMImplementationSubModule.OnBeforeInitialModuleScreenSetAsRoot",
        };

        internal static List<string> Missing(IEnumerable<string> names, Func<string, Type> find) =>
            names.Where(name =>
            {
                var dot = name.LastIndexOf('.');
                var isTheGames = name.StartsWith("TaleWorlds.", StringComparison.Ordinal);
                var type = isTheGames ? typeof(TaleWorlds.CampaignSystem.Kingdom).Assembly.GetType(name.Substring(0, dot)) : find(name.Substring(0, dot));
                return type == null || type.GetMember(name.Substring(dot + 1), DiplomacyMod.Any).Length == 0;
            }).ToList();

        // Every DLL of the mod folders by its bare name, the first folder first. Coop's own copy wins for a name both have
        // (Serilog): a mod's older copy next to the mod's DLL would be found first otherwise.
        internal static Dictionary<string, string> Files(IEnumerable<string> modFolders, string coopFolder)
        {
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in modFolders.SelectMany(folder => Directory.GetFiles(folder, "*.dll")))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var coops = Path.Combine(coopFolder, name + ".dll");
                if (!files.ContainsKey(name))
                    files.Add(name, File.Exists(coops) ? coops : file);
            }
            return files;
        }

        // The server's own file wins over the one Diplomacy's settings page writes in the Windows user's Documents.
        // Null when there is none: Diplomacy runs on its defaults.
        internal static string SettingsFile(string serverDataFolder, string documentsFile) =>
            new[] { string.IsNullOrEmpty(serverDataFolder) ? null : Path.Combine(serverDataFolder, SettingsFileName), documentsFile }
                .FirstOrDefault(file => file != null && File.Exists(file));

        // Starts with a line break, or it lands glued to a half written engine line. FATAL makes the Server GUI show it in red
        // and on its "refused to start" card.
        internal static string RefusalLine(Exception e)
        {
            while (e is TargetInvocationException && e.InnerException != null)
                e = e.InnerException;
            var kind = e is RefusedException ? "" : e.GetType().Name + ": ";
            return Environment.NewLine + ModLog.Tag + "FATAL: the server does not start, Diplomacy can't run on it: "
                + kind + e.Message.Replace("\r", "").Replace('\n', ' ');
        }
    }

    // A reason written for the host, so the line needs no exception name.
    internal sealed class RefusedException : Exception
    {
        internal RefusedException(string message) : base(message) { }
    }
}
