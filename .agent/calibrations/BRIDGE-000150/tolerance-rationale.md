# BRIDGE-000150 — Tolerance rationale

Status: implemented defaults in `SeatingToleranceProfile`. No production placement change.

BRIDGE-000149 fixed the contract; this task implements it. Every tolerance below is tied to the
precision of the source that produced it, not to a value chosen to make a test pass.

| Setting | Default | Source / justification |
|---|---:|---|
| `ContactToleranceMm` | 1e-4 | BRIDGE-000149 default. Treats 0.1 µm as contact; 500× below the smallest confirmed gap (0.0254 mm). |
| `SurfaceClusterToleranceMm` | 1e-5 | Same-plane tolerance for STEP planar faces and double arithmetic. 10 nm is far below any manufacturing or tessellation relevance. |
| `ContactBandToleranceMm` | 0.02 | BRIDGE-000147 used `planeToleranceMm = 0.02` and reproduced 116 multi-surface components, including caps whose pads measure 0.807/0.819/0.827 mm. The extractor uses the same band only for **support** faces above the nearest contact plane; it does not use it to call a gap contact. |
| `PlaneFitToleranceMm` | 1e-5 | Maximum accepted planarity residual for a supplied planar face. A face outside this is `SEAT-015`, not silently accepted. |
| `GapProvenanceToleranceMm` | 1e-6 | `standoff + dz + localMin` is a sum of three Altium/geometry doubles. The seven BRIDGE-000148 cases reproduce the measured gap exactly at this tolerance. |
| `MaxAcceptedGapMm` | 0.05 | About 2× the largest confirmed physical gap (0.0254 mm). A larger gap is not automatically a physical gap; it needs an operator decision. |
| `AngleToleranceDeg` | 1e-3 | A seating face normal must oppose the board normal. Planar STEP faces satisfy this exactly; a tilted face is rejected rather than averaged into the plane. |
| `MinAreaMm2` | 0 | No area filtering by default. Callers may raise it for a specific geometry source. |

## What the extractor does not do

- It does not use `StandoffHeight` as a Z height. It appears only inside a verified gap provenance.
- It does not use the bounding-box minimum as a seating surface.
- It does not round a gap to zero or compensate it.
- It does not apply a single tolerance to all source types; the profile is explicit per extraction.

## Tolerances used by the tests

| Group | Tolerance | Why |
|---|---:|---|
| P1–P5, T1, J1/J2, C1/C10/U3, L2/T2, U9, C34 | 1e-6 mm position; 9 digits for gap | Fixtures are built from exact doubles via inverse rigid transforms. |
| Seven confirmed gaps | 1e-9 mm | `standoff + dz + localMin` and the transformed surface must agree to double precision. |
| Geometryless / unavailable identity | exact | Identity is a string/count check. |
| Fail-closed codes | exact code presence | Diagnostics are part of the contract. |
| Determinism | exact serialized equality | Same input must produce the same result. |
