# ProsperCraft Village Parties

![Three companions planning a quest](party.png)

Take one Hearth & Hold quest together. Up to eight party members can help with objectives, deliver supplies and split the village's actual payment. Made 100% with AI.

## Play together

1. Type `/party invite NAME`. The invited player has 60 seconds to type `/party accept` or `/party decline`. Only the leader invites.
2. Check `/party list` and `/party quests`. The original player owns the quest and handles its dialogue and turn-in. You do not need eight copies of the quest.
3. Stay alive in the same dimension within 64 blocks of the owner to share predator, monster and raider kills, patrol stops and rumour destinations. The normal quest area and objective rules still apply. Personal choices, crimes, clue conversations and escort dialogue remain individual.
4. For a delivery, stand within 8 blocks of the owner with matching supplies selected in your survival hotbar. Type `/party give NAME 5` to transfer up to five items directly into their inventory. This is a gift. The owner hands in the full amount through normal dialogue.
5. At turn-in, living members within 64 blocks share the payment, including companions. A reward of 8 gears for three members pays 3, 3 and 2, starting with the owner. Each eligible member gains the quest's village standing up to the usual cap. A small reward can give some members zero gears. Criminal restitution is excluded.

Your HUD shows teammates' health and distance. A cyan exclamation mark identifies a nearby villager connected to another member's quest. Green indicates a possible hand-in for that member. Use `.partyhud` to toggle both. Personal question marks from Village Quest Markers work separately.

Use `/party kick NAME` or `/party leave`. Disconnecting leaves the party. Leadership passes to a remaining human. Parties are temporary and do not persist across restarts. On servers using ProsperSara, the configured owner can invite an online companion by name for automatic acceptance. This does not issue movement or combat orders.

## Installation and testing

Install the ZIP on the server and clients with Hearth & Hold **0.11.2** and Vintage Story 1.22.7 or 1.22.8. No additional party, economy, companion or marker mod is required. The quest hooks target this specific Hearth & Hold version. The server command requires chat privileges. Avoid other mods that register `/party`.

Set the [dependency paths](../README.md#build-and-test) and run `./package.sh` in this directory. The console suite checks invitations, membership, leadership, payment conservation, native quest progress and packet serialization. The 1.0.0 build has been tested on a local dedicated server with Village Economy and Farms and Village Quest Markers. Multiplayer visuals, real companion invitations and in-world item and reward transfers still need a multiplayer playtest.

[Permission for Vintage Story developers](../UPSTREAM-PERMISSION.md)
