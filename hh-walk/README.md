# Adult Villager Walk

Server-only add-on for Hearth & Hold 0.11.2 and 0.11.3 on Vintage Story 1.22.7–1.22.8. Made 100% with AI.

With Racial Equality enabled, the adult routine task selects `idle1` while navigating. The existing race models supply a `walk` clip. This mod gives the routine constructor a copy of its settings with that clip selected. Children's routines, vanilla adult models, custom animation choices, movement speed and pathfinding stay unchanged. Combat and fleeing use separate tasks.

For an upstream fix, change the animation on the `hhroutine` task in `villagerrace.json`. The patch already skips routines whose animation has changed.

Build with `./package-addons.sh` after setting the [two dependency paths](../README.md#build-and-test). Install only `dist/hhwalk_1.0.0.zip` in the server Mods folder. To check it in game, watch a newly loaded adult leave home, walk to work and stop for dialogue. Compare a child following its routine. Remove the ZIP and restart to revert.
