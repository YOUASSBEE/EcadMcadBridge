---
id: BRIDGE-000090
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T01:45:00+03:00
updated: 2026-12-01T01:45:00+03:00
base: b18e4a7
branch: agent/BRIDGE-000090-altium-ui-runtime
commit: dec5ed1
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/53
related: [BRIDGE-000088, BRIDGE-000089, BRIDGE-000090]
---

# BRIDGE-000090 — Панель `ECAD-MCAD Bridge` в реальном Altium Designer

## 1. Итог

Что сделано:

- Добавлена команда `BridgeOpenPanel` (`Tools → ECAD-MCAD Bridge`), которая показывает панель
  через документированный `IClient.GetGUIManager()` → `IGUIManager.SetPanelVisibleInCurrentForm` /
  `SetPanelActiveInCurrentForm`.
- Добавлен ограниченный по времени авто-показ панели из idle (`ServerModule.ApplicationIdleImpl`),
  потому что при загрузке модуля активной формы редактора ещё нет и одиночный показ невозможен.
- Добавлена диагностика жизненного цикла панели в `%TEMP%\EcadMcadBridge\logs\bridge.log`:
  `BOOTSTRAP_MODULE`, `PANEL_REGISTER_START`, `PANEL_FORM_CREATED`, `PANEL_REGISTERED`,
  `PANEL_SHOW_REQUEST`, `PANEL_NOT_APPLICABLE`, `PANEL_VISIBILITY`, `PANEL_VISIBLE`,
  `PANEL_AUTOSHOW`, `PANEL_SHOW_RESULT`, `COMMAND_INVOKED`, `PANEL_SHOW_UNAVAILABLE`,
  `PANEL_SHOW_ERROR`, `PANEL_REGISTER_ERROR`, `PANEL_FORM_LOAD`, `PANEL_FORM_CLOSING`,
  `PANEL_FORM_CLOSED`. Ошибка регистрации панели больше не роняет сервер: регистрируется
  fallback-панель с текстом ошибки, а причина пишется в лог.
- Пункты меню расширены: `ECAD-MCAD Bridge` (открытие панели) добавлен в `Tools` рядом с
  существующими `Bridge: *`; в `.ins` добавлена команда и сохранён `PanelInfo`
  (`DocumentKinds 'PCB'`).

Что проверено в реальном AD 26.12.2.9 (окно, мышь, UIA, лог): панель с заголовком
`ECAD-MCAD Bridge` открывается, живёт с закрытием/повторным открытием, переживает перезапуск
Altium, вкладки `Components`/`Changes`/`Geometry`/`Execution`/`Assembly`/`Operation Log` и основные
кнопки отрисовываются и реагируют.

Что не делалось (сознательно): реальная синхронизация с SOLIDWORKS, сохранение пользовательских
PCB, изменение `source`, production Bottom/Native/External placement, установщик/Registry.

## 2. Изменённые файлы

- `src/EcadMcadBridge.Altium/Bootstrap/BridgePanel.cs`
  - `BridgePanelHost`: `_shower`, `Show(bool notify)`, `TryAutoShow()` с лимитом 12 попыток и
    интервалом 1 с; логирование жизненного цикла формы и видимости.
  - `BridgeErrorPanelForm` — fallback-панель при ошибке конструирования UI.
  - `BridgeServerModule.RegisterViews`: `try/catch`, `PANEL_REGISTERED`, `BridgePanelHost.TryAutoShow()`;
    `ShowPanel(IClient)` (валидность формы → видимость → активность) и
    `protected override void ApplicationIdleImpl()`.
- `src/EcadMcadBridge.Altium/Bootstrap/BridgePanelCommands.cs`
  - `OpenPanelCommand`, `ExecuteOpenPanel`, лог `COMMAND_INVOKED` для открытия и обновления.
- `src/EcadMcadBridge.Altium/Bootstrap/BridgeServerModule.cs`
  - регистрация `BridgeOpenPanel` и вывод её в `BOOTSTRAP_COMMANDS`.
- `src/EcadMcadBridge.Altium/Installation/EcadMcadBridge.ins`
  - секция `Command` для `BridgeOpenPanel`.
- `src/EcadMcadBridge.Altium/Installation/EcadMcadBridge.rcs`
  - `PL` для `BridgeOpenPanel` (`Caption='ECAD-MCAD Bridge'`) и `Insertion` в `Tools`
    (`TargetID='MNPCB_Tools10'`, `InsertType='Before'`, `RefID0='MNPCB_Tools100'`).
- `.agent/SDK_API_LEDGER.md`
  - раздел 2.12: `C-122`…`C-125` (GUI manager, panel visibility API, `ApplicationIdleImpl`,
    проверенная вставка меню + `PanelInfo`).

## 3. Принятые решения и обоснование

1. **Показ панели только через документированный `IGUIManager`.** Reflection, `dynamic` и
   недокументированные DispId не использовались; сигнатуры подтверждены `ildasm` по
   `Altium.SDK.dll` / `Altium.SDK.Interfaces.dll` и вызовом в AD 26.12.2.9.
2. **Авто-показ на idle, а не в конструкторе модуля.** При `RegisterViews` активной формы редактора
   нет: `IsPanelValidInCurrentForm` возвращает `False`. Поэтому первая попытка логируется как
   `PANEL_NOT_APPLICABLE`, а показ выполняется из `ApplicationIdleImpl` (максимум 12 попыток,
   не чаще 1 раза в секунду). После успеха или исчерпания попыток попытки прекращаются, чтобы не
   воевать с оператором, который закрыл панель.
3. **Команда открытия как основной путь.** `Tools → ECAD-MCAD Bridge` работает в любой момент,
   когда активен PCB-документ, и пишет `COMMAND_INVOKED BridgeOpenPanel` → `PANEL_SHOW_RESULT shown`.
   Если PCB не активен, команда показывает предупреждение с путём к логу, а не молчит.
4. **Ошибки UI не роняют сервер.** Ошибка конструктора формы даёт видимую fallback-панель с
   текстом ошибки; ошибка регистрации — предупреждение и запись в лог. Это делает проблему
   диагностируемой на машине оператора без отладчика.
5. **`PANEL_VISIBILITY` вместо `PANEL_FORM_CLOSED` при скрытии.** Altium скрывает панель, не
   уничтожая WinForms-форму, поэтому `FormClosing/FormClosed` при закрытии панели через `Panels`
   не наступают; фактическое событие — `VisibleChanged` (`visible=True/False`). Маркеры
   `PANEL_FORM_CLOSING/CLOSED` остаются для уничтожения формы; в этом прогоне они не наблюдались —
   процесс AD завершается целиком, отдельного уничтожения формы в логе нет.

## 4. Неподтверждённые вопросы и риски

- **V-11 (регистрация расширения) остаётся открытой.** Обновление в этом прогоне выполнено ручной
  заменой файлов в `C:\ProgramData\Altium\Altium Designer {…}\Extensions\EcadMcadBridge` (бэкап
  прежней версии: `%TEMP%\bridge-090-installed-backup-af74c1030f8a4b489f64eca76b063671`).
  Полноценный установщик/Registry по-прежнему вне scope.
- **Путь к CLI.** Установленная копия не видит репозиторный `tools`; в прогоне путь задавался
  переменной `ECAD_MCAD_BRIDGE_CLI`. Оператору нужно указать `CliPath` в настройках панели
  (сохраняется в `BridgeUiSettingsStore`); это ограничение существует с BRIDGE-000088 и не
  менялось этой задачей.
- **Панель валидна только в формах PCB** (`DocumentKinds 'PCB'`). В схематике/библиотеках команда
  покажет предупреждение; это осознанное ограничение, а не дефект.
- **Авто-показ после перезапуска.** Если оператор закрыл панель перед выходом, после следующего
  старта она откроется один раз автоматически (по требованию «панель должна быть видна после
  рестарта»). Если такое поведение нежелательно, это отдельное продуктовое решение.
- **Стенд оператора.** Прогон выполнялся на его профиле AD; используется копия тестовой платы в
  `%TEMP%\bridge-090-runtime-6b624f35f65942079158f2d717285896\BridgePanelSmoke.PcbDoc`.
  Пользовательские PCB/STEP не изменялись и не сохранялись; SOLIDWORKS sync не запускался
  (`Sync: Ready`, без apply).
- В отчёте BRIDGE-000088/000089 ручной GUI smoke не заявлялся; данная задача закрывает именно
  этот пробел для панели (не для синхронизации).

## 5. Проверки

Среда:

- Altium Designer 26.12.2.9 (Enterprise), `E:\Program Files\Altium\AD26\X2.EXE`.
- Add-in: `EcadMcadBridge` 0.4.0.0, CLR 10.0.10, `net10.0-windows`.
- SOLIDWORKS 2026 (interop 34.3.2): обнаружен панелью как `34.3.2 build sw2026 SP02...`, только
  чтение статуса.

Сборка и тесты:

- `dotnet build -c Release` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build` — **OK**: 886 passed, 0 failed (Core 229, Altium 287,
  SOLIDWORKS 370).

Реальный runtime smoke (AD 26.12.2.9, тестовая копия платы, `-N` второй экземпляр):

1. После установки новой сборки и старта AD (22:35:47) и при повторном старте из состояния
   «панель закрыта» (22:40:21) панель открывается автоматически:

   ```text
   22:40:21 BOOTSTRAP_FACTORY  addin=0.4.0 clr=10.0.10
   22:40:21 BOOTSTRAP_COMMANDS commands=ExportSmokeSnapshot,ExportBoardSnapshot,BridgeOpenPanel,BridgeRefresh,...
   22:40:21 PANEL_REGISTERED   name=EcadMcadBridgePanel caption=ECAD-MCAD Bridge
   22:40:21 PANEL_SHOW_REQUEST validInCurrentForm=False
   22:40:21 PANEL_NOT_APPLICABLE reason=no PCB form is current
   22:40:44 PANEL_FORM_LOAD    name=EcadMcadBridgePanel
   22:40:44 PANEL_VISIBILITY   visible=True
   22:40:55 PANEL_SHOW_REQUEST validInCurrentForm=True
   22:40:55 PANEL_VISIBLE      visible=True
   22:40:55 PANEL_AUTOSHOW     result=shown
   ```

2. Закрытие через `Panels → ECAD-MCAD Bridge` и повторное открытие через
   `Tools → ECAD-MCAD Bridge`:

   ```text
   22:42:07 PANEL_VISIBILITY   visible=False
   22:42:28 COMMAND_INVOKED    BridgeOpenPanel
   22:42:28 PANEL_SHOW_REQUEST validInCurrentForm=True
   22:42:28 PANEL_VISIBILITY   visible=True
   22:42:28 PANEL_VISIBLE      visible=True
   22:42:28 PANEL_SHOW_RESULT  shown
   ```

3. UI-подтверждение (UIA + скриншоты): в `Tools` присутствуют `ECAD-MCAD Bridge`,
   `Bridge: Refresh`, `Bridge: Prepare Geometry`, `Bridge: Refresh Preview`,
   `Bridge: Preview Selected`, `Bridge: Synchronize`, `Bridge: Cancel`, `Bridge: Reconcile`,
   `Bridge: Open Report`; панель видна в доке справа (rect 825,101–1917,957) с заголовком
   `ECAD-MCAD Bridge`; вкладки `Components`, `Changes`, `Geometry`, `Execution`, `Assembly`,
   `Operation Log` переключаются; таблица компонентов (75 позиций) с колонками
   Designator/Component ID/Footprint/Side/X/Y/Rotation/Geometry/SOLIDWORKS/Sync status,
   панель деталей (ECAD/Geometry), фильтры `All/Changed/Missing Geometry/Blocked/Clear Selection`,
   кнопки `Refresh`…`Open Report` кликабельны; `Assembly` показывает путь сборки, счётчики
   occurrences/ECAD identities и статус `save/reopen`.
4. Команда `Bridge: Refresh` в этом прогоне отработала до чтения платы и была отклонена
   существующим Top-only gate (`No selected component satisfied the Top-only contract`) —
   ожидаемое поведение контракта D-024/D-026, мутаций нет.

Ограничение прогона: AD запускался вторым экземпляром (`-N`), чтобы не трогать сессию оператора
с его проектом; использовалась только тестовая копия платы.

## 6. Commit SHA и PR

- Implementation commit: `4c260f4` (`BRIDGE-000090: open the Bridge panel from Altium and log its
  lifecycle`).
- Report commits: `dec5ed1` (report), финальный коммит с ссылкой на PR — см. историю PR.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/53 (base `source`, без merge).

## 7. История изменений

- Итерация 1: команда `BridgeOpenPanel`, показ через `IGUIManager`, диагностика регистрации,
  `.ins`/`.rcs`, ручная установка сборки в ProgramData.
- Итерация 2: авто-показ из `ApplicationIdleImpl` (вместо одиночной попытки при регистрации),
  `PANEL_NOT_APPLICABLE` вместо ложного WARN, fallback-панель при ошибке UI.
- Итерация 3: `PANEL_VISIBILITY` по `VisibleChanged`; повторный runtime smoke (старт, закрытие,
  открытие командой) и полный прогон тестов.
