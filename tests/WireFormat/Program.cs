using System;
using System.Reflection;
using ProtoBuf;
using ProtoBuf.Meta;
using System.IO;

class Program
{
    static Program()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            var name = new AssemblyName(e.Name).Name;
            var path = "/opt/data/builds/blref/x_core/ref/net472/" + name + ".dll";
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
    }

    static int Main()
    {
        var asm = Assembly.LoadFrom("/opt/data/workspace/Diplomacy Coop Compat/Diplomacy.CoopCompat/bin/Release/Diplomacy.CoopCompat.dll");
        var snapshotType = asm.GetType("DiplomacyCoopCompat.NetworkWarExhaustionSnapshot", true);
        var requestType = asm.GetType("DiplomacyCoopCompat.NetworkRequestWarExhaustion", true);

        Console.WriteLine("snapshot implements ICommand/IEvent/IMessage: "
            + typeof(Common.Messaging.IMessage).IsAssignableFrom(snapshotType) + " / "
            + typeof(Common.Messaging.IEvent).IsAssignableFrom(snapshotType));
        Console.WriteLine("request implements ICommand: " + typeof(Common.Messaging.ICommand).IsAssignableFrom(requestType));

        // Coop refuses to send a message protobuf-net does not know (MessagePacketHandler.Create).
        Console.WriteLine("IsDefined(snapshot): " + RuntimeTypeModel.Default.IsDefined(snapshotType));
        Console.WriteLine("IsDefined(request):  " + RuntimeTypeModel.Default.IsDefined(requestType));

        dynamic snapshot = Activator.CreateInstance(snapshotType);
        var msg = (Common.Messaging.IMessage)snapshot;
        // fill through reflection like the sync does
        snapshotType.GetProperty("KingdomA").SetValue(snapshot, new[] { "empire", "vlandia" });
        snapshotType.GetProperty("KingdomB").SetValue(snapshot, new[] { "sturgia", "battania" });
        snapshotType.GetProperty("ExhaustionA").SetValue(snapshot, new[] { 41.5f, 0f });
        snapshotType.GetProperty("ExhaustionB").SetValue(snapshot, new[] { 12.25f, 0f });
        snapshotType.GetProperty("RateA").SetValue(snapshot, new[] { 0.75f, 1f });
        snapshotType.GetProperty("RateB").SetValue(snapshot, new[] { 0.5f, 1f });

        using var ms = new System.IO.MemoryStream();
        RuntimeTypeModel.Default.Serialize(ms, msg);
        Console.WriteLine("serialized bytes: " + ms.Length);

        ms.Position = 0;
        var back = (Common.Messaging.IMessage)RuntimeTypeModel.Default.Deserialize(ms, null, snapshotType);
        var b = back.GetType();
        var ka = (string[])b.GetProperty("KingdomA").GetValue(back);
        var ea = (float[])b.GetProperty("ExhaustionA").GetValue(back);
        var eb = (float[])b.GetProperty("ExhaustionB").GetValue(back);
        Console.WriteLine("round trip: " + string.Join(",", ka) + " | " + ea[0] + " / " + eb[0]);

        var ok = ka.Length == 2 && ea[0] == 41.5f && eb[0] == 12.25f;
        Console.WriteLine(ok ? "PASS" : "FAIL");
        return ok ? 0 : 1;
    }
}
