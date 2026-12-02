---
id: BRIDGE-000106
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-02T22:40:00+03:00
updated: 2026-12-02T22:40:00+03:00
base: source
branch: agent/BRIDGE-000106-high-performance-assembly
commit: ff6a2154a7614b46c2cf85c52c1cd26f7eebefa0
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/69
related: [BRIDGE-000104, BRIDGE-000105]
---

# BRIDGE-000106 — Высокопроизводительная сборка SOLIDWORKS

## 1. Итог

**Сделано.**

1. Убран промежуточный `Save3` + полное закрытие/повторное открытие Assembly после каждой
   bounded-группы Parts. Теперь: вставка occurrences группами по 8 unique Parts, освобождение
   только Part-документов группы, **один** финальный `Save3`, **один** reopen и прежняя строгая
   fail-closed проверка (`SW-SYNC-142`).
2. Добавлены phase timings и счётчики (`SolidWorksSyncMetrics`, `BridgeSyncApplyMetrics`):
   unique STEP/Part, occurrences, part reuse, STEP imports, cache restores/misses, Part
   open/close, saves, reopens, rebuilds, preparation/import/sync/total, peak working set
   процесса SOLIDWORKS (снимает CLI).
3. Метрики попадают в `smoke-result.json` (`metrics`, `applyElapsedMs`,
   `peakSolidWorksWorkingSetMb`) и печатаются строкой `metrics|...`.
4. Новые тесты: 10 occurrences / 10 unique Parts → 2 группы → **один** `Save3`; 10 occurrences /
   2 Parts → 2 Part open/close и 8 reused occurrences.
5. D-037 (Proposed) и `ARCHITECTURE.md` §bounded loading обновлены.

**Не сделано / вне scope.** Production Bottom, Native/External placement, reverse sync,
установка Add-in в работающий Altium, ускорение самих COM-вызовов вставки (они теперь
доминируют по времени), UI-отображение метрик.

**Runtime подтверждён на двух контролируемых fixture и на полном наборе 371 occurrence:**
`Verified`, identity 371/371, **одно** сохранение и одно переоткрытие Assembly; повторный
Apply — cache hits, 0 STEP imports, SHA Assembly и side-car не изменились.

## 2. Изменённые файлы

| Файл | Изменение |
|---|---|
| `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs` | один финальный Save/Reopen; `ReleasePartDocuments` вместо Save/Reopen группы; удалены `SaveAndReopenGroup`/`SaveAssemblyGroup`; `SolidWorksSyncMetrics` и замеры фаз |
| `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncApplyService.cs` | `BridgeSyncApplyMetrics`; счётчики import/cache; тайминги preparation/import/sync/total |
| `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs` | вывод метрик в JSON и консоль; сэмплер peak working set SOLIDWORKS |
| `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblySyncExecutionTests.cs` | тесты multi-group (один Save) и shared-part reuse |
| `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblySyncServiceTests.cs` | `WritePackage` с уникальными байтами STEP на asset key и опциональным числом shared assets |
| `.agent/DECISIONS.md` | D-037 |
| `.agent/ARCHITECTURE.md` | §6 bounded loading: один финальный Save/Reopen, метрики |

## 3. Принятые решения

- **Один финальный Save/Reopen (D-037).** Bounded-группы сохранены (защита от RPC/памяти,
  D-034), но сохраняется только Assembly после всех групп. Identity не меняется: component ID
  читаются при вставке, после единственного reopen проверяются те же ID/part/transform
  (`SW-SYNC-142`), иначе `verification_failed` и side-car не коммитится.
- **Освобождение Parts по группам.** `ISldWorks.CloseDoc` для Part-документов группы сразу
  после вставки и проверки её occurrences; Assembly остаётся открытой. Это ограничивает число
  одновременно загруженных Parts без промежуточных записей.
- **Без явного Rebuild.** `Save3` фиксирует вставленное состояние; `Rebuilds=0` в метриках.
  Если поведение SOLIDWORKS потребует rebuild — это отдельное решение, не молчаливое изменение.
- **Метрики — часть результата, не лог.** Они пригодны для приёмки и сравнения прогонов.
- **Кэш остаётся консервативным.** 4 из 105 cached assets не прошли валидацию и были
  импортированы повторно (`StepImports=4`, `CacheMisses=4`); это разрешённый cache miss, не
  ошибка. Кэш не удалялся.

## 4. Неподтверждённые вопросы и риски

1. **Lightweight-поведение закрытых Parts.** Новый поток закрывает Part-документы до финального
   `Save3`. На SW 2026 SP3.2 это подтверждено на 10 и 371 occurrence (fail-closed verification
   прошла). На другой версии SW возможен отказ — тогда `verification_failed` (безопасно), но
   автоматического fallback на per-group save нет.
2. **Пиковая память 2.77 ГБ на 371 occurrence.** Это существенно ниже прежнего стопора импорта
   (~12 ГБ у stalled apply BRIDGE-000103 при 95/105 STEP), но не «мало». Основной остаток —
   загруженные Part-документы и графика сборки.
3. **Доминируют вставка и загрузка Parts, не save.** Sync 928 с: insertion 634 с, part load
   220 с, save 4.5 с, verify 49.7 с. Следующий шаг производительности — стоимость COM-вызовов на
   occurrence, а не сохранение.
4. **Add-in DLL в работающем Altium не заменялся.** UI Apply вызывает CLI out-of-process
   (D-028/D-036), поэтому новый код применяется и из UI; заменены только файлы CLI. Для
   обновления самого Add-in нужен перезапуск Altium оператором.
5. **NoOp остаётся `Applied` (verified=false)** — существующий контракт «no mutation → no new
   confirmed state»; это не регрессия.
6. **4 cache miss** требуют отдельного анализа причин (fingerprint/валидация), если оператор
   хочет 100 % cache hit на неизменной плате.

## 5. Проверки

### 5.1 Сборка и тесты

- `dotnet build EcadMcadBridge.sln -c Release` — успешно, **0 warnings / 0 errors**.
- `dotnet test EcadMcadBridge.sln -c Release --no-build`:
  - Core — 241 passed;
  - Altium — 320 passed;
  - SOLIDWORKS — 428 passed (включая 2 новых теста);
  - итого **989 passed, 0 failed**.

### 5.2 Среда runtime

| Компонент | Значение |
|---|---|
| Altium Designer | 26.12.2.9, PID 33864, Add-in не заменялся |
| SOLIDWORKS | 2026 SP3.2, interop 34.3.2, PID 27932 |
| CLI | `productVersion=0.4.1`, файлы из сборки `ff6a215` (Tools: `EcadMcadBridge.SolidWorks.dll`, `EcadMcadBridge.SolidWorks.Smoke.dll/.exe`) |
| Backup прежних CLI-файлов | `%TEMP%\bridge-106-deploy-backup` |
| Geometry cache | `%LOCALAPPDATA%\EcadMcadBridge\BridgeCache`, не удалялся |

Пользовательские PCB/CAD не изменялись; использовались только Bridge-owned fixture assembly в
`%TEMP%`.

### 5.3 Fixture A — 10 occurrences, 6 unique Parts, 4 reused

Пакет `13568fef-99dc-4826-a56f-34b04f45fc40` (11 компонентов, 10 поддерживаемых Top occurrences;
U1 с `native` representation исключён preview по D-021/D-032; C40 — синтетический клон C37).
Assembly `%TEMP%\bridge-106-runtime\asm10\BRIDGE-000106-fixture10.SLDASM`, bootstrap
`confirmedSyncId=a9dc912d-...`, preview `c2aee8d6-...`, execution `1d581cf7-...`.

Первый Apply: `status=Verified`, `conflicts=0`, `entities=10`, `identities=10`.

| Метрика | Значение |
|---|---|
| occurrences / unique assets / unique Parts | 10 / 6 / 6 |
| part groups / opens / closes / reused | 1 / 6 / 6 / 4 |
| assembly saves / reopens / rebuilds | **1 / 1 / 0** |
| STEP imports / cache restores / misses | 6 / 0 / 6 |
| preparation / import / sync | 256 ms / 44 785 ms / 19 412 ms |
| open / part load / insertion / save / verify | 1 829 / 9 876 / 2 792 / **310** / 3 749 ms |
| total apply / peak SOLIDWORKS WS | 65 517 ms (wall 68.2 s) / 859 MB |
| Assembly SHA / side-car SHA | `F981DACD…5E770` / `B37EDE81…97859` |

Повторный Preview + Apply: `preserve=10`, `StepImports=0`, `CacheRestores=6`, import 165 ms,
total 5 241 ms, `status=Applied` (NoOp), **Assembly и side-car SHA не изменились**.

### 5.4 Полный набор — 371 occurrence, 105 unique Parts, 266 reused

Пакет `b92b4a3a-abc9-471d-b118-b37022dfa194`, Assembly
`%TEMP%\bridge-106-runtime\asm371\BRIDGE-000106-371.SLDASM`, preview `15cf7e7e-...`
(`add=371`, `conflict=0`), execution `3219f33d-...`.

Первый Apply: `status=Verified`, `conflicts=0`, `entities=371`, `identities=371`.

| Метрика | Значение |
|---|---|
| occurrences / unique assets / unique Parts | 371 / 105 / 105 |
| part groups / opens / closes / reused | **14** / 105 / 105 / 266 |
| assembly saves / reopens / rebuilds | **1 / 1 / 0** |
| STEP imports / cache restores / misses | 4 / 101 / 4 |
| preparation / import / sync | 8 421 ms / 34 677 ms / 928 376 ms |
| open / part load / insertion / save / verify | 2 088 / 219 905 / 633 820 / **4 538** / 49 723 ms |
| total apply / peak SOLIDWORKS WS | 980 965 ms (16 мин 21 с; wall 991.6 s) / **2 766 MB** |
| Assembly SHA / side-car SHA | `3EAC8451…3FF9AA` / `D65B417C…F7F45354` |

Повторный Preview + Apply: `preserve=371`, `StepImports=0`, `CacheRestores=105`, total 43 721 ms,
`status=Applied` (NoOp), **Assembly и side-car SHA не изменились**.

Сравнение с прежним поведением (BRIDGE-000094/000096/000103): 14 групп ⇒ 14 промежуточных
`Save3` + 14 полных закрытий/переоткрытий Assembly; повторный прогон 000103 остановился на
95/105 STEP-импортов при ~12 047 МБ и `Responding=False` (это фаза импорта, не save). Новый
прогон: 4 STEP-импорта (остальное — cache), 1 save (4.5 с), 1 reopen (49.7 с), peak 2.77 ГБ.

### 5.5 Как воспроизвести

```text
CLI --version                                  # productVersion=0.4.1
CLI --bootstrap <new>.SLDASM --template gost-assy.asmdot --output <dir>
CLI --sync-preview <new>.SLDASM --package <pkg> --output <dir>
CLI --sync-apply <new>.SLDASM --preview <preview>\smoke-result.json --output <dir>
# повтор: снова --sync-preview и --sync-apply; проверить metrics/StepImports=0 и SHA
```

Fixture A строится локальным скриптом из fixture-пакета BRIDGE-000019 (trim до 10 Top-компонентов
+ клон C40); скрипт и данные лежат только в `%TEMP%`, в Git не добавлялись.

## 6. Commit и PR

- Implementation commit: `ff6a2154a7614b46c2cf85c52c1cd26f7eebefa0`
  (`BRIDGE-000106: batch occurrence insertion and save the assembly once`).
- Report commit: `a635c9ee218b6807d33dc5784af013f537da020a`.
- Ветка: `agent/BRIDGE-000106-high-performance-assembly` от `ce91f11` (BRIDGE-000104, PR #67).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/69 (база `source`, stack поверх PR #67).

## 7. История изменений

- 2026-12-02: реализация, unit-тесты, runtime fixture A (10 occurrences) и полный 371 occurrence;
  отчёт.
