Diplomacy Coop Compat v0.1.0 (fork of Coodsz's v1.1.1)

Makes the Diplomacy mod usable in Bannerlord Coop (Diplomacy 1.5.6/1.5.7, Coop 0.1.9, game 1.5.7).

In co-op the server runs the campaign. Players' PCs cannot change the world themselves:
they ask the server through the game's normal buttons (kingdom decisions, votes, the
vanilla gift-fief popup). Diplomacy's own buttons change the world directly, so on a
player's PC they only changed that PC.

What this build changes against upstream v1.1.1:

- Declare War and Make Peace now work. Both buttons send the same kingdom decision the
  game's own "Propose" buttons send, so the kingdom votes and the server applies the
  result for everyone.
- War exhaustion is on in co-op. The server computes it and every player's PC shows the
  server's numbers. Forced peace and Diplomacy's peace terms are decided on the server.

Still off on purpose (each needs mod state that Coop does not replicate yet): messengers,
non-aggression pacts, breaking an alliance, civil wars/rebel factions, fief return, direct
fief grants, gold donations, kingdom elimination by peace deal, "keep fief after siege".
Those buttons show a reason in their tooltip.

Only while a co-op game is running (single player is untouched):
- Diplomacy's background logic runs on the server only, so every player sees the same thing.
- The server answers Diplomacy pop-ups nobody can click: forced peace is accepted, AI peace
  offers to a player's kingdom are declined (propose peace with the button instead), AI
  pact offers are declined.

Still works: Diplomacy's smarter AI war/peace choices, its influence rules, and its fixes
for kingdoms without a ruler (run by the server).

Install (authority and every player):
1. Diplomacy and its requirements (Harmony, ButterLib, UIExtenderEx, MCM).
2. Put the Diplomacy.CoopCompat folder in Modules.
3. Load order: Diplomacy.CoopCompat goes right after Diplomacy.
4. Everyone needs the same mods, versions and order. Remove the Workshop Diplomacy Coop
   Compat first: it uses the same module id, so two copies will not load.

The authority must be able to load Diplomacy itself. The official Coop dedicated server
cannot (it has no UI assemblies, so ButterLib/MCM/UIExtenderEx fail), so host from the game
client ("Hosting Coop Server").

Licence: GPL-3.0, inherited from the upstream module (c) 2026 Coodsz.
