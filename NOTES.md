# Козацька Усівка: Unity port

Unity 6000.6.12f1, URP. To play, run `Build/Sloboda.exe`. To edit, open `Assets/Scenes/Sloboda.unity`.

**Don't hand-edit the scene or `Assets/Generated`.** Both are rebuilt from code by `Tools > Sloboda > Rebuild All`, which overwrites them. Change the code instead.

## Where things are

| Folder | Contents |
|---|---|
| `Assets/Scripts/Core` | Game rules: items, prices, quests, crops, fishing, combat. No Unity code, so easy to test |
| `Assets/Scripts/Game` | What you see and control: player, people, animals, weather, HUD, sound |
| `Assets/Scripts/Editor` | Builds the world. `WorldBuilder.cs` places things; `Buildings`, `Props`, `Figures`, `ItemModels` model them |
| `Assets/Scripts/Game/Land.cs` | Shape of the land, roads, river |

Balance: prices in `Core/Items.cs`, recipes in `Core/Recipes.cs`, quests in `Core/Quests.cs`, enemies in `Core/Wild.cs`.

## Commands (Git Bash, with the Unity editor closed)

    bash scripts/run.sh WorldBuilder.RebuildAndBuild world   # regenerate everything and build, about 4.5 min
    bash scripts/run.sh WorldBuilder.BuildPlayer build       # build only
    bash scripts/test.sh EditMode                            # rules
    bash scripts/test.sh PlayMode                            # plays the real scene
    bash scripts/shots.sh                                    # screenshots and frame rates into Screenshots/auto
    bash scripts/shots.sh winter,ui_Trade                    # only some of them

## Sounds

`python scripts/make_sounds.py` (needs `pip install numpy scipy av`) makes `Assets/Audio` from the recordings in `SoundSources`. Files named `x_0`, `x_1`... are takes of one sound, and the game never plays the same take twice in a row. After adding or renaming a file, run Rebuild All.

## Controls

WASD, Shift run, Space jump, E use, left click attack or eat, wheel hotbar slot, F fish, Tab inventory, K craft, Esc menu, F11 fullscreen. Y skips a season and T skips an hour, as in the original.

## Deliberate differences from the original rules

- Ammo can no longer be bought in packs and resold for a profit.
- Candles and millet are obtainable, so the candle quest and kulesh are possible. Buying pears counts for the winter shepherd quest.
- Everything put in the granary can be taken out again.
- Every skill gains XP and has an effect. Trading changes prices 2% a level, up to 20%.
- Bandits drop iron scrap and the smith may stock it.
- Тарас and Ярина give quests; at their stalls [3] opens trading.
- A bed sleeps until 06:30. A feeder empties after one game day.

There is no save/load.

## Gotchas

- `SwingDoor` and other doorways need about 2.5 m of headroom or the player's capsule catches on the lintel.
- A single NaN pixel blooms into a big white flash. `SlobodaLit` guards against it and the camera has Stop NaNs on.
