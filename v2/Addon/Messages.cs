using System.Linq;
using Coop.Api.Messaging;
using ProtoBuf;

namespace DiplomacyCoopCompat
{
    // Server to players: Push on the wire.
    [ProtoContract(SkipConstructor = true)]
    public readonly struct NetworkDiplomacyState : ICommand
    {
        [ProtoMember(1)] public readonly string[] Names;
        [ProtoMember(2)] public readonly string[] Texts;
        [ProtoMember(3)] public readonly string On;
        [ProtoMember(4)] public readonly int Check;
        [ProtoMember(5)] public readonly bool Full;

        internal NetworkDiplomacyState(Push push)
        {
            Names = push.Parts.Keys.ToArray();
            Texts = push.Parts.Values.ToArray();
            On = push.On;
            Check = push.Check;
            Full = push.Full;
        }

        internal Push Read() => new Push
        {
            // No parts at all arrive as null.
            Parts = (Names ?? new string[0]).Zip(Texts ?? new string[0], (name, text) => (name, text)).ToDictionary(part => part.name, part => part.text),
            On = On ?? "", Check = Check, Full = Full,
        };
    }

    // Player to server: a click on a Diplomacy button. Who asks and what it costs are the server's to find out.
    [ProtoContract(SkipConstructor = true)]
    public readonly struct NetworkDiplomacyRequest : ICommand
    {
        [ProtoMember(1)] public readonly string Kind;
        [ProtoMember(2)] public readonly string TargetId;
        [ProtoMember(3)] public readonly string SettlementId;
        [ProtoMember(4)] public readonly int Amount;
        [ProtoMember(5)] public readonly string Name;
        // Added in v2.0.1: the PC's click number, echoed on the answer.
        [ProtoMember(6)] public readonly int Id;
        // Added in v2.1.0: a second thing an ask is about, such as the clan a recruitment is for.
        [ProtoMember(7)] public readonly string OtherId;

        internal NetworkDiplomacyRequest(Request request)
        {
            Kind = request.Kind;
            TargetId = request.TargetId;
            SettlementId = request.SettlementId;
            Amount = request.Amount;
            Name = request.Name;
            Id = request.Id;
            OtherId = request.OtherId;
        }

        internal Request Read() => new Request { Kind = Kind, TargetId = TargetId, SettlementId = SettlementId, Amount = Amount, Name = Name, Id = Id, OtherId = OtherId };
    }

    // Server to that player, once for each request. Reason is null when it was done.
    [ProtoContract(SkipConstructor = true)]
    public readonly struct NetworkDiplomacyAnswer : ICommand
    {
        [ProtoMember(1)] public readonly string Reason;
        [ProtoMember(2)] public readonly int Id;

        internal NetworkDiplomacyAnswer(string reason, int id) => (Reason, Id) = (reason, id);
    }

    // Server to one player. Without an id it is only news.
    [ProtoContract(SkipConstructor = true)]
    public readonly struct NetworkDiplomacyQuestion : ICommand
    {
        [ProtoMember(1)] public readonly string Id;
        [ProtoMember(2)] public readonly string Title;
        [ProtoMember(3)] public readonly string Text;
        [ProtoMember(4)] public readonly string Kind;
        [ProtoMember(5)] public readonly string From;
        [ProtoMember(6)] public readonly string To;

        internal NetworkDiplomacyQuestion(Question question)
        {
            (Id, Title, Text) = (question.Id, question.Title, question.Text);
            (Kind, From, To) = (question.Kind, question.From, question.To);
        }

        internal Question Read() => new Question { Id = Id, Title = Title, Text = Text, Kind = Kind, From = From, To = To };
    }

    // Player to server: this PC missed something and needs all of it.
    [ProtoContract]
    public readonly struct NetworkAskDiplomacyState : ICommand { }
}
