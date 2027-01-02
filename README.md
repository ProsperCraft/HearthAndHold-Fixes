# Hearth & Hold fixes and add-ons

ProsperCraft's eight fixes and four optional add-ons for [Hearth & Hold](https://mods.vintagestory.at/hearthhold) 0.11.2 and 0.11.3. Each folder builds independently. The separate [woodtyped decor fix](https://github.com/ProsperCraft/hh-woodtyped-decor-fix) covers wooden decorations.

**For the Vintage Story developers** — Anego Studios and the original game authors may [reuse any of our own code in the game](UPSTREAM-PERMISSION.md), including in commercial releases.

**For the Hearth & Hold author** — The links below go straight to the implementation. ProsperCraft gives the Hearth & Hold author permission to incorporate, adapt and distribute ProsperCraft's code here as part of Hearth & Hold. The [Window Fix MIT license](hh-window-fix/LICENSE) also applies to that project.

| Project | Side | Where to start |
| --- | --- | --- |
| [Village Parties 1.0.0](hh-party/) | Server and client | [Party commands](hh-party/PartySystem.cs) and [shared progress and payment](hh-party/Sharing.cs) |
| [Village Economy and Farms 1.2.0](hh-economy/) | Server | [Treasury, quest budgets and caravans](hh-economy/Economy.cs), [field maintenance](hh-economy/Farms.cs), [larger farms](hh-economy/Fields.cs), [watering](hh-economy/Watering.cs) and [farmers' rounds](hh-economy/Rounds.cs) |
| [Adult Villager Walk 1.0.0](hh-walk/) | Server | [Adult animation selection](hh-walk/WalkSystem.cs) |
| [Wall Fix 1.0.1](hh-wall-fix/) | Server | [Wall material rule](hh-wall-fix/src/WallRules.cs), [hold entrance](hh-wall-fix/src/HoldEntrance.cs) and [repairing what stands](hh-wall-fix/src/WallFixSystem.cs) |
| [Ice Fix 1.1.0](hh-ice-fix/) | Server | [Ground rule and digging out old towns](hh-ice-fix/src/IceFixSystem.cs), [what to dig](hh-ice-fix/src/Digger.cs) and [ice in the law](hh-ice-fix/src/IceLaw.cs) |
| [Window Fix 1.0.1](hh-window-fix/) | Server | [Pane orientation and repair rules](hh-window-fix/src/WindowRules.cs) |
| [Chat Text Fix 1.0.0](hh-help-fix/) | Server | [VTML escaping](hh-help-fix/src/VtmlEscape.cs) and [command handling](hh-help-fix/src/HHHelpFixSystem.cs) |
| [Town Charter Tooltip Fix 1.0.0](charter-tooltip/) | Client | [Description deduplication](charter-tooltip/CharterTooltip.cs) |
| [Rumour Hints 1.0.0](hh-rumour-hints/) | Server | [Hint wording and rules](hh-rumour-hints/src/HintRules.cs) and [dialogue hook](hh-rumour-hints/src/RumourHintsSystem.cs) |
| [Crypt Entrance Fix 1.1.0](hh-crypt-entrance/) | Server | [Buried flag correction and repair pass](hh-crypt-entrance/src/CryptEntranceSystem.cs) and [what a standing crypt is missing](hh-crypt-entrance/src/CryptRepair.cs) |
| [Village Protection 1.0.0](hh-village-protection/) | Server | [What belongs to a village](hh-village-protection/VillageProperty.cs), [access and explosion hooks](hh-village-protection/Protection.cs) and [copper anvils](hh-village-protection/Anvils.cs) |
| [Village Quest Markers 1.2.0](prosperquestmarkers/) | Server and client | [Quest rules](prosperquestmarkers/MarkerRules.cs), [available quests](prosperquestmarkers/QuestOffers.cs), [networking](prosperquestmarkers/QuestMarkersSystem.cs) [overhead renderer](prosperquestmarkers/QuestMarkerRenderer.cs) and [map layer](prosperquestmarkers/QuestMarkerMapLayer.cs) |

## Integration notes

### Window orientation

In the window branch of `BlockPalette.Patterns`, use a pane ending in `-ns` for an east–west wall and `-ew` for a north–south wall. The wall axis and the game's pane suffix run perpendicular to each other. Apply this mapping once. Disable the [standalone patch](https://mods.vintagestory.at/hhwindowfix) when testing a native fix or the postfix can swap the suffix back.

**Existing saves** — Version 1.0.0 never repaired existing windows, because it looked for the villages before it could find them. Use 1.0.1 or later. The [repair pass](hh-window-fix/src/WindowFixSystem.cs) is separate from new placement. Back up a world before testing it. It checks leaded panes within 20 blocks on each horizontal axis and from 6 below to 24 above a completed building's anchor. It skips ambiguous layouts. Player-built panes can be affected and building areas can overlap. The save records each building as checked even if its repair throws an exception.

### Peat brick walls

`BlockPalette.WallPatterns` answers wall material `peatbrick` with `peatbrick`, then `cob-none`. The game's `peatbrick` is one loose brick, but it is registered as a block, so the first pattern always resolves and the wall is built from floating bricks. Only the `tundraherders` culture lists this material.

To integrate it, drop `peatbrick` from that pattern list, or take it out of `wallMaterials` in `tundraherders.json`. Saved buildings keep the material name in their style, so the pattern list also covers houses that are rebuilt. The [standalone fix](https://mods.vintagestory.at/hhwallfix) also closes standing walls once per building, when all of its wall cells are loaded: it plans the building again and replaces `game:peatbrick` only where the plan has a wall of that material.

### Hold entrances too low to walk through

`HoldGenerator.Generate` cuts three open cells above every step of the entrance stairs, then builds the gatehouse over them. Its back wall at (-1..1, z -2) starts at y 1, which is the third open cell above the second step (y -2). Only two cells stay open there, so a player 1.85 blocks high cannot pass upright in either direction. Every `hold` has it.

To integrate it, start the wall cells (-1, -2), (0, -2) and (1, -2) at y 2 instead of y 1. The standalone fix turns these three cells of the plan into air, and takes the blocks out of standing holds once, only where the planned wall block (or its aged form) still stands.

### Towns under glacier ice

`NaturalBlocks.IsGround` accepts soil, gravel, sand, stone and ore, but not the material `Ice`. On a glacier `WorldTerrain.Column` therefore passes through `glacierice` until it meets a gravel layer or rock, and the whole town is placed there, under the ice. `PathPlan` then clears exactly one block above each path, so the paths become tunnels nobody can walk through.

To integrate it, let `IsGround` accept `glacierice` and `packedglacierice`. Lake ice must stay excluded, because there is water below it. The standalone fix also digs out standing towns once per building: it opens the ice over the paths and in front of every `Door` marker, then cuts a stairway where no walkable way up exists.

`DialogueServer.BrokeBlock` reports vandalism for any block broken inside a building's bounds except crops and farmland, so digging a villager out of the ice made the player wanted. Since 1.1.0 blocks of material `Ice` or `Snow` are left out. To integrate it, add that test next to the `crop-` and `farmland` ones. `/hhpardon <player>` (privilege `controlserver`) sets a player's open and fled crimes to `Pardoned`.

### Chat text

Raw placeholders such as `<player>` in command help can be read as VTML tags. Escape literal brackets in descriptions, examples and replies while preserving intentional markup. The tests run English command translations from the extracted mod through the game's VTML parser and exercise a command handler.

### Town Charter

The game supplies the standard item description and the charter adds a formatted copy. Use a separate translation key for the formatted text and remove the automatic description entry if the charter supplies the whole description. Keep the configured spacing and check both default and custom values. The standalone client patch runs only on 0.11.2.

### Rumour hints

The `rumour-ask` branch of `DialogueEngine.Choose` rotates three stock lines. One says "the ground falls away near it", but nothing checks the terrain. None gives the distance, and "within 20 blocks" does not say it is measured from the map mark.

The fix replaces that line with a fact about the real place: distance and direction from the villager, height compared with the village, which ruins stand there, or the nearest other village. Each villager asked gives the next fact, and every hint explains the map mark. Facts that are not on record are left out, and the stock line stays if anything unexpected happens. Quest progress, rewards and the narrowing circle are unchanged. The wording is in [en.json](hh-rumour-hints/assets/hhrumourhints/lang/en.json), under its own `hhrumourhints` domain.

To integrate it, build the line from `Quest.Points` and the matching `GeneratedSite` instead of `dlg-rumour-clue-0` to `-2`.

### Crypt entrances

`PlacedBuilding.Plan` treats a crypt as buried when `Beds > 0`. `SiteSystem.Plan` sets `Beds = 1` for the share in `BuriedCryptChance` (20% by default) but leaves the others at the property's default of 2, so every crypt is built without a stairway to the surface.

To integrate it, set `Beds = 0` when a `dungeon-crypt` is created in `SiteSystem.Plan`, before the buried roll. Leave `mega` alone, because it uses `Beds` as extra depth. Do not change the default or the `Beds > 0` test: saved crypts are planned again from their stored value, and their layout would no longer match what was built. Since 1.1.0 the [standalone fix](https://mods.vintagestory.at/hhcryptentrance) also opens crypts that already stand: it plans the crypt sealed and open from the same seed, lines both up by their `Entrance` marker, builds only the cells that differ, and then stores `Beds = 0`. Crypts with `Beds = 1` stay buried.

**Reef inside crypts** — `UndergroundClear` can only look at land that exists. A crypt planned next to land that is generated later can end up in a reef, and `NaturalBlocks` does not list `reefblock-` and `reefstructure-`, so `TrySet` leaves the reef standing in walls and rooms. To integrate it, add both prefixes to `NaturalPrefixes`. When clearing reef, empty the fluid layer too: most reef blocks hold water.

### Village Quest Markers

The [add-on](https://mods.vintagestory.at/prosperquestmarkers) shows each player who has a quest for them. The server sends personal markers within 128 blocks. The client draws a yellow exclamation mark for a quest you can take, a silver question mark while it is open, and a yellow question mark for hand-ins and for the next person to question in an investigation: over villagers in sight within 48 blocks, and on the minimap and world map within 128 blocks. Point at one on the map to see whose quest it is, or turn off the "Quest markers" tab there. Use `.hhmarkers off` or `.hhmarkers on`. Keep the selection order aligned with village dialogue when a villager has several quests. `QuestOffers` calls `QuestBoard.Offer` with the facts `DialogueServer` builds for a conversation, for a few milliseconds a second at most, and keeps each answer for 15 seconds. It must not change the quest state: `Law.QuarantineLeft` records a first visit, so it runs on a copy.

## Build and test

Use the .NET 10 SDK, a Vintage Story installation (tested with 1.22.8) and an extracted copy of Hearth & Hold 0.11.2 or 0.11.3. Keep these dependencies outside the checkout. The game directory must contain VintagestoryAPI.dll, Lib and Mods. The mod directory must contain HearthAndHold.dll, HearthAndHold.Core.dll and assets.

From the repository root in Bash, set both paths to absolute directories on your machine.

```bash
export VINTAGE_STORY="/path/to/vintagestory"
export HH_DIR="/path/to/extracted/hearthandhold"
./verify.sh
```

To check just one project, use its directory and project name.

```bash
dotnet build hh-window-fix/HHWindowFix.csproj -c Release
dotnet run --project hh-window-fix/tests/Tests.csproj -c Release
```

Build output goes under each project's `bin/Release/net10.0/`. For a local test ZIP put only the project's own DLL and modinfo.json at the archive root. Include the MIT notice for Window Fix and the assets folder for Rumour Hints. Keep game and dependency DLLs out of the ZIP.

The console tests do not verify live multiplayer, rendering or changes to an existing world. Check those in game on a disposable save.

**Disclosure** — ProsperCraft's fixes and add-ons were made 100% with AI. This is an unofficial collection.
