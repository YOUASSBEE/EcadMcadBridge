---
id: BRIDGE-000083
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T10:30:00+03:00
updated: 2026-12-01T10:30:00+03:00
base: agent/BRIDGE-000082-runtime-validation
branch: agent/BRIDGE-000083-multi-component-assembly
commit: 641bf00
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/47
related: [BRIDGE-000083, BRIDGE-000082, BRIDGE-000081]
---

## 1. Итог

Реализован сквозной сервис многокомпонентной синхронизации `BridgeMultiComponentAssemblyService`:
несколько prepared STEP artifacts → несколько SOLIDWORKS Parts (через BRIDGE-000081) → одна Assembly
с последовательным добавлением экземпляров → проверка identity/состава/геометрии → Save/Reopen →
повторная проверка. Повторный запуск с ожидаемым составом даёт `NoOp` без мутаций; дубликаты identity
и экземпляров блокируются.

Автоматические E2E-тесты проходят через production orchestration с fake CAD boundary. Реальный
SOLIDWORKS Assembly runtime smoke в рамках задачи **не запускался** (требуется отдельное разрешение
оператора); процедура подготовлена в §9.

## 2. Base / commits / PR

- Base SHA: `4731ca1` (BRIDGE-000082 report commit; dependency stack PR #33–46).
- Implementation commit: `641bf00` (`BRIDGE-000083: add multi-component assembly synchronization`).
- Report commit: pending (этот коммит).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/47 (открыт, base `source`, без merge).

## 3. Изменённые файлы

- `.agent/ARCHITECTURE.md`
- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000083-report.md`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeMultiComponentAssemblyService.cs` (новый)
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeMultiComponentAssemblyTests.cs` (новый, 10 тестов)
- `tests/EcadMcadBridge.SolidWorks.Tests/StepTestFixtures.cs` (третий fixture)

## 4. Identity model

`Altium ComponentId + BodyOrdinal → prepared artifact id (SHA-256 content) → deterministic Bridge
occurrence name (hash of ComponentId+BodyOrdinal) → SOLIDWORKS component instance (part path)`.
Имя файла не является identity: два компонента с одинаковыми именами не объединяются; дубликат
логической identity блокируется до CAD. Checksum/Pattern/UniqueID как identity не используются.

## 5. Реализованный workflow

1. Проверка уникальности `ComponentId`+`BodyOrdinal` и наличия prepared artifact.
2. Импорт Part каждого компонента через `BridgeStepPartImportService` (preflight SHA/provenance/units,
   `LoadFile4`, geometry verification, `SaveAs3`, reopen).
3. Создание Assembly (`NewDocument`) и последовательное добавление (`AddComponent5`).
4. Проверка состава (`GetComponents`), occurrence identity, body count и bounding box каждого
   экземпляра через `GetModelDoc2`→`GetBodies2`/`GetBodyBox`.
5. `SaveAs3` → закрытие → `OpenDoc6` → повторная проверка состава и геометрии.
6. Статусы: `Verified`, `NoOp`, `ImportedUnverified`, `GeometryMismatch`, `IdentityMismatch`,
   `ImportFailed`, `Blocked`.

Возвращённый `AddComponent5` объект не считается доказательством: состав проверяется через
`GetComponents` (важно: fakes не могут вернуть COM-co-class, а real API-результат не является
доказательством корректного экземпляра).

## 6. Результаты E2E-тестов (fake CAD boundary)

Добавлены 10 тестов:
- три компонента добавляются в одну Assembly, статус `Verified`, 3 экземпляра, Save/Reopen;
- дубликат логической identity → `IdentityMismatch`, мутаций нет;
- недоступный prepared artifact → `Blocked`;
- разные компоненты с одинаковыми именами не объединяются (3 уникальных identity);
- повторная синхронизация → `NoOp`, файл Assembly не изменён;
- ошибка импорта второго компонента → `ImportFailed` с диагностикой;
- ошибка Save Assembly → `ImportFailed`, `Saved=false`;
- ошибка Reopen Assembly → `ImportedUnverified`, `Reopened=false`;
- несовпадение body count одного компонента → не `Verified`, deviation зафиксирован;
- потерянный при добавлении компонент обнаруживается проверкой состава, а не возвратом API.

Stale preview и неподготовленная геометрия блокируются существующими сервисами BRIDGE-000073/080/081;
их regression-тесты входят в общий прогон.

## 7. Placement и ограничения

- Placement не расширялся: контрольный fixture использует нейтральные transforms; фактическое
  размещение читается обратно только в рамках проверки геометрии.
- Записанное в side-car placement change остаётся fail-closed (D-026); автоматическое перемещение
  компонентов не выполняется.
- Production Bottom/Top-only не активируются; D-024 не менялась.
- B-rep kernel validation отсутствует — известное ограничение; проверяются body count и bounding box
  с допуском 0.5 мм.

## 8. Build / test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**, 794 passed, 0 failed:
  - Core.Tests — 229; Altium.Tests — 249; SOLIDWORKS.Tests — 316 (включая 10 новых assembly tests).

## 9. Runtime smoke (подготовлен, не запускался)

1. Изолированный fixture из трёх project-owned STEP публикуется в `<temp>`; пользовательские данные не
   используются.
2. Вручную открыть SOLIDWORKS 2026; harness (аналогично BRIDGE-000082) подготавливает три artifact,
   импортирует три Part, вызывает `BridgeMultiComponentAssemblyService.Sync`.
3. Проверить: Assembly создана, 3 экземпляра, identity каждого, body count/bbox, `SaveAs3`, reopen,
   повторный вызов → `NoOp`, отсутствие дубликатов.
4. Cleanup: закрыть Assembly/Part, удалить временные SLDPRT/SLDASM, оставить отчёт.
5. Требуется отдельное разрешение оператора; smoke не выполнялся.

## 10. Известные ограничения

- Реальная интеграция SOLIDWORKS Assembly не подтверждена (fake CAD boundary).
- Изменение одного компонента в уже существующей Assembly не выполняет in-place replace (нет
  документированного безопасного remove/replace в этом scope); сервис безопасно блокирует
  несовпадающий состав, не модифицируя его.
- B-rep kernel validation отсутствует.

## 11. История изменений

- 2026-12-01: реализация BRIDGE-000083 (multi-component assembly service, 10 E2E tests, docs).
