---
id: BRIDGE-000141
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-04T12:00:00+03:00
updated: 2026-12-04T12:00:00+03:00
base: source
branch: agent/BRIDGE-000141-t1-geometry
commit: 575c4cc
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/102
related: [BRIDGE-000140, BRIDGE-000139, BRIDGE-000136, BRIDGE-000126, BRIDGE-000121]
---

# BRIDGE-000141 — T1 Complete 3D Geometry and Lead-Frame Correspondence

## 1. Итог

**Status: `passed`.**

Причина расхождения BRIDGE-140 установлена: значение **Z = −17.736 мм**
не является телом T1. Это `CARTESIAN_POINT` construction geometry. Все
**10 solid bodies** T1 лежат в диапазоне **−1.3873…4.5127 мм**, что
совпадает с `StandoffHeight = −1.38729974` и `OverallHeight = 4.51270116`.
Ни одного solid ниже standoff нет.

**Решение: A. Geometry complete** для физических тел.
Для точки Z=−17.736 — **C. Non-MCAD construction geometry**.
Placement contract BRIDGE-000140 **не менялся**.

## 2. Altium T1

- Designator **T1**, comment/footprint **MDM15-1V05M**;
- один `ComponentBody`, `BodyProjection = Top`;
- `StandoffHeight = −1.38729974 мм`, `OverallHeight = 4.51270116 мм`;
- model hash `fc7665a8…d069f7`;
- `ModelState`: RotX 90, RotY 0, RotZ −90, Dz −1.38729974;
- component position (49.254473, 72.409263), rotation 0, TopLayer.

Evidence: `.agent/calibrations/BRIDGE-000141/t1-inventory.json`.

## 3. STEP и SOLIDWORKS

| Источник | Solids | Bounds |
|---|---:|---|
| Package T1 STEP `fc7665a8…step` | 6 | assembly-frame, X −78.74…108.65, Y 0…109.99, Z −8.19…99.06 |
| Altium placed T1 STEP `T1-placed.step` | **10** | component frame, X −1.313…19.321, Y −11.715…2.785, **Z −17.736…4.5127** (points) |
| Placed STEP solids imported into SOLIDWORKS | **10** | **solid Z −1.3873…4.5127** |
| SOLIDWORKS sub-T1 | **10 parts** | board Z union **0.807…6.707** |

Граница `Z −17.736` появляется только при разборе **всех**
`CARTESIAN_POINT`. При импорте STEP в SOLIDWORKS создаются 10 solid
bodies; минимальный solid Z = **−1.3873**, ровно standoff. То есть
−17.736 — construction point, а не тело.

## 4. Таблица тел

Evidence: `.agent/calibrations/BRIDGE-000141/t1-body-map.json`.

| STEP solid | Faces | Bounds, мм | Классификация | SOLIDWORKS |
|---|---:|---|---|---|
| 0 | 14 | X −1.313…15.891, Y −10.315…1.385, Z 2.076…2.894 | terminal / lead-frame plate | ER14.5 / terminal plate |
| 1 | 21 | X 6.331…13.131, Y −11.715…2.785, Z 1.563…4.513 | transformer core/bobbin upper | Prim_4L / Sec_6L group |
| 2 | 13 | X 17.021…18.821, Y −9.825…−8.025, Z −1.124…2.576 | through-hole pin | Output pin |
| 3 | 13 | X 17.021…18.821, Y −0.935…0.865, Z −1.124…2.576 | through-hole pin | Output pin |
| 4 | 13 | X −0.894…0.906, Y −9.810…−8.010, Z −1.106…3.394 | through-hole pin | Output pin |
| 5 | 13 | X −0.894…0.906, Y −5.363…−3.563, Z −1.106…3.394 | through-hole pin | Output pin |
| 6 | 13 | X −0.894…0.906, Y −0.915…0.885, Z −1.106…3.394 | through-hole pin | Output pin |
| 7 | 21 | X 6.331…13.131, Y −11.715…2.785, Z −1.3873…1.563 | transformer core/bobbin lower | Prim_4L / Sec_6L group |
| 8 | 14 | X −1.313…15.891, Y −10.315…1.385, Z 0.0127…0.830 | terminal / lead-frame plate | ER14.5 / terminal plate |
| 9 | 12 | X 3.571…19.321, Y −10.325…1.375, Z 0.830…2.076 | terminal / lead-frame plate | ER14.5 / terminal plate |

Итог: **5 pins + 2 core/bobbin halves + 3 terminal/lead-frame plates = 10
bodies**, все внутри −1.3873…4.5127. Ни одного body ниже standoff.

## 5. Проверка pin ↔ pad

5 pin centers (STEP component frame + T1 position) против 5 T1 THT pads:

| STEP pin | Altium X/Y | T1 pad | Pad X/Y | Residual |
|---|---|---|---|---|
| 2 | 67.1755 / 63.4843 | 5 | 67.175471 / 63.504265 | 0.020 |
| 3 | 67.1755 / 72.3743 | 4 | 67.175471 / 72.394265 | 0.020 |
| 4 | 49.2605 / 63.4993 | 3 | 49.254473 / 63.514265 | 0.015 |
| 5 | 49.2605 / 67.9463 | 2 | 49.254473 / 67.961764 | 0.015 |
| 6 | 49.2605 / 72.3943 | 1 | 49.254473 / 72.409263 | 0.015 |

Пять выводов соответствуют пяти THT-площадкам T1 (1.2/1.5 мм).
Residual — разница pad origin / pin center, не placement offset.

## 6. Решение

**A. Geometry complete** — placed STEP и SOLIDWORKS sub-T1 содержат все
10 физических тел: 5 выводов, 2 половины core/bobbin, 3 terminal plate.
Package STEP с 6 solid — это исходный model asset; Altium component body
(10 solids) является авторитетным MCAD-представлением и полностью
присутствует.

**C. Non-MCAD geometry** — только для `CARTESIAN_POINT` Z=−17.736:
construction/auxiliary point, не solid, не входит в MCAD.

Новых выводов не генерировалось; положение T1 не менялось.

## 7. Визуальные материалы

Evidence: `.agent/calibrations/BRIDGE-000141/screenshots.json`.

- Altium 3D T1: `Acceptance\BRIDGE-000140\altium\3d-window-t1.png`;
- Altium 3D P1–P5: `3d-window-p1-p5.png`;
- SOLIDWORKS T1: `Acceptance\BRIDGE-000139\view-t1.png`;
- SOLIDWORKS side: `view-side.png`;
- SOLIDWORKS bottom: `Acceptance\BRIDGE-000136\asm-bottom.png`.

Настоящий section view не создан: документированный interop surface даёт
section properties, но не creation method; side view + 10-solid Z/body
таблица заменяют его. Это ограничение презентации, не геометрии.

## 8. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **283/283**, Altium **321/321**, SOLIDWORKS **449/449**,
  всего **1053/1053**.
- Исходный PcbDoc SHA `0B3D67B6…D167F` — не изменена.
- BRIDGE-119/136/139/140 артефакты не изменялись.
- `PlacementTransformBuilder` и transforms не менялись.
- Merge не выполнялся.

## 9. Ограничения

| ID | Ограничение |
|---|---|
| L1 | Section view не создан (нет документированного creation API); side view + body table |
| L2 | Package STEP 6 solids — model asset; размещённый component body 10 solids — авторитетный MCAD |
| L3 | Pin/pad residuals 0.015–0.021 мм — разные origin points, не offset |
| L4 | Точное 1:1 сопоставление 3 terminal plates с ER14.5/Sec_6L по именам не доказывается; классификация по геометрии/количеству |

## 10. Commit SHA и PR

- Ветка: `agent/BRIDGE-000141-t1-geometry`.
- Implementation commit: `575c4cc`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/102 (base `source`).
- Ветка стоит поверх BRIDGE-000140 (PR #101); merge не выполнялся.
