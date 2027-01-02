using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ModuleManager;

namespace DiplomacyCoopCompat
{
    // Starts Diplomacy on a dedicated server. Its DLLs, and those of the mods it needs, are only in client folders, so the
    // engine loads none of them there. This loads the needed ones from where the host's copies are and changes no file.
    // It names no type of MCM or Diplomacy, because the engine looks for every reference of a module's DLL by its bare name.
    internal static class ServerLoader
    {
        // The Server GUI shows this exit code as "The server refused to start" with the red lines, and never restarts after it.
        private const int RefusedStart = 8;
        private const string PcBin = "Gaming.Desktop.x64_Shipping_Client";

        private static Assembly _mod, _options;
        private static object _diplomacy;
        private static bool _startedByHost;

        internal static bool Started => _diplomacy != null;

        // Runs once every module has loaded, so the server's own search for Coop's files is in place, and before the server
        // loads its save, so Diplomacy's save types are found with all others.
        internal static void Start(Harmony harmony)
        {
            var modules = ModuleHelper.GetActiveModules();
            string Module(string id) => (modules.FirstOrDefault(m => m.Id == id)
                ?? throw new RefusedException("the mod " + id + " is not on this server")).FolderPath;
            string Bin(string id, string bin) => Path.GetFullPath(Path.Combine(Module(id), "bin", bin));
            var coop = Bin(modules.Any(m => m.Id == "Coop") ? "Coop" : "CoopNightly", Common.ConfigName);
            if (!File.Exists(Path.Combine(coop, "Coop.Api.dll")))
            {
                ModLog.Write("WARNING: Diplomacy is off on this server and for its players. It needs a newer Coop than this one (a Coop nightly with Coop.Api).");
                return;
            }

            // The managed Coop hosting keeps Bannerlord.MBOptionScreen without the PC's bin folder, so MCM's folder is found by its DLL.
            var options = LoaderRules.DllFolder(Module("Bannerlord.MBOptionScreen"), "Win64_Shipping_Client", "MCMv5.dll")
                ?? throw new RefusedException("the mod Bannerlord.MBOptionScreen has no MCMv5.dll on this server");
            string diplomacy = Bin("Bannerlord.Diplomacy", PcBin);
            // Never the Harmony mod's folder: the server has its own Harmony, and a second one would not see the first one's patches.
            var files = LoaderRules.Files(new[] { diplomacy, Bin("Bannerlord.ButterLib", PcBin), Bin("Bannerlord.UIExtenderEx", PcBin), options }, coop);
            // The server ships StoryMode.dll only here, and searches this folder itself only with War Sails on.
            files["StoryMode"] = Path.Combine(coop, "..", "..", "..", "NavalDLC", "bin", Common.ConfigName, "StoryMode.dll");
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
            {
                // A culture satellite (Foo.resources, Culture=de-DE) is never answered by simple name or from the mods' files.
                if (LoaderRules.IsSatellite(e.Name))
                    return null;
                // The managed Coop hosting already loaded some assemblies (Coop's own, and the module's DLLs), and .NET
                // Core refuses a second copy with the same name. Hand back the loaded copy.
                if (LoaderRules.LoadedFor(AppDomain.CurrentDomain.GetAssemblies(), e.Name) is { } loaded)
                    return loaded;
                var name = new AssemblyName(e.Name).Name;
                return files.TryGetValue(name, out var file) && File.Exists(file) ? Assembly.LoadFrom(Path.GetFullPath(file)) : null;
            };

            var game = modules.First(m => m.Id == "Native").Version;
            var dll = Path.Combine(diplomacy, "Bannerlord.Diplomacy." + game.Major + "." + game.Minor + "." + game.Revision + ".dll");
            if (!File.Exists(dll))
                throw new RefusedException("this Diplomacy has no " + Path.GetFileName(dll) + " for the server's game version");
            _mod = Load(dll);
            _options = Load(Path.Combine(options, "MCMv5.dll"));
            DiplomacyMod.Find = Find;
            var missing = LoaderRules.Missing(LoaderRules.ServerNeeds, Find);
            if (missing.Count > 0)
                throw new RefusedException("this version of Diplomacy, MCM or the game is not supported, missing: " + string.Join(", ", missing));

            // Before MCM reads the settings file.
            var failed = Patches.Apply(harmony, server: true);
            if (failed.Count > 0)
                throw new RefusedException("these parts of Diplomacy can't be changed for co-op: " + string.Join(", ", failed));
            StartSettings();

            // Diplomacy's own start without its screens and its log file. ButterLib is only a file here, so Diplomacy gets a
            // logger that writes nothing. When the server already ran Diplomacy's own start, its patches and its campaign
            // hooks are already its own and must not be made twice; its main patches must at least be there.
            const string PatchManager = "Diplomacy.PatchTools.PatchManager";
            var type = Find("Diplomacy.SubModule");
            var existing = type.GetProperty("Instance", DiplomacyMod.Any).GetValue(null);
            if (existing != null)
            {
                if (DiplomacyMod.Get(Find(PatchManager), null, "MainInstance") == null)
                    throw new RefusedException("Diplomacy is already started by this server but its main patches did not run");
                _diplomacy = existing;
                _startedByHost = true;
                ModLog.Write("Diplomacy is already started by this server; leaving its patches and campaign start as they are.");
            }
            else
            {
                var instance = Activator.CreateInstance(type, true);
                type.GetProperty("Instance", DiplomacyMod.Any).SetValue(null, instance);
                var log = Find("Diplomacy.LogFactory").GetMethod("Get", DiplomacyMod.Any).MakeGenericMethod(type).Invoke(null, null);
                type.GetProperty("Log", DiplomacyMod.Any).SetValue(null, log);
                DiplomacyMod.Call(PatchManager, "ApplyMainPatches", type.GetField("MainHarmonyDomain", DiplomacyMod.Any).GetValue(null));
                _diplomacy = instance;
            }
            var patches = (ICollection)DiplomacyMod.Get(DiplomacyMod.Get(Find(PatchManager), null, "MainInstance"), "Patches");
            ModLog.Write(Requests.On.Length > 0 ? "Players' Diplomacy buttons that work: " + Requests.On.Replace(",", ", ") + "."
                : "WARNING: this Diplomacy has changed, so its buttons stay off for the players.");
            ModLog.Write((_startedByHost ? "Diplomacy came already started with " : "Started " + Path.GetFileName(dll) + " with ")
                + patches.Count + " main patches.");
        }

        internal static void OnGameStart(Game game, IGameStarter starter)
        {
            Messengers.Forget();
            Questions.Forget();
            SharedState.Forget();
            Factions.Forget();
            Recruitment.Forget();
            CoopLink.PlayersAreBack = false;
            var campaign = (CampaignGameStarter)starter;
            if (_startedByHost)
            {
                // The engine called Diplomacy's OnGameStart before this one, so its behaviors are already in the list.
                // HourlyPush has to register before them (the game calls the listener added last first), so move them behind it.
                var theirs = campaign.CampaignBehaviors.Where(b => b.GetType().Assembly == _mod).ToList();
                foreach (var b in theirs)
                    campaign.RemoveBehavior(b);
                campaign.AddBehavior(new HourlyPush());
                foreach (var b in theirs)
                    campaign.AddBehavior(b);
            }
            else
            {
                campaign.AddBehavior(new HourlyPush());
                DiplomacyMod.CallOn(_diplomacy, "OnGameStart", game, starter);
            }
            ModLog.Write("Diplomacy joined the campaign: " + campaign.CampaignBehaviors.Count(b => b.GetType().Assembly == _mod) + " parts, "
                + campaign.Models.Count(m => m.GetType().Assembly == _mod) + " models.");
        }

        // The game calls the listener added last first, so this one goes in before Diplomacy's own and sees what they did this hour.
        private sealed class HourlyPush : CampaignBehaviorBase
        {
            private readonly HourlyStep _step = new HourlyStep();

            public override void RegisterEvents() => CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, _step.Run);

            public override void SyncData(IDataStore dataStore) => Messengers.SyncData(dataStore);
        }

        private static void StartSettings()
        {
            // The managed Coop hosting runs a module's DLLs on the server itself, so MCM may already have made Diplomacy's
            // settings and MCM's classes are set up once only. Run MCM's own start only when there are no settings yet.
            object settings = null;
            try { settings = DiplomacyMod.Settings; }
            catch (Exception e) { ModLog.Write("WARNING: could not read Diplomacy's settings before MCM starts: " + Why(e)); }
            var fromMcm = settings != null;
            if (settings == null)
            {
                var running = false;
                try { running = Find("MCM.Abstractions.BaseSettingsProvider").GetProperty("Instance", DiplomacyMod.Any).GetValue(null) != null; }
                catch (Exception e) { ModLog.Write("WARNING: could not ask MCM whether it is started: " + Why(e)); }
                // MCM has already done its one scan of the loaded assemblies, before Diplomacy's DLL was in the process:
                // booting it again would change a running MCM and still never add Diplomacy's settings.
                if (running)
                    throw new RefusedException("MCM started before Diplomacy was loaded, so it has no Diplomacy settings");
                // After Diplomacy's DLL is loaded: MCM looks for settings classes once.
                var mcm = new[] { "MCM.MCMSubModule", "MCM.Internal.MCMImplementationSubModule" }.Select(name => Activator.CreateInstance(Find(name), true)).ToList();
                Exception error = null;
                try
                {
                    foreach (var step in new[] { "OnSubModuleLoad", "OnBeforeInitialModuleScreenSetAsRoot" })
                        foreach (var part in mcm)
                            DiplomacyMod.CallOn(part, step);
                }
                catch (Exception e) { error = e; }
                // Settings made before the error are fine; a start that got nowhere names the error itself.
                try { settings = DiplomacyMod.Settings; }
                catch
                {
                    if (error != null)
                        ExceptionDispatchInfo.Capture(error).Throw();
                    throw;
                }
                if (settings == null && error != null)
                    ExceptionDispatchInfo.Capture(error).Throw();
                if (error != null)
                    ModLog.Write("WARNING: MCM failed after Diplomacy's settings were loaded: " + Why(error));
            }
            if (settings == null)
                throw new RefusedException("MCM did not load Diplomacy's settings");

            // A headless Linux server can fail to answer the game's platform file helper; the settings file is optional.
            string documents = null;
            try
            {
                documents = Path.GetFullPath(new PlatformFilePath(new PlatformDirectoryPath(PlatformFileType.User,
                    Path.Combine("Configs", "ModSettings", "Global", "Diplomacy") + Path.DirectorySeparatorChar), LoaderRules.SettingsFileName).FileFullPath);
            }
            catch (Exception e) { ModLog.Write("WARNING: the game gave no Documents settings folder: " + Why(e)); }
            var data = Environment.GetEnvironmentVariable("BANNERLORD_USER_DIR");
            var file = LoaderRules.SettingsFile(data, documents);
            if (file == null)
                ModLog.Write("WARNING: no Diplomacy settings file" + (fromMcm ? "; keeping the settings MCM already loaded" : "; using the values MCM loaded (defaults unless MCM has its own file)")
                    + ". Looked for " + LoaderRules.SettingsFileName
                    + (string.IsNullOrEmpty(data) ? "" : " in " + data) + (documents == null ? "" : " and for " + documents));
            else
                ReadFile(settings, file);
            SettingsValues.TurnOffUnbuilt(settings);
            ModLog.Write("Diplomacy settings" + (file == null ? "" : " from " + file) + ": " + string.Join(", ",
                SettingsValues.All(settings).Select(p => p.Name + "=" + Convert.ToString(p.GetValue(settings), CultureInfo.InvariantCulture))));
        }

        private static void ReadFile(object settings, string file)
        {
            try { SettingsValues.ReadFile(settings, File.ReadAllText(file)); }
            catch (Exception e) { throw new RefusedException("the settings file " + file + " can't be used: " + e.Message); }
        }

        private static Assembly Load(string file)
        {
            file = Path.GetFullPath(file);
            var loaded = LoaderRules.AlreadyLoaded(AppDomain.CurrentDomain.GetAssemblies(), file);
            if (loaded != null)
            {
                var where = string.IsNullOrEmpty(loaded.Location) ? "memory" : loaded.Location;
                ModLog.Write("Using " + Path.GetFileName(file) + " that is already loaded from " + where
                    + (string.Equals(loaded.Location, file, StringComparison.Ordinal) ? "." : " (asked for " + file + ")."));
            }
            var assembly = loaded ?? Assembly.LoadFrom(file);
            try { assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e)
            {
                throw new RefusedException(Path.GetFileName(file) + " can't be used here: " + string.Join("; ", e.LoaderExceptions.Select(x => x.Message).Distinct().Take(3)));
            }
            if (loaded == null && !string.Equals(assembly.Location, file, StringComparison.OrdinalIgnoreCase))
                throw new RefusedException("another " + Path.GetFileName(file) + " is loaded already: " + assembly.Location);
            return assembly;
        }

        private static string Why(Exception e)
        {
            e = LoaderRules.Unwrap(e);
            return e.GetType().Name + ": " + e.Message;
        }

        private static Type Find(string name) => _mod.GetType(name) ?? _options.GetType(name);

        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr process, uint code);

        // One line, then the end. A half started Diplomacy must never run a campaign, so an exit that hangs is forced after
        // 5 seconds, as the server does for its own. On the normal output: the engine keeps the error output for its own file.
        internal static void Refuse(Exception e)
        {
            Console.WriteLine(LoaderRules.RefusalLine(e));
            Console.Out.Flush();
            new Thread(() =>
            {
                Thread.Sleep(5000);
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    TerminateProcess(GetCurrentProcess(), RefusedStart);
                else
                    System.Diagnostics.Process.GetCurrentProcess().Kill();
            }) { IsBackground = true }.Start();
            Environment.Exit(RefusedStart);
        }
    }
}
