---
id: BRIDGE-000146
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-04T19:30:00+03:00
updated: 2026-12-04T19:30:00+03:00
base: source
branch: agent/BRIDGE-000146-full-devboard-reconstruction
commit: 84a565b
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/107
related: [BRIDGE-000145, BRIDGE-000144, BRIDGE-000143, BRIDGE-000141, BRIDGE-000140, BRIDGE-000136, BRIDGE-000119]
---

# BRIDGE-000146 — Full Dev_board persistent assembly reconstruction

## 1. Итог

**Status: `blocked`.**

Новая полная Assembly создана из persistent assets и прошла
identity/transform/Save/Reopen проверки:

- **130/130** logical occurrences;
- **122 Part + 5 Subassembly + 3 Geometryless**;
- **131/131** identities с board;
- все ссылки ведут в `BridgeCache`, Temp = **0**, missing = **0**;
- transforms: max translation **0 мм**, max rotation **0**;
- body counts совпадают с BRIDGE-000119;
- Save/Reopen: SHA Assembly до/после совпадает.

Blocker находится на этапе **production Repeat Sync cleanup**:

1. Repeat Sync вернул правильный **NoOp** (Preserve 130, updated 0,
   added 0, skipped 130, conflicts 0; SHA Assembly/sidecar не изменились),
   но cleanup не признал внешние `BridgeCache`-документы своими и оставил
   **32 документа открытыми**, подняв `SW-SYNC-CLEANUP-STATUS`
   («repeat import cannot be considered successful»).
2. Повторная проверка в той же сессии (preload всех зависимостей как
   baseline) упала на **`RPC_E_DISCONNECTED (0x80010108)`** ещё до
   Preview/Sync. По stop rule все COM-вызовы немедленно прекращены;
   скриншоты и визуальный geometry audit не выполнялись.

Поэтому `passed` невозможен: production Sync не может безопасно работать
с новой Assembly без решения по ownership/cleanup для `BridgeCache`, а
сессия SOLIDWORKS PID 21836 после инцидента требует свежего старта.

## 2. Preflight и база

Evidence: `.agent/calibrations/BRIDGE-000146/preflight.json`,
`asset-map.json`, `placement-requests.json`.

- база: BRIDGE-000145, PR #106, HEAD `1593d80`;
- ветка: `agent/BRIDGE-000146-full-devboard-reconstruction`;
- PR #95–#106 открыты, не merged; merge/source не менялись;
- SOLIDWORKS PID **21836**, start `2026-12-03T20:00:09`;
- 130 occurrences = 122 Part + 5 Subassembly + 3 Geometryless;
- board — отдельная 131-я identity;
- 21 non-target Part asset, 4 rebuilt Subassembly (`J1/J2/L2/T2`),
  7 target assets (`P1–P5`, `T1`, `PCB`);
- 31 уникальный cache asset, SHA проверен, коллизий путей нет;
- Temp references в manifest: **0**.

Для `J1/J2/L2/T2` добавлено решение **D-042**: это persistent
rebuilt-конструкции из нового импорта BRIDGE-000145, а не byte-identical
копии утраченных 119 nested-документов.

## 3. Состав новой Assembly

Evidence: `.agent/calibrations/BRIDGE-000146/build-log.json`.

- board вставлен первым через `AddComponents3`, зафиксирован
  (`IsFixed = true`);
- 130 occurrences вставлены по одному через `AddComponents3` с готовыми
  transforms; `SetTransformAndSolve3` и `ReplaceReference` не
  использовались;
- identity каждой вставки получена diff-ом `GetID`, а не по имени или
  порядку;
- occurrence names установлены в deterministic `BRIDGE-…`;
- geometryless `C3/C4/C5` используют существующие 119 empty parts,
  скопированные byte-identical в `BridgeCache` (0 solid bodies);
- Assembly: `Acceptance\BRIDGE-000146\BRIDGE-000146-Dev-board.SLDASM`,
  SHA-256 **`892529d2a8d41b78116a5860a63cfb2308820a1d0221142a2f8f43722d555757`**;
- sidecar SHA-256
  **`e45044e5c06cb4df2dc8fdcd51f769e44f374d37e94fced8c94aa961c9db594e`**.

## 4. Identity audit

Evidence: `.agent/calibrations/BRIDGE-000146/identity-audit.json`.

- 131 identity, `GetID` 27…158, все уникальны (ID 38 не выдан
  SOLIDWORKS; это не дубликат и не потеря identity);
- 130 sidecar entities + board;
- `GetID → BridgeOccurrenceId → BridgeComponentId` проверен для всех 131;
- board fixed;
- 5/5 native Subassembly разрешены;
- 48 зависимостей Assembly, все существуют, все в `BridgeCache`;
- Temp references: **0**, missing: **0**.

## 5. Placement и геометрия

Evidence: `.agent/calibrations/BRIDGE-000146/transform-audit.json`,
`geometry.json`, `transform-policy.json`.

- max translation residual: **0 мм**;
- max rotation residual: **0**;
- body counts: **0 расхождений** с BRIDGE-000119;
- board orientation/position: Z `0.80700118`, fixed;
- 12 occurrences отличаются от 119 sidecar (pre-121 signed reference):
  `P1–P5` (+7.9 мм Z), `T1` (+2.77459948 мм), `J1/J2`
  (+0.00200152 мм), `C12` (+0.034 мм), `Q5/Q6` (+0.15 мм),
  `U3` (+0.01000252 мм). Это **текущие подтверждённые формулы**
  BRIDGE-000136/139/140; ни одна формула в 000146 не менялась.
- Визуальный аудит (Isometric/Top/Bottom/Side, T1, P1–P5,
  J1/J2/L2/T2, edge/connectors) **не выполнен** из-за RPC stop rule;
  `screenshots.json` пуст.

## 6. Save/Reopen

Evidence: `.agent/calibrations/BRIDGE-000146/save-reopen.json`.

- Assembly сохранена, закрыта и повторно открыта;
- SHA до/после Reopen: `892529d2…555757` — **не изменился**;
- 131 identity восстановлена;
- board fixed;
- Temp references 0, missing references 0.

## 7. Repeat Sync

Evidence: `.agent/calibrations/BRIDGE-000146/repeat-sync.json`.

Preview:

- Preserve **130**, Reactivate 0, ReplaceGeometry 0, Add 0, MarkStale 0,
  Conflict 0, UnresolvedIdentity 0;
- `CanApply = true`, `NoOp = 130`, estimated mutations 0.

Sync:

- `status = ok`, `success = true`;
- updated **0**, added **0**, markedStale **0**, skipped **130**,
  conflicts **0**;
- SHA Assembly и sidecar **не изменились**.

Cleanup:

- 17 post-baseline `BridgeCache`-документов не распознаны как
  Bridge-owned;
- 32 Bridge-owned документа остались открытыми;
- `SW-SYNC-CLEANUP-STATUS: Document cleanup is Failed; repeat import
  cannot be considered successful.`

Incremental preview отдельно показывает `identityUnresolved = 1`: это
board, который учитывается отдельной identity и не входит в 130
package-запросов; identity audit подтверждает board 131/131.

## 8. RPC-инцидент и stop rule

После первого Sync в сессии остались 32 открытых документа. Попытка
проверить Repeat Sync в нормальном сценарии «assembly уже открыта»
(preload всех зависимостей как baseline) упала на первом же COM-вызове:

```text
System.Runtime.InteropServices.COMException (0x80010108):
RPC_E_DISCONNECTED — вызванный объект был отключён от клиентов.
API: IModelDoc2.GetPathName
Stage: preloaded repeat-sync attempt, before Preview/Sync
```

Все дальнейшие COM-вызовы прекращены. Save, Close, retry и cleanup через
неисправное соединение не выполнялись. Процесс `SLDWORKS` PID 21836
числится `Responding=True`, но сессия считается нездоровой до
подтверждённого свежего старта Оператором.

## 9. Blocker и требуемое решение

**Blocker 1 — production Sync cleanup.** Sync корректен по NoOp, но
cleanup не умеет безопасно закрывать внешние `BridgeCache`-документы:
нужна либо политика ownership для `BridgeCache`, либо явно одобренный
сценарий проверки с уже открытой Assembly и загруженными references
(baseline), либо отдельное решение о допустимости cleanup-предупреждения.

**Blocker 2 — RPC/сессия.** Нужна свежая сессия SOLIDWORKS (не
перезапускать текущую автоматически). После неё:
1. снять обязательные виды и выполнить визуальный geometry audit;
2. повторить Repeat Sync в чистой сессии;
3. закрыть только Bridge-owned документы.

Вопрос Оператору: какой путь принять для Repeat Sync —
(A) доработать ownership/cleanup для `BridgeCache` отдельной задачей;
(B) разрешить проверку с preloaded baseline (assembly и references уже
открыты) и считать cleanup-предупреждение известным ограничением;
(C) иной вариант?

## 10. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**;
- `dotnet test -c Release`: Core **283/283**, Altium **321/321**,
  SOLIDWORKS **449/449**, всего **1053/1053**;
- PcbDoc SHA `0b3d67b6…d167f` не изменён;
- 119/136/139/144 acceptance artifacts не изменялись;
- production placement formulas, identity schema, Bottom placement не
  менялись;
- полная 130-occurrence Assembly создана, но production Sync acceptance
  не закрыт.

## 11. Ограничения

| ID | Ограничение |
|---|---|
| L1 | Sync cleanup не recognizes external BridgeCache docs; 32 открытых документа |
| L2 | RPC_E_DISCONNECTED (0x80010108) на preload-попытке; COM остановлен |
| L3 | Скриншоты/визуальный audit не выполнены |
| L4 | 12 transforms отличаются от 119 pre-121 reference; это текущие подтверждённые формулы |
| L5 | J1/J2/L2/T2 — rebuilt persistent assets (D-042), не byte-identical 119 |
| L6 | Geometryless — 119 empty parts, 0 bodies |

## 12. Изменённые файлы

- `Acceptance\BRIDGE-000146\BRIDGE-000146-Dev-board.SLDASM`;
- `Acceptance\BRIDGE-000146\BRIDGE-000146-Dev-board.bridge-sync.json`;
- `BridgeCache\Parts\e899…`, `076a…`, `917b…` — geometryless placeholders;
- `.agent/DECISIONS.md` — D-042;
- `.agent/calibrations/BRIDGE-000146/*.json`;
- `.agent/reports/BRIDGE-000146-report.md`.

Production-код не менялся.

## 13. Commit SHA и PR

- Ветка: `agent/BRIDGE-000146-full-devboard-reconstruction`.
- Implementation commit: `84a565b`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/107 (base `source`).
- Ветка стоит поверх BRIDGE-000145 (PR #106); merge не выполнялся.

## 14. История изменений

- 2026-12-04: preflight, mapping, production placement plan.
- 2026-12-04: Assembly создана (130 + board), Save/Reopen, 131 identity,
  transform 0, Temp 0.
- 2026-12-04: Repeat Sync дал NoOp, но cleanup failed; preload-попытка
  дала RPC_E_DISCONNECTED. Статус `blocked`, COM остановлен.
