# Epic Potato memory reference

Epic r111 is the accepted `V256R1024` memory reference on `feature/potato-epic` for stock KSP 1.12.5.3190. The measured result uses the prepared Potato Lab fixture. It passed the 256 MiB VRAM budget and exceeded the 1024 MiB working-set budget by 283.26 MiB.

## Comparison

The references used Direct3D 11 at 1280 × 720 with a 345-part powered flight and all 17 orbital visits. VRAM is the higher of the WDDM local and per-process dedicated counters.

| Reference | Peak working set (MiB) | Peak private commit (MiB) | Peak WDDM local (MiB) | Peak dedicated (MiB) | Flight median FPS |
|---|---:|---:|---:|---:|---:|
| Rare r53 | 1668.86 | 1903.30 | 491.09 | 483.97 | 74.26 |
| Epic r109, previous reference | 1326.00 | 1523.85 | 255.30 | 255.02 | 74.58 |
| Epic r111, accepted memory reference | 1307.26 | 1535.96 | 89.07 | 254.51 | Unfocused run |

Rare uses stock texture quality 2, caps the part texture preparation at 512 pixels and loads additional language atlases on demand. Epic selects quality 3, keeping one fewer level for textures subject to that setting. On those textures the top resident level has half the width and height. The prepared archive also refers directly to 671 selected stock mip chains, so asset reads skip the higher levels. Technical textures and UI exceptions keep their own rules. Three single-level world textures and three loading images are prepared at half width and height in the Epic fixture.

Epic loads 269 stock part recipes on demand. It also defers cabin assets, KSPedia, selected audio and facility art. In the stock fixture it skips unused mod integration DLLs and trims shader variants outside the active forward-rendering path. Between scenes, Epic retires resources from the previous scene, trims unused Direct3D allocations and releases Unity's idle upload buffer. The measured profile also excludes decorative hangar crew with the stock setting and keeps the stock first-visit menu backdrop on later visits.

The r109 run used one Unity worker and the Mono settings `GC_FREE_SPACE_DIVISOR=6` and `GC_FORCE_UNMAP_ON_GCOLLECT=1`. It used the validated deferred PCM preparation. The six-clip streamed ambience experiment was disabled for this run. The prepared archives and launch parameters are part of the lab fixture. The ZIP on its own does not qualify these results on another installation.

## Saved evidence

- `KOE-PotatoLab/Artifacts/KerbalOverEngineering-0.17.10-EpicPotato-r109-Lab.zip` is a byte-identical checkpoint of the tested r109 preview ZIP. SHA-256 `397ddf6d7cc10a3109798d582c351a7eab09377f7fa60967daf65c45d94f6f0c`.
- `KOE-PotatoLab/VerifiedPreview-EpicPotato-r109-gc-bounded/TestedKerbalOverEngineering` contains the staged mod. The settings, scene, parts and native redirect DLLs match the preview ZIP.
- `KOE-PotatoLab/Reports/EpicPotato-r109-gc-bounded-orbits/` contains the fixture label, input hashes, per-phase peaks, captures and full flight trace. Startup peaked at 994.96 MiB working set. The full-route VRAM peak occurred between the main menu and flight readiness. Working set peaked in the orbital tour.
- The Rare r53 control is in `KOE-PotatoLab/Reports/RarePotato-r53-language-atlases-orbits/`. Its frozen archive is `KerbalOverEngineering-0.17.10-RarePotato-512-2048-CurrentLanguage.zip`.

## VRAM acceptance

`tools/Test-PotatoMemoryBudget.py` compares each counter in bytes against the matching reference phase. A rise in either counter rejects the candidate even if its overall peak is unchanged. The recorded peak is 491.09 MiB WDDM local and 483.97 MiB dedicated for Rare, and 89.07 MiB WDDM local and 254.51 MiB dedicated for Epic r111. The exact four-phase thresholds are in `tools/potato-vram-records.json`. The gate requires the same GPU, game settings, craft, save, resolution and full orbital route, with continuous sampling.

Run the benchmark with `KOE-PotatoLab/Run-VerifiedPotatoPackage.ps1` or its profile wrapper. The runner records hashes for the tested preview ZIP and reports in `CandidateRun.json`. Use that result to freeze an accepted archive locally:

```powershell
python tools/Test-PotatoMemoryBudget.py <report-with-koe> --vram-reference epic --accept-package <preview.zip> --accepted-zip <accepted.zip>
```

Replace `epic` with `rare` for Rare. The existing Rare freeze script requires the same gate before mirroring assets. Successful acceptance tightens `tools/potato-vram-records.json` against the latest accepted build. Commit that updated record with each accepted candidate so future runs inherit the lower peaks. `--vram-reference` by itself compares archived traces. The 1024 MiB Epic RAM budget remains a separate qualification check. A VRAM pass only approves the video-memory criterion.

## Epic r109 RAM profile

| Phase | Peak working set (MiB) | Peak private commit (MiB) |
|---|---:|---:|
| Startup | 994.96 | 1198.60 |
| Main menu through flight ready | 1223.45 | 1462.23 |
| Powered flight | 1269.75 | 1523.85 |
| Orbits | 1326.00 | 1518.50 |

Working set peaked shortly after the transition to Pol. Private commit peaked just after ignition. These are different samples. The allocation-kind snapshot at the start of the orbital tour counted 1251.66 MiB resident, including 1163.66 MiB private allocations, 67.03 MiB executable images, 15.41 MiB mapped stock data, 1.79 MiB mapped KOE data and 1.35 MiB mapped NVIDIA shader cache. The remaining 2.41 MiB was other file mappings. That snapshot predates Pol. The early startup sample showed 477.81 MiB of mapped NVIDIA cache resident, which declined to 0.12 MiB by the main menu.

The older instrumented r59 startup trace identified allocator paths for shader work (293 MiB), meshes (139 MiB), Mono (135 MiB), textures (84 MiB), audio (76 MiB), asset I/O (75 MiB) and animation (60 MiB). Those amounts are historical startup attribution. A separate r96 flight snapshot found 149.41 MiB reachable from Mono roots. Neither capture measures who owns the r109 private pages at Pol.

The next attribution point is Pol, against the same capture immediately after ignition. Separate live native geometry and terrain buffers, empty or reusable Unity allocator pages, and reachable Mono objects. After the menu becomes ready, file mappings are too small to close the Epic RAM gap by themselves.

## Terrain and part ownership experiment

Epic r111 tracks the resident PQS nodes by physical owners. The current body and loaded vessels keep their terrain live. Stock queries retain requested terrain for a short grace period, and busy child spheres still block retirement. A PQS node holds edges to the stock map windows it uses. The Windows fixture reported 14 deferred bodies and 15 such edges. Map pixels still come from the same stock bytes.

The audited part catalogue uses craft, vessel, saved vessel, and nested inventory dependencies. Epic stops warming the entire catalogue at the main menu. In Sandbox flight, an audited prefab loaded during editing can be returned to its deferred recipe when no flight root uses it. Shared model and texture claims are checked independently. The normal eager path remains for stock parts whose prefab reads have not been made demand-aware.

The Mono cleanup scopes `PartReader.file` to the synchronous model import, restores a nested import's outer file, and releases the one-time recipe identity tables after catalogue partitioning. An instrumented run confirmed `PartReader.file` was clear, both nested inventory recipes were selected, and an intentionally preloaded unused Advanced Canard was returned to its recipe together with one model and one texture. The normal run completed with 345 powered-flight parts and all 17 orbital visits. Across 17 orbital captures, the maximum mean RGB difference from r109 was 0.47% with independently timed views.

| Preview | Peak working set (MiB) | Peak private commit (MiB) | Highest sampled VRAM counter (MiB) | VRAM comparison |
|---|---:|---:|---:|---|
| r109 reference | 1326.00 | 1523.85 | 255.30 | Reference |
| r110 residency roots | 1309.11 | 1533.12 | 253.93 | Rejected, flight dedicated increased by 512,000 bytes |
| r111 with map dependencies | 1307.26 | 1535.96 | 254.51 | Passed against r109 |

The r111 performance run was unfocused. Its flight timing is excluded from FPS qualification. Its working set was 18.74 MiB lower than r109 and private commit was 12.11 MiB higher. Ivan accepted r111 as the Epic memory reference. It exceeds the final Epic RAM limit by 283.26 MiB.

The separate instrumented flight captured 125.53 MiB of reachable Mono objects just after ignition and 123.02 MiB on Pol. An external address-space inventory at the same two stages measured approximately 1135.28 MiB and 1159.55 MiB of resident private allocations. These are different metrics and the samples were not simultaneous. The growing footprint is not explained by reachable Mono objects. Native allocation ownership and reusable pages still need attribution at Pol.

The frozen ZIP is `KOE-PotatoLab/Artifacts/KerbalOverEngineering-0.17.10-EpicPotato-r111-Lab.zip`, SHA-256 `987f24b163aa822f1166fcb8f3626d46137088ed9246b9737a3f500a29e1c54e`. The lean comparison is under `KOE-PotatoLab/Reports/EpicPotato-r111-terrain-map-graph-orbits/`. The dependency and heap diagnostics are under `KOE-PotatoLab/Reports/EpicPotato-r111-dependency-probe-orbits/`.

| r111 phase | Peak working set (MiB) | Peak private commit (MiB) | Peak dedicated VRAM (MiB) |
|---|---:|---:|---:|
| Startup | 991.86 | 1200.26 | 236.00 |
| Main menu through flight readiness | 1198.97 | 1443.79 | 254.51 |
| Flight | 1268.29 | 1533.16 | 244.34 |
| Orbits | 1307.26 | 1535.96 | 243.89 |

## 1015 MiB working-set target

The accepted r111 comparison exceeds the new 1015 MiB target by 292.26 MiB. The two r111 diagnostics completed the same flight and orbital route. `KOE-PotatoLab/Reports/EpicPotato-r111-full-owner-profile-orbits/MemoryProfile.md` records resident page owners, Unity and Mono counters, lossless LZ4 tests and the bounded terrain-cache replay. The early allocation stacks are in `KOE-PotatoLab/Reports/EpicPotato-r111-early-native-owners-orbits/`. Both are diagnostic runs. The r111 VRAM gate and product package stay at the accepted reference.

The optional terrain-only LZ4 experiment stores 19 stock maps in exact 64 KiB blocks and leaves biome maps on the existing path. Generate the matching archive with `tools/Build-PotatoTerrainLz4.py` and set `KOE_POTATO_TERRAIN_LZ4` to its verified file for an Epic lab run. The r113 reusable-cache candidate peaked at 1317.52 MiB working set against 1285.41 MiB for the paired r111 timing control. It also produced longer orbital frame spikes and failed the frozen r111 VRAM gate. Results for both LZ4 implementations are in `KOE-PotatoLab/Reports/EpicTerrainLz4Comparison.md`.

## Saved resource deduplication and cleanup

The r119 lab preview supports exact stock DDS sharing with `KOE_POTATO_EXACT_DDS=1`. The docking-port diagnostic verified the three original texture URLs per map and verified that the shared texture survives partial retirement and is released by the last alias. The standard flight completed without requesting those specific DDS aliases.

The companion `KOE-PotatoLab/Artifacts/r118-epic-resource-graph/Manifest.json` identifies the hash-verified preboot archives. They redirect 16 duplicate textures and one duplicate TextAsset and empty 15 meshes and three materials with no incoming references in the Epic fixture. The preview ZIP and the companion archive changes are separate lab artifacts. The combined full route peaked at 1299.93 MiB working set and 255.32 MiB dedicated VRAM. The frozen r111 package and VRAM thresholds still govern acceptance. The inventory and validation evidence are in `KOE-PotatoLab/Reports/EpicResourceIdentity-Comparison.md`.
