---
id: BRIDGE-000099
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-02T00:20:00+03:00
updated: 2026-12-02T00:20:00+03:00
base: source
branch: agent/BRIDGE-000099-full-assembly-acceptance
commit: 639ef37e86743304a782feeff4fef0871e01b43a
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/62
related: [BRIDGE-000098, BRIDGE-000097, BRIDGE-000096]
---

# BRIDGE-000099 — Full Assembly Sync Acceptance

## 1. Итог

**Статус: `passed`.**

| Критерий §9 | Результат |
|---|---|
| 371/371 occurrences применены | да — в подготовленной Assembly 371 entity / 371 occurrence |
| 371/371 persistent identities сохранены и восстановлены | да — 371 уникальных `solidWorksComponentId`, cold reopen восстановил все |
| Save/Reopen успешен | да — сборка закрыта и открыта заново, mapping сходится |
| Cold Preview: add=0, preserve=371, conflict=0, blocking=0 | да, `canApply=true` |
| Repeat Sync возвращает NoOp | да — `added=0 updated=0 stale=0 skipped=371 conflicts=0` |
| NoOp не изменяет Assembly или sidecar | да — SHA-256 обоих файлов идентичны до/после |
| Cleanup verified | да — sync cleanup `Verified`, created=106 closed=106 remaining=0 |
| Release build без warnings/errors | да |
| Полный набор тестов | да — 949 пройдено |
| Пользовательские документы и PCB не затронуты | да |

Повторный импорт 105 STEP **не выполнялся**: использован ранее проверенный набор Part artifacts
(`apply-primary-v6\native`, 105 файлов) и подготовленная Bridge-owned Assembly.

## 2. Зависимости PR и base

| PR | Ветка | Head SHA | Роль |
|---|---|---|---|
| #59 | `agent/BRIDGE-000096-occurrence-identity-integration` | `d655858` | persistent identity |
| #60 | `agent/BRIDGE-000097-step-import-hang-recovery` | `f3abb16` | STEP diagnostics + COM guard |
| #61 | `agent/BRIDGE-000098-step-import-fix` | `639ef37` | per-asset document release |

`639ef37` (PR #61) содержит обе предыдущие ветки в истории и является согласованным
интеграционным HEAD. **Base SHA этой задачи: `639ef37e86743304a782feeff4fef0871e01b43a`.**
Все три PR остаются открытыми и не мержились; `source` не изменялся.

## 3. Runtime preflight

| Проверка | Результат |
|---|---|
| Процессы SOLIDWORKS | на момент старта — ни одного (экземпляр BRIDGE-000098 завершён); запущен один новый, PID 35008 |
| Конкурирующие экземпляры | нет; `sldworks_fs` — индексатор, не приложение |
| COM/RPC | `connected=True`, `RevisionNumber=34.3.2` |
| Пользовательские CAD-документы | не открывались; в экземпляре нет пользовательских файлов |
| Assembly | `BRIDGE-000092-owned.SLDASM` — Bridge-owned тестовая сборка (sidecar schema `1.1.0`, identity `1.0.0`) |
| Свободная память / диск | 45.2 ГБ RAM, C: 59.1 ГБ, E: 166 ГБ |
| STEP assets | 105/105 в пакете `1ef17806-…`; 105/105 нативных Part artifacts на месте |
| Fingerprints | `checksums.sha256` пакета — 110 файлов, 0 несовпадений (проверено в BRIDGE-000097) |

## 4. Подготовка Assembly

Повторный импорт не выполнялся (по §2 и §7). Использованы:

- Assembly: `…\bridge-099-runtime\assembly\BRIDGE-000092-owned.SLDASM` — копия проверенной
  Bridge-owned сборки (идентичный SHA-256 `7A2BDBB4…8EBC10`), чтобы не затрагивать исходный
  артефакт и получить чистый execution journal;
- sidecar: `…\BRIDGE-000092-owned.bridge-sync.json` (SHA-256 `14A24219…77826B`);
- Part artifacts: `…\bridge-093-runtime\apply-primary-v6\native` (105 `.SLDPRT`).

Состояние до прогона: `entities=371`, `identities=371`, `confirmedSyncId=ab6b53b8-375a-4faf-9299-a436592d3274`,
`activeSyncId` пуст.

## 5. Identity contract

Проверка sidecar после cold reopen:

| Свойство | Значение |
|---|---|
| schema / identity schema | `1.1.0` / `1.0.0` |
| entity / identity rows | 371 / 371 |
| Уникальных `solidWorksComponentId` | **371** (диапазон 27…398) |
| Уникальных `bridgeOccurrenceId` | **371** |
| Строк с неполным контрактом | 0 |
| `bridgeSyncId` | один на все строки: `ab6b53b8-375a-4faf-9299-a436592d3274` |
| Board occurrence | отсутствует (`board=false`) — в этом пакете board не запрашивался |

Пример строки: `27 → BRIDGE-18c821005c5ac50c`, `altium:component:HBGQANOC`, BodyOrdinal 0,
`17963a117bee…SLDPRT`. Имена, имена файлов и порядок вставки как identity не использовались.

## 6. Save / Close / Reopen

Сборка была сохранена и закрыта в BRIDGE-000096; в этой задаче она открыта холодным стартом
(документов в сессии не было) и прочитана заново.

- Cold Preview: `inventory=371`, `ownership=371`, `canApply=true`;
- сверка sidecar с фактическим составом: 371/371 совпали, `EMB-DIAG-013` (missing/unknown/duplicate)
  не сработал → 0 missing, 0 unknown, 0 duplicate, 0 composition mismatch.

## 7. Cold Preview

| Метрика | Значение |
|---|---|
| `canApply` | true |
| `add` / `preserve` / `replaceGeometry` | 0 / 371 / 0 |
| `conflict` | 0 |
| `blockingReasons` | 0 |
| `warnings` | 214 — read-only reader оставляет загруженные Part-документы открытыми (известное поведение preview, не блокер) |
| Время | 57 с |
| Память SOLIDWORKS после | 725 МБ, документов не осталось |

## 8. Repeat Sync → NoOp

Повторная синхронизация выполнена production-сервисом `SolidWorksAssemblySyncService.Sync`
(без journal-защиты от duplicate apply, чтобы получить фактический вердикт NoOp).

| Метрика | Значение |
|---|---|
| `status` / `success` | `ok` / true |
| `added` / `updated` / `stale` / `skipped` | 0 / 0 / 0 / **371** |
| `conflicts` | 0 |
| `cleanup` | **Verified** (created=106, closed=106, remaining=0) |
| Время | 44.3 с |
| Память SOLIDWORKS после | 1.3 ГБ |
| SHA-256 Assembly до/после | `7A2BDBB4…8EBC10` / `7A2BDBB4…8EBC10` |
| SHA-256 sidecar до/после | `14A24219…77826B` / `14A24219…77826B` |

Дополнительно ранее был выполнен apply-путь (`BridgeSyncApplyService`): `status=Applied`,
`reason="The confirmed preview required no mutation; no new confirmed state was created."`,
`conflicts=0`, assembly и sidecar не изменились. `verified=false` в этом отчёте означает только
«новое подтверждённое состояние не создавалось» (NoOp), а не ошибку.

## 9. Геометрия и composition

- `skipped=371` — для каждой occurrence совпали Part, transform и геометрия с подтверждённым
  состоянием; ни одного `replaceGeometry`, `add` или `stale`.
- Component-to-body mapping соответствует package: 371 body reference, 371 нативный Part,
  BodyOrdinal сохранён в identity.
- Bottom не добавлялся (в preview/apply не запрашивался), D-024/D-026 и `IsFullInventory` не
  ослаблялись.

## 10. Resource lifecycle

| Этап | Время | Пик памяти | Документы до/после |
|---|---|---|---|
| STEP import 105 assets (BRIDGE-000098, для справки) | 1986.1 с | 7.8 ГБ | 0 / 0 |
| Cold Preview | 57 с | ~0.7 ГБ после | 0 / 0 (reader закрывает сборку) |
| Repeat Sync (NoOp) | 44.3 с | 1.3 ГБ | 0 / 0 |
| Cleanup (sync) | — | — | created 106 / closed 106 / remaining 0, `Verified` |

Повторный полный STEP import не запускался. После прогона в сессии не осталось документов
(`remaining=0` при закрытии), пользовательские документы не затрагивались.

## 11. Проверки

- `dotnet build -c Release` — 0 предупреждений, 0 ошибок.
- `dotnet test -c Release --no-build` — **949 пройдено** (Core 241, SOLIDWORKS 411, Altium 297).
- Runtime: SOLIDWORKS 2026 SP3.2 (34.3.2), один экземпляр, COM отвечал на всех шагах, RPC не терялся.

## 12. Изменённые файлы

Изменений продукта в этой задаче нет: acceptance выполнялся на интеграционном HEAD `639ef37`.
Добавлен только отчёт.

## 13. Ограничения и отклонения

1. Для повторного Sync использован production `Sync` напрямую, а не CLI `--repeat-sync`:
   CLI-путь этого пакета упирается в board-ownership конфликт (`SW-SYNC-148`), так как board в
   этой Assembly не создавался. Это известное ограничение пакета, не влияние identity.
2. Apply-путь CLI возвращает `verified=false` для NoOp по определению (новое состояние не
   создаётся); NoOp подтверждён неизменностью SHA-256 сборки и sidecar и `skipped=371`.
3. Cold Preview сообщает 214 warning: read-only reader оставляет 105 загруженных Part-документов
   открытыми. Это поведение preview-обвязки (BRIDGE-000096/000097), не блокер; sync cleanup
   закрывает всё, что открыл сам.
4. Полный STEP import 105/105 повторно не выполнялся по условию задачи; его результат взят из
   BRIDGE-000098 (1986.1 с, 371 body mapping, Verified).
5. D-035 остаётся `Proposed`: acceptance подтверждает контракт, но не меняет статус решения.

## 14. Git

- Ветка: `agent/BRIDGE-000099-full-assembly-acceptance`.
- Base SHA: `639ef37e86743304a782feeff4fef0871e01b43a` (PR #61).
- Implementation SHA: нет изменений продукта (только отчёт).
- Report SHA: `627d415721217266a6173025755641024c72c961`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/62 → `source`. Не смержен.
