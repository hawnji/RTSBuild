# Known limitations

## Verified in Unity, and what is not

On 2026-12-23 the spin-off (63b861c) was imported, compiled and built with Unity 6000.6.9f1 on Windows with no errors. An
automatic tour (`-photoTour <folder> -tourField`) drove four kinds of unit and showed storms, wrecks, deposits, an occupied
house, the War Run screens and a soldier in Last Stand without exceptions.

Still to be checked by a person: how driving feels with a real mouse, a whole War Run, Last Stand to the end, saving and
loading, sound, and online play with commanders and soldiers.

## The spin-off

* The rules are covered by headless suites and AI-only battles. How driving feels, and the difficulty of War Run and Last
  Stand, have not been judged by a person yet.
* The Alliance wins about two thirds of even computer battles (64 of 92 decided ones).
* Fixed-wing aircraft cannot be driven. There is no third faction.
* The special units, heroes and deposits reuse existing models.
* A War Run battle that is left before it ends does not count as a defeat.

## Design simplifications

* **AI state is not saved.** Loading a skirmish or mission recreates the AI controllers. They re-learn the map within
  seconds, but forget scouting memory and their current attack wave.
* **Voices** are computer speech (two free programs, pico2wave and flite) behind a radio filter: unit replies and an
  announcer for each faction. Mission dialogue has subtitles and a radio tone but is not spoken. Effects and music are
  rendered by `Tools/AudioGen`; `SynthLibrary` only fills in for missing files.
* **Audio mixing** uses per-bus gain on pooled `AudioSource`s rather than a Unity `AudioMixer` asset, because no
  binary assets are committed.
* **Art** is low-poly: Blender-built models with vertex colours for units, structures and scenery (walls and gates are
  procedural), and generated terrain textures. Parts are animated in code; there is no skeletal animation or LOD.
* **UI** uses Unity IMGUI (scaled to resolution) rather than UI Toolkit or uGUI, so that it can be generated
  entirely in code.
* **Multiplayer** ends for everyone when the host leaves (the others can play on against the computer). Nobody can rejoin
  a running match, online matches cannot be saved, and there is no chat. Every PC holds the whole battle, so a modified
  game could reveal the map to its player.
* **Mission scripting** is C# code in the simulation assembly rather than ScriptableObject assets. Unit, building and
  weapon stats can be overridden by a `DefinitionDatabase` ScriptableObject, but missions and maps are code.
* **Balance** has been tuned against AI-vs-AI results only, with no human playtesting.

## Known gameplay rough edges

* The AI controlling a player's ally does not recognise mission-specific objectives (only relevant to allied AIs in
  missions such as Ironhold).
* The cursor offers "Attack" over neutral units. In The Prisoners, the prisoners are neutral until freed, so they can
  be attacked by mistake with a deliberate right click.
* Escort missions (Iron Convoy, Colossus Road) rely on the player keeping units near the convoy. Trucks stop and
  wait when no escort is near.
