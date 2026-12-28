# Inverno mining pits: candidate main-hive positions

Map: Inverno Highlands (MapKey Path `Inland`). Positions are global x, y, z in metres. Heights come from the terrain mesh in cold-front-reference (inland_terrain.npz, read with terrain.py).

None of the mission's units, buildings or scenery, or the map unit table, is named mine, mining, quarry or pit. The one mining name on the map is the airbase "Red Belt Opencut, K4" ("opencut" is another word for an open-pit mine), plus the nearby "Red Belt Airstrip". I searched the terrain around it for a pit shape.

## Candidates

| # | x | y (floor) | z | based on |
|---|---|---|---|---|
| 1 (best) | -36300 | 706 | -28750 | A flat pit floor 1.8 km south-east of the Red Belt Opencut airbase. The ground rises from 706 m on the floor to 900-1040 m within 250-800 m on most sides, about 200-330 m of wall. One side stays at floor height out to 1.2 km, probably the haul road or pit mouth. It's the deepest local hollow in an 8 x 8 km search around the airbase. |
| 2 | -37327 | 895 | -27197 | The "Red Belt Opencut, K4" airbase centre (UniqueName "Red Belt Opencut, K4", Primeva at the start). It's a flat pad on the pit rim; the floor of candidate 1 is 190 m below it. Use this if the hive should sit on the rim, with the pit as a feature next to it. |
| 3 | -38500 | 522 | -23700 | A second flat, enclosed bowl 3.5 km north of the airbase, with its floor at 522 m and the rim at about 860 m 1.8 km out. It's very flat (slope about 1°), so it may be water or a valley floor rather than a pit. I haven't checked it in game. |

Red Belt Airstrip (Airbase3, Primeva at the start) is at (-29634, 1355, -27806), 7 km east of the opencut.

## What's around candidate 1 in Cold Front

Primeva owns the area at the start. Within 2.5 km of candidate 1 there's a VehicleDepot1, an ammo dump, a fuel tank, two helipads, an MG emplacement, and a mixed group of Linebreaker SAM/APC/IFV, MBT1, SPAAG1/2, RadarSAM1 and trucks.

## Still to check

These positions come from the terrain mesh only. Look at candidate 1 in game or in the editor before placing the hive. Check that the floor is clear of buildings and that ground units can drive out of the pit mouth.
