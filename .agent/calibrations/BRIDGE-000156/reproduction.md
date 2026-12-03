# BRIDGE-000156 — Reproduction

## Environment

| Параметр | Значение |
|---|---|
| Altium Designer | 26.12.2.9 (X2.EXE, PID 30536) |
| Установленный Bridge Add-in | UI-сборка BRIDGE-000154 (`Import Altium → SOLIDWORKS`) |
| Board | `D:\Git\Projects\mdm15-1v05m_electric\Dev_board.PcbDoc` |
| Board SHA-256 | `185acf37a95ea46917a2ff567911f345808eaa23c6b1ea31f51fc00379d927fa` |
| SOLIDWORKS | 2026 SP3.2, 34.3.2.1 (connected) |
| CLI | available 0.4.1 (installation manifest) |

## Исходное состояние

Панель открыта командой `EcadMcadBridge:BridgeOpenPanel`. На панели:

- `Status: error`;
- `Bridge: blocked`;
- `No snapshot yet`;
- кнопки Import видимы и `Enabled=True` (подтверждено UI Automation);
- в поле комментария `123`.

Скриншот: `screenshots\repro-old-ui-panel.png` (панель, без изображения платы).

## Нажатие Import

Кнопка найдена через UI Automation:

```text
name='Import  Altium  SOLIDWORKS' enabled=True
```

Вызван `InvokePattern.Invoke()` (не координатный клик). Это доказывает, что
нажатие доходит до WinForms-кнопки.

Фактический лог (`%TEMP%\EcadMcadBridge\logs\bridge.log`):

```text
2026-12-03T23:20:05Z INFO EXCHANGE_IMPORT_START direction=altium-to-solidworks
... ADAPTER ... Board Cutout region 174 ... not exported
2026-12-03T23:20:07Z INFO MODEL_EXPORT_SUMMARY components=130 bodies=130 withModel=130 ...
2026-12-03T23:20:08Z INFO BOARD_MODEL_EXPORT boardStepSize=214305 ...
2026-12-03T23:20:08Z ERROR EMB-VAL-009 board.outline.contours[1].segments[31]: Line segment has zero length.
2026-12-03T23:20:08Z ERROR EMB-VAL-009 board.outline.contours[2].segments[31]: Line segment has zero length.
2026-12-03T23:20:08Z ERROR EMB-VAL-009 board.outline.contours[3].segments[31]: Line segment has zero length.
2026-12-03T23:20:08Z ERROR EMB-VAL-009 board.outline.contours[4].segments[31]: Line segment has zero length.
2026-12-03T23:20:08Z WARN EXPORT_REQUEST_END requestId=e270ea7f... outcome=Failed error=EMB-VAL-009 ...
```

То есть обработчик **вызывается**: чтение платы, экспорт 130 тел и board STEP
выполнены, импорт дошёл до экспорта пакета и упал на валидации контура.

## Что увидел пользователь

Скриншот `screenshots\repro-old-ui-panel.png`: панель визуально не изменилась
(кроме фокуса на кнопке). Статус `Status: error` был и до нажатия.

UI Automation показывает, что полный текст ошибки **есть** в контроле:

```text
control: Text @1511,732 size 65x31
Exchange Package export did not complete.
status=Failed
requestId=e270ea7f... correlationId=6fc3e89a... invocationId=b36de63a...
EMB-VAL-009 at board.outline.contours[1].segments[31]: Line segment has zero length.
selected=130 exported=130 skipped=0
...
```

Контрол статуса имеет размер **65 × 31 px** и обрезает сообщение. Визуально
виден только пустой/узкий прямоугольник; ошибка не читается. Это и есть
«визуально ничего не происходит».

## Вывод

Дефект **не** в command binding, не в `Enabled` и не в отсутствии Click
handler:

- кнопка enabled;
- Click handler вызван;
- импорт реально стартовал (лог);
- результат (ошибка) передан в UI;
- но статусный контрол обрезан до 65 px, поэтому результата не видно.

Дополнительно сам импорт не может завершиться успешно на обновлённой
PcbDoc: `AltiumOutlineReader` выдаёт zero-length сегмент в четырёх
контурах mounting holes, и Core-валидатор отклоняет пакет (`EMB-VAL-009`).

## Недоступный источник

Сценарий недоступного CLI/источника проверен на новом UI в host-harness:
`ui-blocked.png` — `Import: Blocked`, сообщение «Bridge CLI is not
available: Bridge CLI is missing.», diagnostic id. В старом UI такой же
результат попал бы в обрезанный статус.

## Ограничение

Новый Add-in DLL не может быть загружен в уже запущенный Altium без
перезапуска процесса; перезапуск Altium запрещён условиями задачи. Поэтому
реальный успешный импорт после исправления не подтверждён (`partial`);
воспроизведение дефекта и проверка нового UI выполнены.
