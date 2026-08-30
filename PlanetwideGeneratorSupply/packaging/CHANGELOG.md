# Changelog

## [1.0.0] - 2026-08-28

- Initial release: auto-refill thermal, mini fusion, and artificial star fuel chambers from ILS/PLS station stock.
- Planetwide radius by default, nearest-station-first sourcing, highest-tier fuel preference, throttled scan.
- Fixed: the refill scan never ran on any machine with more than one worker thread (the game's default) because the tick postfix bailed out whenever `multithreaded` was true. Removed that guard.
