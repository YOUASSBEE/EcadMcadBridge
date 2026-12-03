---
id: BRIDGE-000082
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T09:00:00+03:00
updated: 2026-12-01T09:00:00+03:00
base: agent/BRIDGE-000081-step-solidworks-import
branch: agent/BRIDGE-000082-runtime-validation
commit: d493711
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/46
related: [BRIDGE-000082, BRIDGE-000081, BRIDGE-000080]
---

## 1. Итог

**Статус: `Passed`.**

Проведён контролируемый runtime smoke реального pipeline `Prepared STEP → SOLIDWORKS Part → Save → Reopen → Verified` на SOLIDWORKS 2026 SP03.2, изолированный fixture, без пользовательских документов. Все обязательные этапы подтверждены.

Найден и исправлен один реальный дефект BRIDGE-000080: структурный STEP parser отклонял валидные STEP-файлы с complex-entity формой единиц (`#id = ( LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(...) )`), из-за чего реальные STEP не проходили подготовку. Исправление + regression test включены в этот PR. Production fail-closed логика не ослаблена.

## 2. Окружение

- SOLIDWORKS: `34.3.2/sw2026_SP03/d260702.008` (SOLIDWORKS 2026 SP03.2), установлен в `E:\Program Files\SOLIDWORKS Corp\SOLIDWORKS`.
- Bridge: ветка `agent/BRIDGE-000082-runtime-validation` от base `9a7106d` (BRIDGE-000081 report commit), implementation commit — см. §11.
- .NET SDK 10.0.404, Windows x64.
- Harness: временный control harness вне Git (`%TEMP%\bridge-082-harness`), использует production-сервисы BRIDGE-000080/081 и тот же документированный interop.

## 3. Изоляция и входные данные

- Использован отдельный control fixture: сгенерированный замкнутый тетраэдр STEP (AP214, mm, 1 тело), вне Git.
- Все выходные SLDPRT/STEP/prepared artifacts — в `%TEMP%\bridge-082-runtime`.
- Пользовательские PCB/CAD/сборки не открывались и не изменялись; production Bottom/Top-only не активировались.
- Source STEP SHA-256: `b37a69a09f4b3362b8ebda074f49bc303f6fb274820cf199ea1a07fc2e6b4b24`.
- Prepared artifact SHA-256: `9e2cbb533e5db8f0f7c1390b824ad77786dedab9610fb471c9769e99f37cfdb0`.

## 4. Результаты по стадиям

| Stage | Результат | Детали |
|---|---|---|
| A Preparation | Completed | Prepared, bodies=1, units=mm, SHA-256 перепроверен, ~162 ms |
| Connect | Completed | SOLIDWORKS API connected, `GetBuildNumbers2`/`RevisionNumber`, ~30 ms |
| B Import | Verified | `GetImportFileData`+`LoadFile4`, Part document, solid bodies=1, surface=0 |
| C Save | Success | `SaveAs3` без ошибок, SLDPRT создан, размер 75 401 байт |
| D Reopen | Verified | `OpenDoc6`, bodies=1, bbox идентичен до/после |
| E Repeat | Blocked | target уже существует, файл не изменён (SHA совпал) |
| F Cleanup | Completed | тестовый Part/prepared удалены; открытых тестовых документов нет |

- Body count: expected 1 → imported 1 → reopened 1.
- Bounding box (mm): expected `0,0,0,10,10,10` → imported `0,0,0,10,10,10` → reopened `0,0,0,10,10,10` (допуск 0.5 мм не потребовался).
- Save: успешно; файл существует и ненулевой.
- Repeat: `Blocked` («Target part already exists»), SHA-256 файла до/после повтора совпал (`11a0b29b...` в последнем прогоне; SLDPRT содержит timestamp, поэтому SHA между отдельными прогонами отличается, внутри прогона — стабилен).
- API errors/warnings: ошибок/предупреждений импорта и сохранения API не вернул (errors=0, warnings=0).

## 5. Найденные дефекты и исправления

1. **BRIDGE-000080 parser: complex-entity units.** Реальный STEP, сгенерированный стандартным способом, использует `#id = ( LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.) )`. Parser пропускал complex-entity statements и затем считал ссылки на них (`GLOBAL_UNIT_ASSIGNED_CONTEXT((#1))`) отсутствующими → подготовка падала. Исправлено: complex-entity регистрируется как placeholder с разбором ссылок; добавлен regression test `ComplexUnitEntity_IsSupported`.
2. **Invalid control fixture (диагностический результат, не дефект продукта).** Первая версия fixture имела неверную опорную точку плоскости одной грани; структурный parser принял её как валидную (структурная проверка), но реальный импорт дал неверный bbox, и verification корректно вернула `GeometryMismatch` — подтверждение того, что геометрическая проверка после импорта работает и не маскирует невалидную геометрию. Fixture исправлен; продуктовая логика не менялась.

## 6. B-rep / ограничения

- Полная B-rep топологическая/watertight валидация через геометрическое ядро по-прежнему не выполняется; structural STEP validation отделена от CAD geometry verification. Реальный импорт SOLIDWORKS подтвердил, что для корректного замкнутого fixture геометрия создаётся и проверяется.
- Результат подтверждает только один control fixture (1 тело), не production PCB и не массовую синхронизацию.
- Production Bottom/Top-only и D-024/D-026 не затрагивались.

## 7. Build / test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**, 784 passed, 0 failed:
  - Core.Tests — 229; Altium.Tests — 249; SOLIDWORKS.Tests — 306 (включая новый regression test complex units).

## 8. Cleanup

- Тестовый `bridge-smoke.SLDPRT` и prepared artifacts удалены.
- Исходные fixture STEP и `runtime-result.json` сохранены в `%TEMP%\bridge-082-runtime` для диагностики (вне Git, бинарные CAD-файлы не добавлены).
- После прогона в SOLIDWORKS остался один документ с пустым путём — это стартовый placeholder SOLIDWORKS, не тестовый Part; тестовые документы закрыты сервисом.

## 9. Изменённые файлы

- `.agent/reports/BRIDGE-000082-report.md`
- `src/EcadMcadBridge.SolidWorks/Assemblies/StepGeometryPipeline.cs` (complex-entity parsing fix)
- `tests/EcadMcadBridge.SolidWorks.Tests/StepTestFixtures.cs` (complex-unit fixture)
- `tests/EcadMcadBridge.SolidWorks.Tests/StepGeometryPipelineTests.cs` (regression test)

## 10. Ограничения и следующие шаги

- Runtime smoke выполнен на одном изолированном fixture; пользовательские данные не использовались.
- Для production-проверки потребуется отдельный контролируемый fixture на реальном package и отдельное разрешение оператора.
- Полная B-rep kernel-валидация остаётся неподтверждённой зависимостью.

## 11. Commit SHA / PR

- Implementation commit: `d493711` (`BRIDGE-000082: fix complex STEP units and record runtime validation`)
- Report commit: pending (этот коммит)
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/46 (открыт, base `source`, без merge)
- Зависимость: ветка основана на `9a7106d` (BRIDGE-000081). Порядок merge: #33 → … → BRIDGE-000081 → BRIDGE-000082.
