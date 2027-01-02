Diplomacy Coop Compat v2.1.3 (by Coodsz; fork fixes in HANDOVER.md §9)

Makes the Diplomacy mod work in Bannerlord Coop. The server runs Diplomacy and
decides everything, and every player's game shows the same result. Single
player is untouched. It works only with the dedicated server, so take Diplomacy
out for a co-op game hosted from the game's own menu.

Needs a Coop nightly with Coop.Api (newer than 0.1.9) on the server and on every PC. On Coop 0.1.9
Diplomacy is off for the whole co-op game, and a message on the map says so.

What works
- Diplomacy's buttons for war, peace, pacts, alliances, fiefs and gold. Your PC
  asks the server, and the server checks that you may do it and can pay for it.
  If it can't be done, you are told why and it costs you nothing.
- War exhaustion, counted on the server and the same for everyone.
- Peace and pact offers. A player who rules a kingdom gets the question on
  their own screen.
- Rebel factions and civil wars. Found a faction, join one, leave it, rename it
  and start the war.
- Recruiting clans into your rebel faction (Diplomacy 1.5.4). Recruit Support
  lists the clans you can approach; ask a leader in person or by messenger, or
  make your case with Charm for influence. The server charges the influence,
  keeps the cooldowns and pledges and joins the clan.
- Messengers. Only you hear when yours arrives, and then you can talk to the
  lord from the map.
- A kingdom with no town or castle left that makes peace while another war goes
  on is gone, as in single player.
- Whoever leads the capture of a town or castle is asked whether to keep it.
- The server's Diplomacy settings count for everyone. Yours come back when you
  leave the co-op game.

Good to know
- For peace with a kingdom that a player rules, use the game's own Propose
  button.
- Make Peace, or a vote for peace, can end your own kingdom without a warning.
  This happens when it has no town or castle left and is still in another war.
  The host can stop it by turning off "Delay Fiefless Kingdom Elimination" in
  Diplomacy's settings before the server starts.
- A vote that ends your own kingdom still costs influence, so you can end up
  below 0. The game does this itself.
- AI clans can leave your rebel faction again. Your screen shows it within an
  hour on the map.
- A messenger can't go to another player. In the talk you can't ask the lord to
  join your army.

Install
1. Every player: Bannerlord.Harmony, Bannerlord.ButterLib,
   Bannerlord.UIExtenderEx, Bannerlord.MBOptionScreen (MCM),
   Bannerlord.Diplomacy and Diplomacy.CoopCompat in the game's Modules folder.
   Load order: those first four, then Native and the official modules, Coop,
   Bannerlord.Diplomacy, then Diplomacy.CoopCompat.
2. The server: open the dedicated server manager, stop the server, go to Mods
   and use Add mods, then Browse, to add the same six folders. Turn them on
   and keep Bannerlord.Diplomacy above Diplomacy.CoopCompat.
3. Use the same versions everywhere. Coop only lets players join when their
   mods match the server's.

The server's Diplomacy settings
- The server reads DiplomacySettings_v1.2.json when it starts. Set Diplomacy up
  in single player first, then copy that file from
  Documents\Mount and Blade II Bannerlord\Configs\ModSettings\Global\Diplomacy
  into the server's data folder. If it isn't there, the server looks in the
  Documents folder of its own PC, and without any file it uses the values MCM
  loaded (normally Diplomacy's defaults). Its log says which file it used.
- Players can't change these settings during a co-op game. Three of them only
  change what you see yourself (the war exhaustion bar on the map, its debug
  messages and how long a list of reasons can get). You can change those, but
  only until you leave.
- If war exhaustion is off in those settings, a campaign you bring from single
  player loses its war exhaustion values when the server first saves it. Keep a
  copy of the save.

If the server refuses to start
- The red FATAL line says why. Mostly a needed mod is missing, the settings
  file has a mistake in it, or Diplomacy got an update this version doesn't
  know yet.

Made for Bannerlord 1.5.7 and a Coop nightly with Coop.Api. Type coop.addons.list in
the console to see if Diplomacy.CoopCompat.CoopAddon.dll loaded.
