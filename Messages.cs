using Common.Messaging;

using ProtoBuf;

namespace DiplomacyCoopCompat
{
    // Wire messages for the war-exhaustion mirror.
    //
    // Coop serializes any [ProtoContract] class found in a loaded assembly (Common/Serialization/
    // SerializableTypeMapper hashes the type's full name into the wire id), so a compat module can
    // add its own message types without touching Coop's code. Both PCs run this module, so both
    // resolve the same id.
    //
    // Direction: the server owns Diplomacy's WarExhaustionManager and pushes a snapshot; clients
    // only read it for their UI. A client asks once when it has no data yet.

    [ProtoContract]
    internal class NetworkRequestWarExhaustion : ICommand
    {
        [ProtoMember(1, IsRequired = true)]
        public int Nonce { get; set; }
    }

    [ProtoContract]
    internal class NetworkWarExhaustionSnapshot : IEvent
    {
        // One entry per war, oriented as (A, B) on the server.
        [ProtoMember(1)]
        public string[] KingdomA { get; set; }

        [ProtoMember(2)]
        public string[] KingdomB { get; set; }

        // Exhaustion and rate as KingdomA / KingdomB see them.
        [ProtoMember(3)]
        public float[] ExhaustionA { get; set; }

        [ProtoMember(4)]
        public float[] ExhaustionB { get; set; }

        [ProtoMember(5)]
        public float[] RateA { get; set; }

        [ProtoMember(6)]
        public float[] RateB { get; set; }

        public NetworkWarExhaustionSnapshot()
        {
            KingdomA = new string[0];
            KingdomB = new string[0];
            ExhaustionA = new float[0];
            ExhaustionB = new float[0];
            RateA = new float[0];
            RateB = new float[0];
        }

        public NetworkWarExhaustionSnapshot(string[] kingdomA, string[] kingdomB, float[] exhaustionA, float[] exhaustionB,
            float[] rateA, float[] rateB)
        {
            KingdomA = kingdomA;
            KingdomB = kingdomB;
            ExhaustionA = exhaustionA;
            ExhaustionB = exhaustionB;
            RateA = rateA;
            RateB = rateB;
        }
    }
}
