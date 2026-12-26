using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace DiplomacyCoopCompat
{
    // What this PC is right now. Read from Coop at run time: no Coop build is a reference of this DLL, so 0.1.9 loads it too.
    internal static class CoopSession
    {
        private static Assembly _gameInterface;
        private static MethodInfo _tryGetContainer;

        internal static bool OnServer => ModLog.IsServer;

        // True from the start of a co-op session until it ends. If a later Coop drops this method a session is assumed: co-op
        // stays safe, and single player loses Diplomacy's own buttons and daily parts.
        internal static bool OnPlayerPc
        {
            get
            {
                if (OnServer || !Loaded())
                    return false;
                return _tryGetContainer == null || (bool)_tryGetContainer.Invoke(null, new object[] { null });
            }
        }

        // A co-op game hosted from the game's own menu: this process owns the world, but only the dedicated server runs Diplomacy.
        internal static bool HostsHere => OnPlayerPc && AccessTools.Property(AccessTools.TypeByName("Common.ModInformation"), "IsServer")?.GetValue(null) is true;

        // Coop with addon support (after 0.1.9), so the server can run Diplomacy and answer.
        internal static bool HasApi => Loaded() && _gameInterface.GetReferencedAssemblies().Any(name => name.Name == "Coop.Api");

        private static bool Loaded()
        {
            if (_gameInterface != null)
                return true;
            var found = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly => assembly.GetName().Name == "GameInterface");
            if (found == null)
                return false;
            var container = found.GetType("GameInterface.ContainerProvider", false);
            _tryGetContainer = container == null ? null : AccessTools.Method(container, "TryGetContainer");
            if (_tryGetContainer == null)
                ModLog.Write("Could not read Coop's session state; assuming a session is running.");
            _gameInterface = found;
            return true;
        }
    }
}
