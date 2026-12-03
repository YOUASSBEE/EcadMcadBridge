# BRIDGE-000151 — Transform conventions

Status: implemented by `UniversalSeatingPlacementTransformBuilder`.
This document fixes the conventions used by the builder and the shadow harness.

## 1. Frames

| Frame | Definition | Units |
|---|---|---|
| `F_A` | Altium PCB frame, origin at board origin, Z out of the top surface | IU in SDK, mm in Core |
| `F_B` | Bridge board-local frame, outline minimum at (0,0), Z = 0 at mid-plane | mm |
| `F_C` | Component frame, at the component position and orientation | mm |
| `F_M` | Placed model frame, local model coordinates | mm |
| `F_W` | SOLIDWORKS assembly frame after board alignment | m in `MathTransform`, mm in Core |

The builder works entirely in `F_B`, with `F_M → F_B` as input and output.

## 2. Units

- Core matrices are millimetres and degrees.
- `Matrix4x4D` is column-vector, row-major storage, left-to-right composition:
  `A * B` applies `B` first.
- The only mm→m conversion is `SolidWorksTransformConverter`; the builder does not scale.
- STEP is millimetres.

## 3. Matrix layout

`PlacedModelTransform` is a 4×4 row-major matrix:

```
[ R00 R01 R02 Tx ]
[ R10 R11 R12 Ty ]
[ R20 R21 R22 Tz ]
[  0   0   0  1  ]
```

- `R` is the upper-left 3×3 rotation, determinant +1.
- `T` is in millimetres.
- The translation is the model origin in `F_B` when the asset origin is zero.

## 4. Rotation and handedness

- Right-handed frames.
- `R` is taken from the actual placed transform; the builder does not invent a rotation.
- Top and Bottom use the same matrix convention. The only difference is the surface reference and
  the `sign` in the Z equation.
- No extra mirror is introduced. A Bottom transform must be supplied as the actual Altium
  placement; if that is not proven, the status is `OperatorConfirmationRequired`.

## 5. Z solve

Top:

```
p_rot = R · p_seat
t_z = board.TopZMm + gap − p_rot.z
```

Bottom:

```
p_rot = R · p_seat
t_z = board.BottomZMm − gap − p_rot.z
```

- `p_seat` is the primary extractor surface (smallest distance).
- `gap` is the declared gap from the extractor.
- X/Y come from the placed transform; they are not solved.
- Orientation comes from the placed transform; it is not solved.

## 6. Seating normal direction

- Top: the seating face normal must oppose `(0,0,+1)` → `n.z < 0` in `F_B`.
- Bottom: the seating face normal must oppose `(0,0,−1)` → `n.z > 0` in `F_B`.
- The extractor enforces this; the builder trusts the extractor result and does not re-detect.

## 7. Anti-double-application

1. `ModelState.Dz` is inside the extractor's placed geometry; the builder never adds it again.
2. `StandoffHeight` is never a Z term in the builder. It only appears inside the extractor's gap
   provenance.
3. Component rotation is already in `R`; the builder does not rotate by the component angle again.
4. `AssetOriginLocalMm` is applied once, as `T(−assetOrigin)` after `R`.
5. The board surface is `F_B`; no board-alignment translation is applied by the builder.

## 8. Worked examples

### P1 (contact, operator-confirmed)

- Actual placed transform Z: `0.75700118`.
- Extractor primary surface: local `p_seat.z = 0.05`, gap `0`.
- `t_z = 0.80700118 + 0 − 0.05 = 0.75700118`.
- Residual `0`.

### L1 (declared physical gap)

- Actual placed transform Z: `1.03240078`.
- Extractor primary surface: local `p_seat.z = −0.2`, gap `0.0253996`.
- `t_z = 0.80700118 + 0.0253996 − (−0.2) = 1.03240078`.
- Gap residual `0`; gap is preserved, not compensated.

### C34 (Bottom, shadow only)

- Actual placed transform Z: `−0.80700068`.
- Extractor primary surface on the bottom, gap `0`.
- `t_z = −0.80700118 − 0 − p_rot.z`; the actual rotation maps the local face to the bottom.
- The formula reproduces the placed transform, but the actual Altium `FlippedOnLayer` semantics
  are not independently proven → `OperatorConfirmationRequired`, not `Validated`.

## 9. Residual definitions

| Residual | Definition |
|---|---|
| `XResidualMm` | `solved.Tx − reference.Tx` |
| `YResidualMm` | `solved.Ty − reference.Ty` |
| `ZResidualMm` | `solved.Tz − reference.Tz` |
| `OrientationResidual` | max `|solved.R[i,j] − reference.R[i,j]|` |
| `SeatingResidualMm` | max `|mappedZ − (surfaceZ ± distance)|` over all surfaces |
| `GapResidualMm` | `|measuredGap − declaredGap|` |

Reference is the existing production transform when supplied; otherwise the residuals are reported
against the actual placed transform used as input.

## 10. What the builder refuses

- Unknown or ambiguous seating.
- Invalid placed transform.
- Unknown coordinate system / units (extractor-level).
- Missing PCB reference.
- Unconfirmed Bottom transform (`OperatorConfirmationRequired`).
- Asset mismatch.
- Residual above category tolerance.
- Any request that would require a designator-specific correction.
