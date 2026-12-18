# Wire-format check (no game needed)

Builds here, then loads the freshly built `Diplomacy.CoopCompat.dll` with a real
protobuf-net 3.2.56 (the copy Coop 0.1.9 ships) and asserts the two things Coop's
packet layer requires of a message type:

- it implements `Common.Messaging.ICommand` / `IEvent`,
- `RuntimeTypeModel.Default.IsDefined(type)` is true (otherwise `MessagePacketHandler.Create`
  throws "not serializable"),
- and a snapshot round-trips with its arrays intact.

```bash
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 /opt/data/dotnet9/dotnet run -c Release
```

Paths in `Program.cs` / `dipwire.csproj` are absolute to this host; adjust for another machine.
