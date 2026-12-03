---
id: BRIDGE-000151
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-03T00:00:00+03:00
updated: 2026-12-03T00:00:00+03:00
base: source
branch: agent/BRIDGE-000151-universal-seating-transform-builder
commit: 04705d6
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/112
related: [BRIDGE-000150, BRIDGE-000149, BRIDGE-000148, BRIDGE-000147, BRIDGE-000146]
---

# BRIDGE-000151 — Universal Seating Transform Builder & Shadow Validation

## 1. Итог

**Status: `partial`.**

Top shadow validation завершена: все 112 Top-компонентов имеют явный
статус, 109 воспроизводят подтверждённый transform и 3 являются
Geometryless. Все 18 Bottom проанализированы, но фактический Altium
Bottom transform не подтверждён (OQ-01), поэтому они остаются
`OperatorConfirmationRequired`. Production placement не менялся.

Итоговые статусы 130 компонентов:

| Статус | Кол-во |
|---|---:|
| Validated (Top) | 109 |
| Geometryless (Top) | 3 |
| OperatorConfirmationRequired (Bottom) | 18 |
| Unknown | 0 |
| Blocked | 0 |
| **Всего** | **130** |

Почему `partial`: Top-часть критериев выполнена, но Bottom требует
отдельного SDK/runtime доказательства `FlippedOnLayer`; это прямо
предусмотрено критериями задачи.

## 2. Preflight

Evidence: `.agent/calibrations/BRIDGE-000151/preflight.json`.

| Параметр | Значение |
|---|---|
| База 151 | BRIDGE-000150 PR #111, HEAD `97cf03b` |
| BRIDGE-000149 | PR #110, HEAD `d34e491` |
| `source` | `0549a80` |
| PR #108 | open, `76d45f9` |
| PR #109 | open, `38a4444` |
| PcbDoc SHA | `0b3d67b6…d167f` |
| 146 Assembly SHA | `89a80347…` |
| 146 sidecar SHA | `67e40b7d…` |
| `operator-placement-final.json` SHA | `6ee03469…` |
| representation plan SHA | `193edde6…` |
| Altium | X2 PID 30536, responding |
| COM-вызовы | не выполнялись |

Все SHA перечитаны после работы и не изменились. Merge не
выполнялся.

## 3. Builder

`src/EcadMcadBridge.Core/Placement/UniversalPlacementContracts.cs` и
`UniversalSeatingPlacementTransformBuilder.cs`.

Вход: `ComponentSeatingExtractionResult`, фактический placed model
transform, board surface, side, PCB revision, asset SHA.
Выход: transform, seating/X/Y/Z/orientation/gap residuals, gap
preservation, provenance, diagnostics, status.

Builder **не** повторно определяет посадочные поверхности; он использует
только результат extractor. Он не зависит от SOLIDWORKS COM и Altium SDK.

### 3.1 Математика

Top:

`t_z = surfaceTop + gap − (R · p_seat).z`

Bottom:

`t_z = surfaceBottom − gap − (R · p_seat).z`

`T_solved = T(t_x, t_y, t_z) · R · T(−assetOrigin)`, где:
- `R` — чистый rotation part фактического placed transform;
- `t_x, t_y` — model origin из placed transform;
- `p_seat` — primary extractor surface;
- `gap` — declared gap, не `StandoffHeight`.

`Dz` не применяется повторно; `StandoffHeight` не используется как Z.

### 3.2 Residuals

- `SeatingResidualMm` — max по всем поверхностям:
  `|mappedZ − (surfaceZ ± distance)|`.
- `X/Y/ZResidualMm` — против reference transform.
- `OrientationResidual` — max 3×3 basis difference.
- `GapResidualMm = |measuredGap − declaredGap|`.

Support-поверхности не сводятся к primary plane; каждая проверяется на
своей измеренной высоте.

### 3.3 Статусы и fail-closed

- `Validated` — residual в допуске.
- `OperatorConfirmationRequired` — Bottom без независимого
  подтверждения (`UNI-001`).
- `Unknown` — extractor Unknown / нет seating surface (`UNI-002/003`).
- `Blocked` — identity/asset/revision/side/board/transform mismatch или
  residual (`SEAT-003/004/007/008/014`, `UNI-005`).
- `Geometryless` — C3/C4/C5.

Ручное подтверждение остаётся scoped:
`componentId + pcbRevision + assetSha256 + surfaceId`; builder его не
расширяет.

## 4. Top shadow validation

Evidence: `shadow-validation.json`, `regression-summary.json`.

### 4.1 Контрольные transforms

| Designator | Old Z | New Z | Z residual |
|---|---:|---:|---:|
| P1 | 0.7570011800000004 | 0.7570011800000004 | 0 |
| P2 | 0.7570011800000004 | 0.7570011800000004 | 0 |
| P3 | 0.7570011800000004 | 0.7570011800000004 | 0 |
| P4 | 0.7570011800000004 | 0.7570011800000004 | 0 |
| P5 | 0.7570011800000004 | 0.7570011800000004 | 0 |
| T1 | −0.5929988200000065 | −0.5929988200000064 | 1.1e-16 |
| J1 | 0.80800194 | 0.80800194 | 0 |
| J2 | 0.80800194 | 0.80800194 | 0 |

### 4.2 Семь физических зазоров

| Designator | gap, мм | gap residual | preserved |
|---|---:|---:|---|
| L1 | 0.0253996000000002 | 0 | да |
| U1 | 0.0253989 | 0 | да |
| U4 | 0.0253989 | 0 | да |
| U6 | 0.0253989 | 0 | да |
| U10 | 0.0253989 | 0 | да |
| UA1 | 0.02539908000000002 | 0 | да |
| UA2 | 0.02539908000000002 | 0 | да |

Зазоры не округлены и не компенсированы.

### 4.3 Остальные Top

- 109 Validated;
- 3 Geometryless: C3/C4/C5, без transform;
- 0 Unknown/Blocked.

Метод shadow: локальные грани восстановлены из BRIDGE-000147
board-frame audit обратным преобразованием BRIDGE-000146 placed
transform. Builder решает только Z; X/Y и orientation берутся из
фактического transform. Это проверяет математику builder, но не
заменяет реальный STEP face provider (OQ-151-02).

## 5. Bottom shadow validation

Evidence: `bottom-transform-evidence.json`.

- Проанализированы все 18 Bottom.
- Determinant всех 18 transforms +1; фактические placement transforms
  воспроизводятся формулой с residual ≤ 1.1e-16.
- **0 подтверждены**: фактическая семантика Altium `FlippedOnLayer`,
  mirroring и handedness не доказана в этой задаче.
- Все 18 — `OperatorConfirmationRequired`, `UNI-001`.
- Production Bottom остаётся disabled.

`surfaceBottom − gap` сам по себе не считается доказательством: он
воспроизводит существующее размещение, но не отличает реальный Altium
flip от legacy-соглашения. Это зафиксировано в `open-questions.json`
(OQ-151-01 / OQ-151-04).

## 6. Residual analysis

Evidence: `residual-distribution.json`.

| Группа | Кол-во | Z max | Seating max | Outliers |
|---|---:|---:|---:|---|
| all | 130 | 1.18e-6 | 1.18e-6 | C12 (объяснён) |
| top | 112 | 1.18e-6 | 1.18e-6 | C12 |
| bottom | 18 | 1.1e-16 | 1.1e-16 | — |
| single surface | 11 | 1.1e-16 | 1.1e-16 | — |
| multiple surfaces | 116 | 1.18e-6 | 1.18e-6 | C12 |
| physical gap | 7 | 0 | 0 | — |
| multi-body (реально) | 0 | — | — | — |
| multi-model (реально) | 0 | — | — | — |

X/Y/orientation/gap residuals равны 0 для всех строк.

**C12** — единственный выброс. BRIDGE-000147 audit хранит board Z как
`0.807` (3 знака) вместо `0.80700118`; residual `1.18e-6 мм` равен
ровно этой разнице и ниже допуска источника `1e-5 мм`. Это не ошибка
builder. Выброс не скрыт усреднением: он перечислен в
`residual-distribution.json` с объяснением.

Multi-body/multi-model на Dev board отсутствуют (у всех 130 bodyCount 1);
их поведение покрыто unit fixtures BRIDGE-000150/000151.

## 7. Shadow report

`shadow-validation.json` содержит для каждого Designator:

- old transform;
- new transform;
- delta matrix;
- X/Y/Z residual;
- orientation residual;
- seating residual;
- gap и gap residual;
- extraction status;
- builder status;
- provenance;
- diagnostic codes.

Новый transform **не применялся** к Assembly.

## 8. Persistence и identity

- Assembly, sidecar, `IComponent2.GetID()` identities не изменялись.
- `operator-placement-final.json`, representation plan, PcbDoc,
  persistent BridgeCache — не изменялись.
- `ReplaceReference` не использовался.
- Новая production Assembly не создавалась.
- Repeat Sync не запускался.

SHA подтверждены после работы:
`0b3d67b6…`, `89a80347…`, `67e40b7d…`, `6ee03469…`, `193edde6…`.

## 9. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**.
- `dotnet test -c Release`:
  - Core **364/364** (baseline 330 + 34 builder);
  - Altium **323/323** (L1 integration extended through the builder);
  - SOLIDWORKS **449/449**;
  - всего **1136/1136**, failed 0, skipped 0.
- Shadow harness: 130 rows, 109 validated, 18 operator, 0 unknown,
  0 blocked, 3 geometryless.
- 9/9 JSON deliverables parse.
- Runtime Altium/SOLIDWORKS COM не использовался.
- Repeat Sync не запускался.

## 10. Deliverables

- `.agent/calibrations/BRIDGE-000151/builder-contract.md`
- `.agent/calibrations/BRIDGE-000151/transform-conventions.md`
- `.agent/calibrations/BRIDGE-000151/shadow-validation.json`
- `.agent/calibrations/BRIDGE-000151/residual-distribution.json`
- `.agent/calibrations/BRIDGE-000151/bottom-transform-evidence.json`
- `.agent/calibrations/BRIDGE-000151/diagnostics.json`
- `.agent/calibrations/BRIDGE-000151/open-questions.json`
- `.agent/calibrations/BRIDGE-000151/regression-summary.json`
- `.agent/calibrations/BRIDGE-000151/preflight.json`
- `.agent/calibrations/BRIDGE-000151/test-summary.json`
- `.agent/calibrations/BRIDGE-000151/code-changes.json`
- `.agent/reports/BRIDGE-000151-report.md`

## 11. Изменённые файлы

Production code:

- `src/EcadMcadBridge.Core/Placement/UniversalPlacementContracts.cs` (new);
- `src/EcadMcadBridge.Core/Placement/UniversalSeatingPlacementTransformBuilder.cs` (new).

Tests:

- `tests/EcadMcadBridge.Core.Tests/Seating/UniversalSeatingPlacementTransformBuilderTests.cs` (new);
- `tests/EcadMcadBridge.Altium.Tests/SeatingExtractionAltiumIntegrationTests.cs` (extended).

Harness:

- `tools/EcadMcadBridge.SeatingShadow/EcadMcadBridge.SeatingShadow.csproj` (new);
- `tools/EcadMcadBridge.SeatingShadow/Program.cs` (new);
- `EcadMcadBridge.sln` (tool project added).

Не изменялись: `PlacementTransformBuilder`, `BottomTransformContract`,
`SolidWorksPlacementRequestBuilder`, representation plan,
`operator-placement-final.json`, identity schema, Assembly, sidecar,
PcbDoc.

## 12. Open questions

Evidence: `open-questions.json`.

| ID | Вопрос | Статус |
|---|---|---|
| OQ-151-01 | Фактический Bottom `FlippedOnLayer` / handedness | open, блокирует Bottom |
| OQ-151-02 | Реальный STEP face provider для 130 | open, Stage B/C |
| OQ-151-03 | C12 residual 1.18e-6 | explained |
| OQ-151-04 | Достаточно ли `surfaceBottom − gap` | answered-no |
| OQ-151-05 | Multi-body на Dev board | answered-no |
| OQ-151-06 | Top activation gate | open, Stage C |

## 13. Commit SHA и PR

- Ветка: `agent/BRIDGE-000151-universal-seating-transform-builder`.
- Implementation commit: `04705d6`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/112 (base `source`).
- Ветка стоит поверх BRIDGE-000150; merge не выполнялся, #107–#111
  остаются открытыми.

## 14. История изменений

- 2026-12-03: preflight, builder contracts, builder implementation,
  34 Core tests, extended Altium integration, shadow harness, 130-row
  shadow validation, residual distribution, Bottom evidence,
  diagnostics, open questions, report.
