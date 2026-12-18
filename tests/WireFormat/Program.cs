// Checks what Coop's packet layer requires of a message before the wire sees it: it implements
// Common.Messaging.ICommand / IEvent, and protobuf-net knows the type (MessagePacketHandler.Create
// throws "not serializable" otherwise). Then round-trips a snapshot with one war in it.
using System;
using System.Collections;
using System.IO;
using System.Reflection;
using Common.Messaging;
using ProtoBuf.Meta;

internal static class Program
{
    private static int Main(string[] args)
    {
        var dll = args.Length > 0 ? args[0] : "Diplomacy.CoopCompat.dll";
        var module = Assembly.LoadFrom(Path.GetFullPath(dll));

        var snapshotType = module.GetType("DiplomacyCoopCompat.NetworkWarExhaustionSnapshot", throwOnError: true);
        var requestType = module.GetType("DiplomacyCoopCompat.NetworkRequestWarExhaustion", throwOnError: true);
        var entryType = module.GetType("DiplomacyCoopCompat.WarExhaustionEntry", throwOnError: true);

        var failures = 0;
        failures += Assert(typeof(IEvent).IsAssignableFrom(snapshotType), "snapshot is an IEvent");
        failures += Assert(typeof(ICommand).IsAssignableFrom(requestType), "request is an ICommand");
        failures += Assert(RuntimeTypeModel.Default.IsDefined(snapshotType), "protobuf-net knows the snapshot");
        failures += Assert(RuntimeTypeModel.Default.IsDefined(requestType), "protobuf-net knows the request");

        var entry = Activator.CreateInstance(entryType);
        entryType.GetProperty("A").SetValue(entry, "empire");
        entryType.GetProperty("B").SetValue(entry, "vlandia");
        entryType.GetProperty("ExhaustionA").SetValue(entry, 41.5f);
        entryType.GetProperty("ExhaustionB").SetValue(entry, 12.25f);
        entryType.GetProperty("RateA").SetValue(entry, 0.75f);
        entryType.GetProperty("RateB").SetValue(entry, 0.5f);
        entryType.GetProperty("ResultA").SetValue(entry, 3);
        entryType.GetProperty("ResultB").SetValue(entry, 7);
        entryType.GetProperty("QuestState").SetValue(entry, 1);

        var listType = typeof(System.Collections.Generic.List<>).MakeGenericType(entryType);
        var list = (IList)Activator.CreateInstance(listType);
        list.Add(entry);

        var snapshot = (IMessage)Activator.CreateInstance(snapshotType);
        snapshotType.GetProperty("Version").SetValue(snapshot, 1);
        snapshotType.GetProperty("Sequence").SetValue(snapshot, 42L);
        snapshotType.GetProperty("Enabled").SetValue(snapshot, true);
        snapshotType.GetProperty("Wars").SetValue(snapshot, list);

        using var stream = new MemoryStream();
        RuntimeTypeModel.Default.Serialize(stream, snapshot);
        var size = stream.Length;
        stream.Position = 0;
        var back = RuntimeTypeModel.Default.Deserialize(stream, null, snapshotType);

        var wars = (IList)snapshotType.GetProperty("Wars").GetValue(back);
        var first = wars[0];
        failures += Assert((long)snapshotType.GetProperty("Sequence").GetValue(back) == 42L, "sequence survives");
        failures += Assert((bool)snapshotType.GetProperty("Enabled").GetValue(back), "enabled flag survives");
        failures += Assert((string)entryType.GetProperty("A").GetValue(first) == "empire", "kingdom ids survive");
        failures += Assert((float)entryType.GetProperty("ExhaustionA").GetValue(first) == 41.5f, "exhaustion survives");
        failures += Assert((int)entryType.GetProperty("ResultB").GetValue(first) == 7, "war result survives");

        Console.WriteLine("snapshot bytes: " + size);
        Console.WriteLine(failures == 0 ? "PASS" : "FAIL (" + failures + ")");
        return failures == 0 ? 0 : 1;
    }

    private static int Assert(bool condition, string name)
    {
        Console.WriteLine((condition ? "PASS  " : "FAIL  ") + name);
        return condition ? 0 : 1;
    }
}
