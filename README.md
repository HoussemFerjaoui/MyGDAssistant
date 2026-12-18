<p align="center"><img src="media/compass.png" width="88" alt=""></p>

# MyGDAssistant — Grim Dawn companion and MCP server

Find nearby bosses on the map, hear when a specific item drops, and ask your AI assistant which gear to keep. MyGDAssistant is an open-source Windows tool for **Grim Dawn single-player**. The radar and loot alerts work without an AI client.

**[Download for Windows x64](https://github.com/HoussemFerjaoui/MyGDAssistant/releases/download/v1.0.0/MyGDAssistant-v1.0.0-win-x64.zip)** · [Release notes](https://github.com/HoussemFerjaoui/MyGDAssistant/releases/tag/v1.0.0) · [Setup](#install-on-windows) · [MCP for AI assistants](#grim-dawn-mcp-server) · [User guide](docs/user-guide.md) · [Safety](SECURITY.md)

![Grim Dawn Live Nearby list showing monster rank, distance and status](media/nearby.png)

## Boss radar, loot alerts and navigation

- **Live boss radar** marks living bosses with pink diamonds and Heroes with aqua diamonds. Follow the minimap or press **M** for the full map. Only loaded enemies can appear.
- **Loot Alarm** sounds when a watched item drops. Pick an item in **Item Catalog** and select **Watch For This Drop**. Add a prefix or suffix to narrow the search.
- **Quest navigation** shows objectives and landmarks. Save a bookmark to find a favorite farming spot again.
- **Item Catalog** lets you search gear and blueprints from your installed game and expansions.

<details>
<summary>Show in-game radar settings</summary>

![Grim Dawn radar controls for monster filters, tracking range and full-map markers](media/radar.png)

</details>

*Both previews use sample data.*

## Install on Windows

1. Back up your saves. Live radar and loot alerts target **Grim Dawn 1.3.1.2 x64**. Install the [x64 .NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).
2. Download [MyGDAssistant-v1.0.0-win-x64.zip](https://github.com/HoussemFerjaoui/MyGDAssistant/releases/download/v1.0.0/MyGDAssistant-v1.0.0-win-x64.zip). Compare its SHA-256 hash with [SHA256SUMS.txt](https://github.com/HoussemFerjaoui/MyGDAssistant/releases/download/v1.0.0/SHA256SUMS.txt).
3. Extract the entire ZIP into a fresh folder. Run `MyGDAssistant.exe` once to index items.
4. For live radar, load a single-player character, check **Compatibility** and choose **Connect to Game**. Open **Navigation → In-Game Radar**, tick **Live monsters** and enable the radar. Start at 100 units.

The app is unsigned. Connecting loads a native DLL into Grim Dawn. Character edits can persist when the game saves. Read the [safety notes](SECURITY.md) and test edits on a disposable character.

## Grim Dawn MCP server

> Which boots in my inventory or personal stash are worth comparing with the ones I have equipped?

With the optional **Model Context Protocol (MCP)** server, a compatible AI assistant can read your saved character, equipment, inventory, personal stash, skills and devotions. You can review a build with the game closed, without taking screenshots. Shared storage is excluded. Check the character name and `savedAt` first, because saves can lag behind play.

In a Windows MCP client, add a local **stdio** server named `grim_dawn`. Set the command to the full path of `MyGDAssistant.exe` and pass `--mcp` for read-only access. For Codex CLI, adjust the path and run this in PowerShell.

```powershell
codex mcp add grim_dawn -- 'C:\Games\MyGDAssistant\MyGDAssistant.exe' --mcp
```

Restart the client and ask it to run `read_character` before comparing gear. MyGDAssistant needs no model API key. Your client may send data to its provider. See [MCP setup, JSON and TOML examples, and optional permissions](https://github.com/HoussemFerjaoui/MyGDAssistant/blob/master/docs/user-guide.md#use-a-local-mcp-client).

## Build from source

[Download the matching v1.0.0 source](https://github.com/HoussemFerjaoui/MyGDAssistant/releases/download/v1.0.0/MyGDAssistant-v1.0.0-source.zip) or clone this repository and check out the `v1.0.0` tag.

Use the .NET 8 SDK and Visual Studio with Desktop development with C++, Windows SDK, CMake and Ninja. Run `./scripts/build.ps1 -SkipTests` in PowerShell on Windows to create the x64 and matching source ZIPs. See the [developer guide](docs/developer-guide.md) for tests.

## Credits

Unofficial and unaffiliated with Crate Entertainment. No game files are included. See [third-party notices](THIRD-PARTY-NOTICES.md).

[GDCompanion](https://github.com/BunniBranch/GDCompanion) by BunniBranch and contributors was the inspiration and code base for this fork. [Changes dated 18 December 2026](COPYRIGHT.md) are distributed under GPLv3 only, without warranty.
