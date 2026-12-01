---
id: BRIDGE-000092
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-01T13:30:00+03:00
updated: 2026-12-01T13:30:00+03:00
base: source
branch: agent/BRIDGE-000092-first-owned-assembly
commit: 0b6d3eb068b5aad2f189a43d5528856024915fa7
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/55
related: [BRIDGE-000091]
---

# BRIDGE-000092 — первая Bridge-owned сборка SOLIDWORKS

## 1. Итог

**Passed = false.** Bootstrap новой пустой сборки и запись проверенного ownership state
выполнены в реальном SOLIDWORKS. Основной импорт текущего пакета BRIDGE-000091 до apply не
дошёл: preview корректно остановился fail-closed на `EMB-PREVIEW-005`, потому что 8 тел
пакета имеют `representation=native` / `sourceOrigin=native`, а текущий placement-контракт
принимает только `Generic` (`SW-PLC-008`). Apply, Save/Reopen после импорта, проверка
состава/геометрии/трансформов и повторный `NoOp` не выполнялись.

Сделано:

- добавлен отдельный bootstrap-путь `--bootstrap <new.SLDASM> --template <asmdot>`;
- bootstrap создаёт новую пустую сборку из шаблона, проверяет нулевой component count до
  сохранения, сохраняет, закрывает, повторно открывает, снова проверяет пустоту, закрывает
  только созданные Bridge документы и только затем пишет side-car;
- side-car получает одну `Verified`-запись `bootstrapped-empty-assembly` с пустым `After`,
  `ConfirmedSyncId`, `ActiveSyncId=null`, `ConfirmedPackageId=null`; state привязан к точному
  имени созданного файла и повторно прочитан;
- существующие сборки, уже открытые документы, непустые сборки и сборки с существующим
  side-car отклоняются до записи ownership;
- `GetComponents`, возвращающий `null` для действительно пустой сборки, принимается только
  при подтверждённом пустом baseline в state; остальные вызовы остаются fail-closed;
- добавлены 6 автоматических тестов bootstrap-границ; полный прогон — 914 тестов, 0 failed.

Не сделано (заблокировано):

- primary import текущего пакета `d1d0be68-0593-434d-afc7-28cfb7088485`;
- `--sync-apply` с реальным изменением сборки;
- Save/Reopen после импорта и проверка identity/count/body/geometry/placement/no-Bottom/
  duplicate instances;
- повторный Preview/Apply с результатом `NoOp`.

## 2. Изменённые файлы

- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblyBootstrapService.cs` — новый
  сервис bootstrap: создание пустой сборки, проверка пустоты до/после Save/Reopen, запись и
  повторная проверка ownership state.
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblyDiagnosticsReader.cs` —
  параметр `allowEmptyAssembly` для чтения пустой сборки в bootstrap/diagnose.
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs` —
  `ReadComponents(..., allowEmptyAssembly)` и `StateConfirmsEmptyInventory`; пустой inventory
  принимается только для подтверждённого пустого baseline.
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs` — режим `--bootstrap`, изоляция аргументов
  и чтение пустой сборки в diagnose/preview/apply/reconcile только при подтверждённом baseline.
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeAssemblyBootstrapTests.cs` — 6 тестов:
  успешный пустой baseline и `RepeatSyncAllowed=True`, отказ для непустой сборки, существующего
  side-car, уже открытой сборки, незавершённой очистки и ошибки инспекции.
- `.agent/DECISIONS.md` — D-031: operator-authorized bootstrap только для новой пустой сборки.
- `.agent/reports/BRIDGE-000092-report.md` — этот отчёт.

Бинарные файлы, пакеты, `.SLDASM`, `.SLDPRT`, `.STEP` и данные заказчика в Git не добавлялись.

## 3. Принятые решения и обоснование

1. **Bootstrap — отдельный режим, а не `--assembly`.** `SolidWorksAssemblyService.Create`
   требует минимум две native part и возвращает `SW-ASM-001`; `--placed-assembly` запрещает
   пустой placement (`SW-PLC-ASM-001`). Использовать их как создание пустой сборки нельзя.
2. **Писать side-car только после доказанной пустоты.** Ownership state пишется после
   Save/Reopen и повторного нулевого component count. Это не позволяет присвоить владение
   пользовательской сборке или её occurrence.
3. **Пустой `GetComponents` не является общим разрешением.** SOLIDWORKS возвращает `null`
   для пустой сборки. Этот результат принимается только при state, в истории которого есть
   подтверждённая пустая запись; иначе сохраняется `SW-SYNC-118`.
4. **Preview/Apply не ослаблялись.** `IsFullInventory` и проверки D-024/D-026 оставлены как
   есть. Именно поэтому preview честно остановился на неполном placement plan.
5. **`native`-представление не обходилось.** Подмена metadata пакета или снятие `SW-PLC-008`
   дали бы ложное доказательство импорта. Вместо этого зафиксирован точный blocker и
   минимальный путь исправления (см. §4).

## 4. Неподтверждённые вопросы и риски

### 4.1. Точная причина блокировки

Пакет: `C:\Users\Anton\AppData\Local\Temp\bridge-091-packages\d1d0be68-0593-434d-afc7-28cfb7088485`.

- `packageId=d1d0be68-0593-434d-afc7-28cfb7088485`, `createdAtUtc=2026-12-01T09:15:08.3162941Z`;
- snapshot fingerprint `6b94df3c36a64d9e697583161086a2f6e7e8f4f269381bcb3ba116b5e32434d6`;
- components=368, Top=368, Bottom=0; model components=368; bodies=371; unique STEP assets=105;
- placement plan: requests=362, supported body references=363, unsupported=8, selected
  designators=362.

Восемь неподдерживаемых тел:

| Component | Body ordinals | Причина |
|---|---|---|
| `B2` | 0 | `SW-PLC-008`: Only Generic model representation is supported |
| `C62` | 0 | `SW-PLC-008` |
| `R48` | 0, 1, 2 | `SW-PLC-008` |
| `J13` | 0 | `SW-PLC-008`; body 1 — Generic |
| `C563` | 0 | `SW-PLC-008` |
| `C18` | 0 | `SW-PLC-008` |

`J13` — смешанный компонент: body 0 `native`, body 1 `generic`. Планировщик не размещает
компонент частично, поэтому вместе с `J13/0` исключается и поддерживаемый `J13/1`. Отсюда
`supported=363`, но `requests=362`, и `IsFullInventory` возвращает `false`.

Итоговый preview (`previewId=0c102cd9-3a78-ef99-c001-346f7343c513`):

- `canApply=false`, `inventoryVerified=true`;
- blocker `EMB-PREVIEW-005`: «Repeat-import preview requires the full placement inventory;
  a filtered or truncated plan was supplied.»;
- summary: `conflict=362`, `incremental.added=362`, `noOpCount=0`;
- apply по этому preview: `status=Rejected`, `rejectionCode=StalePreview`, без CAD-мутации.

### 4.2. Минимальный путь исправления

Нужен один из вариантов, выбранный оператором:

1. **Предпочтительно:** переэкспортировать 6 компонентов (`B2`, `C62`, `R48`, `J13`, `C563`,
   `C18`) как `Generic`/`Embedded` с STEP AP214, чтобы `representation` соответствовал
   реально вложенной модели. Тогда `SupportedBodyReferences == Requests.Count` и preview
   сможет перейти к apply без изменения контракта.
2. **Архитектурный вариант:** отдельным решением расширить D-024/D-026 на `Native`/`External`
   тела. Сейчас production Native/External явно вне scope; самовольно менять это нельзя.
3. **Не рекомендуется:** ослаблять `IsFullInventory` или разрешать частичное размещение
   смешанного компонента — это снимет fail-closed защиту и не даст доказанного импорта.

После исправления пакета/контракта нужен повторный прогон:
`bootstrap → preview → apply → Save/Reopen → verification → повторный Preview/Apply NoOp`.

### 4.3. Остаточные риски

- Bootstrap проверяет пустоту через SOLIDWORKS API, а не через разбор `.SLDASM`; это
  соответствует запрету на ручной парсинг CAD-файлов, но окончательное доказательство даёт
  только runtime-проверка.
- Пустая сборка создаётся из шаблона `gost-assy.asmdot`; шаблон должен быть пустым. Проверка
  нулевого component count выполняется до сохранения и после reopen.
- Текущий отчёт не доказывает импорт 368 компонентов: он доказывает только безопасный
  bootstrap и корректную остановку на неподдерживаемом представлении модели.

## 5. Проверки

Среда:

- Altium Designer 26.12.2.9, SOLIDWORKS 2026 SP3.2, interop 34.3.2;
- SOLIDWORKS PID `33784`, `--ui-status`: `connected=True version=34.3.2 type=none`;
- сборка и тесты — Release, `net10.0-windows` / `net10.0`.

Автоматические проверки:

- `dotnet build -c Release` — **OK**, 0 warnings, 0 errors;
- `dotnet test -c Release --no-build` — **OK**: 914 passed, 0 failed
  (Core 241, Altium 297, SOLIDWORKS 376).

Реальный SOLIDWORKS runtime:

1. `--bootstrap` создал
   `C:\Users\Anton\AppData\Local\Temp\bridge-092-runtime\assembly\BRIDGE-000092-owned.SLDASM`
   из `C:\ProgramData\SOLIDWORKS\SOLIDWORKS 2026\templates\gost-assy.asmdot`.
   Результат: `success=true`, `components=0`, `schemaVersion=1.1.0`,
   `confirmedSyncId=49cc4b18-ba5f-4dee-b8bf-20432392c1ca`,
   `stateVerified=True`, `liveInventoryVerified=True`, `warnings=[]`.
2. Side-car
   `BRIDGE-000092-owned.bridge-sync.json` содержит одну `Verified`-запись
   `bootstrapped-empty-assembly`, `entities=[]`, `board=null`, `confirmedPackageId=null`.
3. `--diagnose` до импорта: `status=Healthy`, `assemblyVerified=True`,
   `repeatSyncAllowed=True`, `components=0`, blocker/uncertainty отсутствуют.
4. `--sync-preview` текущего пакета: `inventoryVerified=true`, `canApply=false`,
   blocker `EMB-PREVIEW-005`; apply по нему: `Rejected` / `StalePreview`, без изменения сборки.
5. Повторный `--diagnose` после отклонённого apply: state и inventory не изменились,
   `confirmedSyncId` тот же, `components=0`, `Healthy`, `RepeatSyncAllowed=True`.
6. Повторный `--bootstrap` по уже созданной сборке отклонён до записи state.

Артефакты runtime (в `%TEMP%`, не в Git):

- `bridge-092-runtime\bootstrap-final\smoke-result.json`;
- `bridge-092-runtime\diagnose-final\smoke-result.json`;
- `bridge-092-runtime\preview-final3\smoke-result.json`;
- `bridge-092-runtime\apply-blocked2\smoke-result.json`;
- `bridge-092-runtime\diagnose-after-block\smoke-result.json`.

Граница реального и автоматического:

- реально проверены: создание пустой сборки, Save/Reopen пустой сборки, side-car, diagnose,
  preview-блокировка и отказ apply без мутации;
- **не проверялись реально**: импорт 368 компонентов, Save/Reopen после импорта, геометрия,
  трансформы, отсутствие Bottom/дублей и повторный `NoOp`. Причина — §4.1;
- mock boundary: 6 bootstrap-тестов используют подставной read result и не открывают CAD.

## 6. Commit SHA и ссылка на PR

- Implementation commit: `0b6d3eb` (`BRIDGE-000092: bootstrap first Bridge-owned empty assembly`).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/55 (base `source`, без merge).
- Финальный commit отчёта — см. историю PR.

## 7. История изменений

- Итерация 1: D-031, сервис bootstrap, CLI `--bootstrap`, тесты границ.
- Итерация 2: runtime bootstrap в SOLIDWORKS, diagnose, primary preview и отказ apply.
- Итерация 3: точная диагностика `SW-PLC-008`/`EMB-PREVIEW-005`, отчёт `blocked`.
