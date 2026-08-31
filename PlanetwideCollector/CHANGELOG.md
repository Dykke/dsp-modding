# Changelog

## [1.0.0] - 2026-08-31

- Auto-collect crafting-building output (smelters, assemblers, chemical plants, refineries) and Matrix Labs in production mode into the planet's logistics network - no belts required.
- Auto-collect standalone Mining Machine and Oil Extractor output (miners not already built into a station's own vein-collector slot) into the planet's logistics network.
- Only ever credits a station slot already assigned to that exact item - never claims a blank slot or invents a new logistics entry.
- Never overrides a belt or sorter already picking up a building's or miner's output - this mod only collects from output with no dedicated pickup of its own.
- Two independent modules (Production, Mining), each individually toggleable and defaulting to on.
- Planetwide by default, configurable reach, nearest-station-first sourcing, throttled scans.
- Companion mod to PlanetwideSupplier (the reverse direction) - pairs naturally but works standalone.
