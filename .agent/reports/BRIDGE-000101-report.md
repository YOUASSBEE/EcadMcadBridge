---
id: BRIDGE-000101
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-02T14:20:00+03:00
updated: 2026-12-02T14:20:00+03:00
base: source
branch: agent/BRIDGE-000101-engineer-workflow-acceptance
commit: 76ba6778a3d885d6d632dd921d0cbc3f9f949302
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/64
related: [BRIDGE-000100, BRIDGE-000099, BRIDGE-000098, BRIDGE-000091, BRIDGE-000090]
---

# BRIDGE-000101 — Altium Engineer Workflow Acceptance

## 1. Итог

**Статус: `blocked`. Passed = false.**

Основной пользовательский сценарий `Import Altium → SOLIDWORKS` через панель Altium
**не может быть выполнен в текущей установке**: установленный Add-in не находит CLI-исполнитель
Bridge (`The Bridge command executable was not found`), а в панели нет средства указать путь.
Из-за этого недоступны Preview, Apply и Repeat NoOp через UI. Runtime-часть остановлена без
рискованных операций; PCB не изменялась.

| Критерий §14 | Результат |
|---|---|
| Current PCB определяется | частично: имя проекта/платы показано, полный путь — нет |
| Snapshot и revision history | не проверены: backend недоступен; новых ревизий не создано |
| Preview соответствует состоянию | не проверен: Preview не запускался |
| Apply через UI | не выполнялся |
| Progress отражает реальное выполнение | частично: операция стартует, кнопки блокируются, ошибка возвращает панель в рабочее состояние |
| Save/Reopen | не проверен в этом прогоне (подтверждён в BRIDGE-000099/000100) |
| Repeat Sync NoOp | не проверен через UI |
| SHA Assembly/sidecar при NoOp | не применимо: NoOp через UI не запускался |
| Пользовательские документы не затронуты | да |
| Исходная PCB не изменена | да, SHA-256 совпадает до/после |
| Reverse direction обозначен analysis-only | да, текст в панели; фактический анализ не выполнен из-за backend |
| Release build | 0 warnings / 0 errors |
| Полный набор тестов | 956 пройдено, 0 failed |
| Runtime report | этот отчёт |

## 2. Dependency graph

| PR | Head | Base |
|---|---|---|
| #59 identity | `d655858acb2a29876e76f9e94440ee630348eb62` | `source` `0549a80` |
| #60 BRIDGE-000097 | `f3abb1622378342e407abac03e7ddcafac826cd2` | `source` |
| #61 BRIDGE-000098 | `639ef37e86743304a782feeff4fef0871e01b43a` | `source` |
| #62 BRIDGE-000099 | `932708e16c776a2f5453f3d94438e2e4b1b881f6` | `source` |
| #63 BRIDGE-000100 | `9e84171cb2ea1da50c1ede0bd6e583da468a47d7` | `source` |

Фактический integration HEAD для этой задачи — `9e84171` (содержит BRIDGE-000096, 000098,
000100). Ветка создана от него. Все PR #59–#63 открыты и не смержены; `source` `0549a80`
не изменялся.

## 3. Runtime preflight

| Проверка | Результат |
|---|---|
| Altium Designer | `26.12.2.9` Enterprise, PID 8628, running, responding |
| Документы Altium до начала | 13 script-документов, активного документа нет, несохранённых нет |
| Пользовательская PCB | **не открыта**; исходный `.PcbDoc` на диске не найден |
| Bridge panel | зарегистрирована (`PANEL_REGISTERED`), после открытия PCB видима |
| Установленный Add-in | `EcadMcadBridge` 0.4.0, ProductVersion `1.0.0+724d897…`, файлы от 01.12.2026 12:17 |
| SDK / Adapter | Add-in загружен, панель строится; установленная сборка соответствует BRIDGE-000091 UI |
| Bridge CLI | **не найден**; `ui-settings.json.cliPath = null`, `ECAD_MCAD_BRIDGE_CLI` не задан |
| SOLIDWORKS | PID 31484, `34.3.2`, build `sw2026_SP03/d260702.008`, connected=True, activeType=none, документов нет |
| Package/Assembly | `1ef17806-a69c-48cc-9140-ada6cc556c2d` и `BRIDGE-000092-owned.SLDASM` валидны (BRIDGE-000099/000100) |
| Свободная память | ~38.7 ГБ |
| Свободный диск D: | ~135.9 ГБ |
| Второй экземпляр Altium | не запускался |
| Завершение процессов | не выполнялось |

Исходная PCB оператора не открыта и на диске не найдена. Для проверки UI использована
**побайтовая копия** платы из Bridge-owned test area:

- `C:\Users\Anton\AppData\Local\Temp\bridge-093-runtime\a-r3-control.PcbDoc`
- SHA-256 `69C62604A25972BDE59C65A98866793BC2D8674C211735748728E4E4A7AC3D67`
- совпадает с `documentSha256` пакета `1ef17806…` (`source.documentFileName = a-r3-control.PcbDoc`);
- размер 54 498 816 байт, `modified=false`, после прогона SHA и mtime не изменились.

Это не произвольная подмена: содержимое платы доказано хешем пакета. Исходный файл
пользователя не открывался и не сохранялся.

## 4. Фактический UI inventory

Скриншоты (вне Git, `%TEMP%`):

- `bridge-101-preflight.png` — Altium без документа (панель не видна);
- `bridge-101-pcb-open.png` — панель после открытия PCB;
- `bridge-101-panel-crop.png` — панель крупным планом;
- `bridge-101-import-panel.png` — после попытки Import;
- `bridge-101-reverse.png` — после попытки reverse analysis.

Фактически панель показывает:

| Область | Что видно |
|---|---|
| Заголовок | `ECAD-MCAD Bridge` |
| Current PCB | `Project: a-r3-control \| Board: a-r3-control.PcbDoc` |
| Состояние | `Status: error \| Last exchange: none` |
| SOLIDWORKS | `SOLIDWORKS: not connected` |
| Кнопки | `Import Altium → SOLIDWORKS`, `Import SOLIDWORKS → Altium` |
| Комментарий | `First assembly` (сохранён из настроек) |
| Current board snapshot | `No snapshot yet`, `Run Import Altium → SOLIDWORKS to create revision 1.` |
| Revision history | пусто, `No revisions yet.` |
| Progress | поле статуса и пустой progress bar, `Cancel` недоступен, `Open report` доступен |
| Operation log | `The Bridge command executable was not found:` |
| Footer | `Altium → SOLIDWORKS transfers verified geometry. SOLIDWORKS → Altium is a read-only analysis; the PCB is never modified.` |

Чего в панели **нет** (и это подтверждает дефект готовности):

- полного пути текущей PCB (только имя файла);
- fingerprint/времени snapshot, числа компонентов, подготовленной геометрии, Top/Bottom,
  статуса последнего экспорта — поскольку snapshot не создан;
- поля/кнопки настройки пути к Bridge CLI;
- отдельного сообщения «Bridge backend недоступен»: вместо этого показано
  `SOLIDWORKS: not connected`, хотя SOLIDWORKS запущен и CLI `--ui-status` возвращает
  `connected=True`.

## 5. Сценарии A–E

### A. Current PCB и Snapshot — blocked

- Панель корректно показывает имя проекта/платы и что snapshot отсутствует.
- Snapshot создать нельзя: `ImportCoreAsync` доходит до `GetStatusAsync`, backend CLI отсутствует,
  операция завершается `Status: error`, запись ревизии не выполняется.
- Новая ревизия не создана (история пуста); ложных ревизий нет.
- Стабильность fingerprint на неизменённой PCB не проверена.
- SHA PCB до/после: `69C62604…3D67` / `69C62604…3D67`, unchanged.

### B. Preview — blocked

- Preview не запускался: до него не дошло из-за отсутствия CLI.
- Package не создавался, CAD-мутаций нет.
- Ложного `canApply=true`/успеха нет: панель остаётся в `error`.
- Ожидаемые `add=0 preserve=371` через UI не подтверждены.

### C. Apply — blocked

- Apply не запускался: нет Preview, нет подтверждения, backend недоступен.
- Bridge-owned Assembly не открывалась, SOLIDWORKS-документы не изменялись.

### D. Repeat Sync через UI — blocked

- Повторный Import также завершился ошибкой backend до Preview/Apply.
- NoOp через UI не получен; SHA Assembly/sidecar в этом прогоне не проверялись.
- Результаты BRIDGE-000100 (NoOp через CLI) **не подменяют** UI acceptance.

### E. Ошибки и восстановление — частично

| Случай | Результат |
|---|---|
| Нет открытого PCB до начала | панель не показывалась; `PANEL_AUTOSHOW result=deferred; open it from Tools > ECAD-MCAD Bridge` |
| Нет CLI backend | панель `Status: error`, лог `The Bridge command executable was not found:`, ложного успеха нет |
| Повторный Import | та же ошибка; ревизия не создаётся; панель возвращается в рабочее состояние |
| Нет SOLIDWORKS | не проверялось: процесс не завершался (запрещено); CLI-статус показывает connected=True |
| Нет sidecar / stale preview / неизвестная identity / неполный inventory | через UI недостижимы без backend; unit/integration tests не выдаются за runtime |
| Отмена Apply / ошибка во время Apply | не проверялись: Apply не запускался |

Операции не зависают: первый Import завершился ошибкой (лог `EXCHANGE_IMPORT_START` в
`10:58:26Z`), повторные — сразу; кнопки снова доступны, `Cancel` выключен, progress не
остаётся в движении.

## 6. Reverse direction

- Кнопка `Import SOLIDWORKS → Altium` присутствует.
- Подпись в панели явно говорит: `SOLIDWORKS → Altium is a read-only analysis; the PCB is never
  modified.`
- Фактическая попытка reverse-analysis завершилась ошибкой backend до анализа; диалог
  analysis-only не открывался, PCB не изменилась.
- Исходный код подтверждает: обратная передача только читает и сравнивает, write-back в PCB
  отсутствует. Это не выдается за проверенный runtime-анализ.

## 7. Блокирующий дефект и рекомендации

### 7.1. Причина

`ProcessBridgeUiBackend.ResolveExecutable` ищет CLI только:

1. в `settings.CliPath` (сейчас `null`);
2. в `ECAD_MCAD_BRIDGE_CLI` (не задан);
3. в `tools/EcadMcadBridge.SolidWorks.Smoke/bin/...` **относительно каталога установленного
   Add-in** (`…\Extensions\EcadMcadBridge`).

Установленный Add-in лежит в `C:\ProgramData\Altium\…\Extensions\EcadMcadBridge`, поэтому
репозиторный `tools` не находится. Панель создаёт backend с пустым executable и любая
операция падает на `File.Exists("")`.

### 7.2. Почему это блокер, а не косметика

- Инженер не может завершить основной workflow через панель.
- В панели нет поля для указания CLI; настройка возможна только правкой JSON/переменной
  окружения и требует перезапуска Altium.
- Заголовок `SOLIDWORKS: not connected` вводит в заблуждение: SOLIDWORKS доступен, причина —
  отсутствующий CLI.
- Установленный Add-in — сборка BRIDGE-000091 (UI), тогда как HEAD содержит более поздние
  изменения адаптера; заменить DLL без перезапуска Altium нельзя, а перезапуск запрещён.

### 7.3. Рекомендация (отдельная задача)

1. Валидировать CLI при регистрации панели и показывать отдельное состояние
   «Bridge backend не найден» с путём/способом настройки; не писать `SOLIDWORKS: not connected`.
2. Добавить в панель настройку пути CLI (или находить его через установщик/реестр/рядом с
   Add-in) и пересоздавать backend при изменении настройки.
3. Показывать полный путь PCB и причину недоступности snapshot.
4. После установки текущего HEAD и перезапуска Altium повторить сценарии A–E на этой же
   побайтовой копии платы и Bridge-owned Assembly.

## 8. Проверки

- `dotnet build EcadMcadBridge.sln -c Release` — **0 предупреждений, 0 ошибок**.
- `dotnet test EcadMcadBridge.sln -c Release --no-build` — **956 пройдено, 0 failed**
  (Core 241, SOLIDWORKS 418, Altium 297).
- Runtime: Altium UI inventory и fail-closed ошибки — §4–§6; CAD Preview/Apply/NoOp не
  выполнялись.
- Исходная PCB не изменялась: SHA-256 до/после совпадает, `modified=false`, mtime не изменён.
- Пользовательские CAD-документы не закрывались; тестовая копия открывалась только для UI-проверки
  и закрыта в конце без сохранения (`discarded=false`), Altium возвращён в состояние «без документа».
- Altium/SOLIDWORKS не завершались, второй экземпляр не запускался.

## 9. Ограничения и отклонения

1. Исходная PCB оператора не была открыта и не найдена на диске; использована побайтовая
   копия с доказанным SHA. Это ограничивает сценарий A: проект в Altium — `Free Documents`,
   а не исходный проект.
2. Установленный Add-in — BRIDGE-000091 (0.4.0), не HEAD; hot-swap без перезапуска Altium
   невозможен, перезапуск запрещён.
3. SOLIDWORKS был запущен, но не открывал документы; тестовая Bridge-owned Assembly не
   открывалась, потому что Preview всё равно недостижим.
4. Сценарии B/C/D не выполнялись; результаты BRIDGE-000100 (CLI NoOp) не выдаются за UI.
5. Скриншоты лежат в `%TEMP%` и не добавлены в Git (бинарные артефакты).

## 10. Git

- Base (integration HEAD): `9e84171cb2ea1da50c1ede0bd6e583da468a47d7`.
- Ветка: `agent/BRIDGE-000101-engineer-workflow-acceptance`.
- Изменений кода нет: это acceptance-прогон, зафиксирован только отчёт.
- Implementation SHA: не применимо (код не менялся).
- Report SHA: `76ba6778a3d885d6d632dd921d0cbc3f9f949302`.
- Link SHA: коммит, добавляющий PR-ссылку (HEAD ветки).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/64 → `source`. Не смержен, `source` не изменялся.
