---
id: BRIDGE-000131
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-04T00:30:00+03:00
updated: 2026-12-04T00:30:00+03:00
base: source
branch: agent/BRIDGE-000131-native-pcb-reconstruction
commit: f035d15
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/93
related: [BRIDGE-000130, BRIDGE-000129, BRIDGE-000128, BRIDGE-000126]
---

# BRIDGE-000131 — Native PCB reconstruction with THT holes

## 1. Итог

**Status: `blocked`.**

Нативное построение PCB из sketch/extrude не дало корректной геометрии:
плоскость эскиза оказалась не той ориентации, толщина ушла в ось Y,
`FeatureCut4` вернул `null`. Валидная PCB с 15 отверстиями не создана.

Assembly не создавалась. Диагностический Part/STEP сохранён, но не
используется.

## 2. Исходная топология

Evidence: `.agent/calibrations/BRIDGE-000131/board-topology-inventory.json`.

Исходный board STEP / Altium outline:

- внешний контур: прямоугольник 70 × 50 мм;
- толщина: 1.61400236 мм;
- 4 corner holes r=1.6 мм: (3,3), (67,3), (3,47), (67,47);
- внутренних cutouts нет.

## 3. Попытки построения

Evidence: `.agent/calibrations/BRIDGE-000131/native-pcb-reconstruction.json`.

| Плоскость | Ожидаемый bbox | Фактический bbox | Cut |
|---|---|---|---|
| Сверху | 70×50×1.614 | `0,0,-50 … 70,1.614,0` | null |
| Спереди | 70×50×1.614 | `0,0,0 … 70,1.614,50` | null |

В обоих случаях толщина оказалась по оси Y, а не Z; 0 цилиндров.
`FeatureCut4` не создал ни одного отверстия. Это не ошибка размеров
отверстий, а неверная ориентация плоскости/координатного контракта
новой детали.

## 4. Диагностические артефакты

| Артефакт | SHA-256 |
|---|---|
| `Acceptance\BRIDGE-000131\native-tht-pcb.SLDPRT` | `946b98e0…1cd6b` |
| `Acceptance\BRIDGE-000131\native-tht-pcb.step` | `eb171aad…c351f` |

Оба помечены как diagnostic, не используются в Assembly.

## 5. Что не выполнялось

- Валидная PCB 131 не создана.
- 15 отверстий не проверены.
- Assembly не создана.
- Save/Reopen/Repeat Sync/скриншоты 131 не выполнялись.
- Исходный PcbDoc/STEP и baseline 119–130 не изменялись.
- Bottom placement не включался.

## 6. Blockers

| ID | Область | Что нужно |
|---|---|---|
| B1 | plane orientation | Плоскость эскиза в шаблоне не соответствует глобальной XY; нужен явный reference plane с нормалью Z. |
| B2 | cut | `FeatureCut4` вернул null после 19 окружностей. |
| B3 | assembly | Нет валидной PCB — Assembly не создаётся. |
| B4 | drill center | SDK даёт Pad origin, не независимый drill center. |

## 7. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**,
  SOLIDWORKS **439/439**, всего **1042/1042**.
- Исходная PCB SHA: `0B3D67B6…D167F` — не изменена.
- Bottom placement не включался.

## 8. Deliverables

- `.agent/calibrations/BRIDGE-000131/board-topology-inventory.json`
- `.agent/calibrations/BRIDGE-000131/native-pcb-reconstruction.json`
- `.agent/calibrations/BRIDGE-000131/tht-hole-verification.json`
- `.agent/calibrations/BRIDGE-000131/board-geometry-comparison.json`
- `.agent/calibrations/BRIDGE-000131/blockers.json`
- `Acceptance\BRIDGE-000131\native-tht-pcb.SLDPRT` (diagnostic only)
- `Acceptance\BRIDGE-000131\native-tht-pcb.step` (diagnostic only)
- `.agent/reports/BRIDGE-000131-report.md`

## 9. Commit SHA and PR

- Implementation/report commit: `f035d15`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/93 (base `source`).
- Ветка стоит поверх BRIDGE-000130 (#92); merge не выполнялся.

## 10. История

1. Извлёк топологию: 70×50, 4 corner holes, без cutouts.
2. Построил sketch/extrude на стандартных плоскостях.
3. Получил неверную ориентацию и `FeatureCut4 = null`.
4. Валидную PCB и Assembly не создавал.
