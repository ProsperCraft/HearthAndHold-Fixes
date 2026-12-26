# Village Economy and Farms

A server-side add-on for Hearth & Hold 0.11.2 on Vintage Story 1.22.7–1.22.8. Made 100% with AI.

## What changes for players

A village with 40 rusty gears can offer up to 8. With 14 left, it can spend 2. At 12 it keeps the rest. This reserve applies to quest rewards. Merchants and other expenses still use the village purse. A food, ore or timber offer asks for fewer supplies when the budget shrinks. A town without spending money stops making paid supply offers. Other quests can still give standing.

**Check the treasury before turning in an old quest.** A quote is a maximum. If other players have drawn from the same purse, the actual payment may be smaller or zero. Previously accepted deliveries still require their original quantities. The completed quest records the actual payment.

Roads must still reach footpath grade and the exporting village needs cargo and a crew. A standard six-timber shipment now earns 12 gears on safe arrival. The destination gets the same cargo. Deliveries, professions and harvests all contribute to recovery.

## Installation

Back up the world before trying the add-on. Put `hheconomy_1.0.0.zip` in the server Mods folder alongside Hearth & Hold. The server creates `ModConfig/HHEconomy.json` on startup. Change the settings there and restart to reload them. Remove the ZIP and restart to disable the mod. Changes to crops, buildings, stocks and completed quests persist in the save.

To build, set the [dependency paths](../README.md#build-and-test) and run `./package-addons.sh` at the repository root. Install only the ZIP you want from `dist/`.

## Defaults

| Setting | Default | Effect |
| --- | ---: | --- |
| Reserve | 12 | Minimum balance protected from quests |
| MaxQuestShare | 0.20 | Maximum fraction of whole gears payable per quest |
| MaxQuestGears | 12 | Hard cap on a single payout |
| DailyIncomePerResident | 0.06 | Daily simulated local commerce per resident |
| DailyIncomePerWorker | 0.10 | Extra income per farmer, hunter, herder, smith, innkeeper or builder, scaled by cultivated land |
| MaxSavingsPerResident | 10 | Passive income stops at reserve plus this amount per resident |
| EmergencyFoodPerResident | 0.65 | Daily relief during severe rationing or hunger, capped at 75 food units in storage per resident |
| DeliveryMultiplier | 4 | Total settlement credit for food, ore and timber quests |
| CaravanChancePerGrade | 0.12 | Daily dispatch chance on eligible routes, multiplied by grade 1–3 |
| CaravanRevenueMultiplier | 1.75 | Multiplier on the exporter's native earnings, rounded to whole gears |
| ProsperityBonus | 0.15 | Scales field expansion within local land capacity and timber growth for well-fed wealthy towns |
| GrainPerHarvest | 1 | Simulated grain per mature farm crop removed by the autumn harvest |
| MaintainFarms | true | Master switch for all physical farm changes |
| RepairFences | true | Rebuild missing perimeter sections over packed dirt |
| RaiseExposedFences | true | Add a second wooden fence beside raised ground when the upper space is empty |
| ProtectCrops | true | Exclude serviced plot entities from the game's animal feeding routines |
| CloseGateAfterSeconds | 15 | Close unattended wooden gates after this delay, checked on village updates. Zero disables it |
| FertilityFloor | 50 | Minimum base fertility and available nutrients on serviced plots |

Daily balances retain fractions. Only whole gears are spendable. The recovery income and emergency food are simulated. They never remove items from players or their chests.

## Farm boundaries

Maintenance follows completed farm plans in loaded NPC settlements. It skips claimed positions and player towns. It can replace missing fences and clear tall grass, horsetail and dead crops at designated planting positions, including player changes there. Planting still uses the native farmers, seasons and crop choices. Winter fields can remain empty. The animal protection covers the standard farmland feeding functions. Other mods can have their own crop damage logic.

For a smoke test on a disposable world, observe spring planting on overgrown farmland, an unattended open gate, a missing fence and a ripe autumn crop. Confirm that a nearby independent farm stays untouched. The included console tests exercise rules and real Hearth & Hold methods. World block interactions need a running server.
