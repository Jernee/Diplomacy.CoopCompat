using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Localization;

namespace DiplomacyCoopCompat
{
    // Player recruitment of clans into an abdication or secession faction (Diplomacy 1.5.4). The server charges the influence, keeps the
    // cooldowns and pledges and joins the clan; a player's PC runs Diplomacy's talk with the lord, asks the server for every change, and
    // shows the records and support scores the server sends back.
    internal static class Recruitment
    {
        internal const string Ask = "RecruitAsk", Begin = "RecruitBegin", Complete = "RecruitComplete", Cancel = "RecruitCancel";
        internal const string NotYourFaction = "Only the clan that leads this faction can do this.";
        private const string Actions = "Diplomacy.CivilWar.Actions.RecruitFactionSupportAction", ManagerType = "Diplomacy.CivilWar.FactionRecruitmentManager",
            RecordType = "Diplomacy.CivilWar.FactionRecruitmentRecord", ScoringType = "Diplomacy.CivilWar.Scoring.RebelFactionScoringModel",
            BehaviorType = "Diplomacy.CampaignBehaviors.FactionRecruitmentBehavior", FactionType = "Diplomacy.CivilWar.Factions.RebelFaction";

        internal static readonly string[] Needed =
        {
            "Diplomacy.Settings.EnablePlayerFactionRecruitment", "Diplomacy.Settings.FactionRecruitmentInfluenceCost",
            "Diplomacy.Settings.FactionRecruitmentPersuasionBonus", "Diplomacy.Settings.FactionRecruitmentCooldownInDays",
            "Diplomacy.Settings.FactionRecruitmentPledgeInDays", "Diplomacy.Settings.EnableFactionRecruitmentRelationshipEffect",
            "Diplomacy.Settings.FactionRecruitmentRelationshipEffect",
            Actions + ".CanRecruit", Actions + ".CanSeekSupport", Actions + ".CanPersuade", Actions + ".GetSupport",
            Actions + ".TryAskForSupport", Actions + ".TryBeginPersuasion", Actions + ".TryCompletePersuasion",
            "Diplomacy.CivilWar.Actions.JoinFactionAction.IsEligibleMember",
            ManagerType + ".Instance", ManagerType + "._records", ManagerType + ".StartAttempt", ManagerType + ".IsPendingAttempt",
            ManagerType + ".HasPendingAttempt", ManagerType + ".GetPledgedFaction", ManagerType + ".GetPledgeDaysRemaining", ManagerType + ".Cleanup",
            ManagerType + ".IsPledgeValid",
            RecordType + ".Clan", RecordType + ".Leader", RecordType + ".Faction", RecordType + ".CooldownUntil", RecordType + ".PledgeUntil",
            RecordType + ".Bonus", RecordType + ".Resolved", RecordType + ".Resolve",
            FactionType + ".SponsorClan", FactionType + ".ParentKingdom", FactionType + ".Clans", FactionType + ".AddClan",
            ScoringType + ".RequiredScore", ScoringType + ".GetDemandScore",
            BehaviorType + "._attempt", BehaviorType + "._faction", BehaviorType + ".AskForSupport",
        };

        private const string RecordLine = "Record", ScoreLine = "Score";
        private const int Fields = 9;
        // Real time, not campaign time: a campaign hour is a couple of seconds while the map runs.
        private const double MinutesBeforeEnding = 10;
        private const string NoAnswer = "The server could not do this. Its log says why.";
        private const string NotConvinced = "You have not convinced me. My clan will not join your faction.";

        // On the server: when each talk it began started, so one that is never finished can be ended.
        private static readonly Dictionary<object, DateTime> Started = new Dictionary<object, DateTime>();

        // On a player's PC: the last list the server sent, the support scores in it, and Diplomacy's talk with the lord, while open.
        private static string _got;
        private static readonly Dictionary<(Clan Clan, Clan Sponsor, int Demand), float> Scores = new Dictionary<(Clan, Clan, int), float>();
        private static object _talking;

        // For the tests.
        internal static Func<DateTime> Clock = () => DateTime.UtcNow;

        internal static bool Handles(string kind) => kind == Ask || kind == Begin || kind == Complete || kind == Cancel;

        internal static void Forget()
        {
            Started.Clear();
            _got = null;
            _talking = null;
            Scores.Clear();
        }

        // On the server, with the player as Diplomacy's own main hero. Null when it was done, otherwise why not.
        internal static string Do(Request request, ICoopLink link, Hero player)
        {
            if (link == null || !link.TryGet<Clan>(request.TargetId, out var sponsor) || Factions.FactionFor(sponsor, request.Amount) is not object faction)
                return "This faction is gone.";
            if (!link.TryGet<Clan>(request.OtherId, out var clan))
                return "This clan is no longer here.";
            // Every kind of ask belongs to the leader of the clan that leads the faction; checked before anything changes.
            if (player?.Clan == null || player.Clan.Leader != player || Factions.SponsorOf(faction) != player.Clan)
                return NotYourFaction;
            if (link.IsPlayer(clan) || (clan.Leader != null && link.IsPlayer(clan.Leader)))
                return "You can't recruit another player's clan.";
            switch (request.Kind)
            {
                case Ask:
                {
                    var answer = new object[] { clan, faction, null };
                    return (bool)Call(Actions, "TryAskForSupport", 3, answer) ? null : Why(answer[2]);
                }
                case Begin:
                {
                    var answer = new object[] { clan, faction, null };
                    var record = Call(Actions, "TryBeginPersuasion", 3, answer);
                    if (record == null)
                        return Why(answer[2]);
                    Started[record] = Clock();
                    return null;
                }
                case Complete:
                {
                    var waiting = Pending(clan, faction);
                    if (waiting == null)
                        return Why(Refusal(clan, faction));
                    var answer = new object[] { waiting, true, null };
                    var done = (bool)Call(Actions, "TryCompletePersuasion", 3, answer);
                    Started.Remove(waiting);
                    return done ? null : Why(answer[2]);
                }
                default:
                    if (Pending(clan, faction) is object pending)
                    {
                        DiplomacyMod.CallOn(pending, "Resolve", false);
                        Started.Remove(pending);
                    }
                    return null;
            }
        }

        // Every hour on the server: a talk a player left open must not hold a clan for ever.
        internal static void Hour()
        {
            if (!CoopSession.OnServer || Started.Count == 0)
                return;
            var records = Records();
            var now = Clock();
            foreach (var pair in Started.ToList())
            {
                if (records == null || !Contains(records, pair.Key) || Resolved(pair.Key))
                {
                    Started.Remove(pair.Key);
                    continue;
                }
                if ((now - pair.Value).TotalMinutes < MinutesBeforeEnding)
                    continue;
                DiplomacyMod.CallOn(pair.Key, "Resolve", false);
                Started.Remove(pair.Key);
                ModLog.Write("A recruitment talk was left open; the attempt with that clan has ended.");
            }
        }

        // ---- the state part ----

        internal static string Read(ICoopLink link) => CoopSession.OnServer ? List(link) : _got ?? "";

        private static string List(ICoopLink link)
        {
            var records = Records();
            if (records == null)
                return "";
            var lines = new List<string>();
            foreach (var record in records)
            {
                var clan = RecordClan(record);
                var faction = RecordFaction(record);
                if (clan == null || !link.TryGetId(clan, out var clanId))
                    continue;
                var bonus = Convert.ToSingle(DiplomacyMod.Get(record, "Bonus"), CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);
                // A faction that has ended keeps its cooldown records; the PC keeps them without a faction, which no rule of Diplomacy's uses.
                if (faction == null || !Factions.Contains(faction) || Factions.SponsorOf(faction) is not Clan sponsor || !link.TryGetId(sponsor, out var sponsorId))
                {
                    lines.Add(string.Join("|", RecordLine, clanId, "", "0", "1", "0", SharedState.Stamp(DiplomacyMod.Get(record, "CooldownUntil")), "0", bonus));
                    continue;
                }
                var pledgeTime = (CampaignTime)DiplomacyMod.Get(record, "PledgeUntil");
                var resolved = Resolved(record);
                lines.Add(string.Join("|", RecordLine, clanId, sponsorId, Factions.DemandOf(faction).ToString(CultureInfo.InvariantCulture),
                    resolved ? "1" : "0", resolved && pledgeTime.ToDays > CampaignTime.Now.ToDays ? "1" : "0",
                    SharedState.Stamp(DiplomacyMod.Get(record, "CooldownUntil")), SharedState.Stamp(pledgeTime), bonus));
            }
            // The scores for the factions a player leads, so a PC's rules and its window count what the server counts.
            foreach (var faction in Factions.Every())
            {
                var sponsor = Factions.SponsorOf(faction);
                if (sponsor == null || !CoopLink.MayBePlayer(sponsor) || !link.TryGetId(sponsor, out var sponsorId))
                    continue;
                if (DiplomacyMod.Get(faction, "ParentKingdom") is not Kingdom kingdom)
                    continue;
                var demand = Factions.DemandOf(faction).ToString(CultureInfo.InvariantCulture);
                foreach (var clan in kingdom.Clans)
                {
                    if (clan?.Leader == null || !link.TryGetId(clan, out var clanId))
                        continue;
                    // A clan in a transient state (a ruler waiting for the player to pick an heir, for one) must not stop the whole list.
                    float score;
                    try { score = Support(clan, faction); }
                    catch (Exception e)
                    {
                        ModLog.Write("WARNING: Diplomacy could not score " + clan.Name + " for a recruitment list: " + e.Message);
                        continue;
                    }
                    lines.Add(string.Join("|", ScoreLine, sponsorId, demand, clanId, score.ToString("R", CultureInfo.InvariantCulture)));
                }
            }
            return string.Join("\n", lines.OrderBy(line => line, StringComparer.Ordinal));
        }

        internal static void Write(string text, ICoopLink link) => Apply(text, link);

        // Every faction push makes new faction objects, and a record or a talk must point at the one this PC has now.
        internal static void Rewrite(ICoopLink link)
        {
            if (_got != null)
                Apply(_got, link);
            Rebind();
        }

        internal static void Rebind() => ModLog.Guard("the recruitment talk could not be pointed at the server's faction", () =>
        {
            if (_talking == null)
                return;
            var old = DiplomacyMod.Field<object>(_talking, "_faction");
            if (old == null)
                return;
            var current = Factions.FactionFor(Factions.SponsorOf(old), Factions.DemandOf(old));
            if (current != null && !ReferenceEquals(old, current))
                DiplomacyMod.Find(BehaviorType).GetField("_faction", DiplomacyMod.Any).SetValue(_talking, current);
        });

        // Diplomacy's talk, while it is open on this PC.
        internal static bool Talking(object behavior)
        {
            if (CoopSession.OnPlayerPc)
                _talking = behavior;
            return true;
        }

        private static void Apply(string text, ICoopLink link)
        {
            _got = "";
            var records = Records();
            if (records == null)
                return;
            records.Clear();
            Scores.Clear();
            var allKnown = true;
            var settings = DiplomacyMod.Settings;
            foreach (var parts in SharedState.Lines(text, Fields))
            {
                if (parts[0] == ScoreLine)
                {
                    if (parts.Length >= 5 && link.TryGet<Clan>(parts[1], out var sponsor) && link.TryGet<Clan>(parts[3], out var scored)
                        && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var demand)
                        && float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var score))
                        Scores[(scored, sponsor, demand)] = score;
                    else
                        allKnown = false;
                    continue;
                }
                if (parts[0] != RecordLine || parts.Length < Fields || !link.TryGet<Clan>(parts[1], out var clan))
                {
                    allKnown = false;
                    continue;
                }
                var resolved = parts[4] == "1";
                var pledged = parts[5] == "1";
                object faction = null;
                if (parts[2].Length > 0)
                {
                    faction = Factions.FactionFor(link, parts[2], int.Parse(parts[3], CultureInfo.InvariantCulture));
                    if (faction == null)
                    {
                        allKnown = false;
                        continue;
                    }
                }
                var bonus = float.Parse(parts[8], CultureInfo.InvariantCulture);
                // A pending record keeps the setting's pledge length so a local pledge reads right until the server's push arrives.
                var pledgeDays = pledged ? DaysLeft(parts[7]) : resolved ? 0f : Setting(settings, "FactionRecruitmentPledgeInDays");
                var record = DiplomacyMod.CallOn(Manager, "StartAttempt", clan, faction, bonus, DaysLeft(parts[6]), pledgeDays);
                if (resolved)
                    DiplomacyMod.CallOn(record, "Resolve", pledged);
            }
            _got = allKnown ? text : "";
        }

        private static float DaysLeft(string stamp) =>
            (float)(CampaignTime.Milliseconds(long.Parse(stamp, CultureInfo.InvariantCulture)).ToDays - CampaignTime.Now.ToDays);

        // ---- a player's PC ----

        // Diplomacy's cleanup would decide cooldowns and pledges on this PC; the server's list is the one that counts.
        internal static bool NoCleanupOnPc() => !CoopSession.OnPlayerPc;

        // Diplomacy's IsPledgeValid asks for the recruiting player's own Clan.PlayerClan. On the server and on every other PC that is
        // someone else, so the pledge would be ended at the next daily tick; the sponsor only has to be a player's clan.
        internal static bool PledgeValidOn(object record, ref bool __result)
        {
            if (!CoopSession.OnPlayerPc && !CoopSession.OnServer)
                return true;
            __result = PledgeIsValid(record);
            return false;
        }

        private static bool PledgeIsValid(object record)
        {
            if (record == null || RecordClan(record) is not Clan clan || RecordFaction(record) is not object faction)
                return false;
            if (DiplomacyMod.Get(faction, "ParentKingdom") is not Kingdom kingdom || kingdom.IsEliminated)
                return false;
            if (DiplomacyMod.Get(faction, "SponsorClan") is not Clan sponsor || !CoopLink.MayBePlayer(sponsor))
                return false;
            if (DiplomacyMod.Get(faction, "Clans") is not IEnumerable<Clan> clans || !clans.Contains(clan))
                return false;
            if (clan.Leader != DiplomacyMod.Get(record, "Leader") || clan.IsMinorFaction || !Factions.Contains(faction))
                return false;
            return (bool)DiplomacyMod.Call("Diplomacy.CivilWar.Actions.JoinFactionAction", "IsEligibleMember", clan, faction);
        }

        // Diplomacy's scoring model counts the PC's own strength numbers. The server sends its scores for the factions a player leads.
        internal static bool DemandScore(Clan clan, object faction, ref ExplainedNumber result)
        {
            if (!CoopSession.OnPlayerPc || clan == null || faction == null)
                return true;
            var sponsor = Factions.SponsorOf(faction);
            if (sponsor == null || !Scores.TryGetValue((clan, sponsor, Factions.DemandOf(faction)), out var score))
                return true;
            result = new ExplainedNumber(score, false);
            return false;
        }

        // Diplomacy's TryAskForSupport joins the clan. The PC asks; the server checks every rule and price again and joins.
        internal static bool AskThroughServer(Clan clan, object faction, ref TextObject reason, ref bool __result)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            __result = false;
            reason = TextObject.GetEmpty();
            if (clan == null || faction == null || !ServerAnswered(ref reason))
                return false;
            var rule = new object[] { clan, faction, null, true };
            if (!(bool)Call(Actions, "CanRecruit", 4, rule))
            {
                reason = (TextObject)rule[2];
                return false;
            }
            // Below the score nothing changes, so Diplomacy's own refusal is safe to let run.
            if (Support(clan, faction) < Required)
                return true;
            if (!Requests.Ask(Ask, Factions.SponsorOf(faction), amount: Factions.DemandOf(faction), other: clan))
            {
                reason = new TextObject(Requests.NotSent);
                return false;
            }
            StartLocal(clan, faction, resolved: true, pledged: true);
            JoinLocal(clan, faction);
            reason = TextObject.GetEmpty();
            __result = true;
            return false;
        }

        // Diplomacy's TryBeginPersuasion charges the influence and records the attempt. The PC asks; the server does both and the
        // PC keeps a local record only so Diplomacy's talk starts with its own arguments and model.
        internal static bool BeginThroughServer(Clan clan, object faction, ref TextObject reason, ref object __result)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            __result = null;
            reason = TextObject.GetEmpty();
            if (clan == null || faction == null || !ServerAnswered(ref reason))
                return false;
            var rule = new object[] { clan, faction, null };
            if (!(bool)Call(Actions, "CanPersuade", 3, rule))
            {
                reason = (TextObject)rule[2];
                return false;
            }
            if (!Requests.Ask(Begin, Factions.SponsorOf(faction), amount: Factions.DemandOf(faction), other: clan))
            {
                reason = new TextObject(Requests.NotSent);
                return false;
            }
            reason = TextObject.GetEmpty();
            __result = StartLocal(clan, faction, resolved: false, pledged: false);
            return false;
        }

        // Diplomacy's TryCompletePersuasion joins a persuaded clan. The server decides; a talk that failed or was left is ended there.
        internal static bool CompleteThroughServer(object record, bool persuaded, ref TextObject reason, ref bool __result)
        {
            if (!CoopSession.OnPlayerPc)
                return true;
            __result = false;
            reason = TextObject.GetEmpty();
            if (record == null)
                return false;
            var clan = (Clan)DiplomacyMod.Get(record, "Clan");
            var faction = DiplomacyMod.Get(record, "Faction");
            if (clan == null || faction == null)
            {
                reason = new TextObject(NoAnswer);
                return false;
            }
            var sponsor = Factions.SponsorOf(faction);
            var demand = Factions.DemandOf(faction);
            // A push during the talk made new faction objects; the talk's record still holds the old one.
            faction = Factions.FactionFor(sponsor, demand) ?? faction;
            if (!persuaded)
            {
                TellServer(Cancel, sponsor, clan, demand);
                ResolveLocal(clan, faction, pledged: false);
                reason = new TextObject(NotConvinced);
                return false;
            }
            if (!ServerAnswered(ref reason))
                return false;
            // The talk can be finished before the answer to Begin is back. This click is the newer one; Begin's late answer is ignored by id.
            if (Requests.Waiting)
                Requests.Reset();
            if (!Requests.Ask(Complete, sponsor, amount: demand, other: clan))
            {
                TellServer(Cancel, sponsor, clan, demand);
                reason = new TextObject(Requests.NotSent);
                return false;
            }
            ResolveLocal(clan, faction, pledged: true);
            JoinLocal(clan, faction);
            reason = TextObject.GetEmpty();
            __result = true;
            return false;
        }

        // Before Diplomacy clears the talk: one that began a persuasion and never finished it ends on the server too. Cancel is idempotent.
        internal static bool EndedThroughServer(object __instance)
        {
            if (!CoopSession.OnPlayerPc || __instance == null)
                return true;
            var attempt = DiplomacyMod.Field<object>(__instance, "_attempt");
            if (attempt == null)
                return true;
            var clan = (Clan)DiplomacyMod.Get(attempt, "Clan");
            var faction = DiplomacyMod.Get(attempt, "Faction");
            if (clan != null && faction != null)
            {
                var sponsor = Factions.SponsorOf(faction);
                var demand = Factions.DemandOf(faction);
                TellServer(Cancel, sponsor, clan, demand);
                ResolveLocal(clan, Factions.FactionFor(sponsor, demand) ?? faction, pledged: false);
            }
            return true;
        }

        // An ask whose answer says nothing: a number no click uses, so a late answer is not taken for a button's.
        private static void TellServer(string kind, object target, object other, int demand) => ModLog.Guard("the server was not told the recruitment talk ended", () =>
        {
            var link = CoopLink.Current;
            if (link == null || target == null || !link.TryGetId(target, out var id))
                return;
            string otherId = null;
            if (other != null && !link.TryGetId(other, out otherId))
                return;
            link.Ask(new Request { Kind = kind, TargetId = id, OtherId = otherId, Amount = demand, Id = Requests.Unanswered });
        });

        private static bool ServerAnswered(ref TextObject reason)
        {
            if (Features.On != null && Features.On.Any(name => !string.IsNullOrEmpty(name)))
                return true;
            reason = new TextObject(Features.NoAnswer);
            return false;
        }

        // For the talk's own words right now; the server's list replaces it when it arrives.
        private static object StartLocal(Clan clan, object faction, bool resolved, bool pledged)
        {
            var manager = Manager;
            if (manager == null)
                return null;
            var settings = DiplomacyMod.Settings;
            var record = DiplomacyMod.CallOn(manager, "StartAttempt", clan, faction, Setting(settings, "FactionRecruitmentPersuasionBonus"),
                Setting(settings, "FactionRecruitmentCooldownInDays"), Setting(settings, "FactionRecruitmentPledgeInDays"));
            if (resolved)
                DiplomacyMod.CallOn(record, "Resolve", pledged);
            return record;
        }

        // Before the server's push the lord's reply reads the pledge days only if the clan is already in the faction on this PC too.
        private static void JoinLocal(Clan clan, object faction) =>
            ModLog.Guard("the clan could not be shown in the faction yet", () => DiplomacyMod.CallOn(faction, "AddClan", clan));

        private static void ResolveLocal(Clan clan, object faction, bool pledged)
        {
            var records = Records();
            if (records == null)
                return;
            foreach (var record in records)
                if (!Resolved(record) && RecordClan(record) == clan && RecordFaction(record) == faction)
                {
                    DiplomacyMod.CallOn(record, "Resolve", pledged);
                    return;
                }
        }

        // ---- Diplomacy by name ----

        private static float Setting(object settings, string name) => Convert.ToSingle(DiplomacyMod.Get(settings, name), CultureInfo.InvariantCulture);

        private static float Support(Clan clan, object faction) => Convert.ToSingle(DiplomacyMod.Call(Actions, "GetSupport", clan, faction), CultureInfo.InvariantCulture);

        private static float Required => Convert.ToSingle(DiplomacyMod.Find(ScoringType).GetField("RequiredScore", DiplomacyMod.Any).GetValue(null), CultureInfo.InvariantCulture);

        // The overload with that many arguments. CanRecruit and CanPersuade have others with the same name.
        private static object Call(string type, string name, int arguments, object[] values)
        {
            var method = DiplomacyMod.Find(type).GetMethods(DiplomacyMod.Any).Single(other => other.Name == name && other.GetParameters().Length == arguments
                && !other.ContainsGenericParameters);
            return method.Invoke(null, values);
        }

        private static object Manager => DiplomacyMod.Get(DiplomacyMod.Find(ManagerType), null, "Instance");

        private static IList Records()
        {
            var manager = Manager;
            return manager == null ? null : (IList)DiplomacyMod.Find(ManagerType).GetField("_records", DiplomacyMod.Any).GetValue(manager);
        }

        private static bool Contains(IList records, object record) => records.Cast<object>().Contains(record);

        private static Clan RecordClan(object record) => (Clan)DiplomacyMod.Get(record, "Clan");

        private static object RecordFaction(object record) => DiplomacyMod.Get(record, "Faction");

        private static bool Resolved(object record) => (bool)DiplomacyMod.Get(record, "Resolved");

        private static object Pending(Clan clan, object faction)
        {
            var records = Records();
            return records?.Cast<object>().FirstOrDefault(record => !Resolved(record) && RecordClan(record) == clan && RecordFaction(record) == faction);
        }

        // What Diplomacy says when there is no talk to finish: its own refusal, when the clan can't be recruited at all.
        private static object Refusal(Clan clan, object faction)
        {
            var answer = new object[] { clan, faction, null, true };
            return (bool)Call(Actions, "CanRecruit", 4, answer) ? null : answer[2];
        }

        private static string Why(object reason)
        {
            var text = reason?.ToString();
            return string.IsNullOrEmpty(text) ? NoAnswer : text;
        }
    }
}
