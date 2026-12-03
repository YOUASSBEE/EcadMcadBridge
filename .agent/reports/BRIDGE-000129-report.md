---
id: BRIDGE-000129
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-03T22:40:00+03:00
updated: 2026-12-03T22:40:00+03:00
base: source
branch: agent/BRIDGE-000129-drill-center-accuracy
commit: 3001a78
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/91
related: [BRIDGE-000128, BRIDGE-000126, BRIDGE-000124]
---

# BRIDGE-000129 — THT drill center accuracy and visual correction

## 1. Итог

**Status: `blocked`.**

Исправить 0.3 мм residual P2/P4 достоверно не удалось. Причина не является
простым смещением drill center: повторная резка с компенсированными
координатами дала ещё большее отклонение. Новую 129 Assembly не создавал;
BRIDGE-000128 Assembly оставлена как есть.

## 2. Altium drill center API

Evidence: `.agent/calibrations/BRIDGE-000129/drill-center-inventory.json`.

Документированный `IPCB_Pad` SDK 4.0.1 предоставляет:

- `GetState_XLocation()`, `GetState_YLocation()` — центр Pad;
- `GetState_HoleSize()`, `GetState_HoleWidth()`,
  `GetState_HoleRotation()`, `GetState_Plated()`.

**Отдельного getter для центра сверления нет.** Поэтому drill axis
принят равным origin Pad. Это ограничение зафиксировано, а не заменено
предположением о смещении.

## 3. Первая попытка (BRIDGE-000128)

Evidence: `.agent/calibrations/BRIDGE-000128/tht-hole-verification.json`.

| Компонент | Max center residual |
|---|---:|
| T1 | 0.015 мм |
| P1/P3/P5 | 0.000 мм |
| P2/P4 | **0.300 мм** |

Первая PCB была построена на sketch импортированной top face. P2/P4
дали residual 0.300 мм; диаметры корректны.

## 4. Вторая попытка (BRIDGE-000129)

Evidence: `.agent/calibrations/BRIDGE-000129/tht-hole-correction.json`.

Метод: sketch coordinate = `2 × requested − actual` из первой попытки.

Результат — **rejected**:

- P2 фактические центры: `30.300 / 34.010` вместо `29.900 / 33.710`;
- P4: `22.690 / 26.400` вместо `22.290 / 26.100`;
- часть цилиндрических граней имеет радиус `0.707105` вместо `0.699998`.

Это указывает на:

- не-глобальную систему координат sketch на импортированной грани;
- частичные цилиндрические грани на пересечении с board cutout;
- невозможность исправить residual простым переносом sketch.

Новая PCB `BRIDGE-000129/tht-perforated-board.SLDPRT` создана для
диагностики, но **не используется** ни в одной Assembly.

## 5. Что не выполнялось

- Новая 129 Assembly не создана.
- BRIDGE-000128 Assembly не обновлялась.
- Save/Reopen новой сборки не выполнялся.
- Repeat Sync новой сборки не выполнялся.
- Скриншоты 129 не создавались.
- Исходный PcbDoc/STEP не изменялись.
- Bottom placement не включался.

## 6. Процессный инцидент

При подготовке 129 файл `BRIDGE-000128/tht-perforated-board.SLDPRT`
был случайно перерезан с исходным набором отверстий. Геометрия
восстановлена (те же 15 отверстий), но native SHA изменился:

- было: `a79087a4…bab94`;
- стало: `d92b392b…21dee`.

BRIDGE-000128 Assembly SHA не изменился:
`b2f48469…5836`. Repeat Sync 128 повторно проверен: Preserve 130, NoOp,
Assembly/sidecar SHA стабильны. Инцидент зафиксирован.

## 7. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**,
  SOLIDWORKS **439/439**, всего **1042/1042**.
- Исходная PCB SHA: `0B3D67B6…D167F` — не изменена.
- BRIDGE-000128 Repeat Sync: Preserve 130, NoOp.
- Bottom placement не включался.

## 8. Blockers

| ID | Область | Что нужно |
|---|---|---|
| B1 | drill center API | Нет документированного getter независимого hole X/Y. |
| B2 | P2/P4 residual | Причина 0.3 мм не подтверждена; простая трансляция не работает. |
| B3 | board construction | Нужна глобальная reference plane/координатная система для sketch. |
| B4 | process | Board 128 перерезан; SHA изменён, геометрия восстановлена. |
| B5 | assembly | Новая 129 Assembly не создана. |

## 9. Deliverables

- `.agent/calibrations/BRIDGE-000129/drill-center-inventory.json`
- `.agent/calibrations/BRIDGE-000129/tht-hole-correction.json`
- `.agent/calibrations/BRIDGE-000129/updated-assembly-validation.json`
- `.agent/calibrations/BRIDGE-000129/save-reopen-validation.json`
- `.agent/calibrations/BRIDGE-000129/repeat-sync.json`
- `.agent/calibrations/BRIDGE-000129/blockers.json`
- `Acceptance/BRIDGE-000129/tht-perforated-board.SLDPRT` (diagnostic only)
- `.agent/reports/BRIDGE-000129-report.md`

## 10. Commit SHA and PR

- Implementation/report commit: `3001a78`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/91 (base `source`).
- Ветка стоит поверх BRIDGE-000128 (#90); merge не выполнялся.

## 11. История

1. Проверил SDK: отдельного drill center getter нет.
2. Повторил резку с компенсацией 0.3 мм — residual вырос.
3. Установил, что sketch на импортированной грани даёт не-глобальные
   координаты/частичные цилиндры.
4. Новую Assembly не создавал; 128 оставил рабочей.
5. Зафиксировал инцидент с SHA board 128.
