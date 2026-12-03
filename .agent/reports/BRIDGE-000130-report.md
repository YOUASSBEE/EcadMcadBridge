---
id: BRIDGE-000130
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-03T23:35:00+03:00
updated: 2026-12-03T23:35:00+03:00
base: source
branch: agent/BRIDGE-000130-global-coordinate-holes
commit: 3115fa4
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/92
related: [BRIDGE-000129, BRIDGE-000128, BRIDGE-000126]
---

# BRIDGE-000130 — Global coordinate THT hole reconstruction

## 1. Итог

**Status: `blocked`.**

Построение перфорированной PCB в глобальной системе координат не удалось:
`FeatureCut4` вернул `null` после 15 окружностей на стандартной плоскости
Top Plane в детали с импортированным board body. В результате остались
только 4 исходных corner holes; 15 THT отверстий не построены.

Новая Assembly не создавалась. Диагностический Part/STEP сохранён,
но не используется.

## 2. Исходные артефакты

| Артефакт | SHA-256 |
|---|---|
| Original board STEP | `8fd153c2…b2fc` |
| BRIDGE-000128 perforated board (historical) | `d92b392b…21dee` |
| BRIDGE-000130 diagnostic Part | `a4c65140…17961` |
| BRIDGE-000130 diagnostic STEP | `f9d85315…8eb46` |

Исходный board STEP и BRIDGE-000128 не использовались как источник
изменённой геометрии. Диагностический Part создан в отдельном каталоге
`Acceptance\BRIDGE-000130`.

## 3. Метод

1. `NewDocument` из part-шаблона.
2. `PartDoc.InsertPart2(original board SLDPRT, options=1)` — board body
   импортирован в новую деталь.
3. Стандартная плоскость `Сверху` (Top Plane) — глобальная плоскость
   `Z=0`, origin согласован с Board STEP.
4. Sketch: 15 окружностей по Pad origin.
5. `FeatureCut4` through all.

## 4. Наблюдаемый результат

Evidence: `.agent/calibrations/BRIDGE-000130/global-coordinate-attempt.json`.

- inserted feature: `board-8fd153…`;
- active sketch: `SketchClass`;
- circles created: 15;
- cut feature: **null**;
- solid bodies: 1;
- cylinders: **4** (только исходные corner holes).

Причина: импортированное внешнее тело не было вырезано `FeatureCut4`
в контексте этой детали. Простая замена метода на новый Part без
исходных cutouts недопустима — потеряется исходный контур.

## 5. Что не выполнялось

- Валидная перфорированная PCB 130 не создана.
- 15 THT отверстий не подтверждены.
- Новая 130 Assembly не создана.
- Save/Reopen, Repeat Sync, скриншоты 130 не выполнялись.
- Исходный PcbDoc, STEP, baseline 119–129 не изменялись.
- Bottom placement не включался.

## 6. Исторический инцидент 128

BRIDGE-000128 board Part был перерезан во время 129 и восстановлен
с исходным набором отверстий; SHA изменился:

- было `a79087a4…bab94`;
- стало `d92b392b…21dee`.

128 Assembly SHA не изменился: `b2f48469…5836`. Repeat Sync 128
повторно проверен: Preserve 130, NoOp, SHA стабильны.

## 7. Blockers

| ID | Область | Что нужно |
|---|---|---|
| B1 | cut construction | `FeatureCut4` не режет импортированное тело; нужен документированный способ cut imported body. |
| B2 | original geometry | Нельзя заменить исходный контур простым прямоугольником. |
| B3 | assembly | Assembly не создана, пока PCB не прошла проверку. |
| B4 | drill center | SDK даёт Pad origin, не независимый drill center. |

## 8. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**,
  SOLIDWORKS **439/439**, всего **1042/1042**.
- Исходная PCB SHA: `0B3D67B6…D167F` — не изменена.
- Bottom placement не включался.

## 9. Deliverables

- `.agent/calibrations/BRIDGE-000130/global-coordinate-attempt.json`
- `.agent/calibrations/BRIDGE-000130/blockers.json`
- `Acceptance\BRIDGE-000130\tht-perforated-board-global.SLDPRT` (diagnostic only)
- `Acceptance\BRIDGE-000130\tht-perforated-board-global.step` (diagnostic only)
- `.agent/reports/BRIDGE-000130-report.md`

## 10. Commit SHA and PR

- Implementation/report commit: `3115fa4`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/92 (base `source`).
- Ветка стоит поверх BRIDGE-000129 (#91); merge не выполнялся.

## 11. История

1. Импортировал исходный board body в новую деталь.
2. Построил 15 окружностей на глобальной Top Plane.
3. `FeatureCut4` вернул null; остались только 4 исходных отверстия.
4. Новую Assembly не создавал; 128 не изменял.
