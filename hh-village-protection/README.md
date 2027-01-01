# Village Protection

A server-side add-on for Hearth & Hold 0.11.2 and 0.11.3 on Vintage Story 1.22.8. [Download on ModDB](https://mods.vintagestory.at/hhvillageprotection). Players do not need to install it. Made 100% with AI.

## What changes for players

While anyone still lives in a village, players cannot take what belongs to it:

- Chests, crates, vessels, shelves, tool racks and other containers stay shut.
- Walls, roads, fences, lamps, furniture and everything else the village placed cannot be broken or picked up.
- Crops and farmland are safe, in fields and in house gardens.
- Explosions spare village blocks. They still hurt, and still break everything else.

The refusal names the village, as with a land claim: "It belongs to Elmfield". It makes no difference whether a villager is watching. A land claim placed over a village does not open it.

Doors, gates, beds, hearths, forges, anvils and querns can be used as before. Anything a player put down inside a village stays that player's. A house a player bought and a town a player founded are not protected. Players in creative mode are not held back.

Protection ends when the last resident is dead or gone, and comes back if new people settle there.

**Copper anvils** — Village smithies are built with a copper anvil instead of an iron one. Iron anvils that villages already placed are swapped once, the first time the area is loaded. An anvil with work on it is swapped when the work is finished. Anvils that players own are not touched.

## Limits

Animals in village pens are not protected. Natural ground around and under the buildings can be dug.

## Installation

Back up the world first. Put the ZIP in the server Mods folder alongside Hearth & Hold. The server creates `ModConfig/HHVillageProtection.json` on startup. Set `ProtectVillages` or `CopperAnvils` to `false` there to turn off one half, and restart. Remove the ZIP and restart to disable the mod. Swapped anvils stay copper.

## How it works

No land claims are made. Hearth & Hold and other mods read claims as land to stay off, so real ones would stop building and farming and could shut villagers out of their own doors. Instead, a postfix on the game's `WorldMap.GetBlockingLandClaimant` answers for blocks that match the plan of a building in an inhabited village. Every access check of the game, and of mods that use the claims API, ends there. See [VillageProperty.cs](VillageProperty.cs).

To integrate it, ask the same question from the public `OnTestBlockAccess` event, and list `anvil-copper` first in `BlockPalette.DecorPatterns`.

To build, set the [dependency paths](../README.md#build-and-test) and run `./verify.sh` at the repository root.
