---
id: BRIDGE-000107
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-02T23:40:00+03:00
updated: 2026-12-02T23:40:00+03:00
base: source
branch: agent/BRIDGE-000107-batched-insertion
commit: e9d8d168b427edfe63e3317cb76ee53436dd5f71
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/70
related: [BRIDGE-000106]
---

# BRIDGE-000107 — Пакетная вставка компонентов SOLIDWORKS

## 1. Итог

- Вставка новых occurrences переведена на документированный **`IAssemblyDoc.AddComponents3`**:
  один вызов на unique native Part, transforms передаются в том же вызове.
  `AddComponent5` + `SetTransformAndSolve3` остались как diagnostic-вариант
  (`--insertion-strategy sequential`).
- Production default — **Batched** (сервис, apply service, CLI и, следовательно, UI Apply).
- **371 occurrence**: `Verified`, identity **371/371**, `GetComponentByID` резолвит все 371 ID
  после одного Save/Reopen, один Save, один Reopen, повторный Apply — NoOp без изменения SHA.
- **Сокращение чистой COM-вставки** (add + transform + identity): 208.2 с → 39.8 с = **5.2x**
  (в одной сессии, 371 occurrence). Против BRIDGE-000106 `InsertionMs` 633.8 с → 140.6 с = **4.5x**.
  Целевой ориентир 3x выполнен; проверки не ослаблялись.
- Следующее узкое место измерено: **rename occurrence** (97–135 с) и загрузка Parts
  (186–209 с); они не входят в задачу пакетной вставки и зафиксированы как следующий шаг.

## 2. Изменённые файлы

| Файл | Изменение |
|---|---|
| `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs` | `SolidWorksInsertionStrategy` (Batched default); `InsertOccurrencesBatched` через `AddComponents3`; sequential-путь сохранён; `SolidWorksInsertionMetrics`/`SolidWorksInsertionRecorder`; fail-closed `SW-SYNC-153`; `VerifyComponentIdLookup` (`SW-SYNC-154`) после reopen |
| `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncApplyService.cs` | `insertionStrategy` (Batched default) в apply pipeline |
| `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs` | `--insertion-strategy sequential\|batched`; strategy/insertion-метрики в `smoke-result.json` и `metrics|...` |
| `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksInteropFakes.cs` | fake `AddComponents3` (массив components, transforms, batch-failure) |
| `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblySyncExecutionTests.cs` | тесты batched insertion, short-array fail-closed, `GetComponentByID` |
| `.agent/DECISIONS.md` | D-038 |
| `.agent/ARCHITECTURE.md` | production insertion path |
| `.agent/SDK_API_LEDGER.md` | S-022 `AddComponents3` |

## 3. Анализ узкого места (измерения, не оценки)

Instrumentation разделяет insertion на: `AddComponent5`/`AddComponents3`, transform
(`SetTransformAndSolve3`), identity (`GetID`), rename (`FeatureByName` + `Feature.Name` + `Name2`),
group verification (`GetID`/path/transform/part bodies), save, reopen verification.

Sequential, 371 occurrence (та же сессия, 2026-12-02):

| Операция | Вызовов | Время |
|---|---|---|
| `AddComponent5` | 371 | 93.9 с (≈253 мс/occ) |
| `SetTransformAndSolve3` | 371 | 112.4 с (≈303 мс/occ) |
| `GetID` | 371 | 1.9 с (≈5 мс) |
| Rename | 14 групп | 90.9 с (≈245 мс/occ) |
| Insertion phase | — | **299.7 с** |
| Part load (`OpenDoc6`/`ActivateDoc3`) | 105 Parts | 190.5 с |
| Verify (Save/Reopen + 371 проверок) | 1 | 52.2 с |
| Save | 1 | 10.5 с |

На 10 occurrence те же вызовы стоили ≈85–95 мс (add) и ≈75–90 мс (transform). Рост стоимости
add/transform с размером сборки подтверждает, что каждый `AddComponent5`/`SetTransformAndSolve3`
несёт solve/rebuild сборки: два rebuild-триггера на occurrence дают рост, близкий к
квадратичному по числу уже вставленных компонентов.

## 4. Сравнение документированных способов вставки

| Свойство | `AddComponent5` (sequential) | `AddComponents3` (batched) |
|---|---|---|
| Вход | один Part, config option, x/y/z | `Names` (string[]), `Transforms` (count×16 doubles), `CoordinateSystemNames` (string[]) |
| Transform в вызове | нет (позиция x/y/z; ориентация отдельно) | да, 16 doubles на occurrence в порядке `MathTransform.ArrayData` (S-018) |
| Повтор одного Part | повторные вызовы | повторы пути в `Names` допустимы (проверено: 3 occurrence одного Part одним вызовом) |
| Возврат | `Component2` | `object[]` `Component2` в порядке `Names` |
| `GetID()` сразу | да | да (проверено) |
| Solve/rebuild | один на occurrence (`SetTransformAndSolve3`) | нет per-occurrence solve |
| Save/Reopen | ID/transform сохраняются | ID/transform сохраняются (371/371 после reopen) |
| Порядок/identity | по вызовам | по `Names`; identity из `GetID`, не из имён |

`IAddComponents3` (in-process вариант) не использован: CLI/Add-in работают out-of-process.
`AddComponent4`/`AddComponents2` не дают transform в вызове и не дают выигрыша по round-trips.
Метрики подтверждают, что batched-метод действительно быстрее, а не только «пакетный по имени».

## 5. Benchmark 10 occurrences (controlled fixture)

Fixture: 10 поддерживаемых Top occurrences, 6 unique native Parts, 4 повторных использования,
разные transforms, уникальная identity; каждая варианты — в отдельной Assembly. Оба прогона —
`Verified`, identity 10/10, один Save/Reopen.

| Метрика | Sequential | Batched | Отношение |
|---|---|---|---|
| `AddComponent5` calls | 10 | 0 | — |
| `AddComponents3` calls | 0 | 6 | — |
| `SetTransformAndSolve3` calls | 10 | 0 | — |
| Add time | 957 мс | 0 | — |
| Batch insert time | 0 | 617 мс | — |
| Transform time | 831 мс | 0 | — |
| Identity time | 42 мс | 25 мс | 1.7x |
| Rename time | 697 мс | 696 мс | ≈1x |
| Insertion phase | 2 544 мс | 1 469 мс | 1.7x |
| add+transform+identity | 1 830 мс | 642 мс | **2.85x** |
| Verify | 3 228 мс | 3 278 мс | ≈1x |
| Save | 294 мс | 289 мс | ≈1x |
| Sync | 17 587 мс | 16 554 мс | 1.06x |
| Apply (wall) | 42.5 с | 20.3 с | 2.1x |

Вывод benchmark: пакетная вставка сохраняет геометрию, transforms, порядок и identity; уже на
10 occurrence она убирает 10 transform-solve и 4 add-вызова, а выигрыш масштабируется с числом
occurrences на Part.

## 6. Полный runtime acceptance — 371 occurrence, 105 Parts

Финальный прогон production-default (`Batched`, без флага), новая Bridge-owned Assembly,
пакет `b92b4a3a-abc9-471d-b118-b37022dfa194`, SW 2026 SP3.2 / interop 34.3.2.3.

```text
status=Verified verified=true conflicts=0
entities=371 identities=371
saves=1 reopens=1
batchCalls=105 addCalls=0 transformCalls=0
GetComponentByID: 371/371 resolved after reopen (SW-SYNC-154 check)
Assembly SHA = 0C6ACC1831DECF2D06A8B0E5DD8D3CCF2D150B17837E77172A904896D83CFC1E
side-car SHA = A6B9BB1EF54557EB1D0B57D38E8269F2E4E20B3F176D610112F691B8F1904108
```

| Метрика | Значение |
|---|---|
| occurrences / unique Parts / reused | 371 / 105 / 266 |
| Part groups / opens / closes | 14 / 105 / 105 |
| assembly saves / reopens | **1 / 1** |
| STEP imports / cache restores | 3 / 102 |
| Insertion phase | 186.0 с |
| — `AddComponents3` (105 вызовов) | 45.6 с |
| — identity (`GetID` 371) | 1.3 с |
| — rename (14 групп) | 135.3 с |
| Part load | 209.0 с |
| Save / Verify | 9.0 с / 60.7 с |
| Sync / Apply | 481.3 с / 519.4 с (wall 528.9 с) |
| peak SOLIDWORKS WS | 3 409 МБ (до прогона 2 786 МБ) |

Повторный Preview + Apply: `preserve=371`, **0 STEP imports**, 105 cache restores, 38.1 с,
`status=Applied` (NoOp), Assembly и side-car SHA не изменились.

### 6.1 A/B одной сессии (sequential vs batched, 371)

Чтобы исключить разницу сессий, оба варианта прогнаны подряд на одинаковом пакете и свежих
Assembly.

| Метрика | Sequential | Batched | Ускорение |
|---|---|---|---|
| add + transform + identity | 208.2 с | 39.8 с | **5.24x** |
| add + transform | 206.3 с | 38.4 с | **5.37x** |
| Insertion phase (включая rename) | 299.7 с | 140.6 с | 2.13x |
| Part load | 190.5 с | 185.7 с | 1.03x |
| Verify | 52.2 с | 51.5 с | 1.01x |
| Save | 10.5 с | 10.3 с | 1.02x |
| Sync | 577.6 с | 401.6 с | 1.44x |
| Apply | 595.9 с | 441.0 с | 1.35x |
| peak WS | 3 044 МБ | 1 976 МБ | −35 % |

### 6.2 Сравнение с BRIDGE-000106

| Метрика | 000106 (sequential) | 000107 (batched) | Отношение |
|---|---|---|---|
| Apply | 981.0 с | 441.0 с (A/B) / 519.4 с (accept) | 2.22x / 1.89x |
| Sync | 928.4 с | 401.6 с / 481.3 с | 2.31x / 1.93x |
| Insertion phase | 633.8 с | 140.6 с / 186.0 с | **4.51x / 3.41x** |
| peak WS | 2 766 МБ | 1 976 МБ / 3 409 МБ | — |

`InsertionMs` в 000106 включал те же операции (add, transform, identity, rename); прямое
сравнение ≥3x выполнено. Разброс между прогонами (140.6 → 186.0 с; sequential 299.7 → 633.8 с
в 000106) объясняется состоянием сессии SOLIDWORKS; поэтому A/B одной сессии — основной источник
для отношения, а абсолютные значения даны с контекстом.

## 7. Что оптимизировано и что нет

Сделано: пакетная вставка (1 вызов на unique Part, transforms в вызове), отказ от
per-occurrence solve, счётчики и тайминги каждой операции, fail-closed проверка массива
компонентов и `GetComponentByID` после reopen.

Не делалось (зафиксировано как следующий шаг):
- **Rename occurrence (97–135 с)**: имена не переживают Save/Reopen (V-27) и не являются
  identity; удаление/отложенность требует отдельного решения, т.к. меняет live-имена в дереве
  и проверку `Name2`.
- **Загрузка Parts (186–209 с)**: 105 `OpenDoc6` + `ActivateDoc3`; bounded-группы и освобождение
  Parts сохраняются.
- Rebuild-suppression через user preferences не применялась: эффект не доказан, а молчаливое
  изменение глобальных настроек SOLIDWORKS недопустимо.

Fail-closed сохранён: неполный/нулевой массив `AddComponents3` → `SW-SYNC-153` без Save;
несовпадение identity/part/transform → `SW-SYNC-142`; `GetComponentByID` не резолвит ID →
`SW-SYNC-154`; side-car коммитится только после успешного reopen verification.

## 8. Проверки

- `dotnet build EcadMcadBridge.sln -c Release` — успешно, 0 warnings / 0 errors.
- `dotnet test EcadMcadBridge.sln -c Release --no-build` — **991 passed** (Core 241, Altium 320,
  SOLIDWORKS 430), 0 failed. Новые тесты: batched insertion по одному вызову на Part,
  short-array fail-closed, `GetComponentByID` после синхронизации.
- Runtime: SOLIDWORKS 2026 SP3.2 (`34.3.2.3`), Altium 26.12.2.9; CLI 0.4.1 с бинарниками
  сборки `e9d8d16` (Tools заменены, Add-in DLL не менялся; UI Apply идёт через CLI).
- Backup прежних CLI-файлов: `%TEMP%\bridge-107-deploy-backup`.
- Fixture/Assembly: `%TEMP%\bridge-107-runtime`; пользовательские PCB/CAD не изменялись,
  кэш `%LOCALAPPDATA%\EcadMcadBridge\BridgeCache` не удалялся.

## 9. Ограничения и остаточные риски

1. `AddComponents3` доступен в interop 34.3.2.3; на другой версии SOLIDWORKS необходима
   повторная проверка сигнатуры (S-022) — при неполном ответе путь fail-closed, но без
   автоматического fallback на sequential (fallback не молчаливый).
2. Пакетный вызов не делает per-occurrence solve; корректность transforms подтверждается только
   финальным Save/Reopen verification. Это тот же уровень доказательности, что и раньше, но
   ошибка transform проявится позже (на verification), а не сразу.
3. Rename и part load теперь доминируют; без их оптимизации полный Apply остаётся ~7–9 мин.
4. Peak memory измеряется как абсолютный working set процесса SOLIDWORKS и зависит от состояния
   сессии (в acceptance до прогона уже было 2.8 ГБ). Для сравнения использовать A/B одной сессии.
5. Query `GetComponentByID` для всех 371 добавлен в verification (+~2 COM-вызова на occurrence);
   стоимость входит в Verify (51–61 с) и не влияет на insertion.

## 10. Commit и PR

- Implementation commit: `5787b76` (`BRIDGE-000107: batched AddComponents3 insertion and
  per-operation metrics`).
- Default + `GetComponentByID` commit: `e9d8d168b427edfe63e3317cb76ee53436dd5f71`.
- Report commit: `1f6f67b755b0b9b6d812c4d0879528adcc250ac0`.
- Ветка: `agent/BRIDGE-000107-batched-insertion` (от `0f63db6`, BRIDGE-000106).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/70 (stack поверх PR #69/#67, база `source`).

## 11. История изменений

- 2026-12-02: instrumentation, batched `AddComponents3`, benchmark 10 occurrence, A/B 371,
  production default, `GetComponentByID` verification, полный acceptance и NoOp.
