---
id: BRIDGE-000150
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-03T00:00:00+03:00
updated: 2026-12-03T00:00:00+03:00
base: source
branch: agent/BRIDGE-000150-seating-extractor-core
commit: e5d2b3f
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/111
related: [BRIDGE-000149, BRIDGE-000148, BRIDGE-000147, BRIDGE-000146]
---

# BRIDGE-000150 — Seating Extractor Core

## 1. Итог

**Status: `passed`.**

Реализован `ComponentSeatingExtractor` — независимый компонент ядра Bridge
для Stage A (Shadow Extraction). Extractor получает локальные плоские грани
размещённой модели, placed model transform, PCB surface и Altium metadata,
и формирует `ComponentSeatingExtractionResult` по контракту BRIDGE-000149.

Что сделано:

- выделены контракты `SeatingExtractionRequest`,
  `ComponentSeatingGeometry`, `ComponentSeatingExtractionResult`,
  `SeatingSurface`, `SeatingGapProvenance`, `SeatingDiagnostic`;
- реализовано определение посадочных поверхностей, классификация
  contact/support, multi-body/multi-model, gap provenance и fail-closed;
- стабильная идентичность поверхности — SHA-256 по asset + локальной
  геометрии, **не** body ordinal;
- 46 Core-тестов и 2 Altium integration-теста;
- fixtures и evidence сохранены в `.agent/calibrations/BRIDGE-000150/`.

Что намеренно не сделано:

- production placement, формула, representation plan,
  `operator-placement-final.json`, Assembly и sidecar не менялись;
- `UniversalSeatingPlacementTransformBuilder` не реализовывался — только
  контракт BRIDGE-000149;
- Bottom production не активировался;
- Repeat Sync не запускался;
- реальный face provider для всех 130 STEP-моделей — это Stage B, не
  BRIDGE-000150.

## 2. Preflight

Evidence: `.agent/calibrations/BRIDGE-000150/preflight.json`.

| Параметр | Значение |
|---|---|
| `source` | `0549a80` |
| База 150 | `agent/BRIDGE-000149-...` HEAD `d34e491` |
| PR #108 | open, `76d45f9` |
| PR #109 | open, `38a4444` |
| PR #110 | open, `d34e491`, base `source` |
| PcbDoc SHA | `0b3d67b6…d167f` |
| 146 Assembly SHA | `89a80347…` |
| 146 sidecar SHA | `67e40b7d…` |
| `operator-placement-final.json` SHA | `6ee03469…` |
| representation plan SHA | `193edde6…` |
| Altium | X2 PID 30536, responding |
| SOLIDWORKS | 2026 SP3.2 |
| Altium SDK | 4.0.1 / AD 26.12.2.9 |

Все пять SHA перечитаны после работы и не изменились. Merge не
выполнялся. Altium session проверена только process query; COM-вызовов
не было.

## 3. Реализация

### 3.1 Контракты

`src/EcadMcadBridge.Core/Placement/SeatingContracts.cs`:

- `SeatingStatus`: `Validated`, `ValidatedWithMultipleSeatingSurfaces`,
  `ConfirmedPhysicalGap`, `OperatorConfirmed`, `Unknown`, `Blocked`,
  `NotApplicable`;
- `SeatingGeometryAvailability`: `Available`, `Unavailable`,
  `Geometryless`;
- `SeatingExtractionStatus`: `Extracted`, `Geometryless`,
  `GeometryUnavailable`, `Blocked`;
- `SeatingGapKind`: `PhysicalContact`, `StandoffPlusDzPlusLocalMin`,
  `OperatorConfirmed`, `NotApplicable`;
- `SeatingFaceInput`, `SeatingBodyInput`, `SeatingExtractionRequest`,
  `SeatingSurface`, `SeatingGapProvenance`,
  `ComponentSeatingGeometry`, `ComponentSeatingExtractionResult`;
- `OperatorSeatingConfirmation` привязан к
  `componentId + pcbRevision + assetSha256 + surfaceId`.

Типы `ComponentSide`, `ComponentModelRepresentation`,
`ComponentModelSourceOrigin`, `ComponentBodyProjection` переиспользованы
из Core, без дублирования.

### 3.2 Алгоритм

`src/EcadMcadBridge.Core/Placement/ComponentSeatingExtractor.cs`:

1. Валидация revision, units (`mm`), coordinate system
   (`board-local-mm`), board surface.
2. Geometryless: 0 bodies, `NotApplicable`, `SEAT-011`, без synthetic
   surfaces.
3. Для каждого body: проверка asset SHA (и optional
   `ExpectedAssetSha256`), projection, rigid transform, planarity.
4. Локальные грани → board frame по `PlacedModelTransform`.
5. Отбор граней, нормаль которых противоположна нормали платы.
6. Distance до поверхности; поиск ближайшей плоскости; bbox-min не
   используется.
7. Contact (`≤ 1e-4 мм`) → `Validated` / `ValidatedWithMultiple...`;
   support-грани в band 0.02 мм сохраняются отдельно.
8. Ненулевой gap → проверка
   `standoff + Dz + localMin` с допуском 1e-6; при совпадении
   `ConfirmedPhysicalGap`, при расхождении `SEAT-009`, при отсутствии
   provenance `SEAT-008`.
9. Multi-body: согласие плоскостей, иначе `SEAT-013`.
10. Multi-model: разные asset SHA сохраняются, aggregate asset = null.
11. `Unknown`/`Blocked` не возвращают `Validated`.

### 3.3 Surface identity

Evidence: `.agent/calibrations/BRIDGE-000150/surface-identity.md`.

`SurfaceId = SHA-256(assetSha | surfaceKey | localPoint(1e-6) |
localNormal(1e-6) | area)[0..15]`.

- body ordinal и source face index в hash не входят;
- identity стабильна при изменении порядка тел, положения компонента и
  повторном извлечении;
- меняется при изменении asset или локальной геометрии — это корректно;
- если source даёт `SurfaceKey`, он участвует в hash.

### 3.4 Gap

Для семи компонентов BRIDGE-000148 extractor воспроизводит:

`gap = standoff + Dz + localMin`

| Designator | standoff | dz | localMin | gap |
|---|---:|---:|---:|---:|
| L1 | 0.0127 | 0.2126996 | −0.2 | 0.0253996 |
| U1/U4/U6/U10 | 0.0127 | 0.5626989 | −0.55 | 0.0253989 |
| UA1/UA2 | 0.0127 | 1.10769908 | −1.095 | 0.02539908 |

Gap не округляется до нуля и не компенсируется. Тесты дополнительно
проверяют, что поверхность находится на `boardTop + gap`, а не на
`boardTop`.

### 3.5 Geometry availability

- 127 компонентов с геометрией → `Available`;
- C3/C4/C5 → `Geometryless`, `NotApplicable`, identity сохраняется,
  0 bodies, 0 surfaces, `SEAT-011`;
- geometry-unavailable без seating source → `Unknown` +
  `GeometryUnavailable`, `SEAT-010`, сборка не блокируется;
- geometry-unavailable со scoped operator plane → `OperatorConfirmed`,
  `GeometryUnavailable`, одна поверхность.

## 4. Fixtures и тесты

Evidence: `.agent/calibrations/BRIDGE-000150/fixtures.json`.

### 4.1 Подтверждённые controls

| Designator | Ожидание | Результат |
|---|---|---|
| P1–P5 | multiple, 2 поверхности, gap 0 | совпало |
| T1 | Validated, 1, gap 0 | совпало |
| J1/J2 | multiple, 4, gap 0 | совпало |
| L2/T2 | Validated, 1, geometry available | совпало |
| U9 | Validated, 1 | совпало |
| C1 | multiple, 2 | совпало |
| C10 | multiple, 3 (pads 0 и 0.012 мм) | совпало |
| U3 | multiple, 3 (QFN + thermal) | совпало |
| C34 | Bottom multiple, 3 | совпало |

### 4.2 Другие типы

- multi-body agreement → multiple, 2 surfaces, 2 bodies;
- multi-body disagreement → `Blocked`, `SEAT-013`;
- multi-model same plane → multiple, 2 assets, aggregate asset null;
- ambiguous planes → `Blocked`, `SEAT-002`;
- non-planar face → `Blocked`, `SEAT-015`;
- invalid/mismatched asset → `Blocked`, `SEAT-007`;
- non-rigid transform → `Blocked`, `SEAT-004`;
- invalid board → `Blocked`, `SEAT-003`;
- unknown units → `Blocked`, `SEAT-006`;
- unknown coordinate system → `Blocked`, `SEAT-005`;
- side/projection mismatch → `Blocked`, `SEAT-014`;
- unexplained gap → `Unknown`, `SEAT-009` + `SEAT-012`;
- missing provenance → `Unknown`, `SEAT-008`;
- surface identity stable при body ordinal 42;
- repeated extraction детерминирована (включая JSON).

### 4.3 Tolerances

Evidence: `.agent/calibrations/BRIDGE-000150/tolerance-rationale.md`.

- contact 1e-4 мм;
- same-plane 1e-5 мм;
- support band 0.02 мм (BRIDGE-000147 `planeToleranceMm`);
- planarity 1e-5 мм;
- gap provenance 1e-6 мм;
- max accepted gap 0.05 мм;
- angle 1e-3°.

Допуски не выбирались под тест; каждый привязан к источнику.

## 5. Изменённые файлы

Production code:

- `src/EcadMcadBridge.Core/Placement/SeatingContracts.cs` (new);
- `src/EcadMcadBridge.Core/Placement/ComponentSeatingExtractor.cs` (new).

Tests:

- `tests/EcadMcadBridge.Core.Tests/Seating/SeatingFixtureCatalog.cs` (new);
- `tests/EcadMcadBridge.Core.Tests/Seating/ComponentSeatingExtractorTests.cs` (new);
- `tests/EcadMcadBridge.Altium.Tests/SeatingExtractionAltiumIntegrationTests.cs` (new).

Evidence:

- `.agent/calibrations/BRIDGE-000150/preflight.json`;
- `.agent/calibrations/BRIDGE-000150/fixtures.json`;
- `.agent/calibrations/BRIDGE-000150/tolerance-rationale.md`;
- `.agent/calibrations/BRIDGE-000150/surface-identity.md`;
- `.agent/calibrations/BRIDGE-000150/test-summary.json`;
- `.agent/calibrations/BRIDGE-000150/shadow-sample.json`;
- `.agent/calibrations/BRIDGE-000150/code-changes.json`;
- `.agent/reports/BRIDGE-000150-report.md`.

Не изменялись: `PlacementTransformBuilder`,
`BottomTransformContract`, `SolidWorksPlacementRequestBuilder`,
`operator-placement-final.json`, representation plan, identity schema,
Assembly, sidecar, PcbDoc.

## 6. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**.
- `dotnet test -c Release`:
  - Core **330/330** (baseline 284 + 46 seating);
  - Altium **323/323** (baseline 321 + 2 integration);
  - SOLIDWORKS **449/449**;
  - всего **1102/1102**, failed 0, skipped 0.
- 5/5 JSON evidence parse.
- PcbDoc, 146 Assembly/sidecar, `operator-placement-final.json`,
  representation plan SHA не изменены.
- Runtime Altium/SOLIDWORKS COM не использовался; extractor не содержит
  SOLIDWORKS COM и не ссылается на Altium SDK.
- Repeat Sync не запускался.

## 7. Неподтверждённые вопросы и риски

| ID | Вопрос/риск | Влияние |
|---|---|---|
| L1 | Реальный face provider для всех 130 STEP-моделей не подключён | Stage B; extractor готов принимать грани |
| L2 | Точность плоских граней AP214 (OQ-03 BRIDGE-000149) | Может потребовать калибровки `PlaneFitToleranceMm` в Stage B |
| L3 | Фактический Bottom flip (OQ-01) | Bottom fixture использует rigid `RotX(180)`; production Bottom остаётся disabled |
| L4 | `SurfaceId` зависит от воспроизводимости локальной геометрии | При изменении tessellation id меняется; это явно, не скрыто ordinal |
| L5 | Operator confirmation — только scoped | Глобальных правил нет; тест на scope есть |

Риск R-04 из BRIDGE-000149 (обнуление gap) покрыт тестами: surface
остаётся на `boardTop + gap`, provenance сохраняется.

## 8. Commit SHA и PR

- Ветка: `agent/BRIDGE-000150-seating-extractor-core`.
- Implementation commit: `e5d2b3f`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/111 (base `source`).
- Ветка стоит поверх BRIDGE-000149; merge не выполнялся, #107–#110
  остаются открытыми.

## 9. История изменений

- 2026-12-03: preflight, contracts, extractor, 46 Core tests, 2 Altium
  integration tests, fixtures, tolerance rationale, surface identity,
  shadow sample, report.
