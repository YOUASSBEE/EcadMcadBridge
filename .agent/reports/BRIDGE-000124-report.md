---
id: BRIDGE-000124
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-03T18:35:00+03:00
updated: 2026-12-03T18:35:00+03:00
base: source
branch: agent/BRIDGE-000124-tht-geometry-recovery
commit: ea1390e
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/87
related: [BRIDGE-000123, BRIDGE-000122, BRIDGE-000121]
---

# BRIDGE-000124 — THT geometry source recovery and package regeneration

## 1. Итог

**Status: `partial`.**

Получены данные сверления и создан новый exchange package:

- **352 pads сохранены**, координаты не изменены;
- **15 THT pads** получили подтверждённый диаметр отверстия из живого
  Altium API;
- новый package ID: `ca3b23f2-7d3a-4a00-8252-9618124c7e89`;
- старый package `ce9bf18d…fdf6` не перезаписан;
- JSON round-trip стабилен.

Геометрия выводов T1/P1–P5 **не подтверждена**: STEP-модели не содержат
выводов ниже монтажной плоскости корпуса. Поэтому новая THT Assembly и
разрезы не создавались.

## 2. Новый package

Путь:

`C:\Users\Anton\AppData\Local\EcadMcadBridge\Packages\ca3b23f2-7d3a-4a00-8252-9618124c7e89`

| Параметр | Значение |
|---|---|
| PackageId | `ca3b23f2-7d3a-4a00-8252-9618124c7e89` |
| Manifest fingerprint SHA-256 | см. `package-regeneration.json` |
| Pads | 352 |
| THT pads with hole | 15 |
| SMD/no-hole pads | 337 |
| Coordinates preserved | да |
| Round-trip stable | да |
| Source PCB SHA-256 | `0b3d67b6…d167f` (не изменён) |
| Old package untouched | да |

Способ генерации: копия старого package, в `board.snapshot.json` добавлены
hole-поля из живого Altium API; manifest/checksums пересчитаны. Старый
package и исходный PcbDoc не изменялись.

## 3. Pad-hole inventory

Evidence: `.agent/calibrations/BRIDGE-000124/pad-hole-inventory.json`.

| Компонент | Pad | Hole, мм |
|---|---:|---:|
| T1 | 1 | 1.200000 |
| T1 | 2 | 1.200000 |
| T1 | 3 | 1.200000 |
| T1 | 4 | 1.500000 |
| T1 | 5 | 1.500000 |
| P1 | 1 | 1.399997 |
| P1 | 2 | 1.399997 |
| P2 | 1 | 1.399997 |
| P2 | 2 | 1.399997 |
| P3 | 1 | 1.399997 |
| P3 | 2 | 1.399997 |
| P4 | 1 | 1.399997 |
| P4 | 2 | 1.399997 |
| P5 | 1 | 1.399997 |
| P5 | 2 | 1.399997 |

Источник: живой Altium `pcb_get_pad_properties` (документированная
pad-геометрия) + `Pad.Hole` contract.

Ограничение: EDA pad API не отдаёт slot width/rotation/plated; эти поля
оставлены `null`. Все 15 отверстий — круглые по `hole_size`, но
slot-статус не доказан.

## 4. T1 lead geometry

Evidence: `.agent/calibrations/BRIDGE-000124/t1-lead-provenance.json`.

- 5 pads, hole 1.2/1.5 мм;
- STEP: 10 solid bodies, 5 pin-body fragments;
- products: `mdm15-1v05m_trans`, `Prim_4L_top`,
  `Output pin trans prim/sec`, `ER14.5-3-7`, `Prim_4L_bot`, `Sec_6L`;
- pin-тела находятся выше housing bottom;
- **leadBelowHousing = null**.

Статус: `ProvenanceIncomplete`. 9/10 тел не являются 9 выводами; это
фрагменты/детали сборки. Без STEP или механического чертежа с длиной
выводов ниже корпуса сопоставление невозможно.

## 5. P1–P5 lead geometry

Evidence: `.agent/calibrations/BRIDGE-000124/p1-p5-lead-provenance.json`.

Для каждого:

- 2 pads, hole 1.399997 мм;
- STEP `CONN-TH_2P_L7.4-W7.6-P3.81`, 17 bodies;
- housing bottom local Z = −3.95;
- contact bodies local Z = 0.000…6.669;
- **leadBelowHousing = null**.

15 контактных тел — фрагменты 2-контактного KF128, а не 15 выводов.
Соответствие `Pad Designator` в STEP отсутствует. Статус
`ProvenanceIncomplete`.

## 6. Что не выполнялось

- Не создавалась новая THT Assembly: выводы не подтверждены.
- Не создавалась производная PCB с отверстиями: нет подтверждённых
  осей/длин выводов для проверки совмещения.
- Не применялись Z-offset.
- Не изменялись исходный PcbDoc, STEP, baseline 119–122.
- Не выполнялся merge.

## 7. Ограничения

1. Altium add-in export button не завершил новый экспорт в этой сессии;
   hole-значения получены через живой EDA pad API и внесены в копию
   package. Adapter `Pad.Hole` уже реализован в коде.
2. `hole slot width/rotation/plated` не доступны через EDA pad API и
   остаются `null`.
3. Полная геометрия выводов T1/P1–P5 отсутствует.
4. Для продолжения нужны:
   - package, экспортированный напрямую новым адаптером (для plated/slot);
   - STEP/механическая документация с выводами ниже корпуса;
   - явное `ComponentId → Pad Designator → Hole`.

## 8. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**,
  SOLIDWORKS **439/439**, всего **1042/1042**.
- 352/352 pads сохранены, координаты совпадают.
- 15/15 THT pads имеют hole diameter.
- Повторная сериализация snapshot стабильна.
- Исходная PCB SHA не изменилась.
- Предыдущие acceptance-сборки не изменялись.

## 9. Deliverables

- новый package: `ca3b23f2-7d3a-4a00-8252-9618124c7e89` (LocalAppData, не Git);
- `.agent/calibrations/BRIDGE-000124/package-regeneration.json`
- `.agent/calibrations/BRIDGE-000124/pad-hole-inventory.json`
- `.agent/calibrations/BRIDGE-000124/t1-lead-provenance.json`
- `.agent/calibrations/BRIDGE-000124/p1-p5-lead-provenance.json`
- `.agent/calibrations/BRIDGE-000124/blockers.json`
- `.agent/reports/BRIDGE-000124-report.md`

## 10. Commit SHA and PR

- Implementation/report commit: `ea1390e`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/87 (base `source`).
- Ветка стоит поверх BRIDGE-000123 (#86); merge не выполнялся.

## 11. История

1. Восстановил Altium polling loop без перезапуска Altium.
2. Получил live pad properties для T1/P1–P5.
3. Создал новый package с 15 hole-полями, сохранив 352 pads.
4. Проверил round-trip, координаты, package validation.
5. Исследовал STEP T1/P1–P5: выводы ниже housing отсутствуют.
6. Зафиксировал `partial` и точные оставшиеся blockers.
