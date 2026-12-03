---
id: BRIDGE-000148
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-04T23:00:00+03:00
updated: 2026-12-04T23:00:00+03:00
base: source
branch: agent/BRIDGE-000148-seating-ambiguity-resolution
commit: e94496d
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/109
related: [BRIDGE-000147, BRIDGE-000146, BRIDGE-000145, BRIDGE-000141, BRIDGE-000140]
---

# BRIDGE-000148 — Resolution of Seating Ambiguities

## 1. Итог

**Status: `passed`.**

Все 12 неоднозначностей BRIDGE-000147 разрешены:

- **7 компонентов** (`L1`, `U1`, `U4`, `U6`, `U10`, `UA1`, `UA2`) —
  `ConfirmedPhysicalGap`: зазор **0.025399–0.0254 мм** является
  Altium-defined физическим зазором, а не ошибкой извлечения;
- **L2/T2** — `SeatingAndGeometryValidated`: seating подтверждён,
  точная Altium-экспортированная STEP-геометрия доступна; подмена
  модели не выполнялась;
- **C3/C4/C5** — `Geometryless`: identity/designator/footprint/
  координаты сохранены, 3D-тело не создаётся; политика **D-043**.

Production placement, формулы, representation plan, identity schema,
`operator-placement-final.json` и Bottom не менялись. Repeat Sync не
запускался.

## 2. Preflight

Evidence: `.agent/calibrations/BRIDGE-000148/preflight.json`.

- база: BRIDGE-000147, HEAD `76d45f9`, PR #108 открыт, не merged;
- ветка: `agent/BRIDGE-000148-seating-ambiguity-resolution`;
- Altium Designer **26.12.2.9**, SOLIDWORKS **2026 SP3.2**;
- PcbDoc SHA `0b3d67b6…d167f` — не изменён;
- 146 Assembly SHA `89a80347…`, sidecar `67e40b7d…` — не изменены;
- 130 компонентов, 112 Top / 18 Bottom;
- рабочая сессия Altium и SOLIDWORKS доступна; второй Altium не
  запускался.

## 3. Семь компонентов с зазором

Evidence: `.agent/calibrations/BRIDGE-000148/gap-analysis.json`.

Для каждого компонента проверено:

- Altium `standoffHeight`;
- Altium `sdkState.dzMm`;
- локальная нижняя точка placed-модели (`localMinZ`);
- фактический transform и bbox в BRIDGE-000146;
- surface `boardTop = 0.80700118`.

Формула совпала для всех семи:

`gap = standoffHeight + sdkState.dz + localMinZ`

| Designator | Standoff | dz | localMinZ | Gap | Decision |
|---|---:|---:|---:|---:|---|
| L1 | 0.0127 | 0.2126996 | −0.2 | 0.0254 | ConfirmedPhysicalGap |
| U1 | 0.0127 | 0.5626989 | −0.55 | 0.025399 | ConfirmedPhysicalGap |
| U4 | 0.0127 | 0.5626989 | −0.55 | 0.025399 | ConfirmedPhysicalGap |
| U6 | 0.0127 | 0.5626989 | −0.55 | 0.025399 | ConfirmedPhysicalGap |
| U10 | 0.0127 | 0.5626989 | −0.55 | 0.025399 | ConfirmedPhysicalGap |
| UA1 | 0.0127 | 1.10769908 | −1.095 | 0.025399 | ConfirmedPhysicalGap |
| UA2 | 0.0127 | 1.10769908 | −1.095 | 0.025399 | ConfirmedPhysicalGap |

Вывод: зазор задан Altium metadata (`standoffHeight + dz`) и локальной
геометрией placed-модели; это не 0 и не ошибка округления. Z не
компенсировался и не менялся. 25.4 µm ниже разрешения скриншота, поэтому
доказательство — точное измерение + Altium/SOLIDWORKS evidence, а не
визуальная оценка.

## 4. L2 и T2 — Basic 3D models

Evidence: `.agent/calibrations/BRIDGE-000148/basic-models.json`.

Разделены два результата:

**A. Seating validation:** подтверждена. Оба компонента имеют
посадочную грань на `0.80700118` (BRIDGE-000147), gap ≈ 0.

**B. CAD geometry availability:** подтверждена. Несмотря на Basic source
в Altium, package содержит **точный Altium-экспортированный STEP**:

| Designator | Source | STEP asset | SHA-256 | Status |
|---|---|---|---|---|
| L2 | Basic 3D model | `42e0…step` | `42e0aaa9…` | SeatingAndGeometryValidated |
| T2 | Basic 3D model | `ec1c…step` | `ec1ca084…` | SeatingAndGeometryValidated |

Это не сторонняя модель и не синтетическая геометрия: используется
Altium-export того же Basic body. `step_body_count=0` в Altium означает
отсутствие native STEP model, но export доступен и уже использован в
BRIDGE-000145/146 rebuilt subassembly.

## 5. C3, C4, C5 — Geometryless policy

Evidence: `.agent/calibrations/BRIDGE-000148/geometryless.json`,
`.agent/DECISIONS.md` — **D-043**.

Для `C3`, `C4`, `C5` сохранены:

- `ComponentId`, `Designator`, footprint;
- координаты, rotation, side;
- `BridgeOccurrenceId`;
- видимость в Component Browser / ECAD inventory;
- `Geometryless` / `GeometryAbsent`;
- 0 solid bodies, без bbox, без synthetic STEP/SLDPRT.

Sync/placement не должен повторно создавать отсутствующую геометрию.
Добавлен тест `Geometryless_PreservesEcadIdentityWithoutGeometry`;
существующие тесты уже запрещают body count и bbox для Geometryless.

## 6. Уточнение контракта

Evidence: `.agent/calibrations/BRIDGE-000148/contract-148.json`.

Математический контракт BRIDGE-000147 **не изменён**. Добавлены поля и
статусы:

- `contactKind`: `PhysicalContact`, `ConfirmedPhysicalGap`,
  `MultipleSeatingSurfaces`, `NotApplicable`, `Unknown`;
- `geometryAvailability`: `Available`, `Geometryless`, `Unavailable`;
- `gapMm`, `gapProvenance`, `seatingStatus`, `geometryStatus`.

Итоговые 130 статусов:

| Статус | Кол-во |
|---|---:|
| Validated | 2 |
| ValidatedWithMultipleSeatingSurfaces | 116 |
| ConfirmedPhysicalGap | 7 |
| SeatingAndGeometryValidated | 2 |
| Geometryless | 3 |
| OperatorConfirmationRequired | 0 |
| Unknown | 0 |
| Blocked | 0 |

Geometry available: 127; Geometryless: 3.
Top/Bottom обрабатываются одним и тем же правилом; 18 Bottom остаются
`ValidatedWithMultipleSeatingSurfaces`, production Bottom disabled.
Designator-specific placement rules не вводились.

## 7. Regression

Evidence: `.agent/calibrations/BRIDGE-000148/regression.json`.

- P1–P5 Z `0.75700118` — без изменений;
- T1 Z `−0.59299882` — без изменений;
- J1/J2 Z `0.80800194` — без изменений;
- 130 entities / 131 identities сохранены;
- 18 Bottom — в текущем состоянии;
- PcbDoc SHA `0b3d67b6…d167f` не изменён;
- 146 Assembly SHA `89a80347…`, sidecar `67e40b7d…` не изменены;
- `operator-placement-final.json` SHA `6ee03469…` не изменён;
- representation plan SHA `193edde6…` не изменён;
- production placement/Bottom/identity schema не менялись;
- Repeat Sync не запускался.

## 8. Screenshots и измерения

Evidence: `.agent/calibrations/BRIDGE-000148/screenshots.json`.

- Altium 3D top/bottom: `Acceptance\BRIDGE-000148\altium-3d-top.png`,
  `altium-3d-bottom.png`;
- SOLIDWORKS close-ups: `close-L1/U1/U4/U6/U10/UA1/UA2` (side view),
  `close-L2/T2/C3/C4/C5` (isometric);
- точные измерения — `gap-analysis.json`, `basic-models.json`,
  `geometryless.json`.

Altium angled/raytraced 3D требует optional `eda-agent[render3d]`;
top/bottom flat renders и SOLIDWORKS 3D views приложены. Зазор 25.4 µm
ниже разрешения скриншота; он подтверждён Altium metadata и геометрией.

## 9. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**;
- `dotnet test -c Release`: Core **284/284**, Altium **321/321**,
  SOLIDWORKS **449/449**, всего **1054/1054** (добавлен
  geometryless identity test);
- исходные PcbDoc/Assembly/sidecar/contract не изменены;
- production placement не изменялся;
- Repeat Sync не запускался.

## 10. Ограничения

| ID | Ограничение |
|---|---|
| L1 | 7 зазоров 0.0254 мм физические; 25.4 µm не видно на скриншоте, доказательство — точное измерение |
| L2 | L2/T2 Altium source Basic; geometry доступна как exact Altium STEP export, без подмены |
| L3 | C3/C4/C5 Geometryless; физического тела нет |
| L4 | Altium angled 3D render недоступен без optional path tracer |
| L5 | Production/Bottom/Repeat Sync не менялись и не запускались |

## 11. Изменённые файлы

- `.agent/DECISIONS.md` — D-043 Geometryless policy;
- `tests/EcadMcadBridge.Core.Tests/PackageRepresentationManifestTests.cs`
  — identity-preservation test;
- `.agent/calibrations/BRIDGE-000148/*` — gap/basic/geometryless/
  contract/regression/screenshots evidence;
- `Acceptance\BRIDGE-000148\*.png` — screenshots (вне Git);
- `.agent/reports/BRIDGE-000148-report.md`.

Production placement не менялся.

## 12. Commit SHA и PR

- Ветка: `agent/BRIDGE-000148-seating-ambiguity-resolution`.
- Implementation commit: `e94496d`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/109 (base `source`).
- Ветка стоит поверх BRIDGE-000147 (PR #108); merge не выполнялся.

## 13. История изменений

- 2026-12-04: preflight, gap analysis, L2/T2 geometry availability,
  Geometryless policy D-043, contract update, regression, report.
