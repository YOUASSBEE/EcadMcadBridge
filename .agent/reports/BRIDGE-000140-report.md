---
id: BRIDGE-000140
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-04T11:00:00+03:00
updated: 2026-12-04T11:00:00+03:00
base: source
branch: agent/BRIDGE-000140-altium-3d-placement
commit: 7db9017
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/101
related: [BRIDGE-000139, BRIDGE-000138, BRIDGE-000136, BRIDGE-000121, BRIDGE-000119]
---

# BRIDGE-000140 — Exact Altium 3D Body Placement Reconstruction

## 1. Итог

**Status: `partial`.**

Altium 3D Mode получен, размещённые 3D-модели экспортированы, и
transform contract проверен по контрольным точкам:

- **P1–P5**: 8 углов bbox совпали с SOLIDWORKS с residual **≤ 8×10⁻⁶ мм**
  (допуск 0.001 мм выполнен);
- **T1**: X/Y и Z-max совпали с residual **≤ 8×10⁻⁶ / 0 мм**; housing/core
  Z 0.807…3.757 совпадает; Z-min расходится на −16.3487 мм, потому что
  экспортированный STEP содержит lead/frame body, которого нет в
  SOLIDWORKS sub-T1 union (это модель/выводы, не монтажная поверхность);
- **C32** (SMD control): Altium placed STEP 0.524 мм, standoff 0; в
  7-компонентной THT test assembly его нет, поэтому SW-сравнение только
  Altium.

`partial`, а не `passed`: полный набор контрольных точек T1 (включая
lead/frame) и live `SnapPoints`/`ModelState` не подтверждены. Общий
`PlacementTransformBuilder` **не менялся** — P1–P5 и T1 housing/XY/Z-max
уже совпадают; произвольные offset не добавлялись.

## 2. Контрольная среда

- Altium Designer Enterprise **26.12.2.9**, PID 30536;
- active document `Dev_board.working.PcbDoc`,
  SHA-256 `0b3d67b6…d167f` — **байт-в-байт равен** исходному
  `Dev_board.PcbDoc`, `modified=false`;
- Altium MCP loop восстановлен документированным `StartMCPServer`
  (`app_recover_script`), исходная плата не сохранялась;
- 3D Mode включён через `View|3D Layout Mode`;
- SOLIDWORKS: test assembly BRIDGE-000139 на persistent assets.

## 3. 3D-снимки Altium

`Acceptance\BRIDGE-000140\altium\`:

| Файл | Вид |
|---|---|
| `3d-window-general.png` | общий 3D вид |
| `3d-window-left.png` | вид сбоку (камера Left) |
| `3d-window-t1.png` | крупно T1 |
| `3d-window-p1-p5.png` | крупно P1–P5 |
| `3d-top.png` | 3D top render (flat) |

Raytraced angled render требует optional `eda-agent[render3d]`; вместо
него использованы реальные окна Altium 3D Mode.

## 4. Извлечённое состояние ComponentBody

Evidence: `.agent/calibrations/BRIDGE-000140/altium-component-body.json`.

Документированный `obj_query` по `eComponentBodyObject` даёт:
`Identifier`, `Component`, X/Y, Layer, `StandoffHeight`, `OverallHeight`,
Bounds, Descriptor/DetailString. Package `models.json` (read-only SDK export)
дополняет `BodyProjection`, `ModelOrigin`, `ModelState`, `ModelType`,
model hash.

| Компонент | Component X/Y, мм | Rotation | StandoffHeight | OverallHeight | BodyProjection | ModelState (RotX/RotY/RotZ/Dz) |
|---|---|---:|---:|---:|---|---|
| P1 | 29.314999 / 56.919998 | 270 | −3.94999972 | 8.55000068 | top | 0/0/270/0 |
| P2 | 91.485001 / 57.190002 | 90 | −3.94999972 | 8.55000068 | top | 0/0/90/0 |
| P3 | 29.314999 / 49.309998 | 270 | −3.94999972 | 8.55000068 | top | 0/0/270/0 |
| P4 | 91.485001 / 49.580002 | 90 | −3.94999972 | 8.55000068 | top | 0/0/90/0 |
| P5 | 29.314999 / 41.709998 | 270 | −3.94999972 | 8.55000068 | top | 0/0/270/0 |
| T1 | 49.254473 / 72.409263 | 0 | −1.38729974 | 4.51270116 | top | 90/0/−90/−1.38729974 |
| C32 | 53.4 / 56.839998 | 90 | 0 | 0.52399946 | top | 90/0/90/0 |

`Component.Height` для T1/P1–P5 = null; не используется.

## 5. Transform contract

Evidence: `.agent/calibrations/BRIDGE-000140/transform-contract.json`.

1. Altium board coordinate = component position (X/Y, rotation) + placed
   3D model.
2. `pcb_export_component_model` пишет placed bodies в **component frame**
   (component rotation уже учтён).
3. Board-local X/Y = exported local X/Y + component position − board origin
   (25.4, 25.4).
4. Board Z = `|StandoffHeight|` + exported local Z + board top
   (0.80700118) для Top.
5. SOLIDWORKS part frame: body model origin (`sdkOrigin`) + `ModelState`
   (RotX/RotY/RotZ/Dz) + `StandoffHeight`; 136 transform =
   `sdkOrigin − board origin`, Z = `boardTop + |StandoffHeight| + Dz`.
6. T1: `Dz = StandoffHeight` численно, но оба независимы и оба нужны;
   RotX=90/RotZ=−90 переводит model frame.

## 6. Сравнение контрольных точек

Evidence: `.agent/calibrations/BRIDGE-000140/control-point-comparison.json`.

| Component | Points | Altium box, мм | SOLIDWORKS box, мм | Max residual |
|---|---|---|---|---:|
| P1 | 8 bbox corners | X 0…7.4, Y 27.694…35.81474, Z 0.807…13.307 | X 0.000007…7.400007, Y 27.693999…35.81474, Z 0.807001…13.307001 | **8×10⁻⁶** |
| P2 | 8 | X 62.6…70, Y 27.49526…35.616001 | X 62.600007…70.000007, Y 27.49526…35.616001 | **8×10⁻⁶** |
| P3 | 8 | X 0…7.4, Y 20.084…28.20474 | X 0.000007…7.400007, Y 20.083999…28.20474 | **8×10⁻⁶** |
| P4 | 8 | X 62.6…70, Y 19.88526…28.006001 | X 62.600007…70.000007, Y 19.88526…28.006001 | **8×10⁻⁶** |
| P5 | 8 | X 0…7.4, Y 12.484…20.60474 | X 0.000007…7.400007, Y 12.483999…20.60474 | **8×10⁻⁶** |
| T1 | X/Y 4 + Z max | X 22.541472…43.175472, Y 35.294263…49.794263, Z max 6.707001 | X 22.54148…43.17548, Y 35.294263…49.794263, Z max 6.707001 | **8×10⁻⁶ / 0** |
| T1 | Z min | −15.541731 (lead/frame) | 0.807001 (assembed union) | −16.348732 (model/lead, not placement) |
| C32 | Altium only | X 27.737921…28.261921, Y 30.940082…31.940082, Z 0.807…1.331 | n/a | n/a |

P1–P5: 48 координат (6 граней × 5 компонентов) в пределах 0.001 мм.
T1: origin + X/Y + Z-max + housing Z (0.807…3.757) совпадают; Z-min —
lead/frame body, не монтажная поверхность.

## 7. Что доказано / что нет

**Доказано:**

- Altium 3D placement P1–P5 совпадает с SOLIDWORKS в пределах 8×10⁻⁶ мм
  по всем граням bbox;
- T1 X/Y, Z-max и housing/core placement совпадают;
- источник высоты — signed `StandoffHeight` + `Dz`, без Abs()/подмены;
- текущий builder уже реализует контракт; произвольные offset не нужны.

**Не доказано:**

- полный набор контрольных точек T1, включая lead/frame body
  (экспортированный STEP содержит body, которого нет в SW sub-T1 union);
- live `SnapPoints`, `SnapCount`, `BodyProjection`, `ModelState`,
  `Model.Origin/Rotation` — не отдаются документированным `obj_query`;
  взяты из read-only package export, SnapPoints недоступны без
  reflection/undocumented/DelphiScript (запрещены);
- C32 SOLIDWORKS-сравнение (его нет в 7-компонентной THT test assembly).

## 8. Исправление

`PlacementTransformBuilder` **не изменялся**. P1–P5 и T1 housing/XY/Z-max
уже совпадают; менять формулу без доказанного расхождения запрещено.
Identity/sidecar и fail-closed контракты не менялись.

## 9. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **283/283**, Altium **321/321**, SOLIDWORKS **449/449**,
  всего **1053/1053**.
- Исходный PcbDoc SHA `0B3D67B6…D167F` — не изменена.
- BRIDGE-000119/136/138/139 артефакты не изменялись.
- Merge не выполнялся.

## 10. Ограничения и следующий шаг

| ID | Ограничение |
|---|---|
| L1 | SnapPoints/ModelState/BodyProjection/ModelOrigin живьём не отдаются документированным query; package export — единственный доступный источник |
| L2 | T1 lead/frame Z-min — разница модели/выводов, не placement |
| L3 | C32 — Altium-only SMD control |
| L4 | Raytraced angled render требует optional dependency; использованы реальные 3D окна |

Следующий шаг для `passed`: документированный экспорт SnapPoints/ModelState
(например, расширение EDA backend без reflection) и сравнение полного
T1 lead/frame point set; либо подтверждение, что lead/frame не входит в
монтажный контур и Z-min не является контрольной точкой.

## 11. Commit SHA и PR

- Ветка: `agent/BRIDGE-000140-altium-3d-placement`.
- Implementation commit: `7db9017`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/101 (base `source`).
- Ветка стоит поверх BRIDGE-000139 (PR #100); merge не выполнялся.
