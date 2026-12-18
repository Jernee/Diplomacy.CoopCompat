# Sending these changes upstream

This repo is an **unofficial fork** of Coodsz's `Diplomacy.CoopCompat`, which lives in
[`Coodsz/Coodsz-Coop-Tools`](https://github.com/Coodsz/Coodsz-Coop-Tools) under
`compat/DiplomacyCoopCompat/`. Upstream is GPL-3.0; this fork keeps that licence (`LICENSE`, plus Coodsz's notice in
`LICENSE.txt`) and says plainly that the module comes from there.

## Why a fork instead of a PR

- Upstream's current build targets Diplomacy 1.5.3–1.5.5 and Coop 0.1.6/0.1.7; we needed 1.5.6/1.5.7 and 0.1.9.
- Upstream is a single `SubModule.cs` with a "make co-op safe by switching things off" design. We add a message layer
  and a rewrite of two buttons, which is easier to review as its own change set.

Everything upstream does is kept. Nothing is removed except the parts the two features below replace.

## What to offer upstream, smallest first

1. **Retarget (no behaviour change).** Every hook target upstream binds still exists in current Diplomacy master
   (1.5.6/1.5.7 support) — verified, see `PLAN.md` §1. A patch release only needs a compile + a re-run of the
   member check.
2. **War / peace buttons as decisions** (`SubModule.cs`: `TruceActionAsProposal`, `WarActionAsProposal`,
   `ProposeWar`, `ProposePeace`, `Tribute`). Skips the local action and raises the vanilla kingdom decision instead,
   so Coop's existing vote machinery carries it. Small, self-contained, no new messages.
3. **War exhaustion sync** (`CoopNet.cs`, `Messages.cs`, `WarExhaustionSync.cs`). This is the part upstream may or may
   not want: it depends on Coop's message broker and protobuf-net. Offer it as an opt-in phase, or keep it in this
   fork.

## How to prepare a PR

```bash
git clone https://github.com/Coodsz/Coodsz-Coop-Tools.git
cd Coodsz-Coop-Tools
git switch -c diplomacy-compat-0.1.9
# copy our files over the upstream ones:
#   SubModule.cs   -> compat/DiplomacyCoopCompat/SubModule.cs
#   CoopNet.cs, Messages.cs, WarExhaustionSync.cs -> compat/DiplomacyCoopCompat/
#   csproj         -> compat/DiplomacyCoopCompat/DiplomacyCoopCompat.csproj (keep upstream's Build.cmd paths)
#   README.txt     -> compat/DiplomacyCoopCompat/README.txt
```

Then check, before opening the PR:

- Upstream's `Build.cmd` copies the DLL to `bin/Win64_Shipping_Client` and `bin/Win64_Shipping_Server`; keep its
  paths (`GameFolder`/`HarmonyFolder`) and only add the extra references we need (`TaleWorlds.ObjectSystem`,
  `Common`, `protobuf-net`, `protobuf-net.Core`) with the same `Private=false` treatment.
- Upstream's `tests/Test-CompatLogic.ps1` still passes; ours adds `tests/WireFormat` (net console harness).
- Single player still logs nothing new: every Coop-facing call is inside a `try/catch`, so a JIT failure on a
  missing Coop assembly cannot break a non-co-op game.
- Bump the module version and say which Diplomacy/Coop pair it was built for.

Keep the diff to what a reader can verify without the game: a build, the offline wire-format check, and the
member-existence check for every hook.
