# Diplomacy.CoopCompat — fork plan and status

Fork of Coodsz's `Diplomacy.CoopCompat v1.1.1` (source: `Coodsz/Coodsz-Coop-Tools`, `compat/DiplomacyCoopCompat`,
GPL-3.0) retargeted to **Diplomacy 1.5.6/1.5.7** and **Bannerlord Coop 0.1.9** on game **v1.5.7**, with two changes:

1. Diplomacy's **Declare War** and **Make Peace** buttons work in co-op (as kingdom decision proposals).
2. **War exhaustion** is on in co-op: the server computes it, every player's PC renders the server's numbers.

Everything else keeps Coodsz's behaviour: messengers, non-aggression pacts, civil war/rebel factions, fief
return, kingdom elimination on peace, direct fief grants and gold donations stay off or greyed out.

---

## 1. Why the buttons were off, and why they can be turned back on

Coop drops client-originated world actions:

- `GameInterface/Services/Stances/Patches/DeclareWarActionPatch.cs` — prefix on `DeclareWarAction.ApplyInternal`:
  on a client it logs *"Ignoring client-originated action; awaiting server replication"* and returns `false`.
- `MakePeaceActionPatch.cs` — same for `MakePeaceAction.ApplyInternal`.
- `GameInterface/Services/Actions/Patches/GiveGoldActionPatches.cs` — `Prefix() => ModInformation.IsServer`, so
  client-side gold transfers do nothing at all (this is why Donate Gold cannot simply be re-enabled).

Diplomacy's buttons call those actions directly (`KingdomTruceItemVMMixin.ExecuteDirectAction` →
`DeclareWarAction.ApplyByKingdomDecision`; `KingdomWarItemVMMixin.ExecuteDirectAction` →
`KingdomPeaceAction.ApplyPeace`), so on a player's PC they changed nothing. That is why v1.1.1 greyed them out.

**But `Kingdom.AddDecision` is a supported client request.** `GameInterface/Services/Kingdoms/KingdomInterface.cs`
`AddDecisionPrefix`:

- client: `decisionDataConverter.IsSupported(decision)` → adds it locally and publishes `DecisionAdded`;
- server: adds it, and `KingdomDecisionVoteManager` collects the votes and resolves one outcome for everyone.

`DeclareWarDecision` and `MakePeaceKingdomDecision` are both in `KingdomDecisionDataConverter`'s vanilla set, so
nothing has to be registered. That gives a working request path with no new networking.

### What this build does

| Button | Old (v1.1.1) | Now |
|---|---|---|
| Truce item → **Declare War** | greyed out | prefix on `ExecuteDirectAction` → `kingdom.AddDecision(new DeclareWarDecision(Clan.PlayerClan, other), false)`; the kingdom votes, the server applies the war and Coop replicates it |
| Truce item → **Break Alliance** (same button while allied) | greyed out | still blocked, with a tooltip reason |
| War item → **Make Peace** | greyed out | prefix → `new MakePeaceKingdomDecision(Clan.PlayerClan, other, TributeHelper.GetDailyTribute(...), 5 years)`; the server resolves the vote, Diplomacy's own `ApplyChosenOutcome` patch then applies its peace terms (reparations, tribute, fief repatriation) server-side |
| **Non-aggression pact** | greyed out | still greyed (needs replicated pact state) |

The original body is skipped (`return false`), so no local influence/gold write happens on the client — that
mattered because a client-side `ApplyCost` would log `Client updated managed …` on every click. The item is
refreshed manually afterwards (`OnRefresh`).

Implementation: `SubModule.cs` → `Patches.TruceActionAsProposal`, `WarActionAsProposal`, `ProposeWar`,
`ProposePeace`, `Tribute`.

---

## 2. War exhaustion

### Why it was off

`WarExhaustionManager` is one of the mod's saveable managers (`CustomSavedTypeDefiner`, id 2 in the class list).
Coop copies it once in the join snapshot and never updates it, and the behaviour that accrues exhaustion listens
to hourly/daily/event ticks on **every** process, so each PC rolls its own numbers from its own event stream
(server-authoritative battles vs. client-side simulation). Two different exhaustion values, two different
"victory/defeat" bands, two different peace-term calculations.

### What this build does

```
server:  WarExhaustionBehavior runs (PCs skip RegisterEvents) → real manager
         GetWarExhaustion read (throttled 10 s)  ─┐
         WarExhaustionBehavior.OnDailyTick       ├─► NetworkWarExhaustionSnapshot ─► INetwork.SendAll
client:  NetworkRequestWarExhaustion ────────────┘   (one ask when it has no data)
         snapshot handler → mirror
         WarExhaustionManager.GetWarExhaustion / .GetWarExhaustionRate answered from the mirror
```

- A player who asks during Coop's join gate would miss a plain broadcast: `CoopServer.Send` drops packets for a
  peer in the gate's Dropping phase (the module's own `compat/CoodszSettingsSync` says "never use network.Send
  here" and uses `SendImmediate`). So the answer to an asking peer goes out with `INetwork.SendImmediate(peer, …)`
  to the `NetPeer` Coop publishes as `MessagePayload.Who`; the periodic push stays a broadcast.
- `Diplomacy.Settings.EnableWarExhaustion` is pinned **true** for the whole session on both sides, so the
  server actually computes and the PCs actually build the war panel regardless of each player's MCM setting.
- The mirror is keyed by kingdom `StringId` pair, so it does not depend on Diplomacy's internal `MBGUID`
  ordering, and each entry keeps the orientation the server used so `(A,B)` and `(B,A)` both answer right.
- Network handlers run on Coop's poller thread; the mirror is swapped copy-on-write under a lock.

### Why this is possible at all (verified, not assumed)

Coop has no plugin API, but its message layer needs nothing from us:

| Fact | Where it was read |
|---|---|
| `INetwork.SendAll(IMessage)` → `MessagePacket.Create` → `ProtoBufSerializer` | `Coop.Core/Common/Network/CoopNetworkBase.cs` |
| Incoming packets are deserialized and published on `MessageBroker` by concrete type | `Common/PacketHandlers/MessagePacketHandler.cs` `PublishEvent` |
| Any `[ProtoContract]` type in **any loaded assembly** gets a wire id, hashed from the type's full name, and `TryGetType` rescans when new assemblies load | `Common/Serialization/SerializableTypeMapper.cs` |
| No allowlist / origin check on inbound messages; the only gate is `RuntimeTypeModel.Default.IsDefined(type)` | `MessagePacketHandler.Create`, grep over `Common/` |

Offline check that this actually serializes (harness in `cache/scratch/dipwire`, protobuf-net 3.2.56 taken from the
Coop 0.1.9 dedicated server):

```
snapshot implements ICommand/IEvent/IMessage: True / True
IsDefined(snapshot): True    IsDefined(request): True
serialized bytes: 76   round trip: empire,vlandia | 41.5 / 12.25   PASS
```

### What the snapshot does *not* carry yet

- **Victory/loss band** (`GetWarResult`) — derived on the client from its own record lists, so a PC reads
  `None`. Peace terms shown in the UI can therefore differ from what the server applies.
- **Breakdown** (`GetWarExhaustionEventRecords` → `WarExhaustionBreakdown`, DetailWarVM) — the per-event list
  (casualties, raids, sieges, imprisonments) is not serialized; those panels read as zeros/empty on a PC.
- **Forced peace** works, because it is triggered server-side by the real manager.

Phase 2 below fixes both by putting a result byte and per-type aggregates into the same message.

---

## 3. Build

```bash
cd "/opt/data/workspace/Diplomacy Coop Compat/Diplomacy.CoopCompat"
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 /opt/data/dotnet9/dotnet build DiplomacyCoopCompat.csproj -c Release
```

Compiles against TaleWorlds 1.5.7 reference assemblies (`/opt/data/builds/blref/x_core/ref/net472`), Lib.Harmony
2.4.2 from Coop's package cache, and a staged copy of Coop 0.1.9's `Common.dll` + `protobuf-net{,.Core}.dll`
(`/opt/data/builds/coop091`). Those two references are compile-only (`Private=false`): the game loads Coop's own
copies, and no Coop type is touched in single player (`Common` types appear only inside session-gated methods).

Known build caveat: on a dev machine without those paths, pass
`-p:BlRefDir=… -p:HarmonyDll=… -p:CoopCommonDir=…`.

---

## 4. Test runbook (needs the game; nothing here has run in Bannerlord)

Prerequisites: Diplomacy 1.5.7 (or 1.5.6 build) + Harmony + ButterLib + UIExtenderEx + MCM on **every** PC and on
the authority; this module directly after Diplomacy in load order; the Workshop `Diplomacy.CoopCompat` removed
(same module id — the launcher will refuse two copies).

Hosting: the authority must be a process that can load Diplomacy at all. On the official dedicated server that is
not possible (no GauntletUI/ViewModelCollection, so ButterLib/MCM/UIExtenderEx cannot load) — **host from the game
client** ("Hosting Coop Server") until a headless port exists.

1. Start, join with one other player, look at `Diplomacy.log` / `Coop_client.log` / the server log for:
   - `[Diplomacy.CoopCompat] Diplomacy coop patch ready (N hooks on …)`
   - `[Diplomacy.CoopCompat] Coop message bridge ready (…)` and `Subscribed to Diplomacy war exhaustion messages.`
   - `[Diplomacy.CoopCompat] War exhaustion sync hooked.`
   Any `A Diplomacy type for … was not found` line means a hook target moved and needs re-checking.
2. Declare war: Open Kingdom → Diplomacy → a truce item → **Declare War**. Expect the message *"War proposed. Your
   kingdom votes on it."*, a vote for every clan, then on both PCs a war with the same start; the truce item turns
   into a war item. A *"could not be made"* message means the decision was refused (log line has the reason).
3. Make peace: on a war item press **Make Peace** → vote → on both PCs peace, and the tribute/reparations the
   server applied are shown in Diplomacy's war log (`Diplomacy.log` trace line "secured peace with").
4. War exhaustion: let a war run a few days (fast-forward). Open the war item on each PC: the two percentages must
   match on both, and match the server's `Diplomacy.log`. If one PC shows 0 %, look for the bridge/subscribe lines —
   it means the snapshot never arrived (network resolve failed) rather than a wrong value.
5. Regression: single player with Diplomacy must behave exactly as before (no session → every patch is inert),
   and a co-op session with **no** war must not spam the log.

---

## 5. Phases

- **P1 — this build.** War/peace buttons as proposals. War exhaustion numbers from a server snapshot; forced peace
  server-side. Untested in game.
- **P2 — finish exhaustion.** Add `ResultAB` (byte, `WarResult`) and per-type aggregate counts to the snapshot;
  patch `GetWarResult` (mirror with orientation inversion) and `GetWarExhaustionEventRecords` (synthetic records or
  a reports-only breakdown). Removes the two "What the snapshot does not carry yet" caveats.
- **P3 — the remaining buttons, each needs a request message (all can reuse `CoopNet`):**
  - Break Alliance → `AllianceCampaignBehavior.EndAlliance` (Coop only replicates it server-side; its `EndAlliance`
    patch is a server-only postfix).
  - Non-aggression pact → smallest version is a `FactionPair → expiry` map in Diplomacy's manager, replicated;
    the offer has to be addressed to a peer, modelled on Coop's `PendingPeaceOfferBaseline` flow rather than
    `InformationManager.ShowInquiry`.
  - Grant Fief / Return Fief / Donate Gold → request → server runs `ChangeOwnerOfSettlementAction` / `GiveGoldAction`
    under `AllowedThread` (both are replicated once they happen on the server); needs a permission check on the
    server (Coop's `CoopClanPermissions`).
- **P4 — civil war / secession / abdication.** Server-side kingdom creation through Coop's `IKingdomCreator`, plus
  replication for `ChangeKingdomBannerAction` and `ChangeRulingClanAction` (Coop patches neither today). Separate
  project; do not start before P1/P2 are verified in game.

## 6. Risks carried by this build

- Two Harmony prefixes now sit on `Kingdom.AddDecision` (Diplomacy's repair prefix and Coop's sync prefix) plus our
  call. Order is undefined; if Coop's runs first, Diplomacy's "has a chooser / can value settlements" repair is
  skipped for that proposal. Symptom: a vote that immediately cancels. Fix would be to call the repair explicitly
  before proposing.
- `Clan.PlayerClan` is per-process: the proposal is always raised by the local player's clan inside *that* kingdom.
  A player in a kingdom they do not rule can propose a war decision; whether the vote passes is the same rule as
  vanilla.
- The server resolves peace through Diplomacy's `KingdomPeaceAction`, which reads war exhaustion — that is the real
  manager on the authority, so terms match the server, not what a PC displays (until P2).
