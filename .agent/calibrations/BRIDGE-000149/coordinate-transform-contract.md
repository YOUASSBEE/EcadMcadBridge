# BRIDGE-000149 — Coordinate Transform Contract

Status: design contract. No implementation change in BRIDGE-000149.

This document fixes the frames, units, transforms and verification criteria for the universal seating builder. Every future implementation PR must reference this file. If a value here changes, the change is an ADR, not a code edit.

## 1. Frames

| ID | Frame | Origin | Axes | Units | Producer |
|---|---|---|---|---|---|
| `F_A` | Altium PCB | `IPCB_Board.GetState_XOrigin/YOrigin`, Z = 0 at board mid-plane | X right, Y up, Z out of the top surface | IU in the API, mm in Core | Altium |
| `F_B` | Bridge board-local | Outer-contour minimum `(minX, minY)`, Z = 0 at mid-plane | parallel to `F_A` | mm | `BoardOutlineBounds` |
| `F_C` | Component | component position on the board, Z = 0 at mid-plane | rotated by component rotation; side transform as actually placed | mm | Altium placement |
| `F_M` | Placed model | model origin, after `ModelState` | placed model axes | mm (STEP) | Altium / STEP |
| `F_S` | STEP file | AP214 file origin | right-handed | mm | SDK export |
| `F_W` | SOLIDWORKS board/assembly | imported board origin after alignment | right-handed | m in `MathTransform`, mm in Core | `BoardPlacementTransformBuilder` |
| `F_P` | SOLIDWORKS part | part origin | right-handed | m in API | STEP import |

Relations:

- `F_B = T(-minX, -minY, 0) · F_A`
- `F_C` is `F_B` translated to the component position and rotated by the component rotation, then flipped by the **actual** side transform.
- `F_M` is `F_C` after the placed model state. For the current Altium export the exported body is already in `F_C`; the implementation must still carry an explicit model transform rather than assume identity.
- `F_S` and `F_P` are treated as identity-aligned by the import pipeline; this is verified per asset, not assumed globally.
- `F_W = T_board · F_B`, where `T_board` comes from `BoardPlacementTransformBuilder` (XY origin and measured top surface at `thickness/2`).

## 2. Units

| Quantity | Unit | Note |
|---|---|---|
| Altium coordinates | IU | 1 IU = 2.54 nm = 2.54 × 10⁻⁶ mm |
| Core matrices | mm, degrees | `Matrix4x4D` is column-vector, right-handed |
| STEP | mm | AP214 |
| SOLIDWORKS `MathTransform` | m | translation divided by 1000 on write, multiplied on read |
| Rotation | degrees in Core | converted to basis terms, never to a second angle convention |

There is exactly **one** unit boundary: `SolidWorksTransformConverter` (mm ↔ m). No other layer may scale lengths.

## 3. Per-stage transforms

| Stage | Input transform | Output transform | Frame | Data source | Verification |
|---|---|---|---|---|---|
| S1 snapshot | — | `T_A→B` | `F_A`→`F_B` | outline min, component position | `T_A→B` is a pure translation; board outline closes |
| S2 model metadata | — | `T_C→M` (model state) | `F_C`→`F_M` | `IPCB_Model.GetState`, `GetOrigin`, `GetRotation` | finite; exactly one application of `Dz` |
| S3 STEP export | `T_C→M` | `F_S` content | `F_C`/`F_S` | `SaveModelToFile` / `ExportToStep` | asset SHA-256; exported body bounds reproduce the Altium body |
| S4 seating extract | `T_B→C`, `T_C→M`, local faces | `p_seat` (local), `n_seat`, `gap` | `F_M` and `F_B` | placed model faces + board surface | residual `d_min − (standoff + dz + localMin)` within tolerance |
| S5 transform solve | `p_seat`, `n_seat`, `gap`, placement | `T_B→M` | `F_M`→`F_B` | Altium placement + extractor | every seating surface residual ≤ tolerance; determinant +1; rigid |
| S6 convert | `T_B→M` | `T_W→P` | `F_W`→`F_P` | `SolidWorksTransformConverter` | round-trip residual ≤ 1e-9 mm |
| S7 insert | `T_W→P` | occurrence transform | `F_W` | `AddComponents3` | readback equals expected |
| S8 persist | occurrence transform | `AppliedTransform` | `F_W` | sidecar | byte-for-byte on save/reopen |
| S9 reopen | sidecar | resolved component | `F_W` | `GetID`/`GetComponentByID` | 130/130 entities, 131/131 identities |

## 4. Rotation and side

### 4.1 Model state

`R_model = Rz(rz) · Ry(ry) · Rx(rx)` applied as an intrinsic X→Y→Z sequence, matching the current `StateRotation`.

`Dz` is a translation along the model Z axis. It is applied **once**:

```
T_C→M = T(0, 0, dz) · Rz(rz) · Ry(ry) · Rx(rx)
```

The legacy builder normalizes `rz` by removing component rotation for `PlacedBodyEffective`. The universal builder must use the **placed effective** state without re-adding component rotation, or use the raw state without normalizing. Both are valid only if the choice is explicit and tested. The contract fixes: **use the placed effective model frame; component rotation is not applied twice.**

### 4.2 Top side

```
R_side = I
surfaceZ = +thickness/2   (F_B)
surfaceNormal = (0, 0, +1)
seatingNormal must satisfy dot(n_seat, surfaceNormal) < 0
```

### 4.3 Bottom side

```
R_side = actual Altium bottom flip from the placed body
surfaceZ = -thickness/2
surfaceNormal = (0, 0, -1)
seatingNormal must satisfy dot(n_seat, surfaceNormal) < 0
```

`RotX(180)` is **not** the contract. It is one special case of many possible Altium flips. Until the actual bottom transform is proven by SDK/runtime research (open question OQ-01), Bottom remains disabled and this row is design-only.

## 5. Seating solve

Given one seating surface with local point `p_seat` and local normal `n_seat`, and component rotation/side transform `R`:

```
p_rot = R · p_seat
```

Top:

```
t_x, t_y = model origin in F_B (Altium)
t_z      = surfaceTopZ + gapMm - p_rot.z
```

Bottom:

```
t_z = surfaceBottomZ - gapMm - p_rot.z
```

where `gapMm ≥ 0` is the declared physical gap:

- `gapMm = 0` for physical contact;
- `gapMm = standoff + dz + localMin` only when the extractor confirms it and records provenance (`ConfirmedPhysicalGap`);
- `gapMm` is never inferred from a desired result and never rounded.

Global transform:

```
T_B→M = T(t_x, t_y, t_z) · R · T(-assetOrigin)
```

For multiple seating surfaces, the same `T_B→M` is evaluated against every surface. If a single rigid transform cannot place all surfaces on their contact planes within tolerance, the component is `Blocked` with `SEAT-013`. Surfaces are never collapsed into a synthetic plane that does not exist on the model.

## 6. Verification criteria

| Check | Criterion |
|---|---|
| Rigid transform | finite, determinant +1, invertible |
| Single seating face | residual ≤ 1e-5 mm |
| Multiple seating faces | max residual ≤ 1e-5 mm, surfaces distinct in XY |
| Physical gap | `|gap_actual − gap_declared| ≤ 1e-6 mm` |
| Operator-confirmed controls | translation ≤ 1e-9 mm for P1–P5, T1, J1/J2 |
| Rotation basis | max term difference ≤ 1e-9 |
| Round-trip mm↔m | ≤ 1e-9 mm |
| Readback after insertion | `SolidWorksTransformConverter.Measure` translation ≤ 1e-6 mm |
| Save/Reopen | identity 131/131, transform 130/130 |
| Repeat Sync | NoOp, zero changes |

Tolerances are derived from arithmetic precision and source geometry precision, not chosen to make a test pass. A component whose residual exceeds its category tolerance is a diagnostic, not a tolerance change.

## 7. Anti-double-application rules

1. `ModelState.Dz` appears only in `T_C→M`.
2. `StandoffHeight` never appears in a Z equation; it appears only inside a validated `gapMm` provenance.
3. Component rotation is applied only in `R_side`/`R`, not again in the model state.
4. `BoardPlacementTransformBuilder` translation is applied only once, when converting the board from `F_B` to `F_W`.
5. `SolidWorksTransformConverter` is the only mm→m conversion.

Each rule gets a dedicated test in the implementation PRs.

## 8. Worked control: P1 and L1

P1 (physical contact, operator-confirmed):

```
seating face z in F_B = 0.80700118
localSeatingOffset = 0.05, gap = 0
t_z = 0.80700118 - 0.05 = 0.75700118
```

L1 (declared physical gap):

```
standoff = 0.0127, dz = 0.2126996, localMin = -0.2
gap = 0.0254
p_seat.z = localMin = -0.2
t_z = 0.80700118 + 0.0254 - (-0.2) = 1.03240078
```

Both reproduce BRIDGE-000146. That is the acceptance test for the builder: it must not "fix" either value.
