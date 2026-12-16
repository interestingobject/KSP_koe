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
