# BRIDGE-000156 — Import UI state machine

## States

| State | Meaning | Button | Status area |
|---|---|---|---|
| `Ready` | нет активного импорта | enabled, `Import Altium → SOLIDWORKS` | последний общий статус |
| `Validating` | preflight (CLI, assembly, SOLIDWORKS) | disabled, `Importing...` | `Import: Validating...` + stage |
| `Importing` | чтение платы, export, preview, apply | disabled, `Importing...` | `Import: Importing...` + progress marquee + stage |
| `Completed` | apply Verified или NoOp, Save/Reopen подтверждён | enabled | `Import: Completed`, результат, Diagnostic ID |
| `Failed` | ошибка чтения/экспорта/preview/apply | enabled | `Import: Failed`, сообщение + Diagnostic ID |
| `Cancelled` | отмена до терминального результата | enabled | `Import: Cancelled` + Diagnostic ID |
| `Blocked` | preflight не пройден (CLI/assembly/SW/busy) | enabled | `Import: Blocked`, конкретная причина + Diagnostic ID |

## Transitions

```text
Ready
  └─ click Import ───────────────► Validating
Validating
  ├─ preflight passed ───────────► Importing
  ├─ preflight failed ───────────► Blocked
  └─ busy ──────────────────────► Blocked (если предыдущий импорт не идёт; иначе остаётся Importing)
Importing
  ├─ synchronize Verified/NoOp ──► Completed
  ├─ exception ──────────────────► Failed
  └─ cancellation ───────────────► Cancelled
Completed / Failed / Cancelled / Blocked
  └─ click Import ───────────────► Validating
```

`Importing` не переходит в `Completed`, если `_lastSynchronizeSucceeded`
не выставлен: `SynchronizeCoreAsync` может вернуться с `Error` или
`RecoveryRequired`, и такой результат даёт `Failed`, а не `Completed`.

## UI

- `_importState` — цветной label (`Import: <state>`).
- `_status` — full-width multiline read-only TextBox; длинное сообщение
  читается и прокручивается.
- `Diagnostic ID: <correlationId>` добавляется в терминальные состояния.
- `_progress` — `Marquee` во время `IsBusy`; фиктивного процента нет.
- Import-кнопки disabled во время `IsBusy`; повторный вызов дополнительно
  блокируется проверкой `_snapshot.IsBusy`.
- Cancel доступен во время busy; отмена отражается как `Cancelled`.

## Threading

- Click → UI thread → `RunExclusiveAsync` → `ImportCoreAsync`.
- `ConfigureAwait(true)` возвращает продолжения на UI context.
- `Changed`/`Render` на UI thread; при необходимости `InvokeRequired`.
- CancellationToken не используется как способ прервать зависший COM-вызов:
  он проверяется между await-точками и в preflight.
