---
id: BRIDGE-000069
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-11-30T13:40:00+03:00
updated: 2026-11-30T13:40:00+03:00
base: source
branch: agent/BRIDGE-000069-persistent-change-tracking
commit: 92544872c4d197ca1ee1f9fe41f59117d0884aa1
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/34
related: [BRIDGE-000064, BRIDGE-000067, BRIDGE-000068]
---

## 1. Итог

Реализована постоянная история повторной синхронизации Altium → SOLIDWORKS поверх уже
существующего контракта PR #33 (D-026). Ветка создана от `source`, коммиты PR #33 перенесены
cherry-pick; PR #33 не мержился, `source` не изменялся.

Что сделано:

- side-car `.bridge-sync.json` эволюционировал до схемы `1.1.0` без нового файла; старые файлы
  `1.0.0` читаются и мигрируются в памяти, неизвестные версии явно отклоняются;
- добавлен журнал с `syncId`, `packageId`, ссылкой на предыдущий подтверждённый sync, UTC-временем,
  статусом, результатом, категориями изменений и сохранёнными inventory `Before`/`After`;
- реализованы категории `Added`, `Removed`, `GeometryChanged`, `PlacementChanged`, `BoardChanged`,
  `IdentityUnresolved`, `Conflict`, `Preserved`; identity — только `ComponentId + BodyOrdinal`,
  checksum и имя part не используются;
- реализованы статусы `Detected`, `Planned`, `Applied`, `Verified`, `Rejected`, `Uncertain`;
  `Verified` выставляется только после save → close → reopen → сверки сборки;
- добавлены recovery после перезапуска, защита от повторного применения подтверждённого пакета
  и операторская сводка в `ChangeSummary` / smoke-отчёте;
- preflight-блокировки (конфликт плана, board placement, неопознанные occurrence) теперь пишут
  `Rejected`-запись в side-car не раньше, чем fail closed до первой CAD-мутации;
- частичные мутации, сбой сохранения, сбой верификации и сбой записи состояния фиксируются как
  `Uncertain` и не повышают подтверждённый inventory;
- начальная placement создаёт первую `Verified`-запись с `Added`/`BoardChanged`;
- добавлены 9 новых регрессионных тестов и расширены существующие service-тесты PR #33.

Не сделано: real CAD smoke в SOLIDWORKS, production-активация, изменение TFM/архитектурных границ,
Bottom/Native/External placement, reverse sync. D-027 оформлен как `Proposed` и требует решения
Оператора.

## 2. Изменённые файлы

Production:

- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeAssemblyState.cs` — схема `1.1.0`, миграция
  `1.0.0`, валидация и сериализация history/active/confirmed полей, атомарная запись.
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncHistory.cs` (новый) — типы истории,
  детектор изменений, сводка, Helpers для journal/recovery.
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs` — journal на границах
  detected/planned/applied/verified/rejected/uncertain, recovery, сводка, запрет повторного apply.
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksPlacedAssemblyService.cs` — первая
  подтверждённая запись при создании сборки.
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs` — `changeSummary` в JSON и консоли.

Tests:

- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncHistoryTests.cs` (новый) — миграция,
  отклонение неизвестной версии, повреждённая history, round-trip всех категорий, детектор, сводка.
- `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblySyncExecutionTests.cs` — успешный sync,
  partial failure, verification failure, preflight conflict/unresolved, cleanup-gated outcome,
  recovery, already-confirmed package.

Docs:

- `.agent/DECISIONS.md` — реестр D-027 и полный ADR.
- `.agent/ARCHITECTURE.md` — §9.4 расширен историей, статусами и recovery.
- `.agent/reports/BRIDGE-000069-report.md` — этот отчёт.

Не трогались неотслеживаемые отчёты `BRIDGE-000039…000068`, включая некоммиченный
`BRIDGE-000068-report.md`.

## 3. Принятые решения и обоснование

- **D-027 (Proposed).** История хранится в том же side-car, что и владение (D-026), исключая
  расхождение журнала, сборки и подтверждённого состояния. Альтернатива отдельного файла журнала
  отклонена.
- **Эволюция схемы вместо нового формата.** `1.0.0` остаётся читаемым; неизвестные версии
  отклоняются до открытия CAD. Все новые поля необязательны при чтении.
- **Identity `ComponentId + BodyOrdinal`.** Соответствует D-010. Имя part и checksum — только
  атрибуты геометрии, не идентификатор; дубликаты/неизвестные ключи не сливаются.
- **Fail-closed сохраняется.** Журнал пишется до CAD-мутаций, но не смягчает проверки D-026;
  при конфликте состояние occurrence остаётся прежним.
- **Verified только после save/reopen.** Внутренний success не используется как доказательство;
  сверяются имя, part, transform, fixed board и количество occurrence.
- **Cherry-pick вместо merge PR #33.** По явному указанию не выполнять merge чужого/открытого PR;
  ветка BRIDGE-000069 самодостаточна и направляется в `source` отдельным PR.
- **Production не активируется.** CAD smoke, registry, installer, Add-in host и Bottom/Native/
  External остаются за отдельными решениями.

## 4. Неподтверждённые вопросы и риски

| Риск/вопрос | Статус | Что нужно |
|---|---|---|
| D-027 имеет статус `Proposed` | открыт | Ревью и перевод в `Accepted` Оператором |
| Real CAD smoke не выполнялся | открыт | Разрешение на запуск SOLIDWORKS и подготовленная bridge-сборка |
| Recovery проверен только code-level тестами | принят | CAD-прогон с прерванной и перезапущенной синхронизацией |
| Файлы `1.0.0` мигрируются только в памяти до первой записи | принят | Повторная запись side-car при следующем успешном sync |
| `RV-64-007` / `SW-SYNC-147` | принят | Недоказанная cross-package identity остаётся warning, не auto-merge |
| Cleanup-gated исход: сборка подтверждена, результат `failed` | принят | Журнал `Verified` + `ResultStatus = failed`, так как CAD-состояние подтверждено, а cleanup — нет |

## 5. Проверки

- `dotnet build EcadMcadBridge.sln -c Release --no-restore` — 0 предупреждений, 0 ошибок.
- `dotnet test EcadMcadBridge.sln -c Release --no-build` — 611 тестов, 0 провалов
  (Altium 249, SOLIDWORKS 133, Core 229).
- `git diff --check` — без ошибок и предупреждений.
- Build и тесты повторены после финальной правки учёта конфликтов в сводке.
- Среда: .NET SDK `10.0.404`, Git `2.55.0.windows.5`, Windows.
- Smoke в CAD: **не выполнялся** — нет отдельного разрешения на запуск SOLIDWORKS и deployment.
- Новые API Altium/COM не добавлялись; `SDK_API_LEDGER.md` не менялся.
- Секреты, DLL, лицензии и данные заказчиков в diff не добавлялись.

## 6. Commit SHA и PR

- Commit (implementation): `92544872c4d197ca1ee1f9fe41f59117d0884aa1`.
- PR: [#34](https://github.com/YOUASSBEE/EcadMcadBridge/pull/34) → `source`.
- База PR: `source` @ `0549a80ce42d61b5c66d4158cc33c83524d1f3d1`.
- PR #33 остаётся открытым и неслитым.

## 7. История изменений

1. Создана ветка от `source`, перенесены 7 коммитов PR #33 без merge.
2. Реализованы схема `1.1.0`, журнал, детектор изменений, статусы и сводка.
3. Добавлены recovery, защита от повторного apply и journaling preflight-отказов.
4. Добавлены/расширены регрессионные тесты; build и полный suite зелёные.
5. Добавлены D-027 и обновлён §9.4 архитектуры.
