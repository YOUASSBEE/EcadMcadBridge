---
id: BRIDGE-000115
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-03T11:15:00+03:00
updated: 2026-12-03T11:15:00+03:00
base: source
branch: agent/BRIDGE-000115-schema2-bottom-acceptance
commit: 6693b7b
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/78
related: [BRIDGE-000114, BRIDGE-000113, BRIDGE-000112, BRIDGE-000024]
---

# BRIDGE-000115 — Schema 2.0 qualification and Bottom placement acceptance

## 1. Итог

**Task status: `passed` for the schema/engine/evidence scope. Production activation
is not performed.**

- Schema 2.0 implemented as a versioned record, canonical ID, validator,
  catalog and explicit 1.1.0/2.0.0 version dispatch.
- Four schema 2.0 records are qualified: CAP, RES, SOD323, WDFN-8(2x2).
- All **18/18 Bottom components** pass the production-builder preflight:
  `requestCount=18`, `planValid=true`, `errors=0`.
- The production builder now has an explicit, gated Bottom engine using the
  BRIDGE-000114 body-centre contract. Default behavior is unchanged and
  fail-closed: `enableBottomPlacement=false`, no catalog, `SW-PLC-006`.
- Top placement regression is unchanged: all existing Top tests pass; independent
  Top body-box fixtures are within 5.2e-6 mm.
- Activation recommendation is recorded separately; global D-024 acceptance state
  was not changed.
- Original PCB SHA-256 unchanged:
  `0B3D67B6144AA7D766C850DAA797287319CA17AAB8345BE4557BD0D8807D167F`.

## 2. Schema 2.0 implementation

Files:

- `src/EcadMcadBridge.Core/Placement/FootprintCalibrationRecordV2.cs`
- `src/EcadMcadBridge.Core/Placement/BottomTransformContract.cs` (BRIDGE-000114)
- `tests/EcadMcadBridge.Core.Tests/FootprintCalibrationV2Tests.cs`

Implemented:

- `FootprintCalibrationRecordV2` with:
  canonical 3×3 model rotation, Euler provenance, body centres, footprint/model
  origins, Top/Bottom 4×4 transforms, PCB surface, landmark/save-reopen
  evidence, provenance, relationships.
- `FootprintCalibrationV2Json`:
  canonical `calibrationId` over fixed fields, validation of SHA-256 identities,
  rotation orthonormality/determinant, rigid transforms, surface consistency,
  landmark tolerance `0.001 mm`, save/reopen, provenance and status.
- `FootprintCalibrationCatalog`:
  qualified-only runtime match by `(footprint, STEP SHA-256, bodyOrdinal)`.
- `FootprintCalibrationVersionReader`:
  explicit `1.1.0` / `2.0.0` dispatch; unknown versions are rejected without
  downgrade.
- `FootprintCalibrationRecordV2` does not silently migrate or reinterpret the
  existing 1.1.0 records.

Record IDs:

| Footprint | Schema 2.0 record ID |
|---|---|
| CAP 0402_1005 | `17a4e82f8740aa842497d592fae3845364eb2f00bc8e9a155774ccb8dbe25924` |
| RES 0402_1005 | `edc9e025aab8f255cfc289cdd7f814b7e1d940afb25031241b224412e7348d88` |
| SOD323 | `740399cc5676f1a14cf079f540b5adf4bcf51110d862c0b08d049581393ae4c3` |
| WDFN-8(2x2) | `e1c4eb72341b0f9d791a7d7fd4a133531bfeebf0cf54566f1e7baaad239d0656` |

## 3. Calibration records and provenance

Records: `.agent/calibrations/BRIDGE-000115/records/`.

| Footprint | Status | Relationship |
|---|---|---|
| CAP 0402_1005 | qualified | preserves BRIDGE-000112 CAP record |
| RES 0402_1005 | qualified | corrects/supersedes BRIDGE-000112 RES record |
| SOD323 | qualified | preserves BRIDGE-000112 SOD record |
| WDFN-8(2x2) | qualified | new research/production-candidate record |

All records use the exact PcbLib SHA-256 and STEP SHA-256 from BRIDGE-000112/113/114.
No original BRIDGE-000112 record was overwritten or silently migrated.

## 4. Named landmarks

Evidence: `.agent/calibrations/BRIDGE-000115/named-landmarks.json`.

The supported SOLIDWORKS API exposes body bounds/vertices but not stable named
STEP vertex IDs. The documented limitation is recorded in the evidence file. The
independent reference is the eight extremal body-box corners of the exact STEP
asset, which are non-collinear and independent of the calibration offsets.

Max residual after transform and after Save/Reopen:

| Footprint | Max residual | Reopen max |
|---|---:|---:|
| CAP 0402_1005 | 0.0000042429 mm | 0.0000038 mm |
| RES 0402_1005 | 0.0000015704 mm | 0.00000128 mm |
| SOD323 | 0.0000003429 mm | 0.00000034 mm |
| WDFN-8(2x2) | 0.0000009248 mm | 0.00000056 mm |

All are below the acceptance tolerance `0.001 mm`.

## 5. Top placement regression

Evidence: `.agent/calibrations/BRIDGE-000115/top-regression.json`.

The new body-centre contract with `Rside=I` was run on the independent Top
references; the existing production Top path was not changed.

| Footprint | Top ref | Max residual | Save/Reopen | Top clearance |
|---|---|---:|---|---|
| CAP 0402_1005 | C25 | 0.0000038 mm | true/true | true |
| RES 0402_1005 | R25 | 0.00000128 mm | true/true | true |
| SOD323 | D8 | 0.00000512 mm | true/true | true |

All existing Top placement tests (321 Altium / 439 SOLIDWORKS total) pass.

## 6. Bottom placement engine

`SolidWorksPlacementRequestBuilder.Build` now accepts:

```csharp
FootprintCalibrationCatalog? calibrationCatalog = null,
bool enableBottomPlacement = false
```

Default behavior is unchanged:

- no catalog or `enableBottomPlacement=false` → `SW-PLC-006`, no request;
- Top processing follows the exact existing path;
- `PlacementTransformBuilder.BuildBottom` and `SW-PLC-007` remain for the
  fail-closed contract.

When explicitly enabled with a qualified catalog:

- matches by `footprint + STEP SHA-256 + bodyOrdinal`;
- validates the catalog model rotation against the package model state;
- validates the catalog body-centre Z against package standoff/overall height;
- builds the matrix with `BottomTransformContract`:
  `T(P) * Rz(theta) * T(-P) * T(P,surface) * Rside * T(b) * Rmodel * T(-c)`;
- handles `Rx=90°`, `Rz=90°` and combined rotations through the canonical matrix;
- no legacy Y-flip and no footprint-specific offset hacks.

Unit tests added in `SolidWorksPlacementTests`:

- `BottomWithQualifiedSchema2Calibration_IsPlaced`
- `BottomWithoutActivationPolicy_RemainsFailClosed`
- `BottomWithStaleCalibrationRotation_IsRejected`

## 7. Controlled SOLIDWORKS fixtures

The contract fixtures from BRIDGE-000114 were executed with exact board/component
STEP assets in isolated `%TEMP%` assemblies:

| Footprint | Bottom rep. | Max residual | Save/Reopen | PCB intersection |
|---|---|---:|---|---|
| CAP 0402_1005 | C34 | 0.0000042429 mm | true/true | none |
| RES 0402_1005 | R43 | 0.0000015704 mm | true/true | none |
| SOD323 | D9 | 0.0000003429 mm | true/true | none |
| WDFN-8(2x2) | U11 | 0.0000009248 mm | true/true | none |

No production or user-owned assembly was used.

## 8. Dev_board 18-component preflight

Evidence: `.agent/calibrations/BRIDGE-000115/inventory-preflight.json`.

The production builder preflight reports:

- Bottom components: **18**
- Placement requests: **18**
- `planValid=true`, `errors=0`

| Designator | ComponentId | Footprint | Calibration | Eligible |
|---|---|---|---|---|
| C34 | `altium:component:IEHSNVJO` | CAP 0402_1005 | CAP 2.0 | yes |
| C35 | `altium:component:KUUSBQGN` | CAP 0402_1005 | CAP 2.0 | yes |
| C36 | `altium:component:SVOLUPTW` | CAP 0402_1005 | CAP 2.0 | yes |
| C37 | `altium:component:SQMHHCOO` | CAP 0402_1005 | CAP 2.0 | yes |
| R43 | `altium:component:TKEBPVOU` | RES 0402_1005 | RES 2.0 | yes |
| R44 | `altium:component:OVDOTPWB` | RES 0402_1005 | RES 2.0 | yes |
| R45 | `altium:component:WOTWTOKE` | RES 0402_1005 | RES 2.0 | yes |
| R46 | `altium:component:PAWIWXQL` | RES 0402_1005 | RES 2.0 | yes |
| R47 | `altium:component:ISEKAXYB` | RES 0402_1005 | RES 2.0 | yes |
| R48 | `altium:component:LBRAXJVM` | RES 0402_1005 | RES 2.0 | yes |
| R49 | `altium:component:UHQTCQWW` | RES 0402_1005 | RES 2.0 | yes |
| R50 | `altium:component:LDESCJFJ` | RES 0402_1005 | RES 2.0 | yes |
| R51 | `altium:component:SHRXMCKH` | RES 0402_1005 | RES 2.0 | yes |
| R52 | `altium:component:JRGABDXC` | RES 0402_1005 | RES 2.0 | yes |
| R53 | `altium:component:LGNSDMJH` | RES 0402_1005 | RES 2.0 | yes |
| D9 | `altium:component:DFSPFOXI` | SOD323 | SOD 2.0 | yes |
| U11 | `altium:component:CNUPMQBS` | WDFN-8(2x2) | WDFN 2.0 | yes |
| U12 | `altium:component:GJNGADML` | WDFN-8(2x2) | WDFN 2.0 | yes |

The JSON evidence also contains each component's STEP SHA-256, PcbLib SHA-256,
model state, height/standoff, calculated transform and blocking diagnostics
(empty for all 18).

## 9. Production activation policy

Recommendation: `.agent/calibrations/BRIDGE-000115/activation-recommendation.json`.

- Production activation: **not performed**.
- Default policy: **disabled**.
- Global D-024 acceptance state: **unchanged**.
- `SW-PLC-006/007`, `BuildBottom`, existing Top placement, and the 1.1.0 records
  remain unchanged.

Before a separate activation decision:

1. Accept schema 2.0 and the body-centre contract.
2. Decide whether package-level PcbLib identity must be exported/matched at
   runtime (current catalog validates the PcbLib SHA; the package does not carry
   it).
3. Add stable named STEP vertex/feature landmarks where the API exposes them.
4. Run production acceptance with Top regression and Bottom fail-closed
   regression on a controlled production assembly.

## 10. Tests and checks

- `dotnet build EcadMcadBridge.sln -c Release`: **0 warnings / 0 errors**.
- `dotnet test EcadMcadBridge.sln -c Release --no-build`:
  - Core **273/273**,
  - Altium **321/321**,
  - SOLIDWORKS **439/439**,
  - total **1033/1033**.
- Schema 2.0 tests: validation, canonical ID, round-trip, stale/duplicate,
  research-only exclusion, committed-record loading, 1.1.0/2.0.0 dispatch.
- Original PCB and working copy SHA identical.

## 11. Risks and limitations

1. **Runtime PcbLib identity**: the catalog validates the exact PcbLib SHA, but
   the Exchange Package does not currently carry that field. The builder matches
   footprint name + STEP SHA + body ordinal. Activation should add package-level
   PcbLib provenance or explicitly accept the catalog provenance.
2. **Named vertices**: the supported API exposes body bounds, not stable named
   STEP vertex IDs. Extremal body-box corners are the documented independent
   reference; all residuals are below 0.001 mm.
3. **WDFN**: schema 2.0 and body-centre evidence make it eligible; current
   D-024 global acceptance remains unchanged and production policy is disabled.
4. **RES correction**: the original 1.1.0 RES record remains in history and is
   marked as corrected; consumers must use the 2.0.0 record.
5. **Activation**: all 18 components are eligible in preflight, but no production
   assembly was modified and no activation flag was enabled.

## 12. Commit SHA and PR

- Implementation/report commit: `6693b7b`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/78 (base `source`).
- Стек: PR #78 стоит поверх BRIDGE-000114 (#77) и предыдущих незамерженных
  task-веток; это ожидаемая схема стека.

## 13. History

1. Implemented schema 2.0 record, canonical ID, validator, catalog and version
   dispatch.
2. Generated four qualified schema 2.0 records from BRIDGE-000112–000114 exact
   evidence.
3. Added the gated Bottom branch to the SOLIDWORKS placement builder.
4. Added builder tests and committed-record catalog test.
5. Ran independent Top regression and Bottom contract fixtures.
6. Ran the 18-component production-builder preflight: 18/18 eligible.
7. Full suite 1033/1033; activation left disabled.
