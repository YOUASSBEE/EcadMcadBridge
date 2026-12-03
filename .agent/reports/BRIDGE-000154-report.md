---
id: BRIDGE-000154
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-04T01:10:00+03:00
updated: 2026-12-04T01:10:00+03:00
base: source
branch: agent/BRIDGE-000154-standoffheight-editable-pcb
commit: 329ee8f
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/114
related: [BRIDGE-000153, BRIDGE-000152, BRIDGE-000151, BRIDGE-000150, BRIDGE-000146]
---

# BRIDGE-000154 — StandoffHeight Placement and Editable PCB

## 1. Итог

**Status: `partial`.**

- Высота всех 127 размещённых компонентов рассчитана по единому контракту:
  Top `boardTop + StandoffHeight`, Bottom `boardBottom − StandoffHeight`,
  `p_reference = (0,0,0)`.
- Построена новая сборка `BRIDGE-000154`, отдельно от 146/153.
- PCB построена как **редактируемый native Part**: sketch контура +
  Extrude + отверстия/вырезы, 19 цилиндрических отверстий.
- Компоненты — существующие immutable native Part/Subassembly
  (STEP-derived), без редактирования геометрии.
- Save/Reopen: 128/128; `GetComponentByID` 128/128.
- 20 скриншотов сборки + скриншот дерева построения PCB.
- Bottom размещён как экспериментальная группа (18), production
  Bottom не активирован.

`partial`, а не `passed`, потому что фактический Altium Bottom
transform / `FlippedOnLayer` остаётся неподтверждённым (OQ-01), и три
Geometryless-компонента не имеют тела по D-043.

## 2. Единый контракт высоты

Evidence: `standoffheight-source-audit.json`,
`placement-transform-report.json`, `placement-comparison.json`.

Источник: `IPCB_ComponentBody.GetStandoffHeight` (C-104), значения из
BRIDGE-000147 seating audit.

| Класс StandoffHeight | Кол-во |
|---|---:|
| positive | 10 |
| negative | 12 |
| zero | 108 |
| Geometryless (без тела) | 3 |

Формула применена буквально:

- Top: `t_z = 0.80700118 + StandoffHeight`;
- Bottom: `t_z = −0.80700118 − StandoffHeight`.

`Dz`, `localMinZ`, bbox и старые индивидуальные поправки **не
используются**. `p_reference = (0,0,0)`; ориентация `R` берётся из
подтверждённого Altium placement.

### 2.1 Новые Z для контрольных групп

| Designator | StandoffHeight | Новый Z |
|---|---:|---:|
| P1–P5 | −3.94999972 | **−3.14299854** |
| T1 | −1.38729974 | **−0.58029856** |
| L1 | 0.0127 | **0.81970118** |
| U1/U4/U6/U10 | 0.0127 | **0.81970118** |
| UA1/UA2 | 0.0127 | **0.81970118** |
| Q5/Q6 | −0.07500112 | **0.73200006** |
| C12 | −0.01700022 | **0.79000096** |
| Bottom 18 | 0 | **−0.80700118** |

Изменения относительно BRIDGE-000146:

| Группа | ΔZ |
|---|---:|
| P1–P5 | −3.89999972 |
| UA1/UA2 | −1.10769908 |
| C12 | −0.65399920 |
| U1/U4/U6/U10 | −0.56269890 |
| L1 | −0.21269960 |
| Q5/Q6 | −0.15000224 |
| T1 | +0.01270026 |

Эти изменения **не подгонялись** под BRIDGE-000146/000153: это прямое
следствие нового контракта. Они зафиксированы в
`placement-comparison.json`; 108 компонентов с нулевым standoff
совпадают с прежним Z, 22 изменились.

## 3. Новая сборка

Evidence: `save-reopen-report.json`, `placement-transform-report.json`.

| Параметр | Значение |
|---|---|
| Path | `Acceptance\BRIDGE-000154\Dev_board_standoffheight.SLDASM` |
| SHA-256 | `35a30752f428f592858c205dffee662c8116431b44edc8dad3661ce8f43fd304` |
| Sidecar | `Dev_board_standoffheight.bridge-sync.json` |
| Sidecar SHA-256 | `ccc647bba2606c89b8d53c5ca73a71584b0714fb1163a5b73f64d845813ec18b` |
| Components | 127 (109 Top + 18 Bottom experimental) |
| Board | 1 editable PCB Part |
| Occurrences | 128 |
| GetComponentByID | 128/128 |
| Temp/missing refs | 0 |

Старые 146/153 не изменялись.

## 4. Editable PCB

Evidence: `pcb-feature-tree-report.json`,
`Acceptance\BRIDGE-000154\screenshots\pcb-feature-tree.png`.

PCB Part: `Acceptance\BRIDGE-000154\Dev_board_editable.SLDPRT`,
SHA `625db42b01485ac50aaee7c39da8b0238ab58eeab566ec831b48e4fbf2dcd857`.

- Контур — редактируемый sketch (70 × 50 мм).
- Толщина — Extrude `1.61400236 мм`, feature `PCB_Outline_Extrude`.
- 15 pad drill holes + 4 mounting cutouts — внутренние контуры
  редактируемого sketch; 19 цилиндрических поверхностей в теле.
- Body count: 1.
- Feature tree: `Спереди`, `Сверху`, `Справа`, `PCB_Outline_Extrude`,
  `Твердые тела(1)`.
- PCB occurrence зафиксирован в сборке; при изменении sketch/extrude
  модель перестраивается средствами SOLIDWORKS.

Ограничение: в этом проходе отверстия взяты из подтверждённого
Altium drill list (`bridge-128-holes.json`); живой вызов Altium Pad API
не выполнялся. Контур/толщина/вырезы редактируемы.

## 5. Компоненты

- Использованы существующие native Part/Subassembly из BridgeCache,
  полученные из подтверждённых STEP assets.
- Геометрия не редактировалась, Boolean-операции не выполнялись,
  фиктивные выводы не создавались.
- Identity хранится в sidecar (GetID + BridgeOccurrenceId), не в имени
  Feature/файла.
- Для 3 Geometryless (C3/C4/C5) тело не создавалось (D-043).

## 6. Bottom

18 Bottom размещены в новой сборке как экспериментальная группа:
`C34, C35, C36, C37, D9, R43–R53, U11, U12`.

- Z = `−0.80700118` (StandoffHeight 0).
- `getID` и transforms записаны в `bottom-transform-evidence.json`.
- Фактический Altium `FlippedOnLayer`/handedness **не подтверждён**;
  production Bottom disabled.
- Bottom требует отдельной визуальной приёмки.

## 7. Визуальная проверка

Скриншоты: `Acceptance\BRIDGE-000154\screenshots\`.

- `pcb-feature-tree.png` — дерево построения PCB.
- `isometric`, `top`, `bottom`, `side`.
- `close-P1-P5`, `side-close-P1-P5`.
- `close-T1`, `side-close-T1`.
- `close-J1/J2`, side close-ups.
- `close-gap-L1/U1/UA1`, side close-ups.
- `close-Q5-Q6`, side close-up.

Проверено: компоненты не редактируют тела друг друга, PCB
перестраивается из sketch/extrude, сборка открывается после Save/Reopen.
P1–P5/T1 стоят на новых Z по контракту; их положение заметно
отличается от BRIDGE-000153, что ожидаемо для нового правила.

## 8. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**.
- `dotnet test -c Release`: Core **364**, Altium **323**,
  SOLIDWORKS **449** — **1136/1136**.
- `artifact-integrity.json`: PcbDoc, 146 Assembly/sidecar, 153
  Assembly/sidecar не изменены.

## 9. Ограничения

1. Bottom transform не подтверждён (OQ-01); production disabled.
2. Отверстия PCB взяты из подтверждённого Altium drill list, не из
   live Pad API в этом проходе.
3. Три Geometryless без тела (D-043).
4. Семантика `IPCB_ComponentBody.StandoffHeight` — это свойство тела,
   не компонентная высота; контракт применён по указанию оператора.
   Значения и изменения зафиксированы для проверки.

## 10. Git

- Ветка: `agent/BRIDGE-000154-standoffheight-editable-pcb`.
- Implementation commit: `329ee8f`.
- PR #114: https://github.com/YOUASSBEE/EcadMcadBridge/pull/114 (base `source`, open, не merged).
- PR #107–#113 остаются открытыми.

## 11. История

- 2026-12-04: StandoffHeight audit, placement comparison, new assembly,
  editable PCB Part, Save/Reopen, screenshots, evidence.
