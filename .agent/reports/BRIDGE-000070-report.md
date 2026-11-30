---
id: BRIDGE-000070
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-11-30T14:23:00+03:00
updated: 2026-11-30T14:23:00+03:00
base: source
branch: agent/BRIDGE-000070-history-operations
commit: cfdcab64006328b167dab0788ffab3e7be18ebe0
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/35
related: [BRIDGE-000064, BRIDGE-000067, BRIDGE-000068, BRIDGE-000069]
---

## 1. Итог

Реализован операторский интерфейс управления историей повторных синхронизаций Altium → SOLIDWORKS
поверх существующего side-car D-026/D-027. Ветка создана от актуального `source`; кодовые изменения
PR #33 и #34 перенесены cherry-pick без их merge, `source` не изменялся. PR #33 и #34 остаются
открытыми.

Что сделано:

- просмотр истории (`--history`) без подключения к SOLIDWORKS: список sync, `syncId`, `packageId`,
  UTC-время, предыдущий подтверждённый sync, статус, количество изменений по категориям,
  конфликты и неопределённые identity; сортировка по времени убывания;
- сравнение двух записей (`--compare`): добавленные/удалённые объекты, геометрия, placement,
  board placement, конфликты, неопределённая identity; показываются оба подтверждённых inventory;
  неподтверждённая версия не используется как цель сравнения;
- операции восстановления: повтор незавершённой синхронизации (`--retry-unfinished`), отказ от
  незавершённой операции с сохранением истории (`--reject-unfinished`) и возврат к предыдущему
  подтверждённому состоянию (`--rollback`);
- возврат создаёт **новую** запись через существующий `SolidWorksAssemblySyncService`, не переписывая
  историю; пользовательские и stale occurrence не удаляются, а возврат с требованием удаления
  блокируется до CAD-мутаций;
- единый `BridgeSyncOperationResult`: исходная и целевая версии, количество изменений, статус
  операции, результат верификации и точная причина отказа/неопределённости; результат выводится в
  JSON и консоли smoke;
- защита истории: подтверждённые записи (`Verified`) неизменяемы, запись side-car остаётся
  атомарной, повреждённая и неизвестная версия не исправляется автоматически;
- детектор дополнительно помечает `IdentityUnresolved`, если имя occurrence не является
  детерминированным bridge-owned именем для `ComponentId + BodyOrdinal`;
- D-027 дополнен операторским контрактом, архитектура — новым §9.5.

Не сделано: real CAD smoke в SOLIDWORKS (нет отдельного разрешения на запуск/deployment),
production-активация, Registry/installer/Add-in host, Bottom/Native/External placement, reverse sync.
D-027 остаётся `Proposed`.

## 2. Изменённые файлы

Production:

- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncHistoryService.cs` (новый) — read-only
  список и сравнение, отказ от незавершённой операции, preflight повтора и возврата, проверка
  postcondition, защита подтверждённых записей.
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblyRecoveryService.cs` (новый) —
  `Retry` и `Rollback` через существующий sync-сервис только после успешного preflight.
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeAssemblyState.cs` — необязательное поле
  `reason` в записи журнала и DTO, сохранение причины отказа без изменения схемы `1.1.0`.
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncHistory.cs` — immutable-гарантия
  `Replace`, диагностика не-bridge-owned occurrence как `IdentityUnresolved`.
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs` — флаги `--history`, `--compare`,
  `--reject-unfinished`, `--retry-unfinished`, `--rollback`; read-only команды работают до
  подключения к CAD; операционный результат в отчёте и консоли.

Tests:

- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncHistoryOperationsTests.cs` (новый) — 10
  регрессионных тестов: чтение/сортировка, сравнение версий, блокировка неподтверждённой цели,
  неизменяемость подтверждённых записей, отказ от незавершённой операции, повреждённый state,
  preflight возврата, отсутствие CAD-вызовов при неуспешном preflight, повтор без повторного
  применения пакета, возврат geometry через новый sync.

Docs:

- `.agent/DECISIONS.md` — D-027 дополнен пунктом 7 об операторских операциях.
- `.agent/ARCHITECTURE.md` — §9.5 «Операторские операции с историей синхронизации».
- `.agent/reports/BRIDGE-000070-report.md` — этот отчёт.

Не трогались неотслеживаемые отчёты `BRIDGE-000039…000069`.

## 3. Принятые решения и обоснование

- **Один side-car.** История, активная и подтверждённая версии остаются в `.bridge-sync.json`;
  отдельная система хранения не создавалась, schema остаётся `1.1.0`.
- **Read-only до CAD.** Просмотр, сравнение и отказ от незавершённой операции не открывают
  SOLIDWORKS; это проверено и тестами, и ручным запуском smoke на временном side-car.
- **Возврат как новый sync.** `Rollback` не меняет прошлое: он проверяет, что целевая запись —
  подтверждённый предок, что пакет точно воспроизводит её inventory, и затем вызывает обычный
  sync. После save/reopen проверяется точное совпадение состояния; иначе результат `uncertain`.
- **Fail-closed.**
  Несовпадение identity, конфликт, активная незавершённая операция, не подтверждённая цель,
  повреждённый state и требование удаления occurrence блокируют операцию до CAD-мутаций.
- **Identity не подменяется.** Ключ остаётся `ComponentId + BodyOrdinal`; checksum и имя part —
  атрибуты геометрии. Не-bridge-owned occurrence помечается `IdentityUnresolved`, а не сливается.
- **Cherry-pick вместо merge PR.** По явному указанию PR #33 и #34 не мержились; ветка
  самодостаточна и направляется в `source` отдельным PR.

## 4. Неподтверждённые вопросы и риски

| Риск/вопрос | Статус | Что нужно |
|---|---|---|
| D-027 по-прежнему `Proposed` | открыт | Ревью и перевод в `Accepted` Оператором |
| Real CAD smoke не выполнялся | открыт | Разрешение на запуск SOLIDWORKS и подготовленная bridge-сборка |
| Возврат с удалением occurrence блокируется | принят | Отдельный протокол безопасного удаления, если такая операция понадобится |
| Повтор/возврат требуют тот же пакет, что и целевая версия | принят | Оператор должен выбрать корректный `--package`; иначе preflight даст точную причину |
| `RV-64-007` / `SW-SYNC-147` | принят | Cross-package identity остаётся warning, без auto-merge |

## 5. Проверки

- `dotnet build EcadMcadBridge.sln -c Release --no-restore` — 0 предупреждений, 0 ошибок.
- `dotnet test EcadMcadBridge.sln -c Release` — 621 тест, 0 провалов
  (Altium 249, SOLIDWORKS 143, Core 229).
- `git diff --check` — без ошибок.
- Ручной smoke операторского CLI на временном side-car без подключения к CAD:
  `--history` → `status=completed`, строка журнала выведена; `--compare --from s1 --to s1`
  → `status=completed`, `changes=0`. Оба завершились кодом 0.
- Real CAD smoke: **не выполнялся** — нет разрешения на deployment/запуск SOLIDWORKS.
- Новые SDK/COM API не добавлялись; `SDK_API_LEDGER.md` не менялся; TFM и архитектурные границы
  не менялись. Секреты, DLL, лицензии и данные заказчиков в diff не добавлялись.
- Среда: .NET SDK `10.0.404`, Git `2.55.0.windows.5`, Windows.

## 6. Commit SHA и PR

- Commit (implementation): `cfdcab64006328b167dab0788ffab3e7be18ebe0`.
- PR: [#35](https://github.com/YOUASSBEE/EcadMcadBridge/pull/35) → `source`.
- База PR: `source` @ `0549a80ce42d61b5c66d4158cc33c83524d1f3d1`.

## 7. История изменений

1. Ветка создана от `source`, кодовые коммиты PR #33/#34 перенесены cherry-pick без merge;
   отчёты из запрещённого диапазона не коммитировались.
2. Добавлены history service, recovery service, CLI-команды и 10 регрессионных тестов.
3. Усилена защита подтверждённых записей и диагностика неопределённой identity.
4. Обновлены D-027 и ARCHITECTURE §9.5; build, полный suite и read-only CLI проверены.
