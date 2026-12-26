using Coop.Api;

namespace DiplomacyCoopCompat
{
    // Coop creates this and the handler at the start of every session. coop.addons.list shows it.
    public sealed class DiplomacyAddon : CoopAddon
    {
        public override int ApiVersion => CurrentApiVersion;
    }
}
