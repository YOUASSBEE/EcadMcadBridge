# BRIDGE-000150 — Surface identity contract

Status: implemented in `ComponentSeatingExtractor.ComputeSurfaceId`.

## Rule

A seating surface identity is a content hash, not a body or face ordinal:

```
surfaceId = lowerhex(SHA-256(
    assetSha256 | surfaceKey | planePointLocal(X,Y,Z) | planeNormalLocal(X,Y,Z) | area
))[0..15]
```

- Coordinates and area are rounded to 1e-6 mm before hashing; `area` is `na` when unavailable.
- `surfaceKey` is an optional durable key supplied by the geometry source. When present it
  participates; when absent the local geometry itself is the key.
- `bodyOrdinal` and `sourceFaceIndex` are **not** part of the hash. They are transient ordering
  data and may change after re-export or re-open.
- The asset SHA binds the identity to the exact exported model, so the same local face in a
  different model cannot collide.

## Properties

| Property | Guarantee |
|---|---|
| Stable across body reordering | Yes, no ordinal in the hash. |
| Stable across component movement/rotation | Yes, only local geometry is hashed. |
| Stable across repeated extraction | Yes, deterministic rounding and SHA-256. |
| Changes when the model asset changes | Yes, asset SHA is the first component. |
| Changes when the local face geometry changes | Yes. This is intentional: a changed face is not the same seating surface. |
| Stable when the source has no reliable face identity | The geometry hash stands in; if the geometry is not reproducible, the id changes and the diagnostics must show it. The ordinal is never used to hide that. |

## Operator confirmation

`OperatorSeatingConfirmation.SurfaceId` must equal a computed surface id, or it must name a
completely specified plane. The confirmation is scoped to:

`componentId + pcbRevision + assetSha256 + surfaceId`

It is never global, never changes a tolerance and never overrides a hard contract error
(`SEAT-003…SEAT-008`).

## Why not body ordinal

BRIDGE-000149 explicitly rejected body ordinal as durable identity. A body can be re-ordered,
split or merged by a re-export; the face itself is the only stable geometric object. The
implementation therefore records `BodyOrdinal` for provenance/debugging and exposes
`SurfaceId` for identity.
