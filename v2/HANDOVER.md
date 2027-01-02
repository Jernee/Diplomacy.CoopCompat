# Diplomacy Coop Compat v2.0.0, handover

This folder is everything I built for Diplomacy in co-op after v1.1.1, the version your fork started from. It is yours to take over. State of 2026-12-26.

New here? [GUIDE.md](GUIDE.md) shows how to work on this with your agents, with prompts you can paste. The rules for the agents are in [AGENTS.md](../AGENTS.md).

## 1. The short version

- All of Diplomacy's features are built. The dedicated server runs Diplomacy and decides, and every player's PC shows the same result.
- It is made for Bannerlord 1.5.7, Diplomacy 1.5.7 and a Coop build with the Coop API. **Coop 0.1.9 doesn't have the API.** Use a Coop nightly until the next release is out.
- Every feature passed a game test with two players on the official dedicated server, on earlier commits.
- **This exact version has not been played yet.** The version right before it stopped the server at start. The cause is fixed (trap 1 below) and a check for it passes, but nobody has started a server with the fix. That is your first job.
- The full list of what is left is in section 6.

## 2. Your fork and this version

| In your fork | Here |
|---|---|
| Your PLAN.md says the official dedicated server can't load Diplomacy | It can. `ServerLoader.cs` loads Diplomacy and MCM from the client folders of the host's own copies and leaves the screens out. The host only adds the mods in the Server GUI |
| `CoopNet.cs` finds Coop's network by reflection | A real Coop addon in `Addon/`, on the official API. No reflection for messages |
| War and peace buttons become kingdom votes | The PC asks the server. The server checks Diplomacy's own rules and price again, then does it |
| War exhaustion percentages from a snapshot | The server also sends the rates, who is winning and the lines of the details page (`Wars.cs`). That covers P2 of your plan |
| P3, alliance, pacts, fiefs and gold | Built, in `Requests.cs`, `Pacts.cs` and `Fiefs.cs` |
| P4, civil wars | Built, in `Factions.cs` |
| Messengers stay off | Built, in `Messengers.cs` |
| P5, player recruitment (1.5.4) | Built, in `Recruitment.cs`; the talk runs on the PC and its three changes go to the server |

My advice is to go on from `v2` and drop the older files in the root once v2 runs for you. I left your files alone. The only changes outside this folder are the new `AGENTS.md` and three lines in your csproj, so your build doesn't pick up the files in `v2`.

## 3. How it works

There are two DLLs.

- `Diplomacy.CoopCompat.dll` is the normal module. It has all patches and rules and doesn't reference Coop, so it also loads on 0.1.9 and in single player.
- `Diplomacy.CoopCompat.CoopAddon.dll` only carries messages. Coop finds it by its name and loads it. Never list it in `SubModule.xml`.

They meet in one small interface, `ICoopLink` in `CoopLink.cs`. The addon fills it in when a session starts.

| Piece | File | What it does |
|---|---|---|
| Server start | `ServerLoader.cs`, `LoaderRules.cs` | Starts Diplomacy on the server. If a name it needs is missing, the server refuses to start and prints one FATAL line, so no campaign runs on half of Diplomacy |
| State | `SharedState.cs` | Everything when a player joins, after that only what changed, checked every campaign hour. Each push has a check number. A PC that doesn't match asks for all of it again |
| Clicks | `Requests.cs` | One table with every button. The server takes the player from the connection, never from the message, checks all rules again and answers once |
| Questions | `Questions.cs` | Peace and pact offers go only to the player who rules that kingdom |
| Patches | `Patches.cs` | One table. Diplomacy's daily parts don't run on a player's PC, and its buttons ask the server |
| Player's PC | `PcSession.cs`, `SettingsValues.cs` | The server's settings during a session, the player's own settings back afterwards |

## 4. Working with the Coop API

The official guide is [doc/CoopAddonReadme.md](https://github.com/Bannerlord-Coop-Team/BannerlordCoop/blob/development/doc/CoopAddonReadme.md) in the Coop repo. This is how this module uses it.

- `Addon/DiplomacyAddon.cs` derives from `CoopAddon` and returns `CurrentApiVersion`.
- `Addon/DiplomacyHandler.cs` derives from `CoopHandler`. `OnServer` and `OnClient` run on the game thread and unsubscribe when the session ends.
- `Addon/Messages.cs` has the messages. Each one is a `[ProtoContract]` with numbered members and an `ICommand`, in our own namespace.
- `ICoopNetwork` sends, `ICoopObjects` turns kingdoms, clans and heroes into ids and back, `ICoopPlayers` says who is a player.
- `PlayerJoined` is where a new or returning player gets the full state.
- `TryActAsPlayer` makes the sender the main hero while the server runs Diplomacy's code, so Diplomacy's own rules work without a copy of them.

**To add a button**, add a line to the table in `Requests.cs` with the Diplomacy names it needs, patch the click in `Patches.cs` so it asks the server, and add a test in `tests/unit`. If the result is something Coop doesn't sync, add it as a part in `SharedState.cs`.

**Rules that kept us out of trouble**

- The server decides. A PC never changes the world by itself.
- Let Coop sync what it already syncs, such as war, peace, tribute, gold, fief owners and alliances. Only send Diplomacy's own data.
- Every patch must do nothing in single player.
- Keep the analyzer `Coop.Api.Analyzers.dll` on. It catches most mistakes with messages at build time.

Two files still use a few names from Coop's own classes instead of the API. They can break with any Coop update, so check them each time.

- `Messengers.cs` uses `ConversationPartyHold` and `ConversationPartyTracker`, so a lord stands still during the talk. If they are gone, players read that they can't make a deal this time.
- `CoopSession.cs` uses `ContainerProvider.TryGetContainer` and `ModInformation.IsServer` to see if a session runs.

The names are still there in Coop on 2026-12-26, and `Coop.Api` hasn't changed since the nightly I tested on (37af9f69). The clean way is to ask the Coop team to put these into the API. Don't let your agents dig through Coop's source for it, Coop's own rules don't allow that outside its repos.

## 5. Build and test

Set two variables, then run `v2\Build.cmd`. The zip lands in `v2\artifacts`.

- `GameFolder` is a Bannerlord 1.5.7 folder.
- `CoopBin` is the `bin\Win64_Shipping_Client` folder of a Coop with `Coop.Api.dll`.

GitHub Actions runs the same checks on pushes and PRs (`.github/workflows/build.yml`): the unit tests, the module build against the Bannerlord 1.5.7 reference assemblies from NuGet and Harmony 2.4.2, and the addon. The addon build needs repository secrets with base64 of two files from a Coop nightly's `bin\Win64_Shipping_Client` folder: `COOP_API_B64` (`Coop.Api.dll`) and `COOP_API_ANALYZERS_B64_1` plus `COOP_API_ANALYZERS_B64_2` (`Coop.Api.Analyzers.dll`, split in half because a GitHub secret is capped at 48 KB). Without them (e.g. a fork PR) the addon step is skipped. With them, the workflow uploads the DLLs and a packed `Diplomacy.CoopCompat-v<version>.zip` as workflow artifacts. `v2/tests/Test-LoadTypes.ps1` and `Test-CompatLogic.ps1` still need a Windows machine with the game.

| Check | What it needs |
|---|---|
| `dotnet test v2\tests\unit` | Nothing from the game |
| `v2\tests\Test-CompatLogic.ps1`, once in Windows PowerShell and once in PowerShell 7 | The game, Coop and the mods. Shows if a Diplomacy update moved something |
| `v2\tests\Test-LoadTypes.ps1` | The built DLL and the server's `engine` folder. Run it after every build |

For the game, use the official dedicated server through its Server GUI. The README has the host's steps. Run `coop.addons.list` in the console on the server and on a PC to see that the addon loaded. After each game, search the server's and both players' logs for `Failed to` and `Exception`, because a game can look fine and still have caught an error.

**What passed so far**, always two players on one PC, on the nightly from 2026-12-20 unless noted. These runs were on earlier commits.

| Test | Checks |
|---|---|
| Buttons for war, peace, pacts, alliances, fiefs and gold, keep a captured fief | 89 of 89 |
| War exhaustion, a fought battle, peace and pact offers to a player | 124 of 124 |
| Factions and civil wars | 111 of 111 |
| Messengers and the talk | 91 of 91 |
| A kingdom without land that ends with a peace | 67 of 67 |
| The vote that ends a kingdom | 73 of 73 |
| War exhaustion and civil wars together | 160 of 160 |
| Everything on, with save, load and rejoin | 101 of 101 |
| Coop 0.1.9, where Diplomacy is off with a message | 86 of 86 |

## 6. What is left, in this order

1. **Start a server with this version.** Look for `Started Bannerlord.Diplomacy.1.5.7.dll` in its log and no FATAL line.
2. **Play every feature once more on this version with two players.** After the tests above I changed factions, questions, requests and messengers, and took out the test switches. Play all buttons, a peace offer and a pact offer to a player, a faction from start to civil war to its end, a messenger there and back, then save, restart and rejoin.
3. **Try what no game test has covered.**
   - Two PCs over the internet, and more than two players
   - Story mode
   - A civil war that ends while a rebel player is in a battle. The peace should wait until the battle is over
   - A question nobody answers for two minutes. It should count as a no
   - A click while the server is still busy, and a lost connection right after a click
   - A messenger who gets lost, or whose sender died
   - Give In when the server refuses it
   - A single player campaign right after co-op without closing the game
4. **Wait for a Coop release with the API**, then run 1 and 2 again on that release before you publish.
5. **Publishing.** The hidden Workshop item with the id `Diplomacy.CoopCompat` is mine. Talk to me before you publish, so players don't end up with two mods with the same id.

**Known limits**

- Messengers can't go to another player. In the talk you can't ask the lord to join your army.
- Peace with a kingdom that a player rules goes through the game's own Propose button.
- Hosting from the game's own menu is not supported, only the dedicated server.
- `PlayerDiplomacyControl` stays off.
- Player recruitment (1.5.4) is built (see §11); its talk needs a game test with two players.
- In a game hosted from the game's own menu, old war exhaustion can come back in single player after a peace and a new war.

**Code clean ups worth doing later**

- Split `Questions`, `Messengers`, `Factions` and `Requests` into a server file and a PC file. Each class holds both halves now.
- Give answers to questions their own message instead of using `Request` for both.
- `Wars.cs` reads scores by position. A small class with names is safer.
- Add `AbdicationFaction` and `SecessionFaction` to the names checked at start.
- Let `Build.cmd` run `Test-LoadTypes.ps1`.
- Move the last Coop names from section 4 to the API, once it has them.

## 7. Traps we already fell into

1. **No Harmony types in fields or tables.** The server reads all types of a module before it can find Harmony. One Harmony enum in a table stopped the whole server. That is why `Patches.cs` has its own `Kind` enum.
2. **Build against Coop's own `0Harmony.dll`.** The server runs on .NET 8 with that copy and can refuse a DLL built against a newer one.
3. **The dedicated server answers every popup with yes.** Anything Diplomacy asks has to go to the right player instead.
4. **Coop's join check only compares mod ids and versions.** Raise the version on every change you hand out.
5. **`string.GetHashCode` differs** between the server and the game. Use your own check number.
6. **A captured player doesn't count as a player to the game**, because their party has no leader then. Ask Coop who is a player.
7. **Coop doesn't tell the PCs that a kingdom is gone** (seen on the nightly above). `Kingdoms.cs` does it.
8. **Diplomacy updates move names.** Run both PowerShell checks before you raise the supported version.

## 8. Licence

GPL-3.0, the same as your repo and my v1.1.1. Diplomacy itself is CC BY-NC-SA 4.0, so don't copy its code or files into this module. The stand ins in `tests/harness` only have its names.

## 9. Changes in this fork since the handover (v2.0.1)

- The state handshake no longer leaves a PC waiting forever: from the first tick after loading the PC asks for the server's state while it has none yet, backing off from 3 s up to a minute; a broken PC (`PcSession.Broken`) stays off whatever the server sends.
- Clicks carry an id and time out after 30 seconds; a late answer changes nothing.
- A messenger can only be answered after it arrives, by a lord who is alive and not a player's hero; the hold's reflection is null-checked.
- Server state (questions, sent state, faction endings, "players are back") is reset on `OnGameStart`.
- `GrantFief` / `ReturnFief` still accept towns and castles (`IsFortification`) and refuse a fief that has no `Town` component; `PlayerInBattle` also looks at a player's heroes in the clan (`Clan.Heroes`), not only the leader.
- `NetworkAskDiplomacyState` is limited to one per second per connection; sending state is guarded.
- Hardening: unknown war record kinds, `{=!}` text, case-insensitive faction swaps, null-safe ruler checks, whole-number settings parsed as `int`, the peace replacement path is guarded.
- `LICENSE.txt` is the full GPL-3.0 text. `Coop 0.1.10` is now described as "a Coop nightly with `Coop.Api`". Version raised to v2.0.1.

## 10. Version dependency metadata (v2.0.2)

- `v2/SubModule.xml` now names the versions it is built for: `Bannerlord.Harmony` v2.4.2 and `Bannerlord.Diplomacy` v1.5.7 (both in `DependedModules` and in `DependedModuleMetadatas`). Neither has a version-free entry any more, so the launcher no longer shows `(i-1.-1.-1.-1)` for this module.
- The other warnings a fresh install sees (UIExtenderEx wanting Harmony 2.3.3, ButterLib/MCM wanting 2.2.2, Diplomacy wanting the official modules 1.4.0.0) come from those mods' own `SubModule.xml` and are only launcher notices about newer installed versions; this module can't silence them. Version raised to v2.0.2.

## 11. Player faction recruitment (v2.1.0)

- Diplomacy 1.5.4's player recruitment is on (`EnablePlayerFactionRecruitment` left `SettingsValues.Unbuilt`). The **Recruit Support** window is Diplomacy's own on the PC, fed by a new `Recruitment` state part (clan, leading clan, demand, cooldown, pledge, bonus).
- The talk with a lord (in person or by messenger) runs on the PC. `RecruitFactionSupportAction.TryAskForSupport`, `TryBeginPersuasion` and `TryCompletePersuasion` are patched on the PC to send `RecruitAsk`, `RecruitBegin`, `RecruitComplete`, `RecruitCancel`; the server checks and runs Diplomacy's own methods as the player and joins the clan. `FactionRecruitmentBehavior.EndConversation` tells the server when a begun persuasion is abandoned; `FactionRecruitmentManager.Cleanup` does nothing on a PC.
- `NetworkDiplomacyRequest` got `OtherId` (7). `Requests.Ask` takes `other`; asks with no expected answer use `Requests.Unanswered` ids. A refused answer makes the PC ask for the full state again, because it may have shown what Diplomacy's rules predicted.
- A pending attempt left by a player who disconnects is resolved by `Recruitment.Hour` after 10 real minutes.
- After the OpenRouter review (Gemini 4 Neon, Opus 5.6): `FactionRecruitmentManager.IsPledgeValid` is patched on both sides (it asks for the recruiting player's own `Clan.PlayerClan`, which the server and other PCs are not); the stalled-talk timeout is 10 real minutes, not campaign hours; a cooldown record of an ended faction goes out without a faction and the PC keeps it; a `Factions` push rebinds the open talk's `_faction`; the state part also carries the server's support scores and the PC's `RebelFactionScoringModel.GetDemandScore` uses them; ownership is checked before anything changes; another player's clan is refused; Complete supersedes an unanswered Begin; Cancel is sent whenever an attempt is open; a refused answer asks for the full state again; the pledge reply reads the days at once.
- Round two of the OpenRouter review confirmed 13 of 14 fixes and found: the talk's `_attempt` still held the old faction after a mid-talk `Factions` push (`CompleteThroughServer` / `EndedThroughServer` now look up the current faction); `List` scored every clan without guarding a transiently leaderless clan or an exception from Diplomacy's scoring; `PcSession.Begin` did not clear this module's static recruitment state. All fixed, with tests.
- Known limit: for factions a player leads, the PC's score tooltips show the server's total without Diplomacy's per-line breakdown (the server sends the number, not the lines).
- Tests: 127 pass. Module and addon build against the 1.5.7 reference assemblies and Coop's `0Harmony`. The two PowerShell checks and the game test in `RECRUITMENT-PLAN.md` have not been run.

## 12. MCM in another folder on the managed hosting (v2.1.1)

- The official Bannerlord Co-op managed hosting starts the Linux dedicated server, where `Bannerlord.MBOptionScreen` (`/srv/Modules/Bannerlord.MBOptionScreen`) has no `bin/Win64_Shipping_Client` folder. `ServerLoader.Start` built that path and `LoaderRules.Files` called `Directory.GetFiles` on it, so the start died with `DirectoryNotFoundException: Could not find a part of the path '/srv/Modules/Bannerlord.MBOptionScreen/bin/Win64_Shipping_Client'` before Diplomacy or MCM loaded. The hosting's refusal card describes it as the compat looking for MCM files in a folder the servers don't have.
- `LoaderRules.DllFolder(moduleFolder, bin, dllName)` returns the usual `bin\<bin>` folder when it holds the DLL, otherwise searches the whole module folder for the DLL; `null` when it is nowhere. `ServerLoader.Start` finds MCM's folder with it and refuses with `the mod Bannerlord.MBOptionScreen has no MCMv5.dll on this server` when the DLL is missing. `LoaderRules.Files` skips a folder that is not there.
- If the hosted server's MCM really has no `MCMv5.dll` anywhere, the module cannot start Diplomacy there; that refusal line is what the next server log will say.
- Tests: 128 pass. Module and addon build. Version raised to v2.1.1.

## 13. The hosting loads a module's DLLs itself (v2.1.2)

- 2.1.1 reached past the missing folder on the hosted Linux server and then refused with `FileLoadException: Assembly with same name is already loaded`. The assumed cause (not proven from the log, which only carried the exception message) is that the managed hosting runs the module's DLLs on the server itself (Mods tab "Runs on": Server and players), so an assembly the compat tries to load with `Assembly.LoadFrom` can already be in the process; .NET Core refuses a second copy by the same name.
- `LoaderRules.AlreadyLoaded(loaded, file)` returns the loaded assembly of the file's name when its version matches and refuses with `another <file> is loaded already (loaded <v>, file is <v>): <location>` when a different version is loaded. `ServerLoader.Load` uses it before `Assembly.LoadFrom` (and logs both the asked-for path and where the used copy came from when they differ), and the `AssemblyResolve` handler hands back an already loaded assembly by name before loading Coop's or the mod's copy (never culture satellites such as `Foo.resources` and never dynamic assemblies). Both log or refuse with the name.
- Tests: 129 pass. Module and addon build. Version raised to v2.1.2. A hosted server start has not been seen with it.

## 14. Linux server hardening and the local Linux test rig (v2.1.3)

- The managed hosting runs the native Linux dedicated server on .NET 8 and runs a module's DLLs on the server itself. What that changes from the Windows/Wine test stack, and what the code now does about it:
  - `StartSettings` first reads `Diplomacy.Settings.Instance`; when MCM already made the settings (the hosting runner started MCM), MCM's own `OnSubModuleLoad` / `OnBeforeInitialModuleScreenSetAsRoot` are not run again. When they are run, an exception is kept and only thrown if the settings still do not exist, so settings made before the error are still used.
- The Documents settings path asks the game's platform file helper. On Linux backslashes stayed literal characters (`.../Configs\ModSettings\Global\Diplomacy\/...`); the folder is now built with `Path.Combine` so it uses the platform's separator, and the lookup is guarded — a failure only logs a warning, because the settings file is optional.
  - `Refuse` uses `Process.Kill` on Linux; the forced `TerminateProcess` is Windows only.
- Local Linux rig (on reagard, /opt/steam/lbtest): TaleWorlds' Linux dedicated server from Steam app 1863440, branch v1.5.7 (anonymous steamcmd), .NET 8.0.33, `Modules/` with the Windows mod folders copied (MCM's bin renamed to `Gaming.Desktop.x64_Shipping_Client` like the hosting, compat DLL also in `bin/Linux64_Shipping_Server`), a stub `Coop` module holding `Coop.Api.dll`, and the missing managed game DLLs copied from the Wine stack's server bins. With a test build that skips `Patches.Apply` (Harmony's MonoMod detour crashes on this mixed rig), it reaches and logs: MCM found and reused from `Gaming.Desktop.x64_Shipping_Client`, Diplomacy settings loaded on the Linux runtime, and the Documents-path warning above. Diplomacy's `PatchManager.ApplyMainPatches` then fails in this rig (`SupportKingdomQuestPatch` type initializer) because its game modules and Coop binaries are the Windows ones; the real Linux server's own modules may or may not behave the same.
- Tests: 129 pass. Module and addon build. Version raised to v2.1.3.

## 15. Review round 1 fixes (v2.1.3)

Outside review (Claude Opus 5.6 + Gemini 4 Neon) found path, resolution and start-state issues; fixes:
- `LoaderRules.DllFolder` returns a full path (`Path.GetFullPath`), sorts multiple matches in ordinal order, and `ServerLoader.Load` normalises its input — so `Load`'s compare with `assembly.Location` holds when a module's `FolderPath` is relative.
- `LoaderRules.LoadedFor` (the `AssemblyResolve` choice) never matches culture satellites (`Foo.resources, Culture=...`) and ignores dynamic assemblies; the handler also returns `null` for any request with a culture in its name.
- `StartSettings`: the Documents folder uses `Path.Combine(...) + Path.DirectorySeparatorChar` (Linux resolves `Configs/ModSettings/Global/Diplomacy/`); reading `Diplomacy.Settings` after an MCM error is guarded so the original error (re-thrown with `ExceptionDispatchInfo`) wins; a recovered error is logged; when MCM was already running (`MCM.Abstractions.BaseSettingsProvider.Instance` non-null, added to `ServerStart`) but still has no Diplomacy settings, the refusal says MCM started before Diplomacy was loaded. The no-settings-file warning says when the settings come from MCM rather than defaults.
- If the server already ran Diplomacy's own start (`Diplomacy.SubModule.Instance` non-null), its instance is reused and `ApplyMainPatches` and the manual `OnGameStart` call are skipped (the engine calls its own submodule), so nothing is started twice.
- `AlreadyLoaded` refusal names both versions; `Load` logs the asked-for path when it differs from the loaded copy's path. `RefusalLine` unwraps a `TypeInitializationException` too, so the FATAL line shows the real inner error.
- New tests: relative module folder and deterministic `DllFolder`, mixed missing/existing `Files`, `SettingsFile` with a null Documents path, `LoadedFor` satellite/dynamic/case-insensitive rules, version numbers in the already-loaded refusal.
- Tests: 130 pass. Module and addon build. Still no hosted start seen.

## 16. Review round 2 fixes (v2.1.3)

- `StartSettings`: when `MCM.Abstractions.BaseSettingsProvider.Instance` is already set but Diplomacy's settings are missing, it refuses at once (`MCM started before Diplomacy was loaded, so it has no Diplomacy settings`) instead of booting MCM again on a live container (MCM has already scanned the loaded assemblies without Diplomacy; a second boot would change its container and listener and still add no settings).
- Host-started Diplomacy (`Diplomacy.SubModule.Instance` non-null): checks `PatchManager.MainInstance` (refuses if its main patches did not run), prints the button log on both paths, and in `OnGameStart` moves the Diplomacy behaviors behind `HourlyPush` with `CampaignGameStarter.RemoveBehavior`, because the engine ran Diplomacy's `OnGameStart` first and `HourlyPush` must register its hourly listener before them (the game calls the listener added last first).
- `LoaderRules.Unwrap` shared by `RefusalLine` and `ServerLoader.Why` (loops through nested `TargetInvocationException` / `TypeInitializationException`).
- `LoadedFor` also skips satellites among the loaded assemblies; tests cover `Culture=neutral` and `IsSatellite`; `DllFolder` sorts with `StringComparer.Ordinal`; `Load` logs `memory` when a loaded assembly has no `Location`.
- The no-file warning now says `using the values MCM loaded (defaults unless MCM has its own file)` when this module started MCM (MCM's own path keeps backslashes).
- Tests: 130 pass. Module and addon build. Still no hosted start seen.

## 17. Review round 3 (v2.1.3)

- Checked in the real 1.5.7 `TaleWorlds.CampaignSystem.dll` from the dedicated server: `CampaignGameStarter.RemoveBehavior<T>(T)` calls `_campaignBehaviors.Remove(argument)`, so removing with `T = CampaignBehaviorBase` removes exactly the given instance (no type scan, no duplicate left behind). `OnGameStart`'s reorder is correct as written.
- Settings wording: `LoaderRules.SettingsFile`'s comment and `README.txt` now say the values MCM loaded (normally Diplomacy's defaults), matching the runtime warning.
- A host-started Diplomacy with no behaviors yet is not refused: if the engine calls Diplomacy's `OnGameStart` after this module's, `HourlyPush` ends up before its behaviors anyway; only the "0 parts" log line would be wrong.
