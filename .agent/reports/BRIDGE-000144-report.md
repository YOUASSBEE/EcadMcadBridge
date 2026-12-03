---
id: BRIDGE-000144
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-04T15:00:00+03:00
updated: 2026-12-04T15:00:00+03:00
base: source
branch: agent/BRIDGE-000144-validate-addcomponents3-targets
commit: e992d5a
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/105
related: [BRIDGE-000143, BRIDGE-000142, BRIDGE-000141, BRIDGE-000140, BRIDGE-000139, BRIDGE-000136]
---

# BRIDGE-000144 — Validate AddComponents3 for all seven target components

## 1. Итог

**Status: `passed`.**

`AddComponents3` подтверждён для всех семи целевых компонентов:

- 7/7 независимых fixtures: transform совпал до и после Save/Reopen,
  residual **X=0, Y=0, Z=0**, компонент resolved;
- семикомпонентная Assembly создана, сохранена, закрыта и повторно
  открыта; 7/7 transforms, paths и resolve подтверждены;
- `ReplaceReference` и `SetTransformAndSolve3` не использовались;
- T1 5 pins ↔ 5 THT pads, P1–P5 и PCB — по evidence 140/141;
- Bottom placement не активировался.

## 2. Preflight

Evidence: `.agent/calibrations/BRIDGE-000144/preflight.json`.

- база BRIDGE-000143, HEAD `6f5dfe2`, branch `agent/BRIDGE-000143-transform-rpc-isolation`;
- SOLIDWORKS PID **21836**, start `2026-12-03T20:00:09`, responding, 0 docs;
- PR #95–#104 открыты, не merged;
- cache assets:
  - PCB `solid-fifteen-holes-3ade…sldprt`, SHA `3ade78d5…6e1441`;
  - P1–P5 `ec63…-cf718…sldprt`, SHA `cf718f0e…90a815`;
  - T1 `sub-T1-38e3…SLDASM`, SHA `38e3d25f…6baba4`;
- expected transforms: BRIDGE-136/140 bridge 4x4, converted
  `SolidWorksTransformConverter.TryToArrayData`;
- mapping: T1 `SEHXEQAG`, P1 `ONSBUKYD`, P2 `AWBUJNMD`,
  P3 `POUJSYOF`, P4 `CUMNEHBW`, P5 `IHSIWDUT`, PCB `board`.

## 3. Семь независимых fixtures

Evidence: `.agent/calibrations/BRIDGE-000144/fixtures.json`.

| Fixture | Asset SHA-256 | AddComponents3 | Resolved | Match before | Match after | Residual |
|---|---|---|---:|---:|---:|---|
| P1 | `cf718f0e…90a815` | 1 | yes | yes | yes | 0/0/0 |
| P2 | `cf718f0e…90a815` | 1 | yes | yes | yes | 0/0/0 |
| P3 | `cf718f0e…90a815` | 1 | yes | yes | yes | 0/0/0 |
| P4 | `cf718f0e…90a815` | 1 | yes | yes | yes | 0/0/0 |
| P5 | `cf718f0e…90a815` | 1 | yes | yes | yes | 0/0/0 |
| T1 | `38e3d25f…6baba4` | 1 | yes | yes | yes | 0/0/0 |
| PCB | `3ade78d5…6e1441` | 1 | yes | yes | yes | 0/0/0 |

Каждый fixture: new assembly → `AddComponents3([asset], [transform], [""])`
→ readback → Save → Close → Reopen → readback → screenshot.

## 4. Семикомпонентная Assembly

Evidence: `.agent/calibrations/BRIDGE-000144/seven-assembly.json`.

`Acceptance\BRIDGE-000144\seven-component-assembly.SLDASM`:

- `AddComponents3` с PCB + T1 + P1–P5 (7 путей и 7 transforms);
- 7/7 top-level components;
- after Save/Close/Reopen: 7/7 resolved, 7/7 paths = BridgeCache,
  7/7 transforms совпали;
- 0 Temp-ссылок;
- SHA Assembly: см. `seven-assembly.json` / `test-files.json`.

## 5. Геометрическая приёмка

Evidence: `.agent/calibrations/BRIDGE-000144/geometry.json`.

- **T1**: 10 solid bodies, Z −1.3873…4.5127; 5 pins ↔ 5 T1 THT pads
  (residual 0.015–0.021 мм по pad/pin origin); housing bottom 0.807001;
- **P1–P5**: Altium placed bbox residual ≤ 8×10⁻⁶ мм; housing bottom
  0.807001;
- **PCB**: 70×50, top 0.807001, orientation/transform BRIDGE-136/140;
- Top placement совпадает с Altium 3D evidence 140/141;
- Bottom placement не активировался.

Совпадение transform само по себе не считается доказательством геометрии:
использованы body/pad измерения 140/141 и скриншоты.

## 6. Скриншоты

`Acceptance\BRIDGE-000144\`:

- `fixture-P1.png`, `fixture-P2.png`, `fixture-P3.png`,
  `fixture-P4.png`, `fixture-P5.png`, `fixture-T1.png`,
  `fixture-PCB.png`;
- `seven-isometric.png`, `seven-top.png`, `seven-bottom.png`,
  `seven-side.png` (BMP 1600×1000 + PNG).

## 7. Проверки

- Build: **0 warnings / 0 errors** (repo build unchanged; fixtures — temp probes).
- Tests: Core **283/283**, Altium **321/321**, SOLIDWORKS **449/449**,
  всего **1053/1053**.
- Исходный PcbDoc SHA `0B3D67B6…D167F` — не изменена.
- 119/136/139/140/141/142/143 acceptance artifacts не изменялись.
- Placement formulas, identity/sidecar, production Sync не менялись.
- Full 130-assembly и миграция 123 non-target references не выполнялись.

## 8. Ограничения

| ID | Ограничение |
|---|---|
| L1 | Проверены только 7 целевых; 123 non-target в эту Assembly не входят |
| L2 | Sidecar/Repeat Sync вне scope |
| L3 | Геометрия опирается на body/pad evidence 140/141 для тех же persistent assets |
| L4 | Bottom placement не активировался |

## 9. Commit SHA и PR

- Ветка: `agent/BRIDGE-000144-validate-addcomponents3-targets`.
- Implementation commit: `e992d5a`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/105 (base `source`).
- Ветка стоит поверх BRIDGE-000143 (PR #104); merge не выполнялся.
