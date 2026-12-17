# Rare Potato memory reference

KOE 0.17.10 r47 passed on stock KSP 1.12.5.3190 at 1280 × 720 with Direct3D 11 and an RTX 4060. The fixture starts with a cold KOE asset cache and measures from process startup through the main menu, KSC, VAB, launch of the 353-part craft, and all 17 orbital visits. Stock texture quality is 2 and part textures are capped at 512 pixels.

| Phase | Working set (MiB) | Private commit (MiB) | WDDM local (MiB) | Dedicated VRAM (MiB) |
|---|---:|---:|---:|---:|
| Startup | 1667.81 | 1699.65 | 491.07 | 487.95 |
| Menu, KSC and VAB | 1670.39 | 1878.91 | 497.41 | 489.17 |
| Flight | 1557.80 | 1890.90 | 429.59 | 399.34 |
| Orbital visits | 1707.42 | 1927.15 | 411.01 | 397.67 |
| Full run | 1707.42 | 1927.15 | 497.41 | 489.17 |

Median flight performance was 74.36 FPS, with a 22.74 ms 99th-percentile frame time. The runtime texture audit covered 1,359 scenery allocations, 416 loaded part textures, three technical strips and three loading images. The validation tool checks the higher of the WDDM local and dedicated VRAM counters against the profile limit.

The startup sequence retires dormant font atlases, waits for a rendered frame, prepares the native texture cache, then retires database textures before the stock world loads. Rare routes eligible textures smaller than a single 64 KiB tile through the regular allocation path. Shader cache retirement handles at most 64 MiB per call.

The reference archive is `KerbalOverEngineering-0.17.10-RarePotato-512-2048.zip` with SHA-256 `f30682be30a687f0dcda8e72b411066e1e347d035e763d8f02f9a7e4a03c4dc4`. The trace is recorded under `RarePotato-r47-cold-orbits/with-koe` in the Potato Lab reports.
