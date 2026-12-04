---
id: BRIDGE-000169
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-05T04:10:00+03:00
updated: 2026-12-05T04:10:00+03:00
base: agent/BRIDGE-000168-standoffheight-placement
branch: agent/BRIDGE-000169-native-pcb-initial-import
commit: 9aa27f4
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/128
related: [BRIDGE-000168, BRIDGE-000162, BRIDGE-000155]
---

# BRIDGE-000169 — Native PCB Bootstrap and Initial Import

## 1. Итог

**Status: `blocked` на `package-drill-catalog-and-initial-assembly-missing`.**

BRIDGE-000168 placement реализован и проверен offline:

- PR #127, commit `80befc43…`; Top Z = `boardTop + signed StandoffHeight`;
- 371 Core / 1159 total tests passed;
- offline audit 130 компонентов.

Но полноценный Initial Import невозможен на текущем пакете и архитектуре:

1. **Нет board drill catalog.** В пакете есть outline, толщина и 4 mounting
   cutouts, но **15 pad drill holes отсутствуют**. Проверенный
   BRIDGE-000155 builder использует временный `bridge-128-holes.json` и
   hardcoded 70×50/координаты — это запрещено как production input.
2. **Нет initial assembly service.** D-031 bootstrap создаёт пустую
   сборку, D-026 sync вставляет component occurrences, но native PCB
   board occurrence не вставляется; ownership/history для первой сборки
   не создаётся.
3. **Import UI** не может создать новую сборку через текущий
   preview/apply path: нужен sidecar/Bridge-owned baseline.

Сборка не создавалась, E2E не запускался.

## 2. Что уже есть

| Компонент | Статус |
|---|---|
| StandoffHeight-only placement | реализован (PR #127) |
| Offline placement audit 130 | есть |
| Board outline / thickness / 4 cutouts | есть в package |
| 15 pad drill holes | **нет в package** |
| Native PCB builder в `src/` | нет |
| Initial assembly service | нет |
| Import UI initial path | нет |

## 3. Необходимая последовательность

1. **Board drill catalog**:
   - добавить в package schema/exporter;
   - источник: `IPCB_Pad.GetState_HoleSize/HoleWidth/HoleRotation/Plated`,
     `IPCB_Via` (C-38, C-123);
   - stable id, center, diameter, plated, provenance;
   - валидация: 15 holes, 4 cutouts, дубликаты, координаты вне outline.
2. **Native PCB builder**:
   - outline/thickness/color/features — из package;
   - holes — из drill catalog;
   - `PCB_Outline_Extrude`, `PCB_TopNotch_Cut`, pad/mounting cuts;
   - Save/Reopen checks.
3. **Initial Assembly**:
   - bootstrap empty;
   - native PCB fixed occurrence;
   - 130 assets + GetID identities;
   - sidecar/history/confirmedSyncId;
   - Save/Reopen verification.
4. **Import UI**:
   - initial path; preview/apply only after sidecar exists.
5. **E2E plan**:
   - Import, Save/Reopen, Repeat NoOp; operator approval before running.

## 4. Что не выполнялось

- production code/schema/sync для native PCB/initial assembly — не менялись;
- сборка и `Acceptance\BRIDGE-000169` — не создавались;
- Import/Apply/Save/Reopen/Repeat — не запускались;
- Bottom — не активировался;
- исходный PcbDoc/STEP assets/BRIDGE-000146 — не изменялись;
- процессы не завершались, документы не закрывались;
- merge не выполнялся.

## 5. Evidence

- `.agent/calibrations/BRIDGE-000169/assessment.json`
- `.agent/calibrations/BRIDGE-000168/offline-placement-audit.json`
- PR #127 (placement implementation).

## 6. Commit и PR

- Assessment HEAD: `9aa27f46799352274e73d5f789e1a99154d46cbb`.
- PR #128: https://github.com/YOUASSBEE/EcadMcadBridge/pull/128
- База PR: `agent/BRIDGE-000168-standoffheight-placement` (stacked).
