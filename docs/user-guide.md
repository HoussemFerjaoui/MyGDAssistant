# MyGDAssistant user guide

See the [README](../README.md) for requirements, first launch, licensing, and
downloads. Use the complete matching app package, and keep separate, restorable
character backups before changing anything. Steam Cloud is not a backup.

Use the `win-x64` package with the normal 64-bit Steam launch or the `win-x86`
package with **x86 Legacy**. The x86 package supports catalog browsing, ordinary
item and blueprint spawning, and clean disconnect. Affixes, Navigation, and
Character Utilities currently require the x64 package and x64 game process.

## Items and blueprints

Search Item Catalog, select a record, and connect to a loaded single-player
character before spawning. Quantity is limited to 1–1000. The game handles delivery;
if inventory space is insufficient, an item may drop nearby.

Compatible equipment exposes prefix and suffix choices from your installed
loot tables. Some special crafted items support affixes too; quest and
non-equipment records do not. Changing the base item clears your selections.
Choose None to leave that affix unchanged from the base item. Affix tiers can
raise equipment requirements. Displayed bonus summaries do not guarantee the
final randomized roll or that your character can equip it.

Items labelled **Internal** may be default appearance pieces or NPC gear, not
ordinary loot. Being listed does not mean they are safe or useful to equip.
**Name unavailable** means localization was missing, not necessarily that the
item is internal. Record paths remain available for identifying variants.

Blueprints has a separate searchable recipe list. Spawn a blueprint, then use
it in the character's inventory to learn it. Equipment stays in Item Catalog.
Affix spawning still needs broader live inventory and save/reload validation.
After an uncertain delivery, do not retry blindly: check the game first.

## Radar

Enable In-Game Radar in Navigation or use the title-bar radar indicator.
The native renderer follows the minimap's position, size, zoom, and rotation
and works in Fullscreen and windowed modes. Radar remains unavailable when the
installed game build does not pass the native projection and canvas checks.

Quest stars represent supported active tracked objectives. Distant bearings
cover the current connected map region, not unrelated maps or dungeons.
Possible spawn areas are not proof that an enemy is present; some custom-script
placements require live game data. Missing or stale information can hide markers.

When the game identifies your current map, boss and nemesis spawn points,
one-shot chests, treasure troves, landmarks, secrets and lore notes stay on
the minimap as you approach. Dots start moving inward once they are closer
than 91% of the radar range. A dot can mark an absent boss, an empty chest
or a note already collected. Placements in the same filter group within six
units can share a dot. Vendors, riftgates and shrines still rely on the game
for their nearby icons.

The rim shows up to eight of the nearest enabled directions on the current
map. Nearby points take priority within the 48-marker limit. If all 48 slots
are full, no distant directions appear. If the current map is unknown,
nearby static markers are limited to boats and ferries, and only spare
slots among the first eight show directions.

POI Type Filter controls which Companion markers appear. Preferences persist;
turning off the master POI switch retains your category selections. Filtering
does not hide the game's own icons or change quest tracking. Hover over a marker
to identify it. Radar itself does not complete quests, unlock rifts, or write
quest tokens. Disabling radar or disconnecting clears its markers.

## Markers on the full map

With the radar enabled, open Grim Dawn's map: Companion's markers are drawn on
it too, each at its real position. Hover over one for its name and distance. It
needs Grim Dawn 1.3.1.2; on another version the markers stay on the minimap.

What is marked, each with its own switch under POI Type Filter:

- gold stars: active quest objectives;
- riftgates, devotion shrines, one-shot chests, lore notes, vendors and
  blacksmiths;
- entrances, exits and named places (white);
- boss and quest-enemy spawn points (red) and nemesis spawn points (magenta);
- treasure troves (yellow), secret doors and breakable walls (pink).

The markers come from the game's own level files, so they show where things are
placed, not whether they are there now: a shrine you already restored, a chest
you already opened and a boss that has not spawned are marked all the same. A
spawn point is a place the game may use; the marker does not say that anything
is there. Markers cover the area you are in, up to the 400 nearest; underground
they cover that dungeon only. Names are built from the game's record names and
can read oddly.

## Map reveal

Tick "Reveal the whole map" in Navigation, on the In-Game Radar tab. While it is
on, Grim Dawn's map and minimap show every part of the area you are in,
including places your character has not visited, and the map's own icons are no
longer hidden under fog. It needs Grim Dawn 1.3.1.2; on any other version the
box reports that it is not available.

Only the picture changes. The game keeps recording what your character explores
exactly as before, and nothing is written to your save: untick the box, or
disconnect, and the map shows what your character has really explored. The
choice is remembered and applied each time you connect.

What it does not do: it adds no markers of its own (see "Markers on the full
map" above for those), and the game's icons still appear only for the
surroundings the game has loaded around your character. Underground areas and
other separate maps are shown when you are in them.

## Position bookmarks

Save a named outdoor campaign location, select it later, and choose Return to
Selected Position. Bookmarks persist across sessions and are shared across
characters. Saved character, difficulty, and hardcore mode are informational;
returns still require compatible installed map data and the same campaign world.
A game/map update may invalidate a destination; revisit it and save a new one.
Dungeons, custom campaigns, and challenge maps are not supported.

Loaded destinations use precise saved coordinates. Unloaded numbered surface
regions use the game's own loading/travel activity and rounded coordinates.
A distant Homestead/Devil's Crossing round trip was live-tested on one
installation; this is not exhaustive coverage of every destination or failure mode.
Normal arrival can trigger exploration, proximity logic, and autosaving.

Travel requires fresh readiness checks and an eligible character outside combat.
Only one return can run at a time, and buttons and hotkeys share a two-second
cooldown. Once native travel starts, a timeout or disconnect does not cancel it.
Check the game before trying again; there is no automatic movement retry.

Assign Ctrl+Alt, optionally Shift, with a letter, digit, or F1–F12 to a selected
bookmark. Duplicate assignments are rejected. Hotkeys work only while connected
Grim Dawn is foreground and the player is ready. Choose shortcuts unused by the
game: Companion does not suppress the game's own key handling. Blocked presses
are discarded rather than queued.

Bookmarks live in `%LOCALAPPDATA%\GrimDawnCompanion\position-bookmarks.json`,
with a `.bak` copy of the previous file. This is not a character-save backup or
a Steam Cloud-synced file. Back up bookmarks separately if you want to keep them.

## Live radar and nearby list

On Grim Dawn x64 1.3.1.2, connect and open **Navigation → In-Game Radar**.
Tick **Live monsters**, optionally **Include Heroes**, then **Enable In-Game Radar**.
These options start off on each connection. The radar also works with both quest
and point-of-interest markers off. Keep the minimap visible or press **M** to open
the full map. The same switch controls live diamonds on both maps.

- Pink hollow diamonds mark living Boss, Quest and Superboss monsters. Aqua
  diamonds mark Heroes. Hover for rank, horizontal distance and record name.
- On the minimap, distant targets use an inner ring for direction. Several on
  the same bearing can step inward. On the full map, diamonds stay at the
  monster's position as you pan or zoom. Only diamonds that fit inside the
  visible map are drawn. Ordinary dots still show possible locations.
  A missing diamond does not prove a kill.
- **Live range** applies to both maps and the desktop list. Range is measured
  from your character even when you pan. At **100** only the game's map feed
  is used. At **150**, **200** or **250**, the experimental reader also checks
  loaded, connected areas. The status shows **loaded areas** on success and
  **map fallback** if the extra checks fail. Return to 100 if you notice stutter.
  The setting cannot make the game spawn enemies or load areas earlier.
  Some special monsters use a different class and may appear only in the
  map feed. If the wider scan misses a living map sighting, tracking returns
  to that feed and retries the wider scan after a short delay.
- You can close the desktop list. Each map displays up to 24 diamonds, with
  Boss and higher ranks first. Disabling the radar hides them on both maps.

Open **Navigation → Live Nearby** in the desktop window and tick **Track nearby
monsters** for an independent list. Keep the minimap or full map visible.
Leaving this tab stops only the list. The preview uses monster rank, so a friendly
creature can appear too. Hover over a record to see its full game path.
Each update normally shows the previous request's reading, about a fifth
of a second old.

- Untick **Include Heroes** to focus on ranks 3 through 5.
- Tick **Show inactive** to watch a monster change state. Compare the ID
  before and after the kill. The number in parentheses is the game's life
  state. A monster can also disappear when it leaves the map's view.
- **Last change** shows the last observed switch from alive to inactive, even with
  inactive rows hidden. It requires the same ID, record and rank in consecutive
  readings from the same character. A break in tracking clears it.
- **Waiting for map data** means there is no recent reading. A partial
  sample means the game supplied entries the tool could not read or fit.
  Even a complete sample covers only the current source and selected range.

## Loot alarm

The Loot Alarm plays a sound when the game drops an item you are looking for, so
that a drop is not missed in the middle of a fight. It needs Grim Dawn 1.3.1.2;
on any other version its page reports that it is not available.

1. On the Item Catalog page, select the item and press "Watch For This Drop".
   With Prefix and Suffix left on None, every drop of the item counts. To hear
   only a certain roll, choose a Prefix, a Suffix or both first. Pressing the
   button again for the same choice ("Stop Watching This Drop") takes it off
   the list.
2. Connect to the game. The alarm is on while the list has at least one item and
   "Sound the alarm for watched items" is ticked on the Loot Alarm page.
3. When a watched item drops from a monster, a chest, something you smash or a
   shrine, the alarm sounds and the Loot Alarm page says what it rang for. At
   the top of its side panel a highlighted line names the item, and under it
   the latest eight watched drops are listed: the item, its rarity and the
   entry of your list it met. The rarity is the highest of the item, its prefix
   and its suffix. An item that is on the list twice, once for every drop and
   once for a certain roll, is named by the roll when it drops with it. The
   page is in the in-game panel too: leave Companion on the Loot Alarm page and
   the panel opens there. Several watched items dropping at once sound one
   alarm: the line names up to three of them and counts the rest, and the
   latest eight are in the list under it. Any beyond that are in "Drops Seen",
   marked "Watched".

Items, prefixes and suffixes are watched by name. The game often holds several
versions of one item, for different level ranges, and several of one prefix or
suffix; every version with the same name counts. So it does not matter which
row of an item, or which "of Alacrity" in the Suffix list, you pick. The
"Versions" column shows how many of the game's item records an entry covers.
The same item can be on the list twice, once for every drop and once for a
certain roll; "Drops Seen" shows each drop with its prefix and suffix either
way.

"Drops Seen" lists every item the game drops while the alarm is on, watched or
not, newest first, and counts them. Use it to check that the alarm is listening.
A watched drop is marked "Watched" there as well, but a fight fills that list
within seconds, which is why the watched ones are named apart from it.
"Test the Sound" plays the alarm. The sound comes from Companion, not from the
game: set how loud it is in the Windows volume mixer.

The alarm only listens. It reads which items the game puts on the ground and
changes nothing in the game or in your save. Anything the game puts on the
ground counts, however it got there; an item handed straight to your character
does not.

## In-game panel

The in-game panel shows Companion's window inside Grim Dawn, so that you can use
it without leaving the game. It needs Grim Dawn 1.3.1.2 running with DirectX 11;
on any other version, or with DirectX 9, Settings reports that it is not
available.

1. Start Companion and connect to the game as usual. Leave Companion open; it
   can sit behind the game or be minimized.
2. In the game, press F9. The panel appears over the game; press F9 again to
   hide it. The key can be changed under "In-Game Panel" in Settings. If F9
   was already your Movement Speed key or a bookmark's key, the panel starts
   without a key and Settings says so: choose another one there.
3. Use the panel like the window: the tabs at the top are the window's pages,
   and every list, box and button does what it does in the window.

The panel shows what the window shows, and a press in the panel presses the real
button, so everything is checked and confirmed exactly as in the window. A
question the window would ask, such as the confirmation before a change to your
character, appears in the panel with the same words. Escape answers No or
Cancel. Enter also answers No or Cancel, unless the question has another
default.

While the mouse pointer is on the panel, clicks and the wheel go to the panel
and not to the game. While you type in one of its boxes, or a question is open,
keys go to the panel. At any other time the game gets everything, so you can
keep playing with the panel open. The panel can be moved by its title bar and
resized by its lower right corner; "Text Size" in Settings makes its text larger
or smaller.

Some things are done in Companion's own window: choosing the game folder,
reading the licence texts, assigning hotkeys, and everything on the "MCP
connection" card in Settings. The panel shows them, greyed or as text.
Connecting and disconnecting are done in the window too.

If an AI client has the "Game control" permission (see "Use a local MCP
client" below), it cannot point or click in the game while the panel or one of
its questions is on screen: Companion tells the MCP server, and the server
then refuses and says why. Hide the panel (or answer the question) to let the
client go on. Your own use of the panel is not affected. This needs the client
to be set up with this build's MyGDAssistant.exe: "MCP connection" in Settings
shows "Enabled for this build".

The panel draws onto the game's picture and reads the keys and clicks you make
in the game's window while it is shown. It reads and changes nothing else in the
game, opens no file and has no network access. Unticking "Show Companion Inside
the Game" in Settings switches it off completely.

## Resources and levels

Set changes money or an **unspent** point balance, including zero and reductions.
It does not remove allocated skills, attributes, masteries, or devotion stars.
Allocated points count toward the permitted total. Standard campaign budgets are:

| Highest loaded expansion | Level cap | Total skills | Total attributes | Devotion cap |
|---|---:|---:|---:|---:|
| Base game | 85 | 223 | 90 | 50 |
| Ashes of Malmouth | 100 | 244 | 105 | 55 |
| Forgotten Gods | 100 | 248 | 107 | 55 |
| Fangs of Asterkarn | 100 | 250 | 109 | 55 |

Money is capped at 2,000,000,000 iron bits. Active loaded mod progression takes
priority when supported; merely installed mods are not selected. Custom campaigns
and mods replacing campaign quest-point rewards are not universally supported.
Follow the live limits shown in the app, not the standard table, for modded play.
If devotion accounting disagrees, open Skills/Devotion and refresh; the app does
not silently repair the mismatch.

Natural Cap Bypass is off by default and resets on reconnect. It permits a total
point budget of 10,000 per pool, or a supported active mod's higher normal budget.
It does not change money, level, or individual skill-rank caps. Disabling it does
not remove previously granted points. Above-cap save/mod compatibility is not
guaranteed and save/reload testing remains pending.

Level Character raises levels only, through normal XP/level-up processing, up to
the loaded cap. Remove bonus-XP equipment and buffs first to avoid overshoot.
Achievements may trigger. Filling a point budget does not complete quests or
stop future rewards; normal gameplay may subsequently grant additional points.
Review each confirmation. Partial or unverified changes block further writes;
never treat reconnecting as permission to repeat an uncertain change.

## Respec Character

Before using it, back up the character, remove equipped items granting skills,
and open the game's Skills and Devotion pages once. The character must be alive,
outside combat, in single-player, with the supported skill set and consistent totals.

Respec Character inspects the current build and asks for confirmation. It refunds
devotions, clears their bindings, refunds regular skills and mastery bars, then
clears both masteries. Celestial-power experience is retained. After verified
success, choose new masteries in the game's skill window. Another respec is
allowed after fully verified success, but partial or unknown outcomes block it.
Class-dependent gear, pets, buffs, and hotbar references are not exhaustively tested.

## Gameplay assists and quest tokens

Assist checkboxes toggle invincibility, unlimited available energy, instant player
skill cooldowns, and 100–500% movement speed. Speed changes apply automatically;
attack/casting speeds are unchanged. Reserved energy, casting animations, and other
skill requirements still apply. Some scripted deaths may bypass invincibility.
Assists start off, are not restored automatically across sessions/characters,
and need no activation confirmation. Uncheck them or disconnect to stop them.
If the app reports stopping or an uncertain result, do not assume cleanup finished.
Broader assist edge cases remain unverified.

The Movement Speed slider keeps its value while the assist is off and across
restarts, and can be set before the assist is switched on; it starts at 150%.
A Movement Speed hotkey switches that assist on and off from inside the game at
the slider's speed: click the hotkey box on the Gameplay Assists tab and press a letter, number, F1–F12,
numpad number or mouse side button (over the box), alone or with Ctrl, Alt or
Shift; press Delete there to remove it. Extra modifiers held during play are
ignored, so the hotkey also works while Shift is held. Grim Dawn still receives the
key, so choose one the game does not use; a key used by a bookmark hotkey is
rejected. The hotkey works only while Companion is connected, Grim Dawn has focus
and a character is loaded. The hotkey and the speed are stored in `settings.json`;
whether an assist is on is never stored.

Movement Speed above 200% needs the bridge that ships with this build inside the
game. If Grim Dawn is still running an older bridge, the slider stops at 200% and
the tab says so: disconnect, restart the game and connect again. What the game
does at very high speed is not known; raise the value in steps.

The game side switches every assist off whenever the game reports loading or the
character changes, and refuses a renewal that reaches it late. When that happens,
or when a change is refused, Companion stops renewing, shows the reason, reads the
status again by itself and makes the assists available once the game confirms they
are all off. It never switches an assist back on: tick the box or press the hotkey
again. Only a lost connection, a timeout or an unreadable reply still needs
Disconnect and Connect.

Because nothing in the game shows the hotkey's result, Companion plays a short
tone: rising when Movement Speed is on, falling when it is off or the game stopped
it, low when assists are not available at that moment. Settings has a switch for
the tones.

Quest-Token Inspector can check, grant, or remove a selected token. Changes require
confirmation, but tokens depend on each other: editing one can permanently break
quests or progression. Change only states you understand, with a restorable backup.

## Troubleshooting

If the game is not detected, choose its folder in Settings. Missing ArchiveTool,
unreadable archives, or an unwritable cache folder can prevent first-launch indexing.
Correct the cause and use Force Refresh Data; no fallback catalog is bundled.
Do not delete the whole local data folder: it also contains settings and bookmarks.

After a patch, unavailable functions may disable connection or specific features.
Do not bypass compatibility checks or mix bridge files from different releases.
For partial or unknown character changes, stop using that feature and report the
outcome instead of repeatedly retrying. Include app/game versions, expansions,
mods, status messages, and reproduction steps in an issue. Remove private details
from logs; do not upload character saves or extracted game data.

## Use a local MCP client

Use a Windows client that can launch a local MCP server over standard input and output.
The client chooses the model. MyGDAssistant needs no model-specific account or API key.
Remote-only clients need their own local connection. There is no HTTP listener.

1. Extract the whole package into a stable folder. Run MyGDAssistant normally once for
   readable catalog names. You can close its window and leave the game open.
2. Register one local server called `grim_dawn`. For Codex CLI, adjust the path and run
   `codex mcp add grim_dawn -- 'C:\Games\MyGDAssistant\MyGDAssistant.exe' --mcp` in PowerShell.
   In a desktop app with local MCP settings, choose STDIO. Use the executable path as
   the command and `--mcp` as an argument. The previous `--advisor-mcp` flag still works.
3. Restart the client. Ask “Check my character, the save time and the weakest slots in my build.”
   Quit the client completely before replacing the executable if Windows reports a lock.

For clients that accept an MCP servers JSON object, adapt this example to the local path.

```json
{
  "mcpServers": {
    "grim_dawn": {
      "command": "C:\\Games\\MyGDAssistant\\MyGDAssistant.exe",
      "args": ["--mcp"]
    }
  }
}
```

For a Codex configuration file, the equivalent entry is below. Edit an existing entry in place.

```toml
[mcp_servers.grim_dawn]
command = 'C:\Games\MyGDAssistant\MyGDAssistant.exe'
args = ["--mcp"]
```

The first character read selects the newest supported local or Steam save. The connection
stays on that identity. To pin by name add `"--character", "Your Hero"` as separate
arguments. A missing or ambiguous selection returns an error. Restart to switch characters.
The server reads saves on demand and never edits them. A save may lag behind the game.

### What to ask

| Request | Tools and limits |
| --- | --- |
| Check my build | `read_character`, `get_equipment`, `get_skills`, `get_devotions`. Check both sets and live gear bonuses. |
| Clean up my bags and stash | `get_inventory`, `get_stash`, `audit_gear`, `inspect_items`. Compare item IDs, duplicates, affixes and active slots. Personal stash only. |
| Plan my next levels | `plan_points` checks an allocation against one saved budget. The game decides whether a star or skill is available. |
| What changed since we started? | `get_changes` compares with the first character read on this connection. |
| Find the next objective | `find_quest` searches installed journals, cached targets and saved bookmarks. It cannot establish which quest stage is active. |
| What did we decide? | `get_decisions` reads previous notes. Use the optional notes flag for new entries. |

Follow `nextOffset` until null. Restart pagination when `savedAt` changes. Page 1 is the main
bag or first stash tab. Grid positions count from zero at the upper left. A saved ID includes
position and can change after a move. Exact rolls, active buffs, difficulty and resistances
need live verification. If the catalog is missing, record names are used.

### Optional capabilities

Append flags as separate arguments. To enable the full workflow in a trusted local client,
use `args = ["--mcp", "--character", "Your Hero", "--notes", "--control"]` with your hero's name.

- `--notes` enables `record_decision` for explicit goals, reminders and decisions. The newest
  50 entries are available per character. The log lives in
  `%LOCALAPPDATA%\GrimDawnCompanion\McpNotes`. Previous `advisor.sqlite3` notes stay read-only.
- `--vision` enables `capture_game` for an image-capable client. Restore the game window.
  The response contains a JPEG of the game client in physical pixels and a short-lived frame ID.
- `--control` includes vision and enables pointer movement and individual game clicks. This
  grants the client real control over the game. Back up the save and test on a throwaway
  character. Keep other agents and overlays out of the way. Leave Grim Dawn in front and
  release mouse buttons and modifiers. Start with “Hover over these boots and stop before clicking.”

For control, first review the current character and capture the game. Call `preview_action`
with the latest frame, action, target name and image pixel coordinates. Use `hover` to inspect
without a click. For `sell`, `equip`, `stash` or `withdraw`, include the exact saved item ID and
a grid with the one-based page, top-left pixel coordinates (`left`, `top`) and square `cell`
size. Aim at the first occupied cell. Only known unprotected inventory gear can be proposed
for sale. Check that the vendor, inventory or stash is open as required for a right-click.
Use `skill`, `devotion` or `attribute` for one left click on the intended point target.
Use `navigate` only for harmless panel navigation.

Check the returned hover image, character, panel and exact target. Only after verifying them
and the user's intent, call `commit_action` with the preview token, `panel` and `observedTarget`.
A preview expires after 60 seconds. Another capture invalidates it. Inspect the returned
image after every click. If anything changes, stop and check again. The grid and panel are
client assertions. The server cannot independently identify the tooltip, guarantee a sale,
or guarantee the game accepts the click. Windows mouse input is system-wide. A focus or
pointer change during dispatch could redirect it. Avoid switching windows or moving the
mouse until the result arrives. The server sends no keystrokes and never changes focus.

A client may send retrieved text and images to its model provider. Use only clients you trust.
Remove optional flags and restart for read-only access. Remove the server to disable access.