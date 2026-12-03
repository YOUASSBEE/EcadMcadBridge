# DECISIONS — ECAD-MCAD Bridge

Архитектурные решения в формате ADR. Изменение архитектуры без записи здесь запрещено.

Статусы: `Accepted` — действует; `Proposed` — требует решения; `Superseded` — заменено;
`Rejected` — отклонено.

## Реестр

| ID | Решение | Статус | Дата |
|---|---|---|---|
| D-001 | Два CAD Add-in + общая библиотека Core | Accepted | 2026-11-23 |
| D-002 | Стек: AD 26, Altium SDK 4.0.1, .NET SDK 10, C#, SOLIDWORKS 2026; TFM по D-014 | Accepted | 2026-11-23 |
| D-003 | Запрет DelphiScript и Legacy API | Accepted | 2026-11-23 |
| D-004 | Обмен с SOLIDWORKS не реализуется на текущем этапе | Accepted | 2026-11-23 |
| D-005 | Core не зависит от CAD SDK; обмен через версионируемый пакет вне Git | Accepted | 2026-11-23 |
| D-006 | Git-протокол разработки с локальным агентом | Accepted | 2026-11-23 |
| D-007 | Политика доказанности API | Accepted | 2026-11-23 |
| D-008 | Bootstrap-этап — только документация | Accepted | 2026-11-23 |
| D-009 | Единицы и система координат обмена (IU + мм) | Accepted | 2026-11-23 |
| D-010 | Политика стабильных идентификаторов | Proposed | 2026-11-23 |
| D-011 | Запрет проприетарных бинарников в репозитории | Accepted | 2026-11-23 |
| D-012 | Только PR в `source`; автор не мержит без проверки | Accepted | 2026-11-23 |
| D-013 | TFM не меняется молча | Accepted | 2026-11-23 |
| D-014 | Разделение Target Framework по проектам | Accepted | 2026-11-24 |
| D-015 | Двойное представление всех линейных величин в IU и мм | Accepted | 2026-11-24 |
| D-016 | Разделение Git-протокола разработки и runtime-обмена | Accepted | 2026-11-24 |
| D-017 | COM-контракт Bridge по образцу InteractiveBom (assembly-level `ComVisible`, `AutoDispatch`, `IPluginFactory`) | Accepted | 2026-11-24 |
| D-018 | Необязательный каталог 3D-моделей и content-addressed assets в Exchange Package | Accepted | 2026-11-25 |
| D-019 | Altium 3D body export: per-body STEP AP214, SdkExport, без объединения тел и без неподтверждённой матрицы | Accepted | 2026-11-25 |
| D-020 | SOLIDWORKS backend: local interop, per-asset STEP import в native SLDPRT, без Add-in registration и placement | Accepted | 2026-11-25 |
| D-021 | Component Model Catalog 1.1.0: BodyProjection, Standoff/Overall heights, ModelStateSource; совместимость с 1.0.0 | Accepted | 2026-11-26 |
| D-022 | Первый Top placed assembly: Core transform → SOLIDWORKS occurrence, board-local XY, ±T/2, save/reopen verification | Accepted | 2026-11-26 |
| D-025 | Repeatable Top-only selected-package workflow with fresh request IDs | Accepted | 2026-11-27 |
| D-026 | Side-car ownership и in-place repeat sync для SOLIDWORKS `.SLDASM` | Accepted | 2026-11-30 |
| D-027 | Persistent change journal и recovery повторной синхронизации в `.bridge-sync.json` | Proposed | 2026-11-30 |
| D-028 | User interface ECAD-MCAD Bridge: WinForms panel, presentation layer, out-of-process MCAD command boundary | Accepted | 2026-12-01 |
| D-029 | Interactive synchronization workflow: operator exclusions, stale-preview guard, real execution progress | Accepted | 2026-12-01 |
| D-031 | Bootstrap Bridge-owned пустой сборки SOLIDWORKS без присвоения существующих документов | Accepted | 2026-12-01 |
| D-032 | Native procedural STEP bodies нормализуются в Generic/Embedded до экспорта; D-024 не расширяется | Accepted | 2026-12-01 |
| D-033 | Apply импортирует отсутствующие native SLDPRT из STEP до assembly sync; AP214 CC2 и raw-byte fingerprint | Accepted | 2026-12-01 |
| D-034 | Bounded Part loading для Assembly Sync и блокер durable BRIDGE occurrence names в SOLIDWORKS 2026 | Proposed | 2026-12-01 |
| D-035 | Persistent occurrence identity через SOLIDWORKS component ID; имя не является identity | Proposed | 2026-12-01 |
| D-036 | Installation contract и CLI discovery: единый Add-in+CLI artifact, versioned manifest, fail-closed overrides, без repository-relative путей | Accepted | 2026-12-02 |
| D-037 | Один финальный Save/Reopen после всех bounded Part-групп, освобождение Part-документов по группам, phase metrics | Proposed | 2026-12-02 |
| D-038 | Пакетная вставка occurrences через `AddComponents3` (один вызов на unique Part) вместо `AddComponent5` + solve на каждый occurrence | Proposed | 2026-12-02 |
| D-039 | Identity-only naming (без Rename), implicit загрузка Parts через insertion, пакет на bounded-группу, body-check один раз на unique Part | Proposed | 2026-12-03 |
| D-040 | Reopen verification: один проход инвентаризации, Component2 reuse для 371 `GetComponentByID`, без повторного `GetID`; lightweight open отклонён по измерениям | Proposed | 2026-12-03 |
| D-041 | Calibration record 1.1.0: identity kinds для PcbLib package hash / STEP SHA и явный model state; research-only, production Bottom остаётся Unsupported | Accepted (research only) | 2026-12-03 |

---

## D-001 — Два CAD Add-in и общая библиотека Core

**Статус:** Accepted (согласовано до bootstrap).

**Контекст.** Нужна интеграция Altium Designer и SOLIDWORKS. Прямые ссылки между CAD SDK
создают связность, конфликты версий и невозможность тестировать логику без обеих CAD-систем.

**Решение.** Система состоит из:

- `EcadMcadBridge.Altium` — Add-in Altium;
- `EcadMcadBridge.SolidWorks` — Add-in SOLIDWORKS;
- `EcadMcadBridge.Core` — общая библиотека модели, валидации и формата обмена.

Add-in ссылаются на Core и только на SDK своей CAD-системы. Add-in не ссылаются друг на друга.

**Последствия.**

- Core тестируется без CAD.
- Появляется необходимость версионировать контракт Core.
- Усложняется сборка (несколько проектов), но упрощается развитие.

**Запрещено.** Размещать код SOLIDWORKS в Altium Add-in или наоборот; добавлять CAD SDK в Core.

---

## D-002 — Согласованный стек

**Статус:** Accepted (согласовано до bootstrap).

**Контекст.** Нужна однозначная база, чтобы избежать смешения версий и API.

**Решение.**

| Компонент | Значение |
|---|---|
| Altium Designer | 26 |
| Altium SDK | 4.0.1 |
| .NET SDK | 10 |
| Target Framework | по проектам — D-014 |
| Язык | C# |
| SOLIDWORKS | 2026 |

**Последствия.**

- TFM разделён: Altium — `net10.0-windows`, Core/Core.Tests — `net10.0`; SOLIDWORKS — отдельным решением.
- API-контракт фиксируется по SDK 4.0.1; конкретные reference assemblies для Altium — V-02.
- Установленный .NET SDK 11 не используется для сборки проекта.

**Подтверждение совместимости.** Оператором подтверждена работоспособность связки
Altium Designer 26 + Altium SDK 4.0.1 + .NET SDK 10 с `net10.0-windows` (C-65, ledger).
Это не относится к InteractiveBom: его `net8.0-windows` — свойство только референсного проекта.
Риск загрузки снят; регрессионная проверка остаётся в `BRIDGE-000001` (R-01).

---

## D-003 — Запрет DelphiScript и Legacy API

**Статус:** Accepted (согласовано до bootstrap).

**Контекст.** Altium исторически поддерживает DelphiScript и старые API, которые несовместимы
с современным SDK и усложняют поддержку.

**Решение.** Запрещено использовать DelphiScript и Legacy API Altium. Разрешены только
интерфейсы Altium SDK 4.0.1, подтверждённые в `SDK_API_LEDGER.md`.

**Последствия.**

- Часть примеров и готовых решений отбрасывается.
- Требуется документировать каждую сигнатуру.
- Код становится переносимее между версиями AD.

---

## D-004 — SOLIDWORKS вне текущего scope

**Статус:** Accepted (согласовано до bootstrap).

**Контекст.** Требуется сначала стабилизировать ECAD-сторону и контракт Core.

**Решение.** На текущем этапе не реализуется функциональность обмена с SOLIDWORKS:
нет проекта Add-in, нет interop-ссылок, нет импорта/экспорта в SOLIDWORKS.

**Последствия.**

- Контракты Core проектируются нейтрально, но проверяются только на Altium-данных.
- Появление SOLIDWORKS-кода требует отдельного ТЗ и ADR.
- Риск «подстроить Core под Altium» снижается ревью контрактов.

---

## D-005 — Нейтральный Core и версионируемый пакет

**Статус:** Accepted.

**Контекст.** Add-in не должны знать детали реализации друг друга.

**Решение.** Обмен идёт через Exchange Package (JSON + контрольные суммы) с явной версией схемы.
Core владеет моделью и форматом; Add-in только преобразуют свои данные в/из Core.
Пакет передаётся через локальный runtime-каталог вне Git (D-016).

**Последствия.**

- Формат можно проверять и тестировать отдельно.
- Несовместимые изменения требуют major-версии схемы.
- Появляется стоимость сериализации и валидации, но растёт надёжность.
- Git остаётся только каналом разработки; пользовательские данные в него не попадают.

---

## D-006 — Git-протокол разработки с локальным агентом

**Статус:** Accepted.

**Контекст.** Локальный агент работает на CAD-стенде; нужен простой, аудируемый и не сетевой
способ передавать задачи, отчёты, ревью и код.

**Решение.** Каналы разработки — `.agent/tasks/`, `.agent/reports/`, `.agent/reviews/` и исходники в Git.
Формат — Markdown с YAML front matter. Жизненный цикл, ветки и правила — в `ARCHITECTURE.md`, раздел 8.
Runtime-данные пользователя через этот канал не передаются (D-016).

**Последствия.**

- Все действия агента аудируемы через историю Git.
- Нет прямого API и сетевого сервиса.
- Требуется дисциплина именования и статусов.
- Конфликты решаются через Git, а не через блокировки.

---

## D-007 — Политика доказанности API

**Статус:** Accepted.

**Контекст.** Неподтверждённые сигнатуры приводят к падениям в CAD-хосте и ложной уверенности.

**Решение.** API считается подтверждённым только при наличии доказательства: исходник SDK 4.0.1,
метаданные сборки или успешный smoke-тест. Всё остальное — «Требует проверки».
Reflection и `dynamic` — временный обход, а не API.

**Последствия.**

- `SDK_API_LEDGER.md` становится обязательным артефактом каждого PR с кодом.
- Скорость разработки ниже, но предсказуемость выше.
- Некоторые удобные, но недокументированные вызовы запрещены.

---

## D-008 — Bootstrap-этап только документация

**Статус:** Accepted.

**Контекст.** `BRIDGE-BOOTSTRAP-001` инициализирует проект; смешивание с реализацией размывает приёмку.

**Решение.** В рамках bootstrap создаются только документы и структура каталогов.
Код Add-in/Core/тестов не создаётся; он входит в `BRIDGE-000001`.

**Последствия.**

- PR содержит только Markdown и служебные `.gitkeep`.
- Проверка структуры и ссылок выполняется без сборки.
- Первый технический PR будет отдельным.

---

## D-009 — Единицы и координаты обмена

**Статус:** Accepted.

**Контекст.** Altium хранит координаты в целочисленных единицах, SOLIDWORKS — в метрах/миллиметрах;
без явного соглашения неизбежны ошибки масштаба.

**Решение.**

- В пакете сохраняются исходные Altium IU (`xIu/yIu`) и вычисленные миллиметры (`xMm/yMm`).
- Точность миллиметров — не хуже `1e-6`; исходные IU не округляются и не заменяются.
- `sourceUnits: "altium-iu"` и `units: "mm"` обязательны в snapshot и manifest.
- Преобразование IU ↔ мм — через `EDP.Utils` (C-57/C-58).
- Координаты: правая декартова система, X вправо, Y вверх, начало — начало координат платы Altium.
- Поворот: против часовой стрелки, градусы, `[-180, 180)`.
- Сторона: `top`/`bottom`; исходный `layerId` сохраняется.

**Последствия.**

- Все конвертеры обязаны иметь тесты на округление и знак.
- Сериализация без IU считается несовместимым изменением схемы (major).
- При появлении SOLIDWORKS-стороны преобразование в её систему координат выполняется в adapter,
  а не в Core.

---

## D-010 — Политика стабильных идентификаторов

**Статус:** Proposed.

**Контекст.** Для сопоставления ECAD/MCAD нужен ID, устойчивый к переименованиям и повторному экспорту.

**Предложение.**

1. Использовать `SourceUniqueId`, если он непуст и стабилен.
2. Иначе — SHA-256 от нормализованного `designator|footprint|side|layerId|xIu|yIu|rotation`.
3. Коллизии разрешать суффиксом `#2`, `#3`, … с предупреждением.

**Почему Proposed.** Стабильность `SourceUniqueId` между ECO не проверена (V-07).
До проверки нельзя обещать стабильность ID.

**Как принять.** Провести эксперимент в `BRIDGE-000001`, зафиксировать результат,
перевести в `Accepted` или изменить правило.

---

## D-011 — Запрет проприетарных бинарников в репозитории

**Статус:** Accepted.

**Контекст.** SDK и CAD-сборки проприетарны; их коммит создаёт юридические и размерные риски.

**Решение.** В репозитории не хранятся `Altium.SDK*.dll`, `Altium.Controls*.dll`, `DevExpress*.dll`,
`SolidWorks.Interop*.dll`, лицензии и установщики CAD. Ссылки — через настраиваемые пути.

**Последствия.**

- Сборка требует установленного CAD/SDK на агенте.
- CI должен иметь способ получить SDK легально либо не собирать Add-in.
- Версии фиксируются в документации, а не бинарниками.

---

## D-012 — Только PR в `source`

**Статус:** Accepted.

**Контекст.** `source` — базовая ветка; прямой push разрушает аудит.

**Решение.** Любое изменение попадает в `source` только через Pull Request.
Автор не мержит собственный PR без независимой проверки; исключение для bootstrap — по решению Оператора.

**Последствия.**

- История `source` линейна и проверяема.
- Требуется review-файл или явный approve.
- Агент не может самостоятельно «завершить» задачу — только подготовить PR.

---

## D-013 — TFM не меняется молча

**Статус:** Accepted.

**Контекст.** TFM согласован и разделён (D-014); совместимость Altium `net10.0-windows` с AD26
подтверждена оператором (C-65). Правило сохраняется на случай будущих регрессий и для других проектов.

**Решение.** Если зафиксированный TFM перестал работать в целевом хосте, исполнитель обязан:

1. остановить работу;
2. зафиксировать `blocked` и доказательства;
3. предложить варианты (например, `net8.0-windows` только для одного Add-in);
4. дождаться ADR.

Понижение TFM без ADR запрещено.

**Последствия.**

- Возможен простой в работе, но архитектура остаётся управляемой.
- TFM SOLIDWORKS определяется отдельным решением (O-009), а не по аналогии с Altium.

---

## D-014 — Разделение Target Framework по проектам

**Статус:** Accepted (решение ревью `BRIDGE-BOOTSTRAP-002`).

**Контекст.** `net10.0-windows` необходим Altium Add-in для in-process загрузки, но Core и тесты
не используют Windows-specific API CAD и не должны наследовать ограничения хоста.

**Решение.**

| Проект | Target Framework |
|---|---|
| `EcadMcadBridge.Altium` | `net10.0-windows` |
| `EcadMcadBridge.Core` | `net10.0` |
| `EcadMcadBridge.Core.Tests` | `net10.0` |
| `EcadMcadBridge.SolidWorks` | отдельным решением (O-009) |

**Последствия.**

- Core и тесты собираются и проверяются без CAD-зависимостей.
- Altium Add-in сохраняет подтверждённую совместимость с AD26.
- Любое изменение TFM — через D-013; SOLIDWORKS TFM не копируется из Altium.

---

## D-015 — Двойное представление линейных величин

**Статус:** Accepted (решение ревью `BRIDGE-BOOTSTRAP-002`, уточнено в `BRIDGE-BOOTSTRAP-003`).

**Контекст.** Переход только в миллиметры теряет исходные целочисленные IU и затрудняет
проверку точности и воспроизводимости экспорта. Правило должно покрывать не только координаты,
но и все линейные геометрические величины, получаемые из Altium в IU.

**Решение.** Для каждого параметра, если исходное значение доступно в Altium IU, сохранять:

- исходное целочисленное значение в IU (например, `xIu`, `widthIu`, `sizeIu`, `holeSizeIu`,
  `diameterIu`, `radiusIu`, `thicknessIu`, `heightIu`);
- дополнительно вычисленное значение в мм в соответствующем поле `…Mm`.

Покрытие: координаты, ширина дорожек, размеры падов, диаметры отверстий и переходных отверстий,
радиусы дуг, размеры и толщина платы, высоты компонентов. `sourceUnits` и `units` обязательны.
IU не округляются. Неподтверждённые значения не заполняются догадками и остаются `null`.
Коэффициент: 1 IU = 0.00000254 mm.

**Последствия.**

- Формат snapshot/package меняется несовместимо относительно черновика bootstrap — major-версия схемы при первом техническом PR.
- Тесты обязаны проверять пару IU↔мм, округление и контрольные значения
  `1 000 000 → 2.54 mm`, `2 000 000 → 5.08 mm`, `10 000 000 → 25.4 mm`.
- MCAD-сторона использует мм, но может верифицировать IU.

---

## D-016 — Разделение Git-протокола и runtime-обмена

**Статус:** Accepted (решение ревью `BRIDGE-BOOTSTRAP-002`).

**Контекст.** Git-протокол для задач/отчётов и передача пользовательских PCB/STEP/сборок
имеют разные требования к аудиту, размеру и конфиденциальности.

**Решение.** Git используется только для разработки. Runtime-обмен идёт через локальный каталог
вне Git и содержит Exchange Package с манифестом и контрольными суммами.

**Последствия.**

- Пользовательские PCB, STEP и рабочие сборки не попадают в историю Git.
- Каталоги runtime задаются конфигурацией хоста, не коммитятся.
- D-005 и ARCHITECTURE (разделы 8–9) обновлены согласованно.

---

## D-017 — COM-контракт Altium Add-in

**Статус:** Accepted (решение ревью `BRIDGE-BOOTSTRAP-004`).

**Контекст.** В документации bootstrap было указано `[ClassInterface(ClassInterfaceType.None)]`
как свойство исходного InteractiveBom. По данным архива `InteractiveBom.zip` (`PluginServerModule.cs`)
это неверно: `ComVisible(true)` задан на уровне сборки, `PluginFactory` реализует `IPluginFactory`
и использует `ClassInterfaceType.AutoDispatch`; `PluginServerModule` также использует `AutoDispatch`.

**Решение.** Bridge следует проверенному образцу: assembly-level `[ComVisible(true)]`,
`PluginFactory : IPluginFactory` с `[ClassInterface(ClassInterfaceType.AutoDispatch)]`,
`PluginServerModule` с тем же атрибутом. `ClassInterfaceType.None` не рассматривается как вариант
исходного проекта; если он когда-либо предлагается для Bridge, требуется отдельный ADR с обоснованием.

**Последствия.**

- C-02, `BRIDGE-000001` и раздел установки ARCHITECTURE приведены к исходному контракту.
- TFM Bridge остаётся `net10.0-windows`; COM-атрибуты не меняют целевой framework.
- Hot Reload и UI-панели не копируются: это отдельные проектные решения.

---

## D-018 — 3D-модели компонентов в Exchange Package

**Статус:** Accepted (`BRIDGE-000013`).

**Контекст.** `BoardSnapshot` 1.0.0 не содержит 3D-моделей. Исследования
`BRIDGE-000010`…`BRIDGE-000012` показали, что геометрия тела, положение компонента и состояние
модели — разные сущности, а полная матрица `T_B_S` не подтверждена. Нужен контракт хранения
моделей в пакете без CAD SDK и без вывода неподтверждённых преобразований.

**Решение.** Exchange Package 1.0.0 получает необязательный каталог `models/models.json`
(схема `ecad-mcad-bridge/component-models` 1.0.0) и файлы геометрии в
`assets/3d/<lowercase-sha256>.step|.x_t`. Наличие каталога и capability
`component-3d-models` взаимно обязательны; версия схемы manifest остаётся 1.0.0. Каталог
содержит запись для каждого компонента snapshot, тела с локальным ordinal,
`representation`, `sourceOrigin`, `assetAcquisition`, `assetFormat`, относительный
`assetPath` и сырые `sdkOrigin`/`sdkState`/`modelRotationDegRaw`. Никакие преобразования, Z,
Bottom, порядок Euler или полная матрица не вычисляются и не записываются. Файлы адресуются
по содержимому, дедуплицируются и входят в общий manifest/checksums; Writer копирует и
хеширует их потоково.

**Последствия.**

- Старые пакеты без capability читаются без изменений; каталог моделей для них `null`.
- Наличие контракта не означает готовность SOLIDWORKS Add-in или извлечения моделей из
  Altium; это отдельная задача `BRIDGE-000014`.
- V-27/V-30 и полная 3D-матрица остаются открытыми.
- Пользовательские STEP/X_T не попадают в Git (D-016).

---

## D-019 — Altium 3D body export

**Статус:** Accepted (`BRIDGE-000014`).

**Контекст.** Core-контракт BRIDGE-000013 уже принимает каталог 3D-моделей и
content-addressed assets. Для Altium исследованы `IPCB_ComponentBody`,
`IPCB_Model`, per-body и component-level export. Component-level
`SaveModelToFile` объединяет тела multi-body компонента и не подходит для
inventory; `GetDataHash("SHA256")` непригоден; STEP header меняет SHA между
экспортами; полная 3D-матрица размещения не подтверждена.

**Решение.**

- Источник геометрии — только per-body `IPCB_ComponentBody.SaveModelToFile`,
  fallback — `IPCB_Model.ExportToStep` для модели этого же тела. Каждое
  `IPCB_ComponentBody` даёт отдельную запись `bodies[]` с локальным ordinal.
- Формат первого этапа — STEP AP214 B-Rep; `assetAcquisition = sdk-export`.
  X_T одновременно в одном body entry не хранится; `source-copy-verified` не
  используется.
- `representation` определяется по `GetState_ModelType`, `sourceOrigin` — по
  `GetEmbed` и отсутствию внешних признаков; `GetEmbed=false` не означает
  `linked`. Linked-модели не извлекаются.
- Сохраняются только сырые `GetOrigin` X/Y (Z null), `GetState` углы/dz и
  отдельный `GetRotation`; `T_B_S`, Bottom reflection, Euler composition и
  позиционирование в SOLIDWORKS не вычисляются.
- Временные STEP-файлы создаются в уникальном temp-каталоге, передаются Core
  Writer и удаляются в `finally`; исходный `.PcbDoc` только читается.
- Неоднозначный/неизвестный owner body — fatal, пакет не публикуется. Missing,
  empty, stale или failed export тела — non-fatal: body entry остаётся с
  `not-acquired` и warning.

**Последствия.**

- Каталог всегда содержит запись для каждого компонента snapshot, включая
  компоненты без тел.
- Частичный 3D inventory даёт Warning в UI, а не безусловный Success.
- SOLIDWORKS Add-in, размещение и обратный импорт остаются вне scope.
- V-27/V-30 и полная матрица остаются открытыми.

## D-020 — SOLIDWORKS backend и независимый STEP import pipeline

**Статус:** Accepted (`BRIDGE-000015`).

**Контекст.** Core Exchange Package уже содержит `models/models.json` и
content-addressed STEP AP214 assets (`BRIDGE-000013`). Для MCAD-стороны нужен
отдельный backend, который читает пакет, импортирует каждый уникальный asset
средствами SOLIDWORKS API и сохраняет нативные `.SLDPRT`, не смешивая Core с
SOLIDWORKS interop. D-019 описывает Altium-side export (`BRIDGE-000014`);
D-020 — независимый SOLIDWORKS backend.

**Решение.**

- Создаётся отдельный проект `EcadMcadBridge.SolidWorks` (`net10.0-windows`,
  x64), зависящий от Core, но не от Altium.
- SOLIDWORKS interop (`SolidWorks.Interop.sldworks.dll`,
  `SolidWorks.Interop.swconst.dll`) подключается локально через
  `SolidWorksApiDir`; DLL не коммитятся и не добавляются NuGet-пакетом.
- Новая отдельная smoke-консоль `EcadMcadBridge.SolidWorks.Smoke` подключается
  к уже запущенному SOLIDWORKS через ROT, работает в STA и выполняет вызовы
  последовательно. Она не запускает/не завершает пользовательский процесс.
- Входной формат — STEP AP214; выходной — native `.SLDPRT` на каждый уникальный
  `AssetPath`. Content-addressed dedup сохраняется: несколько body references
  одного asset используют одну деталь.
- Per-asset import: `GetImportFileData`/`MapConfigurationData`,
  `LoadFile4`, проверка solid B-Rep bodies, `SaveAs3`, повторное открытие и
  сравнение body count. STEP, импортированный как assembly, сохраняется как
  native part через `SaveAs3(.SLDPRT)`; body count assembly components
  сравнивается с reopened part.
- Assembly smoke только проверяет API `NewDocument`/`AddComponent5`/
  `GetComponents` и сохранение/повторное открытие `.SLDASM`; компоненты
  вставляются в `0,0,0`. Это не ECAD placement.
- R1 уточняет жизненный цикл без изменения архитектуры: baseline открытых
  документов снимается через `ISldWorks.GetDocuments()`; закрываются только
  документы, появившиеся после baseline. Текущие `GetTitle()`/`GetPathName()`
  перечитываются после `SaveAs3`; документы baseline и `AlreadyOpen` защищены.
  Успех cleanup подтверждается повторным `GetDocuments()`, а не возвратом
  `CloseDoc`/`QuitDoc`.
- R1 запрещает перезапись существующего/open target: `.SLDPRT`/`.SLDASM`
  проверяется до импорта. `SaveAs3` считается успешным только при `true`,
  `Errors=0`, существующем файле ненулевого размера. Временный output и
  уникальные копии для повторного открытия изолируют пользовательские документы
  от ошибки SOLIDWORKS при совпадающих basename.
- Для assembly→part `swSaveAssemblyAsPartOptions` временно выставляется в
  `swSaveAsmAsPart_AllComponents` и восстанавливается в `finally`; отказ
  восстановления — Error. Warning-биты `swFileSaveWarning_e`/
  `swFileLoadWarning_e` декодируются по именам; known bit `128` не ошибка.
- В текущей задаче нет регистрации `ISwAddin`, изменения Registry, установщика
  и UI. `T_B_S`, Bottom reflection, Euler composition и реальное размещение
  платы не реализуются.

**Последствия.**

- SOLIDWORKS backend можно развивать независимо от Altium adapter.
- Успешный STEP import не доказывает корректность placement.
- Proprietary interop и CAD-бинарники остаются вне Git.
- Q-004 закрыт для прототипа; полноценный Add-in остаётся отдельной задачей.

---

## D-021 — Component Model Catalog 1.1.0 placement metadata

**Статус:** Accepted (`BRIDGE-000018`).

**Контекст.** Placement Engine BRIDGE-000017 требует projection side, высоты тела
и признак того, содержит ли `GetState.rotZ` поворот компонента. Catalog 1.0.0
хранил только representation/source/asset/origin/state/modelRotation и не позволял
отличить `SourceFootprint` от `PlacedBodyEffective`.

**Решение.**

- В `ComponentBodyEntry` добавляются `BodyProjection` (`Unknown/Top/Bottom`),
  `StandoffHeight`/`OverallHeight` как `LengthValue` и `ModelStateSource`
  (`Unknown/SourceFootprint/PlacedBodyEffective`).
- JSON 1.1.0 добавляет `bodyProjection`, `standoffHeight`, `overallHeight`,
  `modelStateSource`; IU/мм хранятся парой, отсутствующие значения — `null/Unknown`.
- Reader принимает 1.0.0 и 1.1.0; writer всегда пишет 1.1.0. Validator проверяет
  enum, finite values, пары IU/мм и согласованность `LengthValue`.
- Altium adapter читает `GetBodyProjection`, `GetStandoffHeight`,
  `GetOverallHeight`; `PlacedBodyEffective` выставляется только для Generic
  Embedded, где семантика подтверждена R3/R4. `GetRotation()` остаётся отдельным
  `ModelRotationDegRaw` и не считается эквивалентом `GetState.rotZ`.

**Последствия.**

- Пакеты 1.0.0 остаются читаемыми; новые поля становятся Unknown/null.
- Placement получает явные данные, а не догадки.
- Для Native/неподтверждённых типов `ModelStateSource` остаётся Unknown и
  placement отклоняется.

---

## D-022 — Первый Top placed assembly

**Статус:** Accepted (`BRIDGE-000018`).

**Контекст.** R0–R4 подтвердили Top/Bottom transforms; BRIDGE-000017 реализовал
Core `PlacementTransformBuilder`. Нужен первый production-oriented runtime,
который создаёт реальную `.SLDASM`, а не API smoke в `0,0,0`.

**Решение.**

- Первый prototype поддерживает только Top component + Top BodyProjection +
  Generic Embedded + STEP AP214 + SdkExport + PlacedBodyEffective.
- Component position переводится в board-local frame по минимуму outline;
  Z surfaces — только `BoardSnapshot.Properties.Thickness` (`±T/2`).
- Model-origin offset передаётся в Core как локальный
  `Rz(-ComponentRotationDeg) * deltaBoard`; asset origin = 0.
- `ModelRotationDegRaw` обязателен и должен быть 0; иначе Unsupported.
- Core matrix конвертируется в `MathTransform.ArrayData` (row-major `R^T`,
  translation в метрах); перед установкой проверяется rigidity/determinant,
  после — readback residual.
- Один native SLDPRT используется повторно для нескольких occurrences.
- Save/reopen проверяет count/mapping/transforms; cleanup только Bridge-owned
  документов, no-overwrite guard, успех только при `CleanupStatus=Verified`.
- Bottom, projection mismatch, Native/External и неполные данные дают
  диагностику Unsupported; нулевая матрица не подставляется.

**Последствия.**

- Получен первый реальный Top assembly (20 occurrences, R3 U101–U104 4/4).
- Bottom/Native/External, board solid и reverse sync остаются следующими этапами.
- Add-in registration, Registry, installer и UI не затрагиваются.
- D-023/D-024 открывают отдельный research-этап и фиксируют контракт калибровки,
  но не меняют production-поведение D-022: SOLIDWORKS продолжает отклонять Bottom
  до отдельного PR по реализации и CAD-подтверждения.

---

## D-023 — Bottom placement: research scope, не production activation

**Статус:** Accepted (research only; production activation deferred).

**Контекст.** BRIDGE-000021 исходно требовал production Bottom placement как
продолжение D-022. Это противоречило D-022 и DEVELOPMENT_RULES §1.4/§4.2: Bottom
имеет статус Unsupported. R4-A/R4-B подтвердили матрицы и feature residual только
на scratch-фикстуре `BRIDGE_ROT_3D` с измеренным pivot `e=+3.371315 mm`; в
Exchange Package нет per-footprint calibration, а `SolidWorksPlacementRequestBuilder`
до сих пор отклоняет Bottom диагностиками `SW-PLC-006`/`SW-PLC-007`. Core
`PlacementTransformBuilder` содержит Bottom-формулу, но тесты передают в неё
fixture-значения вручную.

**Решение.**

- Bottom placement признаётся отдельным расширением scope, а не продолжением
  уже принятого D-022. D-022 остаётся действующим для production-поведения и не
  заменяется целиком.
- Разрешены только: согласованное обновление документов, research per-footprint
  calibration и подготовка минимального research-отчёта. Production-код,
  изменение Exchange Package/catalog, активация Bottom в SOLIDWORKS и запись
  в `.PcbDoc` не разрешаются этим решением.
- До принятия отдельного ADR (D-024) и реального CAD-прогона SOLIDWORKS
  возвращает Unsupported для Bottom и projection mismatch; zero/identity/reflection
  fallback и ослабление допусков residual запрещены.

**Предлагаемый контракт per-footprint calibration (требует D-024 до реализации).**

- Хранение: опциональная секция `footprintCalibration` у `ComponentBodyEntry`
  Component Model Catalog следующей версии (1.2.0), в Package вне Git; не в
  `BoardSnapshot`, не в константах кода и не в пользовательских PCB/STEP.
- Состав: `schemaVersion`, `calibrationId`, `footprintSourceUniqueId`,
  `libraryDocumentSha256`, `bodyUniqueId`, `bodyOrdinal`, `stepAssetSha256`,
  Top/Bottom offsets как пары IU/мм, идентификатор фикстуры/версия AD.
- `e` не хранится отдельно: `bottomBoard=(bottomLocal.X,-bottomLocal.Y)`,
  `e=bottomBoard-topLocal`. Значение из R4-A — только пример для фикстуры.
- Привязка: точный ключ `(footprintSourceUniqueId, bodyUniqueId, bodyOrdinal,
  stepAssetSha256)`; designator и board position ключом не служат.
- Проверка применимости: SHA catalog asset == SHA STEP asset == SHA calibration;
  совпадение footprint/body id; конечные IU/мм пары и конечный `e`; `SdkExport`,
  `Generic`, `Embedded`, `PlacedBodyEffective`, Bottom/Bottom, нулевой compound
  state и quarter-turn rotation. Любое рассогласование — явная диагностика,
  матрица не строится.

**Альтернативы.**

- Оставить Bottom вне scope: отклонено оператором, выбран пересмотр через D-023.
- Считать R4 fixture-level результат достаточным для production: отклонено,
  отсутствует per-footprint calibration и CAD-доказательство на реальной плате.

**Последствия.**

- BRIDGE-000021 фиксируется как research с отчётом; PR может быть открыт, но
  production Bottom остаётся заблокированным.
- Изменение каталога/пакета и активация Bottom требуют D-024 и smoke в SOLIDWORKS
  с Top/Bottom occurrences, save/reopen и проверкой transform readback.
- Затронутые документы в этом PR: `AGENTS.md`, `PROJECT_CONTEXT.md`,
  `ARCHITECTURE.md`, `DEVELOPMENT_RULES.md`, настоящий `DECISIONS.md`.
- D-024 принят в `BRIDGE-000022`: исследовательский проект заменён окончательным
  контрактом; production-поведение D-022 не изменено.

---

## D-024 — Per-footprint calibration contract for Bottom placement

**Статус:** Accepted (contract only; production activation deferred).

**Контекст.** D-023 зафиксировал Bottom как отдельный research-этап и наметил
проект калибровки. R4-A/R4-B дали feature-level доказательства только для
`BRIDGE_ROT_3D`, а `SourceUniqueId` для новых компонентов после `LoadFromLibrary`
может быть `null` (C-112, V-07). Необходим однозначный, проверяемый контракт,
который отделяет исследовательский результат от будущей production-реализации.

**Решение.**

### 1. Идентичность калибровки

Обязательный ключ записи — упорядоченный кортеж:

```text
(footprintSourceUniqueId, bodyUniqueId, bodyOrdinal, stepAssetSha256)
```

| Поле | Назначение | Отсутствие | Уникальность / дублирование | Устаревание |
|---|---|---|---|---|
| `footprintSourceUniqueId` | Непрозрачный стабильный ID исходного footprint из библиотеки; не designator и не instance ID | Не допускается: Unsupported | Один footprint может иметь несколько body; полный ключ должен быть уникален. Любая вторая запись с тем же полным ключом — `AmbiguousFootprintCalibration`, даже если содержимое совпадает | Изменение ID или `libraryDocumentSha256`; стабильность должна быть подтверждена (V-07) |
| `bodyUniqueId` | Стабильный ID библиотечного 3D body; не выводится из designator, имени модели, ordinal или пути asset | Не допускается; если подтверждённый SDK не даёт стабильный ID, калибровка не создаётся | Один `bodyUniqueId` + `bodyOrdinal` внутри footprint описывает ровно одно body; дублирование — fail-closed | Замена/пересоздание body, изменение его геометрии или источника |
| `bodyOrdinal` | Локальный порядок body внутри `ComponentModelEntry`, уже присутствует в catalog 1.1.0 | Не допускается; отрицательное значение некорректно | Уникален внутри компонента; повтор уже отвергается валидатором catalog. Повтор в калибровках — fail-closed | Изменение нумерации/порядка body в footprint |
| `stepAssetSha256` | SHA-256 точных байт STEP AP214 asset в пакете, нижний hex, 64 символа | Не допускается | Должен совпадать с checksum пакета и catalog asset; дублирование полного ключа — fail-closed | Любой реэкспорт/изменение байт STEP, даже без изменения видимой геометрии |

Дополнительные обязательные поля записи (не часть ключа, но проверяемые):
`schemaVersion`, `calibrationId`, `libraryDocumentSha256`, Top/Bottom offsets как
пары IU/mm, provenance (`fixtureId`, `adVersion`, `measuredAtUtc`, `methodVersion`)
и измеренный residual. Калибровка относится к конкретной геометрии и конкретному
STEP asset, а не к имени компонента/модели.

Полный обязательный набор полей записи `schemaVersion = "1.0.0"`:

```text
schemaVersion, calibrationId,
footprintSourceUniqueId, bodyUniqueId, bodyOrdinal, libraryDocumentSha256,
stepAssetSha256,
topModelOriginOffsetIuX, topModelOriginOffsetIuY,
topModelOriginOffsetMmX, topModelOriginOffsetMmY,
bottomModelOriginOffsetLocalIuX, bottomModelOriginOffsetLocalIuY,
bottomModelOriginOffsetLocalMmX, bottomModelOriginOffsetLocalMmY,
bottomModelOriginOffsetBoardIuX, bottomModelOriginOffsetBoardIuY,
bottomModelOriginOffsetBoardMmX, bottomModelOriginOffsetBoardMmY,
representation, sourceOrigin, assetAcquisition, assetFormat, modelStateSource,
fixtureId, adVersion, measuredAtUtc, methodVersion, residualMm
```

`representation`, `sourceOrigin`, `assetAcquisition`, `assetFormat` и
`modelStateSource` повторяют значения catalog и обязаны совпадать с ними;
`measuredAtUtc` — ISO-8601 UTC `yyyy-MM-ddTHH:mm:ssZ`; `residualMm` — измеренный
feature residual в мм. Производные `e`/`bottomPivotOffsetMm` не являются
авторитетными полями и в `calibrationId` не входят; если они присутствуют как
кэш, они обязаны совпадать с вычисленным `e` в пределах `1e-9 mm`, иначе fail-closed.

`calibrationId` — нижний hex SHA-256 от UTF-8 байт канонического JSON-объекта,
содержащего все перечисленные поля, кроме самого `calibrationId`, в указанном
выше порядке. Канонический вид: без незначащих пробелов, имена полей в указанном
порядке, строки экранируются по JSON, целые — десятичные без разделителей,
мм-числа — invariant culture с фиксированными 9 знаками после точки (`F9`),
значения enum — точные имена catalog. Любое несовпадение — fail-closed.

### 2. Математический контракт

- **Система координат:** board-local right-handed, мм; XY origin — подтверждённый
  origin контура Outer (BRIDGE-000020); Z: `TopSurfaceZ=+T/2`,
  `BottomSurfaceZ=−T/2`, где `T` — только `BoardSnapshot.Properties.Thickness.Mm`.
- **Единицы:** каждый offset хранится парой целых IU и вычисленных мм;
  1 IU = 0.00000254 mm; пары обязаны проходить существующую проверку
  `LengthValue.HasConsistentMm`; в матрицу идут только конечные мм-значения.
- **Top offset** `d_top` — локальный model-origin offset того же footprint/body,
  измеренный на Top reference:
  `d_top = Rz(−θ_top) · (ModelOrigin_top.XY − ComponentPosition_top.XY)`.
- **Bottom local offset** `d_bottom_local` — тот же нормализованный offset после
  flip: `Rz(−θ_bottom) · (ModelOrigin_bottom.XY − ComponentPosition_bottom.XY)`.
- **Bottom board offset:** `d_bottom_board = (d_bottom_local.X, −d_bottom_local.Y)`;
  знак Y меняется при переходе из local bottom frame в board frame.
- **Pivot offset:** `e = d_bottom_board − d_top`. `e` — двумерный вектор, `e.z=0`,
  измеряется в мм в board frame. Положительный `e.x` в R4-A означает, что pivot
  смещён в +X от component position; знак не инвертируется. `e` не является asset
  origin, standoff или универсальной константой.
- **Порядок применения** (Bottom/Bottom, продолжение формулы BRIDGE-000018):

```text
M_base = T(P_board + d_bottom_board, BottomSurfaceZ − StandoffHeight)
         · Rx(180)
         · T(−AssetOriginLocal)
M       = T(P_board + e) · Rz(θ) · T(−P_board − e) · M_base
```

  где `θ = ComponentRotationDeg` из `{0, +90, 180, −90}`, детерминант `+1`.
  `Rx(180)` задаёт Bottom projection; `Rz(+θ)` применяется в board frame, а не
  как `Rx(180)·Rz·Rx(−180)`. Формула R4-A `T(Pi+e)·Rz(θ)·T(−P0−e)·M0` — частный
  случай этой формулы для одного footprint/asset. Core-формула BRIDGE-000017 уже
  соответствует этому порядку; scale, centering и значения по умолчанию для `dz`
  запрещены.
- **Допуски:** finite + rigid inverse + determinant `+1` с существующим Core
  допуском `1e-9`; SOLIDWORKS readback translation `≤ 0.001 mm`, rotation basis
  `≤ 1e-8`. Landmark/feature residual при независимой проверке `e` должен быть
  `≤ 0.001 mm`. R4-A residual `≈0.000024 mm` — только справочный fixture результат,
  а не новый порог и не доказательство для других footprint.

**Связь с R4-A/R4-B и недоказанные предположения.** Для фикстуры
`BRIDGE_ROT_3D` R4-B измерил `d_top=(-4.314346,+1.740448) mm` и
`d_bottom_local=(-0.943031,-1.740448) mm`; после смены знака Y получится
`d_bottom_board=(-0.943031,+1.740448) mm` и `e=(+3.371315,0) mm`. В отчёте
BRIDGE-000016 записан только `e.x`, так как на этом footprint `e.y=0`; это не
общее правило. Ненулевое `e.y` для произвольного footprint остаётся
недоказанным и должно измеряться, а не полагаться равным нулю. Дополнительно
недоказаны: применимость знака Y к любым библиотечным body; отсутствие
скрытого Z-offset в model origin; соответствие `Thickness` из пакета STEP-геометрии
(R4-B: `2.00800208 mm` в BoardProperties против `2.02800204 mm` в STEP);
стабильность `footprintSourceUniqueId`/`bodyUniqueId` после `LoadFromLibrary`
(V-07); распространение правила на compound state и projection mismatch. Эти
пункты входят в критерии будущей валидации и не ослабляют fail-closed правил.

### 3. Применимость и fail-closed

Калибровка применима только при полном совпадении всех четырёх полей ключа,
совпадении `libraryDocumentSha256`, поддерживаемом `schemaVersion` и согласованном
`calibrationId`. Дополнительно требуются `SdkExport`, `Generic`, `Embedded`,
`PlacedBodyEffective`, `BodyProjection=Bottom`, `Component.Side=Bottom`, нулевой
model state, `ModelRotationDegRaw=0` и quarter-turn rotation. Fail-closed без
матрицы при: отсутствии калибровки; нескольких подходящих записях; несовпадении
любого идентификатора; изменении STEP SHA-256; изменении footprint/body;
некорректных/неконсистентных числовых значениях; неизвестной версии схемы;
невозможности однозначно определить body. Запрещены zero/identity/reflection
fallback, «первая подходящая запись» и ослабление допусков.

Повторной калибровки требуют: изменение любого поля ключа; смена
`libraryDocumentSha256`; замена/пересоздание body; изменение representation,
source origin или state source; реэкспорт STEP; изменение методики измерения
или версии AD, влияющей на экспорт (требуется либо повторное измерение, либо
доказательство эквивалентности при том же asset SHA). Изменение thickness или
standoff не меняет XY-калибровку, но значения обязаны читаться из пакета, а не
запекаться в записи.

### 4. Версионирование

- Catalog `1.2.0` **резервируется** этим ADR, но не реализуется: production
  writer остаётся на `1.1.0`, API ledger и Exchange Package не меняются.
- Версия записи калибровки — `schemaVersion = "1.0.0"`. Читатель будущей версии
  `1.2.0` обязан принимать записи `1.0.0`; writer будущей реализации выпускает
  только `1.0.0`.
- Пакеты `1.0.0`/`1.1.0` без `footprintCalibration` остаются читаемыми;
  Bottom остаётся Unsupported из-за отсутствия калибровки.
- Неизвестная будущая версия catalog или `schemaVersion` даёт Unsupported без
  молчаливого downgrade/парсинга.
- Миграции с неверсионированных исследовательских записей D-023 нет: такие
  записи недействительны и должны быть измерены заново. Откат к `1.1.0` возможен
  только как отказ от калибровки, а не как частичное применение полей.

### 5. Критерии будущей production-реализации

До активации Bottom требуются: не менее трёх калибровочных записей для минимум
двух разных footprint/body, включая хотя бы один ненулевой rotation; измеренные
Top/Bottom offsets и независимая проверка знака и величины `e` по landmark-точкам
полного STEP (не переиспользующая ту же формулу); реальный Bottom STEP package
из AD26 с AP214/`SdkExport`/`PlacedBodyEffective` и неизменённым SHA исходного
`.PcbDoc`; `.SLDASM` с Top и Bottom occurrences и повторным использованием
native `.SLDPRT`; save/reopen, count/mapping, transform readback, board fixed,
`CleanupStatus=Verified`; отсутствие регрессии Top (текущие 20/20 и 4/4 smoke
и полный test suite); подтверждённые diagnostic tests для всех fail-closed
условий. CAD smoke в рамках BRIDGE-000022 не выполняется.

**Альтернативы.**

- Оставить исследовательский проект без версии: отклонено — не обеспечивает
  однозначности и проверяемости.
- Использовать `e=+3.371315…316 mm` как универсальную константу: отклонено —
  значение относится только к `BRIDGE_ROT_3D`.
- Принять несколько подходящих записей по первой из них: отклонено —
  неоднозначность недопустима.

**Последствия.**

- D-024 заменяет research-проект D-023 окончательным контрактом, но не меняет
  production-поведение: SOLIDWORKS продолжает отклонять Bottom.
- Production catalog/API ledger/Exchange Package/transform engine в этом ADR
  не изменяются; реализация потребует отдельного PR с тестами и CAD-доказательствами.
- V-07 (стабильность `SourceUniqueId`) остаётся открытым вопросом и входит в
  критерии будущей валидации, а не является основанием для ослабления ключа.
- Затронутые документы: `DECISIONS.md`, `ARCHITECTURE.md`,
  `DEVELOPMENT_RULES.md`, `PROJECT_CONTEXT.md`, `AGENTS.md`, `README.md`.

---

## D-025 — Repeatable Top-only selected-package workflow

**Статус:** Accepted (code contract; CAD runtime activation remains operator-gated).

**Контекст.** BRIDGE-000041 зафиксировал, что повторяемый Top-only workflow требует отдельного
решения. BRIDGE-000042 показал практический отказ: два успешных `PACKAGE_EXPORT_OK` для одной
сессии. BRIDGE-000043/000044/000050 добавили in-process at-most-once dispatch, terminal state
и изоляцию вторичных ошибок, но оставили fallback request ID на основе хэша пути документа,
что блокирует повтор экспорта того же `.PcbDoc`.

**Решение.**

1. Каждый вызов команды `ExportBoardSnapshot` создаёт новый operation request ID (`Guid.NewGuid`).
   Явный GUID в параметрах сохраняется и используется для управляемой проверки дубликатов.
   Хэш пути документа остаётся только в совместимой helper-функции и в workflow не применяется.
   Гарантия — at-most-once dispatch в рамках процесса; exactly-once не заявляется.
2. Выборка берётся из текущего PCB-выделения через подтверждённые типизированные SDK-вызовы
   без изменения выделения. Объект отображается на `ComponentInstance.Id` через существующий
   ownership resolver; если владение недоступно или недоказуемо, компонент пропускается с
   причиной. Компоненты не-Top и тела с projection не-Top не попадают в пакет.
3. Внутри Altium Add-in добавляется чистый фильтр выделения и фильтрация snapshot/model по
   разрешённым component ID. Если не осталось ни одного подходящего Top-компонента, операция
   reject до package root, workspace, model, board и writer. Никакие Bottom-объекты не
   экспортируются в пакет этой команды.
4. После записи `ExchangePackageReader.Read` возвращает пакет; дополнительно проверяется точное
   совпадение component ID с approval set и отсутствие не-Top component/body. Расхождение даёт
   `Uncertain`, удаление пакета и отсутствие `PACKAGE_EXPORT_OK`. Успех объявляется только после
   этой проверки.
5. Результат оператору содержит `status`, package ID/path, выбранные/экспортированные/пропущенные
   компоненты с причинами, счётчики warning и вторичные ошибки. Пропущенные компоненты поднимают
   warning-флаг; вторичные ошибки логирования/cleanup не понижают подтверждённый `Completed`.
6. Границы компонентов не меняются: Core остаётся без CAD SDK, Add-in не ссылаются друг на друга.
   D-023/D-024, fail-closed ownership, transform conventions, `SW-PLC-006/007` и отклонение Bottom
   в SOLIDWORKS остаются без изменений.

**Последствия.**

- Последовательности A → B → A создают три независимых request/invocation/package ID; повтор
  явного request ID отвергается без повторного dispatch.
- Автоматические тесты покрывают orchestration, package readback и отказ от Bottom-содержимого;
  реальный CAD smoke в BRIDGE-000053 не выполнялся и требует разрешения оператора.
- Production код команды теперь придерживается Top-only контракта, но допуска к реальным PCB,
  STEP и SOLIDWORKS в рамках этого PR нет; runtime-статус остаётся `not_authorized`.

**Альтернативы.**

- Оставить fallback request ID на хэше документа: отклонено — повтор того же `.PcbDoc` недоступен.
- Продолжать whole-board пакет и фильтровать только в SOLIDWORKS: отклонено — пакет содержал бы
  Bottom-ссылки и не давал проверяемого selected-package контракта.
- Пропускать компоненты без объяснения: отклонено — результат оператору обязан содержать причины.

---

## D-026 — Side-car ownership и in-place repeat sync для SOLIDWORKS

**Статус:** Accepted (code contract; CAD runtime activation remains operator-gated).

**Контекст.** BRIDGE-000064/000065/000067 показали, что повторный импорт не может безопасно
пересоздавать `.SLDASM`: это теряет пользовательские объекты и делает владение occurrence
недоказуемым. Exchange Package не хранит MCAD-ownership и не должен загрязняться локальными
идентификаторами CAD (D-005/D-016). Требовался локальный контракт, который доказывает, какие
occurrence создал Bridge, и позволяет применять новый пакет без удаления пользовательских данных.

**Решение.**

1. Влаждение хранится в локальном side-car `<assembly>.bridge-sync.json` рядом с целевой
   `.SLDASM`, вне Exchange Package и вне Git. Схема фиксирует версию, имя сборки, детерминированные
   имена bridge-owned occurrence (`BRIDGE-<SHA256 prefix>`), имя `BRIDGE-BOARD`, имена native part,
   применённые матрицы и статус `Active`/`Stale`. `ComponentId + BodyOrdinal` остаётся ключом
   соединения внутри пакета, а не library identity (D-010).
2. Повторный импорт изменяет существующую сборку in-place: добавляет только новые bridge-owned
   occurrence, заменяет ссылку только у подтверждённого occurrence, исчезнувшие из пакета ключи
   помечает `Stale` и оставляет в сборке. Удаление, `Unfix` и переименование пользовательских
   объектов запрещены.
3. До первой CAD-мутации проверяются полнота inventory, валидность пакета и плана, доступность
   side-car для записи, доступность и полнота baseline открытых документов, отсутствие целевой
   сборки среди открытых документов, отсутствие неопознанных occurrence, совпадение сохранённых
   и фактических part/transform и неизменность board placement. Любая неоднозначность — fail closed.
4. Имена bridge-owned occurrence читаются обратно сразу после присвоения. После сохранения сборка
   закрывается и повторно открывается; до записи side-car и до успеха проверяются количество
   occurrence, детерминированные имена после reopen, пути native part, матрицы и fixed-состояние
   board. Изменение placement в пакете без изменения геометрии не применяется молча и блокируется
   до отдельной подтверждённой политики.
5. Recovery: если CAD-мутация завершена частично, операция возвращает `uncertain` без сохранения;
   если сохранение прошло, но верификация не подтвердилась — `verification_failed`; если сборка
   сохранена и подтверждена, а state не записан — `state_update_required`. Автоматической
   реконструкции side-car нет: она потребовала бы отдельного протокола владения. Недоказанная
   cross-package identity geometry reuse даёт warning `SW-SYNC-147` и требует подтверждения
   оператора до production.

**Альтернативы.**

- Пересоздавать сборку из шаблона при каждом импорте: отклонено — удаляет пользовательские объекты.
- Хранить владение в Exchange Package: отклонено — смешивает runtime-состояние MCAD с ECAD-пакетом (D-005/D-016).
- Доверять совпадению имени part и матрицы без side-car: отклонено — не доказывает владение и
  допускает подмену пользовательских occurrence.

**Последствия.**

- Добавлен и проверен только code-level контракт повторной синхронизации; production Top-only,
  Bottom/Native/External, registry, установщик и полноценный Add-in не активируются.
- Изменения D-024, S-014/S-019/S-020/S-021 и границ Core/Altium/SOLIDWORKS нет.
- Реальный CAD smoke с подготовленной bridge-сборкой остаётся отдельным разрешением оператора.

---

## D-027 — Persistent change journal и recovery повторной синхронизации

**Статус:** Proposed (code contract; production activation и CAD smoke остаются operator-gated).

**Контекст.** D-026 фиксирует владение occurrence и in-place повторный импорт, но side-car
`1.0.0` хранит только последний inventory без истории попыток. После перезапуска нельзя доказать,
была ли операция завершена, какие изменения уже подтверждены и почему предыдущая попытка
отклонена. Раздельный файл журнала создал бы риск расхождения журнала, сборки и подтверждённого
состояния.

**Решение.**

1. История хранится в том же локальном side-car `<assembly>.bridge-sync.json` (D-026), схема
   эволюционирует до `1.1.0` без нового файла. Добавляются необязательные поля `history`,
   `activeSyncId`, `confirmedSyncId`, `confirmedPackageId`. Файлы `1.0.0` читаются и мигрируются
   в памяти как пустая история; неизвестные версии явно отклоняются до CAD-мутаций. Запись
   остаётся атомарной через временный файл и `File.Move(overwrite: true)`.
2. Идентичность объекта — `ComponentId + BodyOrdinal` внутри пакета (D-010); контрольные суммы и
   имена native part не являются идентификатором. Категории журнала: `Added`, `Removed`,
   `GeometryChanged`, `PlacementChanged`, `BoardChanged`, `IdentityUnresolved`, `Conflict`,
   `Preserved`. Неразрешённая идентичность и дубликаты ключа не сливаются автоматически: они
   фиксируются как `IdentityUnresolved` / `Conflict` и блокируют мутацию CAD. Для каждой записи
   сохраняются подтверждённые inventory до и после, где они доступны.
3. Статусы попытки: `Detected`, `Planned`, `Applied`, `Verified`, `Rejected`, `Uncertain`.
   `Verified` выставляется только после сохранения, закрытия, повторного открытия и сверки
   assembly; `Planned` фиксируется до первой CAD-мутации, `Applied` — после фактических мутаций,
   `Rejected` — для блокировок до мутации, `Uncertain` — для частичной мутации, ошибки сохранения,
   провала верификации и сбоя записи состояния. Ошибка до CAD-мутации не превращает попытку в успешную.
4. При обнаружении `activeSyncId` после перезапуска незавершённая попытка не считается успешной.
   Если её ожидаемый inventory совпадает с сохранённой сборкой, запись помечается
   `Verified` + `Recovered`; если нет — `Uncertain` и автоматическая реконструкция отклоняется.
   Повтор пакета с тем же `packageId` и набором `Preserved` не применяется повторно.
5. Оператору возвращается сводка: новые изменения, применённые изменения, подтверждённые
   изменения, конфликты, неразрешённые объекты и незавершённые операции. Сводка доступна в
   `SolidWorksAssemblySyncResult.ChangeSummary` и в smoke-отчёте.
6. Initial placement создаёт первую `Verified`-запись с `Added`/`BoardChanged`; пользовательские
   occurrence не удаляются. D-026,fail-closed preflight и запрет production Top-only/Bottom
   остаются в силе.
7. Операторские операции (BRIDGE-000070) работают с тем же side-car: просмотр и сравнение версий
   не открывают CAD; отказ от незавершённой операции добавляет `Rejected`-запись, не изменяя
   подтверждённые; повтор и возврат формируют новую запись через существующий
   `SolidWorksAssemblySyncService`. Возврат разрешён только к подтверждённому предку при точном
   совпадении inventory пакета с целевым состоянием; удаление occurrence не выполняется.
   Подтверждённые записи неизменяемы, повреждённый state не исправляется автоматически.
8. Операторская диагностика (BRIDGE-000071) выполняется read-only через
   `BridgeSyncDiagnosticsService` и smoke `--diagnose <assembly.SLDASM>`. Она не пишет state,
   не выполняет CAD-мутации, не восстанавливает данные автоматически и не ослабляет fail-closed
   правила. Статусы `Healthy`/`Warning`/`Blocked`/`Uncertain` сопровождаются конкретной причиной.
   Отчёт включает UTC timestamp, пути сборки/state, schema version, confirmed sync/package,
   per-component диагностику, историю, recovery capabilities, blocking reasons и warnings.
   Если live assembly inventory недоступен, результат не может быть `Healthy`: отсутствие
   baseline/actual inventory даёт `Uncertain` или `Blocked` с причиной.
9. Операторский preview повторной синхронизации (BRIDGE-000072) выполняется read-only через
   `BridgeSyncPreviewService` и smoke `--sync-preview <assembly.SLDASM> --package <package-path>`.
   Preview загружает пакет, читает существующую сборку и использует существующий
   `SolidWorksAssemblySyncPlanner`; отдельного механизма планирования или новых правил identity
   нет. Ни assembly, ни side-car, ни подтверждённая history не изменяются. `canApply=true`
   возможен только при полном inventory пакета, проверенном live inventory/baseline, отсутствии
   незавершённой операции и отсутствии blocking conflicts. Per-occurrence запись показывает
   `ComponentId`/`BodyOrdinal`, текущее и целевое состояние, действие, placement/geometry,
   ownership и причину; filename/checksum/Pattern/UniqueID не являются identity.
10. Операторское применение сохранённого preview (BRIDGE-000073) выполняется через тот же
    `SolidWorksAssemblySyncService` без нового mutation engine. Preview persistence фиксирует schema
    (`ecad-mcad-bridge/solidworks-sync-preview`), schema version `1.0.0`, planner version `1.0.0`,
    preview id, package/inventory/ownership/plan fingerprints, summary и confirmed sync/package;
    side-car получает необязательное поле `appliedPreviewId` (state schema `1.1.0`). Preflight перед
    apply проверяет package id/fingerprints, inventory, ownership, planner output, `canApply`,
    отсутствие конфликтов и неподтверждённого ownership, а также повторное применение; mismatch
    отклоняет preview с `StalePreview` до любой CAD-мутации и не пересчитывает новый план.
11. Восстановление после `Uncertain`/прерванного apply (BRIDGE-000074) выполняется read-only
    `BridgeSyncReconciliationService` и строго классифицирует состояние: `VerifiedApplied` (live
    inventory соответствует ожидаемому результату preview, identity и inventory подтверждены),
    `NotApplied` (соответствует состоянию до apply), `PartiallyApplied` (часть действий preview
    отражена), `Conflict` (изменения, не объясняемые preview, либо несовместимый side-car/package)
    и `Unverifiable` (недостаточно данных). Filename/Pattern/checksum/непроверенный instance ID не
    заменяют identity. Reconciliation не мутирует CAD и не пишет state. Только `VerifiedApplied`
    разрешает `--sync-confirm-applied`, только `NotApplied` — `--sync-confirm-not-applied`;
    остальные статусы не компенсируются автоматически и не запускают повторный apply. Решение
    оператора записывается новой записью history; подтверждённые записи не изменяются, side-car
    пишется атомарно, при ошибке записи успех не сообщается. Повторное подтверждение отклоняется
    с `AlreadyResolved`.
12. Устойчивый журнал выполнения apply (BRIDGE-000075) хранится отдельно от подтверждённого
    sync state в `%TEMP%/EcadMcadBridge/journals/<executionId>.json` и связан с ним только через
    `executionId`/`previewId`. Каждая операция фиксирует schema/version, preview/package id,
    `assemblyKey` (hash, без абсолютного пути), статус и последовательность шагов
    (`Add/Remove/Replace/Transform/Save/Reopen/Verify`) с ожидаемым состоянием до/после, временем,
    результатом (`Started/Completed/Failed/Uncertain/Skipped`) и ошибкой/диагностикой. Запись
    атомарная; проверяются schema/version, монотонность ordinal, уникальность `stepId`, связь
    `executionId`/`previewId`/`packageId` и повторное выполнение завершённого preview. `Started`
    до CAD-мутации обязателен; ошибка записи до мутации блокирует apply, после мутации даёт
    `Uncertain`; `Started`/`Uncertain` никогда не считаются `Completed`. Журнал — дополнительное
    evidence для reconciliation, но сам по себе не доказывает состояние CAD; расхождение с live
    inventory даёт `Conflict`/`Unverifiable`. Подтверждённая history задним числом не меняется.
13. Границы выполнения apply (BRIDGE-000076) фиксируются `BridgeSyncCheckpoint` (append-only цепочка
    `Prepared → Applying → Completed/Interrupted/Uncertain/Invalidated`). Checkpoint связан с execution
    journal и preview через `executionId`/`previewId` и хранит `completedStepIds`, `remainingStepIds`,
    fingerprints inventory и journal, `previousCheckpointId` и причину. Планируемые операции делятся
    на последовательные batches с стабильными ID и pre/post fingerprints; группа — не ACID-транзакция,
    SOLIDWORKS не гарантирует атомарность набора CAD-операций. `Resume` разрешён только при
    согласованной цепочке, совпадении live inventory с последним `Completed` checkpoint и отсутствии
    `Uncertain`/`Conflict`/`Unverifiable`; без live inventory resume запрещён. `Completed` actions не
    повторяются, `Started` не считается выполненным, частичная группа не компенсируется автоматически.
    `Abort` закрывает выполнение без rollback и сохраняет последнюю подтверждённую точку. Запись
    checkpoint атомарная; `Completed` checkpoint неизменяем, предыдущие не переписываются.
14. Incremental sync (BRIDGE-000077) вычисляет минимальный mutation set между подтверждённым
    state, live inventory и текущим package через `BridgeIncrementalSyncPlanner`. Классификация:
    `Unchanged`/`Preserved` (NoOp), `GeometryChanged` (Replace), `PlacementChanged` (Transform),
    `GeometryAndPlacementChanged` (Replace с проверкой placement), `Added` (Add), `Removed` (Remove),
    `IdentityUnresolved` (Block), `Conflict`. Незаменённые компоненты не входят в CAD-mutation set.
    Fingerprints разделены: geometry (artifact SHA-256 + model metadata + native part, provenance
    из package), placement (нормализованный transform в mm) и identity (только `ComponentId` +
    `BodyOrdinal`). Filename/Pattern/checksum платы/PackageSpecificHash/непроверенный instance ID не
    заменяют identity; недоказанная provenance даёт `IdentityUnresolved`/`Conflict`. Содержимое
    artifact может определять неизменность, но не личность. `BridgeGeometryArtifactCache` —
    content-addressed SHA-256 кеш metadata с проверкой целостности, атомарной записью и отказом при
    неизвестной версии/непроверенной provenance; кеш не является источником identity. NoOp шаги
    фиксируются в execution journal как `Skipped` и не попадают в checkpoint mutation set;
    подтверждённое состояние обновляется только после полной верификации.
15. Dependency-aware preparation (BRIDGE-000078) разделяет apply на preparation phase и CAD
    execution phase. `BridgeSyncDependencyGraph` строит узлы occurrence/geometry artifact/preparation
    task/CAD mutation/verification с рёбрами `RequiresGeometry/RequiresPreparation/RequiresMutation/
    RequiresVerification/DependsOn/SharesArtifact`, проверяет циклы и отсутствующие зависимости,
    топологически сортирует и детерминированно группирует независимые preparation tasks. CAD-мутации
    остаются строго последовательными; общие content-addressed STEP artifacts подготавливаются один
    раз (`BridgeGeometryArtifactRegistry`, reference counting, безопасная очистка только неиспользуемых
    записей). Параллелизм разрешён только для pure preparation tasks без SOLIDWORKS COM, package и
    пользовательских документов; `Task.Run` не применяется к CAD thread affinity, дополнительные
    SOLIDWORKS instances не создаются. Ограничение `MaxDegreeOfParallelism` по умолчанию 2;
    результат подготовки сохраняется атомарно (`BridgePreparedGeometryArtifact`) и переиспользуется
    только при совпадении source/geometry fingerprints и версии подготовки. Ошибка подготовки
    блокирует зависящие CAD-операции; независимые задачи могут завершиться, итог — `Blocked`/
    `PartiallyPrepared`, успех всей платы не заявляется. Apply не начинает CAD-мутации при неполной
    подготовке; журнал/checkpoint сохраняют graph/manifest fingerprints и preparation task IDs.
    Registry и cache не являются источником identity; совпадение STEP artifact не означает
    совпадение компонентов. SOLIDWORKS не гарантирует атомарность набора CAD-операций.
16. Сквозной сценарий одного компонента (BRIDGE-000079) реализован `BridgeComponentSyncScenario`
    поверх существующих сервисов: подтверждённая identity (`ComponentId`+`BodyOrdinal`), incremental
    plan, preview, dependency graph/preparation, последовательный Apply через
    `SolidWorksAssemblySyncService`, journal/checkpoint и verification фактического состояния.
    Preview/preparation сами по себе не считаются успешной синхронизацией; `Verified` требует
    применённого и проверенного состояния, `AppliedUnverified` фиксирует отсутствие подтверждения.
    NoOp не запускает CAD и не создаёт journal; при недоказанной identity/конфликте/graph/preparation
    сценарий блокируется. Записанное в side-car изменение placement остаётся fail-closed конфликтом
    по D-026; автоматический перенос placement не выполняется. Повторный запуск без изменений даёт
    `NoOp`, изменение одного компонента не затрагивает остальные. Сценарий не создаёт параллельный
    mutation engine и не ослабляет D-024/D-026.
17. STEP geometry preparation (BRIDGE-000080) выполняется `StepGeometryPreparationPipeline` поверх
    изолированного `IStepGeometryParser`. В репозитории реализован `StepStructuralParser`: разбор
    ISO-10303-21, проверка envelope/schema/сущностей/ссылок, поддерживаемые редакции
    (AUTOMOTIVE_DESIGN/AP214, CONFIG_CONTROL_DESIGN/AP203, AP242), единицы длины, наличие
    manifold solid bodies и cartesian points, bounding box и body count. Пайплайн детерминированно
    нормализует STEP, пишет подготовленный артефакт атомарно, проверяет SHA-256 повторным чтением и
    сохраняет подготовленные данные в `BridgePreparedGeometryArtifact`. Повторное использование
    требует совпадения source/geometry fingerprints и версии пайплайна; изменённая геометрия получает
    новый артефакт. Apply использует только полностью подготовленный и проверенный артефакт; metadata-only
    подготовка не считается успешной. Полная B-rep топологическая/watertight проверка требует
    геометрического ядра, которого нет в зависимостях репозитория; adapter contract позволяет добавить
    его без изменения пайплайна. Это ограничение документируется и не выдаётся за полноценную
    kernel-валидацию. SOLIDWORKS для подготовки не используется; CAD mutations остаются
    последовательными; D-024/D-026 не меняются. Complex-entity форма единиц STEP
    (`#id = ( LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(...) )`) поддерживается и покрыта regression test
    (BRIDGE-000082 runtime validation).
19. Многокомпонентная синхронизация (BRIDGE-000083) выполняется
    `BridgeMultiComponentAssemblyService` поверх существующих сервисов: prepared STEP artifacts →
    `BridgeStepPartImportService` (BRIDGE-000081) → `ISldWorks.NewDocument` + `AssemblyDoc.AddComponent5`
    → composition/geometry verification через `GetComponents`/`GetModelDoc2`/`GetBodies2`/`GetBodyBox`
    → `SaveAs3` → `OpenDoc6` → повторная проверка. Identity — только `ComponentId`+`BodyOrdinal`;
    дубликаты логической identity блокируются, два разных компонента с одинаковыми именами не
    объединяются. Существующая Assembly с ожидаемым составом принимается как `NoOp` без мутаций;
    несовпадающий состав не модифицируется. Все CAD-мутации последовательны; частичные ошибки
    диагностируются, дубликаты не создаются. Placement не расширяется: контрольный fixture использует
    нейтральные transforms из существующих contracts; записанное placement change остаётся fail-closed
    (D-026). Production Bottom/Top-only не активируются. Реальный Assembly runtime smoke в рамках задачи
    не запускался (требуется отдельное разрешение оператора); автоматические тесты используют fake CAD
    boundary и не доказывают реальную интеграцию.
20. Selective in-place update (BRIDGE-000084) выполняется `BridgeInPlaceComponentUpdateService`:
    reconciliation существующей Assembly с incremental plan по доказанной identity (`ComponentId` +
    `BodyOrdinal`, occurrence name выводится детерминированно), классификация
    `Unchanged/Added/Changed/Removed/IdentityConflict/GeometryConflict/Unknown`. Замена одного
    occurrence использует документированный `IAssemblyDoc.ReplaceComponents(newPart, config,
    ReplaceAllInstance=false, ...)` для выбранного через `ModelDocExtension.SelectByID2` компонента;
    удаление — `ModelDoc2.EditDelete()` по выбранному компоненту. `IComponent2` в SDK 34.3.2.3 не имеет
    `ReplaceComponents`; используется assembly-level контракт. Успешный HRESULT не считается
    доказательством: сервис повторно читает Assembly и проверяет состав, ссылки Part, geometry
    fingerprint и transforms; неизменённые экземпляры обязаны сохранить прежний Part и transform.
    Новая геометрия проверяется до замены. Итоговый `Verified` требует Save/Reopen и повторной проверки.
    Повторный запуск с совпадающим состоянием даёт `NoOp`; частичный сбой диагностируется
    (`RecoveryRequired`/`Blocked`), слепой повтор Replace не выполняется. Placement не расширяется
    (D-026); production Bottom/Top-only не активируются. Реальный Assembly runtime smoke в рамках
    задачи не запускался (нужно отдельное разрешение); тесты используют fake CAD boundary.
21. Runtime-валидация семантики selective update (BRIDGE-000085) разделена на Stage A (подготовка
    fixture/harness/automated tests без запуска CAD) и Stage B (реальный SOLIDWORKS, только по
    отдельному разрешению оператора). Fixture: PartA с двумя occurrences A1/A2, PartB, PartC и
    изменённый PartA2. Runtime harness `tools/EcadMcadBridge.AssemblyRuntimeValidation` без
    `--confirm-run` не подключается к SOLIDWORKS и завершается `Not run — awaiting explicit operator
    authorization`; destructive-операции выполняются только на изолированных копиях во временном
    workspace. Stage B не выполнялся; runtime-поведение `ReplaceComponents(ReplaceAllInstance=false)`,
    `EditDelete`, Save/Reopen и repeat остаётся неподтверждённым до разрешения оператора.
22. Multi-component ChangeSet (BRIDGE-000086) выполняется `BridgeChangeSetExecutionService` поверх
    существующего `IBridgeAssemblyAccess` (BRIDGE-000084/085); отдельный mutation engine не создаётся.
    Операции `ReplaceOccurrence`/`AddOccurrence`/`RemoveOccurrence`/`KeepUnchanged` идентифицируются
    только `ComponentId`+`BodyOrdinal`; occurrence name — необязательный locator, подтверждённый
    baseline, а не identity. Global preflight до первой CAD-мутации проверяет уникальность
    operation id/identity, unknown occurrences, доступность artifacts, актуальность previous
    fingerprint, transform/suppression (D-026 fail-closed) и готовит все новые Part. Порядок
    `Changed → Added → Removed`; `Unchanged` — только verification. После каждой мутации — чтение,
    проверка, save checkpoint; recovery и idempotency определяются reconciliation живой Assembly, а
    журнал (`PreflightCompleted`...`FinalVerified`/`RecoveryRequired`) остаётся advisory и не является
    основанием для повторной мутации. `Verified` — только после Save/Reopen verification. Stage A
    (код/tests/harness) выполнен без CAD; Stage B (реальный SOLIDWORKS, recovery, deployment) —
    только по отдельному разрешению оператора; harness без `--confirm-run` завершается
    `Not run - awaiting explicit operator authorization`. D-024/D-026 сохраняются, production
    Bottom/Top-only не активируются.
23. Пользовательский интерфейс (BRIDGE-000088) реализован как WinForms dockable panel в существующем
    Altium Add-in (`ServerModule`/`ServerPanelView`), с отдельным `BridgePanelPresenter` и моделями
    `EcadMcadBridge.Altium.UI`. Панель показывает Project/Board, SOLIDWORKS status, synchronization
    state, Component Browser, ChangeSet по группам Added/Changed/Removed/Unchanged/Placement changed/
    Missing geometry/Identity conflict/Blocked и operation log; команды Refresh, Prepare Geometry,
    Refresh Preview, Synchronize, Cancel, Reconcile, Open Report зарегистрированы в существующем
    command launcher и во внешнем меню `.ins`/`.rcs`. PCB и Exchange Package обрабатываются только
    существующими Altium adapter/export; SOLIDWORKS-операции выполняются через существующий command
    surface как отдельный процесс, без ссылки Altium Add-in на SOLIDWORKS interop и без второго
    host. Длительные операции асинхронны, отмена завершает процесс, ошибки/recovery видимы.
    D-024/D-026 не обходятся: blocked-операции показываются, Synchronize отключается. UI-настройки
    хранятся в LocalAppData; состояние синхронизации остаётся в side-car. Подробнее — D-028.
24. Interactive workflow (BRIDGE-000089) расширяет D-028: сортировка/фильтры Browser,
    multi-select и команды выбора, контекстное меню, карточка компонента, фильтрация ChangeSet,
    исключение/включение компонентов из Preview, stale-preview guard, реальный прогресс выполнения,
    Geometry preparation UX и Assembly Overview. Исключение выполняется в существующем pipeline:
    исключённый существующий occurrence сохраняется через current state (Preserve/NoOp), исключённый
    новый не добавляется; blocked-компоненты исключать нельзя. UI перед apply повторно строит preview
    и блокирует устаревший план; apply service перепроверяет fingerprints. Прогресс приходит из
    `BridgeSyncApplyService`/`SolidWorksAssemblySyncService` через CLI `progress|`-строки, а не
    имитируется. Настройки (размер, вкладки, фильтры) сохраняются в LocalAppData. D-024/D-026,
    suppression, production Bottom/Top-only и placement automation не ослабляются. Подробнее — D-029.
18. Импорт подготовленного STEP в SOLIDWORKS Part (BRIDGE-000081) выполняет
    `BridgeStepPartImportService` через документированный API `ISldWorks.GetImportFileData`,
    `ISldWorks.LoadFile4`, `PartDoc.GetBodies2`, `IBody2.GetBodyBox`, `ModelDocExtension.SaveAs3`,
    `ISldWorks.OpenDoc6`, `ISldWorks.CloseDoc`. Preflight проверяет prepared artifact (validation,
    provenance, kernel identity/version, units, body count, bbox), SHA-256 содержимого непосредственно
    перед импортом и отсутствие существующего целевого SLDPRT. После импорта независимо проверяются
    solid/surface body counts и bounding box (mm) с заранее объявленным допуском 0.5 мм; затем
    выполняется SaveAs3, проверка файла, Close, OpenDoc6 и повторная проверка geometry. Статусы:
    `Verified`, `ImportedUnverified`, `ImportFailed`, `GeometryMismatch`, `Blocked`. `Verified`
    возможен только после успешной проверки фактически импортированной и повторно открытой геометрии;
    успешный возврат LoadFile4 сам по себе успехом не считается. B-rep топологическая/watertight
    валидация через geometry kernel не выполняется (нет подтверждённой зависимости); structural STEP
    validation отделена от CAD geometry verification. Импорт остаётся последовательным; повторный
    запуск не создаёт дубликат SLDPRT; журнал/checkpoint фиксируют шаг импорта. D-024/D-026 не
    ослабляются.

**Альтернативы.**

- Отдельный файл журнала рядом с side-car: отклонено — увеличивает риск расхождения журнала и
  подтверждённого состояния.
- Идентичность по checksum/size/имени part: отклонено — нарушает D-010 и допускает подмену.
- Считать перезапущенную операцию успешной без сверки: отклонено — теряется доказательство
  сохранения и владения.
- Автоматически удалять или сливать неопознанные occurrence: отклонено — данные пользователя.

**Последствия.**

- Изменения остаются в `EcadMcadBridge.SolidWorks`; границы Core/Altium/SOLIDWORKS и TFM не меняются.
- Требуется ревью Operator до перевода статуса в `Accepted` и до любой production-активации.
- Реальный CAD smoke с подготовленной bridge-сборкой остаётся отдельным разрешением оператора.

---

## D-028 - User interface ECAD-MCAD Bridge

**Статус:** Accepted (code contract; ручной smoke в Altium Designer остаётся operator-gated).

**Контекст.** O-003 (UI-стек Add-in) оставался открытым; существующая панель `ECAD-MCAD Bridge`
содержала только метку запуска сервера. BRIDGE-000088 требует полноценный dockable UI. По
архитектуре Altium Add-in не ссылается на SOLIDWORKS interop, а SOLIDWORKS backend — на Altium SDK.
Существующий SOLIDWORKS command surface уже предоставляет read-only status, preview, dependency
preparation, apply и reconcile с JSON-контрактами.

**Решение.**

1. UI реализуется как WinForms dockable panel в `EcadMcadBridge.Altium` на существующих
   `ServerModule`/`ServerPanelView`; второй UI-стек и WPF не вводятся.
2. Логика панели отделена в `EcadMcadBridge.Altium.UI`: `BridgePanelPresenter`, модели, фильтры,
   operation log и явный state machine. Presenter не ссылается на WinForms и не обращается к CAD COM.
3. PCB читается и Exchange Package экспортируется только через существующие `AltiumBoardSnapshotAdapter`
   и `ExportBoardSnapshotHandler`.
4. MCAD-граница — вызов существующего SOLIDWORKS command surface как отдельного процесса
   (`--ui-status`, `--sync-preview`, `--sync-prepare`, `--sync-apply`, `--sync-reconcile`). Altium
   Add-in не ссылается на `EcadMcadBridge.SolidWorks` или его interop; параллельный Add-in host не
   создаётся. Путь к command executable разрешается из `ECAD_MCAD_BRIDGE_CLI`, настроек UI или
   dev-дерева; в production задаётся Оператором.
5. Команды регистрируются в существующем `InitializeCommands`; пункты меню — в `.ins`/`.rcs`.
6. UI-настройки (package root, assembly path, command path) хранятся в LocalAppData. Состояние
   синхронизации остаётся в side-car SOLIDWORKS; UI не создаёт второе состояние.
7. Длительные операции выполняются асинхронно; отмена завершает процесс; ошибки и recovery
   отображаются явно. D-024/D-026 не обходятся: blocked-операции видны, Synchronize отключён.

**Альтернативы.**

- Прямая ссылка Altium Add-in на `EcadMcadBridge.SolidWorks`: отклонено — нарушает границу SDK и
  загружает SOLIDWORKS interop в процесс Altium.
- Повторная реализация planner/preview в Altium: отклонено — дублирует бизнес-логику BRIDGE-000072…086.
- Новый отдельный Add-in host: отклонено — параллельный host и вторая точка состояния.
- WPF-панель: отклонено — существующий host и smoke-панель используют WinForms; смена стека требует
  отдельного решения.

**Последствия.**

- Для работы MCAD-команд в production нужен доступный executable существующего command surface и
  запущенный SOLIDWORKS; иначе панель показывает Not connected/Error, а не фиктивный результат.
- Автоматические тесты панели используют fake board/backend и не являются доказательством реального
  Altium/SOLIDWORKS runtime; ручной smoke в AD и CAD остаётся отдельным шагом.
- B-rep, production Bottom/Top-only, placement automation и reverse sync не затрагиваются.

---

## D-029 - Interactive synchronization workflow

**Статус:** Accepted (code contract; ручной smoke в Altium/SOLIDWORKS остаётся operator-gated).

**Контекст.** BRIDGE-000088 дал панель и команды, но инженеру нужен полный сценарий:
выбор компонентов, понимание плана, исключение отдельных компонентов, фактический прогресс
выполнения и проверка результата. Прямое редактирование UI-модели плана без сервисов дало бы
ложный план; имитация прогресса запрещена.

**Решение.**

1. Исключение компонента (`--exclude`) выполняется в существующем preview/apply pipeline:
   для исключённого существующего occurrence эффективный запрос берётся из подтверждённого state
   (текущий Part и transform), поэтому planner выдаёт `Preserve`/NoOp; исключённый новый occurrence
   не добавляется. Полный inventory пакета сохраняется, второй engine не создаётся.
2. Blocked/identity-conflict компоненты исключать нельзя; preview возвращает blocker, UI не даёт
   обойти D-024/D-026.
3. Stale preview: перед Synchronize UI повторно строит preview и сравнивает previewId и fingerprints;
   при расхождении план обновляется и применение не начинается. Apply service независимо
   перепроверяет preview/package/inventory/ownership/plan.
4. Реальный прогресс: `BridgeSyncApplyService` и `SolidWorksAssemblySyncService` испускают
   stage/component/completed/total события; CLI печатает `progress|...`; UI stream-ит stdout процесса
   и обновляет стадии Preflight → Geometry → Part import/update → Assembly changes → Verification →
   Save/Reopen → Final. Прогресс не синтезируется UI.
5. UI: сортировка/фильтры, multi-select и команды выбора, контекстное меню, карточка компонента,
   фильтрация ChangeSet, исключение/включение, Execution и Assembly Overview, настройки размера,
   вкладок и фильтров, защита от повторного запуска и подтверждение закрытия во время операции.
6. Suppression читается только для отображения и не изменяется; production Bottom/Top-only,
   placement automation и reverse sync не активируются.

**Альтернативы.**

- Исключение только в UI без изменения сервисного плана: отклонено — UI показывал бы ложный план,
  а Synchronize применял бы исключённые операции.
- Фильтрация `placementPlan.Requests` без сохранения full-inventory: отклонено — ломает проверки
  полноты и verification.
- Имитация прогресса по таймеру: отклонено — не отражает состояние сервисов.
- Разрешить исключение blocked-компонентов: отклонено — обход D-024/D-026.

**Последствия.**

- CLI получает `--exclude` и `progress|`-строки; preview JSON содержит `excludedDesignators`,
  fingerprints, inventory/ownership и расширенные geometry/SOLIDWORKS поля.
- Исключение сохраняет текущий occurrence и не удаляет его из PCB/Assembly; последствия пропуска
  видны в ChangeSet и Operation Log.
- Реальный AD/CAD smoke остаётся отдельным operator-gated шагом; автоматические тесты используют
  fake board/backend и helper-level проверки плана.

---

## D-030 — Simplified exchange screen and immutable snapshot revisions

**Статус:** Accepted (code contract; CAD runtime activation остаётся operator-gated).

**Контекст.** D-028/D-029 дали технически полную панель: шесть вкладок, компонентный браузер,
ChangeSet, execution stages. Инженеру нужен простой инструмент передачи платы: две кнопки,
текущая ревизия слепка, комментарий и история. Технические детали не должны быть главным экраном.

**Решение.**

1. Главный экран панели — одна страница с двумя действиями `Import Altium → SOLIDWORKS` и
   `Import SOLIDWORKS → Altium`; ниже — текущая ревизия слепка, поле комментария к следующему
   слепку и компактная история ревизий. Вкладки Components/Changes/Geometry/Execution/Assembly
   убираются из панели; команды меню `Bridge: *` остаются для расширенных сценариев.
2. Слепок платы — неизменяемая ревизия в side-car хранилище
   `%LOCALAPPDATA%\EcadMcadBridge\SnapshotHistory\<boardKey>\revision-NNNN.json` (override:
   `ECAD_MCAD_BRIDGE_SNAPSHOT_ROOT`). Ревизия фиксирует Snapshot ID, номер, время, имена проекта и
   PCB, SHA-256 документа, fingerprint содержимого, количество компонентов, количество компонентов
   с геометрией, статус подготовки, комментарий, Package ID и статус экспорта. Абсолютные пути
   пользователя в ревизии не пишутся.
3. Запись атомарна: временный файл + `File.Move` без перезаписи; существующий файл ревизии никогда
   не изменяется, поэтому история не может быть перезаписана. Номер ревизии вычисляется по
   текущей истории, коллизия номера приводит к повторной попытке, а не к перезаписи.
4. Fingerprint содержимого — SHA-256 канонического snapshot JSON без полей
   `source.exportedAtUtc`/`source.toolVersion`. Поэтому повторный экспорт неизменной платы даёт
   тот же fingerprint: новая ревизия не создаётся, возвращается существующая. Изменение платы
   меняет fingerprint и создаёт следующую ревизию.
5. Прямой импорт выполняет существующий pipeline: чтение PCB → экспорт Exchange Package →
   ревизия → preview → подтверждение с количеством добавляемых/обновляемых/неизменных/заблокированных
   компонентов → apply существующим сервисом (включая Save/Reopen verification). Ревизия
   записывается только после подтверждения оператора; отмена не оставляет слепка.
6. Обратный импорт — только анализ: активная Assembly, состав, сопоставление с доказанными
   ECAD Component ID и baseline side-car, обнаружение отличий (part replacement, placement change,
   removed, extra, identity conflicts). Запись в PCB не выполняется; экран явно сообщает
   ограничения D-024/D-026. Кнопка не изображает успешный импорт.
7. Один-click импорт при пустом выделении в PCB экспортирует все Top-компоненты
   (`includeAllComponentsWhenSelectionEmpty`). Top-only gate, проверка body projection и
   Bottom-запрет остаются без изменений: fallback расширяет набор кандидатов, но не ослабляет
   политику. Явное выделение по-прежнему сужает пакет.
8. Бизнес-логика остаётся в сервисах: UI получает данные через `IBridgeBoardSource`,
   `IBridgeUiBackend`, `IBridgeSnapshotHistory`, `IBridgeSnapshotPackageSource`; второго
   synchronization engine нет.

**Альтернативы.**

- Оставить вкладки и добавить третью «простую» — отклонено: два параллельных UI-сценария.
- Хранить историю внутри Exchange Package — отклонено: пакет CAD-нейтрален (D-005/D-016), а
  комментарии и номера ревизий — локальное runtime-состояние.
- Перезаписывать единственный snapshot-файл — отклонено: теряется история.
- Сравнивать только SHA-256 `.PcbDoc` — отклонено: Altium перезаписывает файл при сохранении,
  поэтому неизменная плата давала бы новый fingerprint.
- Реализовать SOLIDWORKS → PCB запись — отклонено: нет доказанного identity/coordinate контракта
  (D-024, D-026).

**Последствия.**

- D-028/D-029 остаются в силе для командного surface и сервисов; меняется главный экран и
  добавляется side-car история.
- Автоматические тесты покрывают store, fingerprint, presenter exchange flow и CLI-порядок
  аргументов; реальный CAD apply остаётся operator-gated.

---

## D-031 — Bootstrap Bridge-владения для первой пустой сборки SOLIDWORKS

**Статус:** Accepted (operator-authorized для BRIDGE-000092; CAD runtime подтверждается отдельно).

**Контекст.** D-026/D-027 определяют side-car владения и in-place repeat sync, но не описывают
первую инициализацию: `--sync-preview`/`--sync-apply` и диагностика fail closed без
`<assembly>.bridge-sync.json`. BRIDGE-000091 stop-conditionally дошёл до `EMB-PREVIEW-007` и показал,
что новая сборка не может быть импортирована без отдельного безопасного шага. Создание state
«вручную» или ослабление проверок ownership дало бы ложное доказательство владения.

**Решение.**

1. Разрешается bootstrap только для **новой пустой** `.SLDASM`, созданной Bridge из шаблона SOLIDWORKS
   в отдельном каталоге. Существующие сборки, любые уже открытые документы и сборки с хотя бы одним
   component остаются вне контракта и блокируются до мутации CAD.
2. Bootstrap проверяет SOLIDWORKS, базис открытых документов, отсутствие целевого файла и side-car,
   создаёт assembly из шаблона, проверяет нулевой component count до сохранения, сохраняет файл,
   закрывает и повторно открывает его, снова доказывает нулевой component count, закрывает только
   созданные Bridge документы и только затем записывает side-car.
3. Side-car содержит одну `Verified`-запись с пустым `After`, `ResultStatus=bootstrapped-empty-assembly`,
   `ConfirmedSyncId`, равный этой записи, `ActiveSyncId=null` и `ConfirmedPackageId=null`. Это
   подтверждённый факт пустой сборки, а не подтверждённый импорт пакета. Имя сборки в state
   сверяется с точным именем созданного файла.
4. После записи state повторно читается и прогоняется существующий `BridgeSyncDiagnosticsService`
   с фактическим пустым inventory. Успех означается только при `RepeatSyncAllowed`, подтверждённом
   actual inventory, отсутствии blocker/uncertainty и точном совпадении всех полей baseline.
5. Первый импорт после bootstrap обязан идти через существующий `--sync-preview` → `--sync-apply`;
   bootstrap не импортирует package, не меняет planner, preview, apply, reconcile и D-024/D-026
   проверки. Production Bottom/Native/External, Add-in host и обратная запись в PCB не активируются.

**Альтернативы.**

- Писать side-car для существующей сборки без доказательства пустоты: отклонено — можно присвоить
  Bridge-владение пользовательским occurrence.
- Вызвать `--placed-assembly` с пустым набором: отклонено — текущий контракт запрещает пустой
  placement (`SW-PLC-ASM-001`) и не является bootstrap.
- Обойти `EMB-PREVIEW-007` в preview/apply: отклонено — это снятие fail-closed проверки владения.

**Последствия.**

- Добавлен отдельный CLI-режим bootstrap и сервис только для новой пустой сборки; side-car остаётся
  локальным файлом рядом с `.SLDASM` и не попадает в Git/Exchange Package.
- Новые SDK-вызовы не вводятся: используются уже подтверждённые `NewDocument`, `ActivateDoc3`,
  `SaveAs3`, `OpenDoc6`, `GetComponents` и существующие guard/tracker/store.
- Реальный импорт в созданную сборку, Save/Reopen и повторный NoOp остаются отдельнымиruntime-
  проверками BRIDGE-000092; автоматические тесты покрывают только fail-closed границы bootstrap.

---

## D-032 — Native procedural STEP bodies нормализуются в Generic/Embedded

**Статус:** Accepted (`BRIDGE-000093`; runtime export подтверждён).

**Контекст.** BRIDGE-000091/000092 показали, что Altium помечает procedural-модели
(`Extruded`, `Cylinder`, `Sphere`) как `native`, а SOLIDWORKS placement принимает только
`Generic` (`SW-PLC-008`). Экспорт при этом уже создавал реальный STEP через
`IPCB_ComponentBody.SaveModelToFile`. Проблема была в metadata/representation, а не в
отсутствии геометрии. Простое переименование `native` в `generic` запрещено: это было бы
ложное доказательство преобразования.

**Решение.**

1. Для каждого тела с `representation=native` перед экспортом вызывается
   `IPCB_Model.I_ReplicateToGeneric()`. Успехом считается только модель, которая после
   преобразования имеет `GetState_ModelType()==Generic`, `GetEmbed()==true` и
   `GetDataSize()>0`; при необходимости embed выставляется на **копии** модели.
2. STEP экспортируется из преобразованной модели через `IPCB_Model.ExportToStep`, файл
   проверяется как непустой. Только после этого body entry получает
   `Generic`/`Embedded`, `sdk-export`, `step-ap214` и `placed-body-effective`.
3. Если преобразование или экспорт не удались, body entry остаётся без asset и с исходной
   классификацией; пакет остаётся fail-closed. Заглушки и подмена metadata запрещены.
4. Исходная `.PcbDoc` не изменяется: преобразуется только временная копия модели. Identity,
   `BodyOrdinal`, `sdkOrigin`, `sdkState`, `modelRotationDegRaw`, `bodyProjection`,
   `standoffHeight` и `overallHeight` берутся из исходного тела без изменений.
5. Многотельные компоненты остаются одним компонентом: каждое тело экспортируется отдельно,
   ordinal и общая структура сохраняются (например, `R48` — 3 тела, `J13` — 2 тела).
6. D-024/D-026 не расширяются: Native/External placement по-прежнему не активируется;
   normalization приводит тела к уже разрешённому Generic/Embedded pipeline.

**Последствия.**

- В текущем пакете BRIDGE-000091 преобразованы 8 native-тел; все 371 тело стали
  `generic/embedded`, `unsupported=0`.
- `IsFullInventory` не ослаблен: `supported=371`, `requests=371`.
- Новый SDK-вызов `I_ReplicateToGeneric` подлежит записи в `SDK_API_LEDGER.md` с runtime-
  доказательством.

---

## D-033 — Apply импортирует отсутствующие native SLDPRT до assembly sync

**Статус:** Accepted (`BRIDGE-000093`).

**Контекст.** После успешного preview полного пакета apply выполнял geometry preparation, но
не создавал native `.SLDPRT`, которые ожидает assembly sync. Первый реальный apply падал на
`SW-SYNC-123` / `Native SLDPRT is missing`. Дополнительно сохранённый preview JSON не
восстанавливал `IncrementalDecisions`, STEP-парсер не принимал `AUTOMOTIVE_DESIGN_CC2`, а
fingerprint источника считался по декодированному/перекодированному тексту и мог не совпадать
с raw SHA файла.

**Решение.**

1. После preflight и geometry preparation, но до `SolidWorksAssemblySyncService.Sync`, для
   каждого используемого placement-запроса с отсутствующим `NativePartPath` выполняется
   импорт соответствующего STEP через существующий `SolidWorksImportService` на выбранном
   подплане. Импорт считается успешным только при отсутствии error-диагностик, успешном
   Save/Reopen каждого asset и полном mapping всех body references.
2. Существующие native parts не перезаписываются; repeat/NoOp оставляет их sync-пути.
   Частичная вставка в assembly не начинается, если импорт или mapping неполны.
3. Если сохранённый preview JSON не содержит `IncrementalDecisions`, apply использует
   decisions из заново рассчитанного и уже сверенного current preview; stale/identity/full-
   inventory проверки не ослабляются.
4. `StepStructuralParser` принимает `AUTOMOTIVE_DESIGN_CC2`; source fingerprint считается по
   raw bytes файла, а не по UTF-8 тексту после декодирования/нормализации.
5. Native/External placement, reverse sync и production Bottom по-прежнему вне scope.

**Последствия.**

- Реальный apply теперь включает импорт/обновление Part, вставку компонентов, Save/Reopen и
  повторный NoOp.
- Новые native parts остаются в выделенном runtime-каталоге и не попадают в Git.
- Добавлены тесты на AP214 CC2 и raw-byte fingerprint с BOM/CRLF.
- **Известное ограничение BRIDGE-000093:** полный пакет 371/105 на стенде импортирует Part,
  но существующий `SolidWorksAssemblySyncService` preload-ит все native parts одновременно и
  SOLIDWORKS завершается с `COMException 0x800706BA` после ~67 открытых документов. Для
  завершения нужна пакетная/lazy загрузка Part без удержания всех документов; это отдельное
  изменение sync.

---

## D-034 — Bounded Part loading для Assembly Sync и блокер durable occurrence names

**Статус:** Proposed (`BRIDGE-000094`; реализация проверена частично, критерий Passed не выполнен).

**Контекст.** BRIDGE-000093 подтвердил, что preload всех 105 native Parts приводит к
`0x800706BA` после ~67 открытых документов. BRIDGE-000094 реализует bounded-план: уникальные
Part группируются по `DefaultMaxOpenParts=8`, внутри группы открываются, добавляются все
occurrences, затем Assembly сохраняется, документы закрываются и Assembly повторно открывается
для следующей группы. Runtime подтвердил прохождение всех 371 occurrence и сохранение Assembly
без RPC-падения, но финальная Save/Reopen verification выявила, что deterministic names
`BRIDGE-<hash>` не сохраняются.

**Решение (частично реализовано).**

1. `SolidWorksPartGroupPlanner` группирует только `Add`/`ReplaceGeometry`; один Part не
   повторяется в разных группах; порядок детерминирован по первому появлению и исходному
   индексу decision.
2. `SolidWorksAssemblySyncService` последовательно загружает одну группу, вставляет её
   occurrences, проверяет имя/Part/transform/наличие solid body, сохраняет Assembly,
   освобождает документы через `SolidWorksDocumentTracker` и повторно открывает Assembly.
   После reopen он снова регистрирует открытые component-документы как Bridge-owned.
3. При RPC/COM unavailable дальнейшие COM-вызовы останавливаются; cleanup через потерянное
   соединение не выполняется. Ошибки закрытия/открытия/insertion диагностируются явно.
4. `IsFullInventory`, D-024/D-026, identity, BodyOrdinal, stale-preview и Bottom-политика не
   изменяются.

**Блокер.** В SOLIDWORKS 2026 SP3.2 не подтверждено durable сохранение occurrence name:

- `Component2.Name2` setter без `swExtRefUpdateCompNames=false` и selection игнорируется;
- с этими условиями фактическое имя получает суффикс `-1`, что не совпадает с контрактным
  `BRIDGE-<hash>`;
- `Feature.Name` обновляет `Component2.Name2` в памяти, но после `Save3`/reopen имя
  возвращается к имени native Part.

Поэтому после реального импорта 371 occurrence Assembly сохраняется с именами native Part,
а не с `BRIDGE-<hash>`; side-car contract не может быть подтверждён.

**Нужно решение.** Отдельный ADR/API research: либо найти документированный durable rename
API, либо пересмотреть occurrence identity contract (например, хранить identity в
подтверждаемом attribute/configuration, не в имени) до production. Ослаблять проверку имён,
использовать filename как identity или подменять side-car запрещено.

**Последствия.** Bounded loading устраняет RPC-предел, но `Passed` остаётся false до решения
naming contract. Runtime-сборка после проверки восстановлена в подтверждённое пустое состояние;
пользовательские документы и настройки не затрагивались.

---

## D-035 — Persistent occurrence identity через SOLIDWORKS component ID

**Статус:** Proposed (`BRIDGE-000095`; PoC подтверждён, production integration не выполняется).

**Контекст.** D-034/BRIDGE-000094 установил, что `Component2.Name2` и `Feature.Name` не
переживают Save/Reopen. Нужен durable идентификатор конкретного occurrence, независимый от имени
Part, имени occurrence, порядка вставки и filename.

**Решение (PoC-контракт).**

1. Durable ключ — `IComponent2.GetID()`: официальный ID компонента, уникальный в контексте
   Assembly, сохраняемый между сессиями и не меняющийся при переименовании. Для top-level
   component он восстанавливается через `IAssemblyDoc.GetComponentByID(int)`.
2. Side-car хранит отображение:
   `SolidWorksComponentId -> BridgeOccurrenceId, BridgeComponentId, BodyOrdinal, BridgeSyncId,
   PartFileName`. `BridgeOccurrenceId` — стабильная Bridge-идентичность конкретного экземпляра;
   `SolidWorksComponentId` — durable ключ для поиска в документе.
3. Уникальность `SolidWorksComponentId` и `BridgeOccurrenceId` проверяется при загрузке;
   дубликаты, неизвестные ID, отсутствующие ID и несовпадение версии схемы блокируются.
4. Rebuild и Save/Close/Open не меняют component ID. Replace сохраняет ID и Bridge identity,
   меняя только `PartFileName`. Delete/reinsert создаёт новый component ID: старый ID считается
   missing, новый — unknown; ложное совпадение запрещено.
5. `GetPersistReference3`/`GetObjectByPersistReference3` также прошли PoC, но component ID
   выбран как минимальный и читаемый ключ. `IAttributeDef.CreateInstance5` на `ICOMPONENT2`
   остаётся документированной альтернативой для хранения данных в самом документе.
6. Имя occurrence остаётся диагностическим/читаемым, но **не является identity**. Production
   side-car schema и существующие Assembly в рамках BRIDGE-000095 не мигрируются.

**Runtime PoC (SOLIDWORKS 2026 SP3.2).**

- Fixture: два occurrence Part A + один occurrence Part B; component IDs 27, 28, 29;
  два occurrence одного Part различимы.
- Save/Close/Open: IDs 27/28/29 сохранились; `GetComponentByID` вернул тот же component.
- Rebuild: IDs не изменились.
- Replace Part A → Part B: ID 27 сохранился, изменился только Part path.
- Delete occurrence 28 + reinsert: новый ID 30; старый 28 отсутствует, новый 30 присутствует.
- `GetPersistReference3` round-trip вернул те же component IDs.

**Реализация (BRIDGE-000096, integration в production-контур).**

- Side-car `1.1.0` получил опциональный блок `identitySchemaVersion` (`1.0.0`) и `identities`;
  загрузка отклоняет side-car с дубликатами, пустыми полями или неизвестной версией identity-схемы.
- Planner, bounded apply и diagnostics читают фактический состав через `GetID`; имя occurrence
  заменяется на `BridgeOccurrenceId` из mapping, поэтому Save/Close/Reopen больше не ломает
  повторный импорт (D-034 blocker снят на уровне данных).
- Mapping сохраняется атомарно вместе с состоянием; проверка группы и финальная проверка после
  reopen сравнивают component ID; `Replace` ищет occurrence через `GetComponentByID`.
- Preview и diagnostics блокируют missing/unknown/duplicate component ID (`EMB-DIAG-013`).
- Legacy side-car без `identities` читается, но apply для уже существующих occurrence
  блокируется `SW-SYNC-149`: identity нельзя доказать без миграции.
- Статус остаётся `Proposed`: production activation, миграция существующих side-car и включение
  для пользовательских сборок — решение Оператора.
- Решение Оператора (2026-12-01): имеющиеся runtime-evidence (mapping 371/371, reconciliation
  после reopen, чистый NoOp preview) приняты как достаточные; повторный полный runtime-прогон
  сейчас не запускается, статус остаётся `Proposed`.

**Последствия.** Это кандидат на новый identity contract; нужен отдельный production ADR,
migration старых side-car и интеграция в planner/apply. D-024/D-026, `IsFullInventory`,
BodyOrdinal, geometry tolerance, Bottom policy и stale-preview не меняются; filename/checksum
identity не используются.

---

## D-036 — Installation contract и CLI discovery

**Статус:** Accepted (`BRIDGE-000102`, 2026-12-02).

**Контекст.** Установленный Add-in BRIDGE-000091 не находил CLI: `ResolveExecutable`
искал `tools/...` относительно каталога Add-in, то есть зависел от структуры Git-репозитория.
BRIDGE-000101 зафиксировал `blocked` на UI-сценарии.

**Решение.**

1. Add-in и CLI поставляются одним deployment artifact с versioned manifest
   `manifests/bridge-installation.json`; manifest содержит `schemaVersion`, версии Add-in/CLI,
   минимальную совместимую версию CLI, относительный путь CLI, диапазон Altium, installationId
   и fingerprint.
2. Discovery идёт строго по precedence: явный `CliPath` в настройках → `ECAD_MCAD_BRIDGE_CLI`
   → manifest → `<installation root>/Tools/...`. Явный, но неверный источник не заменяется
   fallback молча.
3. Installation root ищется только по предкам каталога загруженного Add-in (фиксированный
   manifest path); current working directory и случайный поиск по диску запрещены.
4. CLI проверяется на абсолютный путь, ожидаемое имя, запуск `--version` и совместимость
   версии. Ошибки классифицируются: missing, invalid configuration, incompatible,
   invalid manifest.
5. Панель показывает Add-in, CLI, SOLIDWORKS и Bridge readiness независимо; отсутствие CLI
   не выдаётся за отсутствие SOLIDWORKS.
6. Пользовательский `ui-settings.json` сохраняется атомарно и не перезаписывается обновлением
   Add-in; явный CLI path можно задать в панели без перезапуска Altium.

**Последствия.** Production discovery не зависит от Git layout. Установка/обновление требует
копировать `Extensions`, `Tools` и `manifests` согласованно; замена DLL в работающем Altium
по-прежнему требует перезапуска. D-024/D-026/D-035, `IsFullInventory` и identity contract
не меняются.

---

## D-037 — Один финальный Save/Reopen и освобождение Part-документов по группам

**Статус:** Proposed (`BRIDGE-000106`, 2026-12-02; runtime-подтверждение на контролируемых
fixture обязательно до Accepted).

**Контекст.** BRIDGE-000094/000096 выполняли `Save3` + закрытие всех документов + `OpenDoc6`
после каждой группы из 8 unique Parts. На реальной плате это 105 Parts / 14 групп: 14 полных
сохранений и 14 повторных открытий сборки с перечитыванием всех ранее вставленных occurrences.
Стоимость росла квадратично по числу groups, а каждая промежуточная запись увеличивала риск
повреждения assembly и не добавляла доказательств identity: component ID читаются до save и
после финального reopen проверяются теми же значениями (D-035/C-124).

**Решение.**

1. `SolidWorksAssemblySyncService` вставляет occurrences группами по `DefaultMaxOpenParts` (8),
   но не сохраняет Assembly между группами. После вставки и проверки группы закрываются только
   её native Part-документы (`ISldWorks.CloseDoc`); Assembly остаётся открытой.
2. После всех групп выполняется ровно один `Save3`, затем один `CloseDoc` + `OpenDoc6` и
   существующая строгая проверка `SW-SYNC-142` по component ID, part filename, transform, board
   и fixed flag. Любое расхождение — fail-closed `verification_failed`; side-car не коммитится.
3. `Rebuild` явно не вызывается: единственный `Save3` фиксирует вставленное состояние.
   Если поведение SOLIDWORKS потребует rebuild, он добавляется отдельным решением, а не молча.
4. Результат sync/apply содержит `SolidWorksSyncMetrics`/`BridgeSyncApplyMetrics`: phase timings
   (open, part load, insertion, save, verify, preparation, import, sync, total) и счётчики
   (unique STEP/Part, occurrences, part reuse, STEP imports, cache restores, Part open/close,
   saves, reopens, rebuilds); CLI дополнительно снимает peak working set процесса SOLIDWORKS.
5. Bounded loading и освобождение Parts сохраняются как защита от RPC/памяти; повторное открытие
   Part выполняется только при вставке occurrences этого Part.

**Последствия.** Apply делает O(groups) открытий Parts и O(1) сохранений Assembly вместо
O(groups) полных save/reopen. Identity, `IsFullInventory`, D-024/D-026/D-035 и side-car схема
не меняются. Остаётся риск: SOLIDWORKS должен сохранять и переоткрывать occurrences, чьи Part-
документы закрыты (lightweight); это проверяется fail-closed verification и runtime-fixture.

---

## D-038 — Пакетная вставка occurrences через `AddComponents3`

**Статус:** Proposed (`BRIDGE-000107`, 2026-12-02; runtime 10 и 371 occurrence выполнены,
`Verified`; Accepted — за оператором).

**Контекст.** BRIDGE-000106 измерила 634 с на insertion: 371 × `AddComponent5` плюс
371 × `SetTransformAndSolve3`. Каждый occurrence давал два solve/rebuild сборки, поэтому
стоимость росла с размером сборки. Документированный `IAssemblyDoc.AddComponents3` принимает
массив имён, массив `count × 16` transforms и имена coordinate systems.

**Решение.**

1. Production-путь для `Add` использует `AddComponents3`: один вызов на unique native Part,
   `Names` содержит путь Part столько раз, сколько occurrences этого Part в группе,
   `Transforms` — 16 doubles на occurrence в порядке `MathTransform.ArrayData` (S-018),
   `CoordinateSystemNames` — пустые строки.
2. `GetID()` читается сразу после пакетной вставки; identity остаётся SOLIDWORKS component ID
   (D-035), sidecar mapping не меняется.
3. Результат вызова проверяется: массив той же длины, каждый элемент — `Component2`; иначе
   fail-closed `SW-SYNC-153`, Assembly не сохраняется.
4. Последовательный `AddComponent5` + `SetTransformAndSolve3` сохраняется как diagnostic-вариант
   (`--insertion-strategy sequential`) и покрыт unit-тестами; default — batched.
5. Rename occurrence остаётся (это не identity); на 371 он стоит ~97 с и является следующим
   узким местом после пакетной вставки.
6. Один финальный Save/Reopen, bounded Part groups и `SW-SYNC-142` (D-037) не меняются.

**Последствия.** На 371 occurrence: 371 add + 371 transform заменены на 105 пакетных вызовов;
чистая вставка с трансформациями 206 с → 38.4 с (5.4x), полный InsertionMs 299.7 с → 140.6 с
в одной сессии (2.13x), против BRIDGE-000106 633.8 с → 140.6 с (4.5x). Identity 371/371,
повторный Apply — NoOp без изменения SHA. Риск: пакетный вызов не делает per-occurrence solve;
корректность подтверждается только финальным Save/Reopen verification, поэтому проверки не
ослабляются.

---

## D-039 — Identity-only naming и implicit загрузка Parts при пакетной вставке

**Статус:** Proposed (`BRIDGE-000108`, 2026-12-03; runtime 10 и 371 occurrence `Verified`).

**Контекст.** BRIDGE-000107 измерила на 371 occurrence: Rename occurrences 97–135 с,
загрузка 105 unique Parts 186–209 с, COM-вставка 38–45 с, полный Apply 441 с. Переименование
не переживает Save/Reopen (V-27) и не является identity; явное `OpenDoc6` + `ActivateDoc3`
на каждую группу дублирует загрузку, которую всё равно выполняет `AddComponents3`.

**Решение.**

1. Production Apply не переименовывает occurrences (`IdentityOnly`): `Feature.Name`/`Name2`
   не записываются, live-имя остаётся именем native Part. Identity — только `GetID()`/side-car
   (D-035); проверка `Name2` в `VerifyAppliedGroup` не выполняется. Diagnostic-вариант
   `--occurrence-names rename` сохранён для сравнения.
2. Parts не открываются заранее (`Implicit`): `AddComponents3` загружает их сам. Проверка
   существования native-файла остаётся (filesystem, без COM). Bounded-группы и `CloseDoc`
   после группы сохранены; один ownership-snapshot (`GetDocuments`) берётся после всех групп,
   чтобы cleanup закрыл именно Bridge-owned Parts. `--part-load preload` сохранён как baseline.
3. `AddComponents3` вызывается один раз на bounded-группу (до 8 unique Parts), а не на каждый
   Part: 14 вызовов на 371 occurrence вместо 105 (уточнение D-038).
4. Solid-body проверка выполняется один раз на unique Part за Apply (геометрия принадлежит
   Part, не occurrence): 105 проверок вместо 371. Для новых/изменённых артефактов импорт
   по-прежнему валидирует геометрию; cache hit опирается на integrity/provenance (SHA шагов и
   native Part, bodyCount).
5. Geometry cache может хранить несколько entries для одного artifact+fingerprint с разными
   `bodyCount` (разные пакеты используют один Part с разным числом body references). Store
   заменяет только entry с тем же `bodyCount`; lookup по-прежнему требует точного совпадения.
   Схема manifest не менялась.
6. Один финальный Save/Reopen, fail-closed `SW-SYNC-142/153/154` и проверки identity не
   ослаблены.

**Последствия.** На 371 occurrence: Rename 0 (было 97–135 с), Part loading 0 explicit
(было 186–209 с; загрузка вошла в batch: 46.6 с), пакетных вызовов 14, body checks 105,
полный Apply 441 → **148.7 с** (лучший прогон), NoOp 50.2 с без изменения SHA. Остаточные
узкие места: `AddComponents3` с implicit загрузкой (46.6 с), identity 14.8 с, финальный
Reopen/verify 39.0 с, Save 14.1 с, preparation 8.3 с. Цель 120 с не достигнута; снижение
требует изменения bounded-стратегии или отключения обязательного reopen verification.

---

## D-040 — Reopen verification: один проход и переиспользование Component2

**Статус:** Proposed (`BRIDGE-000109`, 2026-12-03; runtime 10 и 371 occurrence `Verified`).

**Контекст.** BRIDGE-000108 финальная проверка занимала 39 с в отчёте, но её состав не был
измерен. В чистой сессии тот же workload дал 77.2 с: повторное перечисление components для
tracking (20.9 с), повторное чтение `Name2`/`IsSuppressed`/`IsFixed` (16.3 с), повторный `GetID`
после `GetComponentByID` (4.3 с), reopen 27.1 с.

**Решение.**

1. Один проход `ReadComponents` после reopen собирает snapshots, полные пути и карту
   `componentId → Component2`. Tracking владения использует уже прочитанные пути
   (`TrackOpenDocuments`), без второго `GetComponents` и повторных `GetPathName`.
2. `GetComponentByID` вызывается для всех 371 identity (контракт D-035 сохранён). Доказательство
   соответствия — совпадение COM-указателя resolved-компонента с enumerated-компонентом
   (`Marshal.GetIUnknownForObject`), без дополнительного `GetID` round-trip.
3. `verificationOnly`-чтение не запрашивает `Name2` при известной identity, не читает
   `IsSuppressed`, а `IsFixed` читает только для board occurrence. Полный режим для planner/
   preview/change-set не меняется.
4. `swOpenDocOptions_LoadLightweight` для Assembly проверен на 371: `Verified`, но медленнее
   (60.9 с против 46.6 с; ReadComponents 20.0 с против 6.3 с) — production остаётся `Default`;
   режим доступен как `--assembly-open lightweight` для диагностики.
5. Финальная верификация инструментирована отдельными таймерами и счётчиками COM:
   close-before, open, track, read, id-lookup, state, close-after; `GetDocuments` считается
   через `SolidWorksDocumentTracker.SnapshotReads`.

**Последствия.** Verification 77.2 → 46.6 с (лучший прогон), 56.4 с в финальном warm-прогоне;
COM: `GetID` 742 → 371, `GetComponents` 2 → 1, `PathReads` 742 → 371, `GetComponentByID` 371
сохранены. Open 23.7–29.9 с и закрытие 102 документов (218 `GetDocuments`) — остаточные
узкие места; цель 20 с недостижима без отказа от обязательного reopen или изменения cleanup.
Fail-closed проверки не ослаблены.

---

## Исполнение BRIDGE-000001 (без изменения архитектуры)

- Reference assemblies для Altium Add-in берутся из установленного AD26 через `AltiumSdkDir`;
  API-контракт SDK 4.0.1 остаётся источником сигнатур. D-002/D-007/D-013/D-014 не менялись.
- Для одной диагностической команды используется хост-диалог `DXP.Utils.ShowInfo/ShowWarning`.
- Создана минимальная WinForms-панель `ECAD-MCAD Bridge` только для запуска сервера при загрузке AD;
  это не копия UI-панелей InteractiveBom (D-017). Выбор UI-стека для полноценных панелей остаётся
  открытым (O-003).
- Имя расширения, PLID и точка вставки в PCB Tools зафиксированы в `.ins`/`.rcs`; это конфигурация
  установки, а не изменение архитектуры.

Доказательства и результаты smoke-теста — в `.agent/SDK_API_LEDGER.md` (C-66…C-72, V-02/V-03/V-04)
и в отчёте `BRIDGE-000001`.

## Открытые решения

| ID | Вопрос | Связано | Что нужно |
|---|---|---|---|
| O-001 | ~~Совместимость AD26 с `net10.0-windows`~~ | C-65, D-002 | Закрыт: подтверждено оператором |
| O-002 | ~~Reference assemblies: kit 4.0.1 vs runtime AD26~~ | V-02, BRIDGE-000001 | Закрыт в рамках задачи: сборка используется из `$(AltiumSdkDir)` установленного AD26; ADR не требуется, границы компонентов не меняются |
| O-003 | UI-стек Add-in: WPF или WinForms | V-15, C-72, D-028 | **Закрыт:** WinForms dockable panel и presentation layer (D-028); ручной smoke в AD остаётся operator-gated |
| O-004 | Стратегия 3D/геометрии для MCAD | V-06 | Отдельное ТЗ MCAD-фазы |
| O-005 | SOLIDWORKS interop и загрузка Add-in | V-14 | Отдельное ТЗ MCAD-фазы |
| O-006 | Автоматизация установки расширения | V-11 | Исследование и ADR |
| O-007 | Стабильность ID | V-07, D-010 | Эксперимент |
| O-008 | Вложения runtime-пакета | D-005, D-016 | Определить формат вложений вне Git |
| O-009 | Target Framework SOLIDWORKS Add-in | D-004, D-014 | Отдельное ТЗ/ADR MCAD-фазы |
| O-010 | ~~Per-footprint calibration для production Bottom~~ | D-023, D-024, BRIDGE-000021/022 | Закрыт: контракт принят D-024; активация production требует evidence gate из D-024 §5 |

## Процесс изменения решения

1. Предложение оформляется как новый ADR или изменение существующего в PR.
2. Указываются контекст, альтернативы, последствия и влияние на существующие документы.
3. Решение принимает Оператор; статус меняется на `Accepted`.
4. Заменённое решение получает `Superseded` и ссылку на новое.
5. Затронутые документы (`ARCHITECTURE.md`, `DEVELOPMENT_RULES.md`, `SDK_API_LEDGER.md`) обновляются
   в том же PR.
6. Исполнитель не может самостоятельно принять архитектурное решение, только предложить.

---

## D-041 — Calibration record 1.1.0 for runtime-derived Bottom evidence

**Статус:** Accepted (research only; production activation deferred).

**Контекст.** BRIDGE-000112 подтвердил на `Dev_board.PcbDoc` (AD 26.12.2.9), что
подтверждённый SDK не отдаёт стабильный library-level `footprintSourceUniqueId`
или `bodyUniqueId` для исследованных PcbLib/3D body. При этом доступны
`SourceFootprintLibrary`, `PackageSpecificHash` и точный SHA-256 STEP asset.
`IPCB_Model.GetOrigin()` для представителей CAP/RES/SOD даёт локальный offset,
который после нормализации даёт `e≈0`; `GetState()` содержит фиксированный
`Rx=90°`, а нормализованный `Rz` равен 0. D-024 §1/§3 требует `bodyUniqueId` и
нулевой model state, поэтому записи 1.0.0 не могут честно описать эти данные.

**Решение.**

1. Вводится версия записи `schemaVersion = "1.1.0"`. Она сохраняет все поля и
   математический контракт D-024 1.0.0 и добавляет только:
   - `footprintIdentityKind` (`sdk-footprint-unique-id` |
     `pcblib-package-specific-hash`);
   - `bodyIdentityKind` (`sdk-body-unique-id` | `step-asset-sha256`);
   - `modelStateRxDeg`, `modelStateRyDeg`, `modelStateRzDeg`, `modelStateDzMm`;
   - `normalizedModelStateRzDeg`.
2. Для PcbLib-backed footprint `footprintSourceUniqueId` — это
   `PackageSpecificHash` из размещённого компонента, а `libraryDocumentSha256` —
   SHA-256 точного `.PcbLib`. Для body без SDK ID `bodyUniqueId` равен
   `stepAssetSha256`; это точная геометрия, а не designator/имя/ordinal/path.
3. `calibrationId` считается по каноническому JSON всех полей 1.1.0 в
   фиксированном порядке; 1.0.0-записи остаются отдельной legacy-схемой, текущий
   research-валидатор принимает только 1.1.0 и не делает downgrade. Writer
   каталога остаётся 1.1.0; catalog 1.2.0 по-прежнему не реализуется.
4. Валидатор 1.1.0 требует: точный ключ, SHA библиотеки и STEP, согласованные
   IU/mm, `bottomBoard=(bottomLocal.X, -bottomLocal.Y)`, `Generic`, `Embedded`,
   `SdkExport`, `step-ap214`, `PlacedBodyEffective`, `normalizedRz=0`,
   provenance и `residualMm ≤ 0.001`. Любое нарушение — fail-closed.
5. Production placement не активируется: `SW-PLC-006`/`SW-PLC-007`,
   `SolidWorksPlacementRequestBuilder`, D-024 acceptance state и
   `BuildBottom` не меняются. Записи 1.1.0 — evidence, не разрешение.

**Следствия.**

- CAP 0402_1005, RES 0402_1005 и SOD323 имеют runtime-валидированные записи
  (`e≈0`, `Rx=90°`, `Rz=0` после нормализации, residual 0).
- WDFN-8(2x2) остаётся `blocked`: на плате нет Top-представителя того же
  footprint/asset, поэтому `d_top`/`e` не измерены; кроме того, нормализованный
  `Rz=90°` — compound state, запрещённый D-024.
- D-024 §5 (production activation) не выполнена: нет 3+ записей для 2+
  footprint/body с независимой landmark-проверкой на полном STEP, нет
  production acceptance. Catalog 1.2.0 и API ledger не меняются.
- Будущая production-задача должна решить, как обрабатывать фиксированный
  `Rx=90°` и отсутствие SDK body ID; текущий builder обязан и далее отклонять
  Bottom.

---

## D-042 — Fresh import and reconstruction of J1/J2/L2/T2 native subassemblies

**Статус:** Accepted (operator instruction, BRIDGE-000145/000146).

**Контекст.** Полная 119 Assembly ссылалась на пять native subassembly
(`J1`, `J2`, `L2`, `T1`, `T2`), чьи nested `.SLDASM` лежали в
`Temp\swx13464\IC~~`. Эти документы были утеряны безвозвратно: их не было
ни в Temp, ни в Recycle Bin, ни в backup-каталогах. `T1` уже пересоздан в
BRIDGE-000136; для `J1/J2/L2/T2` точный перенос стал невозможен.

**Решение.** Оператор разрешил новый импорт из подтверждённого Exchange
Package `ce9bf18d-c9ad-46a8-9a22-2f024623fdf6`.

1. BRIDGE-000145 выполнил свежий импорт; для `J1/J2/L2/T2` взята
   импортированная `flat-*.SLDPRT` (1 solid body).
2. Native-контейнеры пересобраны с identity-трансформом: `J1/J2` — два
   уровня, `L2/T2` — три, что совпадает с `nestedChildren` BRIDGE-000119.
3. Проверено: body count, локальный bbox и placed bbox после
   `appliedTransform` 119; residual ≤ 5×10⁻⁷ мм. Все зависимости
   указывают в `BridgeCache`, Temp-ссылок нет.
4. Пересобранные assets **не byte-identical** утраченным 119-документам.
   Их provenance записан в BRIDGE-000145 manifest как `migrated_rebuilt`.
5. BRIDGE-000146 использует эти persistent assets; повторная
   реконструкция геометрии не выполняется.

**Следствия.**

- Для аудита `J1/J2/L2/T2` использовать SHA/provenance BRIDGE-000145, а не
  SHA 119: исходные nested-документы утрачены.
- `representationKind`, `nestedChildren`, body count и placed bbox
  сохранены; identity contract (`BridgeOccurrenceId`/`BridgeComponentId`)
  не менялся.
- Исходные PcbDoc, BRIDGE-119/136/139/144 acceptance artifacts не
  изменяются.
- Полная сборка BRIDGE-000146 остаётся заблокированной не из-за этого
  решения, а из-за production Sync cleanup и RPC-инцидента; см. отчёт
  BRIDGE-000146.

---

## D-043 — Geometryless components are first-class ECAD occurrences

**Статус:** Accepted (policy only, BRIDGE-000148; production placement unchanged).

**Контекст.** `C3`, `C4`, `C5` не имеют 3D-тела. В BRIDGE-000119/000146 они
присутствуют как logical occurrences; BRIDGE-000147 классифицировал их
`Unknown`, потому что seating surface для них не применима. Это не потеря
identity и не повод создавать тело.

**Решение.**

1. `Geometryless` — полноценная ECAD occurrence: сохраняются
   `ComponentId`, `Designator`, footprint, координаты, ориентация, сторона
   PCB и `BridgeOccurrenceId`.
2. Компонент остаётся в Component Browser и ECAD inventory.
3. `representationKind = Geometryless`, `geometryStatus = GeometryAbsent`;
   синтетическое тело, bbox или фиктивный STEP/SLDPRT не создаются.
4. Sync/placement не пытается бесконечно создавать отсутствующую
   геометрию; occurrence сохраняется, body creation пропускается.
5. Если в старом документе есть empty-part placeholder, он считается
   только логическим контейнером, не физическим телом и не geometry
   evidence.
6. Валидация/тесты: Core manifest отклоняет body count и bbox для
   Geometryless; отдельный тест подтверждает сохранение identity и
   `GeometryAbsent`.

**Следствия.** `C3/C4/C5` остаются в 131 identity, не получают
физического тела и не блокируют inventory. BRIDGE-000147 `Unknown` для
них заменяется явным `Geometryless` в BRIDGE-000148.

---

## D-044 — Universal Altium-derived seating placement (migration plan)

**Статус:** Proposed (planning only, BRIDGE-000149; production placement unchanged).

**Контекст.** Текущий Top placement выводит Z как
`boardTop + |StandoffHeight| + ModelState.Dz` плюс локальная геометрия
модели. Это воспроизводит Altium для 130 компонентов, но не является
seating contract: посадочная поверхность не измеряется, физический зазор
0.0254 мм у семи компонентов не выражен явно, Bottom использует
`RotX(180)` и calibration, Geometryless не является первоклассным
статусом. BRIDGE-000147/000148 зафиксировали seating-статусы, но не
механизм миграции.

**Решение (план; активация отдельными PR).**

1. Вводится `ComponentSeatingExtractor`, который получает посадочную
   геометрию из фактически размещённой модели Altium и не использует
   bbox-min или `StandoffHeight` как высоту.
2. Вводится `UniversalSeatingPlacementTransformBuilder`, который решает
   Z из посадочной плоскости и объявленного физического зазора:
   Top `t_z = surfaceTop + gap - (R·p_seat).z`, Bottom
   `t_z = surfaceBottom - gap - (R·p_seat).z`; X/Y и ориентация берутся
   из Altium.
3. Top и Bottom используют один математический контракт; различаются
   только входные transforms и сторона, а не набор эвристик.
4. `gapMm` и provenance — первоклассные поля. Зазор не округляется до
   нуля и не компенсируется; расхождение — диагностика.
5. Seating и geometry availability — независимые оси; Geometryless
   следует D-043.
6. Fail-closed per component: `Unknown`/`Blocked` останавливают только
   этот компонент; Preview и Sync используют одну функцию решения.
7. Миграция поэтапная: A shadow extraction, B shadow validation,
   C controlled Top activation, D Bottom отдельным решением,
   E legacy removal.
8. `ReplaceReference` не используется; при необходимости — новая
   Assembly и `AddComponents3`.

**Следствия.** BRIDGE-000149 не меняет production placement, формулу,
representation plan, `operator-placement-final.json`, Assembly, sidecar,
PcbDoc и не активирует Bottom. План и контракты фиксируются в
`.agent/calibrations/BRIDGE-000149/`. Открытые вопросы (фактический
Bottom transform, Z модели, точность STEP-граней, ownership cleanup)
перечислены в `open-questions.json` и блокируют соответствующие будущие
PR, а не этот plan PR.