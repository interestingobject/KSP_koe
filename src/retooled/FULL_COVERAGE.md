# Retooled stable coverage audit

Target KSP 1.13.0.11134, Unity 6000.7.0b11. Candidate branch starts at
KOE 0.18.2. The retail 1.12.5 and Retooled RC payloads retain their
independent contracts. Potato Mode is a separate retail-only profile.

## Menu coverage

The stable full-stack support probe returned true for all 29 applicable
menu entries. The two KSPCF-specific retail entries are not presented
on Retooled because that engine includes the KSPCF implementation.
Availability means that the corresponding reviewed adapter can run with
the installed dependency, and the tests below separately establish its
actual work and performance.

| Section | Applicable | Supported | Runtime or source evidence |
| --- | ---: | ---: | --- |
| Stock | 8 | 8 | Stock module ledger, 353-part flights, all-body routes, memory/residency audit |
| FAR | 5 | 5 | 0.16.2, official 0.17.0.0 and 0.17.0.13; actual drag, geometry, worker, texture and force routes |
| Cloud Pack | 6 | 6 | EVE mapped texture upload and backing, curve/mask reuse, target retirement and Scatterer matrix path |
| Firefly | 1 | 1 | Matched Mach ≥6.5 pass with native redundant-depth draw removal |
| Parallax | 1 | 1 | Retooled texture/scatter residency adapter and 17-body shader and texture inventory |
| Waterfall | 1 | 1 | 73 active plumes and increasing bounds at 1%, 25% and 100% thrust |
| PlanetShine | 1 | 1 | Single-source lighting adapter installed and illuminated flight/orbit screenshots |
| FreeIVA | 2 | 2 | Installed renderer reuse/hatch refresh adapters and actual crew transfer with FreeIVA present |
| CameraTools | 1 | 1 | Existing reviewed toolbar lifetime adapter |
| Bugfixes | 3 | 3 | Reviewed wet-tree and horizon shader adapters and Deferred reflection cleanup; free Scatterer EVA camera test |
| **Total** | **29** | **29** | **All applicable stable menu routes available on the Windows test stack** |
## Stock module inventory

The retail `modules.tsv` contains 28 entries. Each row needs either a
working stable patch or a verified equivalent in the stable game.

| Module | Stable implementation or disposition | Evidence |
| --- | --- | --- |
| drag-cube | Stable shared drag sample plus optimized legacy surface entry and coefficient cache | Actual flight inputs: 1,285 exact coefficient cases, 771 exact legacy results |
| buoyancy-pose | Port | Installed, stable pose parity |
| origin-velocity | Retooled implementation | FloatingOrigin.ShiftPartParticles lazily captures one Rigidbody velocity |
| drag-axis-area | Retooled implementation | DragCubeList.GetCubeAreaDir uses direct signed axis areas |
| zero-force | Retooled implementation | FlightIntegrator.Integrate tests zero force/torque and caches integration acceleration |
| thermal-corners | Stable projection kernel | 7,060 live exact projections, 417 native ranges in a pad replay |
| engine-groups | Retooled DeltaV solver | Native part/tank/crossfeed snapshot; original list-scanning target removed |
| partset-lifetime | Retooled implementation | PartSet.FlowEventRelay uses weak subscriber lists |
| commnet-lifetime | Retooled implementation | CommNetVessel.OnDestroy unsubscribes from map focus |
| scene-lifetime | Stable lifecycle adapter and game changes | MapView no longer installs the retired timing callback; StageGroup unsubscribes on destroy |
| pqs-pool | Stable dormant-quad buffers | 49,766,400 bytes released, 2,268 restorations in the pad check |
| config-compaction | Port | 52,601 nodes, 501,800 unused slots removed, 4,014,400 array-payload bytes avoided and 3,371 arrays released in 26.3 ms |
| priority-fuel | Stable real and simulated routing | 200 exact requests across 175 fuel resources |
| resource-mass | Port | Stable installation confirmed, previous mass replay |
| fuel-index | Retooled DeltaV solver | VesselDeltaV part dictionary and indexed snapshot |
| thermal-basis | Stable shared basis and native projection | Exact live projection replay |
| terrain-blend | Port | 100,000 exact blends, 208,350 live atlas applications |
| module-slot | Port | Reviewed stable Part.ModulesOnUpdate IL; installation confirmed |
| engine-pose | Port | 73 real engine transforms matched |
| vertex-bindings | Stable native binding port | 1,499,370 live D3D11 state comparisons, zero mismatches |
| maps-cached | Port | 27 maps, 239.00 to 54.29 MiB packed representation |
| sync-gate | Retooled implementation | ModuleRaycasts.EnsureSynced shares fixed-step transform synchronization |
| particle-effect | Retooled implementation | FloatingOrigin shifted-system set and EffectBehaviour particle-offset overload |
| lift-projection | Retooled Unity implementation | Unity 6 uses one division; tested normalized specialization was slower |
| fuel-totals-array | Port | 352 real resources matched both directions |
| crew-pause | Port | Actual targeted transfer from mk2Cockpit.Standard to mk2CrewCabin completed with the new seat assigned |
| static-font-atlas | Stable font residency adapter | VerifiedFontAtlasMemory checks font payload digest and retains on-demand fallback |
| prefab-fx-unused-velocity | Port | Reviewed stable IL; discarded native getters removed before Play; R11 45-second stock flight completed with visible stock engine effects and 345 parts |

## Runtime comparison

Same stable Windows Retooled installation, FAR 0.16.2, full mod set,
1280x720 D3D11, 353 starting parts, 85% throttle and 45 simulated seconds.
The lower throttle is shared by both runs to preserve the benchmark
craft throughout the supersonic section. Neither run is compared as a
replacement of the previous 100% throttle record.

| Candidate | FPS | Physics speed | Working set MiB | Dedicated VRAM MiB | CPU (% one core) | GPU busiest engine | Final parts |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Published 0.18.2 | 25.00 | 95.78% | 7307.70 | 4203.34 | 305.60 | 45.56% | 345 |
| R4 | 25.00 | 96.55% | 7254.54 | 4213.16 | 298.70 | 47.24% | 345 |

R4 completed the full 17-body route, followed by a responsive KSC
and normal process exit. RAM and VRAM are process-level medians sampled
once per second during the flight interval. The VRAM difference requires
a repeat before claiming a reduction.

Across the full identical 17-body route, including startup and transitions,
the observed working-set peak was 9,848.2 MiB in 0.18.2 and 8,659.8 MiB
in R4. Dedicated-VRAM peaks were 6,258.6 and 5,458.7 MiB. All 17
scaled-body shader names and texture slot inventories (names, dimensions
and mip counts) matched the published-build reference. The median of body
FPS medians was 37.53 in 0.18.2 and 74.91 in R4 with VSync active.

## Additional stable compatibility

| Feature | Evidence |
| --- | --- |
| Shock tangent cache | 20,320 exact captured tangents on the stable Mono runtime; 50 paired medians 476.90 to 125.85 microseconds, enabled in R5 |
| Event-path reuse | Stage activation list, EVA ladder trigger pruning and propellant gauge lookup installed against three exact stable IL contracts. Actual staging and propellant gauge use in R6; R11 EVA ladder replay matched enabled, disabled, null and duplicate collider inputs |
| SPVE planetary rings | GPU mip content matched exactly in R5: Jool 1,102 to 65 physical 64-KiB tiles; Dres 1,102 to 61. Two material owners and one loader handle per texture |
| Volumetric cloud normal/scaled texture backing | Verified EVE Utils assembly; two 16,384×8,192 textures (DXT5 and BC5, 15 mips each) uploaded without readable CPU backing |
| FAR 0.17.0.13 and MFI 1.3.0 | Compared method bodies; voxel publication and debug-mesh adapters extended; exact crossflow polynomial evaluation integrated in FAR; retained new rigid pose selection and hydrodynamic overload; all four compatibility statuses true in R6 |
| FAR 0.17 mesh, stress, publication, debug, edges | R6 reports SSE2 mesh projection, stress checks, voxel publication, deferred debug mesh creation, and prepared triangle edges actually ran; zero live debug mesh objects when visualization is unused |
| Native stock heat projection | 1,037 native ranges actually executed during the R6 flight |
| Scatterer EVA portrait | Free Scatterer 0.0878 tested with an active EVA vessel. All EVA-camera predicates rejected scattering; actual portrait screenshots showed a single kerbal camera image; returned to KSC normally |
| Third-party BurstPQS guard | BurstPQS 1.0.36 tested with KSPBurst and KSPTextureLoader. The guard stopped one early addon, and its flight check found zero BurstPQS behaviours and zero external Harmony patches. Integrated Retooled Burst remains active |
| KerbalFX impact-puff lifetime | Actual installed KerbalFX StopImmediate cleared a live particle system and safely handled a destroyed layer and a null layer; compatibility flight completed |

Matched latest-FAR comparison, 0.17.0.13 with MFI 1.3.0, same craft,
resolution, throttle and route:

| Configuration | Flight FPS | Physics speed | Flight RAM MiB median | Flight VRAM MiB median | CPU % | GPU % | Whole-run RAM MiB peak | Whole-run VRAM MiB peak | Orbit FPS median |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Published 0.18.2 | 25.00 | 95.99% | 7339.52 | 4204.67 | 299.20 | 46.99 | 9939.4 | 5749.1 | 37.53 |
| R6 | 25.00 | 96.81% | 7306.29 | 4107.21 | 299.40 | 46.99 | 8156.2 | 5356.7 | 74.88 |

Both completed all 17 orbital visits, retained all 345 post-launch parts,
returned responsively to KSC and exited normally.

### ShineFix mask residency

R9 uses Retooled's existing validated PNG cache and the same native texture
converter on demand. Both the conversion and asset-loading enumerations
skip masks belonging exclusively to absent integrations. The verified
game lookup restores the original format, dimensions and CPU readability.
Other texture enumerations retain the complete asset tree.

| Warm-cache pad test | Published 0.18.2 | R9 |
| --- | ---: | ---: |
| Loaded ShineFix masks | 673 | 193 |
| Deferred masks | 0 | 480 |
| Working set median, MiB | 7194.9 | 7302.6 |
| Dedicated VRAM median, MiB | 4865.7 | 4342.2 |
| Whole-run working-set peak, MiB | 7416.9 | 7384.1 |
| Whole-run dedicated-VRAM peak, MiB | 5249.6 | 4707.9 |
| Startup, seconds | 27.36 | 28.39 |

The 480 deferred entries represented 417,456,192 bytes of texture data.
The `Moduldess` and `ES1B` masks were absent from the database until
requested. Both matched the reference format, dimensions, mip counts,
readability and SHA-256 of the decoded GPU RGBA pixels. The game returned
to KSC and exited normally. The current menu reports all 29 applicable
Retooled options supported for the tested dependencies. The two retail
KSPCF-specific options are excluded from the applicable count.

### Firefly and Waterfall rendering

An additional matched flight used the same 353-part vehicle and settings,
then tested Waterfall at 1%, 25% and 100% thrust in Kerbin orbit and a
high-speed atmospheric pass at about 43 km. The Firefly comparison uses
the portion of that pass at Mach 6.5 or above.

| Firefly mode | Flight FPS | Plasma FPS | Plasma physics speed | Plasma RAM MiB | Plasma VRAM MiB | CPU % | GPU % |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Managed | 25.00 | 25.01 | 99.66% | 7201.7 | 4068.8 | 319.7 | 69.7 |
| Native depth only | 25.00 | 37.47 | 99.66% | 7187.3 | 4073.5 | 304.0 | 70.1 |
| Native depth and Waterfall batch | 25.00 | 25.00 | 95.88% | 7228.1 | 4069.6 | 297.8 | 60.6 |

The depth-only case recorded 1,000 actual depth scopes and 74,607 omitted
redundant draws. Plumes and plasma remained visible, and all 345 post-launch
parts survived. Waterfall's managed control and native-batch case each had
73 active plume renderers at the three requested thrust values. Their
maximum bounds grew from approximately 1.12 through 5.17 to 11.19.
The combined pilot logged 328,845 batched material writes.

Waterfall-only native batching held 25 FPS but increased flight CPU
from 302.6% to 313.2%, GPU occupancy from 47.4% to 51.4% and working
set from 7,188.4 to 7,245.9 MiB. Managed Waterfall remains the default;
native depth-only is enabled by default on the reviewed stable
Windows/D3D11 Firefly path.

### FAR Maxwell release and scene lifetime

The official FAR 0.17.0.0 release was separately reviewed and run.
Its publication contract combines the original allocation method with
the new recycle lifecycle. Its revised debug mesh is still created only
when requested. The installed MFI version was 1.3.0.

| Matched FAR Maxwell flight | FPS | Physics speed | RAM MiB | VRAM MiB | CPU % | GPU % |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 0.18.2 | 25.00 | 98.00% | 7290.4 | 4203.5 | 309.5 | 49.8 |
| R10 | 25.00 | 95.63% | 7280.1 | 4106.5 | 300.9 | 46.3 |

R10 completed all 17 orbital visits and retained 345 parts. All the FAR
acceleration hooks reported actual use or the reviewed integrated curve
implementation. The FreeIVA transfer trial used the native transfer
fallback with correct assignment and seat. On returning to KSC, the
Alarm Clock scenario was replaced and its unique sprite destroyed.
The FAR worker cleanup recorded one completed sweep and zero incomplete
sweeps. Retooled itself unsubscribes the autopilot and NavBall callbacks,
omits the runway OnLoaded subscription and retains maneuver alarms via
a weak subscriber relay.

### Stock texture residency qualification

The existing portable loading profile remains active. The retail
KSPCF drag-renderer bounds patch is redundant on stable: the native
stock DragCubeSystem obtains MeshFilter.sharedMesh and reads bounds
directly, and separately bakes skinned meshes when required.
The stock texture pipeline uses its own native worker conversion;
Simplex.noise pins the existing permutation and delegates to Retooled's Burst-compiled SimplexNoise.Noise with scalar and AVX2 paths; the old per-worker Simplex-clone patch no longer applies to that computation. The old DDS/PNG scheduler and KSPCF-specific loading routes do not
apply to its normal loading path.

The experimental D3D11 tiled-cache path passed seven sequential
stock startups at 1280x720. The portable control peaked at 3,074 MiB
working set and 1,959 MiB dedicated VRAM; the experimental successes
peaked at 3,060–3,127 MiB RAM and 1,591–1,627 MiB VRAM. However, the
eighth startup stalled during internal-prop compilation before the
main menu. Captured native thread stacks showed the texture-cache
adapter in the NVIDIA/D3D11 driver wait and Unity's main/render
threads also waiting. The prior RC had a similar intermittent stall.
The path remains an explicit research opt-in, so the verified
ordinary stock texture residency remains enabled without this risk.
### Native stock draw and uniform audit

The stock control and three independent native pilots completed a
matched pad fixture containing 16 real point lights, four with
hard shadows. Camera-visible lighting changed with the lights.
All runs stayed at 74.97 median FPS with VSync enabled.

| Pilot | RAM MiB | VRAM MiB | CPU % | GPU % | Work actually replaced |
| --- | ---: | ---: | ---: | ---: | --- |
| Managed control | 3099.24 | 1979.23 | 269.7 | 23.59 | Control |
| Old point-light batch | 3091.94 | 1978.26 | 268.0 | 23.48 | 0 recognized shader pairs, 0 batches |
| Old shadow batch | 3272.53 | 1979.68 | 279.1 | 22.76 | 4 VS and 6 PS matches, 0 accepted draws |
| Uniform audit | 3111.41 | 1978.39 | 254.2 | 23.77 | 0 applicable constant-buffer uploads |

The point-light pass saw 17,851,440 draws without a reviewed shader pair.
Shadow batching saw 17,868,947 draws, added about 173 MiB of working set
and accepted zero. Unity 6 used 30,036,201 writable constant-buffer
Map calls, with zero full or partial UpdateSubresource constant-buffer
uploads. The legacy uniform suppression target is absent in the tested
stable renderer. Native pilots remain excluded from ordinary startup.
With the installed Deferred build, the same fixture confirmed the
DeferredShading path on Camera 00 and Camera ScaledSpace. Both native
pilots are compatible with that shader route and completed the scene
transition. The point-light pilot recognized seven VS and one PS,
queued 73,791 draws and emitted 40,501 batches (zero fallback errors).
The shadow pilot accepted 354,515 draws and emitted 72,700 batches.

| Deferred light fixture | FPS | Physics % | RAM MiB | VRAM MiB | CPU % | GPU % |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Ordinary renderer | 74.98 | 100.03 | 3288.16 | 2130.55 | 183.9 | 12.43 |
| Point-light pilot | 74.97 | 100.03 | 3303.77 | 2091.88 | 191.8 | 12.12 |
| Shadow pilot | 74.97 | 100.08 | 3467.93 | 2091.11 | 184.1 | 12.58 |

These Deferred results establish compatibility, with VSync enabled.
They do not establish a performance gain beyond the verified
draw-count changes. The optional pilots retain their existing
developer controls. The ordinary renderer and Firefly depth route
remain the qualified defaults.
### Final stock route

The R11 Windows candidate and the published 0.18.2 were run individually
with the same stock-only stable installation, 1280x720 settings,
353-part vehicle, 85% throttle, 45 simulated seconds and 17 orbital
visits. Both retained 345 parts, reached Mach 1 at 24.24 s of simulation,
returned to KSC and exited normally. The R11 flight screenshots show
the stock engine effects. All 17 bodies had identical shader and
texture-slot inventories across the two runs.

| Metric | 0.18.2 | R11 |
| --- | ---: | ---: |
| Flight median FPS | 75.06 | 75.06 |
| Physics speed | 99.92% | 99.92% |
| Flight median RAM MiB | 3207.80 | 3150.20 |
| Flight median dedicated VRAM MiB | 1992.80 | 1993.52 |
| Flight CPU % of one core | 313.30 | 305.60 |
| Flight busiest GPU engine % | 17.26 | 16.90 |
| Full-route RAM peak MiB | 3327.05 | 3214.41 |
| Full-route dedicated VRAM peak MiB | 2280.32 | 2229.15 |
| Median orbital FPS | 74.98 | 74.98 |
| Menu startup seconds (1-second samples) | 7.32 | 8.30 |

The final R11 archive was also installed with the restored original
full mod set (FAR 0.16.2 and MFI 1.2.10). A fresh KSC/editor/flight
check reported 29/29 applicable menu options, completed the
compatibility flight, returned responsively to KSC and exited with
code zero. The tested ZIP is identified by SHA-256
`96520337c46b853c8ecf6f463da533c09b293049ecb81bfa2338f2272a5f9b67`.
## Qualification boundaries

The R11 archive changes only the stable Retooled runtime lane. The
0.18.2 retail, Potato and reviewed RC archives are byte-identical.
Windows x64/D3D11 is the runtime-tested stable platform. The portable
heat, drag, terrain, map and lifecycle implementations use managed
fallbacks when native Windows APIs are absent. Linux/macOS runtime
acceptance requires a real installation on those platforms. The
unsupported experimental tiled-cache startup path and shader-specific
pilots are recorded above. The separate retail Potato Mode does not
apply to Retooled.
