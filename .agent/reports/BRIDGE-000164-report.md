---
id: BRIDGE-000164
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-05T00:40:00+03:00
updated: 2026-12-05T00:40:00+03:00
base: agent/BRIDGE-000163-snappoint-runtime-validation
branch: agent/BRIDGE-000164-step-reference-provenance
commit: ceb354f
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/124
related: [BRIDGE-000163, BRIDGE-000162, BRIDGE-000161, BRIDGE-000154]
---

# BRIDGE-000164 — STEP reference-point provenance research

## 1. Итог

**Status: `blocked` на `snappoint-semantics-not-proven`.**

`SnapPoint` **не является доказанным универсальным источником
`p_reference`**. Runtime probe BRIDGE-000163 показывает:

- 130 тел, 130/130 стабильны между двумя чтениями;
- **129 тел** имеют ровно одну точку `(0,0,0)` — модельный origin;
- только **T1** имеет 9 точек, и они похожи на модельные
  terminal/axis-точки трансформатора, а не на посадочную плоскость;
- связи SnapPoint со `StandoffHeight` нет;
- public `GetState_SnapPoint` отсутствует; использован
  `Internal_GetState_SnapPoint` только в диагностике.

Production code, schema, placement и сборка не менялись. Bottom не
активировался.

## 2. Runtime evidence

| Параметр | Значение |
|---|---|
| Snap probe | `snap-probe.json`, SHA `D0B80F3C…E82C1F` |
| Board | `Dev_board.PcbDoc`, SHA `185ACF37…D927FA` |
| Captured | 2026-12-04T21:10:02Z |
| Bodies | 130 |
| SnapCount=1 | 129 |
| SnapCount=9 | 1 (T1) |
| Stable 2× read | 130/130 |
| Read errors | 0 |
| Model types | 128 Generic, 2 Extruded |
| Multi-body components | 0 |
| Multi-model components | 0 |

## 3. P1–P5

| Designator | SnapCount | SnapPoint (mm) | StandoffHeight | Component rot | Model rot XYZ | Dz |
|---|---:|---|---:|---:|---|---:|
| P1 | 1 | (0,0,0) | −3,94999972 | 270° | 0,0,270 | 0 |
| P2 | 1 | (0,0,0) | −3,94999972 | 90° | 0,0,90 | 0 |
| P3 | 1 | (0,0,0) | −3,94999972 | 270° | 0,0,270 | 0 |
| P4 | 1 | (0,0,0) | −3,94999972 | 90° | 0,0,90 | 0 |
| P5 | 1 | (0,0,0) | −3,94999972 | 270° | 0,0,270 | 0 |

Вывод: SnapPoint у P1–P5 — только модельный origin. Он не содержит
информации о посадочной плоскости/выводах и не может быть `p_reference`.
Разные component/model rotations не меняют результат: во всех случаях
`(0,0,0)`.

## 4. T1

SnapCount = 9, все точки стабильны. Координаты (mm):

```text
0: (0, 0, 0)
1: ( 7.25009472, 0,  0.00008128)
2: (-7.24993216, 0,  0.00008128)
3: ( 0.00008128, 0, -3.39994240)
4: ( 0.00008128, 0,  3.40010496)
5: ( 0.00008128, 0, -3.39994240)  duplicate of 3
6: ( 7.25009472, 0,  0.00008128)  duplicate of 1
7: ( 0.00008128, 0,  3.40010496)  duplicate of 4
8: (-7.24993216, 0,  0.00008128)  duplicate of 2
```

Характер: origin + симметричные точки X ±7,25 мм и Z ±3,4 мм с
дубликатами. Это согласуется с terminal/axis snap-точками
трансформатора ER14.5, а не с посадочной плоскостью. `StandoffHeight`
T1 = −1,38729974 мм; ни одна точка не равна ему.

Сопоставление с STEP:

- P1 STEP raw bounds: X −6,21…1,91, Y −3,90…3,50, Z −3,95…8,55 мм;
- T1 STEP raw bounds: X −78,74…108,65, Y 0…109,99, Z −8,19…99,06 мм
  (в файле присутствуют representation transforms; raw CARTESIAN_POINT
  нельзя сравнивать напрямую);
- точных совпадений SnapPoint с raw STEP points — 0;
- геометрическая связь T1 SnapPoint с terminal-геометрией **вероятна, но
  не доказана** без применения STEP assembly/representation transforms.

## 5. Координатные системы

| Система | Наблюдение |
|---|---|
| STEP model local | содержит representation transforms; raw points не совпадают с SnapPoint |
| Altium model local | SnapPoint T1 имеет координаты порядка ±7,25/±3,4 мм, что соответствует модели, а не плате |
| Component local | P1–P5 origin не зависит от component rotation |
| Board coordinates | SnapPoint не в board-frame: компонент P1 расположен ~29/55 мм, а SnapPoint = (0,0,0) |

SnapPoint, вероятно, принадлежит **модели ComponentBody** и возвращается
в её локальной системе. Это подтверждается только косвенно (стабильность,
масштаб, origin), но не документировано.

## 6. Ограничения исследования

- **Rotation/flip experiment** не выполнялся: изменение rotation/flip
  изменило бы PcbDoc, что запрещено. Сравнение P1/P2 с разными rotation
  показывает только origin, недостаточно для правила преобразования.
- **Multi-body/multi-model**: на текущей плате 130 компонентов / 130 тел,
  каждый designator имеет одно тело. Таких случаев нет; проверить нельзя
  без отдельной тестовой платы/копии.
- **STEP mapping**: T1 raw STEP содержит transforms; точное сопоставление
  SnapPoint с гранями/выводами не доказано.
- **Internal API**: `GetState_SnapPoint` публично отсутствует; runtime
  данные получены через `Internal_GetState_SnapPoint`, поэтому они не
  могут быть production-контрактом.

## 7. Контракт размещения

Формула остаётся:

```text
Top:    t_z = boardTop + StandoffHeight - (R * p_reference).z
Bottom: t_z = boardBottom - StandoffHeight - (R * p_reference).z
```

`p_reference` не доказан; `abs(StandoffHeight)`, `Dz`, bbox-min,
localMinZ, Designator offsets и SnapPoint как universal source не
используются. Production не изменялся.

## 8. Вывод и рекомендация

SnapPoint **нельзя** использовать как `p_reference`:

- 129/130 тел дают только origin;
- T1 даёт terminal/axis-точки, не посадочную плоскость;
- связи со StandoffHeight нет;
- public API отсутствует;
- multi-body/multi-model не проверены.

Рекомендация: **не переходить к реализации p_reference на SnapPoint**.
Остаётся два пути:

1. **STEP-derived seating face** — отдельный алгоритм с разбором STEP
   transforms, выбором основной посадочной грани и проверкой против
   StandoffHeight; требует отдельного решения (BRIDGE-000161 proposal).
2. **Дополнительный research** на копии платы/синтетическом fixture:
   rotation/flip и multi-body/multi-model, с явным разрешением изменять
   только копию, не исходный PcbDoc.

До решения статус `blocked`.

## 9. Что не выполнялось

- production code/schema/placement — не менялись;
- сборка и `Acceptance\BRIDGE-000164` — не создавались;
- Import / Apply / Repeat Sync — не запускались;
- Bottom placement — не активировался;
- BRIDGE-000146, PcbDoc, STEP assets — не изменялись;
- процессы не завершались, документы не закрывались;
- merge не выполнялся.

## 10. Evidence

- `.agent/calibrations/BRIDGE-000164/snap-probe.json` — полный runtime JSON
  (130 тел, два чтения).
- `.agent/calibrations/BRIDGE-000164/analysis.json` — сводка, таблицы,
  координатные системы, ограничения.
- `.agent/SDK_API_LEDGER.md` — C-164-01 runtime observation.

## 11. Commit и PR

- Research HEAD: `ceb354f96cc3c2ee292fcb37042144de96768414`.
- PR #124: https://github.com/YOUASSBEE/EcadMcadBridge/pull/124
- База PR: `agent/BRIDGE-000163-snappoint-runtime-validation` (stacked).
