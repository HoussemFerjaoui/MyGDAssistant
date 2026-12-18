<p align="center"><img src="media/compass.png" width="88" alt=""></p>

# MyGDAssistant

Find your next boss, hear that rare drop and get back to a favorite farming spot. A Windows companion for **Grim Dawn single-player**.

[User guide](docs/user-guide.md) · [Build from source](docs/developer-guide.md) · [Privacy and safety](SECURITY.md) · [GPL-3.0-only](LICENSE)

![Live Nearby showing ranked monsters, distance and state](media/nearby.png)

- **Live radar** puts pink diamonds on living bosses and aqua diamonds on Heroes. Press **M** to see their positions. The minimap also points toward distant sightings.
- **Loot Alarm** watches for the gear you choose and highlights matching drops.
- **Navigation** tracks objectives, landmarks and saved positions.
- **Item Catalog** uses your installed game and expansions. Character tools and a local MCP server are optional.

<details>
<summary>See the radar controls</summary>

![In-game radar settings, filters and full-map options](media/radar.png)

</details>

*Both previews use the desktop interface with fictional sample data. Live range depends on what the game has loaded.*

## Start playing

1. Back up your saves. For live radar use **Grim Dawn 1.3.1.2 x64** on Windows and the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) for x64.
2. Extract the **entire** Windows ZIP into a fresh folder. Load a single-player character, run `MyGDAssistant.exe` and let the local catalog finish indexing.
3. Check **Compatibility**, then **Connect to Game**. In **Navigation → In-Game Radar**, tick **Live monsters** and enable the radar. Start at 100 units.

The unsigned app loads a native DLL into Grim Dawn when you connect. Character changes can persist when the game saves. Try editing on a disposable character first. See the [safety notes](SECURITY.md) before enabling MCP or sharing logs.

## Build

Use the .NET 8 SDK and Visual Studio with Desktop development with C++, Windows SDK, CMake and Ninja. Run `./scripts/build.ps1 -SkipTests` in PowerShell on Windows to create the x64 and matching source ZIPs. See the [developer guide](docs/developer-guide.md) for tests.

## Credits

Unofficial and unaffiliated with Crate Entertainment. No game files are included. See [third-party notices](THIRD-PARTY-NOTICES.md).

[GDCompanion](https://github.com/BunniBranch/GDCompanion) by BunniBranch and contributors was the inspiration and code base for this fork. [Changes dated 18 December 2026](COPYRIGHT.md) are distributed under GPLv3 only, without warranty.
