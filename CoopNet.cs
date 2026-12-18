using System;
using System.Linq;
using System.Reflection;

using Common.Messaging;
using Common.Network;

namespace DiplomacyCoopCompat
{
    // Thin bridge into Coop's message plumbing (verified against Coop 0.1.9 source):
    //
    //   send    INetwork.SendAll(IMessage)            Coop.Core/Common/Network/CoopNetworkBase.cs
    //           -> MessagePacket.Create -> ProtoBufSerializer -> packet
    //   receive MessagePacketHandler.HandlePacket     Common/PacketHandlers/MessagePacketHandler.cs
    //           -> deserialize -> MessageBroker.Publish<T>(message)
    //   id      SerializableTypeMapper.StableId(type.FullName) — any [ProtoContract] type in a
    //           loaded assembly is registered; TryGetType rescans when assemblies appear later.
    //
    // INetwork is resolved out of Coop's Autofac container, because GameInterface's container
    // accessors differ between releases and we do not want a compile-time dependency on them.
    internal static class CoopNet
    {
        private static bool _resolved;
        private static bool _subscribed;
        private static object _network;
        private static MethodInfo _sendAll;
        private static MethodInfo _sendImmediate;
        private static DateTime _nextAttempt = DateTime.MinValue;

        public static bool Available
        {
            get
            {
                Resolve();
                return _network != null;
            }
        }

        private static void Resolve()
        {
            if (_resolved)
                return;

            // Coop builds its container when a session starts, so a miss before that is expected.
            if (DateTime.UtcNow < _nextAttempt)
                return;
            _nextAttempt = DateTime.UtcNow.AddSeconds(5);

            try
            {
                var container = GetContainer();
                if (container == null)
                    return;

                var resolve = FindType("Autofac.IComponentContext")?.GetMethod("Resolve", new[] { typeof(Type) })
                              ?? FindType("Autofac.Core.IComponentContext")?.GetMethod("Resolve", new[] { typeof(Type) })
                              ?? container.GetType()
                                  .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                                  .FirstOrDefault(m => m.Name == "Resolve" && m.GetParameters().Length == 1
                                                       && m.GetParameters()[0].ParameterType == typeof(Type));
                if (resolve == null)
                {
                    _resolved = true;
                    SubModule.Log("Coop's container has no Resolve(Type); war exhaustion sync is off.");
                    return;
                }

                var network = resolve.Invoke(container, new object[] { typeof(INetwork) });
                if (network == null)
                {
                    _resolved = true;
                    SubModule.Log("Coop has no INetwork registered; war exhaustion sync is off.");
                    return;
                }

                var sendAll = network.GetType().GetMethod("SendAll", new[] { typeof(IMessage) });
                if (sendAll == null)
                {
                    _resolved = true;
                    SubModule.Log("Coop's network has no SendAll(IMessage); war exhaustion sync is off.");
                    return;
                }

                // SendImmediate(peer, message) targets one peer and bypasses Coop's join gate, which is
                // what a reply to a player who just joined needs (CoopServer.Send drops those packets).
                _sendImmediate = network.GetType()
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(m => m.Name == "SendImmediate" && m.GetParameters().Length == 2
                                         && m.GetParameters()[1].ParameterType == typeof(IMessage));

                _sendAll = sendAll;
                _network = network;
                _resolved = true;
                SubModule.Log("Coop message bridge ready (" + network.GetType().Name + ").");
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not reach Coop's network: " + (ex.InnerException ?? ex).Message);
            }
        }

        private static object GetContainer()
        {
            var provider = FindType("GameInterface.ContainerProvider");
            if (provider == null)
                return null;

            var tryGet = provider
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "TryGetContainer" && m.GetParameters().Length == 1
                                     && m.GetParameters()[0].ParameterType.IsByRef);
            if (tryGet == null)
                return null;

            var args = new object[] { null };
            var ok = tryGet.Invoke(null, args);
            return ok is bool found && found ? args[0] : null;
        }

        // Called once per side. Safe to call repeatedly: it only subscribes the first time Coop is up.
        public static void EnsureSubscribed()
        {
            if (_subscribed)
                return;

            try
            {
                if (FindType("Common.Messaging.MessageBroker") == null)
                    return;

                MessageBroker.Instance.Subscribe<NetworkRequestWarExhaustion>(WarExhaustionSync.OnSnapshotRequested);
                MessageBroker.Instance.Subscribe<NetworkWarExhaustionSnapshot>(WarExhaustionSync.OnSnapshotReceived);
                _subscribed = true;
                SubModule.Log("Subscribed to Diplomacy war exhaustion messages.");
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not subscribe to Coop messages: " + (ex.InnerException ?? ex).Message);
            }
        }

        /// <summary>Sends to one peer when the network call is available, otherwise broadcasts.</summary>
        public static void SendTo(object peer, IMessage message)
        {
            if (message == null)
                return;
            if (!Available)
                return;

            if (peer == null || _sendImmediate == null)
            {
                Send(message);
                return;
            }

            try { _sendImmediate.Invoke(_network, new[] { peer, (object)message }); }
            catch (Exception ex)
            {
                SubModule.Log("Could not send " + message.GetType().Name + " to the asking peer: " + (ex.InnerException ?? ex).Message);
                Send(message);
            }
        }

        public static void Send(IMessage message)
        {
            if (message == null)
                return;
            if (!Available)
                return;

            try { _sendAll.Invoke(_network, new object[] { message }); }
            catch (Exception ex) { SubModule.Log("Could not send " + message.GetType().Name + ": " + (ex.InnerException ?? ex).Message); }
        }

        private static Type FindType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (assembly.IsDynamic)
                        continue;
                    var type = assembly.GetType(fullName, false);
                    if (type != null)
                        return type;
                }
                catch { }
            }

            return null;
        }
    }
}
