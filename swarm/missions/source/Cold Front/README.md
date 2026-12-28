# Cold Front (built-in mission source)

- `Cold Front.json` is the game's built-in Cold Front mission. It is the decoded copy from X:\Nuclear Option Mods\cold-front-reference\builtin_missions, taken from the game's `NuclearOption_Data/resources.assets` with `../extract_missions.py` on 2026-12-20. On 2026-12-28 I re-extracted it from the installed game (0.35.4) and it was byte-identical.
- MapKey is `{"Type": "GameWorldPrefab", "Path": "Inland"}`, the Inverno Highlands.
- The built-in missions have no meta.json. A mission placed in the user Missions folder needs its own folder with the mission JSON and a meta.json, like the other missions in swarm/missions.
- Map tables for Inverno (airbases, map units, roads) are in ../tables/Inland_*.csv.
- See mining_pits.md for the candidate main-hive positions.
