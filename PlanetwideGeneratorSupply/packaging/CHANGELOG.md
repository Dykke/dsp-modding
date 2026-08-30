# Changelog

## [1.0.0] - 2026-08-28

- Auto-refill fuel-burning power generators (Thermal Power Plant, Mini Fusion Power Plant, Artificial Star) from the planet's logistics network (ILS/PLS), consuming real station stock.
- Planetwide by default, configurable reach, nearest-station-first sourcing, highest-tier fuel preference, throttled scan.
- `ThermalFuelPriority`: set an ordered list of preferred fuel items for Thermal Power Plants specifically.
- `ExcludeProliferatorFuel` (on by default): Thermal Power Plants never burn Proliferator Mk.I/II/III as fuel.
- `SkipInserterFedGenerators` (on by default): a generator already fed by its own sorter/inserter is left alone - the mod only backs up generators with no dedicated fuel line.
