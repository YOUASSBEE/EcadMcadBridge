---
id: BRIDGE-000121
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-03T15:35:00+03:00
updated: 2026-12-03T15:35:00+03:00
base: source
branch: agent/BRIDGE-000121-tht-mounting-plane
commit: 0323788
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/84
related: [BRIDGE-000120, BRIDGE-000119, BRIDGE-000118]
---

# BRIDGE-000121 — Top THT mounting plane calibration

## 1. Итог

**Status: `passed`** для монтажной плоскости корпуса.

**Lead/hole alignment: `ProvenanceIncomplete`** — в package отсутствуют
данные об отверстиях, а STEP-геометрия выводов не выходит ниже корпуса.

Исправлено Top-размещение T1 и P1–P5:

- корпуса не проникают в PCB;
- корпуса не висят над платой;
- нижняя поверхность корпуса совпадает с верхней поверхностью PCB
  (`0.000 мм` clearance) для всех шести;
- монтажная плоскость определена по фактическим solid bodies, а не по
  общему bbox.

Создана отдельная сборка:

`C:\Users\Anton\AppData\Local\EcadMcadBridge\Acceptance\BRIDGE-000121\BRIDGE-000121-Dev-board.SLDASM`

Baseline не изменены:

- BRIDGE-000119 assembly SHA: `15A1F820…C255CC`;
- BRIDGE-000120 assembly SHA: `EA0A9AB1…AE98`;
- source PCB SHA: `0B3D67B6…D167F`.

## 2. Координаты монтажной плоскости

PCB top surface: `+0.80700118 мм` (толщина `1.61400236 мм`).

| Компонент | 119: bottom от PCB top | 120: bottom от PCB top | 121: bottom от PCB top |
|---|---:|---:|---:|
| T1 | −2.7746 | +1.3873 | **0.0000** |
| P1 | −7.9000 | 0.0000 | **0.0000** |
| P2 | −7.9000 | 0.0000 | **0.0000** |
| P3 | −7.9000 | 0.0000 | **0.0000** |
| P4 | −7.9000 | 0.0000 | **0.0000** |
| P5 | −7.9000 | 0.0000 | **0.0000** |

Абсолютные Z нижней поверхности корпуса в 121:

| Компонент | Mounting plane local Z | Origin Z | Body bottom Z |
|---|---:|---:|---:|
| T1 | 0.0000 | +0.8070012 | **+0.8070012** |
| P1–P5 | −3.9500 | +4.7570009 | **+0.807001** |

## 3. Исходные данные

| Компонент | StandoffHeight, мм | ModelState.Dz, мм | Монтажная плоскость local Z | Высота корпуса, мм |
|---|---:|---:|---:|---:|
| T1 | −1.38729974 | −1.38729974 | 0.0000 | 5.9000 |
| P1–P5 | −3.9500 | 0.0000 | −3.9500 | 12.5000 |

Источники:

- `StandoffHeight` / `Dz` — package `models/models.json`;
- локальная геометрия и монтажная плоскость — SOLIDWORKS `IBody2`
  по фактическим solid bodies;
- PCB top surface — `BoardSnapshot.Properties.Thickness`.

## 4. Причина ошибки 120

BRIDGE-000120 правильно применил `|StandoffHeight|`, но дополнительно
отбросил `ModelState.Dz`, если он точно совпадал с отрицательным standoff.

Для T1 это было ошибкой:

- `StandoffHeight = −1.38729974`;
- `Dz = −1.38729974` — это реальный model offset;
- 120 применил только `|standoff|`, подняв корпус на `1.3873 мм` над PCB.

Правильный контракт:

```text
originZ = boardTop + |StandoffHeight| + Dz
```

Для T1: `0.80700118 + 1.38729974 − 1.38729974 = 0.80700118`.
Для P1–P5: `0.80700118 + 3.9500 + 0 = 4.7570009`, при local body
bottom `−3.95` корпус садится ровно на PCB top.

## 5. Изменение контракта

`src/EcadMcadBridge.Core/Placement/PlacementTransformBuilder.cs`:

- Top standoff применяется как модуль;
- `ModelState.Dz` сохраняется как независимый model offset;
- Bottom placement не изменён;
- fail-closed не ослаблен;
- индивидуальных Z-offset нет.

Тест `Top_DuplicateNegativeStandoffAndDzKeepsModelOffset` фиксирует
`originZ = 0` для пары `standoff = Dz = −1.38729974`.

## 6. Runtime acceptance

### Save / Close / Reopen

Evidence: `.agent/calibrations/BRIDGE-000121/save-reopen.json`.

- 130/130 occurrences verified;
- transform residual = **0 мм** у всех 130;
- T1 после Reopen: body bottom `+0.807001`, clearance `0.0000`;
- P1–P5 после Reopen: body bottom `+0.807001`, clearance `0.0000`.

### Repeat Sync

Evidence: `.agent/calibrations/BRIDGE-000121/repeat-sync.json`.

- Preserve = **130**;
- added = 0, updated = 0, markedStale = 0, skipped = 130,
  conflicts = 0;
- assembly SHA до/после:
  `ba2b814b38b0c697658d96b89b322c6547cfa16889d286ce516cf4658c569d1f`
  — совпадает;
- sidecar SHA до/после:
  `62edf9b56376ca205d3769dd0f8be41a227837b9113d757cb8e51f7490cf9b75`
  — совпадает.

### Регрессия

- Изменён только T1 относительно BRIDGE-000120.
- P1–P5 не изменились относительно 120.
- C12, J1, J2, Q5, Q6, U3 сохранили transforms BRIDGE-000120.
- Все остальные Top/Bottom occurrences сохранили transforms;
  Repeat Sync подтвердил Preserve 130.
- Bottom placement не изменялся.

## 7. Lead geometry / provenance

Evidence: `.agent/calibrations/BRIDGE-000121/provenance.json`.

Подтверждено:

- STEP body geometry и локальные координаты;
- Altium model origin, StandoffHeight, ModelState.Dz;
- монтажная плоскость корпуса;
- высота корпуса;
- положение корпуса относительно PCB.

Не подтверждено (`ProvenanceIncomplete`):

- геометрия отверстий/контактных площадок: package snapshot не содержит
  drill/hole полей;
- прохождение выводов через отверстия: STEP P1–P5 содержит контакты
  в локальном `Z = 0…6.669 мм`, но они находятся выше нижней поверхности
  корпуса; после монтажа контакты выше PCB;
- T1: малые pin-тела после 121 находятся в диапазоне
  `Z = +1.071…+5.588 мм`, то есть также выше PCB.

Поэтому положение корпуса подтверждено, а физическое совпадение выводов
с отверстиями — нет. Длина выводов не выводилась из bbox и не
подставлялась предположительно.

## 8. Ограничения

1. Lead-to-hole alignment остаётся `ProvenanceIncomplete`; для его
   подтверждения нужна геометрия отверстий и выводов ниже корпуса.
2. Clearance проверен по телам/bbox, без body-interference API.
3. Cleanup 17 временных `IC~~` документов SOLIDWORKS остаётся
   lifecycle warning, не mutation assembly/sidecar.
4. Global Bottom placement disabled; D-024 не изменён.
5. PR #83 и baseline BRIDGE-000120 не изменялись.

## 9. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **281/281**, Altium **321/321**,
  SOLIDWORKS **439/439**, всего **1041/1041**.

## 10. Deliverables

- `.agent/calibrations/BRIDGE-000121/geometry-119-before.json`
- `.agent/calibrations/BRIDGE-000121/geometry-121-after.json`
- `.agent/calibrations/BRIDGE-000121/mounting-plane.json`
- `.agent/calibrations/BRIDGE-000121/root-cause.json`
- `.agent/calibrations/BRIDGE-000121/provenance.json`
- `.agent/calibrations/BRIDGE-000121/save-reopen.json`
- `.agent/calibrations/BRIDGE-000121/repeat-sync.json`
- `.agent/calibrations/BRIDGE-000121/resource-metrics.json`
- `.agent/reports/BRIDGE-000121-report.md`

## 11. Commit SHA and PR

- Implementation/report commit: `0323788`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/84 (base `source`).
- Ветка стоит поверх BRIDGE-000120 (#83) и предыдущих незамерженных
  task-веток; merge не выполнялся.

## 12. История

1. Измерил тела T1/P1–P5 и монтажную плоскость.
2. Установил, что 120 поднял T1 на 1.3873 мм, отбросив реальный Dz.
3. Изменил общий контракт: `|standoff| + Dz`.
4. Создал отдельную сборку 121 из 120; изменился только T1.
5. Save/Reopen: 130/130 residual 0.
6. Repeat Sync: Preserve 130, NoOp, SHA не изменились.
7. Lead/hole alignment зафиксирован как `ProvenanceIncomplete`.
