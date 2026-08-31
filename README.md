# DSP Mods

Source repository for a set of **Dyson Sphere Program** mods built on
**BepInEx 5 + Harmony 2.x**. Each mod is a self-contained folder; the
published release ZIPs (Thunderstore) are the consumer-facing artifact.

---

## Installation (for players)

1. Install [BepInEx 5 for DSP](https://thunderstore.io/c/dyson-sphere-program/p/xiaoye97/BepInEx/), or use [r2modman](https://thunderstore.io/package/ebkr/r2modman/) / the Thunderstore Mod Manager, which installs it for you.
2. Search for the mod you want on Thunderstore, or download its ZIP from this repo's [Releases page](https://github.com/Dykke/dsp-modding/releases).
3. If installing manually: extract the ZIP into your `Dyson Sphere Program` folder. The ZIP is laid out so files land in the right places (`BepInEx\plugins\`, etc.).
4. Launch the game. Each mod writes its default config to `BepInEx\config\` on first run.

## Mods in this repository

| Mod | Description | Status |
|---|---|---|
| [DSPCalculatorPlus](DSPCalculatorPlus/) | Companion for the DSPCalculator mod: force a belt/sorter tier, fix blueprint generation failing on high-throughput items (multi-lane overflow fix), and auto-place power poles over every generated blueprint. Requires DSPCalculator. | v1.0.0 |
| [EndlessResources](EndlessResources/) | Planet veins, oil, and ILS/PLS station stock never run dry - covers miners, oil extractors, Icarus hand-mining, and ILS vein collection, plus PlanetMinerFast support. | v1.1.3 |
| [PlanetwideAmmoSupply](PlanetwideAmmoSupply/) | Auto-restocks turrets and battle bases with ammo and fighters pulled from the planet's logistics network (ILS/PLS), consuming real station stock. Planetwide by default, configurable reach. | v1.0.0 |
| [PlanetwideCollector](PlanetwideCollector/) | Auto-collects crafting-building and standalone-miner output straight into the planet's logistics network (ILS/PLS) - the reverse of PlanetwideSupplier. Only ever credits a station slot already assigned to that item; never overrides a belt. Two independently-toggleable modules. | v1.0.0 |
| [PlanetwideGeneratorSupply](PlanetwideGeneratorSupply/) | Auto-refills fuel-burning power generators (thermal, mini fusion, artificial star) from the planet's logistics network (ILS/PLS), consuming real station stock. Planetwide by default, configurable reach. | v1.0.0 |
| [PlanetwideSupplier](PlanetwideSupplier/) | Auto-refills generators (incl. Ray Receiver Graviton Lens), turrets/battle bases, crafting buildings/Matrix Labs, and EM-Rail Ejectors/Vertical Launching Silos from the planet's logistics network (ILS/PLS). Four independently-toggleable modules in one mod - absorbs PlanetwideGeneratorSupply and PlanetwideAmmoSupply's functionality. | v1.0.0 |
| [PowerGridIsolator](PowerGridIsolator/) | Tag power poles into numbered isolation groups so they never auto-merge into the main grid, even in wire range. Hotkey or quick-bar toggle, drag-select, works retroactively on existing grids. | v1.0.0 |
| [StackingPlus](StackingPlus/) | Raises DSP's cargo stacking caps beyond vanilla 4x (sorter output/input, station piler, delivery package), tech-gated and raise-only, plus an optional belt-speed multiplier. Pairs with DSPCalculatorPlus for high-throughput blueprints. | v1.0.0 |

Each mod folder contains its own `README.md` (full feature list,
configuration reference, compatibility notes, troubleshooting) and
`LICENSE`. Open a mod's folder for everything specific to it.

### Mod families

**DSPCalculatorPlus + StackingPlus** are designed to pair together:
StackingPlus raises the game's cargo-stacking ceiling, and
DSPCalculatorPlus automatically plans generated blueprints against
whatever cap is live - install both, no extra configuration needed on
either side.

**PlanetwideAmmoSupply + PlanetwideGeneratorSupply + PlanetwideSupplier**
share the same logistics-pull pattern: buildings are topped up from
ILS/PLS station stock on the planet (real consume model, planetwide by
default). PlanetwideSupplier absorbs both single-purpose mods'
functionality into one combined mod plus two more modules (crafting
buildings/Matrix Labs, EM-Rail Ejectors/Vertical Launching Silos) - all
three stay independently published; do not run PlanetwideSupplier
alongside either single-purpose mod (it detects and warns if you do).

**PlanetwideCollector** is the reverse-direction companion to
PlanetwideSupplier: instead of topping buildings up from station stock,
it pushes finished crafting/mining output into station stock. The two
pair naturally (Collector fills stations, Supplier drains them into
other buildings) but neither requires the other, and there's no overlap
to conflict on - one only ever reads/decrements building output and
credits stations, the other only ever reads/decrements station stock
and credits buildings.

**EndlessResources** and **PowerGridIsolator** are standalone mods with
no required companions.

## Requirements

- Dyson Sphere Program (latest stable)
- BepInEx 5 (5.4.17 or newer)
- DSPCalculator (only for DSPCalculatorPlus - see that mod's README)

## License

Each mod folder ships with its own MIT `LICENSE` file. The repository
as a whole is private working material; only the mod source code and
its published releases are public.
