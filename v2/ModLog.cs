using System;
using TaleWorlds.Library;

namespace DiplomacyCoopCompat
{
    internal static class ModLog
    {
        internal const string Tag = "[Diplomacy.CoopCompat] ";

        // On a server the host reads the normal output in the Server GUI. Debug.Print goes only to the engine's own log.
        internal static void Write(string text)
        {
            try
            {
                if (IsServer)
                    Console.WriteLine(Tag + text);
                else
                    Debug.Print(Tag + text);
            }
            catch { }
        }

        // For a step whose error must not stop what comes after it.
        internal static void Guard(string failed, Action step)
        {
            try { step(); }
            catch (Exception e) { Write("WARNING: " + failed + ": " + e); }
        }

        internal static bool IsServer => TaleWorlds.Library.Common.ConfigName.EndsWith("_Server", StringComparison.Ordinal);
    }
}
