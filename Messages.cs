using System.Collections.Generic;

using Common.Messaging;

using ProtoBuf;

namespace DiplomacyCoopCompat
{
    // Wire messages for the war-exhaustion mirror.
    //
    // Coop serializes any [ProtoContract] class in a loaded assembly (SerializableTypeMapper hashes
    // the type's full name into the wire id) and has no allowlist, so a compat module can add its
    // own message types without touching Coop's code. Both PCs run this module, so both agree on id.

    // One war, oriented the way the server saw it. Keyed by StringId so a late join and the server
    // agree on which war is which.
    [ProtoContract]
    internal sealed class WarExhaustionEntry
    {
        [ProtoMember(1)] public string A { get; set; }
        [ProtoMember(2)] public string B { get; set; }
        [ProtoMember(3)] public float ExhaustionA { get; set; }
        [ProtoMember(4)] public float ExhaustionB { get; set; }
        [ProtoMember(5)] public float RateA { get; set; }
        [ProtoMember(6)] public float RateB { get; set; }

        // WarResult and the quest state as each side sees them: the war detail panel and Diplomacy's
        // peace conditions read these directly instead of going through GetWarExhaustion.
        [ProtoMember(7)] public int ResultA { get; set; }
        [ProtoMember(8)] public int ResultB { get; set; }
        [ProtoMember(9)] public int QuestState { get; set; }
    }

    [ProtoContract]
    internal sealed class NetworkWarExhaustionSnapshot : IEvent
    {
        public const int CurrentVersion = 1;

        // Version lets the shape change later without a silent misread; Sequence lets a client drop a
        // reply that arrives after a newer broadcast.
        [ProtoMember(1)] public int Version { get; set; }
        [ProtoMember(2)] public long Sequence { get; set; }

        // The host's MCM setting, so a client shows war exhaustion only if the host enabled it.
        [ProtoMember(3)] public bool Enabled { get; set; }

        [ProtoMember(4)] public List<WarExhaustionEntry> Wars { get; set; }
    }

    // A client with no data yet, or whose numbers are stale, asking for the current snapshot.
    [ProtoContract]
    internal sealed class NetworkRequestWarExhaustion : ICommand
    {
        [ProtoMember(1)] public long KnownSequence { get; set; }
    }
}
