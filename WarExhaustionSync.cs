using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Common.Messaging;

using HarmonyLib;

using TaleWorlds.CampaignSystem;

namespace DiplomacyCoopCompat
{
    // War exhaustion in co-op.
    //
    // Coop lets only the server change the world, and Diplomacy keeps its war exhaustion in a
    // saveable manager (WarExhaustionManager) that Coop never replicates. So:
    //   * server: the mod's own WarExhaustionBehavior runs (the compat keeps it off on PCs), which
    //     accrues exhaustion, drives forced peace and feeds Diplomacy's peace terms.
    //   * servers: after each change the server pushes the per-war numbers to every client.
    //   * clients: the mod's manager stays empty, so its getters are answered from that snapshot.
    // What the snapshot does NOT carry is the per-event breakdown (raids, sieges, casualties) and the
    // victory/loss band — Diplomacy derives those from its private record lists, which this build
    // does not serialize yet. Those panels read as zeros on a player's PC and the server still makes
    // the real decisions. See PLAN.md, phase 3.
    internal static class WarExhaustionSync
    {
        private const float SnapshotPushIntervalSeconds = 10f;

        // Network handlers run on the poller thread while the UI reads on the game thread.
        private static readonly object SnapshotLock = new object();
        private static Dictionary<string, Entry> Snapshot = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private static DateTime _lastPush = DateTime.MinValue;
        private static bool _asked;

        private sealed class Entry
        {
            public string A;
            public string B;
            public float ExhaustionA;
            public float ExhaustionB;
            public float RateA;
            public float RateB;
        }

        internal static void Apply(Harmony harmony, Type manager, Type behavior)
        {
            CoopNet.EnsureSubscribed();

            // Clients read the mirror; the server keeps using the real manager.
            foreach (var method in Declared(manager).Where(m => m.Name == "GetWarExhaustion"))
                Hook(harmony, method, nameof(GetWarExhaustionPrefix), prefix: true);

            foreach (var method in Declared(manager).Where(m => m.Name == "GetWarExhaustionRate"))
                Hook(harmony, method, nameof(GetWarExhaustionRatePrefix), prefix: true);

            // Server: push after the daily accrual, and lazily whenever a war's numbers are read.
            foreach (var method in Declared(behavior).Where(m => m.Name == "OnDailyTick"))
                Hook(harmony, method, nameof(AfterDailyTick), prefix: false);

            foreach (var method in Declared(manager).Where(m => m.Name == "GetWarExhaustion"))
                Hook(harmony, method, nameof(PushIfDue), prefix: true);

            SubModule.Log("War exhaustion sync hooked.");
        }

        private static IEnumerable<MethodInfo> Declared(Type type)
        {
            if (type == null)
                return new MethodInfo[0];
            try { return AccessTools.GetDeclaredMethods(type).ToArray(); }
            catch (Exception ex)
            {
                SubModule.Log(type.Name + " could not be read for war exhaustion: " + ex.Message);
                return new MethodInfo[0];
            }
        }

        private static void Hook(Harmony harmony, MethodInfo method, string patch, bool prefix)
        {
            try
            {
                var hook = new HarmonyMethod(typeof(WarExhaustionSync), patch);
                harmony.Patch(method, prefix: prefix ? hook : null, postfix: prefix ? null : hook);
            }
            catch (Exception ex)
            {
                SubModule.Log("War exhaustion hook " + method.Name + " failed: " + ex.Message);
            }
        }

        // ---- Client side: answer the mod's getters from the snapshot ----

        private static bool GetWarExhaustionPrefix(Kingdom kingdom1, Kingdom kingdom2, ref float __result)
        {
            if (!Coop.OnPlayerPc)
                return true;

            AskIfEmpty();
            if (!TryLookup(kingdom1, kingdom2, out var entry, out var first))
                return true;

            __result = first ? entry.ExhaustionA : entry.ExhaustionB;
            return false;
        }

        private static bool GetWarExhaustionRatePrefix(Kingdom kingdom1, Kingdom kingdom2, ref float __result)
        {
            if (!Coop.OnPlayerPc)
                return true;

            if (!TryLookup(kingdom1, kingdom2, out var entry, out var first))
                return true;

            __result = first ? entry.RateA : entry.RateB;
            return false;
        }

        // A client that joins mid-war has no snapshot until the server's next push, so it asks once.
        private static void AskIfEmpty()
        {
            if (_asked)
                return;

            lock (SnapshotLock)
            {
                if (Snapshot.Count > 0)
                {
                    _asked = true;
                    return;
                }
            }

            _asked = true;
            CoopNet.Send(new NetworkRequestWarExhaustion { Nonce = Environment.TickCount });
        }

        private static bool TryLookup(Kingdom kingdom1, Kingdom kingdom2, out Entry entry, out bool first)
        {
            entry = null;
            first = false;
            if (kingdom1 == null || kingdom2 == null)
                return false;

            var a = kingdom1.StringId;
            var b = kingdom2.StringId;
            if (a == null || b == null || a == b)
                return false;

            lock (SnapshotLock)
            {
                if (!Snapshot.TryGetValue(Key(a, b), out entry))
                    return false;
            }

            first = string.Equals(entry.A, a, StringComparison.Ordinal);
            return true;
        }

        private static string Key(string a, string b) =>
            string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;

        // ---- Server side: build and push ----

        private static void AfterDailyTick() => Push(force: true, requester: null);

        private static bool PushIfDue()
        {
            if (Coop.OnServer)
                Push(force: false, requester: null);
            return true;
        }

        private static void Push(bool force, object requester)
        {
            if (!Coop.OnServer)
                return;
            if (!force && (DateTime.UtcNow - _lastPush).TotalSeconds < SnapshotPushIntervalSeconds)
                return;

            var manager = WarExhaustionManager();
            if (manager == null)
                return;

            try
            {
                var kingdomA = new List<string>();
                var kingdomB = new List<string>();
                var exhaustionA = new List<float>();
                var exhaustionB = new List<float>();
                var rateA = new List<float>();
                var rateB = new List<float>();

                var atWar = Kingdom.All.Where(k => k != null && !k.IsEliminated).ToList();
                for (var i = 0; i < atWar.Count; i++)
                {
                    for (var j = i + 1; j < atWar.Count; j++)
                    {
                        var k1 = atWar[i];
                        var k2 = atWar[j];
                        if (!k1.IsAtWarWith(k2))
                            continue;

                        // The mod's manager reads by kingdom pair; anything it does not track reads 0.
                        var e1 = ReadFloat(manager, "GetWarExhaustion", k1, k2);
                        var e2 = ReadFloat(manager, "GetWarExhaustion", k2, k1);
                        var r1 = ReadFloat(manager, "GetWarExhaustionRate", k1, k2);
                        var r2 = ReadFloat(manager, "GetWarExhaustionRate", k2, k1);

                        kingdomA.Add(k1.StringId);
                        kingdomB.Add(k2.StringId);
                        exhaustionA.Add(e1);
                        exhaustionB.Add(e2);
                        rateA.Add(r1);
                        rateB.Add(r2);
                    }
                }

                _lastPush = DateTime.UtcNow;
                var message = new NetworkWarExhaustionSnapshot(kingdomA.ToArray(), kingdomB.ToArray(),
                    exhaustionA.ToArray(), exhaustionB.ToArray(), rateA.ToArray(), rateB.ToArray());

                // A player who just asked is still in Coop's join gate for a moment: answer that peer
                // directly (SendImmediate) instead of relying on the broadcast they would miss.
                if (requester != null)
                    CoopNet.SendTo(requester, message);
                else
                    CoopNet.Send(message);
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not push war exhaustion: " + (ex.InnerException ?? ex).Message);
            }
        }

        private static MethodInfo _exhaustion;
        private static MethodInfo _rate;

        private static object WarExhaustionManager()
        {
            var type = SubModule.TypeIn(SubModule.DiplomacyAssembly, "Diplomacy.WarExhaustion.WarExhaustionManager");
            if (type == null)
                return null;

            var property = AccessTools.Property(type, "Instance");
            try { return property?.GetValue(null, null); }
            catch { return null; }
        }

        private static float ReadFloat(object manager, string methodName, Kingdom k1, Kingdom k2)
        {
            try
            {
                if (methodName == "GetWarExhaustion")
                    _exhaustion ??= AccessTools.Method(manager.GetType(), "GetWarExhaustion");
                else
                    _rate ??= AccessTools.Method(manager.GetType(), "GetWarExhaustionRate");

                var method = methodName == "GetWarExhaustion" ? _exhaustion : _rate;
                if (method == null)
                    return 0f;

                var value = method.Invoke(manager, new object[] { k1, k2 });
                return value is float f ? f : 0f;
            }
            catch { return 0f; }
        }

        // ---- Message handlers ----

        internal static void OnSnapshotRequested(MessagePayload<NetworkRequestWarExhaustion> payload)
        {
            if (!Coop.OnServer)
                return;

            // Coop publishes a received packet with the sending NetPeer as the payload source.
            Push(force: true, requester: payload.Who);
        }

        internal static void OnSnapshotReceived(MessagePayload<NetworkWarExhaustionSnapshot> payload)
        {
            if (!Coop.OnPlayerPc)
                return;

            var snapshot = payload.What;
            try
            {
                var count = snapshot.KingdomA?.Length ?? 0;
                var next = new Dictionary<string, Entry>(StringComparer.Ordinal);
                for (var i = 0; i < count; i++)
                {
                    var a = snapshot.KingdomA[i];
                    var b = snapshot.KingdomB[i];
                    if (a == null || b == null)
                        continue;

                    next[Key(a, b)] = new Entry
                    {
                        A = a,
                        B = b,
                        ExhaustionA = i < snapshot.ExhaustionA.Length ? snapshot.ExhaustionA[i] : 0f,
                        ExhaustionB = i < snapshot.ExhaustionB.Length ? snapshot.ExhaustionB[i] : 0f,
                        RateA = i < snapshot.RateA.Length ? snapshot.RateA[i] : 1f,
                        RateB = i < snapshot.RateB.Length ? snapshot.RateB[i] : 1f,
                    };
                }
                lock (SnapshotLock)
                    Snapshot = next;
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not read the war exhaustion snapshot: " + (ex.InnerException ?? ex).Message);
            }
        }
    }
}
