---
id: BRIDGE-000149
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-03T00:00:00+03:00
updated: 2026-12-03T00:00:00+03:00
base: source
branch: agent/BRIDGE-000149-universal-seating-migration-plan
commit: d7a2232
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/110
related: [BRIDGE-000148, BRIDGE-000147, BRIDGE-000146, BRIDGE-000145]
---

# BRIDGE-000149 — Universal Seating Migration Plan

## 1. Итог

**Status: `partial`.** План и контракты полного перехода на
Altium-derived seating готовы. Production placement не изменён.

Сделано:

- проанализирован текущий путь данных от Altium SDK до sidecar identity;
- спроектированы `ComponentSeatingExtractor` и
  `UniversalSeatingPlacementTransformBuilder`;
- зафиксированы системы координат, единицы и преобразования;
- формализованы физический зазор, geometry availability, Geometryless
  и fail-closed;
- построена regression matrix на все 130 компонентов;
- определены стадии A–E, последовательность 8 будущих PR, риски и
  rollback.

Не сделано намеренно: активация, изменение production formula,
Assembly, sidecar, representation plan, Bottom, Repeat Sync.

Почему `partial`, а не `passed`: план завершён для стадий A–C
(extraction, shadow validation, controlled Top activation), но Stage D
(Bottom) и несколько допущений извлечения требуют SDK/runtime
доказательств. Они перечислены в `open-questions.json` и не выдаются
за готовые.

## 2. Исходное состояние

Evidence: `.agent/calibrations/BRIDGE-000149/preflight.json`.

| Параметр | Значение |
|---|---|
| `source` | `0549a80` |
| BRIDGE-000147 | PR #108, HEAD `76d45f9`, open |
| BRIDGE-000148 | PR #109, HEAD `38a4444`, open |
| BRIDGE-000146 | PR #107, open |
| PcbDoc SHA | `0b3d67b6…d167f` |
| 146 Assembly SHA | `89a80347…` |
| 146 sidecar SHA | `67e40b7d…` |
| `operator-placement-final.json` SHA | `6ee03469…` |
| representation plan SHA | `193edde6…` |
| Seating contract | BRIDGE-000147 `1.0.0` + BRIDGE-000148 update |
| Компоненты | 130 (112 Top / 18 Bottom) |
| Geometry available / Geometryless | 127 / 3 |
| Validated / multiple / gap / seating+geometry | 2 / 116 / 7 / 2 |
| Unknown / Blocked / Operator | 0 / 0 / 0 |

Все пять SHA перечитаны с диска и совпадают с BRIDGE-000148. Merge не
выполнялся.

## 3. Анализ текущего pipeline

Evidence: `.agent/calibrations/BRIDGE-000149/pipeline-analysis.md`,
`dependency-map.json`.

Путь данных: `S1 snapshot → S2 model extraction → S3 representation plan
→ S4 placement request → S5 transform → S6 STEP import → S7 assembly
insert → S8 persistence → S9 reopen identity`.

Ключевой вывод: текущий Top Z **не является seating-решением**. Он равен

`Z = boardTop + |StandoffHeight| + ModelState.Dz + (R·p_local).z`

а нижняя точка модели даёт
`gap = StandoffHeight + Dz + localMin = 0.0254 мм` у семи компонентов.
Значит, зазор — реальная Altium-геометрия, а не ошибка извлечения.
Новый builder обязан воспроизвести её как объявленный gap, а не
«исправить» в ноль.

Разделение keep/adapt/replace: 9 / 4 / 3 (плюс 3 новых компонента).
Отдельно: `ReplaceReference` запрещён как механизм миграции;
`SW-SYNC-CLEANUP-STATUS` остаётся открытым.

## 4. Архитектура и контракты

Evidence: `architecture.md`, `coordinate-transform-contract.md`,
`extractor-contract.json`, `placement-contract.json`.

### 4.1 Две независимые оси

- `seatingStatus`: `Validated`, `ValidatedWithMultipleSeatingSurfaces`,
  `ConfirmedPhysicalGap`, `OperatorConfirmed`, `Unknown`, `Blocked`,
  `NotApplicable`.
- `geometryAvailability`: `Available`, `Unavailable`, `Geometryless`.

Seating и наличие CAD-геометрии больше не смешиваются. Geometryless
следует D-043.

### 4.2 Seating solve

Top: `t_z = surfaceTop + gapMm − (R·p_seat).z`.

Bottom: `t_z = surfaceBottom − gapMm − (R·p_seat).z`.

X/Y и ориентация — из фактического Altium placement. Один rigid
transform проверяется против всех посадочных поверхностей; при
невозможности — `SEAT-013`, без частичного размещения.

### 4.3 Physical gap

`gapMm` и provenance — первоклассные поля. Семь компонентов:
`standoff 0.0127 + dz + localMin = 0.0254`. Запрещено округлять до нуля,
компенсировать или считать любой ненулевой gap ошибкой. Расхождение —
`SEAT-012`.

### 4.4 Fail-closed

15 диагностических кодов `SEAT-001…SEAT-015`. Для каждого определены
severity, affected Designator, причина, допустимость ручного
подтверждения и влияние на Preview/Sync. Ручное подтверждение
ограничено `componentId + pcbRevision + assetSha256 + surfaceId` и не
меняет допуски. Preview и Sync вызывают одну функцию решения.

### 4.5 Top/Bottom

Один математический контракт. Bottom отличается фактическим Altium
transform, а не `RotX(180)`-эвристикой. Production Bottom остаётся
disabled; активация — отдельное решение.

## 5. Migration strategy

Evidence: `migration-plan.md`, `pr-sequence.json`.

| Stage | Содержание | Assembly |
|---|---|---|
| A | Shadow extraction, без wiring | не меняется |
| B | Shadow validation всех 130 против 146/147/148 | не меняется |
| C | Controlled Top activation за флагом | по копии, gate |
| D | Bottom activation, отдельное решение | future |
| E | Legacy removal | cleanup |

Будущие PR: 8 (BRIDGE-000150…000157), каждый от `source`, без merge
#107/#108/#109. Активация Top — только после принятого shadow-отчёта,
Save/Reopen и Repeat Sync NoOp.

## 6. Regression matrix

Evidence: `regression-matrix.json`.

Покрыты: P1–P5, T1, U9, J1/J2, L2/T2, 7 gap, 116 multiple, 18 Bottom,
C3/C4/C5, плюс сквозные проверки 130/131. Допуски выведены из точности
источника, а не выбраны произвольно:

| Категория | Допуск | Основание |
|---|---:|---|
| Operator controls | 1e-9 мм | точные double из 146 |
| Gap provenance | 1e-6 мм | сумма трёх Altium double |
| Seating residual | 1e-5 мм | плоскостная аппроксимация STEP |
| Rotation basis | 1e-9 | аналитическая реконструкция |
| THT P1–P5 | 1e-5 мм | наблюдено ≤ 7e-6 |
| THT T1 | 0.025 мм | наблюдено ≤ 0.021 |
| Bottom research | 1e-4 мм | research gate |

## 7. Риски

Evidence: `risk-register.md`.

Топ-3: R-04 (зазор обнулён), R-06 (фактический Bottom flip), R-17
(Preview/Sync расходятся). Rollback: Stage A/B без изменений; Stage C —
флаг обратно на legacy; Assembly — работа по копии, 146 fixture
хеширована; данные и backup не удаляются.

## 8. Неподтверждённые вопросы

Evidence: `open-questions.json`.

| ID | Вопрос | Блокирует |
|---|---|---|
| OQ-01 | Точный Altium transform Bottom для 0/90/180/−90 | Stage D |
| OQ-02 | Z модели и `GetOrigin` для ненулевого origin | Stage A/D |
| OQ-03 | Точность плоских граней AP214 | Stage A/B tolerances |
| OQ-04 | `SW-SYNC-CLEANUP-STATUS` ownership | Stage C apply |
| OQ-05 | Стабильность body ordinal | Stage A/B multi-body |
| OQ-06 | Per-category residual distribution | Stage B acceptance |

Эти вопросы не мешают planning-deliverables, но не позволяют объявить
план полностью готовым к активации.

## 9. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**.
- `dotnet test -c Release`: Core **284/284**, Altium **321/321**,
  SOLIDWORKS **449/449**, всего **1054/1054**.
- JSON deliverables: 8/8 parse.
- Production artifacts (PcbDoc, 146 Assembly/sidecar,
  `operator-placement-final.json`, representation plan) не изменены.
- Runtime-прогон Altium/SOLIDWORKS не выполнялся: задача planning-only,
  preflight не требовал тяжёлого прогона.
- Repeat Sync не запускался.

## 10. Изменённые файлы

- `.agent/DECISIONS.md` — D-044 (Proposed, planning).
- `.agent/calibrations/BRIDGE-000149/preflight.json`
- `.agent/calibrations/BRIDGE-000149/pipeline-analysis.md`
- `.agent/calibrations/BRIDGE-000149/dependency-map.json`
- `.agent/calibrations/BRIDGE-000149/architecture.md`
- `.agent/calibrations/BRIDGE-000149/coordinate-transform-contract.md`
- `.agent/calibrations/BRIDGE-000149/extractor-contract.json`
- `.agent/calibrations/BRIDGE-000149/placement-contract.json`
- `.agent/calibrations/BRIDGE-000149/migration-plan.md`
- `.agent/calibrations/BRIDGE-000149/regression-matrix.json`
- `.agent/calibrations/BRIDGE-000149/risk-register.md`
- `.agent/calibrations/BRIDGE-000149/change-inventory.json`
- `.agent/calibrations/BRIDGE-000149/pr-sequence.json`
- `.agent/calibrations/BRIDGE-000149/open-questions.json`
- `.agent/reports/BRIDGE-000149-report.md`

Исходный код, проект, Assembly, sidecar, PcbDoc, representation plan и
`operator-placement-final.json` не изменялись.

## 11. Commit SHA и PR

- Ветка: `agent/BRIDGE-000149-universal-seating-migration-plan`.
- Implementation commit: `d7a2232`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/110 (base `source`).
- Ветка стоит поверх BRIDGE-000148; merge не выполнялся, #107/#108/#109
  остаются открытыми.

## 12. История изменений

- 2026-12-03: preflight, pipeline analysis, architecture, coordinate
  contract, extractor/placement contracts, migration plan, regression
  matrix, risk register, change inventory, PR sequence, open questions,
  D-044, report.
