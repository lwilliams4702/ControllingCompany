# ControllingCompany 0.1.20

When you die in Lethal Company, you may come back as one of eight native monsters to hunt the surviving crew. Every player, including the host, needs BepInEx 5 and the same ControllingCompany DLL. No other plugin is required.

## Installation

In Thunderstore Mod Manager or r2modman, select your Lethal Company profile and import ControllingCompany.zip as a local mod. Alternatively, extract only ControllingCompany.dll into the profile's BepInEx/plugins/ControllingCompany folder. Use one installation method. Restart the game. Check BepInEx/LogOutput.log for "ControllingCompany loaded".

## How the round works

The host rolls once per player per round while a survivor remains. The first death has an 80% chance even late in the day. Later deaths get 80% multiplied by the fraction of the moon day remaining. That gives 60% after a quarter of the day, 40% halfway through and 20% after three quarters. A failed roll leaves you spectating. A successful roll starts one assignment attempt after five seconds. Every connected client must have checked in with ControllingCompany. The draw is uniform among supported roles in positive-rarity entries on the current level. Spawn tables reflect changes made by other installed mods. Ordinary enemy power budgets, time curves and spawn caps are not part of the roll.

The host chooses your role. A brief fade after the death screen shows a random parody quote for that role. These are fictional attributions. The host checks placement again before the reveal. A hunter death goes directly to spectating. There is no role picker or retry in this build.

Inside roles start near a vent or interior navigation node. Hawks require an active outdoor Hawk nest. The host rejects positions within nine metres of survivors, near another hunter or inside the ship. If no valid spot exists you remain a spectator. After a successful roll, a Masked kill prioritizes Masked wherever eligible. If unavailable, another legal role can be drawn. Killing a hunter returns its controller to spectating for the rest of the round. The game never revives the original player.

## Controls

Move with WASD and look with the mouse. Hunter vision uses the local player light as a reference with 18% more intensity and 10% extra range. Only Masked can jump freely with Space. Left-click attacks. Hold to repeat when ready. E uses your special ability. Controls appear on the upper right. The door prompt at the crosshair takes priority. Turn away from the door to use your ability. Only the Hawk can take items. The host checks distance, walls, the ship boundary and living targets. Face an ordinary unlocked interior door. Press E when the open or close prompt appears. Locked and coded doors, main entrances, fire exits and ship controls stay off limits.

| Role | Left-click | Other controls and limits |
| --- | --- | --- |
| Bracken | Execute nearby survivor | Execution range is 1.1 m. Any survivor watching the Bracken blocks execution. Left Shift dashes for 1.5 seconds with four seconds between starts. 100 gaze health. Full exposure lasts six seconds. Listen for a warning and watch for a red pulse. Vanilla weapon damage still applies separately. |
| Bunker Spider | 20 damage | E spans a web between nearby walls. Five simultaneous webs. |
| Coil-Head | Execute nearby survivor | Space attempts a native gap crossing while unseen. No free jump. A watcher blocks movement and attack. After about nine seconds of running, the native cooldown locks movement, doors and attacks. Check the count on the HUD. |
| Masked | Infect at close range while grounded | Shift sprints, Hold Ctrl for the player crouch animation. Space uses the player jump force, launch delay and gravity. Stamina limits sprinting. No pickup. |
| Nutcracker | Fire while stationary | Movement blacks out vision. R reloads two rounds from an unlimited reserve. Shots target only players. |
| Thumper | 20 normally, 40 at 12 units per second or faster | Builds speed in a straight run. Sharp turns and walls slow it down. |
| Baboon Hawk | 20 damage | Ground following allows downhill movement and cliff drops with a solid landing. E picks up a nearby loose item or drops it. No held, stored or ship items. |
| Snare Flea | Latch onto a nearby player | E climbs to the ceiling or drops. Hold attack to drop and latch. Vanilla attachment controls damage and rescue. |

## Optional plugins

- SpectateEnemies 2.9.1 is detected at runtime. While controlling a monster its component, camera shortcuts, flashlight, zoom, configuration menu and overlay are suppressed. The component returns to its prior enabled state on release. The role instructions are ControllingCompany's own HUD.
- Skinwalkers is independent. Recorded voice playback remains available. Live speech follows vanilla dead-player chat. Voice mods that change those channels may change that behavior.
- SellBodiesFixed handles vanilla enemy deaths, including the Masked mask reward, using its own settings and dependencies. No additional money is awarded by ControllingCompany. Human bodies are unchanged. Round cleanup and disconnects do not invoke a combat kill.

## Playtest checklist

1. Start a private lobby with just BepInEx and ControllingCompany on each computer. Have one player die with another alive. Repeat with the host as the dead player. Check the chance, roll and assigned role or spectator outcome in the host log and compare positions and sound on both screens.
2. Check closed doors, ship boundaries, crouching, gaze at corners, webs, ceiling drops, reloads and Hawk item drops. With three or more players, test hunter immunity and dead-only live speech.
3. Repeat with SpectateEnemies. Open the spectator menu before assignment. Verify the menu, binding text, flashlight, zoom and swap stop working as a monster and spectating returns after death.
4. Enable SellBodiesFixed and its dependencies. Kill a mortal hunter, check for one matching sale item, bring it to the desk and compare the payout to a normal mob. Repeat with a Masked. Verify cleanup never pays out.
5. Verify a disconnect, ship departure and the next moon reset control. Test Skinwalkers playback separately from live speech.

## Limits

Compiled against the local Steam game assemblies. No live multiplayer test has been run. The mod drives vanilla enemy prefabs with a custom movement controller. Speeds, animations, sound timing, gaze detection, player-like Masked movement and ranged hit detection approximate the game. Masked jumps keep their horizontal route on the navigation mesh. Coil-Head crossings depend on active navigation links. Masked attacks use the vanilla infection sequence against real survivors. Assignments are designed for a co-operative host and ordinary clients. Other mods changing death, enemy behavior, spawn tables, spectator cameras or voice can affect behavior.

## Hunter health

Coil-Heads are immortal in combat. Other roles use the enemy prefab health. The Bracken has a separate 100-point gaze meter. Controlled Nutcrackers are vulnerable to hits even outside the inspection animation.

## Cosmetics

Rare private jokes and sound cues do not alter combat. Web Developer is an imitation achievement and grants nothing on Steam. The integrated badge displays Daddy for one designated Steam account only. It does not modify XP or saves. Remove previous plugin versions before installing.

## 0.1.20
Uses a build-time publicizer for direct game calls and fields. No gameplay changes intended. No game assemblies are distributed.

## Building the live plugin

Use Windows PowerShell, a .NET SDK with Roslyn, a local Lethal Company installation and BepInEx 5 with HarmonyX and Mono.Cecil. Run the following from the repository root, substituting your own directories.

~~~powershell
.\build.ps1 -Game 'D:\SteamLibrary\steamapps\common\Lethal Company' -Core 'D:\MyProfile\BepInEx\core'
~~~

The build creates a publicized reference in work/refs and writes the plugin and package to dist. Never distribute the game reference. The public source omits tester branches and leaves the personal badge fingerprint empty for privacy. This disables the custom badge in local builds. The distributed 0.1.20 plugin contains the fingerprint.
