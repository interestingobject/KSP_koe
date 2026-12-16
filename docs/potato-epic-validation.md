# Epic Potato r109 checkpoint

The experimental `V256R1024` profile is preserved on `feature/potato-epic` for stock KSP 1.12.5.3190. The measured result uses the prepared Potato Lab fixture and remains a preview. It passed the 256 MiB VRAM budget and exceeded the 1024 MiB working-set budget by 302 MiB.

## Comparison

Both references used Direct3D 11 at 1280 × 720 with a 345-part powered flight and all 17 orbital visits. VRAM is the higher of the WDDM local and per-process dedicated counters.

| Reference | Peak working set (MiB) | Peak private commit (MiB) | Peak WDDM local (MiB) | Peak dedicated (MiB) | Flight median FPS |
|---|---:|---:|---:|---:|---:|
| Rare r53 | 1668.86 | 1903.30 | 491.09 | 483.97 | 74.26 |
| Epic r109 | 1326.00 | 1523.85 | 255.30 | 255.02 | 74.58 |

Rare uses stock texture quality 2, caps the part texture preparation at 512 pixels and loads additional language atlases on demand. Epic selects quality 3, keeping one fewer level for textures subject to that setting. On those textures the top resident level has half the width and height. The prepared archive also refers directly to 671 selected stock mip chains, so asset reads skip the higher levels. Technical textures and UI exceptions keep their own rules. Three single-level world textures and three loading images are prepared at half width and height in the Epic fixture.

Epic loads 269 stock part recipes on demand. It also defers cabin assets, KSPedia, selected audio and facility art. In the stock fixture it skips unused mod integration DLLs and trims shader variants outside the active forward-rendering path. Between scenes, Epic retires resources from the previous scene, trims unused Direct3D allocations and releases Unity's idle upload buffer. The measured profile also excludes decorative hangar crew with the stock setting and keeps the stock first-visit menu backdrop on later visits.

The r109 run used one Unity worker and the Mono settings `GC_FREE_SPACE_DIVISOR=6` and `GC_FORCE_UNMAP_ON_GCOLLECT=1`. It used the validated deferred PCM preparation. The six-clip streamed ambience experiment was disabled for this run. The prepared archives and launch parameters are part of the lab fixture. The ZIP on its own does not qualify these results on another installation.

## Saved evidence

- `KOE-PotatoLab/Artifacts/KerbalOverEngineering-0.17.10-EpicPotato-r109-Lab.zip` is a byte-identical checkpoint of the tested r109 preview ZIP. SHA-256 `397ddf6d7cc10a3109798d582c351a7eab09377f7fa60967daf65c45d94f6f0c`.
- `KOE-PotatoLab/VerifiedPreview-EpicPotato-r109-gc-bounded/TestedKerbalOverEngineering` contains the staged mod. The settings, scene, parts and native redirect DLLs match the preview ZIP.
- `KOE-PotatoLab/Reports/EpicPotato-r109-gc-bounded-orbits/` contains the fixture label, input hashes, per-phase peaks, captures and full flight trace. Startup peaked at 994.96 MiB working set. The full-route VRAM peak occurred between the main menu and flight readiness. Working set peaked in the orbital tour.
- The Rare r53 control is in `KOE-PotatoLab/Reports/RarePotato-r53-language-atlases-orbits/`. Its frozen archive is `KerbalOverEngineering-0.17.10-RarePotato-512-2048-CurrentLanguage.zip`.

## VRAM acceptance

`tools/Test-PotatoMemoryBudget.py` compares each counter in bytes against the matching reference phase. A rise in either counter rejects the candidate even if its overall peak is unchanged. The reference is 491.09 MiB WDDM local and 483.97 MiB dedicated at the highest Rare samples, and 255.30 MiB WDDM local and 255.02 MiB dedicated for Epic. See `VRAM_REFERENCES` for the exact four-phase thresholds. The gate requires the same GPU, game settings, craft, save, resolution and full orbital route, with continuous sampling.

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
