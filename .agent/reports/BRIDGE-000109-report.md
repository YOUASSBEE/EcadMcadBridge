---
id: BRIDGE-000109
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-03T03:10:00+03:00
updated: 2026-12-03T03:10:00+03:00
base: source
branch: agent/BRIDGE-000109-reopen-verification-optimization
commit: 144f6242720a0dfb6431c9305408035e5f9644a4
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/72
related: [BRIDGE-000108]
---

# BRIDGE-000109 — Reopen и identity verification

## 1. Итог и состояние зависимостей

- Финальная проверка декомпозирована по фазам с отдельными таймерами и счётчиками COM.
- Устранены дубли: один проход `GetComponents` собирает snapshots, полные пути и карту
  `componentId → Component2`; tracking владения использует уже прочитанные пути; повторный
  `GetID` после `GetComponentByID` заменён сравнением COM-указателя. `GetComponentByID`
  вызывается для всех **371** identity — контракт сохранён.
- Verification-only чтение не запрашивает `Name2` при известной identity, не читает
  `IsSuppressed`, `IsFixed` — только для board occurrence.
- `swOpenDocOptions_LoadLightweight` проверен на 371: `Verified`, но **медленнее**
  (60.9 с против 46.6 с) — production остаётся `Default`.
- Результат: измеренная проверка **77.2 с → 46.6 с** (лучший прогон; −40%), финальный warm-прогон
  56.4 с. Цель 20 с недостижима: только открытие Assembly занимает 24–33 с.
- 371 occurrence: `Verified`, identity 371/371, `GetComponentByID` 371/371, один Save/Reopen,
  NoOp без изменения SHA.

Ветка `agent/BRIDGE-000109-reopen-verification-optimization` от `9d9886f` (BRIDGE-000108,
PR #71). `source` не изменялся, merge не выполнялся, PR #67–#71 открыты.

## 2. Точная декомпозиция Reopen (371 occurrence)

Отдельные таймеры; «COM» — фактические вызовы, посчитанные в точках вызова.

### 2.1 Baseline (instrumentation-only, clean session)

| Фаза | Время | COM-вызовы | Объекты |
|---|---:|---|---:|
| Close Bridge-owned Assembly перед reopen | 4.0 с | `CloseDoc`/`GetDocuments` (cleanup) | 102 Part |
| Open Assembly (`OpenDoc6`, silent) | **27.1 с** | 1 `OpenDoc6` + 1 `GetType` | 371 occ |
| Tracking владения (`GetComponents` + `GetDocuments` + identity capture) | **20.9 с** | `GetComponents` 1, `GetPathName` 371, `IsSuppressed` 371, `GetDocuments` 1 (+4 на документ) | 106 док. |
| `ReadComponents` (GetID, Name2, path, transform, fixed, suppressed) | **16.3 с** | `GetComponents` 1, `GetID` 371, `Name2` 371, `GetPathName` 371, `GetTotalTransform` 371, `IsFixed` 371, `IsSuppressed` 371 | 371 |
| `GetComponentByID` + повторный `GetID` | 4.3 с | `GetComponentByID` 371, `GetID` 371 | 371 |
| `VerifyPersistedState` (side-car mapping, part/transform/fixed) | <1 мс | 0 | 371 |
| Cleanup после verification | 4.6 с | закрытие 102 Part с per-doc snapshot | 102 |
| **Итого** | **77.2 с** | `GetID` 742, `GetComponents` 2, `GetDocuments` 218, `PathReads` 742 | |

### 2.2 Оптимизированный (opt1)

| Фаза | Время | COM-вызовы |
|---|---:|---|
| Close before reopen | 3.5 с | — |
| Open Assembly | **23.7 с** | 1 |
| Tracking владения (по путям из прохода) | **1.4 с** | `GetDocuments` 1 + capture |
| `ReadComponents` (verification-only) | **6.3 с** | `GetComponents` 1, `GetID` 371, `GetPathName` 371, `GetTotalTransform` 371 |
| `GetComponentByID` (same-object proof) | **1.2 с** | 371 |
| State verification | <1 мс | 0 |
| Cleanup после verification | 10.6 с | per-doc snapshots |
| **Итого** | **46.6 с** | `GetID` 371, `GetComponentByID` 371, `GetComponents` 1, `GetDocuments` 218, `PathReads` 371 |

### 2.3 Финальный warm-прогон (final build)

`CloseBefore 2.7 / Open 29.9 / Track 2.2 / Read 16.3 / Lookup 1.8 / State <1 мс /
CloseAfter 3.5`, всего **56.4 с**. Разброс Read/Open между прогонами — состояние сессии
SOLIDWORKS (см. раздел 7), не изменение логики.

## 3. Что именно оптимизировано

1. **Один проход инвентаризации.** `ReadComponents` отдаёт snapshots, `HashSet<string>` полных
   путей и `Dictionary<int, Component2>`; tracking владения использует пути, второй
   `GetComponents` и повторные `GetPathName`/`IsSuppressed` исчезли (20.9 → 1.4 с).
2. **Identity без дублирующего round-trip.** Для каждой identity по-прежнему вызывается
   `GetComponentByID(id)`; возвращённый `Component2` сравнивается с enumerated-компонентом по
   COM-указателю (`Marshal.GetIUnknownForObject`). Второй `GetID` не нужен: доказательство
   «тот же объект» строже сравнения числа. `GetComponentByID` 371/371 сохранён.
3. **Verification-only чтение.** `Name2` читается только когда identity неизвестна; `IsSuppressed`
   не читается; `IsFixed` — только для board occurrence. Planner/preview/change-set используют
   полный режим без изменений.
4. **Lightweight open проверен и отклонён.** В режиме `LoadLightweight` данные доступны и
   verification проходит (`Verified`), но время выше: 60.9 с (Read 20.0 с, open 27.3 с) против
   46.6 с. Режим оставлен как диагностический `--assembly-open lightweight`, production —
   `default`.
5. **Метрики.** `SolidWorksVerificationMetrics` содержит фазы, `Occurrences`, счётчики
   `GetComponentByID`/`GetID`/`GetComponents`/`GetDocuments`/`PathReads`/`TransformReads`;
   `GetDocuments` считается через `SolidWorksDocumentTracker.SnapshotReads`.

## 4. Benchmark (controlled fixture, 10 occurrences, 6 Parts, 4 reuse)

Отдельная Bridge-owned Assembly; `Verified`, identity 10/10, один Save/Reopen.

| Метрика | Значение |
|---|---:|
| Apply | 11.1 с |
| Save | 0.31 с |
| Verification total | 4.54 с |
| — close before / open / track | 0.49 / **3.01** / 0.19 с |
| — read components | 0.31 с |
| — GetComponentByID ×10 | 0.07 с |
| — state verify | <1 мс |
| — close after | 0.48 с |
| COM: GetComponents / GetID / GetComponentByID / Path / Transform | 1 / 10 / 10 / 10 / 10 |
| Repeat Apply | SHA не изменились |

Даже на 10 occurrence открытие Assembly (3.0 с) доминирует — это нижняя граница фазы.

## 5. Полный runtime acceptance (371)

Финальная сборка, production defaults:

```text
status=Verified verified=true conflicts=0
entities=371 identities=371
saves=1 reopens=1
GetComponentByID=371  GetID=371  PathReads=371  TransformReads=371
GetComponents=1
Assembly SHA = 78F1FD8129C747F208152B2D5421A92CE7DB3D49F8A54F4E470C88A0318DCB13
side-car SHA = 2A3F55B5E73BC377A20562DC9F92542C55340D28A6C4CB496A175B0DB9B252F7
```

| Метрика | Значение |
|---|---:|
| Apply / Sync | 167.5 с / 147.1 с |
| Insertion / Save | 60.3 с / 10.6 с |
| Verification | 56.4 с |
| Peak WS (сэмплер, warm-сессия) | 2 505 МБ |

371 occurrence подтверждены повторным перечислением и сверкой side-car.
Все identity восстановлены: `ReadComponents` по карте `component ID → BridgeOccurrenceId`,
`GetComponentByID` для каждой identity, `VerifyPersistedState` по part/transform/fixed.

## 6. Repeat NoOp

Повторный Preview + Apply: `preserve=371`, 0 STEP imports, 105 restores, **68.4 с**
(open 32.9 с). Assembly и side-car SHA **не изменились** (см. выше). `status=Applied` (NoOp) —
существующий контракт.

## 7. Память: чистая и загрязнённая сессия

Оператор подготовил чистую сессию SOLIDWORKS (PID 36444, старт 00:26; до работ — **469 МБ WS /
330 МБ private**, документов не открывалось агентом).

| Точка | WS / private |
|---|---:|
| Чистая сессия (baseline) | 469 / 330 МБ |
| Перед первым Apply (после bootstrap+preview) | 608 / 784 МБ |
| Peak Apply (сэмплер) | **2 146 МБ** |
| После Apply (cleanup завершён) | 925 / 994 МБ |
| opt1: до / peak / после | 978 / 2 367 / 1 085 МБ WS |
| final (warm): до / peak / после | 1 593 / 2 505 / 1 667 МБ WS |

Память **после Save**, **после Reopen** и **после cleanup** отдельными точками не снималась —
это измерение помечено **inconclusive**: для него нужен отдельный прогон с сэмплированием на
границах фаз в чистой сессии. Абсолютные значения warm-сессии (2.5 ГБ peak при 1.6 ГБ baseline)
не сопоставимы с чистой сессией; для сравнения использовать приращение (~0.9 ГБ) и фазовые
тайминги. SOLIDWORKS не перезапускался агентом; пользовательские документы не закрывались.

## 8. Build и тесты

- `dotnet build EcadMcadBridge.sln -c Release` — 0 warnings / 0 errors.
- `dotnet test EcadMcadBridge.sln -c Release --no-build` — **996 passed**
  (Core 241, Altium 320, SOLIDWORKS 435), 0 failed.
- Новые тесты: verification-only чтение не трогает `Name2`/`IsSuppressed`/`IsFixed`;
  `GetComponentByID`, вернувший чужой компонент, приводит к `SW-SYNC-154` без записи side-car;
  метрики verification (371/10 counts) в batch-тесте.
- Runtime: SOLIDWORKS 2026 SP3.2 (interop 34.3.2.3), Altium 26.12.2.9; CLI 0.4.1 (Tools
  заменены, Add-in не менялся); fixtures в `%TEMP%\bridge-109-runtime`; CAD binaries в Git нет.

## 9. Остаточные узкие места и предел цели

| Фаза | Лучший | Warm final |
|---|---:|---:|
| Open Assembly | 23.7 с | 29.9 с |
| ReadComponents (371 × 3 COM) | 6.3 с | 16.3 с |
| Cleanup close (102 Part, 218 `GetDocuments`) | 3.5–10.6 с | 3.5 с |
| GetComponentByID ×371 | 1.2 с | 1.8 с |
| Close before / track / state | 3.5 / 1.4 / <1 мс | 2.7 / 2.2 / <1 мс |

Цель 20 с недостижима на этом контракте: **только открытие 371-component Assembly занимает
23.7–29.9 с**; обязательный reopen (D-037) и `GetComponentByID` 371/371 сохраняются.
Дальнейшее снижение возможно только за счёт:
- сохранения Assembly с lightweight-компонентами (проверенный lightweight-open сам по себе
  медленнее и не доказал выигрыша);
- переписывания cleanup на bulk-close (сейчас 218 `GetDocuments`; риск для fail-closed);
- отказа от обязательного reopen verification — запрещено контрактом.

Измеренный выигрыш: 77.2 → 46.6 с (−40%) при том же наборе обязательных проверок;
на 10 occurrence verification 4.54 с. Все счётчики и фазы доступны в `smoke-result.json`
(`metrics.Sync.Verification`).

## 10. Commit и PR

- Implementation commits:
  - `a8e2d3c8a1f27443add2d9d873aa3b343c2597c2` — инструментация и one-pass verification;
  - `144f6242720a0dfb6431c9305408035e5f9644a4` — режим открытия (`--assembly-open`), тесты,
    документация и отчёт.
- Ветка: `agent/BRIDGE-000109-reopen-verification-optimization` (от `9d9886f`, BRIDGE-000108).
- Report commit: `6e431bf94186aea3d711891a732977353628adf3`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/72 (stack поверх #71/#70/#69/#67, база `source`).
