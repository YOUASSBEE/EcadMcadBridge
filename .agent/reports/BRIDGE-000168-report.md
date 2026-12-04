---
id: BRIDGE-000168
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-05T03:20:00+03:00
updated: 2026-12-05T03:20:00+03:00
base: agent/BRIDGE-000166-controlled-placement-fixture
branch: agent/BRIDGE-000168-standoffheight-placement
commit: 80befc4
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/127
related: [BRIDGE-000168, BRIDGE-000154, BRIDGE-000165, BRIDGE-000166]
---

# BRIDGE-000168 — StandoffHeight-Only Placement

## 1. Итог

Реализовано единое правило вертикального размещения:

```text
Top:    t_z = boardTop + StandoffHeight
Bottom: t_z = boardBottom - StandoffHeight   (формула сохранена, production не активирован)
```

`StandoffHeight` используется **со знаком**, без `abs`. Удалены из Top-расчёта:

- `TopStandoffMm = abs(standoff)`;
- `TopModelDzMm`;
- `asset origin Z`;
- `localMinZ`, bbox-min, seating/p_reference и SnapPoint.

X/Y и rotations не менялись. STEP transforms остаются в геометрии модели
и не применяются повторно в placement.

## 2. Изменённый код

`src/EcadMcadBridge.Core/Placement/PlacementTransformBuilder.cs`:

- Top origin: `frame.TopSurfaceZMm + request.StandoffHeightMm`;
- model state rotation (Rx/Ry/Rz) сохраняется, но `Dz` больше не влияет на Z;
- `AssetOriginLocalMm.Z` не вычитается (модель использует собственный STEP origin Z=0);
- удалены helper'ы `TopStandoffMm`/`TopModelDzMm`;
- Bottom formula и rotation/flip код не активированы в production; Bottom по-прежнему не генерируется placement plan.

`SolidWorksPlacementRequestBuilder` уже передаёт signed `StandoffHeightMm`
и `AssetOriginLocalMm = 0`; дополнительных изменений не потребовалось.

## 3. Unit tests

Добавлены/обновлены тесты в
`tests/EcadMcadBridge.Core.Tests/PlacementTransformTests.cs`:

- положительный StandoffHeight;
- отрицательный StandoffHeight;
- нулевой StandoffHeight;
- Top placement;
- IU → mm → signed StandoffHeight;
- rotation 0/90/180/270 без изменения Z origin при чисто плоском вращении;
- multi-solid equivalent requests deterministic;
- повторяемость transform calculation;
- `Dz` больше не добавляется к origin Z;
- asset origin Z больше не вычитается.

Обновлены старые тесты, ожидавшие `abs(standoff)` и `Dz`:

| Было | Стало |
|---|---|
| P1 origin `4.7570009` | `-3.14299854` |
| T1 origin `0.80700118` | `-0.58029856` |
| negative standoff `+3.95` | `-3.95` |
| `Dz` добавлялся к Z | `Dz` игнорируется |

Результаты:

```text
dotnet build EcadMcadBridge.sln -c Release: 0 warnings, 0 errors
Core tests:        371 passed, 0 failed
Altium tests:      332 passed, 0 failed
SolidWorks tests:  456 passed, 0 failed
Total:             1159 passed, 0 failed
```

## 4. Offline audit Dev_board

Formula: `0.80700118 + StandoffHeight`. Полный audit 130 строк:
`.agent/calibrations/BRIDGE-000168/offline-placement-audit.json`.

| Designator | StandoffHeight | New origin Z | Old abs(standoff) |
|---|---:|---:|---:|
| P1–P5 | −3,94999972 | **−3,14299854** | 4,75700090 |
| T1 | −1,38729974 | **−0,58029856** | 2,19430092 |
| C12 | −0,01700022 | **0,79000096** | 0,82400140 |
| L1 | 0,0127 | **0,81970118** | 0,81970118 |
| U1/U4/U6/U10 | 0,0127 | **0,81970118** | 0,81970118 |
| zero-standoff components | 0 | **0,80700118** | 0,80700118 |

Диапазон новых origin Z: `−3,14299854 … 0,81970118` мм.
Старые `abs`/`Dz` значения в audit приведены только для сравнения, не
используются.

## 5. Проверка единиц и матриц

- Altium IU → mm: `AltiumUnits.IuToMm/MmToIu`, тест round-trip.
- SOLIDWORKS internal units не участвуют в Core-расчёте; converter
  применяется на границе SolidWorks, как раньше.
- Порядок матриц не менялся: `T(pivot) * Rz(component) * T(-pivot)` вокруг
  базового `T(x,y,z) * R(model state) * T(-assetXY)`.
- STEP representation transforms остаются в геометрии; `AssetOrigin.Z` не
  вычитается повторно.
- X/Y placement не менялся.

## 6. Что осталось за рамками

- **Bottom production placement** не активирован; формула сохранена, но
  rotation/flip для Bottom не проверялись в runtime.
- **End-to-end Import → Apply → Save/Reopen → Repeat NoOp** не запускался.
  Для него нужен контролируемый план и установленная пара Add-in+CLI,
  собранная из этой ветки.
- Initial Assembly / native PCB pipeline (BRIDGE-000162+) всё ещё не
  реализован; для E2E нужна отдельная baseline-сборка.
- Runtime placement semantics на реальном SOLIDWORKSещё нужно подтвердить
  после установки артефактов.

## 7. План E2E (не выполнять автоматически)

1. Собрать Release из HEAD этой ветки.
2. Установить Add-in+CLI после штатного закрытия Altium; проверить SHA.
3. Создать/выбрать Bridge-owned baseline assembly с native PCB (отдельный
   этап initial assembly).
4. Выполнить один Import с новым correlation ID.
5. Проверить preview: ожидаемые Z по audit, отсутствие `abs`/`Dz`/p_ref
   поправок.
6. Apply → Save/Reopen → Repeat Import; ожидать NoOp.
7. При любом расхождении — остановиться и классифицировать.

## 8. Ограничения соблюдены

- исходный PcbDoc, BRIDGE-000146, sidecar и STEP assets не изменялись;
- второй Altium/SOLIDWORKS не запускался;
- пользовательские документы не закрывались, процессы не завершались;
- Bottom не активировался;
- Import/Apply/Repeat Sync не запускались;
- PR #124/#125/#126 не мержились.

## 9. Evidence

- `.agent/calibrations/BRIDGE-000168/offline-placement-audit.json` — 130
  компонентов, signed standoff, new origin Z, old abs comparison.
- Code/tests: `PlacementTransformBuilder.cs`,
  `PlacementTransformTests.cs`.

## 10. Commit и PR

- Implementation HEAD: `80befc43ed456617b5380d0dcc91873d42a44094`.
- PR #127: https://github.com/YOUASSBEE/EcadMcadBridge/pull/127
- База PR: `agent/BRIDGE-000166-controlled-placement-fixture` (stacked).
