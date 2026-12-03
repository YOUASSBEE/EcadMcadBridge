---
id: BRIDGE-000139
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-04T09:30:00+03:00
updated: 2026-12-04T09:30:00+03:00
base: source
branch: agent/BRIDGE-000139-standoff-extraction
commit: c34572a
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/100
related: [BRIDGE-000138, BRIDGE-000137, BRIDGE-000121, BRIDGE-000119, BRIDGE-000128]
---

# BRIDGE-000139 — ComponentBody Standoff Extraction and THT Housing Height Correction

## 1. Итог

**Status: `passed`.**

Авторитетный источник монтажной высоты подтверждён на T1 и P1–P5:
`ComponentBody.StandoffHeight` (со знаком) плюс независимый
`ModelState.Dz`. Для Top-размещения:

```text
originZ = boardTop + |StandoffHeight| + Dz
housing bottom = transformed housing local minimum along the board normal
```

Проверка на отдельной Bridge-owned test Assembly BRIDGE-000139 (копия
persistent assets BRIDGE-000136):

- T1: housing bottom = **0.807001 мм** = board top; residual **0**;
- P1–P5: housing bottom = **0.807001 мм** = board top; residual **0**;
- корпуса не утоплены и не висят;
- Save/Reopen: 7/7 transforms стабильны;
- Repeat Sync: **NoOp**, skipped=6, SHA Assembly/Sidecar не изменились.

Важно: **BRIDGE-000119 read-only reference остаётся pre-121** и содержит
signed transforms (P Z=-3.143, T1 Z=-1.9676), которые тонут. Он не
изменялся. Исправленный контракт уже применён в persistent assets; новый
test assembly использует его.

## 2. Извлечение ComponentBody

Evidence: `.agent/calibrations/BRIDGE-000139/component-body-extraction.json`.
Source: package `ce9bf18d-c9ad-46a8-9a22-2f024623fdf6` (`models/models.json`) —
read-only документированный SDK-export Dev_board.PcbDoc.

| Поле | T1 | P1–P5 |
|---|---|---|
| ComponentId | `altium:component:SEHXEQAG` | `ONSBUKYD/AWBUJNMD/POUJSYOF/CUMNEHBW/IHSIWDUT` |
| Footprint | `MDM15-1V05M` | `CONN-TH_2P-P3.81` |
| Side / rotation | top / 0° | top / ±90° |
| Component.Height | `null` | `null` |
| ModelType | generic STEP AP214 | generic STEP AP214 |
| Model hash | `fc7665a8…d069f7` | `ec63f305…5560e` |
| BodyProjection | top | top |
| StandoffHeight | **−1.38729974 мм** | **−3.94999972 мм** |
| OverallHeight | 4.51270116 мм | 8.55000068 мм |
| Model.Origin | x 58.98547258, y 67.9442634, z null | x/y по компоненту, z null |
| Model Rotation | RotX 90, RotY 0, RotZ −90 | RotX 0, RotY 0, RotZ 90/270 |
| ModelState.Dz | **−1.38729974 мм** | **0 мм** |
| ModelStateSource | placed-body-effective | placed-body-effective |

`Component.Height` для всех шести `null`; как замена монтажной высоте не
используется.

## 3. Численное сопоставление

Evidence: `.agent/calibrations/BRIDGE-000139/height-comparison.json`.

Board top = 0.80700118 мм.

| Источник | T1 | P1–P5 |
|---|---:|---:|
| Component.Height | null | null |
| ComponentBody.StandoffHeight | −1.38729974 | −3.94999972 |
| ComponentBody.OverallHeight | 4.51270116 | 8.55000068 |
| ModelState.Dz | −1.38729974 | 0 |
| STEP housing local min Z | −3.4 | −3.95 |
| Current placement origin Z | 0.80700118 | 4.7570009 |
| Actual housing bottom Z | **0.807001** | **0.807001** |
| Bottom − PCB top | **0** | **0** |

Вывод: `StandoffHeight` **не включает** `Dz`. У T1 они численно равны, но
оба нужны; у P1–P5 `Dz=0`, а standoff всё равно применяется. `OverallHeight`
не задаёт низ корпуса; `Component.Height` недоступен.

## 4. Правило

Evidence: `.agent/calibrations/BRIDGE-000139/rule.json`.

- Top: `originZ = boardTop + |StandoffHeight| + Dz`.
- `StandoffHeight` signed; для Top используется модуль, потому что
  отрицательное значение означает ориентацию модели, а не утопление.
- `Dz` — независимый model offset, не включается в standoff.
- `BodyProjection=Top` для всех шести; production Bottom остаётся disabled.
- Для геометрической проверки корпус — solid body с наибольшим локальным
  объёмом/протяжённостью; выводы, контакты и pin fragments не являются
  монтажной поверхностью.
- При неоднозначности multi-body — fail-closed.
- Signed transforms BRIDGE-000119 (P Z=−3.143, T1 Z=−1.9676) — pre-121
  reference; не использовать как контракт.

## 5. Test Assembly

Evidence:
`.agent/calibrations/BRIDGE-000139/housing-measurement.json`,
`save-reopen.json`, `repeat-sync.json`.

Создана отдельная копия:
`Acceptance\BRIDGE-000139\tht-pcb-assembly-test.SLDASM`
(+ sidecar) на persistent assets BRIDGE-000136.

### Геометрия

| Компонент | Housing local Z | Assembly housing Z | Bottom − PCB top |
|---|---:|---:|---:|
| T1 | −3.4 … 3.4 | 0.807001 … 3.757001 | **0** |
| P1–P5 | −3.95 … 8.55 | 0.807001 … 13.307001 | **0** |

### Save / Reopen

- 7/7 top-level transforms стабильны;
- component IDs стабильны;
- 0 Temp-ссылок;
- Assembly SHA `8bd56401…5485`.

### Repeat Sync

```text
diagnostics: Warning, repeatAllowed=true, verified=true, blockers=0
sync:        ok, success=true, added=0, updated=0, stale=0,
             skipped=6, conflicts=0
noOp:        true
```

Assembly SHA и Sidecar SHA до/после совпадают:
`8bd56401…5485` / `9995be90…e7a`.

## 6. Изменения кода

Evidence: `.agent/calibrations/BRIDGE-000139/code-changes.json`.

- `SolidWorksAssemblySyncPlanner.cs` — planner переведён на GetID identity
  (как 137/138), чтобы test copy с файловыми occurrence names доходил до
  NoOp. Name остаётся legacy fallback только без identity map.
- `PlacementTransformTests.cs` — новый регрессионный тест
  `TopStandoff_UsesSignedMagnitudeAndIndependentDz`, фиксирующий
  `|StandoffHeight| + Dz` для T1/P1–P5.

Standoff-формула в `PlacementTransformBuilder` **не менялась**: она уже
реализует доказанное правило (BRIDGE-000121); произвольные offset не
добавлялись.

## 7. Скриншоты

`Acceptance\BRIDGE-000139\` (BMP 1600×1000):

- `view-isometric`
- `view-top`
- `view-side`
- `view-t1`
- `view-p1-p5`

## 8. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **283/283**, Altium **321/321**, SOLIDWORKS **449/449**,
  всего **1053/1053**.
- Исходный PcbDoc SHA `0B3D67B6…D167F` — не изменена.
- Board STEP SHA `8fd153c2…b2fc` — не изменён.
- BRIDGE-000119/136/138 артефакты не изменялись.
- Merge PR #95–#99 не выполнялся.

## 9. Ограничения

- Live Altium MCP script не был запущен; использован read-only package
  export, созданный документированным SDK. PcbDoc не изменялся.
- BRIDGE-000119 reference остаётся pre-121/sinking; специально не изменён.
- P2/P4 drill center не подтверждён.
- Визуальная посадка не доказывает физическое прохождение выводов.
- Production Bottom placement disabled.

## 10. Commit SHA и PR

- Ветка: `agent/BRIDGE-000139-standoff-extraction`.
- Implementation commit: `c34572a`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/100 (base `source`).
- Ветка стоит поверх BRIDGE-000138 (PR #99); merge не выполнялся.
