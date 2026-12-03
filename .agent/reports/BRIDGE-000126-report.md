---
id: BRIDGE-000126
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-03T20:30:00+03:00
updated: 2026-12-03T20:30:00+03:00
base: source
branch: agent/BRIDGE-000126-pad-hole-step-alignment
commit: a30f3df
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/89
related: [BRIDGE-000125, BRIDGE-000124, BRIDGE-000123]
---

# BRIDGE-000126 — Altium pad hole extraction and STEP lead alignment

## 1. Итог

**Status: `blocked`.**

Доказано:

- 15 THT отверстий T1/P1–P5 получены из живого Altium Pad API;
- новый package содержит 352 pads, 15 с hole-полями;
- координаты pads сохранены, JSON round-trip стабилен.

Не доказано:

- полный production path `Altium Pad API → Add-in adapter → Core → Package`;
- физическая геометрия выводов T1/P1–P5;
- Pad Designator ↔ Physical Lead mapping.

Без mapping физическая установка, разрезы и Save/Reopen THT Assembly
не выполнялись. Фиктивные отверстия/выводы не создавались.

## 2. Altium pad hole inventory

Evidence: `.agent/calibrations/BRIDGE-000126/altium-pad-hole-inventory.json`.

| Компонент | Pad | X, мм | Y, мм | Hole, мм | Layer |
|---|---:|---:|---:|---:|---|
| T1 | 5 | 67.175471 | 63.504265 | 1.5 | MultiLayer |
| T1 | 4 | 67.175471 | 72.394265 | 1.5 | MultiLayer |
| T1 | 1 | 49.254473 | 72.409263 | 1.2 | MultiLayer |
| T1 | 3 | 49.254473 | 63.514265 | 1.2 | MultiLayer |
| T1 | 2 | 49.254473 | 67.961764 | 1.2 | MultiLayer |
| P1 | 1 | 29.300000 | 58.809999 | 1.399997 | MultiLayer |
| P1 | 2 | 29.300000 | 54.999999 | 1.399997 | MultiLayer |
| P2 | 1 | 91.500000 | 55.300001 | 1.399997 | MultiLayer |
| P2 | 2 | 91.500000 | 59.110001 | 1.399997 | MultiLayer |
| P3 | 1 | 29.300000 | 51.199999 | 1.399997 | MultiLayer |
| P3 | 2 | 29.300000 | 47.389999 | 1.399997 | MultiLayer |
| P4 | 1 | 91.500000 | 47.690001 | 1.399997 | MultiLayer |
| P4 | 2 | 91.500000 | 51.500001 | 1.399997 | MultiLayer |
| P5 | 1 | 29.300000 | 43.599999 | 1.399997 | MultiLayer |
| P5 | 2 | 29.300000 | 39.789999 | 1.399997 | MultiLayer |

`HoleWidth`, `HoleRotation`, `Plated` не доступны через EDA pad API и
оставлены `null`; через production Add-in adapter они не подтверждены.

## 3. Package hole round-trip

Evidence: `.agent/calibrations/BRIDGE-000126/package-hole-roundtrip.json`.

- PackageId: `ca3b23f2-7d3a-4a00-8252-9618124c7e89`;
- 352 pads, 15 with hole;
- coordinates preserved = true;
- round-trip stable = true;
- **full Add-in path confirmed = false**.

Причина: production Add-in export button не завершил экспорт; hole-данные
получены через документированный live EDA pad API и внесены в копию
package.

## 4. STEP lead geometry

Evidence: `.agent/calibrations/BRIDGE-000126/step-lead-geometry.json`.

| Компонент | STEP bodies | Contacts | Housing bottom | Leads below housing |
|---|---:|---:|---:|---|
| T1 | 10 | 5 pin fragments | +0.807001 | нет |
| P1–P5 | 17 each | 15 contact fragments | local −3.95 | нет |

- T1 contact bodies: assembly Z +1.0706…+5.5880.
- P1–P5 contacts: local Z 0.000…6.669.
- Ни одно тело не выходит ниже монтажной плоскости корпуса.

Дополнительно: T1 board part `MDM15-1V05M` ≠ task `PA0173NL`;
P1–P5 board part `WJ124-3.81-02P-14-00A` ≠ `KF128`.

## 5. Pad-to-Lead mapping

Evidence: `.agent/calibrations/BRIDGE-000126/pad-lead-mapping.json`.

**Mapping не построен:** `mapping: []`.

Причины:

- нет подтверждённой identity выводов;
- 15 fragments не равны 2 физическим выводам P1–P5;
- в STEP отсутствует Pad Designator;
- nearest-neighbour mapping запрещён.

## 6. Physical fit / Save-Reopen

Evidence:

- `.agent/calibrations/BRIDGE-000126/physical-fit-validation.json`
- `.agent/calibrations/BRIDGE-000126/save-reopen-validation.json`

Обе проверки: **Blocked / NotPerformed**. Без mapping нельзя проверить
ось вывода, сечение, прохождение через отверстие, контакт корпуса и
отсутствие пересечения.

## 7. Blockers

| ID | Область | Что нужно |
|---|---|---|
| B1 | full Add-in path | Production export не завершён; HoleWidth/Rotation/Plated не подтверждены. |
| B2 | T1 identity | Подтвердить `MDM15-1V05M` или исправить задачу/BOM. |
| B3 | P1–P5 identity | Подтвердить `WJ124-3.81-02P-14-00A` vs `KF128`. |
| B4 | lead geometry | STEP с выводами ниже housing bottom. |
| B5 | mapping | Pad Designator ↔ Physical Lead после B2–B4. |
| B6 | acceptance | THT Assembly и Save/Reopen после mapping. |

## 8. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**,
  SOLIDWORKS **439/439**, всего **1042/1042**.
- Исходная PCB SHA: `0B3D67B6…D167F` — не изменена.
- Baseline 119–125 не изменялись.
- Bottom placement не включался.

## 9. Deliverables

- `.agent/calibrations/BRIDGE-000126/altium-pad-hole-inventory.json`
- `.agent/calibrations/BRIDGE-000126/package-hole-roundtrip.json`
- `.agent/calibrations/BRIDGE-000126/step-lead-geometry.json`
- `.agent/calibrations/BRIDGE-000126/pad-lead-mapping.json`
- `.agent/calibrations/BRIDGE-000126/physical-fit-validation.json`
- `.agent/calibrations/BRIDGE-000126/save-reopen-validation.json`
- `.agent/calibrations/BRIDGE-000126/blockers.json`
- `.agent/reports/BRIDGE-000126-report.md`

## 10. Commit SHA and PR

- Implementation/report commit: `a30f3df`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/89 (base `source`).
- Ветка стоит поверх BRIDGE-000125 (#88); merge не выполнялся.

## 11. История

1. Извлёк 15 THT pads из живого Altium Pad API.
2. Проверил package round-trip: 352/15, координаты сохранены.
3. Установил, что production Add-in path не подтверждён.
4. Проанализировал STEP: выводы ниже housing отсутствуют.
5. Mapping не построен; THT Assembly не создавалась.
