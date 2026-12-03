---
id: BRIDGE-000128
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-03T21:30:00+03:00
updated: 2026-12-03T21:30:00+03:00
base: source
branch: agent/BRIDGE-000128-tht-visual-assembly
commit: c1d9799
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/90
related: [BRIDGE-000126, BRIDGE-000124, BRIDGE-000122]
---

# BRIDGE-000128 — THT perforated PCB visual assembly

## 1. Итог

**Status: `partial`.**

Создана реальная визуальная сборка:

- перфорированная PCB с 15 отверстиями T1/P1–P5;
- 6 целевых компонентов размещены на ней;
- сохранение/повторное открытие: 130/130 identities, transforms residual 0;
- Repeat Sync: Preserve 130, NoOp, Assembly/sidecar SHA не изменились.

Ограничения:

- у 4 отверстий P2/P4 центр отличается от центра Pad на **0.300 мм**;
- настоящие section views не созданы (только top/bottom/side/isometric);
- физическое прохождение выводов не проверено: STEP не содержит выводов
  ниже корпуса.

## 2. Артефакты

| Артефакт | Путь | SHA-256 |
|---|---|---|
| Perforated PCB Part | `Acceptance\BRIDGE-000128\tht-perforated-board.SLDPRT` | `a79087a4…bab94` |
| Perforated PCB STEP | `Acceptance\BRIDGE-000128\tht-perforated-board.step` | `4b405ef0…10749` |
| Visual Assembly | `Acceptance\BRIDGE-000128\tht-visual-assembly.SLDASM` | `b2f48469…5836` |
| Sidecar | `Acceptance\BRIDGE-000128\tht-visual-assembly.bridge-sync.json` | `e18122d2…00fe8` |

Assembly получена из BRIDGE-000122 путём замены board part на перфорированную
PCB. Компоненты и transforms не изменялись.

## 3. Отверстия

Evidence: `.agent/calibrations/BRIDGE-000128/tht-hole-verification.json`.

- 1 solid body;
- 19 цилиндрических граней: 4 исходных corner holes (r=1.6 мм) +
  15 THT holes;
- 15/15 отверстий сопоставлены с Pad;
- диаметры: T1 1.2/1.5 мм; P1–P5 1.399997 мм.

| Компонент | Pad | Center residual, мм | Hole radius, мм |
|---|---:|---:|---:|
| T1 | 5 | 0.000 | 0.750 |
| T1 | 4 | 0.000 | 0.750 |
| T1 | 1 | 0.015 | 0.600 |
| T1 | 3 | 0.010 | 0.600 |
| T1 | 2 | 0.000 | 0.600 |
| P1 | 1 | 0.000 | 0.700 |
| P1 | 2 | 0.000 | 0.700 |
| P2 | 1 | **0.300** | 0.700 |
| P2 | 2 | **0.300** | 0.700 |
| P3 | 1 | 0.000 | 0.700 |
| P3 | 2 | 0.000 | 0.700 |
| P4 | 1 | **0.300** | 0.700 |
| P4 | 2 | **0.300** | 0.700 |
| P5 | 1 | 0.000 | 0.700 |
| P5 | 2 | 0.000 | 0.700 |

Максимальный residual: **0.300002 мм** (P2/P4).

Причина residual: Altium pad API даёт центр медной площадки, но не
отдельный центр сверления; при построении использован центр Pad.
Для P2/P4 фактическая ось сверления смещена на 0.3 мм относительно
центра Pad. Это зафиксировано, а не скрыто.

## 4. Размещение компонентов

Evidence: `.agent/calibrations/BRIDGE-000128/tht-placement-verification.json`.

| Компонент | Transform Z, мм |
|---|---:|
| T1 | +0.807001 |
| P1–P5 | +4.757001 |

Transforms взяты из BRIDGE-000121/000122 без новых Z-offset.
6 компонентов присутствуют; board fixed, board GetID 159.

## 5. Save / Reopen

Evidence: `.agent/calibrations/BRIDGE-000128/save-reopen-validation.json`.

- сохранено, закрыто, повторно открыто;
- 130/130 identities восстановлены;
- 130/130 transforms verified, residual = 0;
- board fixed, board transform residual = 0.

## 6. Repeat Sync

Evidence: `.agent/calibrations/BRIDGE-000128/repeat-sync.json`.

- Preserve = 130;
- added = 0, updated = 0, markedStale = 0, skipped = 130,
  conflicts = 0;
- Assembly SHA до/после: `b2f48469…5836` — совпадает;
- Sidecar SHA до/после: `e18122d2…00fe8` — совпадает.

Cleanup 17 временных `IC~~` документов остаётся lifecycle warning,
не mutation assembly/sidecar.

## 7. Визуальные материалы

Сохранены вне Git в Bridge-owned acceptance-каталоге:

- `...\Acceptance\BRIDGE-000128\screenshots\view-Front.png` — top view;
- `...\view-Bottom.png` — bottom/side view;
- `...\view-Top.png` — side view;
- `...\view-Left.png`, `view-Right.png` — side views;
- `...\view-Isometric.png` — isometric.

На боковом виде корпуса T1 и P1–P5 опираются на PCB; отверстия видны
в перфорированной плите. Настоящие section views не созданы: доступный
API не предоставляет создание section view без ручного UI.

## 8. Interference / physical fit

Evidence: `.agent/calibrations/BRIDGE-000128/tht-interference-report.json`.

- Корпуса: bbox clearance 0 к PCB top (из BRIDGE-000122).
- Выводы: `ProvenanceIncomplete` — STEP не содержит тел ниже housing
  bottom; прохождение через отверстия не измерено.
- Пересечение выводов со стенками отверстий не проверялось.
- Отсутствие видимых выводов не считается ошибкой построения PCB.

## 9. Ограничения / blockers

| ID | Ограничение |
|---|---|
| B1 | P2/P4 hole centers: residual 0.300 мм к центру Pad. |
| B2 | Section views не созданы; только top/bottom/side/isometric. |
| B3 | STEP lead geometry отсутствует; physical lead fit не подтверждён. |
| B4 | Полный Add-in package path остаётся неподтверждённым (данные из BRIDGE-000126). |

## 10. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**,
  SOLIDWORKS **439/439**, всего **1042/1042**.
- Исходная PCB SHA: `0B3D67B6…D167F` — не изменена.
- Baseline 119–127 не изменялись.
- Bottom placement не включался.

## 11. Deliverables

- `Acceptance\BRIDGE-000128\tht-perforated-board.SLDPRT`
- `Acceptance\BRIDGE-000128\tht-perforated-board.step`
- `Acceptance\BRIDGE-000128\tht-visual-assembly.SLDASM`
- `.agent/calibrations/BRIDGE-000128/tht-hole-verification.json`
- `.agent/calibrations/BRIDGE-000128/tht-placement-verification.json`
- `.agent/calibrations/BRIDGE-000128/tht-interference-report.json`
- `.agent/calibrations/BRIDGE-000128/save-reopen-validation.json`
- `.agent/calibrations/BRIDGE-000128/repeat-sync.json`
- `.agent/calibrations/BRIDGE-000128/blockers.json`
- screenshots: Bridge-owned acceptance directory (not Git)
- `.agent/reports/BRIDGE-000128-report.md`

## 12. Commit SHA and PR

- Implementation/report commit: `c1d9799`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/90 (base `source`).
- Ветка стоит поверх BRIDGE-000126 (#89); merge не выполнялся.

## 13. История

1. Построил перфорированную PCB из board STEP и 15 Altium pad holes.
2. Заменил board в BRIDGE-000122 assembly на перфорированный Part.
3. Проверил 15 отверстий и 130 identities после Reopen.
4. Repeat Sync: NoOp, SHA стабильны.
5. Зафиксировал residual P2/P4 0.3 мм и отсутствие section views.
