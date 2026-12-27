# Diplomacy.CoopCompat (unofficial fork)

Makes [Coodsz](https://github.com/Coodsz)'s [Diplomacy](https://github.com/DiplomacyTeam/Bannerlord.Diplomacy) mod
work in [Bannerlord Coop](https://github.com/Bannerlord-Coop-Team/BannerlordCoop). Unofficial fork, GPL-3.0.

## Branches

| Branch | What it is |
|---|---|
| `V2` (default) | Active work. `v2/` is Coodsz's ground-up **v2.0.0** handover module (server-authoritative Diplomacy on the dedicated server, `Coop.Api` addon); the files at the root are our earlier **v1 fork** for Diplomacy 1.5.6/1.5.7 + Coop 0.1.9. |
| `main` | Clean import of Coodsz's original `Diplomacy.CoopCompat v1.1.1` (Diplomacy 1.5.3–1.5.5, Coop 0.1.6/0.1.7) plus the repo's GPL-3.0 `LICENSE`. Nothing of ours. |

## Working on v2 (where new work goes)

Read `AGENTS.md` first, then `v2/HANDOVER.md` in full (design, open work in order, traps) and `v2/GUIDE.md`.
Requirements: Bannerlord 1.5.7, Diplomacy 1.5.7 with Harmony/ButterLib/UIExtenderEx/MCM, and a Coop nightly newer
than 0.1.9 (the one with `Coop.Api`) on the server and every player.

- Module build: `dotnet build v2/DiplomacyCoopCompat.csproj -c Release -p:GameBin=<TaleWorlds DLLs> -p:CoopBin=<Coop bin>`
- Addon build: `v2/Addon/DiplomacyCoopAddon.csproj` (needs `Coop.Api.dll` from the Coop nightly)
- Unit tests (run on Linux too): `dotnet test v2/tests/unit/DiplomacyCoopCompat.Tests.csproj`
- Real-DLL reflection checks (Windows, PowerShell 5.1 and 7): `v2/tests/Test-CompatLogic.ps1`, `v2/tests/Test-LoadTypes.ps1`

State at the v2.0.0 handover: unit tests pass (112 on the PR head) and the module DLL builds, but the dedicated
server start and the two-player run have **not** been done on this code yet (tracked in the issues).

## Open work

GitHub Issues labelled `v2` hold the findings from the PR #1 review (`PR1-REVIEW.md` in the review notes):
server start verification, the state-handshake lockout, messenger validation, server state reset, request
timeouts, castle fief checks, and test/doc gaps.

## v1 fork (files at the root of `V2`)

Our earlier fork of Coodsz's `v1.1.1`, retargeted to **Diplomacy 1.5.6/1.5.7** and **Bannerlord Coop 0.1.9** on
game **v1.5.7**. It adds two things on top of upstream:

- **Declare War / Make Peace work.** Diplomacy's buttons used to be greyed out because they call
  `DeclareWarAction` / `KingdomPeaceAction`, which Coop drops on a client. This build turns them into kingdom
  **decision proposals** (`Kingdom.AddDecision`), which Coop forwards to the server and votes on.
- **War exhaustion is on.** The server computes it and pushes a compact per-war snapshot to every player's PC,
  which answers Diplomacy's war-exhaustion getters from it.

Everything else stays greyed with a reason (messengers, pacts, break alliance, civil war, fief return, grants,
gold donations, kingdom elimination, keep fief). The authority must be the game client hosting from its own menu
("Hosting Coop Server"): the official dedicated server cannot load Diplomacy in this v1 design (that is what v2
changes). Same module id as the Workshop `Diplomacy.CoopCompat`, so remove that copy first.

Files: `SubModule.cs`, `WarExhaustionSync.cs`, `CoopNet.cs`, `Messages.cs`, `PLAN.md` (why each piece works,
runbook), `UPSTREAM.md` (offering these changes upstream), `tests/Test-CompatLogic.ps1`, `tests/WireFormat/`.

Build (Linux, offline reference assemblies):
`DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 dotnet build DiplomacyCoopCompat.csproj -c Release`
with `-p:BlRefDir=`, `-p:HarmonyDll=`, `-p:CoopCommonDir=` overrides.

## Licence

GPL-3.0. `LICENSE` is the full text; `LICENSE.txt` is Coodsz's notice. Diplomacy itself is CC BY-NC-SA 4.0 —
do not copy its code or files into this repo (v2's test stand-ins only reuse its names).
