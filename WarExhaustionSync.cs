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
    // Diplomacy keeps exhaustion in a saveable manager Coop never replicates, so it runs on the host
    // only and every player's PC answers the mod's getters from a snapshot the host pushes.

    internal static class WarExhaustionSync
    {
        private const float FlushIntervalSeconds = 2f;
        private const float AskIntervalSeconds = 3f;

        private sealed class Entry
        {
            public string A;
            public string B;
            public float ExhaustionA;
            public float ExhaustionB;
            public float RateA;
            public float RateB;
            public int ResultA;
            public int ResultB;
            public int QuestState;

            public Entry Flipped()
            {
                return new Entry
                {
                    A = B,
                    B = A,
                    ExhaustionA = ExhaustionB,
                    ExhaustionB = ExhaustionA,
                    RateA = RateB,
                    RateB = RateA,
                    ResultA = ResultB,
                    ResultB = ResultA,
                    QuestState = QuestState,
                };
            }
        }

        // Immutable once built: the poller thread swaps the reference, readers copy it once.
        private sealed class State
        {
            public bool Enabled;
            public long Sequence;
            public Dictionary<string, Entry> Wars;
        }

        private static State _state;

        // Server side.
        private static volatile bool _dirty;
        private static DateTime _dirtySince;
        private static DateTime _lastPush = DateTime.MinValue;
        private static long _sequence;
        private static readonly System.Collections.Concurrent.ConcurrentQueue<object> Requesters =
            new System.Collections.Concurrent.ConcurrentQueue<object>();

        // Client side.
        private static DateTime _nextAsk = DateTime.MinValue;

        // Set while the server reads its own manager, so a patch on a getter cannot re-enter.
        [ThreadStatic]
        private static bool _building;

        internal static void Apply(Harmony harmony, Type manager, Type behavior)
        {
            // Clients answer from the snapshot; the server keeps using the real manager.
            Hook(harmony, manager, "GetWarExhaustion", nameof(GetExhaustion), prefix: true);
            Hook(harmony, manager, "GetWarExhaustionRate", nameof(GetRate), prefix: true);

            // The host marks the mirror dirty instead of pushing from a getter, which used to re-enter
            // itself through the patched getter and overflow the stack.
            HookAll(harmony, behavior, nameof(MarkDirty), "OnDailyTick", "OnRaidCompleted", "OnGameLoadFinished");
            HookAll(harmony, manager, nameof(MarkDirty), "RegisterWarExhaustion", "ClearWarExhaustion");

            SubModule.Log("War exhaustion sync hooked.");
        }

        // ---- Session ---- //

        // The host's setting, mirrored to clients through the snapshot.
        internal static bool HostEnabled => _state?.Enabled ?? true;

        internal static void ResetSession()
        {
            _state = null;
            _dirty = false;
            _dirtySince = default;
            _lastPush = DateTime.MinValue;
            _sequence = 0;
            _nextAsk = DateTime.MinValue;
            while (Requesters.TryDequeue(out _))
            {
            }
        }

        // Called from the game thread every application tick.
        internal static void Tick()
        {
            if (!Coop.InSession)
                return;

            if (Coop.OnServer)
                TickServer();
            else
                TickClient();
        }

        private static void TickServer()
        {
            while (Requesters.TryDequeue(out var requester))
                Push(requester);

            if (!_dirty || (DateTime.UtcNow - _dirtySince).TotalSeconds < FlushIntervalSeconds)
                return;
            if ((DateTime.UtcNow - _lastPush).TotalSeconds < FlushIntervalSeconds)
                return;

            Push(null);
        }

        private static void TickClient()
        {
            if (_state != null || DateTime.UtcNow < _nextAsk)
                return;

            _nextAsk = DateTime.UtcNow.AddSeconds(AskIntervalSeconds);
            CoopNet.Send(new NetworkRequestWarExhaustion { KnownSequence = _state?.Sequence ?? 0 });
        }

        // ---- Client: answer the mod's getters ---- //

        private static bool GetExhaustion(Kingdom kingdom1, Kingdom kingdom2, ref float __result)
        {
            if (!Coop.OnPlayerPc)
                return true;
            if (!TryEntry(kingdom1, kingdom2, out var entry))
                return true;

            __result = entry.ExhaustionA;
            return false;
        }

        private static bool GetRate(Kingdom kingdom1, Kingdom kingdom2, ref float __result)
        {
            if (!Coop.OnPlayerPc)
                return true;
            if (!TryEntry(kingdom1, kingdom2, out var entry))
                return true;

            __result = entry.RateA;
            return false;
        }

        // Before the first snapshot the save-loaded manager is exact as of the join, so let it answer.
        // After one, a pair that is missing has no exhaustion: the war ended.
        private static bool TryEntry(Kingdom kingdom1, Kingdom kingdom2, out Entry entry)
        {
            entry = null;
            var state = _state;
            if (state == null || kingdom1 == null || kingdom2 == null)
                return false;

            var a = kingdom1.StringId;
            var b = kingdom2.StringId;
            if (a == null || b == null || a == b)
                return false;

            if (state.Wars.TryGetValue(Key(a, b), out var found))
            {
                entry = string.Equals(found.A, a, StringComparison.Ordinal) ? found : found.Flipped();
            }
            else
            {
                entry = new Entry { A = a, B = b, RateA = 1f, RateB = 1f, QuestState = 0 };
            }

            return true;
        }

        private static string Key(string a, string b) =>
            string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;

        // ---- Server: build and send ---- //

        private static void MarkDirty()
        {
            if (!Coop.OnServer)
                return;

            if (!_dirty)
                _dirtySince = DateTime.UtcNow;
            _dirty = true;
        }

        private static void Push(object requester)
        {
            if (!Coop.OnServer || _building)
                return;

            var manager = Manager();
            if (manager == null)
                return;

            var snapshot = Build(manager);
            if (snapshot == null)
                return;

            _lastPush = DateTime.UtcNow;
            _dirty = false;

            if (requester != null)
                CoopNet.SendTo(requester, snapshot);
            else
                CoopNet.Send(snapshot);
        }

        private static NetworkWarExhaustionSnapshot Build(object manager)
        {
            _building = true;
            try
            {
                var wars = new List<WarExhaustionEntry>();
                var kingdoms = Kingdom.All.Where(k => k != null && !k.IsEliminated).ToList();
                for (var i = 0; i < kingdoms.Count; i++)
                {
                    for (var j = i + 1; j < kingdoms.Count; j++)
                    {
                        var k1 = kingdoms[i];
                        var k2 = kingdoms[j];
                        if (!k1.IsAtWarWith(k2))
                            continue;

                        wars.Add(new WarExhaustionEntry
                        {
                            A = k1.StringId,
                            B = k2.StringId,
                            ExhaustionA = ReadFloat(manager, "GetWarExhaustion", k1, k2),
                            ExhaustionB = ReadFloat(manager, "GetWarExhaustion", k2, k1),
                            RateA = ReadFloat(manager, "GetWarExhaustionRate", k1, k2),
                            RateB = ReadFloat(manager, "GetWarExhaustionRate", k2, k1),
                            ResultA = ReadInt(manager, "GetWarResult", k1, k2),
                            ResultB = ReadInt(manager, "GetWarResult", k2, k1),
                            QuestState = ReadInt(manager, "GetWarExhaustionQuestState", k1, k2),
                        });
                    }
                }

                return new NetworkWarExhaustionSnapshot
                {
                    Version = NetworkWarExhaustionSnapshot.CurrentVersion,
                    Sequence = ++_sequence,
                    Enabled = SubModule.WarExhaustionEnabledByHost(),
                    Wars = wars,
                };
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not build the war exhaustion snapshot: " + (ex.InnerException ?? ex).Message);
                return null;
            }
            finally
            {
                _building = false;
            }
        }

        private static object Manager()
        {
            try
            {
                var type = SubModule.TypeIn(SubModule.DiplomacyAssembly, "Diplomacy.WarExhaustion.WarExhaustionManager");
                return type == null ? null : AccessTools.Property(type, "Instance")?.GetValue(null, null);
            }
            catch
            {
                return null;
            }
        }

        private static float ReadFloat(object manager, string name, Kingdom k1, Kingdom k2) =>
            Read(manager, name, k1, k2) is float f ? f : 0f;

        private static int ReadInt(object manager, string name, Kingdom k1, Kingdom k2)
        {
            try
            {
                var value = Read(manager, name, k1, k2);
                return value == null ? 0 : Convert.ToInt32(value);
            }
            catch
            {
                return 0;
            }
        }

        private static object Read(object manager, string name, Kingdom k1, Kingdom k2)
        {
            try
            {
                var k1Field = k1.GetType();
                var method = manager.GetType()
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == 3);
                method ??= manager.GetType()
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic)
                    .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == 2);
                if (method == null || k1Field == null)
                    return null;

                var args = method.GetParameters().Length == 3
                    ? new object[] { k1, k2, method.GetParameters()[2].HasDefaultValue ? method.GetParameters()[2].DefaultValue : null }
                    : new object[] { k1, k2 };

                return method.Invoke(manager, args);
            }
            catch
            {
                return null;
            }
        }

        // ---- Message handlers: both only queue or swap, never touch the campaign ---- //

        internal static void OnSnapshotRequested(MessagePayload<NetworkRequestWarExhaustion> payload)
        {
            if (!Coop.OnServer || payload?.Who == null)
                return;

            // The receive runs on Coop's poller thread; the send happens in Tick on the game thread.
            Requesters.Enqueue(payload.Who);
        }

        internal static void OnSnapshotReceived(MessagePayload<NetworkWarExhaustionSnapshot> payload)
        {
            if (!Coop.OnPlayerPc || payload?.What == null)
                return;

            var snapshot = payload.What;
            if (snapshot.Version != NetworkWarExhaustionSnapshot.CurrentVersion)
            {
                SubModule.Log("Ignoring war exhaustion snapshot version " + snapshot.Version + ".");
                return;
            }

            var current = _state;
            if (current != null && snapshot.Sequence <= current.Sequence)
                return;

            var wars = new Dictionary<string, Entry>(StringComparer.Ordinal);
            if (snapshot.Wars != null)
            {
                foreach (var war in snapshot.Wars)
                {
                    if (war?.A == null || war.B == null)
                        continue;

                    wars[Key(war.A, war.B)] = new Entry
                    {
                        A = war.A,
                        B = war.B,
                        ExhaustionA = war.ExhaustionA,
                        ExhaustionB = war.ExhaustionB,
                        RateA = war.RateA,
                        RateB = war.RateB,
                        ResultA = war.ResultA,
                        ResultB = war.ResultB,
                        QuestState = war.QuestState,
                    };
                }
            }

            _state = new State { Enabled = snapshot.Enabled, Sequence = snapshot.Sequence, Wars = wars };
        }

        // ---- Hooking helpers ---- //

        private static void Hook(Harmony harmony, Type type, string name, string patch, bool prefix)
        {
            if (type == null)
                return;

            try
            {
                foreach (var method in AccessTools.GetDeclaredMethods(type).Where(m => m.Name == name))
                {
                    var hook = new HarmonyMethod(typeof(WarExhaustionSync), patch);
                    harmony.Patch(method, prefix: prefix ? hook : null, postfix: prefix ? null : hook);
                }
            }
            catch (Exception ex)
            {
                SubModule.Log("War exhaustion hook " + name + " failed: " + ex.Message);
            }
        }

        private static void HookAll(Harmony harmony, Type type, string patch, params string[] names)
        {
            foreach (var name in names)
                Hook(harmony, type, name, patch, prefix: false);
        }
    }
}
