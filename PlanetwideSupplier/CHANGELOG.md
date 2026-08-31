# Changelog

## [1.0.0] - 2026-08-31

- Auto-refill fuel-burning power generators (Thermal Power Plant, Mini Fusion Power Plant, Artificial Star) from the planet's logistics network, consuming real station stock.
- Auto-refill Ray Receivers' Graviton Lens catalyst slot - vanilla only ever fills this from a belt physically wired to the receiver; this adds a station-sourced alternative.
- Auto-restock turrets and battle bases (ammo and fighters) from the planet's logistics network.
- Auto-refill crafting buildings (smelters, assemblers, chemical plants, refineries) and Matrix Labs (both research and production mode) from the planet's logistics network.
- Auto-refill EM-Rail Ejectors and Vertical Launching Silos with whatever item they're already loaded to launch.
- Every module is independently toggleable and defaults to on - turn off what you don't want without disabling the rest.
- Planetwide by default, configurable reach, nearest-station-first sourcing, throttled scans.
- Never overrides a belt or sorter already feeding a building - this mod only backs up what has no dedicated supply line of its own.
- Absorbs the functionality of the standalone PlanetwideGeneratorSupply and PlanetwideAmmoSupply mods into one config-namespaced mod. Both those mods stay published separately for anyone who prefers a lighter, single-purpose install.
