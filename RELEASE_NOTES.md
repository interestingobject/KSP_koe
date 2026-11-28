## Unreleased

- Stock: reuse the radiator count within a physics step when the vessel's radiator parts and their deploy states are unchanged (`Stock.RadiatorCountReuse`).
- Stock: return the previous terrain height when `Vessel.PQSAltitude` is called again with bit-identical body, latitude, longitude and radius (`Stock.PqsAltitudeMemo`).
- KronalVesselViewer: keep the ship bounds instead of throwing when the editor's root part is already destroyed during craft loading or undo (`KronalVesselViewer.ShipBoundsGuard`).
- PersistentThrust: allocation-free replacements for the UniLinq queries in `PersistentEngine`, with the same results bit for bit, and a cache for `Utils.FormatThrust` (`PersistentThrust.QueryAllocations`).
- SpaceDust: generated particles reuse one list (`SpaceDust.ParticleListReuse`).
- CryoTanks: cache the tank status texts by their exact inputs, culture and language (`CryoTanks.StatusTextCache`).
- All six return the stock or mod result unchanged and default on in newly generated configs when the reviewed dependency build is installed. Existing configs keep their choices: enable the new keys in-game or in `Options.cfg`, then restart KSP. Each has an audit switch or offline check; see the tests table in the README.

## 0.16.4

- Extended the wet foliage and dashed horizon fixes to the newer EVE and Scatterer DX11 shaders.
- Kept the cloud density optimization for supported older shaders. Newer Scatterer shaders use their built-in density check.
- Added a visible warning that real-time physics and warp precision can lower FPS.

## 0.16.3

- Parallax: reuse terrain meshes when LOD and visibility decisions are unchanged. Enabled by default for supported installations.
- EVE: correct the slope used by wet-surface lighting, preventing false wet reflections on distant trees.
- Scatterer: remove dark dashed artefacts near the atmospheric horizon.
- New options appear under their respective mod tabs. Unsupported shader variants keep their original code; changing these options requires restarting KSP. Existing configs keep their choices: enable the new options in-game.

Performance: one matched render-route A/B measured 28.26 → 28.97 FPS (+2.5%), with 80.2% of mesh checks avoiding a rebuild. A successful native reuse check took 0.00147 ms versus 0.03209 ms for rebuilding; preparing its certificate cost 0.01228 ms per rebuilt mesh. The horizon correction added 0.0092 ms to the captured GPU pass. The wet-surface correction was not timed separately. These are local measurements, not guaranteed gains.
