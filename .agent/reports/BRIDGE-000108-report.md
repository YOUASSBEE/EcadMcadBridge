---
id: BRIDGE-000108
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-03T01:20:00+03:00
updated: 2026-12-03T01:20:00+03:00
base: source
branch: agent/BRIDGE-000108-part-loading-optimization
commit: c31f2c7c0ed4cf23f8d66b850dfb1bf2e5da547d
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/71
related: [BRIDGE-000107]
---

# BRIDGE-000108 — Rename occurrences и загрузка native Parts

## 1. Итог и состояние зависимостей

- Rename occurrences **удалён из production Apply**: live-имена остаются именами native Part;
  identity — только `GetID()`/side-car. `--occurrence-names rename` сохранён как diagnostic.
- Parts больше не открываются явно: `AddComponents3` загружает их сам (`--part-load implicit`).
  Явное `OpenDoc6`/`ActivateDoc3` (186–209 с на 371) из критического пути убрано; baseline
  `--part-load preload` сохранён для сравнения.
- `AddComponents3` вызывается **один раз на bounded-группу** (14 вызовов на 371 вместо 105),
  solid-body проверка — **один раз на unique Part** (105 вместо 371).
- Geometry cache хранит варианты одного artifact для разных `bodyCount`; на прогретом кэше
  **0 STEP imports / 105 cache restores** (1.3 с).
- 371 occurrence, финальный прогон: `Verified`, identity **371/371**, `GetComponentByID`
  **371/371** после reopen, один Save, один Reopen, повторный Apply — NoOp без изменения SHA.
- Полный Apply: **148.7 с** (BRIDGE-000107: 441.0 с), Sync **128.5 с** (401.6 с). Цель 120 с не
  достигнута; остаточные узкие места измерены (раздел 12).

Ветка `agent/BRIDGE-000108-part-loading-optimization` от `930f78e` (BRIDGE-000107, PR #70).
`source` не изменялся, merge не выполнялся, PR #67–#70 открыты.

## 2. Назначение всех Rename-вызовов

| Место | Операция | Назначение | Решение |
|---|---|---|---|
| `RenameGroupComponents` | `component.Name2` (get) → `assembly.FeatureByName` → `Feature.Name` (`BRIDGE-<hash>`) → `Name2` (read-back) | Отображение имени в дереве Assembly на время сессии + self-check; **не** identity (V-27: после Save/Reopen возвращается имя Part) | Убрано из production (`IdentityOnly`), сохранено в diagnostic-режиме |
| `VerifyAppliedGroup` | `component.Name2` (get) | Проверка только что присвоенного live-имени (самопроверка переименования, не identity) | При `IdentityOnly` не читается; identity/part/transform проверяются как раньше |
| `ReadComponents` | `component.Name2` (get) | Display-name fallback и диагностика для компонентов без известной identity (пользовательские) | Оставлено без изменений |
| Bootstrap/placed assembly (`SolidWorksPlacedAssemblyService`) | `Feature.Name` | Первичная сборка/board occurrence (отдельный сценарий, не repeat Apply) | Не изменялось |

Designator инженеру показывает UI из пакета/side-car (`ComponentId + BodyOrdinal`), а не из
live-имени SOLIDWORKS. Отсутствие Rename проверено на Preview, Apply, повторном Apply,
диагностике, side-car, Save/Reopen; `ReplaceGeometry` использует identity, не имя.

## 3. Baseline и новые измерения (371 occurrence)

| Метрика | 000107 (batched, preload+rename) | 000108 first (implicit+identity) | 000108 final |
|---|---:|---:|---:|
| Apply | 441.0 с | 250.9 с | **148.7 с** |
| Sync | 401.6 с | 203.7 с | **128.5 с** |
| Insertion phase | 140.6 с | 119.3 с | **68.3 с** |
| — batch insert | 38.4 с | 72.7 с (implicit load) | 46.6 с |
| — identity (`GetID`) | 1.3 с | 5.0 с | 14.8 с |
| — rename | 97.0 с | 0 | **0** |
| — ownership tracking | — | 36.9 с | 0.5 с |
| Part loading (explicit) | 185.7 с | 0 | **0** |
| Save | 10.3 с | 4.4 с | 14.1 с |
| Reopen + verification | 51.5 с | 74.9 с | 39.0 с |
| STEP imports / restores | 4 / 101 | 3 / 102 | **0 / 105** |
| Import time | 34.7 с | 36.3 с | 1.3 с |
| Peak WS (сэмплер) | 1 976 МБ | 2 275 МБ | 6 118 МБ* |
| Repeat Apply | 43.7–51.3 с | 87.5 с (с 3 imports) | **50.2 с** |

\* абсолютный working set загрязнён накопленными в сессии документами (см. раздел 7);
сравнение Apply/Sync/фаз — по таймингам, не по абсолютной памяти.

Сравнение final/000107: Apply **2.96x**, Sync **3.13x**, Insertion phase **2.06x**,
Rename устранён (97 с → 0), явная загрузка Parts устранена (185.7 с → 0,
загрузка вошла в batch: 38.4 → 46.6 с).

## 4. Benchmark 10 occurrences (6 Parts, 4 reuse, разные transforms)

Каждый вариант — отдельная Bridge-owned Assembly; все `Verified`, identity 10/10,
один Save/Reopen. `Apply` включает импорт, поэтому сравнение — по `Sync` и фазам.

| Вариант | Rename | Part load | Apply | Sync | Insertion | batch | identity | rename | partOpen | verify | save | open calls |
|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Baseline | да | preload | 42.0 с | 18.5 с | 1.65 с | 0.70 с | 0.04 с | 0.78 с | 9.88 с | 3.85 с | 0.33 с | 6 |
| A | нет | preload | 19.5 с | 18.0 с | 0.89 с | 0.73 с | 0.03 с | 0 | 10.00 с | 3.82 с | 0.33 с | 6 |
| B | да | implicit | 9.5 с | 8.0 с | 1.87 с | 0.94 с | 0.01 с | 0.71 с | 0 | 3.55 с | 0.40 с | 0 |
| C | нет | implicit | **8.5 с** | **7.0 с** | 1.07 с | 0.87 с | 0.01 с | **0** | **0** | 3.42 с | 0.40 с | **0** |

Вывод: Rename стоит ~0.7 с на 10 occurrence (масштабируется до 97–135 с на 371), preload —
~9.9 с на 6 Parts (≈1.65 с/Part), implicit убирает это полностью. Выбран вариант **C**.
На финальном коде (per-group batch + cache fix) 10-occurrence Apply — 12.3 с при 0 imports
(sync ~10–12 с в загрязнённой сессии); batch calls = 1 на группу.

## 5. Оптимизация загрузки native Parts

Почему было 186–209 с: 105 × `ISldWorks.OpenDoc6` (≈1.5–1.9 с на Part) плюс 14 ×
`ActivateDoc3` (активация Assembly с rebuild-on-activation). Файловые проверки, manifest,
SHA и копирование cache entry вместе занимали <1 с на Part; доминировали COM open/activate.

Что сделано:

1. `Implicit`: Parts не открываются заранее; документированный `AddComponents3` загружает их
   при вставке. `PartLoadMs=0`, `OpenCalls=0`, `ActivateCalls=0`.
2. Один `GetDocuments`-snapshot владения **после всех групп** (0.5–3.2 с) вместо 14 snapshots
   (36.9 с); `CloseDoc` группы сохранён, cleanup закрывает только Bridge-owned.
3. Пакет на bounded-группу (14 вызовов): трансформации и имена Parts в одном массиве.
4. Body-check один раз на unique Part (105 вместо 371 `GetModelDoc2`+`GetBodies2`).
5. Cache: entries для одного artifact+`bodyCount` теперь сосуществуют (разные пакеты используют
   один Part с разным числом body references). Это устранило thrash: на прогретом кэше
   0 imports. Integrity (STEP/native SHA, bodyCount) и conservative miss сохранены; для новых
   или изменённых артефактов геометрическая валидация при импорте не отменялась.
6. Проверка существования native-файла осталась (filesystem, без COM) — `SW-SYNC-123`.

## 6. COM-вызовы и Open/Close (371)

| Операция | 000107 | 000108 final |
|---|---:|---:|
| `OpenDoc6` Parts | 105 | 0 |
| `ActivateDoc3` | 14 | 0 |
| `CloseDoc` Parts | 105 | 105 |
| `AddComponents3` | 105 | **14** |
| `GetID` | 371 | 371 |
| `GetComponentByID` после reopen | 371 | 371 |
| `GetModelDoc2`+`GetBodies2` (body check) | 371 | **105** |
| Rename COM (`FeatureByName`/`Feature.Name`/`Name2`) | 371×~3 | **0** |

## 7. Peak memory

`peakSolidWorksWorkingSetMb` — абсолютный working set процесса SOLIDWORKS. В этой сессии
SOLIDWORKS накопил документы от серии fixture-прогонов (включая промежуточный неудачный
fixture, чьи Bridge-owned Assembly/Parts остались открытыми), поэтому абсолютные 6.1 ГБ
не сопоставимы с 1.98 ГБ BRIDGE-000107. По фазовым таймингам и числу открытых документов
(102 tracked Parts на конец Apply) рост памяти ожидаем: implicit-вставка держит Part-документы
до cleanup. Для чистой оценки памяти нужен перезапуск SOLIDWORKS (оператором) и один прогон.

## 8. Полный runtime acceptance (371)

Финальный код (`c31f2c7`), production defaults (`Batched`, `IdentityOnly`, `Implicit`),
свежая Bridge-owned Assembly, пакет `b92b4a3a-abc9-471d-b118-b37022dfa194`.

```text
status=Verified verified=true conflicts=0
entities=371 identities=371
saves=1 reopens=1
imports=0 restores=105
AddComponents3 calls=14   body checks=105   rename=0
Assembly SHA = DB1DA4B58D0654DB28C4A8EC2D55D7E4F1EB1B28843F3D936A8B2D9ED5C0E26D
side-car SHA = C4BEE1ECE75909170D81C40E381276F15E73D4C7F875DC1D3DF9DB14C999B97A
```

| Метрика | Значение |
|---|---:|
| Apply / Sync | 148.7 с / 128.5 с |
| Open / insertion / save / verify | 2.2 / 68.3 / 14.1 / 39.0 с |
| preparation / import | 8.3 / 1.3 с |
| batch insert (14 calls) | 46.6 с |
| identity (371 × `GetID`) | 14.8 с |
| ownership tracking | 0.5 с |
| Tracked documents на конец Apply | 102 |

## 9. Save/Reopen и identity

- Ровно один `Save3` и один `OpenDoc6` после всех групп; промежуточных сохранений нет.
- `GetID()` читается сразу после вставки; после reopen:
  - `ReadComponents` по identity-map (component ID) — part/transform/fixed проверены
    (`SW-SYNC-142`);
  - `VerifyComponentIdLookup` — `GetComponentByID(id)` для всех 371 (`SW-SYNC-154`);
  - identity 371/371, 266 reused occurrences — 105 unique Parts.
- Геометрия: body check 105/105 unique Parts, transforms совпали; geometry/transform contracts
  не менялись. Пользовательские документы не затрагивались.

## 10. Repeat NoOp и SHA

Повторный Preview + Apply на той же Assembly: `preserve=371`, 0 STEP imports, 105 restores,
**50.2 с** (000107: 43.7–51.3 с), open 29.4 с. Assembly и side-car SHA **не изменились**
(см. раздел 8). `status=Applied` (NoOp) — существующий контракт «no mutation → no new state».

## 11. Build и тесты

- `dotnet build EcadMcadBridge.sln -c Release` — 0 warnings / 0 errors.
- `dotnet test EcadMcadBridge.sln -c Release --no-build` — **994 passed**:
  Core 241, Altium 320, SOLIDWORKS 433, 0 failed.
- Новые тесты: отсутствие Rename (`IdentityOnly`), implicit loading без Open/Activate,
  один `AddComponents3` на группу, один body-check на unique Part, cache variants по
  `bodyCount`, short-array fail-closed, `GetComponentByID` после синхронизации.
  Существующие тесты cache miss/hit, повреждённого manifest, SHA mismatch, cleanup и
  сохранения пользовательского документа продолжают проходить.
- Runtime: SOLIDWORKS 2026 SP3.2 (interop 34.3.2.3), Altium 26.12.2.9; CLI 0.4.1 из сборки
  `c31f2c7` (Tools заменены, Add-in DLL не менялся); backup `%TEMP%\bridge-108-deploy-backup`.
  Fixtures: `%TEMP%\bridge-108-runtime`; CAD binaries в Git не добавлялись.

## 12. Остаточные узкие места (цель 120 с не достигнута)

Лучший финальный прогон — 148.7 с (на 24% выше цели). Состав:

| Фаза | Время | Доля |
|---|---:|---:|
| `AddComponents3` (14 вызовов, implicit загрузка 105 Parts) | 46.6 с | 36% |
| Reopen + verification (371 identity, 105 body, GetComponentByID) | 39.0 с | 30% |
| Identity `GetID` | 14.8 с | 11% |
| Save (один, обязательный) | 14.1 с | 11% |
| Preparation (STEP/geometry graph) | 8.3 с | 6% |
| Import (cache restores) | 1.3 с | 1% |
| Open + tracking + прочее | ~8 с | 6% |

Что ограничивает дальнейшее сокращение без нарушения контрактов:
- bounded-группы (8 Parts) и per-group пакет выбраны из-за RPC-устойчивости (D-034);
  один вызов на все 371 occurrence потребовал бы загрузить все Parts сразу и вернул бы риск
  0x800706BA, который уже наблюдался при 105 preload.
- Reopen verification обязателен (D-037); сам reopen 371-component Assembly с загруженными
  Parts — доминирующая часть 39 с; отключение проверки недопустимо.
- `GetID` на occurrence и один Save — контракт identity/Save.
- Подготовка геометрии (8.3 с) может быть распараллелена сильнее, но это даёт единицы секунд.

Реалистичный предел на текущем контракте — ~130–160 с; для 120 с нужен либо отказ от
bounded-групп при доказанной RPC-устойчивости, либо сокращение обязательного reopen verification,
либо более быстрый способ загрузки Parts (документированный batch-open API не найден).

Наблюдение по вариативности: Verify в разных прогонах 39–96 с, NoOp 43–88 с (в одном прогоне
87.5 с из-за 3 cache miss и загрязнённой сессии). Основной A/B и финальный acceptance выполнены
в сопоставимых условиях; для точных сравнений использовать фазовые тайминги.

## 13. Commit и PR

- Implementation commit: `c31f2c7c0ed4cf23f8d66b850dfb1bf2e5da547d`.
- Report commit: `d8d4ee2929fa14d09df07048d56831d94aafc636`.
- Ветка: `agent/BRIDGE-000108-part-loading-optimization` (от `930f78e`, BRIDGE-000107).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/71 (stack поверх #70/#69/#67, база `source`).
