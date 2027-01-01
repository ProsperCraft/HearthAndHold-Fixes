# Village Economy and Farms

A server-side add-on for Hearth & Hold 0.11.2 and 0.11.3 on Vintage Story 1.22.8. [Download on ModDB](https://mods.vintagestory.at/hheconomy). Made 100% with AI.

## What changes for players

A village with 40 rusty gears can offer up to 8. With 14 left, it can spend 2. At 12 it keeps the rest. This reserve applies to quest rewards. Merchants and other expenses still use the village purse. A food, ore or timber offer asks for fewer supplies when the budget shrinks. A town without spending money stops making paid supply offers. Other quests can still give standing.

**Check the treasury before turning in an old quest.** A quote is a maximum. If other players have drawn from the same purse, the actual payment may be smaller or zero. Previously accepted deliveries still require their original quantities. The completed quest records the actual payment.

Roads must still reach footpath grade and the exporting village needs cargo and a crew. A standard six-timber shipment now earns 12 gears on safe arrival. The destination gets the same cargo. Deliveries, professions and harvests all contribute to recovery.

Village farms grow to two to three times their size, behind a normal fence with a level path two blocks wide all round it. Animals cannot step over the fence from higher ground that way. A farm only grows onto free, natural, unclaimed and fairly level land, and only while no player is standing there. Its gate stays where it was, under a small arch of fence. Farms without room keep their size and still get the path if it fits. The server log says what happened to each farm.

Every plot is watered like a good garden: one water block in the middle of each three by three tiles, so no crop is more than one step from water. Before, a field had a single channel, which left the outer rows slow, and house gardens had no water at all. Soil next to water stays 75% moist and grows at nearly full speed. Three steps away that drops to 58%, and without water a crop stops growing whenever the soil dries out. Fields, house gardens and the farm rooms of holds that already exist are changed over in place the first time their village is visited. Standing crops stay, except where the water goes. House gardens that players bought are left alone.

Holds in the mountains grow their food in a small room underground. They get a second farm room dug next to it, about one and a half times as large, with its own water and lanterns. It is only dug where a full block of natural rock is left all round, never into other rooms, caves, anything built or claimed land. Farmers look after both rooms like any field.

Every villager gets a place of their own. Hearth & Hold sends all guards of a post, everyone at the same hearth and anyone without a free chair to one and the same point, where they stand inside each other. Now the next one goes to a free spot nearby in the same room.

Gates of farms, animal pens and house gardens close by themselves, also when the last player leaves the village. An animal beside a gate does not hold it open, only one standing in the gateway. Fields and house gardens are weeded all year and protected from animals. House gardens are replanted.

Farmers no longer stand on one spot or stay home in winter. All through their working day, in every season, they walk the rows and check every tile: they pull weeds and dead crops, dig away soil, sand and loose stones lying on the rows, harvest what is ripe, till lost soil, refill the channel and plant empty tiles. They plant what will live through the coming weeks at the real temperatures of the place, so a warm village grows crops all year. With [Waywright](https://mods.vintagestory.at/waywright) installed, only the gate a villager walks through opens, and it shuts behind them.

## Installation

Back up the world before trying the add-on. Put `hheconomy_1.2.0.zip` in the server Mods folder alongside Hearth & Hold. The server creates `ModConfig/HHEconomy.json` on startup. Change the settings there and restart to reload them. Remove the ZIP and restart to disable the mod. Changes to crops, buildings, stocks and completed quests persist in the save. An enlarged farm stays on the ground, but without this add-on Hearth & Hold treats it as its original smaller size.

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
| FarmScale | 2.5 | Size a farm aims for, in crop tiles, compared with the original. Up to 3. Set 1 to leave farm sizes alone |
| FarmerRounds | true | Farmers check and tend the fields all day, in every season |
| SpreadVillagers | true | Give every villager a place of their own instead of stacking them |
| GardenWater | true | One water block in the middle of every three by three tiles of a plot. False keeps the original single channel for new farms, but does not change converted ones back |
| FarmPathWidth | 2 | Width of the level path round a farm. 0 to 4 |

Daily balances retain fractions. Only whole gears are spendable. The recovery income and emergency food are simulated. They never remove items from players or their chests.

## Farm boundaries

Maintenance follows completed farm, pen and house plans in loaded NPC settlements. Fences are only repaired round farms. It skips claimed positions and player towns. It can replace missing fences and clear tall grass, horsetail and dead crops at designated planting positions, including player changes there. Hearth & Hold also keeps its own spring and summer planting. Fields stay empty only when no crop would survive the cold. The animal protection covers the standard farmland feeding functions. Other mods can have their own crop damage logic.

For a smoke test on a disposable world, observe spring planting on overgrown farmland, an unattended open gate, a missing fence and a ripe autumn crop. Confirm that a nearby independent farm stays untouched. The included console tests exercise rules and real Hearth & Hold methods. World block interactions need a running server.
