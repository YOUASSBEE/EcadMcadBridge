# BRIDGE-000149 — Risk Register

Status: planning. Scale: severity (S1 critical … S4 low), likelihood (high/medium/low).

| ID | Risk | Sev | Lik | Impact | Mitigation | Rollback |
|---|---|---|---|---|---|---|
| R-01 | Exported STEP differs from the Altium model actually shown in 3D | S1 | low | All placement wrong for that body | Hash-bound asset (`assetSha256`, model hash); re-export on mismatch; `SEAT-007` fail-closed | Keep legacy path; no activation |
| R-02 | Seating face detected on tessellation drifts by more than the fit tolerance | S2 | medium | Wrong Z for a component | Prefer B-Rep planar faces; plane-fit tolerance; residual diagnostic; compare with 146 | Block the component, keep legacy |
| R-03 | Basic 3D model has no native STEP faces | S2 | medium | L2/T2/T1-style components cannot be extracted | Use the exact Altium-exported STEP already in the package; record `geometryAvailability` separately | Keep BRIDGE-000148 status; no new model |
| R-04 | Physical gap mistaken for an error and zeroed | S1 | medium | 7 components shift by 25.4 µm, 146 fixture broken | `gapMm` + provenance; tests that forbid compensation; regression locks 0.0254 | Revert activation; legacy exact |
| R-05 | Multi-body / multi-model components cannot share one rigid transform | S2 | medium | Partial or wrong placement | `SEAT-013`; never partially place; per-body candidate report | Block the component |
| R-06 | Actual Altium Bottom transform is not `RotX(180)` | S1 | high | All 18 Bottom wrong if activated | Keep Bottom disabled; OQ-01 SDK/runtime proof before Stage D | Bottom stays disabled |
| R-07 | Component rotation applied twice (normalisation vs raw state) | S1 | medium | Rotation off by component angle | Single `T_C→M`; explicit `PlacedBodyEffective`; dedicated test | Block; revert activation |
| R-08 | `Dz`/`StandoffHeight` applied twice | S1 | medium | Z drift | Anti-double-application rules; tests | Revert |
| R-09 | Unit boundary duplicated (mm↔m in more than one place) | S2 | low | 1000× offsets | Single converter; round-trip test | Revert |
| R-10 | Fail-closed blocks a whole assembly because of one component | S2 | medium | Sync unusable | Per-component status; geometry-unavailable/Geometryless never block | Disable activation |
| R-11 | Manual confirmation silently becomes a global rule | S2 | medium | Contract erosion | Scope to component/revision/asset; stored provenance; no tolerance change | Revoke the scoped record |
| R-12 | Identity loss on migration | S1 | low | Duplicate/orphan bodies | Keep GetID ↔ GetComponentByID; no ReplaceReference; Save/Reopen 131/131 | Restore 146 Assembly/sidecar |
| R-13 | Ownership confusion with open user documents | S2 | medium | User work closed or overwritten | `SW-SYNC-CLEANUP-STATUS`; never close user documents; Bridge-owned vs user tracking | Stop run; restore from backup |
| R-14 | RPC/COM loss during a runtime run | S2 | medium | Corrupt partial state | Preflight; stop COM calls on RPC loss; no process kill; checkpointed apply | Restore from hashed fixture |
| R-15 | Representation plan change during migration | S1 | low | Package incompatibility | Frozen in 149; new fields backward compatible | Revert PR |
| R-16 | Regression tolerance chosen to pass rather than derived | S2 | medium | Hidden drift | Tolerance rationale in `regression-matrix.json`; review gate | Reject PR |
| R-17 | Preview and Sync disagree | S1 | medium | Preview lies | Same decision function; fingerprint; preview/apply test | Disable activation |
| R-18 | Bottom THT lead-to-pad misalignment | S2 | high | Connector collision | THT checks in the matrix; 0.021–0.025 mm gate; Bottom disabled | Keep disabled |
| R-19 | Performance of face extraction on 130 components | S3 | medium | Slow preview | Geometry cache; per-component laziness; reuse imported triangles | N/A |
| R-20 | Old assets/backups deleted during cleanup | S2 | low | Lost evidence | Stage E only; no deletion in 149; explicit approval | Restore from backup |

## Top-3 watch list

1. **R-04 (gap zeroed)** — the single most likely way to silently break the confirmed assembly.
2. **R-06 (Bottom flip)** — the reason Bottom must not be activated by this plan.
3. **R-17 (Preview/Sync divergence)** — the reason both paths must call one decision function.

## Rollback summary

- Stage A/B: no production artefact touched; nothing to roll back.
- Stage C: activation flag returns Top to legacy.
- Assembly: work on a copy; the confirmed 146 Assembly and sidecar are hashed fixtures.
- PR: revert the activation PR only; contracts and tests stay.
- Data: never delete assets or backups.
