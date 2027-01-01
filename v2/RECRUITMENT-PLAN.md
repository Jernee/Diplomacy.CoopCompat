# Player faction recruitment in co-op (Diplomacy 1.5.4)

Plan for v2.1.0. Diplomacy 1.5.4 added player recruitment for abdication and secession factions; this module
turned it off (`EnablePlayerFactionRecruitment` was in `SettingsValues.Unbuilt`). This adds it.

## What the feature is (from Diplomacy's changelog and code)

- **Recruit Support** on the rebel faction window lists the clans the player can recruit now, with their support
  score, strength and the relationship with their leader.
- The player speaks to a clan leader **in person or through Send Messenger**:
  - a clan whose support is already 100 or more joins for free;
  - otherwise the player can **make their case** for an influence cost: a Charm persuasion with two arguments
    whose difficulty depends on the target's traits, and the leader's relationship with the player moves the odds;
  - a recruited clan **pledges** its support for a number of days: it stays in the faction during the pledge and
    cannot join another faction; after it stays only while its support is 100 or more.
- Cooldown per clan, pledge duration, influence cost, persuasion bonus and relationship effect are settings under
  Civil Wars. Where recruitment is in question: `RecruitFactionSupportAction`, `FactionRecruitmentManager`,
  `FactionRecruitmentRecord`, `FactionRecruitmentBehavior` (dialogue and daily cleanup), `RebelFactionItemVM`
  (the window), `DiplomacyPersuasionModel` (relationship modifier, already on both sides).

## Where it runs

| Part | Server | Player's PC |
|---|---|---|
| Rules: can recruit, support score, influence cost, cooldown, pledge; the join itself | runs it (`RecruitFactionSupportAction`, `JoinFactionAction`) | only reads the same rules to enable/hint; never changes anything |
| Recruit Support window and its list | not shown | `RebelFactionItemVM` as Diplomacy wrote it, using the server's state |
| Recruitment dialogue with a lord (in person or by messenger) | not shown | `FactionRecruitmentBehavior` as Diplomacy wrote it; its three state changes are replaced by requests |
| Records (cooldowns and pledges) | kept by `FactionRecruitmentManager` | built from the server's `Recruitment` state part, never cleaned up locally |
| Daily cleanup | `FactionRecruitmentManager.Cleanup` | no-op (the server's state replaces the list) |
| Stalled attempts (player left mid-persuasion) | resolved after 10 real minutes | — |

## Messages

New fields in `NetworkDiplomacyRequest`: `OtherId` (7) and nothing else; `Amount` is the demand for faction
kinds, as it already is. The PC sends, the server takes the player from the connection and checks everything
again with Diplomacy's own methods:

| Kind | What the server does |
|---|---|
| `RecruitAsk` | `CanRecruit` and `TryAskForSupport(clan, faction)`; the clan joins and gets a pledge if support is 100+ |
| `RecruitBegin` | `TryBeginPersuasion(clan, faction)`: checks `CanPersuade`, charges the influence cost, records the attempt |
| `RecruitComplete` | finds the pending record for that clan and faction, `TryCompletePersuasion(record, true)` |
| `RecruitCancel` | the attempt failed or the talk ended: resolves the pending record as not pledged |

The server finds the faction by the leading clan (`TargetId`) and the demand (`Amount`) the same way the other
faction buttons do, and the target clan by `OtherId`. A missing or gone faction/clan, a changed leader, a
cooldown, too little influence and a support score that fell are all Diplomacy's own refusal texts.

The PC fills its part of the talk with Diplomacy's rules (`CanRecruit`, `CanPersuade`, the settings) so the response
line reads as Diplomacy's own. The support scores it counts and shows are the server's (see below), so both sides
agree on who is ready to join and who can be persuaded. A refusal from the server (another player got there first)
shows its message, and the PC asks for the full state again so its list matches.

## State part `Recruitment`

- `Record|...` one line per record: target clan id, leading clan id, demand, resolved, pledged, cooldown until,
  pledge until, persuasion bonus. A record whose faction has ended goes out without a faction; the PC keeps its
  cooldown with no faction attached.
- `Score|...` the server's support score of each clan in the kingdom of every faction a player leads. On the PC
  `RebelFactionScoringModel.GetDemandScore(clan, faction)` answers with it, so Diplomacy's own window, its hints
  and its recruitment rules on the PC use the server's numbers (the PC's strength numbers differ from the server's).

The PC rebuilds the records with `FactionRecruitmentManager.StartAttempt` and `FactionRecruitmentRecord.Resolve`,
so Diplomacy's own `GetPledgeDaysRemaining`, `HasPendingAttempt`, `GetCooldownDaysRemaining` and the participant
tooltips work. Records are rebuilt when `Factions` changes too, because every faction push makes new faction
objects and both the records and the open talk (`FactionRecruitmentBehavior._faction`) must point at the current
one.

## Patches (PC only; nothing in single player)

- `FactionRecruitmentBehavior.RegisterEvents` — no longer blocked: Diplomacy registers the dialogue on the PC.
- `FactionRecruitmentManager.Cleanup` — no-op on a PC; the server cleans up.
- `RecruitFactionSupportAction.TryAskForSupport` — sends `RecruitAsk` when the clan would join; otherwise lets
  Diplomacy answer as it does (`CanRecruit`/support refusals change nothing).
- `RecruitFactionSupportAction.TryBeginPersuasion` — checks `CanPersuade` with Diplomacy, sends `RecruitBegin`,
  returns a local pending record so Diplomacy starts the persuasion with its own arguments and model.
- `RecruitFactionSupportAction.TryCompletePersuasion` — persuaded: sends `RecruitComplete`; not persuaded or
  abandoned: sends `RecruitCancel`. The server decides and pushes the result.
- `FactionRecruitmentBehavior.EndConversation` — when a persuasion was begun and not completed, tells the server
  to resolve the attempt before Diplomacy clears it.
- `FactionRecruitmentBehavior.AskForSupport` — remembers the open talk so a faction push can move it to the new
  faction objects.
- `FactionRecruitmentManager.IsPledgeValid` (both sides) — Diplomacy asks for the recruiting player's own
  `Clan.PlayerClan`; the server and other players' PCs are someone else, which would end every pledge at the
  next daily tick. The sponsor only has to be a player's clan.
- `RebelFactionScoringModel.GetDemandScore` (PC) — answers from the server's `Score` lines.

## Settings

`EnablePlayerFactionRecruitment` leaves `SettingsValues.Unbuilt`. All recruitment settings sync through the
existing `Settings` part. `PlayerDiplomacyControl` stays off.

## Checks

- Unit tests for: settings; each PC patch (request sent, nothing changed locally, single-player untouched);
  each server handler (success, refusal, wrong player, wrong faction/clan, another player's clan); the state
  part round trip, server scores overriding local numbers and the rebuild after a `Factions` push; a pledge that
  survives the server's daily cleanup when `Clan.PlayerClan` is someone else; a cooldown record of an ended
  rebellion; a talk whose faction is rebuilt mid-conversation; real-time timeout; Complete before Begin's
  answer.
- `dotnet test v2/tests/unit`, and the module build against the 1.5.7 reference assemblies and Coop's Harmony.
- `Test-CompatLogic.ps1` and `Test-LoadTypes.ps1` on Windows (need the game) — not run here.

## Game test (two players on the dedicated server)

1. Server: settings file has `EnablePlayerFactionRecruitment: true`. Both players connect.
2. Player 1 (clan leader in a kingdom, not the ruler): found a Secession faction; the window shows the faction
   and **Recruit Support**.
3. Player 1 clicks **Recruit Support**: a clan with support below 100 and not on cooldown is listed; one already
   at 100+ lists too. Clicking View Clan Leader opens their encyclopedia page.
4. Player 1 rides to a listed clan leader and talks. The lord has "Will your clan support ... and our demand?".
5. A clan with 100+ support: line joins and the response says the pledge days; the participant list shows the
   clan, and player 2 sees the join message. Player 1's faction strength rises on both PCs.
6. A clan below 100: "Let me make my case. (Cost: N influence.)" takes 25 influence once. The persuasion starts
   with two arguments; an outcome sets the response. On success the clan joins and shows "Recruitment pledge
   remaining" in its tooltip on both PCs; on failure the response says so, and **Recruit Support** no longer lists
   that clan until the cooldown ends.
7. Player 1 sends a messenger to a listed leader, talks when it arrives, and recruits through the messenger.
8. Player 1 abandons a persuasion by leaving the talk: the clan can't be re-approached until the cooldown.
9. Server log has no `Failed to` or `Exception`; both players' logs too.

## Not covered

- Secession kingdom naming (1.5.5): separate task.
