# The Bloom

A PvE mod for Nuclear Option. Seabed mining has woken an alien swarm from the deep, and it is coming ashore. The Bloom grows hives, spreads creep across the land, and sends waves of tens of thousands of creatures at the defenders, backed by turrets, heavy beasts, flying Skate flocks and bombers.

Please report problems in the Issues tab.

## What is in it

- Swarm waves that grow over time, with tens of thousands of creatures on the map at once.
- Hives, creep that spreads and withers, and Bloom structures, ground units, sea units and flyers.
- Guided weapons, lasers and turrets aim at individual creatures in a swarm.
- Swarms show on the cockpit HUD as outlines around the ground they cover.
- A personal Bloom kill counter.
- A Bloom menu (Shift+F7) with settings and a hive rock drop.
- Works alongside the Aircraft Survivability and Gunnery AI Improvements mod.

## Missions

All missions start with [BLOOM] so they sit together in the mission list.

- [BLOOM] Escalation - Heartland: the BDF holds the north of Heartland while the Bloom spreads from five hives in the south. An offshore hive appears after wave 3, and destroying it wins the mission.
- [BLOOM] Escalation - Heartland Hard Mode: the same at night, opening on wave 3. The waves never end.
- [BLOOM] From Bad to Worse: PALA against the Bloom on the Terminal Control map. The weather turns stormy as the waves grow.
- [BLOOM] Inverno Mining Pit Containment: the main hive sits in the Inverno mining pits.
- [BLOOM] HE Gun Pod Test

## Install

Made for Nuclear Option 0.35.2.

1. Install BepInEx 5 for Nuclear Option.
2. Install Blueprinter: https://github.com/nikkorap/NOBlueprinter-Releases
3. Put TheBloom.dll from the release into `Nuclear Option\BepInEx\plugins`.
4. If you ran an earlier test copy, remove TheBloomSwarm.dll and TheBloom.nobp.

The mod is one DLL. Blueprinter loads the models, units and missions from inside it.

## Performance

The swarm is built to run very large numbers, but the frame rate still depends on your CPU. If frames drop too far, the mod quietly removes the furthest creatures that are out of sight. Settings are in `BepInEx\config` after the first run.

## Source

- `swarm/plugin`: the swarm plugin source.
- `swarm/missions`: mission generators and mission files.
