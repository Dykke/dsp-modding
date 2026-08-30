# Changelog

## [1.0.0] - 2026-08-28

- Initial release: auto-refill thermal, mini fusion, and artificial star fuel chambers from ILS/PLS station stock.
- Planetwide radius by default, nearest-station-first sourcing, highest-tier fuel preference, throttled scan.
- Fixed: the refill scan never ran on any machine with more than one worker thread (the game's default) because the tick postfix bailed out whenever `multithreaded` was true. Removed that guard.
- Added `ThermalFuelPriority`: an ordered list of preferred fuel items for Thermal Power Plants, falling back to the highest available tier.
- Added `ExcludeProliferatorFuel` (default on): Thermal Power Plants no longer burn Proliferator Mk.I/II/III as fuel.
- Added `SkipInserterFedGenerators` (default on): a generator already fed by a sorter/inserter is left alone, so the mod only backs up generators with no dedicated fuel line.
- Fixed: `ThermalFuelPriority`/`ExcludeProliferatorFuel` name matching used the wrong item field (a raw translation key, not the display text), so it silently matched nothing. Now matches the name shown in-game.
