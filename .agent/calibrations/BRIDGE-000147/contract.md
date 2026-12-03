# BRIDGE-000147 — Universal Altium-Derived Component Seating Contract

**Status:** partial (contract and 130-component audit complete; 9 components need operator confirmation, 3 geometryless, 2 basic models).
**Production:** disabled. No placement formula, representation plan, identity schema or Bottom placement was changed.

## 1. Principle

A component is placed so the **actual seating surface of its placed Altium 3D model**
coincides with the PCB surface it contacts in Altium 3D.

The seating surface is a geometric property of the placed model. It is **not**
derived from:

- bounding box;
- STEP origin;
- `StandoffHeight` / `OverallHeight`;
- Designator-specific offsets;
- a visually plausible Z.

## 2. Source taxonomy

| Source | Meaning |
|---|---|
| `AltiumProvided` | Component position/rotation/side/footprint, body/model metadata, pad/hole data read from Altium. |
| `AltiumModelDerived` | Seating faces and placement computed from the placed STEP geometry and the Altium component transform. |
| `OperatorConfirmed` | Contact plane confirmed by the operator; P1–P5 and T1 final transforms in BRIDGE-000146 are the current fixtures. |
| `Unknown` | No usable body/geometry or an ambiguous result; automatic placement is blocked. |

## 3. ComponentPlacement

Fields:

`boardComponentId`, `designator`, `footprintId`, `pcbRevision`, `boardSide`,
`componentPosition`, `componentOrientation`, `modelAssetId`, `modelTransform`,
`modelLocalCoordinateSystem`, `globalTransform`, `sourceProvenance`,
`validationStatus`.

- `componentPosition`: PCB-frame x/y, Altium IU/mm; board-local = position − board origin.
- `componentOrientation`: Altium rotation and side; Bottom uses the actual Altium
  transform, not a simplified mirror.
- `modelAssetId`: SHA-256 of the placed STEP/model asset (or stable model hash for
  non-STEP).
- `modelTransform`: placed model state. The exported placed body is already in the
  component frame, so the model-to-component transform is identity for that body.
- `globalTransform`: `T_component = Translate(componentPosition) * Rz(componentRotation) * SideTransform(side)`.
  X/Y and orientation come from Altium; Z is solved from the seating plane.

## 4. ComponentSeatingGeometry

Fields:

`geometrySource`, `localCoordinateSystem`, `seatingSurfaceDescription`,
`supportSurfaces`, `surfacePosition`, `surfaceOrientation`, `sourceModelSurfaceRef`,
`positionRelativeToPcb`, `method`, `confidence`, `residualMm`.

A component may have:

- one flat seating face;
- multiple separate support pads;
- multiple contact faces;
- a complex base;
- multiple bodies;
- multiple 3D models.

The contract does **not** assume a single horizontal plane. It collects every
distinct planar face whose plane lies on the board surface and whose normal opposes
the board normal.

## 5. Transform contract

Inputs: Altium PCB coordinates (IU/mm), board origin from
`IPCB_Board.GetState_XOrigin/YOrigin`, component position/rotation/side, placed model
geometry in the component frame.

1. Build `T_component` from component position, rotation and actual side transform.
2. Transform model faces into the PCB frame.
3. Select planar seating faces on the board surface:
   - Top: `Z = +0.80700118`, face normal `−Z`;
   - Bottom: `Z = −0.80700118`, face normal `+Z`.
4. Solve translation Z from a seating-plane point:
   `t_z = boardSurfaceZ − (R_component * p_seat).z`.
5. X/Y and rotation come from Altium; no designator constants.

`StandoffHeight` is retained as metadata/provenance only. It is not a universal Z
source: P1–P5 and T1 are counterexamples where `|StandoffHeight|` put the body
bottom on the board while the actual contact plane was a local seating face.

## 6. Validation statuses

| Status | Meaning | Auto placement |
|---|---|---|
| `Validated` | Exactly one distinct seating face at the board surface. | allowed |
| `ValidatedWithMultipleSeatingSurfaces` | Two or more distinct seating faces/pads at the board surface. | allowed |
| `OperatorConfirmationRequired` | No face at the board surface, basic/non-STEP model, or ambiguous geometry. | blocked |
| `Unknown` | No usable body/face (e.g. geometryless). | blocked |
| `Blocked` | Identity/API/geometry failure. | blocked |

## 7. 130-component audit

Audit source: Altium component data + package `models.json` + actual SOLIDWORKS
BRIDGE-000146 face geometry, all components transformed with their full parent
hierarchy.

| Status | Count |
|---|---:|
| Validated | 2 |
| ValidatedWithMultipleSeatingSurfaces | 116 |
| OperatorConfirmationRequired | 9 |
| Unknown | 3 |
| Blocked | 0 |

Top: 112 components — 2 Validated, 98 multiple, 9 operator, 3 Unknown.
Bottom: 18 components — 18 multiple, same principle.

Controls:

| Component | Faces | Contact Z | Residual |
|---|---:|---:|---:|
| P1–P5 | 2 each | 0.80700118 | 0 |
| T1 | 1 | 0.80700118 | 0 |
| J1/J2 | 4 each | 0.807002 | ≤1e-6 mm |

Operator confirmation required:

- L1, U1, U4, U6, U10, UA1, UA2 — nearest horizontal face is **0.0254 mm above**
  the board top (1 mil). This may be a deliberate solder/standoff gap; it is not
  assumed.
- L2, T2 — basic 3D models (`SMD3x3(1212)`, `PA0173NL`) with no STEP body; a
  face-level seating surface cannot be derived from STEP.

Unknown: C3, C4, C5 — geometryless logical occurrences, no 3D body.

## 8. THT

THT is an additional check, not a separate positioning mechanism.

- P1–P5: two pin-tip faces at the component minimum Z match the Altium pad
  board-local origins with residual **≤7×10⁻⁶ mm**; hole size 1.399997 mm.
- T1: BRIDGE-000141 confirms 5 pin centers vs 5 Altium THT pads within
  **0.021 mm**; holes 1.2/1.5 mm.
- No fake pins or drill-center corrections are introduced.

## 9. Bottom

All 18 Bottom components were audited with the same face/plane rule and classify as
`ValidatedWithMultipleSeatingSurfaces`. Bottom production placement remains
**disabled**; this is analysis only.

## 10. Altium API findings

Documented and used: `IPCB_ComponentBody.GetStandoffHeight/GetOverallHeight/GetBodyProjection/GetModel`,
`IPCB_Model.GetState/GetOrigin/GetState_ModelType/GetEmbed/GetDataSize/ExportToStep`,
`IPCB_Component.GetState_Rotation/GetState_Layer/GetState_FlippedOnLayer/GetState_ModelHash/GroupIterator`,
`IPCB_Board.GetState_XOrigin/YOrigin`, `IPCB_Pad` position/hole, board 3D exporter
(SDK ledger C-104, C-110, C-114, C-115, C-116, C-119, C-121, C-122).

Altium does **not** provide a ready-made face-level seating surface. The seating
geometry is `AltiumModelDerived` from the placed STEP/model geometry and the
component transform. `IPCB_Model.GetDataHash("SHA256")` is not supported; use
`GetState_ModelHash`. Placed-body `GetState` already includes component rotation;
do not apply the component rotation twice.

## 11. Migration plan

1. Add contract records to Core without production activation.
2. Implement a seating-surface extractor over placed STEP geometry and transforms.
3. Make placement solve Z from the seating plane; keep X/Y/orientation from Altium.
4. Carry provenance and validation status through the representation manifest.
5. Preserve P1–P5/T1 operator-confirmed transforms as regression fixtures.
6. Block auto placement for `OperatorConfirmationRequired`/`Unknown`/`Blocked`.
7. Keep Bottom production disabled until separate qualification.
8. Add 130-component and THT/pad regression tests before activation.

## 12. Limitations

- Altium angled/raytraced 3D render needs the optional `eda-agent[render3d]` path
  tracer (not installed); Altium top/bottom flat renders and SOLIDWORKS 3D views
  are provided.
- 9 operator-confirmation cases and 3 geometryless cases remain intentionally
  blocked for auto placement.
- No Repeat Sync was run; no production placement was changed.

Full data: `seating-audit.json`, `tht-audit.json`, `contract.json`,
`api-research.json`, `screenshots.json`.
