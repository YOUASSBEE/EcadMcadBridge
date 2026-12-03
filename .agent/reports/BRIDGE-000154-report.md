---
id: BRIDGE-000154
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-04T01:10:00+03:00
updated: 2026-12-04T02:05:00+03:00
base: source
branch: agent/BRIDGE-000154-standoffheight-editable-pcb
commit: pending
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/114
related: [BRIDGE-000153, BRIDGE-000152, BRIDGE-000151, BRIDGE-000150, BRIDGE-000146]
---

# BRIDGE-000154 — StandoffHeight Placement and Editable PCB

## 1. Итог

**Status: `ready_for_review`.** Высота всех размещённых компонентов задаётся
только `StandoffHeight`; PCB — редактируемый native Part с восстановленным
верхним вырезом.

- 130 компонентов проверены по StandoffHeight (BRIDGE-000147 audit).
- 127 размещены в новой сборке (109 Top + 18 Bottom experimental);
  3 Geometryless (`C3`, `C4`, `C5`) тела не имеют (D-043).
- Формула: Top `boardTop + StandoffHeight − (R·p_reference).z`,
  Bottom `boardBottom − StandoffHeight − (R·p_reference).z`.
- `p_reference` — точка модели, от которой отсчитывается StandoffHeight
  (уточнение оператора: StandoffHeight задаётся относительно начала
  компонента, поэтому смещение начала модели надо вычесть).
- PCB: sketch 70 × 50 + Extrude 1,61400236 мм + 15 pad-отверстий +
  4 mounting-выреза + восстановленный верхний вырез `PCB_TopNotch_Cut`.
- Save/Reopen: 128/128; `GetComponentByID` 128/128.
- 20 скриншотов сборки + скриншот дерева построения PCB.
- Bottom размещён как экспериментальная группа; production Bottom
  не активирован (OQ-01).

`ready_for_review`, а не `passed`, потому что фактический Altium Bottom
transform / `FlippedOnLayer` остаётся неподтверждённым (OQ-01), и три
Geometryless-компонента не имеют тела по D-043.

## 2. Контракт высоты

Evidence: `standoffheight-source-audit.json`,
`placement-transform-report.json`, `placement-comparison.json`,
`Acceptance\BRIDGE-000154\seating-probe.json`.

Источник: `IPCB_ComponentBody.GetStandoffHeight` (C-104), значения из
BRIDGE-000147 seating audit.

| Класс StandoffHeight | Кол-во |
|---|---:|
| positive | 10 |
| negative | 12 |
| zero | 108 |
| Geometryless (без тела) | 3 |

Формула применена буквально, с одним уточнением оператора: StandoffHeight
измеряется относительно начала компонента, поэтому в формулу входит
`p_reference` — локальная точка модели, которая несёт опорную геометрию:

- Top Part: локальная точка, дающая нижнюю точку модели; для P1–P5 это
  кончики выводов (`z = −3,95`), для SMD — нижняя грань корпуса;
- Bottom Part: соответствующая верхняя точка (экспериментально);
- T1 Subassembly: начало координат `(0,0,0)`, как в подтверждённой
  сборке BRIDGE-000153.

`Dz`, `localMinZ` как высота, bbox height, старые индивидуальные
поправки и подгонка под BRIDGE-000146/000153 **не используются**.

### 2.1 Контрольные Z

| Designator | StandoffHeight | Новый Z | Δ к 146 |
|---|---:|---:|---:|
| P1–P5 | −3,94999972 | **0,80700127** | +0,05000009 |
| T1 | −1,38729974 | **−0,58029856** | +0,01270026 |
| L1 | 0,0127 | **1,01970117** | −0,01269961 |
| U1/U4/U6/U10 | 0,0127 | **1,36970118** | −0,01269890 |
| UA1/UA2 | 0,0127 | **1,91470114** | −0,01269912 |
| Q5/Q6 | −0,07500112 | **0,80700006** | −0,07500224 |
| C12 | −0,01700022 | **1,42700098** | −0,01699918 |
| Bottom 18 | 0 | **−0,80700118** | −0,00000050 |

Изменения относительно BRIDGE-000146: 108 совпадают, 6 поднялись,
13 опустились. Это прямое следствие контракта, а не подгонка.

### 2.2 Посадка P1–P5

Первый проход с `p_reference = (0,0,0)` утопил P1–P5 на 3,9 мм: нижняя
грань корпуса оказывалась на `Z = −3,093` при верхней плоскости платы
`0,807`. После учёта начала модели нижняя грань корпуса P1–P5 находится
на `Z = 0,857` (на 0,05 мм выше платы — это собственное смещение
импортированной модели), а выводы проходят сквозь плату. T1 не изменился
(`−0,58029856`) и остаётся в подтверждённой посадке.

## 3. Новая сборка

Evidence: `save-reopen-report.json`, `placement-transform-report.json`.

| Параметр | Значение |
|---|---|
| Path | `Acceptance\BRIDGE-000154\Dev_board_standoffheight.SLDASM` |
| SHA-256 | `dfbc86d63f532427346419fa7b1a98d6a473b320c68268c290cb7faca1ab5f10` |
| Sidecar | `Dev_board_standoffheight.bridge-sync.json` |
| Sidecar SHA-256 | `e84128baf63a1d6c9bcd01d1cfaa535dc481a987e0d78f2f42765270164b8aaa` |
| Components | 127 (109 Top + 18 Bottom experimental) |
| Board | 1 editable PCB Part |
| Occurrences | 128 |
| GetComponentByID | 128/128 |
| Temp/missing refs | 0 |

Старые 146/153 не изменялись (см. `artifact-integrity.json`).

## 4. Editable PCB

Evidence: `pcb-feature-tree-report.json`,
`Acceptance\BRIDGE-000154\screenshots\pcb-feature-tree.png`.

PCB Part: `Acceptance\BRIDGE-000154\Dev_board_editable.SLDPRT`,
SHA `31808c425399f61a9cd103fb7b2bc43418d713803c3e1d8069ca9b8f7c05196f`.

- Контур — редактируемый sketch (70 × 50 мм).
- Толщина — Extrude `1,61400236 мм`, feature `PCB_Outline_Extrude`.
- 15 pad drill holes + 4 mounting cutouts — внутренние контуры sketch.
- Верхний вырез восстановлен отдельным cut-фичером
  `PCB_TopNotch_Cut`: `X 30,039…37,139`, `Z 35,109…50` (по исходной
  STEP-плате; в первом проходе он был потерян).
- Body count: 1; 29 граней, из них 19 цилиндрических; в сборке тот же
  Part с 29 гранями (вырез присутствует).
- Feature tree: `Спереди`, `Сверху`, `Справа`, `PCB_Outline_Extrude`,
  `PCB_TopNotch_Cut`, `Твердые тела(1)`.
- PCB occurrence зафиксирован в сборке; при изменении sketch/extrude/cut
  модель перестраивается средствами SOLIDWORKS.

Ограничение: отверстия взяты из подтверждённого Altium drill list
(`bridge-128-holes.json`); живой вызов Altium Pad API в этом проходе
не выполнялся.

## 5. Компоненты

- Использованы существующие native Part/Subassembly из BridgeCache,
  полученные из подтверждённых STEP assets.
- Геометрия не редактировалась, Boolean-операции не выполнялись,
  фиктивные выводы не создавались.
- Identity хранится в sidecar (GetID + BridgeOccurrenceId), не в имени
  Feature/файла.
- Для 3 Geometryless (`C3`/`C4`/`C5`) тело не создавалось (D-043).

## 6. Bottom

18 Bottom размещены в новой сборке как экспериментальная группа:
`C34, C35, C36, C37, D9, R43–R53, U11, U12`.

- Z = `−0,80700118` (StandoffHeight 0).
- `getID` и transforms записаны в `bottom-transform-evidence.json`.
- Фактический Altium `FlippedOnLayer`/handedness **не подтверждён**;
  production Bottom disabled.
- Bottom требует отдельной визуальной приёмки.

## 7. Визуальная проверка

Скриншоты: `Acceptance\BRIDGE-000154\screenshots\`.

- `pcb-feature-tree.png` — дерево PCB с вырезом `PCB_TopNotch_Cut`.
- `isometric`, `top`, `bottom`, `side`.
- `close-P1-P5`, `side-close-P1-P5` — корпуса стоят на верхней
  плоскости, выводы проходят сквозь плату.
- `close-T1`, `side-close-T1` — посадка не изменилась.
- `close-J1/J2`, side close-ups.
- `close-gap-L1/U1/UA1`, side close-ups.
- `close-Q5-Q6`, side close-up.

Вырез в сборке закрыт сверху модулем, установленным над ним, поэтому на
фронтальных видах его не видно; в Part он подтверждён деревом построения,
а в сборке — 29 гранями тела PCB против 25 у прямоугольной заготовки.

## 8. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**.
- `dotnet test -c Release`: Core **364**, Altium **323**,
  SOLIDWORKS **449** — **1136/1136**.
- SOLIDWORKS 2026 SP3.2 (`34.3.2`, `sw2026_SP03/d260702.008/`):
  сборка открыта, SaveAs3/CloseDoc/OpenDoc6, все 128 occurrence
  разрешены, transform readback совпал.
- `artifact-integrity.json`: PcbDoc, 146 Assembly/sidecar, 153
  Assembly/sidecar не изменены.
- Геометрическая проверка посадки: нижняя грань корпуса P1–P5
  `Z = 0,857` при `boardTop = 0,807`; T1 `Z = −0,58029856`.

## 9. Ограничения

1. Bottom transform не подтверждён (OQ-01); production disabled.
2. Отверстия PCB взяты из подтверждённого Altium drill list, не из
   live Pad API в этом проходе.
3. Три Geometryless без тела (D-043).
4. `IPCB_ComponentBody.StandoffHeight` — свойство тела, а не готовая
   компонентная высота; контракт применён по указанию оператора, а
   `p_reference` учитывает начало конкретной модели. Значения и дельты
   зафиксированы для проверки.

## 10. Git

- Ветка: `agent/BRIDGE-000154-standoffheight-editable-pcb`.
- Реализация: `329ee8f`; исправление выреза и посадки — текущий commit
  (см. front matter после обновления).
- PR #114: https://github.com/YOUASSBEE/EcadMcadBridge/pull/114
  (base `source`, open, не merged).
- PR #107–#113 остаются открытыми.

## 11. История

- 2026-12-04: StandoffHeight audit, placement comparison, new assembly,
  editable PCB Part, Save/Reopen, screenshots, evidence.
- 2026-12-04: оператор указал на потерянный вырез и неверную посадку
  P1–P5. Вырез восстановлен (`PCB_TopNotch_Cut`); `p_reference`
  переведён с `(0,0,0)` на опорную точку модели, сборка пересобрана,
  P1–P5 посажены на плату, T1 сохранён, evidence и скриншоты обновлены.
