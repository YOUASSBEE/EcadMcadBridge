---
id: BRIDGE-000104
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-02T20:45:00+03:00
updated: 2026-12-02T20:45:00+03:00
base: source
branch: agent/BRIDGE-000104-geometry-cache
commit: 1aa21f3526d93ed2a8dd7e860c8df96fc142853c
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/67
related: [BRIDGE-000103, BRIDGE-000102, BRIDGE-000099]
---

# BRIDGE-000104 — Persistent Geometry Cache and Resource-Bounded Assembly Build

## 1. Итог

**Статус: `blocked`. Passed = false.**

Реализован постоянный Bridge-owned geometry cache, native Part reuse и отказ от повторного
export/import неизменённой платы на уровне кода и unit/integration tests. Полная runtime
приёмка не выполнена: SOLIDWORKS и Altium после предыдущего зависания были завершены
оператором, новых процессов не запускалось. Последний полный Apply (BRIDGE-000103) был
подтверждён на 371 occurrence, но cache в нём ещё не участвовал; повторная сборка с cache
на реальном 105-asset пакете не проверялась.

| Критерий §13 | Результат |
|---|---|
| STEP export только при cache miss | пакет переиспользуется по `ContentFingerprint`; нового export при неизменённой PCB нет |
| Валидный STEP повторно используется | cache lookup + SHA/fingerprint проверки (unit) |
| Валидный native Part повторно используется | cache restore без STEP import (unit + код Apply) |
| Все Parts не открываются одновременно | per-asset import (BRIDGE-000103) + cache restore без открытия документов |
| Один Part для нескольких occurrences | cache key по asset/fingerprint, не по component; unit test |
| Cache validation ловит изменённую геометрию | да (unit) |
| Interrupted build recovery | cache miss, no deletion, atomic manifest; unit |
| Repeat Sync NoOp | runtime не проверен |
| Peak memory/document telemetry | runtime не проверен (нет безопасного процесса) |
| Build 0 warnings/errors | да |
| Все тесты | 987 passed |
| PCB/пользовательские CAD не изменены | да |

## 2. Dependency graph

| PR | Head |
|---|---|
| #59 identity | `d655858acb2a29876e76f9e94440ee630348eb62` |
| #60 BRIDGE-000097 | `f3abb1622378342e407abac03e7ddcafac826cd2` |
| #61 BRIDGE-000098 | `639ef37e86743304a782feeff4fef0871e01b43a` |
| #62 BRIDGE-000099 | `932708e16c776a2f5453f3d94438e2e4b1b881f6` |
| #63 BRIDGE-000100 | `9e84171cb2ea1da50c1ede0bd6e583da468a47d7` |
| #64 BRIDGE-000101 | `af75821f918ab00a7524fa56fe905ed4f2d4756f` |
| #65 BRIDGE-000102 | `126cb4971ac6e97f5e74b01e5a55f9c19f5e85de` |
| #66 BRIDGE-000103 | `f9ab1bb43d361b7c21b2ca17dee4e908bbc3b544` |

Ветка создана от `f9ab1bb`; `source` `0549a80` не изменялся; PR #59–#66 не мержились.

## 3. Cache architecture

Корень по умолчанию:

```text
%LOCALAPPDATA%\EcadMcadBridge\BridgeCache\
    Step\<source-name>.step
    Parts\<source-name>.sldprt
    Manifest\geometry-cache.json
```

- `GeometryCache` (`src/EcadMcadBridge.SolidWorks/Importing/GeometryCache.cs`) — единственный
  writer manifest, с process-local lock и atomic replace.
- STEP и native Part сохраняются один раз после успешного импорта/Save-Reopen.
- Оригинальное имя сохраняется; при конфликте имени с другим SHA создаётся
  `<stem>-<sha12>.<ext>`; существующий валидный файл не перезаписывается.
- Cache hit не удаляет и не перезаписывает подозрительные artifacts; только cache miss.

### Manifest schema 1

```json
{
  "schemaVersion": 1,
  "entries": [
    {
      "schemaVersion": 1,
      "bridgeComponentId": "...",
      "sourceArtifactId": "assets/3d/<sha>.step",
      "sourceGeometryFingerprint": "<sha256>",
      "stepRelativePath": "Step/<name>.step",
      "stepSha256": "<sha256>",
      "nativePartRelativePath": "Parts/<name>.sldprt",
      "nativePartSha256": "<sha256>",
      "bodyCount": 1,
      "importStatus": "Verified",
      "validationStatus": "Valid",
      "createdAtUtc": "...",
      "lastValidatedAtUtc": "..."
    }
  ]
}
```

`sourceGeometryFingerprint` — SHA-256 исходного STEP artifact (консервативно). Это не
случайный export metadata; при неизменённой PCB UI переиспользует package, поэтому asset
bytes и fingerprint стабильны. Если package пересоздан с другими STEP bytes, cache
считается miss (консервативно), а не подменяется догадкой.

### Cache hit validation

Проверяются: schema 1; `importStatus=Verified`; `validationStatus=Valid`;
`sourceArtifactId` и fingerprint; наличие STEP и native Part; SHA-256 обоих файлов;
`bodyCount` = текущему числу body references. Любая ошибка → cache miss с diagnostics
`SW-CACHE-MISS`; файлы не удаляются.

## 4. Native Part reuse и bounded lifecycle

`BridgeSyncApplyService.ImportMissingNativeParts` (BRIDGE-000103 уже перевёл импорт на
один asset за вызов) теперь:

1. Проверяет cache по asset path/fingerprint.
2. Cache hit: копирует native Part в рабочий native path, **не вызывает**
   `SolidWorksImportService` и не открывает STEP.
3. Cache miss: импортирует один STEP, проверяет Save/Reopen, затем пишет cache entry.
4. Cache write failure — warning `SW-CACHE-WRITE`, операция не маскируется.
5. Каждый asset обрабатывается отдельно; все документы не удерживаются.

STEP export для неизменённой PCB не выполняется: `BridgeBoardSnapshot.ContentFingerprint`
считается из live Altium snapshot; если он совпадает с последней revision, presenter
читает существующий package. Это устраняет повторный 105-asset export и различие
STEP metadata. Для изменённой/новой платы выполняется обычный export.

## 5. Tests

- Новый `GeometryCacheTests` (8):
  - store → restore native Part без import;
  - corrupt STEP → miss, файл не удалён;
  - changed source geometry → miss;
  - filename collision → разные versioned paths;
  - invalid manifest → не перезаписывается;
  - missing native Part → miss;
  - unsupported schema → miss;
  - один geometry asset для нескольких component IDs.
- Altium: `Import_UnchangedBoard_ReusesTheRevisionPackage`,
  `Import_UnchangedBoard_SkipsTheNextExport`, active assembly precedence, CLI discovery.
- Existing 978 tests + новые = **987 passed**.

## 6. Build

`dotnet build EcadMcadBridge.sln -c Release` — **0 warnings, 0 errors**.

`dotnet test EcadMcadBridge.sln -c Release --no-build` — **987 passed**
(Core 241, SOLIDWORKS 426, Altium 320).

## 7. Runtime status / blocker

- Текущие процессы: **Altium X2 и SOLIDWORKS отсутствуют**; предыдущий SLDWORKS PID 30164
  завис на ~12 ГБ при 95/105 и был завершён оператором. Новый экземпляр не запускался.
- Поэтому cache hit/miss, native Part reuse, document lifecycle, peak memory и Repeat NoOp
  на реальном 105-asset package не измерялись.
- BRIDGE-000103 ранее подтвердил UI Apply 371 occurrences (`Verified`, 371 identity,
  Save/Reopen 371). Это не заменяет cache runtime acceptance.
- Для runtime нужен чистый SOLIDWORKS/Altium, затем:
  1. первый Apply на пустой Bridge-owned Assembly (наполнение cache);
  2. повторный UI import неизменённой PCB (package reuse + cache hit);
  3. зафиксировать cache hits/misses, число STEP imports, открытые документы, peak memory,
     SHA Assembly/sidecar, Repeat NoOp.

## 8. Ограничения

1. `GeometryCache` валидирует native Part по SHA/bodyCount из manifest; живая проверка
   `GetBodies2` при cache hit не выполняется, чтобы не открывать документы. Это осознанный
   компромисс; при сомнении cache miss.
2. Add-in exporter напрямую не читает Step cache: неизменённая плата переиспользует весь
   package; изменённая плата экспортирует новый package. STEP cache заполняется при Apply.
3. Manifest cache хранится в LocalAppData и не коммитится.
4. Bottom, D-024/D-026/D-035, identity contract и `IsFullInventory` не менялись.

## 9. Git

- Base: `f9ab1bb43d361b7c21b2ca17dee4e908bbc3b544`.
- Branch: `agent/BRIDGE-000104-geometry-cache`.
- Implementation SHA: `1aa21f3526d93ed2a8dd7e860c8df96fc142853c`.
- Report SHA: `e7c7996d6d9df3e2876a9bc3389d2cef07f1845b`.
- Link SHA: коммит, добавляющий PR-ссылку (HEAD ветки).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/67 → `source`. Не смержен, `source` не изменялся.
