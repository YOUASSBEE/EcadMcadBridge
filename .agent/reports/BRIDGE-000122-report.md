---
id: BRIDGE-000122
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-03T16:45:00+03:00
updated: 2026-12-03T16:45:00+03:00
base: source
branch: agent/BRIDGE-000122-physical-mounting
commit: 4fe8764
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/85
related: [BRIDGE-000121, BRIDGE-000120, BRIDGE-000119, BRIDGE-000118]
---

# BRIDGE-000122 — Physical component-to-PCB mounting validation

## 1. Итог

**Status: `passed`** для физического положения корпусов относительно PCB.

**Lead-to-hole alignment: `ProvenanceIncomplete`** — package не содержит
геометрии отверстий, а STEP-выводы T1/P1–P5 не выходят ниже корпуса.

Установленная причина визуального «висения»:

- BRIDGE-000120 ошибочно отбросил `ModelState.Dz` у T1 и поднял корпус
  на `1.3873 мм` над платой;
- BRIDGE-000121 исправил это: T1 и P1–P5 стоят на PCB top
  (`0.0000 мм` clearance);
- BRIDGE-000122 подтвердил, что после 121 ни один геометрический компонент
  не висит над платой: максимальный clearance `0.0254 мм`, и он относится
  к SMD standoff/выводам, а не к корпусу.

Новая acceptance-сборка:

`C:\Users\Anton\AppData\Local\EcadMcadBridge\Acceptance\BRIDGE-000122\BRIDGE-000122-Dev-board.SLDASM`

- 122 SHA: `BA2B814B…69D1F` (идентична 121 — размещение не менялось);
- 121 SHA: `BA2B814B…69D1F`;
- 120 SHA: `EA0A9AB1…AE98`;
- 119 SHA: `15A1F820…C255CC`;
- source PCB SHA: `0B3D67B6…D167F`.

## 2. Сравнение baseline

| Компонент | 119, мм от PCB top | 120, мм | 121, мм | 122, мм |
|---|---:|---:|---:|---:|
| T1 | −2.7746 | +1.3873 | 0.0000 | **0.0000** |
| P1 | −7.9000 | 0.0000 | 0.0000 | **0.0000** |
| P2 | −7.9000 | 0.0000 | 0.0000 | **0.0000** |
| P3 | −7.9000 | 0.0000 | 0.0000 | **0.0000** |
| P4 | −7.9000 | 0.0000 | 0.0000 | **0.0000** |
| P5 | −7.9000 | 0.0000 | 0.0000 | **0.0000** |

Изменений размещения в 122 относительно 121 нет. 122 — контрольная
сборка, доказывающая физическую посадку и отсутствие скрытого hover.

## 3. Полный аудит 130 компонентов

Evidence: `.agent/calibrations/BRIDGE-000122/physical-audit.json`.

Для каждого компонента измерена фактическая lowest geometry относительно
PCB surface:

| Показатель | Значение |
|---|---:|
| Logical components | 130 |
| Geometric components с bbox | 127 |
| Geometryless (нет тела) | 3 |
| Mounted (−0.01…0.03 мм) | **127** |
| Hovering (> 0.03 мм) | **0** |
| Penetrating (< −0.01 мм) | **0** |
| Max Top clearance | 0.0254 мм |
| Max Bottom clearance | ~0.0000 мм |

Максимальный Top clearance `0.0254 мм` относится к SMD-компонентам
(U1, U4, U6, U10, UA1, UA2, L1 и др.) и соответствует standoff/паяльному
зазору; корпус не висит.

3 Geometryless: C3, C4, C5 — логические occurrences без тела
(`bodyCount=0`, `bbox=null`), что подтверждено в 119/121.

## 4. Эталонные компоненты

Evidence: `.agent/calibrations/BRIDGE-000122/reference-components.json`.

| Компонент | Тип | Transform Z | Lowest geometry | Clearance |
|---|---|---:|---:|---:|
| T1 | THT subassembly | +0.807001 | +0.807001 | 0.0000 |
| P1 | THT connector | +4.757001 | +0.807001 | 0.0000 |
| R1 | SMD resistor | +0.807001 | +0.807001 | 0.0000 |

Независимая проверка:

- **T1**: монтажная плоскость — нижний structural body; local Z = 0;
  origin = PCB top, корпус и нижний core на PCB.
- **P1**: монтажная плоскость — housing body, local Z = −3.95;
  origin = +4.757, housing bottom = +0.807 (PCB top).
- **R1**: SMD body/pads; transform Z = +0.807, bbox bottom = PCB top.

## 5. Многогельные компоненты

- **T1** — 10 solid bodies; lowest structural body на PCB top;
  остальные тела выше.
- **P1–P5** — 17 solid bodies; два крупных housing body на PCB top;
  контактные тела выше housing bottom.
- **L1** — 3 solid bodies; lowest lead/pad body на `0.0254 мм` над PCB,
  body — на `0.2254 мм`. Это физически нормальное положение корпуса
  индуктивности на выводах, не hover.

## 6. Визуальные доказательства

Снимки SOLIDWORKS с прозрачной PCB сохранены вне Git в Bridge-owned
acceptance-каталоге (D-016):

- `C:\Users\Anton\AppData\Local\EcadMcadBridge\Acceptance\BRIDGE-000122\screenshots\view-Right.png` —
  боковой вид, PCB прозрачная;
- `...\view-Front.png` — вид сверху;
- `...\view-Isometric.png` — изометрия.

На боковом виде T1 и P1–P5 посажены на верхнюю поверхность PCB; щелей
между корпусом и платой не видно.

## 7. Save / Reopen

Evidence: `.agent/calibrations/BRIDGE-000122/save-reopen.json`.

- 130/130 identities разрешены через `GetComponentByID`;
- 130/130 transform residual = **0 мм**;
- сборка открыта, проверена и закрыта без изменения геометрии.

## 8. Repeat Sync

Evidence: `.agent/calibrations/BRIDGE-000122/repeat-sync.json`.

- Preserve = **130**;
- added = 0, updated = 0, markedStale = 0, skipped = 130,
  conflicts = 0;
- assembly SHA до/после: `ba2b814b…69d1f` — совпадает;
- sidecar SHA до/после:
  `e1644b3678765d87f84cc9770434561f4e6f31cf9622f5d4745e73eb3295a113`
  — совпадает.

Cleanup 17 временных `IC~~` документов остаётся lifecycle warning,
не mutation assembly/sidecar.

## 9. Provenance

Evidence: `.agent/calibrations/BRIDGE-000122/provenance.json`.

Подтверждено:

- положение монтажных плоскостей T1/P1–P5 по solid bodies;
- отсутствие hover/penetration у всех 127 геометрических компонентов;
- PCB top/bottom positions;
- Save/Reopen identity и Repeat Sync NoOp.

`ProvenanceIncomplete`:

- геометрия отверстий/contact pads отсутствует в package snapshot;
- STEP T1/P1–P5 не содержит выводов ниже housing bottom, поэтому
  прохождение выводов через отверстия не подтверждено.

Физическое положение **корпусов** подтверждено; физическое совпадение
**выводов с отверстиями** — нет.

## 10. Ограничения

1. Lead-to-hole alignment остаётся `ProvenanceIncomplete`.
2. Clearance проверен по телам/bbox, без body-interference API.
3. Визуальные снимки находятся вне Git по D-016.
4. Global Bottom placement disabled; D-024 не изменён.
5. Предыдущие acceptance-сборки и PR #83 не изменялись.

## 11. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **281/281**, Altium **321/321**,
  SOLIDWORKS **439/439**, всего **1041/1041**.

## 12. Deliverables

- `.agent/calibrations/BRIDGE-000122/physical-audit.json`
- `.agent/calibrations/BRIDGE-000122/reference-components.json`
- `.agent/calibrations/BRIDGE-000122/save-reopen.json`
- `.agent/calibrations/BRIDGE-000122/repeat-sync.json`
- `.agent/calibrations/BRIDGE-000122/provenance.json`
- `.agent/reports/BRIDGE-000122-report.md`
- screenshots: Bridge-owned acceptance directory (not Git).

## 13. Commit SHA and PR

- Implementation/report commit: `4fe8764`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/85 (base `source`).
- Ветка стоит поверх BRIDGE-000121 (#84); merge не выполнялся.

## 14. История

1. Собрал фактические тела T1/P1–P5, L1 и остальных компонентов.
2. Сравнил 119/120/121: причина hover — T1 в 120, исправлен в 121.
3. Проверил 127 геометрических компонентов: max clearance 0.0254 мм,
   hover/penetration = 0.
4. Сделал боковой вид с прозрачной PCB.
5. Save/Reopen: 130/130 residual 0.
6. Repeat Sync: Preserve 130, NoOp, SHA не изменились.
