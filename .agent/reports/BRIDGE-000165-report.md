---
id: BRIDGE-000165
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-05T01:20:00+03:00
updated: 2026-12-05T01:20:00+03:00
base: agent/BRIDGE-000164-step-reference-provenance
branch: agent/BRIDGE-000165-step-reference-geometry
commit: bf66e8d
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/125
related: [BRIDGE-000164, BRIDGE-000161, BRIDGE-000154]
---

# BRIDGE-000165 — STEP Reference Geometry Research

## 1. Итог

**Status: `partial`.** STEP-геометрия читается и transforms применяются
корректно, но **универсальный алгоритм выбора `p_reference` не доказан**.

- 28 уникальных STEP assets; **26 разобраны**, 2 (J1/J2) не читаются
  (`Bnd_Box is void`).
- 130 компонентов: 4 single-face assets (7 компонентов), 12 multi-level
  (45), 10 multi-solid (76), 2 parse-fail.
- P1–P5 и T1 — **ambiguous**: несколько уровней/тел, `StandoffHeight` не
  указывает однозначно на контактную поверхность.
- Production не изменялся, сборка не создавалась.

## 2. STEP transform pipeline

Использован **CadQuery / OpenCASCADE** (`importStep`):

1. Чтение AP214 STEP с применением representation/assembly transforms.
2. Извлечение solids и планарных граней в преобразованной model-local
   системе.
3. Для Top: грани с внешней нормалью `Z < 0`; для Bottom research:
   `Z > 0` (Bottom не активировался).
4. Группировка по локальному Z, площади и центроиду.
5. Сравнение кандидатов с `StandoffHeight` и Altium model state.

Raw `CARTESIAN_POINT` **не сравнивались** без transforms. Повторный
import P1/T1 дал идентичные solid/face counts, volume и bbox.

## 3. Классификация

| Класс | Assets | Components |
|---|---:|---:|
| Single downward planar level, 1 solid | 4 | 7 |
| Multi-level planar faces | 12 | 45 |
| Multi-solid asset | 10 | 76 |
| STEP parse failure | 2 | 2 |
| **Всего** | **28** | **130** |

`models.json` описывает 130 bodies, но 10 STEP assets содержат больше
одного solid; например P1 — 17 solids, T1 — 10, Q1–Q4 — 7, U3 — 22.

## 4. Ключевые модели

| Designators | Standoff | Solids | Bbox Z | Downward face Z levels | Итог |
|---|---:|---:|---|---|---|
| P1–P5 | −3,94999972 | 17 | −3,95…8,55 | −3,95, 0,05, 2,187, 2,55, 3,15, 4,05 | body face 0,05; pin/lead до −3,95; standoff = lowest, не body face |
| T1 | −1,38729974 | 10 | −9,59…11,044 | −9,59, −6,16, −3,4 | три уровня; standoff не совпадает ни с одним |
| C12 | −0,01700022 | 1 | −0,637…0,637 | −0,637, −0,625 | два близких уровня (0,012 мм) |
| L1 | 0,0127 | 3 | −0,2…6,0 | −0,2, 0,0, 0,001, 0,2 | pads −0,2 и body 0,0 |
| U1/U4/U6/U10 | 0,0127 | 1 | −1,25…1,25 | −1,25 | один уровень, но standoff ≠ face |
| L2 | 0 | 1 | 0…1,4 | 0,0 | единственный однозначный кандидат |
| T2 | 0 | 1 | 0…4,06 | 0,0 | единственный уровень; нужен визуальный контроль |

### P1–P5

- Главное тело: нижняя планарная грань `Z=0,05`, площадь 27,79 мм².
- Выводы/пины уходят до `Z=−3,95`; `StandoffHeight = −3,95`.
- `StandoffHeight` соответствует **lowest pin/lead point**, а не body face.
- Однозначного правила «body face vs pin tip» из геометрии нет; это
  `OperatorConfirmationRequired`.

### T1

- 10 solids, нижние планарные грани на `−9,59` (14,58 мм²),
  `−6,16` (9,56 мм²), `−3,4` (19,99 мм²).
- `StandoffHeight = −1,3873` не совпадает ни с одним уровнем.
- Для трансформатора/разъёма нужна отдельная конвенция reference point.

## 5. Сопоставление со StandoffHeight

`StandoffHeight` **не является универсальным указателем на планарную
контактную грань**:

- P1–P5: совпадает с lowest pin/lead, не с body face;
- T1: не совпадает ни с одним downward face;
- C12/L1/U1: face levels не равны standoff (разница — model state/geometry);
- L2/T2: standoff 0 и face 0 — единственные простые совпадения.

Следовательно, `p_reference` нельзя автоматически выбрать как bbox-min
или как самую большую нижнюю грань: для P1 это body face (0,05), для T1 —
один из трёх уровней, и оба варианта физически различны.

## 6. Неоднозначности и неподдерживаемые случаи

| Случай | Статус |
|---|---|
| P1–P5 (THT pin vs body) | `OperatorConfirmationRequired` |
| T1 transformer/terminal levels | `OperatorConfirmationRequired` |
| 10 multi-solid assets (76 компонентов) | нужен выбор solid/contact rule |
| 12 multi-level assets (45 компонентов) | несколько плоскостей, нужен tolerance/convention |
| J1/J2 STEP (`Bnd_Box is void`) | `Unknown`, геометрия не читается |
| Сложные/непланарные контактные поверхности | не поддержано |

## 7. Можно ли построить универсальный алгоритм?

**Нет, не на текущих данных.** STEP parser и transform pipeline готовы к
исследованию, но:

- контактная поверхность не уникальна для большинства моделей;
- `StandoffHeight` не определяет, body face или pin/lead tip является
  reference;
- multi-solid и multi-level случаи требуют явной конвенции;
- 2 assets не читаются;
- использовать Designator/MPN-правила запрещено.

Нужен либо явно утверждённый reference convention (например, «lowest
pin/lead point для THT, main body seating face для SMD»), проверенный на
отдельном fixture, либо `OperatorConfirmationRequired` для каждого
неоднозначного компонента.

## 8. Рекомендация

- Не переходить к production `p_reference` на STEP-геометрии.
- Подготовить отдельный fixture/копию платы с THT, трансформатором,
  разъёмом, пассивным SMD и multi-body/multi-model случаями; провести
  визуальную проверку контактных поверхностей.
- Если нужен универсальный алгоритм — сначала утвердить формальное
  правило выбора контактной поверхности и допуски, затем реализовывать.
- До этого production placement остаётся без изменений.

## 9. Что не выполнялось

- production code/schema/placement/sync — не менялись;
- сборка и `Acceptance\BRIDGE-000165` — не создавались;
- Import / Apply / Repeat Sync — не запускались;
- Bottom placement — не активировался;
- PcbDoc, BRIDGE-000146, STEP assets — не изменялись;
- процессы не завершались, документы не закрывались;
- merge не выполнялся.

## 10. Evidence

- `.agent/calibrations/BRIDGE-000165/analysis.json` — сводка, таблицы,
  классификация, кандидаты.
- `.agent/calibrations/BRIDGE-000165/step-summary.json` — все 28 assets:
  designators, standoff, solids, bbox, downward face levels, parse errors.
- Runtime input: `snap-probe.json` SHA `D0B80F3C…E82C1F`; PcbDoc SHA
  `185ACF37…D927FA`.

## 11. Commit и PR

- Research HEAD: `bf66e8d316be5e85bab2a464c9dc3ca5a8f8b93b`.
- PR #125: https://github.com/YOUASSBEE/EcadMcadBridge/pull/125
- База PR: `agent/BRIDGE-000164-step-reference-provenance` (stacked).
