using System;
using System.Collections.Generic;
using System.Linq;
using Coop.Api;
using Coop.Api.Messaging;
using TaleWorlds.CampaignSystem;

namespace DiplomacyCoopCompat
{
    // Only carries messages and answers what the module asks of Coop. Every handler runs on the game's own thread.
    public sealed class DiplomacyHandler : CoopHandler, ICoopLink
    {
        private readonly ICoopNetwork _network;
        private readonly ICoopObjects _objects;
        private readonly ICoopPlayers _players;

        public DiplomacyHandler(IMessageBroker broker, ICoopRole role, ICoopGameThread gameThread, ICoopNetwork network, ICoopObjects objects, ICoopPlayers players)
            : base(broker, role, gameThread)
        {
            (_network, _objects, _players) = (network, objects, players);
            CoopLink.Current = this;
            OnServer<PlayerJoined>(message => SendState(message.Who));
            OnServer<NetworkAskDiplomacyState>(message =>
            {
                // Any connection may ask, so it may not ask more than once a second.
                if (message.Who == null)
                    return;
                var now = DateTime.UtcNow;
                if (_lastStateAsk.TryGetValue(message.Who, out var last) && (now - last).TotalSeconds < 1)
                    return;
                if (_lastStateAsk.Count > 32)
                    foreach (var stale in _lastStateAsk.Where(p => (now - p.Value).TotalSeconds > 60).Select(p => p.Key).ToList())
                        _lastStateAsk.Remove(stale);
                _lastStateAsk[message.Who] = now;
                SendState(message.Who);
            });
            OnClient<NetworkDiplomacyState>(message =>
            {
                if (SharedState.Receive(message.What.Read(), this))
                    _network.SendToServer(new NetworkAskDiplomacyState());
            });
            OnServer<NetworkDiplomacyRequest>(message =>
            {
                var request = message.What.Read();
                // From the connection, never from the message.
                request.Who = message.Who;
                Requests.Handle(request, this);
            });
            OnClient<NetworkDiplomacyQuestion>(message => Questions.Received(message.What.Read()));
            OnClient<NetworkDiplomacyAnswer>(message => Requests.Answered(message.What.Reason, message.What.Id));
        }

        private readonly Dictionary<object, DateTime> _lastStateAsk = new Dictionary<object, DateTime>();

        protected override void OnDispose()
        {
            _lastStateAsk.Clear();
            if (CoopLink.Current == this)
                CoopLink.Current = null;
        }

        private void SendState(object player) => ModLog.Guard("the players did not get Diplomacy's state", () =>
        {
            // Before Diplomacy's campaign managers exist there is nothing to send.
            if (ServerLoader.Started && (DiplomacyMod.Settings == null || Campaign.Current == null))
                return;
            _network.SendTo(player, new NetworkDiplomacyState(ServerLoader.Started ? SharedState.Full(this) : SharedState.Off()));
        });

        bool ICoopLink.TryGetId(object thing, out string id) => _objects.TryGetId(thing, out id);

        bool ICoopLink.TryGet<T>(string id, out T found)
        {
            found = null;
            return !string.IsNullOrEmpty(id) && _objects.TryGetObject(id, out found) && found != null;
        }

        bool ICoopLink.IsPlayer(object theirs) => _players.IsPlayerControlled(theirs);

        void ICoopLink.SendToAll(Push push) => _network.SendAll(new NetworkDiplomacyState(push));

        void ICoopLink.Ask(Request request) => _network.SendToServer(new NetworkDiplomacyRequest(request));

        bool ICoopLink.Send(Hero player, Question question) =>
            _objects.TryGetId(player, out var id) && _network.SendToPlayer(id, new NetworkDiplomacyQuestion(question));

        IDisposable ICoopLink.ActAs(object connection, out Hero player)
        {
            player = null;
            if (!ServerLoader.Started || !_players.TryGetSenderHeroId(connection, out var id) || !_objects.TryGetObject(id, out player)
                || !_players.TryActAsPlayer(id, out var scope))
                return null;
            return scope;
        }

        void ICoopLink.Answer(object connection, string reason, int id) => _network.SendTo(connection, new NetworkDiplomacyAnswer(reason, id));

        void ICoopLink.Tell(object connection, string text)
        {
            if (_players.TryGetSenderHeroId(connection, out var id))
                _players.ShowMessage(id, text);
        }

        void ICoopLink.AskForState() => _network.SendToServer(new NetworkAskDiplomacyState());
    }
}
