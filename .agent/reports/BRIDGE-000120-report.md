---
id: BRIDGE-000120
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-03T14:30:00+03:00
updated: 2026-12-03T14:30:00+03:00
base: source
branch: agent/BRIDGE-000120-body-clearance
commit: 3ff5a5b
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/83
related: [BRIDGE-000119, BRIDGE-000118, BRIDGE-000115]
---

# BRIDGE-000120 — T1 / P1–P5 body clearance correction

## 1. Итог

**Status: `passed`.**

Исправлена общая ошибка Top placement: отрицательный standoff больше не
сдвигает модель вниз, в объём PCB. Для T1 дополнительно устранено двойное
применение одинакового отрицательного `Dz`.

Создана отдельная исправленная сборка:

`C:\Users\Anton\AppData\Local\EcadMcadBridge\Acceptance\BRIDGE-000120\BRIDGE-000120-Dev-board.SLDASM`

Baseline BRIDGE-000119 не изменён:

- 119 assembly SHA: `15A1F820…C255CC`;
- исходная PCB SHA: `0B3D67B6…D167F`.

Результат для шести компонентов:

| Компонент | Нижняя поверхность корпуса до, мм от PCB top | После, мм от PCB top | Clearance |
|---|---:|---:|---|
| T1 | −2.7746 | **+1.3873** | 1.3873 мм |
| P1 | −7.9000 | **0.0000** | 0 мм (на поверхности) |
| P2 | −7.9000 | **0.0000** | 0 мм |
| P3 | −7.9000 | **0.0000** | 0 мм |
| P4 | −7.9000 | **0.0000** | 0 мм |
| P5 | −7.9000 | **0.0000** | 0 мм |

Пластиковый корпус всех шести компонентов полностью выше верхней
поверхности PCB. Значения получены по фактическим телам, не по общему bbox.

## 2. Причина ошибки

Классификация: **общий дефект placement-контракта**, не дефект STEP.

`PlacementTransformBuilder.BuildTop` применял знаковый `StandoffHeight`:

```text
originZ = boardTop + StandoffHeight + ModelState.Dz
```

Для отрицательного standoff это опускало origin ниже платы:

- **P1–P5**: `StandoffHeight = −3.95 мм`; STEP-корпус имеет локальный
  `Z = −3.95…8.55 мм`. Старый origin `Z = −3.143 мм`, нижняя поверхность
  корпуса `−7.093 мм` (на 7.9 мм внутри PCB).
- **T1**: `StandoffHeight = −1.38729974 мм` и `ModelState.Dz = −1.38729974 мм`.
  Оба значения применялись, суммарный сдвиг −2.7746 мм. Старый origin
  `Z = −1.9675983 мм`, нижняя поверхность корпуса `−1.9675983 мм`
  (на 2.7746 мм внутри PCB).

Дополнительно тот же дефект затрагивал C12, J1, J2, Q5, Q6, U3
(малые отрицательные standoff). Q5/Q6 ранее имели bbox-overlap 0.15 мм;
после общей коррекции он устранён.

## 3. Исправление контракта

`src/EcadMcadBridge.Core/Placement/PlacementTransformBuilder.cs`:

- Top standoff применяется как **модуль**:
  `effectiveStandoff = |StandoffHeight|`;
- если отрицательный `ModelState.Dz` точно повторяет `StandoffHeight`,
  он применяется один раз (устранение double offset T1);
- Bottom placement не изменён;
- fail-closed проверки не ослаблены;
- индивидуальных поправок для T1/P1–P5 нет.

Добавлены тесты:

- `Top_NegativeStandoffIsAppliedAsClearance`;
- `Top_DuplicateNegativeStandoffAndDzIsAppliedOnce`.

## 4. Измеренная геометрия

Evidence: `.agent/calibrations/BRIDGE-000120/geometry-before.json`,
`.agent/calibrations/BRIDGE-000120/placement-correction.json`.

### T1

- STEP assembly, 10 solid bodies; нижний структурный body — core `ER14.5-3-7`.
- Локальная нижняя поверхность body относительно model origin: `0.0000 мм`.
- Standoff: `−1.38729974 мм`; Dz: `−1.38729974 мм`.
- Было:
  - origin Z = `−1.9675983 мм`;
  - body bottom Z = `−1.9675983 мм`;
  - относительно PCB top = `−2.7746 мм`;
  - body top Z = `3.9324017 мм`.
- Стало:
  - origin Z = `+2.1943009 мм`;
  - body bottom Z = `+2.1943009 мм`;
  - относительно PCB top = `+1.3873 мм`;
  - body top Z = `8.0943009 мм`.

### P1–P5

- STEP `CONN-TH_2P_L7.4-W7.6-P3.81`; 17 solid bodies, включая два
  крупных KF128 housing body.
- Локальная нижняя поверхность housing относительно model origin:
  `−3.9500 мм`.
- Standoff: `−3.9500 мм`; Dz: `0`.
- Было:
  - origin Z = `−3.1430 мм`;
  - housing bottom Z = `−7.0930 мм`;
  - относительно PCB top = `−7.9000 мм`;
  - housing top Z = `5.4070 мм`.
- Стало:
  - origin Z = `+4.7570 мм`;
  - housing bottom Z = `+0.8070 мм`;
  - относительно PCB top = `0.0000 мм`;
  - housing top Z = `13.3070 мм`.

### Выводы / контакты

Для P1–P5 контактные тела STEP расположены в локальном диапазоне
`Z = 0…6.669 мм`; после коррекции они находятся выше PCB top. Сам STEP
не содержит отдельного участка выводов ниже пластикового корпуса, поэтому
исходная модель не воспроизводит сквозные выводы, проходящие ниже платы.
Это ограничение модели, а не placement-контракта. Корпус при этом полностью
снаружи PCB, как требуется.

Для T1 нижний структурный body также полностью выше PCB после коррекции.

## 5. Save / Close / Reopen

Evidence: `.agent/calibrations/BRIDGE-000120/save-reopen.json`.

- сборка сохранена, закрыта, повторно открыта;
- 130/130 occurrence transforms verified, residual = **0 мм** у всех;
- шесть целевых компонентов: residual = **0 мм**;
- положение корпусов после Reopen не изменилось:
  - T1 bottom = `+2.194301 мм` (clearance `1.3873`);
  - P1–P5 bottom = `+0.807001 мм` (clearance `0.0000`).

## 6. Повторная синхронизация

Evidence: `.agent/calibrations/BRIDGE-000120/repeat-sync.json`.

- Preview: Preserve = **130**, Add/Replace/Conflict = 0;
- Sync: added = 0, updated = 0, markedStale = 0, skipped = 130,
  conflicts = 0;
- assembly SHA до/после:
  `ea0a9ab1a7da277a06b08bfcf7819bde17dbd1f904f0890b02ddcb3f2c70ae98`
  — совпадает;
- sidecar SHA до/после:
  `90f574b88c051aaab8a3773d495d88f36684e36df04648d707eb9deeccf159e0`
  — совпадает.

Cleanup-диагностика 17 временных `IC~~` документов SOLIDWORKS осталась
environment lifecycle warning; assembly/sidecar не изменялись.

## 7. Общая коррекция затронутых компонентов

Помимо T1/P1–P5, общий контракт исправил ещё шесть компонентов с
отрицательным standoff:

`C12`, `J1`, `J2`, `Q5`, `Q6`, `U3`.

Их transforms пересчитаны тем же контрактом; повторная синхронизация
подтвердила 130/130 Preserve. Индивидуальных правок нет.

## 8. Проверки

- Build: **0 warnings / 0 errors**.
- Tests:
  - Core **281/281** (включая 2 новых теста),
  - Altium **321/321**,
  - SOLIDWORKS **439/439**,
  - всего **1041/1041**.

## 9. Ограничения и риски

1. STEP P1–P5 не содержит выводов, выступающих ниже пластикового корпуса;
   после коррекции корпус снаружи, но исходная модель не воспроизводит
   сквозной монтаж выводов. Для физически полной проверки нужна отдельная
   модель с выводами или решение о допустимости текущего представления.
2. Clearance проверен по телам и bbox, без body-interference API.
3. Cleanup warnings `IC~~` — существующий lifecycle-дефект, не связанный
   с данной коррекцией.
4. Production Bottom placement не включался, D-024 не изменён.

## 10. Deliverables

- `.agent/calibrations/BRIDGE-000120/geometry-before.json`
- `.agent/calibrations/BRIDGE-000120/root-cause.json`
- `.agent/calibrations/BRIDGE-000120/placement-correction.json`
- `.agent/calibrations/BRIDGE-000120/save-reopen.json`
- `.agent/calibrations/BRIDGE-000120/repeat-sync.json`
- `.agent/calibrations/BRIDGE-000120/resource-metrics.json`
- `.agent/reports/BRIDGE-000120-report.md`

## 11. Commit SHA and PR

- Implementation/report commit: `3ff5a5b`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/83 (base `source`).
- Ветка стоит поверх BRIDGE-000119 (#82) и предыдущих незамерженных
  task-веток; merge не выполнялся.

## 12. История

1. Измерил тела T1/P1–P5 в исходной сборке 119.
2. Установил общий дефект знакового standoff и double-Dz у T1.
3. Исправил Top placement в Core, добавил тесты.
4. Создал отдельную сборку 120 и применил общий пересчёт ко всем 130.
5. Проверил тела шести компонентов до/после.
6. Save/Reopen: 130/130 residual 0.
7. Repeat Sync: Preserve 130, NoOp, SHA не изменились.
