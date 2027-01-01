using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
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

        internal static bool Started => _diplomacy != null;

        // Runs once every module has loaded, so the server's own search for Coop's files is in place, and before the server
        // loads its save, so Diplomacy's save types are found with all others.
        internal static void Start(Harmony harmony)
        {
            var modules = ModuleHelper.GetActiveModules();
            string Bin(string id, string bin) => Path.GetFullPath(Path.Combine((modules.FirstOrDefault(m => m.Id == id)
                ?? throw new RefusedException("the mod " + id + " is not on this server")).FolderPath, "bin", bin));
            var coop = Bin(modules.Any(m => m.Id == "Coop") ? "Coop" : "CoopNightly", Common.ConfigName);
            if (!File.Exists(Path.Combine(coop, "Coop.Api.dll")))
            {
                ModLog.Write("WARNING: Diplomacy is off on this server and for its players. It needs a newer Coop than this one (a Coop nightly with Coop.Api).");
                return;
            }

            string diplomacy = Bin("Bannerlord.Diplomacy", PcBin), options = Bin("Bannerlord.MBOptionScreen", "Win64_Shipping_Client");
            // Never the Harmony mod's folder: the server has its own Harmony, and a second one would not see the first one's patches.
            var files = LoaderRules.Files(new[] { diplomacy, Bin("Bannerlord.ButterLib", PcBin), Bin("Bannerlord.UIExtenderEx", PcBin), options }, coop);
            // The server ships StoryMode.dll only here, and searches this folder itself only with War Sails on.
            files["StoryMode"] = Path.Combine(coop, "..", "..", "..", "NavalDLC", "bin", Common.ConfigName, "StoryMode.dll");
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
                files.TryGetValue(new AssemblyName(e.Name).Name, out var file) && File.Exists(file) ? Assembly.LoadFrom(Path.GetFullPath(file)) : null;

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
            // logger that writes nothing.
            var type = Find("Diplomacy.SubModule");
            var instance = Activator.CreateInstance(type, true);
            type.GetProperty("Instance", DiplomacyMod.Any).SetValue(null, instance);
            var log = Find("Diplomacy.LogFactory").GetMethod("Get", DiplomacyMod.Any).MakeGenericMethod(type).Invoke(null, null);
            type.GetProperty("Log", DiplomacyMod.Any).SetValue(null, log);
            const string PatchManager = "Diplomacy.PatchTools.PatchManager";
            DiplomacyMod.Call(PatchManager, "ApplyMainPatches", type.GetField("MainHarmonyDomain", DiplomacyMod.Any).GetValue(null));
            var patches = (ICollection)DiplomacyMod.Get(DiplomacyMod.Get(Find(PatchManager), null, "MainInstance"), "Patches");
            _diplomacy = instance;
            ModLog.Write(Requests.On.Length > 0 ? "Players' Diplomacy buttons that work: " + Requests.On.Replace(",", ", ") + "."
                : "WARNING: this Diplomacy has changed, so its buttons stay off for the players.");
            ModLog.Write("Started " + Path.GetFileName(dll) + " with " + patches.Count + " main patches.");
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
            campaign.AddBehavior(new HourlyPush());
            DiplomacyMod.CallOn(_diplomacy, "OnGameStart", game, starter);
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
            // After Diplomacy's DLL is loaded: MCM looks for settings classes once.
            var mcm = new[] { "MCM.MCMSubModule", "MCM.Internal.MCMImplementationSubModule" }.Select(name => Activator.CreateInstance(Find(name), true)).ToList();
            foreach (var step in new[] { "OnSubModuleLoad", "OnBeforeInitialModuleScreenSetAsRoot" })
                foreach (var part in mcm)
                    DiplomacyMod.CallOn(part, step);
            var settings = DiplomacyMod.Settings
                ?? throw new RefusedException("MCM did not load Diplomacy's settings");

            var documents = Path.GetFullPath(new PlatformFilePath(new PlatformDirectoryPath(PlatformFileType.User,
                "Configs\\ModSettings\\Global\\Diplomacy\\"), LoaderRules.SettingsFileName).FileFullPath);
            var data = Environment.GetEnvironmentVariable("BANNERLORD_USER_DIR");
            var file = LoaderRules.SettingsFile(data, documents);
            if (file == null)
                ModLog.Write("WARNING: no Diplomacy settings file, so its defaults are used. Looked for " + LoaderRules.SettingsFileName
                    + (string.IsNullOrEmpty(data) ? "" : " in " + data) + " and for " + documents);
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
            var assembly = Assembly.LoadFrom(file);
            try { assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e)
            {
                throw new RefusedException(Path.GetFileName(file) + " can't be used here: " + string.Join("; ", e.LoaderExceptions.Select(x => x.Message).Distinct().Take(3)));
            }
            if (!string.Equals(assembly.Location, file, StringComparison.OrdinalIgnoreCase))
                throw new RefusedException("another " + Path.GetFileName(file) + " is loaded already: " + assembly.Location);
            return assembly;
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
            new Thread(() => { Thread.Sleep(5000); TerminateProcess(GetCurrentProcess(), RefusedStart); }) { IsBackground = true }.Start();
            Environment.Exit(RefusedStart);
        }
    }
}
