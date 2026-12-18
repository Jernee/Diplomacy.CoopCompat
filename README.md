# Diplomacy.CoopCompat (fork)

Fork of [Coodsz](https://github.com/Coodsz)'s `Diplomacy.CoopCompat v1.1.1` for the
[Bannerlord.Diplomacy](https://github.com/DiplomacyTeam/Bannerlord.Diplomacy) mod, retargeted to **Diplomacy
1.5.6/1.5.7** and **Bannerlord Coop 0.1.9** on game **v1.5.7**.

The upstream module was built for Diplomacy 1.5.3–1.5.5 on Coop 0.1.6/0.1.7. Every hook target it uses still
exists in current Diplomacy master (verified against source; see `PLAN.md`), so this fork keeps its structure and
adds two things:

- **Declare War / Make Peace now work.** Diplomacy's buttons used to be greyed out because they call
  `DeclareWarAction` / `KingdomPeaceAction`, which Coop drops on a client. This build turns them into kingdom
  **decision proposals** (`Kingdom.AddDecision`), which Coop already forwards to the server and votes on. The
  server applies the war/peace and replicates it to everyone.
- **War exhaustion is on.** The server computes it (its copy of the mod's manager), and pushes a compact per-war
  snapshot to every player's PC, which answers Diplomacy's war-exhaustion getters from it. Percentages match on
  every screen; forced peace still happens server-side.

Still unsupported (same as upstream, on purpose — these need replicated mod state that Coop does not have):
messengers, non-aggression pacts, break alliance, civil war / rebel factions / secession, fief return, direct fief
grants, gold donations, kingdom elimination on peace, "keep fief after siege". Buttons for those show a reason.

## Install

1. Diplomacy and its requirements (Harmony, ButterLib, UIExtenderEx, MCM) — on the authority and on every player.
2. Put this folder in `Modules`.
3. Load order: **after** `Bannerlord.Diplomacy`.
4. Remove the Workshop `Diplomacy.CoopCompat` first — same module id, two copies will not load.
5. Everyone on the same version. War exhaustion is pinned on for the session; other Diplomacy settings are the
   authority's.

The authority has to be a process that can load Diplomacy itself. The official Coop **dedicated server cannot**
(no GauntletUI/ViewModelCollection, so ButterLib/MCM/UIExtenderEx fail to load), so host from the game client
("Hosting Coop Server") for now.

## Build

```bash
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 /opt/data/dotnet9/dotnet build DiplomacyCoopCompat.csproj -c Release
```

Overridable paths: `-p:BlRefDir=` (TaleWorlds 1.5.7 reference assemblies), `-p:HarmonyDll=`, `-p:CoopCommonDir=`
(Coop 0.1.9 `Common.dll` + `protobuf-net{,.Core}.dll`).

## Files

| File | What it is |
|---|---|
| `SubModule.cs` | upstream hooks + the war/peace proposal rewrite + session detection |
| `WarExhaustionSync.cs` | server snapshot, client mirror, war-exhaustion getter patches |
| `CoopNet.cs` | reflection bridge to Coop's `INetwork.SendAll` / `MessageBroker` (no Coop code changes) |
| `Messages.cs` | `[ProtoContract]` wire messages (Coop auto-registers any protobuf type in a loaded assembly) |
| `PLAN.md` | why each piece works, what is still missing, test runbook, phases |
| `tests/Test-CompatLogic.ps1` | upstream's Windows-only reflection check |
| `UPSTREAM.md` | how to prepare a PR against Coodsz's repo |

## Licence

GPL-3.0, inherited from the upstream module (`LICENSE` is the full text, `LICENSE.txt` is Coodsz's notice). This is
an unofficial fork; keeping it public under the same licence is the point. `UPSTREAM.md` maps our changes onto
upstream's files so they can be offered there as a pull request.
