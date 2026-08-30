# Changelog

## [1.1.3] - 2026-08-28

### Fixed
- Advanced Mining Machine / PLS local vein collector "Product overflow".
  Patch C (`UpdateVeinCollection` productCount restore) now applies to ILS
  stellar vein collectors only. On local stations, restoring productCount
  pinned the miner's 50-item internal buffer full, stopping mining even
  when station storage was empty. No dismantle needed after update; stuck
  miners recover on the next ticks once the new DLL is loaded.

## [1.1.2] - 2026-08-27

### Fixed
- ILS / PLS In Transit corruption (negative orders). Patch D on
  `StationComponent.DetermineDispatch` now restores only `count` and
  `inc` after dispatch. It no longer restores `localOrder` /
  `remoteOrder`. Restoring those fields left Remote Receiver slots with
  huge negative In Transit values, permanent phantom demand, and
  Current climbing far past Limit - which made the slot look full but
  logistics unusable.

### Added
- `General > HealNegativeStationOrders` (default `true`). On each
  game load / new game, clamps negative `localOrder` / `remoteOrder`
  to 0 only on Demand-side slots (Local Demand / Remote Receiver).
  Supply-side negatives are normal outbound bookings and are left
  alone, so the toggle is safe to leave on. Heals saves poisoned by
  older builds without dismantling stations. Does not change item
  counts or limits.

### Changed
- Patch A / PlanetMinerFast compat debug logging is first-fire only
  again (per-tick spam with `DebugLog` on could grow LogOutput to
  hundreds of MB).

## [1.0.0] - 2026-08-11

### Added
- First public release.
- Vein amount restored after miner extract (Patch A on
  `MinerComponent.InternalUpdate`).
- Vein amount restored after oil extractor (folded into Patch A;
  gated by `EnableOilPatchFlag`).
- Vein amount restored after Icarus hand-mining (Patch B on
  `PlayerAction_Mine.GameTick`).
- ILS / PLS vein collector's miner buffer kept full (Patch C on
  `StationComponent.UpdateVeinCollection`).
- Source ILS / PLS storage restored after dispatch (Patch D on
  `StationComponent.DetermineDispatch`).
- PlanetMinerFast compatibility layer (snapshot/restore on its
  `OnSlowTick`, applied via reflection; no-op if not installed).
- Per-source config toggles + Diagnostics `DebugLog`.
- Config-only (no in-game settings UI).
