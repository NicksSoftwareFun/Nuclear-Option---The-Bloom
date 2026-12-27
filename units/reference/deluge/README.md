# Deluge (stock mission) and the Inverno dam flood

## The mission
- Name: "17. Deluge". It is a built-in mission with no author field. The game keeps it as a TextAsset inside `NuclearOption_Data/resources.assets`.
- I extracted it with `cold-front-reference/extract_missions.py`. It is byte-identical to the 0.35.2 copy in `cold-front-reference/builtin_missions`.
- Map: MapKey `{"Type": "GameWorldPrefab", "Path": "Inland"}`, which is Inverno Highlands.
- Files here: `Deluge.json` is the mission; `Deluge_logic_outline.txt` is the objective and outcome graph from `dump_logic.py`.
- Story: PALA destroys Baftan Dam. You fly a C-75 Mercator (CargoJet1) and evacuate 16 soldiers near the dam, then 26 more 11 km downriver.
- The dam is the map unit `<MAP_UNIT>++dam1` (type `Dam1`, unit name "Baftan Dam", Boscali). The mission lists it at globalPosition 0,0,0 because it is a map unit.
- Its real position in the scene is (-24204.9, 246.6, -7290.4), and the ground under the river just below it is about 130-135 m.
- Timeline:
  - At 46 s, 2 PALA FastBomber1 spawn (`WaitSecondsBombers`).
  - At 95 s, 2 `bomb_penetrator1` spawn as a backup (`WaitSecondsBackupbomb`). Destroying the dam stops this.
  - `DestroyDam` (target dam1) shows "The dam is breached!" and starts the flood timers.
  - The flood timers are the mission's own defeat timers, separate from the water: group 1 fails 79 s after the breach ("running out of time" at 57 s), and group 2 fails at 262 s.

## How the flood works (from game 0.35)
Sources: `Dam.cs` and `WaterBlock.cs` (decompiled, `PB22_035/game035_src`) and the AssetRipper export scene `Terrain/Terrain_inland/Terrain_inland_additive.unity`. `dam_dump.py` re-creates all files from the export.

- The `Dam` component sits on `Terrain_inland1/Dam1_sequence`. Its `unit` is `Terrain_inland1/Dam1 (1)`, which has MapUniqueName `<MAP_UNIT>++dam1`.
- Everything starts when that unit dies (`onDisableUnit`). The animation runs in FixedUpdate. Keyframe `Duration` is in seconds.
- floodTime is 1000 s. It only drives the `floodWater` shader `_Progression` from 0 to 1.
- Debris: 20 dam-debris rigidbodies are pushed away from `forceTransform` (-24047, 209, -7437). Settings: maxForce 9, referenceDist 400, onset 15 s, rolloff 15 s.
- A WaterBlock is a unit cube in its own transform space: size = lossyScale, top surface = local y +0.5.
- While a block animates, `FloodCheckLoop` runs every 2 s and kills units it covers. A unit dies when it is under by at least min(unit height, floodKillDepth = 10 m). The loop kills at most 5 units per frame.
- Ships, GroundVehicles, Missiles and Observers are skipped by the flood kill check. Only units like buildings, infantry and aircraft are flood-killed. Ground vehicles react to water through their own code.
- When a block stops animating, its flood check stops.

### Block 1: `damFloodPivot/damFloodVolume` (animatedTransforms[0])
- Animates position and scale. reportKills is 0, so kills don't go to the kill feed.
- Pivot at (-23133, 176, -6858), rotated about -33.8° around Y and tilted 0.2-0.3°.
- The block grows from the dam down the valley:
  - Width: 7055.7 m.
  - Height: 600 m. The top is about 176 m at the dam end and slopes to 0.6 m at full length.
  - Length: 5,400 m at 100 s, 9,500 m at 200 s, 11,500 at 300, 15,000 at 400, 17,600 at 500, 19,200 at 600, 21,200 at 700, 23,000 at 800, 26,000 at 900 and 29,000 m at 1000 s.
- The front edge therefore moves at about 54 m/s for the first 100 s, then 20-40 m/s.
- The world corners of the top face at every keyframe are in `dam_flood_setup.txt`.

### Block 2: `ReservoirPivot/waterblock_reservoir` (animatedTransforms[1])
- The lake behind the dam: 13,626 × 500 × 20,531 m, with its top at 268.2 m.
- After the breach it tilts by 0.16° around X over 1800 s. The dam end drops to about 205-224 m, so the lake drains toward the dam.

### Block 3: `rotate180/terrain_inland1_damFlood/waterBlock_floodFront` (floodAnimators[0])
- This is the visible flood wave. reportKills is 1, so it shows kills in the kill feed.
- It is 3000 × 50 × 3000 m, carried by an Animator (`Dam1_flood.controller`).
- The clip `terrain_inland1_floodFront|Plane.48674Action` runs 1039 s, sampled at 1 key per second. It moves and turns the Animator transform down the river.
- The Animator has ApplyRootMotion on, and the saved start pose is 100 m above the clip's start. I computed the track as clip motion from the saved pose. If the game used the raw clip values instead, every water height would be 100 m lower.
- `flood_front_track_vs_ground.csv` gives every 20 s: block center, water top, ground at the center and the depth there, ground range inside the block, and the share of the block area under ≥10 m of water. Ground heights come from `cold-front-reference/inland_terrain.npz`.
- Track summary:

| Time | Center (x, z) | Water top |
|---|---|---|
| 0 s | (-23135, -8299) | 154 m |
| 100 s | (-27320, -4675) | 136 m |
| 200 s | (-30144, -1522) | 117 m |
| 300 s | (-29707, 1991) | 105 m |
| 400 s | (-29278, 5185) | 91 m |
| 500 s | (-29628, 8566) | 78 m |
| 600 s | (-32290, 9236) | 68 m |
| 700 s | (-34930, 9713) | 60 m |
| 800 s | (-36792, 11266) | 49 m |
| 900 s | (-38846, 12462) | 39 m |
| 1000 s | (-40584, 14034) | 18 m |

- Along the river bed the water usually stands 10-35 m deep at the block center.

## Files
- `dam_flood_setup.txt`: a readable dump of everything above.
- `dam_flood_setup.json`: the same data, including all keyframes, raw clip keys and per-keyframe world boxes.
- `flood_front_track_vs_ground.csv`: the flood-front track against ground height.
- `dam_dump.py`: the script that makes the dump. Usage: `python dam_dump.py <ExportedProject/Assets> out.txt out.json`.

## Valley ground and roads (added)
- `inverno_valley_terrain_crop.npz` (3.4 MB) is cut from `cold-front-reference/inland_terrain.npz` (295 MB). It keeps every triangle with at least one vertex inside x -45000..-20000, z -12000..18000.
- It holds no height grid. It is a triangle list in world (mission) coordinates:
  - `ground`: float32 (355250, 3, 3), meaning triangle, vertex, then (x, y, z).
  - `solid`: float32 (7735, 3, 3), buildings and bridges, in the same layout.
- Element [i, v] is world x, height y and world z directly. Ground y runs from -100 to 2406 m in the crop, and the median triangle edge is 66 m.
- To get a height: `from terrain import Terrain; T = Terrain('inverno_valley_terrain_crop.npz'); T.h(x, z)` returns the ground height at world x, z, or None outside the crop. `T.solid(x, z)` returns the top of a building or bridge.
- `inverno_valley_roads.csv`: the 43 roads (2867 points) of `cold-front-reference/tables/Inland_roads.csv` that touch the same box. Columns: road, bridge, length_m, point, x, y, z, all in world coordinates.
- I have no river data for this map. The river follows the flood-front track and the valley floor.
