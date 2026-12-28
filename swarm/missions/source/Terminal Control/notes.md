# Terminal Control: map, factions and bases

Map: Ignus Archipelago (MapKey Path `Terrain_naval`). Positions below are global x, y, z in metres, from `Terminal Control.json`.

Factions: Boscali (BDF) and Primeva (PALA). Each starts with 2,000 funds, income 5, 8 starting warheads and 16 in reserve, and an AI aircraft limit of 4. The thresholds are nuclear escalation 257 and strategic 1,120. The player starts at rank 1.

The objective is Feldspar International Airport, which is neutral at the start, plus the smaller airstrips around it.

PALA (Primeva) holds the west of the map and BDF (Boscali) the east. Feldspar sits in the middle at about x = 2,200.

## Airbases at mission start

| owner | airbase | UniqueName | x | y | z |
|---|---|---|---|---|---|
| None | Feldspar International Airport | City Airport | 2206 | 8 | 4153 |
| BDF | Bridgehead Operations Base | Shorepoint_East | 18393 | 9 | 778 |
| BDF | Riven Beach | riven_beach_1 | 17063 | 6 | 8739 |
| BDF | Opal Airport | Island5 Airstrip | 42140 | 10 | -213 |
| BDF | Cliffline Airbase | NE Airbase | 69688 | 12 | 26057 |
| BDF | Ashwood Airbase | SE Airbase | 74648 | 0 | -28520 |
| BDF | Ashwood Auxiliary Airstrip | Island14 Airstrip | 55365 | 10 | -27038 |
| PALA | Camp Westpoint | Camp_Westpoint | -13590 | 7 | -912 |
| PALA | Southgate Plaza | Southgate_CBD | -13217 | 10 | -4234 |
| PALA | Hogshead Airbase | Island9 Airstrip | -13455 | 11 | 30503 |
| PALA | Bifurca Airport | Island7 Airstrip | -37930 | 15 | 11241 |
| PALA | West Coast Landing | WestCoastLanding | -39756 | 17 | -9769 |
| PALA | Broken Atoll Airbase | SW Airbase | -74592 | 12 | -28639 |
| PALA | Harmony Sands Airstrip | NW Airbase | -75862 | 14 | 33605 |

## Depots, factories and key targets

PALA (Primeva):
- Front-line depots by Camp Westpoint: pala_depot1 (-10738, z -128), pala_depot2 (-13580, -866), pala_depot3 (-11384, -949), plus depots at Southgate Plaza (-13550, -4158).
- West Coast Landing depots and the land factories pala_landfac5-9, around (-39900, -11600).
- North home base, around Harmony Sands: PALA_northFac1-6 factories and depots at (-76081, 35385) and (-74825, 32113).
- South home base, around Broken Atoll: PALA_southFac1-8 factories, depots at (-74792, -29797), the enrichment plant at (-75280, -30623).
- Camera start: (-38885, 56, 10201), near Bifurca.

BDF (Boscali):
- Front-line depots by Bridgehead Operations Base: bdf_depot1-3, around (18000-18500, 800-1170). Riven Beach depot (16938, 8673) and an ammo dump at (17127, 8620).
- Opal Airport island: bdf_landfac1-4 factories around (42400, 1400), depots bdf_depot_fac (42180, 1817) and bdf_depot_end (41687, -1130).
- North home base, around Cliffline: BDF_northFac1-10 factories around (69000, 26800), depots at (70315, 25905) and (68190, 25769).
- South home base, around Ashwood: BDF_southFac1-15 factories around (72600, -28500), the enrichment plant at (55014, -29349), depots at (75208, -26216), (74823, -27469) and (55766, -27260).
- Camera start: (42577, 43, 122), at Opal Airport.

Unowned: depots VehicleDepot1_Feldspar (3453, 4439) and VehicleDepot1_Feldspar_1 (2008, 3664) at Feldspar. One Primeva depot sits south of Feldspar at (1984, -6792).

## For a PALA vs Bloom version

BDF's eastern side, from Bridgehead out to the Opal, Cliffline and Ashwood bases, is the natural Bloom territory if PALA keeps the west. The two front-line clusters are 30 km apart, with Feldspar International between them.
