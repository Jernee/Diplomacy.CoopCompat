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
            "MCM.Abstractions.BaseSettingsProvider.Instance",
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
        // (Serilog): a mod's older copy next to the mod's DLL would be found first otherwise. A folder that is not there
        // gives no files; a missing DLL then shows where it is used (for example Load's missing-name refusal).
        internal static Dictionary<string, string> Files(IEnumerable<string> modFolders, string coopFolder)
        {
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in modFolders.SelectMany(folder => Directory.Exists(folder) ? Directory.GetFiles(folder, "*.dll") : Enumerable.Empty<string>()))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var coops = Path.Combine(coopFolder, name + ".dll");
                if (!files.ContainsKey(name))
                    files.Add(name, File.Exists(coops) ? coops : file);
            }
            return files;
        }

        // Where a module keeps its client DLLs. A PC has one bin folder; the managed Coop hosting can keep the same module
        // without it (Bannerlord.MBOptionScreen had no bin/Win64_Shipping_Client there), so the module folder is searched
        // for the DLL when the usual folder does not hold it. Always a full path, and the first match in ordinal order so
        // a host with two copies always picks the same one. Null when the DLL is nowhere in the module folder.
        internal static string DllFolder(string moduleFolder, string bin, string dllName)
        {
            var usual = Path.GetFullPath(Path.Combine(moduleFolder, "bin", bin));
            if (File.Exists(Path.Combine(usual, dllName)))
                return usual;
            if (!Directory.Exists(moduleFolder))
                return null;
            var found = Directory.GetFiles(moduleFolder, dllName, SearchOption.AllDirectories)
                .OrderBy(file => file, StringComparer.Ordinal)
                .Select(Path.GetDirectoryName).FirstOrDefault(folder => folder != null);
            return found == null ? null : Path.GetFullPath(found);
        }

        // The same assembly can already be in the process: the managed Coop hosting loads a module's DLLs on the server
        // itself, and .NET Core refuses a second copy with the same name (FileLoadException). Returns the loaded copy
        // when it is the same version as the file; null when no assembly of that name is loaded. Another version is refused.
        internal static Assembly AlreadyLoaded(IEnumerable<Assembly> loaded, string file)
        {
            var wanted = AssemblyName.GetAssemblyName(file);
            var assembly = loaded.FirstOrDefault(a => string.Equals(a.GetName().Name, wanted.Name, StringComparison.OrdinalIgnoreCase));
            if (assembly == null)
                return null;
            if (assembly.GetName().Version != wanted.Version)
                throw new RefusedException("another " + Path.GetFileName(file) + " is loaded already (loaded " + assembly.GetName().Version
                    + ", file is " + wanted.Version + ")" + (string.IsNullOrEmpty(assembly.Location) ? "" : ": " + assembly.Location));
            return assembly;
        }

        // A culture satellite request such as "Foo.resources, Culture=de-DE" (not "neutral"): never matched by simple name, or
        // a loaded copy in one culture would answer for another. Read as text so invariant-globalization servers don't throw.
        internal static bool IsSatellite(string requestedName)
        {
            const string marker = "Culture=";
            var at = requestedName.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
                return false;
            at += marker.Length;
            var end = requestedName.IndexOf(',', at);
            var culture = (end < 0 ? requestedName.Substring(at) : requestedName.Substring(at, end - at)).Trim();
            return culture.Length > 0 && !string.Equals(culture, "neutral", StringComparison.OrdinalIgnoreCase);
        }

        // The loaded assembly to hand back for an AssemblyResolve request, or null when none matches. Culture satellites
        // are never matched and dynamic assemblies are never handed out.
        internal static Assembly LoadedFor(IEnumerable<Assembly> loaded, string requestedName)
        {
            if (IsSatellite(requestedName))
                return null;
            var name = new AssemblyName(requestedName).Name;
            return loaded.FirstOrDefault(a => !a.IsDynamic
                && !IsSatellite(a.FullName ?? "")
                && string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
        }

        // The server's own file wins over the one Diplomacy's settings page writes in the Windows user's Documents.
        // Null when there is none: the values MCM loaded are used (normally Diplomacy's defaults).
        internal static string SettingsFile(string serverDataFolder, string documentsFile) =>
            new[] { string.IsNullOrEmpty(serverDataFolder) ? null : Path.Combine(serverDataFolder, SettingsFileName), documentsFile }
                .FirstOrDefault(file => file != null && File.Exists(file));

        // The message a reflection or failed static constructor hides; RefusalLine and the warnings both show this one.
        internal static Exception Unwrap(Exception e)
        {
            while ((e is TargetInvocationException || e is TypeInitializationException) && e.InnerException != null)
                e = e.InnerException;
            return e;
        }

        // Starts with a line break, or it lands glued to a half written engine line. FATAL makes the Server GUI show it in red
        // and on its "refused to start" card. RefusedException says why in plain words for the host; any other exception
        // names its type first. On the server the engine's own error output goes to its own file, so the line is printed
        // to stdout and on that card.
        internal static string RefusalLine(Exception e)
        {
            e = Unwrap(e);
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
