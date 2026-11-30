---
id: BRIDGE-000085
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T13:30:00+03:00
updated: 2026-12-01T13:30:00+03:00
base: agent/BRIDGE-000084-in-place-component-update
branch: agent/BRIDGE-000085-assembly-runtime-validation
commit: ae24b7c
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/49
related: [BRIDGE-000085, BRIDGE-000084, BRIDGE-000083]
---

# Stage A

## 1. Git preflight

- Base SHA: `cb90d99` (BRIDGE-000084 report commit).
- Зависимости: PR #33–48; PR #48 открыт, HEAD `cb90d99`.
- Ветка: `agent/BRIDGE-000085-assembly-runtime-validation`.
- `source` не изменялся; merge не выполнялся; ветки BRIDGE-000083/084 не изменялись.
- Ветки 083/084 локально/удалённо совпадают со своими report-коммитами.

## 2. API contract review

Проверено компиляцией против `SolidWorks.Interop.sldworks` 34.3.2.3:

- `IAssemblyDoc.ReplaceComponents(string NewFileName, string ConfigOption, bool ReplaceAllInstance, bool UseConfigOption)` — assembly-level замена **выбранных** компонентов; `IComponent2.ReplaceComponents` в этой версии interop отсутствует.
- `IModelDocExtension.SelectByID2(string Name, string Type, double X, double Y, double Z, bool Append, int Mark, Callout, int SelectOption)` и `IModelDoc2.ClearSelection2(bool)` — выбор одного occurrence по имени.
- `IModelDoc2.EditDelete()` — удаление выбранного occurrence (void).
- `IAssemblyDoc.AddComponent5(...)` — создание fixture-сборки.
- `IComponent2.Name2`, `GetPathName`, `GetModelDoc2`, `Transform2.ArrayData`; `PartDoc.GetBodies2`, `IBody2.GetBodyBox`; `ModelDocExtension.SaveAs3`; `ISldWorks.OpenDoc6/CloseDoc`.

Документированный контракт: SOLIDWORKS API Help, поставляемый с SOLIDWORKS 2026 (IAssemblyDoc::ReplaceComponents, IModelDocExtension::SelectByID2, IModelDoc2::EditDelete). Успешный HRESULT не считается доказательством — сервис перечитывает сборку и проверяет состав/ссылки/geometry/transforms.

## 3. Fixture design

Изолированный синтетический fixture (генерируется harness, вне Git):

- Part A (STEP, scale 1.0) → occurrences **A1** и **A2** (общий Part A).
- Part B (scale 1.3) → **B1**.
- Part C (scale 0.7) → **C1**.
- Изменённая версия **Part A2** (scale 1.2, другой bounding box).
- Итого: 3 уникальных Part documents, 4 occurrences, A1/A2 ссылаются на один Part A.

Baseline capture: occurrence names, Part references, transforms (`IComponent2.Transform2.ArrayData`), solid/surface body counts, bounding box; отдельно фиксируется, что A1 и A2 ссылаются на один Part document. Исходная Assembly и её SHA-256 сохраняются в workspace.

## 4. Automated tests (Stage A)

Добавлены 8 regression-тестов (`BridgeAssemblyRuntimeValidationTests`, fake CAD boundary):
- replace A1 не меняет A2/B1/C1 (Part, transform, geometry);
- delete A1 сохраняет A2;
- Save/Reopen после replace и после delete сохраняет состав;
- repeat synchronization → `NoOp` без повторного Replace;
- selection failure не заявляет успех;
- duplicate identity → blocked reconciliation;
- missing occurrence → `Added`, не `Verified`.

Полный regression BRIDGE-000073…084 проходит.

## 5. Runtime harness readiness

`tools/EcadMcadBridge.AssemblyRuntimeValidation`:
- без `--confirm-run` печатает checklist и завершается кодом 2 (`Not run — awaiting explicit operator authorization`), к SOLIDWORKS не подключается;
- с `--confirm-run` (только после разрешения): подключается к запущенному SOLIDWORKS, генерирует fixture, подготавливает STEP, импортирует Part, создаёт Assembly (A1+A2+B1+C1), снимает baseline, выполняет Test 1 (replace A1), Test 2 (save/reopen), Test 5 (repeat), Test 3/4 (delete A1 на отдельной копии, save/reopen), negative selection, cleanup;
- все файлы в `%TEMP%/bridge-085-runtime-<guid>`; пользовательские документы не открываются.

Stage A harness guard проверен: запуск без `--confirm-run` вернул exit code 2 и не подключился к CAD.

## 6. Stage B checklist

1. Оператор запускает SOLIDWORKS 2026 и подтверждает разрешение.
2. `dotnet run -c Release --project tools/EcadMcadBridge.AssemblyRuntimeValidation -- --confirm-run`.
3. Проверить Test 1: A1 → PartA2, A2 → PartA, B1/C1 без изменений, count=4.
4. Test 2: Save/Reopen — references/transforms/geometry совпадают.
5. Test 5: повторный Replace не меняет состав/references (NoOp).
6. Test 3/4: на отдельной копии удалить A1 → A2/B1/C1 остаются, count=3; Save/Reopen.
7. Negative: selection несуществующего occurrence возвращает false.
8. Cleanup: закрыть документы, удалить только файлы fixture, сохранить `bridge-085-runtime-result.json`.

## 7. Stage A build/test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors (включая новый harness project).
- `dotnet test -c Release --no-build --nologo` — **OK**, 814 passed, 0 failed:
  - Core.Tests — 229; Altium.Tests — 249; SOLIDWORKS.Tests — 336 (включая 8 новых).

## 8. Изменённые файлы

- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000085-report.md`
- `EcadMcadBridge.sln`
- `tools/EcadMcadBridge.AssemblyRuntimeValidation/` (новый harness)
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeAssemblyRuntimeValidationTests.cs` (новый, 8 тестов)

## 9. Commit / PR

- Implementation commit: `ae24b7c` (`BRIDGE-000085: prepare assembly runtime validation fixture and harness`).
- Report commit: pending (этот коммит).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/49 (открыт, base `source`, без merge).

# Stage B

**Not run — awaiting explicit operator authorization.**

Runtime environment, fixture SHA, test-by-test results, before/after occurrence references, transform/geometry evidence, Save/Reopen evidence and cleanup evidence будут заполнены только после реального запуска Stage B. Runtime `Passed` не заявляется.

## 10. Ограничения

- Runtime-поведение `ReplaceComponents(ReplaceAllInstance=false)` и `EditDelete` при общих Part documents не подтверждено; документация не считается доказательством для этой версии.
- Fixture использует нейтральные transforms; D-026 fail-closed, D-024, production Bottom/Top-only не затрагиваются.
- B-rep kernel validation отсутствует; автоматические тесты используют fake CAD boundary и не являются runtime evidence.
- Пользовательские PCB/CAD-документы не открывались и не изменялись; бинарные CAD/STEP-файлы в Git не добавлены.
