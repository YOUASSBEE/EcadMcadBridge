---
id: BRIDGE-000147
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-04T22:00:00+03:00
updated: 2026-12-04T22:00:00+03:00
base: source
branch: agent/BRIDGE-000147-universal-seating-contract
commit: 5475ec3
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/108
related: [BRIDGE-000146, BRIDGE-000145, BRIDGE-000141, BRIDGE-000140, BRIDGE-000136, BRIDGE-000119]
---

# BRIDGE-000147 — Universal Altium-Derived Component Seating Contract

## 1. Итог

**Status: `partial`.**

Универсальный контракт разработан и проверен на всех **130** компонентах
Dev_board. Компонент ставится по **фактической посадочной поверхности**
размещённой 3D-модели, а не по bbox, STEP origin, `StandoffHeight` или
Designator-константам.

- **130/130** компонентов проверены face-level;
- **112 Top / 18 Bottom** обработаны одним принципом;
- **P1–P5** и **T1** воспроизводятся без изменения подтверждённых
  transforms BRIDGE-000146: residual **0**;
- **THT** P1–P5: торцы выводов ↔ Altium pads, residual **≤7×10⁻⁶ мм**;
  T1: 5 pins ↔ 5 pads ≤**0.021 мм** (BRIDGE-000141);
- **18/18 Bottom** — `ValidatedWithMultipleSeatingSurfaces`;
- production placement, формулы, representation plan, identity schema и
  Bottom не менялись; Repeat Sync не запускался.

Статус `partial`, потому что 9 компонентов требуют подтверждения
Оператора, 3 geometryless не имеют 3D-тела, а Altium angled-3D render
недоступен без опционального path tracer. Это не скрывается и не
заменяется догадками.

## 2. Preflight и база

Evidence: `.agent/calibrations/BRIDGE-000147/preflight.json`.

- база: BRIDGE-000146, HEAD `8a40267`, PR #107 открыт, не merged;
- ветка: `agent/BRIDGE-000147-universal-seating-contract`;
- Altium Designer **26.12.2.9**, EDA server 0.8.2;
- SOLIDWORKS **2026 SP3.2**;
- PcbDoc: `Dev_board.PcbDoc`, SHA
  `0b3d67b6144aa7d766c850daa797287319ca17aab8345be4557bd0d8807d167f`
  — не изменён;
- 146 Assembly SHA `89a80347…` и sidecar `67e40b7d…` — не изменены;
- 130 компонентов, 27 footprints, 30 уникальных STEP assets,
  112 Top / 18 Bottom, 2 basic 3D models, 3 geometryless.

## 3. Исследование Altium API

Evidence: `.agent/calibrations/BRIDGE-000147/api-research.json`.

Документированные источники (SDK ledger C-104…C-122):

- `IPCB_ComponentBody.GetStandoffHeight/GetOverallHeight/GetBodyProjection/GetModel`;
- `IPCB_Model.GetState(rx,ry,rz,dz)`, `GetOrigin`, `GetState_ModelType`,
  `GetEmbed`, `GetDataSize`, `ExportToStep`;
- `IPCB_Component.GetState_Rotation/GetState_Layer/GetState_FlippedOnLayer/
  GetState_ModelHash`, `GroupIterator` для тел;
- `IPCB_Board.GetState_XOrigin/YOrigin`;
- `IPCB_Pad` position/hole (Altium Pad API);
- `IPCB_ServerInterface.Board3DModelExporter` для board-only STEP.

Ключевой вывод: **Altium не отдаёт готовую face-level посадочную
поверхность**. `StandoffHeight`/`OverallHeight` — метаданные габаритов, не
универсальная контактная плоскость. Для P1–P5/T1 `|StandoffHeight|` даёт
низ тела на плате, а фактическая контактная плоскость — локальная
посадочная грань `+0.05 мм` / `+1.4 мм`. Поэтому seating geometry —
`AltiumModelDerived`: размещённая STEP-геометрия + фактический transform
компонента.

Ограничения API: `IPCB_Model.GetDataHash("SHA256")` не поддерживается;
`GetState` размещённого тела уже включает rotation компонента — нельзя
складывать дважды; basic 3D models не имеют STEP; geometryless не имеют
тела.

## 4. Контракт

Evidence: `.agent/calibrations/BRIDGE-000147/contract.json`,
`contract.md`.

`ComponentPlacement`:

`boardComponentId`, `designator`, `footprintId`, `pcbRevision`,
`boardSide`, `componentPosition`, `componentOrientation`, `modelAssetId`,
`modelTransform`, `modelLocalCoordinateSystem`, `globalTransform`,
`sourceProvenance`, `validationStatus`.

`ComponentSeatingGeometry`:

`geometrySource`, `localCoordinateSystem`, `seatingSurfaceDescription`,
`supportSurfaces`, `surfacePosition`, `surfaceOrientation`,
`sourceModelSurfaceRef`, `positionRelativeToPcb`, `method`, `confidence`,
`residualMm`.

Контракт поддерживает одну плоскость, несколько раздельных опорных
площадок, несколько контактных поверхностей, сложное основание, несколько
тел и несколько 3D-моделей. Он не предполагает, что посадочная
поверхность — единственная горизонтальная плоскость.

Transform:

`Altium PCB coordinates → placed model component frame → SOLIDWORKS assembly`.

- Top: board surface `Z=+0.80700118`, нормаль контакта `−Z`;
- Bottom: board surface `Z=−0.80700118`, нормаль контакта `+Z`;
- `t_z = boardSurfaceZ − (R_component * p_seat).z`;
- X/Y и rotation — из Altium; Bottom — фактический Altium transform, без
  упрощённого зеркалирования.

## 5. Аудит 130 компонентов

Evidence: `.agent/calibrations/BRIDGE-000147/seating-audit.json`.

Метод: для каждого компонента собраны все solid-body faces с полной
иерархией transforms; выбраны планарные горизонтальные грани, лежащие на
плоскости платы, с нормалью, направленной к ней. Bbox не используется как
доказательство.

| Статус | Кол-во |
|---|---:|
| Validated | 2 |
| ValidatedWithMultipleSeatingSurfaces | 116 |
| OperatorConfirmationRequired | 9 |
| Unknown | 3 |
| Blocked | 0 |

Top: 112 — 2 Validated, 98 multiple, 9 operator, 3 Unknown.
Bottom: 18 — 18 multiple, один принцип.

`OperatorConfirmationRequired`:

- `L1`, `U1`, `U4`, `U6`, `U10`, `UA1`, `UA2` — ближайшая
  горизонтальная грань на **0.0254 мм выше** верха платы (1 mil). Это может
  быть намеренный solder/standoff gap; не предполагается.
- `L2`, `T2` — basic 3D models (`SMD3x3(1212)`, `PA0173NL`) без STEP;
  face-level seating из STEP не выводится.

`Unknown`: `C3`, `C4`, `C5` — geometryless occurrences, 0 тел.

## 6. Контрольные P1–P5 и T1

| Компонент | Посадочных граней | Contact Z | Residual |
|---|---:|---:|---:|
| P1–P5 | 2 each | 0.80700118 | 0 |
| T1 | 1 | 0.80700118 | 0 |
| J1/J2 | 4 each | 0.807002 | ≤1×10⁻⁶ мм |

P1–P5: локальная посадочная плоскость `+0.05 мм`, final Z
`0.75700118`.
T1: локальная `+1.4 мм`, final Z `−0.59299882`.
Подтверждённые transforms BRIDGE-000146 не изменялись.

## 7. THT

Evidence: `.agent/calibrations/BRIDGE-000147/tht-audit.json`,
`altium-tht-pads.json`.

- P1–P5: торцы выводов на минимальном Z компонента совпадают с
  Altium pad board-local origins; residual **≤7×10⁻⁶ мм**; hole 1.399997 мм.
- T1: BRIDGE-000141 — 5 pin centers ↔ 5 Altium THT pads, residual
  **≤0.021 мм**; holes 1.2/1.5 мм.
- Фиктивные выводы/отверстия не создавались; drill-center corrections не
  применялись.

THT — дополнительная проверка; посадка корпуса остаётся по универсальному
seating contract.

## 8. Top и Bottom

Top: 112/112 проверены; 2 Validated, 98 multiple, 9 operator, 3 Unknown.
Bottom: 18/18 проверены тем же face/plane правилом; все 18
`ValidatedWithMultipleSeatingSurfaces`.

Production Bottom placement **disabled**; это только анализ.

## 9. Скриншоты и визуальная проверка

Evidence: `.agent/calibrations/BRIDGE-000147/screenshots.json`.

- Altium 3D top/bottom: `Acceptance\BRIDGE-000147\altium-3d-top.png`,
  `altium-3d-bottom.png` (flat render; 130 parts, board 70×50 мм);
- SOLIDWORKS: isometric/top/bottom/side, T1, P1–P5, J1/J2/L2/T2,
  edge/connectors, P1–T1 contact
  (`solidworks-*.png`).

Altium angled/raytraced iso требует опциональный
`eda-agent[render3d]` path tracer; он не установлен. Top/bottom flat
renders и SOLIDWORKS 3D views приложены. Altium render также помечает
basic/placeholder models (C3–C5, D1–D9, L2, Q1–Q4, T2), что подтверждает
ограничение basic-моделей.

## 10. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**;
- `dotnet test -c Release`: Core **283/283**, Altium **321/321**,
  SOLIDWORKS **449/449**, всего **1053/1053**;
- PcbDoc SHA `0b3d67b6…d167f` не изменён;
- 146 Assembly SHA `89a80347…`, sidecar `67e40b7d…` не изменены;
- `PlacementTransformBuilder`, production formula, representation plan,
  identity schema, `operator-placement-final.json` и Bottom не менялись;
- Repeat Sync не запускался.

## 11. Ограничения / почему `partial`

| ID | Ограничение |
|---|---|
| L1 | 9 компонентов требуют OperatorConfirmation: 7 с зазором 0.0254 мм, 2 basic 3D models |
| L2 | C3/C4/C5 geometryless, 0 тел — seating surface не применима |
| L3 | Altium angled 3D render недоступен без optional path tracer |
| L4 | Seating geometry — AltiumModelDerived, не готовое поле Altium SDK |
| L5 | Bottom — только анализ; production disabled |
| L6 | P1–P5/T1 — operator-confirmed fixtures; transforms не изменены |

## 12. План миграции

1. Добавить contract-записи в Core без активации production.
2. Реализовать seating-surface extractor по placed STEP + transform.
3. Решать Z из посадочной плоскости; X/Y/orientation — из Altium.
4. Передавать provenance/validation status в representation manifest.
5. Сохранить P1–P5/T1 transforms как operator-confirmed regression fixtures.
6. Блокировать auto placement для OperatorConfirmationRequired/Unknown/Blocked.
7. Bottom production не активировать до отдельной квалификации.
8. Добавить 130-component и THT/pad regression tests.

## 13. Изменённые файлы

- `.agent/calibrations/BRIDGE-000147/*` — contract, API research,
  altium-components, seating-audit, THT audit, screenshots, limitations;
- `Acceptance\BRIDGE-000147\altium-3d-*.png`,
  `solidworks-*.png` — evidence (вне Git);
- `.agent/reports/BRIDGE-000147-report.md`.

Production-код не менялся.

## 14. Commit SHA и PR

- Ветка: `agent/BRIDGE-000147-universal-seating-contract`.
- Implementation commit: `5475ec3`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/108 (base `source`).
- Ветка стоит поверх BRIDGE-000146 (PR #107); merge не выполнялся.

## 15. История изменений

- 2026-12-04: preflight, Altium components/pads, face-level audit,
  contract, THT, screenshots, report.
