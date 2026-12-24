# Retooled stable 1.13.0 compatibility candidate

Target: official Retooled 1.13.0, build 11134, Unity 6000.7.0b11.
The stable distribution has its own payload and resource catalog. The previous
RC and KSP 1.12.5 payloads are preserved.

## Source and data qualification

- 372 installed game files matched the official patch output digests. The
  trimmed source stand omitted 63 unchanged tutorial/scenario/documentation files.
- 174 exact managed assemblies were reconstructed from the official patch and
  verified. All 21 managed Retooled adapter builds succeeded against them.
- RC41 versus stable gameplay IL: 57,955 unchanged methods, 111 changed,
  578 removed, and 610 added. All 50 resolved explicit patch targets were
  unchanged. OcclusionCone.Setup has unchanged normalized IL and a new raw hash.
- All 35 stock scaled-texture payloads matched their previous SHA-256. Their
  stable offsets were rebuilt. Stable has independent BC7 LDR and BC6H HDR
  skybox indexes (12 verified faces). Jool's RGB-to-RGBA source was reindexed.
- UnityPlayer and Mono bytes match RC41. Unity CoreModule has a new file hash
  but the same MVID and all 16,488 normalized method bodies. The Waterfall
  material setter and cached-pointer accessor were verified.
- Official Linux/macOS ARM64/macOS x64 assemblies are recognized by their
  published hashes. Portable stock patches verify 21 normalized contracts;
  Windows native features remain gated. Unix game launches remain untested.
- Atomic save replacement retry is bounded and preserves the atomic operation.
  Normal replacement, transient lock and permanent lock tests passed.

## Matched Windows flight test

1280x720, Direct3D 11, identical settings, 353-part fixture loaded through the
VAB. Measurement is 45 simulated seconds after ignition. The game was focused
for all measured frames. Values are medians except startup (process to the
main menu probe), physics ratio and final part count. RAM is process working
set and VRAM is process dedicated allocation in MiB. CPU is percent of one
logical core; GPU is busiest engine.

| Configuration | FPS | Physics % | RAM MiB | VRAM MiB | CPU % | GPU % | Startup s | Final parts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Stable stock, control | 75.06 | 99.89 | 3371.47 | 2131.38 | 324.10 | 17.38 | 7.31 | 345 |
| Stable stock + KOE (earlier candidate) | 75.06 | 99.87 | 3227.09 | 1994.30 | 306.90 | 17.24 | 7.30 | 345 |
| Stable modded, control | 24.99 | 89.46 | 9252.79 | 5273.14 | 383.70 | 59.32 | 24.33 | 329 |
| Stable modded + KOE (earlier candidate) | 25.00 | 94.85 | 7367.69 | 4278.24 | 327.20 | 54.28 | 26.34 | 329 |
| Stable modded + final KOE | 25.00 | 94.56 | 7364.55 | 4234.95 | 310.25 | 55.02 | 26.36 | 329 |

The final candidate includes six FAR acceleration patches, each of which
reported actual use. Compared with the valid modded control, final KOE saved
1,888 MiB RAM and 1,038 MiB dedicated VRAM while improving the physics ratio
by 5.10 percentage points. Both reached 329 parts at the end of the flight.

The modded fixture includes FAR, Waterfall, Firefly, Parallax, volumetric
clouds, Deferred, ReStock, Kerbal Engineer, FreeIVA, CameraTools and PlanetShine.
KSPBurst 1.7.4.15 (official Retooled variant and compiler), KSPTextureLoader
1.0.47, Kopernicus 257 and ModuleManager 4.4.1 were in both valid modded cases.
KSPCommunityFixes is integrated in Retooled.

The initial modded control was rejected due to the missing Burst compiler.
The next control encountered a transient atomic save failure; the final
control completed successfully. The no-KOE control also emitted legacy
Parallax skybox CopyTexture errors. The candidate recorded verified skybox
upload, active clouds, Parallax scatter and rendered Waterfall plumes.

All tests ran sequentially on the isolated Retooled stand. Startup figures
are single observations with warm game/module caches. The stock pair used
the stock-tested candidate prior to the final FAR and save retry additions.
Those additions were independently validated on the final modded run. Native
tiled texture cache and Firefly native depth remain opt-in pilots.

The final additional orbit run enabled the native Waterfall pilot. It completed
the 45-second flight and recorded 354,297 native material writes. Mun and Eve
orbital visits completed on the lit side with all 329 parts. Duna raised a
Parallax missing-handle exception in deferred scatter initialization. The
subsequent candidate adds a scoped dormant-initialization coroutine guard;
it passed a repeat 45-second modded flight with default settings (25.00 median
FPS, 94.64% physics speed, 329 final parts). Mun, Eve, Duna, Jool, Laythe,
Eeloo and Kerbin orbital visits all passed on the lit side with all 329 parts,
followed by a responsive return to the Space Center and clean exit. No
KeyNotFoundException occurred. The existing _BuildManager invalid-path warning
also occurred in the unmodified control. The tested binaries are included in
0.18.2.
