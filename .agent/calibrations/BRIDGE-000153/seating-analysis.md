# BRIDGE-000153 — Seating surface analysis

Status: read-only probe of the Top-only assembly. No transform was changed by this probe.

## 1. Why the body can look "floating"

A component does not always rest on its body bottom. SMD parts rest on leads/pads; THT parts
rest on a body standoff or on the board around the pins. The body underside can therefore be
above the board while the part is correctly seated on its contact faces.

The probe therefore finds the **lowest downward-facing face cluster** in assembly coordinates,
not the bounding-box minimum and not the body underside.

## 2. Method

1. For each sidecar occurrence, get the live `Component2` and its total transform.
2. Resolve lightweight components and get all solid bodies (`IPartDoc.GetBodies2`).
3. Tessellate every face (`IFace2.GetTessTriangles`).
4. Transform vertices from part metres to assembly millimetres.
5. Keep triangles whose normal points down (`normal.Z < -0.9`).
6. Record the minimum Z of those triangles = actual contact plane.
7. Separately record the minimum Z of downward triangles with area ≥ 0.01 mm² = large/body face.
8. Compare both to the board top `0.80700118 mm`.

- `minDownGap` is the real contact gap (leads/pads/body).
- `largeDownGap` is the body underside gap; it is **not** the seating plane when leads exist.

## 3. Result

`seating-probe.json`, 109 Top components:

| Status | Count |
|---|---:|
| contact (a downward face is on the board) | 102 |
| confirmed physical gap 0.0254 mm | 7 |
| floating (no contact face) | 0 |
| sunk | 0 |
| unknown | 0 |

### 3.1 Seven confirmed gaps

`L1, U1, U4, U6, U10, UA1, UA2` — the **lowest** downward face is `0.0254 mm` above the board.
There is no lower face. This is the BRIDGE-000148 physical gap. It is below visual resolution
but is real in the model and preserved by the placement contract.

### 3.2 Q5 / Q6

- `minDownGap = 0.000001 mm` → the three SOT-323 leads touch the board.
- `largeDownGap = 0.175001 mm` → the body underside is 0.175 mm above.
- This is the **actual SOT-323 geometry**: the part rests on its three leads, not on the body
  underside. Lowering the body by 0.175 mm would sink the leads into the board.
- BRIDGE-000147 also lists exactly three contact faces at the board for Q5/Q6.

### 3.3 All other Top components

A downward contact face is at the board (within 1 µm). Their body underside is therefore seated
or has lead/pad geometry smaller than 1 µm.

## 4. Answer to "which surface does the part lie on"

The seating surface is the **lowest cluster of downward-facing contact faces**:

- for SOT-323 Q5/Q6: the three leads at the board, not the body underside;
- for the seven gap components: the nearest body face at 0.0254 mm (no lower contact face);
- for the rest: the lowest pad/lead/body face at the board.

## 5. Options

1. **Preserve the confirmed 0.0254 mm gap** for the seven components (current contract). They
   remain 25.4 µm above; this is the model's physical gap.
2. **Seat the seven on the board** by lowering them 0.0254 mm in the test assembly. This
   overrides BRIDGE-000148 for the test artifact only; it is not a production change.
3. **Do not lower Q5/Q6** by the 0.175 mm body gap: their leads are already on the board and
   lowering them would sink the leads.

A decision is required before changing the assembly.

## 6. Operator decision (2026-12-04)

The operator chose to **preserve the confirmed 0.0254 mm gap**. No transform was changed and the
assembly remains as verified. The seven components are intentionally 25.4 µm above the board;
Q5/Q6 remain seated on their leads with the body 0.175 mm above, as the STEP geometry requires.
