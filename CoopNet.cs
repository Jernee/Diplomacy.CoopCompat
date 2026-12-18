using System;
using System.Collections.Generic;
using System.Reflection;

using Common.Messaging;
using Common.Network;

namespace DiplomacyCoopCompat
{
    // Coop's message plumbing, resolved once per session.
    //
    // Coop publishes received packets with the sending NetPeer as MessagePayload.Who, and a batch of
    // [ProtoContract] types in any loaded assembly is registered by SerializableTypeMapper, so this
    // module needs no Coop change to talk over the wire.
    //
    // Everything here is bound to one Autofac scope: leaving a session disposes the scope and its
    // INetwork, so state is dropped and rebuilt when ContainerProvider hands out a different scope.

    internal static class CoopNet
    {
        private static object _scope;
        private static object _network;
        private static MethodInfo _sendAll;
        private static MethodInfo _sendToOne;
        private static readonly Handlers Subscribers = new Handlers();

        // Held in a field so Coop's WeakDelegate has a live target; a static method group would be
        // collected on the first publish.
        private sealed class Handlers
        {
            internal void OnSnapshotRequested(MessagePayload<NetworkRequestWarExhaustion> payload) =>
                WarExhaustionSync.OnSnapshotRequested(payload);

            internal void OnSnapshotReceived(MessagePayload<NetworkWarExhaustionSnapshot> payload) =>
                WarExhaustionSync.OnSnapshotReceived(payload);
        }

        internal static bool Available
        {
            get
            {
                Sync();
                return _network != null;
            }
        }

        // Called every application tick: cheap when the scope has not changed.
        internal static void Sync()
        {
            try
            {
                var scope = CurrentScope();
                if (ReferenceEquals(scope, _scope))
                    return;

                Teardown();

                _scope = scope;
                if (scope == null)
                {
                    SubModule.Log("Left the Coop session; war exhaustion sync stopped.");
                    return;
                }

                _network = Resolve<INetwork>();
                if (_network == null)
                {
                    SubModule.Log("Coop has no INetwork in this scope; war exhaustion sync is off.");
                    return;
                }

                _sendAll = Method(_network, "SendAll", 1);
                _sendToOne = UnicastMethod(_network);

                MessageBroker.Instance.Subscribe<NetworkRequestWarExhaustion>(Subscribers.OnSnapshotRequested);
                MessageBroker.Instance.Subscribe<NetworkWarExhaustionSnapshot>(Subscribers.OnSnapshotReceived);

                SubModule.Log("Coop message bridge ready (" + _network.GetType().Name + ").");
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not reach Coop's network: " + (ex.InnerException ?? ex).Message);
            }
        }

        private static void Teardown()
        {
            if (_scope != null)
            {
                try
                {
                    MessageBroker.Instance.Unsubscribe<NetworkRequestWarExhaustion>(Subscribers.OnSnapshotRequested);
                    MessageBroker.Instance.Unsubscribe<NetworkWarExhaustionSnapshot>(Subscribers.OnSnapshotReceived);
                }
                catch
                {
                    // The broker clears itself when a session ends; nothing to undo then.
                }
            }

            _network = null;
            _sendAll = null;
            _sendToOne = null;
            WarExhaustionSync.ResetSession();
        }

        internal static void Send(IMessage message)
        {
            if (message == null || !Available)
                return;

            try
            {
                _sendAll.Invoke(_network, new object[] { message });
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not send " + message.GetType().Name + ": " + (ex.InnerException ?? ex).Message);
            }
        }

        // Send(peer, message) goes through Coop's connection queue, so a peer that is still loading
        // receives it after its save instead of before it.
        internal static void SendTo(object peer, IMessage message)
        {
            if (message == null || peer == null || !Available)
                return;

            if (_sendToOne == null)
            {
                Send(message);
                return;
            }

            try
            {
                _sendToOne.Invoke(_network, new[] { peer, (object)message });
            }
            catch (Exception ex)
            {
                SubModule.Log("Could not send " + message.GetType().Name + " to one peer: " + (ex.InnerException ?? ex).Message);
                Send(message);
            }
        }

        private static MethodInfo Method(object target, string name, int parameters)
        {
            foreach (var method in target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (method.Name == name && method.GetParameters().Length == parameters)
                    return method;
            }

            return null;
        }

        private static MethodInfo UnicastMethod(object network)
        {
            foreach (var method in network.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                var parameters = method.GetParameters();
                if (method.Name == "Send" && parameters.Length == 2 && parameters[1].ParameterType == typeof(IMessage))
                    return method;
            }

            return null;
        }

        private static object CurrentScope()
        {
            var provider = SubModule.TypeIn(null, "GameInterface.ContainerProvider");
            if (provider == null)
                return null;

            foreach (var method in provider.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (method.Name != "TryGetContainer" || method.GetParameters().Length != 1
                    || !method.GetParameters()[0].ParameterType.IsByRef)
                    continue;

                var args = new object[] { null };
                if (method.Invoke(null, args) is bool found && found)
                    return args[0];
                return null;
            }

            return null;
        }

        // ContainerProvider.TryResolve<T> is the accessor Coop's own patches use.
        private static T Resolve<T>() where T : class
        {
            var provider = SubModule.TypeIn(null, "GameInterface.ContainerProvider");
            if (provider == null)
                return null;

            foreach (var method in provider.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (method.Name != "TryResolve" || !method.IsGenericMethodDefinition
                    || method.GetParameters().Length != 1 || !method.GetParameters()[0].ParameterType.IsByRef)
                    continue;

                var args = new object[] { null };
                if (method.MakeGenericMethod(typeof(T)).Invoke(null, args) is bool found && found)
                    return args[0] as T;
                return null;
            }

            return null;
        }
    }
}
