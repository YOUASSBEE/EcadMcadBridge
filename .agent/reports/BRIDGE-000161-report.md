---
id: BRIDGE-000161
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-05T02:20:00+03:00
updated: 2026-12-05T02:20:00+03:00
base: agent/BRIDGE-000160-initial-assembly-preflight
branch: agent/BRIDGE-000161-placement-and-native-pcb
commit: 99ac54b
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/121
related: [BRIDGE-000160, BRIDGE-000154, BRIDGE-000153]
---

# BRIDGE-000161 — Placement Contract and Editable PCB

## 1. Итог

**Status: `blocked` на `placement-provenance-and-native-pcb-data`.**

Исследование выполнено, причина расхождений +4,0 мм и +1,4 мм установлена.
Однако оба блокера нельзя устранить только кодом на текущем пакете:

1. **p_reference отсутствует в Exchange Package** для всех 130 тел.
   Формула `boardTop + StandoffHeight − (R·p_reference).z` без этого поля
   не вычислима. Значения есть только в калибровке BRIDGE-000154, а
   переносить их как per-assembly correction запрещено.
2. **Native PCB builder не интегрирован в исходники.** Проверенный builder
   существует только как временная программа BRIDGE-000155; ему нужны
   15 drill holes, которых нет в пакете (в пакете есть только 4 mounting
   cutouts в outline).
3. **Initial Apply не умеет вставлять native PCB.** D-026 `Sync()` проверяет
   board, но пути вставки board occurrence нет.

Сборка BRIDGE-000161 не создавалась. Исходники, BRIDGE-000146, PcbDoc и
STEP assets не изменялись. Merge не выполнялся.

## 2. Контракт формулы

Принятая интерпретация:

```text
t_ref = boardTop + StandoffHeight − (R · p_reference).z
translation_z = t_ref − (R · p_reference).z
```

`t_ref` — целевая мировая Z точки `p_reference`; `translation_z` — Z
переноса модели. Никаких `Dz`, `localMinZ`, bbox или seating corrections
не добавляется.

Board: top `0,80700118`, bottom `−0,80700118`, thickness `1,61400236 мм`.

## 3. Trace P1 и T1

| Поле | P1 | T1 |
|---|---|---|
| StandoffHeight | −3,94999972 | −1,38729974 |
| Источник standoff | Altium `IPCB_ComponentBody.GetStandoffHeight` → package `models.json` | то же |
| STEP asset SHA | `ec63f305…5560e` | `fc7665a8…069f7` |
| `p_reference` local | `[-0,181618; 0,25; −3,95]` | `[0; 0; 0]` |
| Источник p_reference | BRIDGE-000154 `placement-transform-report.json` (THT pin reference) | BRIDGE-000154 (subassembly model origin) |
| Rotation | component −90°, model Rz 270° | model Rx 90°, Rz −90° |
| Board top | 0,80700118 | 0,80700118 |
| Target reference Z | **0,80700118** | **−0,58029856** |
| Transform origin Z | **4,75700090** | **−0,58029856** |
| Old BRIDGE-000146 origin Z | 0,75700118 | −0,59299882 |
| Δ vs old | **+4,000** | **+0,0127** (к старой origin) |
| Old part | `ec63…-cf71….sldprt` | `sub-T1-38e3d25f57bd.SLDASM` |
| New part | `ec63….SLDPRT` | `fc7665….SLDPRT` |

### Причина +4,0 мм (P1–P5)

BRIDGE-000146 использовал старый model-state part variant с другим
локальным origin. По утверждённой формуле текущий asset даёт origin
`4,757`; старый `0,757` переносить нельзя. Текущий sync builder для P1–P5
уже выдаёт `4,757`, то есть по формуле корректен.

### Причина +1,4 мм (T1)

Старая T1 — subassembly с `p_reference = (0,0,0)`. Новая T1 — одиночный
Part. Текущий sync builder добавляет `Dz` и `abs(standoff)` и получает
origin `0,807`; формула с `p_reference = (0,0,0)` даёт `−0,5803`, то есть
на 1,4 мм ниже. Это дефект текущего `PlacementTransformBuilder`:
используются `TopStandoffMm = abs(standoff)` и `TopModelDzMm = dz` вместо
членов формулы.

Вывод: для T1 формула физически корректна и совпадает с BRIDGE-000154
(`−0,58029856`). Для P1–P5 `4,757` также соответствует формуле. Но
применить это ко всем 130 компонентам нельзя без `p_reference`.

## 4. Почему нельзя применить формулу ко всем 130

Пакет `ee1b86bf…`, `models/models.json`, поля body:

```text
bodyOrdinal, representation, sourceOrigin, assetAcquisition, assetFormat,
assetPath, bodyProjection, modelStateSource, standoffHeight, overallHeight,
sdkOrigin, sdkState, modelRotationDegRaw
```

`p_reference`/`localMin` в пакете **отсутствует** (0 из 130). Значения
есть только в `.agent/calibrations/BRIDGE-000154/placement-transform-report.json`.
Использовать их как источник для production pipeline — значит вносить
per-assembly correction, что запрещено разделом A.

Следовательно, корректное решение — расширить модель пакета полем
`pReferenceLocalMm` (или `localMinZMm`) и заполнять его в Altium exporter
из `IPCB_ComponentBody` geometry. Без этого initial apply должен fail
closed.

## 5. Native PCB builder

Проверенный builder найден:

`C:\Users\Anton\AppData\Local\Temp\bridge-155-pcb\Program.cs`

Он создаёт:

- `PCB_Outline_Extrude` — sketch 70 × 50 мм + extrude `1,614003` мм;
- `PCB_TopNotch_Cut` — верхний вырез;
- 15 pad holes из `bridge-128-holes.json`;
- 4 mounting cutouts `(3,3)`, `(67,3)`, `(3,47)`, `(67,47)`, R 1,6 мм;
- цвет `RGB 24/80/33` из board STEP `COLOUR_RGB`;
- одну body, feature tree сохраняется после Save/Reopen.

Но:

- builder не входит в `src/`, это временная программа;
- 15 drill holes отсутствуют в пакете; `board.snapshot.json` содержит
  только 4 mounting cutouts в outline;
- жёстко заданы 70 × 50 и координаты отверстий;
- нет production-сервиса и тестов.

Для интеграции нужен package-level drill/cutout catalog (15 holes + 4
cutouts) и `SolidWorksNativePcbBuilder` в `src/`.

## 6. Initial Assembly Pipeline

Текущее состояние:

| Операция | Что делает |
|---|---|
| D-031 `--bootstrap` | создаёт пустую `.SLDASM` + пустой Verified sidecar |
| D-026 `--sync-apply` | добавляет component occurrences, пишет history; **board occurrence не вставляет** |
| Repeat Sync | обновляет существующую сборку |

Требуемый Initial Apply (native PCB + 112 Top + ownership) в текущем коде
отсутствует. Нужен отдельный этап:

1. bootstrap empty assembly;
2. native PCB build + insert as fixed `BRIDGE-BOARD`;
3. insert 112 Top occurrences;
4. write Verified history;
5. Save/Reopen + preview NoOp.

## 7. Что не выполнялось

- сборка BRIDGE-000161 и `Acceptance\BRIDGE-000161` — не создавались;
- bootstrap / initial apply / save / reopen / screenshots / preview — не
  запускались;
- BRIDGE-000146, sidecar, PcbDoc, STEP assets — не изменялись;
- процессы не завершались, документы не закрывались;
- merge не выполнялся.

## 8. Варианты решения

1. **Рекомендуется:** отдельная задача на расширение package model catalog
   (`pReferenceLocalMm`/`localMinZMm`) и board drill catalog, затем
   интегрировать native PCB builder и Initial Apply. После этого preflight
   можно строить без эвристик.
2. Разрешить использование калибровочных `p_reference` и drill data из
   BRIDGE-000154/155 как временный acceptance source (явное исключение из
   правила «no per-assembly correction»), с фиксацией provenance.
3. Оставить P1–P5/T1 в blocked-состоянии и создать сборку без них — не
   соответствует цели и не рекомендуется.

## 9. Evidence

- `.agent/calibrations/BRIDGE-000161/research.json` — формула, trace P1/T1,
  data gap, native PCB assessment, initial pipeline assessment.
- `.agent/calibrations/BRIDGE-000154/placement-transform-report.json` —
  p_reference и 130-row baseline.
- `.agent/calibrations/BRIDGE-000153/p1p5-correction.json` — operator
  arrangement и причина +4,0 мм.
- temp builder: `C:\Users\Anton\AppData\Local\Temp\bridge-155-pcb\Program.cs`.

## 10. Commit и PR

- Research HEAD: `99ac54b9ead75ae389bfb70804bbd9c908c4e2a6`.
- PR #121: https://github.com/YOUASSBEE/EcadMcadBridge/pull/121
- База PR: `agent/BRIDGE-000160-initial-assembly-preflight` (stacked).
