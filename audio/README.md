# Bloom sounds

All Bloom sounds are generated from code in `tools/` (voice and throat models, bubble physics, filtered noise). No recorded or game audio is used.

## Files

- `BloomSounds.bin`: every clip, 32 kHz mono, IMA ADPCM (3.9 MB). Built by `tools/pack.py`.
- `BloomAudio.cs`: loads the bank from the DLL, decodes a clip the first time it is used, plays one-shots from a pool of 28 voices and loops on units. Everything goes through the game's effects mixer, so the game's volume settings apply.
- `AudioHooks.cs`: all Harmony hooks and the per-unit sound table.

## Adding it to TheBloom.dll

Add these lines to `units/plugin/TheBloom.csproj`:

```xml
<Compile Include="..\..\audio\*.cs" />
<EmbeddedResource Include="..\..\audio\BloomSounds.bin"><LogicalName>TheBloom.Audio.BloomSounds.bin</LogicalName></EmbeddedResource>
```

Without the bank the DLL still runs and logs "Bloom sounds: bank not found in the DLL".

## What plays when

| Event | Hook | Sound |
|---|---|---|
| Unit appears | `Unit.InitializeUnit` | building loops, missile Skate and hive rock flight loops; guns get their new fire sounds |
| Idle | per-unit timer | idle calls, footsteps by distance walked |
| New target | `Turret.SetTarget` | alert after 10 s without a target, otherwise sometimes a charge call |
| Melee charge | `Melee.Go(Charge)` | charge roar |
| Bite or ram lands | `Melee.Hit`, `Melee.Stomp` | bite, heavy thud |
| Damage | `UnitPart.InvokeDamage` (runs on every client) | pain, or building hit |
| Death | `Unit.UnitDisabled` | death and splat; loops fade out |
| Arrival | `Emerge.Begin` | burrow, spawn burp, egg heartbeat then egg burst |
| Building falls | `Crumble.Start` | crumble |
| Rubble, puffs, shots landing | `Gore.Rockdust`, `Gore.Poof`, `Gore.Splat` | rubble, puff, acid hit (rate limited) |
| Swarm | `TheBloom.Swarm.SwarmEvents` (found by name until the merge) | pack crowd and footstep loops on the 4 nearest packs, flock wings on the 3 nearest flocks, nearest deaths only, pack charge, burrow, Skate dives and splats |

The missile Skate warning uses the game's IR missile alarm (`SkateAlarmPatch` in MissileSkate.cs).

## Rebuilding the sounds

```
cd tools
python bank_creatures.py ../wav
python bank_world.py ../wav
python pack.py ../wav ../BloomSounds.bin 32000
```

Needs numpy, scipy and soundfile. `python bank_world.py ../wav spit` rebuilds only clips whose name starts with `spit`. `spec.py wavdir out.png` draws spectrograms of a folder.
