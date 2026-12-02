---
id: BRIDGE-000102
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-02T15:10:00+03:00
updated: 2026-12-02T15:10:00+03:00
base: source
branch: agent/BRIDGE-000102-cli-deployment
commit: c8d6e0b5bde662537e25b3fbe9331ee370489bcc
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/65
related: [BRIDGE-000101, BRIDGE-000100, BRIDGE-000091, BRIDGE-000090]
---

# BRIDGE-000102 — CLI Deployment and Runtime Discovery

## 1. Итог

**Статус: `blocked`. Passed = false.**

Реализация и изолированная проверка deployment/discovery завершены:

- Add-in и CLI собираются в один artifact с versioned installation manifest;
- CLI находится без Git-репозитория и без current working directory;
- explicit override не маскируется fallback;
- проверяются имя, запуск и версия CLI;
- панель раздельно показывает Add-in, CLI, SOLIDWORKS и Bridge readiness;
- в панели есть `Browse...` / `Validate` / `Clear` для CLI path;
- settings сохраняются атомарно.

**Runtime-проверка на установленном Altium не выполнена:** установленный Add-in остаётся
0.4.0, а заменить DLL в работающем Altium и перезапустить процесс запрещено условиями задачи.
Оператор должен разрешить установку artifact 0.4.1 и перезапуск Altium; после этого
BRIDGE-000101 повторяется на той же тестовой копии PCB.

| Критерий §12 | Результат |
|---|---|
| Установка содержит согласованные Add-in и CLI | да, artifact 0.4.1 (локально) |
| CLI discovery без Git repository | да, проверено на temp installation root |
| Precedence resolver | да, unit + integration |
| Неверный explicit path не маскируется fallback | да |
| Version compatibility | да, manifest + `--version` probe |
| UI раздельно показывает Add-in/CLI/SOLIDWORKS/Bridge | да в коде и presenter tests; не в живом Altium |
| CLI settings можно изменить документированным способом | да, поле + Browse/Validate/Clear |
| Чистая установка и обновление в изолированной среде | да, temp roots |
| Пользовательские настройки сохраняются | да, SHA settings не изменился при update |
| Release build | 0 warnings / 0 errors |
| Полный набор тестов | 976 passed |
| Нет изменений PCB/CAD | да; Altium/SOLIDWORKS не изменялись |

## 2. Dependency graph

| PR | Head | Base |
|---|---|---|
| #59 identity | `d655858acb2a29876e76f9e94440ee630348eb62` | `source` `0549a80` |
| #60 BRIDGE-000097 | `f3abb1622378342e407abac03e7ddcafac826cd2` | `source` |
| #61 BRIDGE-000098 | `639ef37e86743304a782feeff4fef0871e01b43a` | `source` |
| #62 BRIDGE-000099 | `932708e16c776a2f5453f3d94438e2e4b1b881f6` | `source` |
| #63 BRIDGE-000100 | `9e84171cb2ea1da50c1ede0bd6e583da468a47d7` | `source` |
| #64 BRIDGE-000101 | `af75821f918ab00a7524fa56fe905ed4f2d4756f` | `source` |

Integration HEAD для этой задачи — `9e84171`; ветка создана от него. PR #59–#64 открыты и
не смержены; `source` `0549a80` не изменялся.

## 3. Installation contract (D-036)

Единый artifact:

```text
EcadMcadBridge/
    Extensions/EcadMcadBridge/      Add-in dll + Core + deps + .ins/.rcs
    Tools/EcadMcadBridge.SolidWorks.Smoke/   CLI + runtime dependencies
    manifests/bridge-installation.json
    INSTALL.md
```

Допустим и рекомендован вариант, когда `Tools` и `manifests` лежат внутри
`Extensions/EcadMcadBridge`; resolver находит manifest по предкам каталога Add-in (не более
четырёх уровней). Current working directory и случайный поиск по диску не используются.

D-036 зафиксировал контракт в `.agent/DECISIONS.md`.

## 4. CLI discovery

`BridgeCliResolver` использует строгий precedence:

1. `BridgeUiSettings.CliPath` — абсолютный явный путь.
2. `ECAD_MCAD_BRIDGE_CLI`.
3. `manifests/bridge-installation.json` → `cliRelativePath`.
4. `<installation root>/Tools/EcadMcadBridge.SolidWorks.Smoke/EcadMcadBridge.SolidWorks.Smoke.exe`.

Проверки:

- путь приводится к абсолютному; относительный explicit path отклоняется;
- файл существует и является `*.exe` с ожидаемым именем
  `EcadMcadBridge.SolidWorks.Smoke.exe`;
- CLI запускается с `--version` (timeout 5 с, exit code 0, `productVersion=`);
- версия не ниже `minimumSupportedCliVersion`;
- для manifest версия CLI должна точно совпадать с `cliVersion`, а `addinVersion` — с
  загруженным Add-in 0.4.1;
- явный, но неверный source возвращает `InvalidConfiguration` и **не** переходит к
  environment/manifest/fallback;
- коды состояния: `Available`, `Missing`, `InvalidConfiguration`, `Incompatible`,
  `InvalidManifest`.

`ProcessBridgeUiBackend.ResolveExecutable` с repository-relative поиском удалён; production
код больше не знает о `tools/` рядом с исходниками.

## 5. Installation manifest

`manifests/bridge-installation.json`, schemaVersion `1`:

| Поле | Назначение |
|---|---|
| `schemaVersion` | целое; неизвестная major-версия отклоняется |
| `productVersion` | версия продукта |
| `addinVersion` | должна совпадать с загруженным Add-in |
| `cliVersion` | должна совпадать с результатом `--version` |
| `cliRelativePath` | относительный путь без `..` |
| `minimumSupportedCliVersion` | нижняя граница совместимости |
| `supportedAltiumVersionRange` | декларативный диапазон AD 26 (диагностика) |
| `installationId` | GUID |
| `manifestFingerprint` | SHA-256 канонических полей |

Manifest валидируется до запуска CLI; отсутствующие поля, неизвестная schema, неверный
fingerprint, `..` в пути и несовпадение версий дают `InvalidManifest`/`Incompatible`.
Секретов и персональных данных нет.

## 6. UI runtime status

`BridgePanelSnapshot` теперь содержит `Cli` и `Readiness`; `BridgeSolidWorksStatus` имеет
`Checked`, чтобы «не проверяли» не выдавалось за «not connected».

Панель показывает одной строкой:

```text
Add-in: loaded | CLI: available 0.4.1 (installation manifest) | SOLIDWORKS: connected 34.3.2 | Bridge: ready
```

и независимые состояния в остальных случаях:

- CLI missing/invalid/incompatible/manifest invalid;
- SOLIDWORKS `unknown (not checked)`, `not connected`, `connected`;
- Bridge `ready` / `blocked` / `busy`; `ready` только при доступном CLI и фактически
  подключённом SOLIDWORKS.

При отсутствии CLI backend не вызывается, `SOLIDWORKS` остаётся `unknown`, `Bridge` —
`blocked`; ложного успеха нет.

## 7. Settings UX

В панели добавлены:

- поле `Bridge CLI executable:`;
- `Browse...` (OpenFileDialog, только `.exe`);
- `Validate` — resolve + `--ui-status`, без чтения PCB;
- `Clear` — снимает override и снова разрешает environment/manifest/fallback.

Изменение пути пересоздаёт backend в текущем lifecycle, без перезапуска Altium.
`BridgeUiSettingsStore.Save` пишет временный файл и атомарно заменяет целевой; при ошибке
исходный `ui-settings.json` остаётся нетронутым.

## 8. Deployment artifact и изолированные проверки

Собрано:

```powershell
tools/deploy/Build-BridgeDeployment.ps1 -OutputRoot %TEMP%\bridge-102-deployment -Force -Verify
```

Результат:

```text
Deployment artifact: C:\Users\Anton\AppData\Local\Temp\bridge-102-deployment
Add-in: 0.4.1
CLI:    0.4.1
Manifest: ...\manifests\bridge-installation.json
```

### 8.1. Чистая установка

Resolver запущен из artifact (`Extensions\EcadMcadBridge`):

```text
state=Available
source=InstallationManifest
version=0.4.1
path=...\Tools\EcadMcadBridge.SolidWorks.Smoke\EcadMcadBridge.SolidWorks.Smoke.exe
```

### 8.2. Вариант «Tools/manifests внутри Extension»

`Tools` и `manifests` перемещены в `Extensions\EcadMcadBridge`:

```text
state=Available source=InstallationManifest version=0.4.1
```

### 8.3. Fallback без manifest

Manifest удалён; найден документированный `Tools`:

```text
state=Available source=InstallationRoot version=0.4.1
```

### 8.4. Обновление с 0.4.0

В temp install root создан manifest с `addinVersion=0.4.0` и сохранён пользовательский
`ui-settings.json`:

```text
old: state=Incompatible
     The installation manifest targets Add-in 0.4.0 but the loaded Add-in is 0.4.1.
new: state=Available source=InstallationManifest version=0.4.1
settings SHA-256 before/after: 7FB9E485...7BD5BB (unchanged)
```

### 8.5. Явный неверный path

```text
state=InvalidConfiguration
source=Settings
message=The configured CLI executable does not exist: C:\missing\EcadMcadBridge.SolidWorks.Smoke.exe
```

Fallback при этом не использовался.

### 8.6. Runtime status dependencies

Harness с реальным resolver, artifact CLI и запущенным SOLIDWORKS:

```text
resolved         cli=Available cliVersion=0.4.1 swChecked=True swConnected=True readiness=Blocked
                 state=NotConnected message=SOLIDWORKS is connected, but no assembly is selected.
missing-override cli=InvalidConfiguration swChecked=False swConnected=False readiness=Blocked
                 state=Error message=The configured CLI executable does not exist: ...
```

Artifact CLI `--ui-status`:

```text
mode=ui-status connected=True version=34.3.2 build=sw2026_SP03/d260702.008/ type=none
```

## 9. Тесты и сборка

- `dotnet build EcadMcadBridge.sln -c Release` — **0 warnings / 0 errors**.
- `dotnet test EcadMcadBridge.sln -c Release --no-build` — **976 passed**
  (Core 241, SOLIDWORKS 418, Altium 317).
- Новые Altium tests: 16 discovery/manifest/settings и 4 presenter status tests:
  - explicit/environment/manifest/fallback precedence;
  - missing/invalid/incompatible/malformed manifest;
  - spaces/Unicode installation path;
  - fingerprint/schema/required fields;
  - settings atomic save;
  - missing CLI vs SOLIDWORKS status independence;
  - invalid override not masked;
  - backend recreation on path change;
  - readiness.

## 10. Ограничения и необходимые действия оператора

1. Живой Altium не обновлялся: установленная версия остаётся 0.4.0, новый artifact — 0.4.1.
   Замена DLL в работающем процессе и перезапуск Altium запрещены условиями задачи.
2. Поэтому UI-сценарии BRIDGE-000101 (Preview/Apply/NoOp через панель) не проверялись в
   этой задаче; presenter/status logic проверена unit-тестами и runtime-harness без Altium.
3. `supportedAltiumVersionRange` декларативен; для AD 26 не добавлялся недокументированный
   API определения версии.
4. Для завершения приёмки оператору нужно:
   - разрешить установку artifact `%TEMP%\bridge-102-deployment` (Add-in 0.4.1 + CLI);
   - разрешить перезапуск Altium;
   - повторить BRIDGE-000101 на `a-r3-control.PcbDoc` (копия) и
     `BRIDGE-000092-owned.SLDASM`.
5. Исходная PCB и пользовательские CAD-документы не открывались и не изменялись; процессов
   Altium/SOLIDWORKS не запускалось и не завершалось; второй экземпляр не запускался.
6. Deployment artifact и снимки не добавлены в Git; в Git только исходники, тесты, скрипт,
   README и отчёт.

## 11. Git

- Base (integration HEAD): `9e84171cb2ea1da50c1ede0bd6e583da468a47d7`.
- Ветка: `agent/BRIDGE-000102-cli-deployment`.
- Implementation: код discovery/manifest/status/settings + tests + deployment script.
- Implementation SHA: `c8d6e0b5bde662537e25b3fbe9331ee370489bcc`.
- Test-isolation follow-up SHA: `6f8f4056bc75c28f38b3202108502b2dddfff3a9`.
- Report SHA: `be975ae8cfdef0c49230ee5dde7bca63d819b62b`.
- Link SHA: коммит, добавляющий PR-ссылку (HEAD ветки).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/65 → `source`. Не смержен, `source` не изменялся.
