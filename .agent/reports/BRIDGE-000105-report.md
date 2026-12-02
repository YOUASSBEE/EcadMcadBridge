---
id: BRIDGE-000105
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-02T21:20:00+03:00
updated: 2026-12-02T21:20:00+03:00
base: source
branch: agent/BRIDGE-000105-cache-runtime-acceptance
commit: ce91f1197a84440d3f1cbdedfa29e6b022ea8a75
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/68
related: [BRIDGE-000104, BRIDGE-000103, BRIDGE-000102]
---

# BRIDGE-000105 — Runtime Cache Acceptance and Resource Profiling

## 1. Итог

**Статус: `blocked`. Passed = false.**

Runtime-приёмка BRIDGE-000104 не могла быть выполнена: после запуска единственного
экземпляра SOLIDWORKS процесс завершился до регистрации в ROT. Bootstrap корректно
остановился с:

```text
SOLIDWORKS is unavailable: No running SOLIDWORKS instance was found (HRESULT 0x800401E3).
```

Cache root после preflight отсутствует; ни один cache entry не создавался. Altium не
запускался, PCB не открывалась, CAD-операции не выполнялись. По правилу §3/§12 дальнейшие
COM/SDK-вызовы и повторные запуски не выполнялись.

| Критерий §14 | Результат |
|---|---|
| Первый Apply завершён | не выполнялся |
| Cache содержит geometry assets | cache root отсутствует |
| Native Parts валидны | не проверялись |
| Save/Reopen | не выполнялся |
| 371 identity | предыдущий BRIDGE-000103 результат; в этом прогоне не проверялся |
| Повторный UI Apply / cache hits | не выполнялся |
| Repeat NoOp | не выполнялся |
| Memory/document telemetry | нет процесса |
| Build/tests | 0 warnings/errors; 987 passed |
| PCB/пользовательские CAD | не изменялись |

## 2. Preflight

| Проверка | Результат |
|---|---|
| Git HEAD | `ce91f1197a84440d3f1cbdedfa29e6b022ea8a75` (PR #67 head) |
| `source` | `0549a80ce42d61b5c66d4158cc33c83524d1f3d1`, не изменялся |
| PR #59–#67 | открыты; #67 head `ce91f11`; merge не выполнялся |
| Add-in / CLI | 0.4.1, cache-enabled artifact установлен |
| Cache root | `%LOCALAPPDATA%\EcadMcadBridge\BridgeCache` **отсутствует** |
| Свободная память | ~44.7 ГБ |
| Свободный диск | C: ~53.6 ГБ; D: ~135.9 ГБ |
| Altium процесс до старта | отсутствует |
| SOLIDWORKS процесс до старта | отсутствует (только `sldworks_fs`) |
| Test PCB copy | `%TEMP%\bridge-093-runtime\a-r3-control.PcbDoc`, SHA `69C62604…3D67` |

## 3. Deployment

Собран и установлен cache-enabled artifact:

```text
Add-in: 0.4.1+ce91f119...
CLI:    0.4.1
Path:   C:\ProgramData\Altium\Altium Designer {B4282C90-18BF-448F-BF1A-9E36AE887190}\Extensions\EcadMcadBridge
```

`Build-BridgeDeployment.ps1 -Verify` подтвердил CLI `productVersion=0.4.1`.

## 4. Runtime attempt

1. Запущен **один** SOLIDWORKS (`Start-Process SLDWORKS.exe`), PID 28716, 21:07:54.
2. Через ~20 секунд `--ui-status` возвращал `connected=False`; через ~3 минуты процесс
   SOLIDWORKS исчез. Остался только `sldworks_fs` (индексатор, не приложение).
3. Bootstrap новой Bridge-owned Assembly:

```text
mode=bootstrap success=false
reason=SOLIDWORKS is unavailable: No running SOLIDWORKS instance was found (HRESULT 0x800401E3).
components=0
```

4. Assembly/Sidecar не созданы; cache root не создан; Altium/PCB не запускались.

Признаков RPC-зависания или нехватки памяти не было: процесс завершился до ROT-регистрации.
Принудительное завершение и повторные запуски не выполнялись.

## 5. Что не проверено

- Cache population (first Apply), cache hit/miss counts, STEP import count.
- Native Part creation/reuse, shared geometry mappings.
- Peak memory, open Part/Assembly document counts, elapsed time.
- Save/Reopen 371 identity.
- Repeat UI Apply и NoOp, SHA Assembly/sidecar before/after.
- Resource comparison со старым workflow.

## 6. Действие оператора

1. Запустить SOLIDWORKS интерактивно и дождаться полной загрузки (лицензия/стартовый экран).
2. Проверить, что CLI возвращает `--ui-status connected=True`.
3. Повторить BRIDGE-000105: пустая Bridge-owned Assembly, контрольная PCB copy, первый
   Apply для заполнения cache, затем повторный UI import и NoOp.
4. Если SOLIDWORKS снова завершается при старте — проверить лицензию/профиль, не запускать
   второй экземпляр.

## 7. Ограничения и безопасность

- Исходная PCB не открывалась и не изменялась.
- Пользовательские CAD-документы не затрагивались.
- Altium/SOLIDWORKS не завершались агентом; второй экземпляр не запускался.
- Cache artifacts и CAD binaries в Git не добавлялись.
- `source` и PR #59–#67 не изменялись.

## 8. Git

- Base: `ce91f1197a84440d3f1cbdedfa29e6b022ea8a75` (PR #67 head).
- Branch: `agent/BRIDGE-000105-cache-runtime-acceptance`.
- Кодовых изменений нет; это report-only runtime acceptance.
- Implementation SHA: не применимо.
- Report SHA: `3230a2558fa89cd665ae8872037f7dbe5ee8aa7f`.
- Link SHA: коммит, добавляющий PR-ссылку (HEAD ветки).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/68 → `source`. Не смержен, `source` не изменялся.
