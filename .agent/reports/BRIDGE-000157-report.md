---
id: BRIDGE-000157
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-04T17:10:00+03:00
updated: 2026-12-04T22:35:00+03:00
base: agent/BRIDGE-000156-import-ui-recovery
branch: agent/BRIDGE-000157-first-real-import-acceptance
commit: c0a4175
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/117
related: [BRIDGE-000156, BRIDGE-000155, BRIDGE-000154]
---

# BRIDGE-000157 — First Real Import Acceptance

## 1. Итог

**Status: `blocked`.** Runtime Import не начинался: установленная в Altium
DLL **не соответствует** артефакту BRIDGE-000156.

| | SHA-256 | Размер | Версия / время |
|---|---|---:|---|
| Установлено сейчас | `7b8773978bf764f7d27d5eff396cc326f91ab1f234c1e1841778e5414c34b535` | 544 768 | 0.4.1.0 / 2026-12-03 01:41:51 |
| BRIDGE-000156 artifact | `4302475cc3391c42b68fee02b91b33c0a950f5d51a108dd74dfc934a48cfeb37` | 581 632 | build 2026-12-04 02:32:47, source `3c7e76f` |

DLL загружена в работающий `X2.EXE` (PID 30536) и залочена. Попытка
`Copy-Item` нового DLL поверх установленного отклонена Windows («файл
используется другим процессом»). Завершать/перезапускать Altium запрещено
условиями задачи, поэтому установка и перезапуск оставлены оператору.

**Runtime acceptance не заявлен.** Импорт на старой DLL не запускался: он
не доказывает BRIDGE-000156 и нарушил бы критерий приёмки.

## 2. Preflight

| Проверка | Результат |
|---|---|
| Altium | 26.12.2.9, `X2.EXE` PID 30536, Add-in загружен |
| Установленная DLL | `7b877397…`, 544 768, 0.4.1.0 |
| Ожидаемая 156 DLL | `4302475c…`, 581 632 |
| **DLL match** | **false → blocked** |
| SOLIDWORKS | 2026 SP3.2, PID 3924, connected |
| Bridge CLI | 0.4.1, `…\Extensions\EcadMcadBridge\Tools\EcadMcadBridge.SolidWorks.Smoke\…exe` |
| PcbDoc | `185acf37a95ea46917a2ff567911f345808eaa23c6b1ea31f51fc00379d927fa` — совпадает |
| Package root | `%LOCALAPPDATA%\EcadMcadBridge\Packages` доступен |
| STEP assets / native parts | `BridgeCache\Parts` доступен |
| Altium extension manifest | `bridge-installation.json`, fingerprint `c3aca21b…`, product 0.4.1 |

`runtime-preflight.json` содержит полный снимок.

## 3. DLL integrity и установка

- Старая DLL сохранена:
  `Acceptance\BRIDGE-000157\artifacts\installed-before-156.dll`;
- 156 DLL подготовлена:
  `Acceptance\BRIDGE-000157\artifacts\EcadMcadBridge-156.dll`;
- скрипт установки:
  `Acceptance\BRIDGE-000157\install-156-dll.ps1` — проверяет SHA 156,
  требует закрытый Altium, делает backup и копирует DLL; **Altium не
  запускает**;
- `installed-dll-integrity.json` фиксирует mismatch, причину блокировки
  замены и действия оператора.

## 4. Runtime stages

Ни один этап реального импорта не выполнялся:

| Этап | Статус | Evidence |
|---|---|---|
| Import click / Validating / Importing | `not_started` | `import-events.json` |
| Correlation sequence | `not_started` | `correlation-report.json` |
| Exchange Package validation | `not_run` | `exchange-validation.json` |
| SOLIDWORKS Apply | `not_run` | `solidworks-apply-report.json` |
| Save/Reopen | `not_run` | `save-reopen-report.json` |
| Repeat Import NoOp | `not_run` | `repeat-import-report.json` |
| UI acceptance нового состояния | `not_run` | `ui-screenshots/` — только старая установленная панель |

`ui-screenshots/installed-old-panel.png` — фактическая установленная UI
(старая DLL); это **не** приёмка нового UI и не подтверждение BRIDGE-000156.

## 5. Почему не установлено автоматически

1. `EcadMcadBridge.dll` замаплена в `X2.EXE`; Windows не даёт заменить файл.
2. Завершение/перезапуск Altium запрещены условиями задачи.
3. Тестовый harness не используется как доказательство runtime acceptance.

## 6. Действия оператора

1. Закрыть Altium Designer вручную.
2. Выполнить `Acceptance\BRIDGE-000157\install-156-dll.ps1 -Confirm`.
3. Запустить Altium Designer вручную, открыть PcbDoc.
4. Подтвердить готовность сессии.

После подтверждения агент выполнит:

- реальный Import один раз (Validating → Importing → терминальное
  состояние), correlation ID и `IMPORT-UI-001..009`;
- проверку пакета, Apply Verified/NoOp, occurrences, identity/transforms;
- Save/Reopen и сравнение transforms/GetID;
- Repeat Import (ожидается NoOp);
- UI-скриншоты новой панели и SOLIDWORKS;
- обновит `final-acceptance.json` и этот отчёт.

## 7. Безопасность

- Altium/SOLIDWORKS не перезапускались и не завершались.
- Пользовательские документы не закрывались.
- Второй экземпляр Altium/SOLIDWORKS не запускался.
- Repeat Import не выполнялся (первый импорт не начинался).
- `source` не изменялся; merge не выполнялся.

## 8. Git

- Ветка: `agent/BRIDGE-000157-first-real-import-acceptance`
  (от `agent/BRIDGE-000156-import-ui-recovery`, HEAD `be0eb2d`).
- Base: UI-линия BRIDGE-000154 + BRIDGE-000156.
- Implementation commit: `c0a4175`.
- PR #117: https://github.com/YOUASSBEE/EcadMcadBridge/pull/117
  (base `agent/BRIDGE-000156-import-ui-recovery`, open, не merged).
- История PR #114/#116 не переписывается; #107–#116 не мержатся.

## 9. Evidence

`.agent/calibrations/BRIDGE-000157/`:
`installed-dll-integrity.json`, `runtime-preflight.json`,
`import-events.json`, `correlation-report.json`,
`exchange-validation.json`, `solidworks-apply-report.json`,
`save-reopen-report.json`, `repeat-import-report.json`,
`ui-screenshots/`, `final-acceptance.json`.

Вне Git (Acceptance): `artifacts\EcadMcadBridge-156.dll`,
`artifacts\installed-before-156.dll`, `install-156-dll.ps1`.

## 12. Обновление после установки 156 Add-in

После того как оператор закрыл Altium, Add-in DLL была установлена:
`4302475c…` (581 632 байта). Новый UI загрузился — на панели виден
`Import: Ready` и full-width статус.

Однако первый board read упал:

```text
The active PCB could not be read: Could not load type
'EcadMcadBridge.Core.Model.PadHole' from assembly
'EcadMcadBridge.Core, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null'.
```

Причина: установленная `EcadMcadBridge.Core.dll` — старая,
`4b6ecaa1…` (210 944 байта), а 156-сборка требует `757d2427…`
(378 368 байт). Add-in DLL и Core DLL устанавливаются **парой**
(`INSTALL.md`, «Update: replace Extensions/Tools/manifests as a set»).

Состояние после этого шага:

- Add-in: **match** (`4302475c…`);
- Core: **mismatch** (`4b6ecaa1…` vs `757d2427…`) → `blocked` на `core-dll`;
- Import не начинался, correlation ID нет;
- новый UI корректно показал ошибку (скриншот
  `ui-screenshots/ui-loaded-core-mismatch.png`);
- исправленный установщик теперь копирует **обе** DLL и делает backup
  обеих; установка Core требует ещё одного перезапуска Altium.

Действия оператора: закрыть Altium, запустить обновлённый
`install-156-dll.cmd` (копирует Add-in + Core), запустить Altium вручную,
открыть PcbDoc и подтвердить готовность. После этого — реальный Import,
Save/Reopen и Repeat Import.
