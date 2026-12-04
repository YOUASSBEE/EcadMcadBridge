---
id: BRIDGE-000162
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-05T02:55:00+03:00
updated: 2026-12-05T02:55:00+03:00
base: agent/BRIDGE-000161-placement-and-native-pcb
branch: agent/BRIDGE-000162-package-geometry-and-initial-apply
commit: a5a2706
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/122
related: [BRIDGE-000161, BRIDGE-000154, BRIDGE-000155]
---

# BRIDGE-000162 — Package Geometry Metadata and Native Initial Apply

## 1. Итог

**Status: `blocked` на `reference-geometry-source-unproven`.**

Для реализации schema `pReferenceLocalMm` требуется достоверный источник
опорной точки из Altium API. Документированный интерфейс
`IPCB_ComponentBody` его не предоставляет:

- есть `GetStandoffHeight()` / `GetOverallHeight()`;
- есть model state и `GetModel()`;
- есть `GetState_SnapCount()` / `GetState_SnapPoint(int)`;
- **нет** методов геометрии, локального bbox, вершин или local-min.

`GetState_SnapPoint` — единственный кандидат, но его семантика (что именно
за точка, в какой системе координат, связана ли она с lowest geometry point
или THT reference) не подтверждена ни в `SDK_API_LEDGER.md`, ни runtime
исследованием. Использовать его как production `pReferenceLocalMm` нельзя.

Использовать STEP-геометрию, bbox, `sdkOrigin` или калибровки 154/155 как
fallback запрещено условиями задачи. Поэтому schema/export/placement fix
не реализовывались: это была бы эвристика.

Сборка `Acceptance\BRIDGE-000162` не создавалась. Код не менялся.

## 2. Что подтверждено

### 2.1 Altium API

`PCB.IPCB_ComponentBody` (Altium.SDK.Interfaces.dll, AD26):

```text
GetStandoffHeight()
GetOverallHeight()
GetModel() / SetModel()
GetState_ModelHasChanged()
GetState_SnapCount()
GetState_SnapPoint(int)
SaveModelToFile(string)
```

Геометрических методов (vertices, bbox, local min/max) нет. `IPCB_Model`
даёт origin/state/type/embed, но не локальную геометрию тела.

`GetState_SnapPoint` не описан в ledger как reference geometry и не
проверялся на P1/T1. Его нельзя silently приравнять к `p_reference`.

### 2.2 Board drill catalog

Board drill catalog **реализуем**: подтверждены

- `IPCB_Pad.GetState_XLocation/YLocation/HoleSize/HoleWidth/HoleRotation/Plated`
  (C-38, C-123);
- `IPCB_Via.GetState_XLocation/YLocation/HoleSize/Size` (C-43).

Ожидаемые 15 pad holes и 4 mounting cutouts можно извлечь и валидировать.
Но без `pReferenceLocalMm` Initial Apply всё равно не может корректно
разместить компоненты, поэтому каталог не добавлялся отдельным
полу-рабочим PR.

### 2.3 Placement defect

Подтверждён дефект текущего `PlacementTransformBuilder`:

```text
TopStandoffMm = abs(standoff)
TopModelDzMm = dz
translationZ = boardTop + abs(standoff) + dz
```

Для T1 это даёт `0,80700118` вместо требуемого `−0,58029856` (+1,4 мм).
Для P1–P5 формула даёт `4,75700090`; старые `0,757` из BRIDGE-000146 не
переносятся.

Исправление формулы невозможно без `p_reference` для всех 130 тел:
без него P1–P5/T1 можно посчитать по калибровке, но остальные 124 — нет.

### 2.4 Native PCB builder

Проверенный builder существует только как временная программа
`C:\Users\Anton\AppData\Local\Temp\bridge-155-pcb\Program.cs`. Он умеет
`PCB_Outline_Extrude`, `PCB_TopNotch_Cut`, 15 holes, 4 cutouts, толщину и
цвет, но:

- не входит в `src/`;
- 70×50, отверстия и cutouts захардкожены;
- 15 drill holes отсутствуют в пакете;
- production-сервиса и тестов нет.

### 2.5 Initial Apply

D-031 bootstrap создаёт пустую сборку; D-026 sync проверяет board, но не
вставляет native PCB. Отдельного Initial Apply нет.

## 3. Почему не реализовано частично

Любой из вариантов ниже нарушает ограничения:

- взять `p_reference` из `.agent/calibrations/BRIDGE-000154` — запрещённый
  calibration fallback;
- вычислить по STEP origin/bbox — прямо запрещено разделом 1;
- использовать `GetState_SnapPoint` без проверки — эвристика;
- использовать один body reference для multi-body/multi-model —
  запрещено;
- создать PCB и компоненты без p_reference — неверное положение.

Поэтому schema/export/placement/native PCB/Initial Apply не добавлялись.

## 4. Что нужно для разблокировки

1. **Runtime-исследование `GetState_SnapPoint`**: на P1–P5/T1 и нескольких
   SMD/многокорпусных компонентах получить snap count/points, сопоставить
   с известными `pReferenceLocal` из 154 и с геометрией STEP; доказать
   семантику и единицы. Если совпадает — задокументировать в
   `SDK_API_LEDGER.md` и использовать как источник `pReferenceLocalMm`.
2. Если snap points не подходят — отдельное решение разрешить извлечение
   `pReferenceLocalMm` из экспортированного STEP asset (геометрия, не
   origin/bbox) как часть package exporter. Это меняет ограничение
   раздела 1 и требует явного согласия.
3. После появления источника — реализовать:
   - schema `pReferenceLocalMm` + provenance + validity/error;
   - формулу `PlacementTransformBuilder`;
   - board drill catalog (API уже подтверждён);
   - native PCB builder в `src/`;
   - Initial Apply (PCB + 112 Top + history);
   - tests и preflight.

## 5. Что не выполнялось

- schema/JSON/validator/placement/native PCB/Initial Apply — не менялись;
- сборка и `Acceptance\BRIDGE-000162` — не создавались;
- bootstrap/apply/save/reopen/preview — не запускались;
- BRIDGE-000146, PcbDoc, STEP assets — не изменялись;
- процессы не завершались, документы не закрывались;
- merge не выполнялся.

## 6. Evidence

- `.agent/calibrations/BRIDGE-000162/assessment.json` — API inspection,
  source gap, board drill feasibility, placement/native-PCB/Initial Apply
  assessment.

## 7. Commit и PR

- Assessment HEAD: `a5a27061acd2ac1a9d0a030bfbbd1935093cbfbc`.
- PR #122: https://github.com/YOUASSBEE/EcadMcadBridge/pull/122
- База PR: `agent/BRIDGE-000161-placement-and-native-pcb` (stacked).
