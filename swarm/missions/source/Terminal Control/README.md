# Terminal Control (built-in mission source)

- `Terminal Control.json`, `Terminal Control Co-op as BDF.json` and `Terminal Control Co-op as PALA.json` are the game's built-in Terminal Control missions.
- They were taken from the game's `NuclearOption_Data/resources.assets` with `../extract_missions.py` (the same script cold-front-reference used). The first extraction was on 2026-12-20. On 2026-12-28 I re-extracted from the installed game (0.35.4) and the three files were byte-identical.
- MapKey is `{"Type": "GameWorldPrefab", "Path": "Terrain_naval"}`, the Ignus Archipelago.
- The built-in missions have no meta.json. A mission placed in the user Missions folder needs its own folder with the mission JSON and a meta.json, like the other missions in swarm/missions.
- Map tables for Ignus (airbases, map units, roads) are in ../tables/Ignus_*.csv.
- See notes.md for factions, airbases and base positions.
