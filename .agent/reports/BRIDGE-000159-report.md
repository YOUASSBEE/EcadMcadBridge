---
id: BRIDGE-000159
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-05T00:05:00+03:00
updated: 2026-12-05T00:05:00+03:00
base: agent/BRIDGE-000158-top-level-preview-inventory
branch: agent/BRIDGE-000159-runtime-preflight
commit: 12c1775
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/119
related: [BRIDGE-000158, BRIDGE-000157]
---

# BRIDGE-000159 — Runtime Deployment and Preflight

## 1. Итог

**Status: `blocked` на стадии `preview-not-noop`.** Развёртывание CLI
выполнено, top-level inventory fix подтверждён в runtime: `EMB-PREVIEW-006`
отсутствует, установленный CLI читает 131 top-level occurrence, 21 nested,
дубликатов нет. Ownership history и все 131 top-level ID подтверждены.

Однако preview **не является no-op** и `canApply=False`:

- 106 × `ReplaceGeometry`;
- 18 × `MarkStale`;
- 6 × `Conflict` (P1–P5, T1);
- 6 blockers `EMB-PREVIEW-009`.

Import / Apply / Save-Reopen / Repeat Import **не запускались**. Сборка,
sidecar и ownership history не изменены (SHA до и после preview совпадают).
Merge не выполнялся.

## 2. Развёртывание

Сборка выполнена из точного HEAD `5793b7dca7ea9589e1045b251efe9f7d28792145`:

`dotnet build EcadMcadBridge.sln -c Release -t:Rebuild` — 0 warnings, 0 errors.

Проверка IL пересобранного `EcadMcadBridge.SolidWorks.dll`:

- тип `BridgeInventoryDiagnostics` присутствует;
- `ReadComponents`: `ldc.i4.1 + callvirt IAssemblyDoc.GetComponents` на
  `IL_0076` — top-level inventory;
- `ldc.i4.0 + callvirt IAssemblyDoc.GetComponents` на `IL_00E6` — только
  диагностический nested count.

### Установленные файлы до замены

| Файл | SHA-256 до | Last write |
|---|---|---|
| `EcadMcadBridge.Core.dll` | `4B6ECAA1…A9F899` | 03.12 01:20 |
| `EcadMcadBridge.SolidWorks.dll` | `0AAE2CE1…C556E6` | 03.12 01:41 |
| `EcadMcadBridge.SolidWorks.Smoke.dll` | `2687A1B7…FC07B` | 03.12 01:20 |
| `EcadMcadBridge.SolidWorks.Smoke.exe` | `DC4C22C7…CBF8D` | 03.12 01:20 |

### После замены (совпадает со собранными артефактами)

| Файл | SHA-256 после = собранный |
|---|---|
| `EcadMcadBridge.Core.dll` | `54B9B890BAD3B785592C110C1AF9DCD5FF1B2CF4EB12FFDC1EA5347F3AAA7766` |
| `EcadMcadBridge.SolidWorks.dll` | `11CE57ABBD7830C0AB733D98189B98337CB8640439D7339F5CF05504DC0DA4F2` |
| `EcadMcadBridge.SolidWorks.Smoke.dll` | `E9859A4C7E7ABDACF7C18143F9530EDC0A55A7C9C4B2A33391220F64371E90EF` |
| `EcadMcadBridge.SolidWorks.Smoke.exe` | `AFF5B46297C0F3CB5D9FFB70CC1754EF8117E70A8CCDFAFCCDF2E31F37A838CD` |

`deps.json`, `runtimeconfig.json` и обе SolidWorks.Interop DLL не менялись
(SHA совпадают). Резервная копия исходных файлов:
`C:\Users\Anton\Desktop\BRIDGE-000159\installed-before`.

Файлы были свободны (write-lock test), CLI-процесс не работал; процессы
Altium (PID 16060) и SOLIDWORKS (PID 3924) не завершались.

## 3. Preflight BRIDGE-000146

| Параметр | Значение |
|---|---|
| Active document | `BRIDGE-000146-Dev-board.SLDASM` — подтверждён |
| Assembly path | `…\Acceptance\BRIDGE-000146\BRIDGE-000146-Dev-board.SLDASM` |
| Assembly SHA-256 | `89A803474E90BD7A74ADE18AEC2C0731A9A0376768C21563016DFE661470D407` |
| Sidecar | найден, `assemblyFileName` совпадает |
| Sidecar SHA-256 | `67E40B7DB3717F58EBDCD91C740B0EF722F158D6BCDD7303B897AE2D6D495E10` |
| `confirmedSyncId` | `933044d2-af3b-4ee9-8898-ee8d34e66009` |
| History entry | найдена, 2 записи |
| Identities / entities | 131 / 130 |
| Top-level occurrences | **131** |
| All components | 152 |
| Nested occurrences | **21** |
| Checked component IDs | **131** |
| Duplicate top-level IDs | **[]** |
| Ownership | все 131 top-level ID сопоставлены identities; 0 missing, 0 unknown; board ID 27 подтверждён |

## 4. Preview

Команда: `EcadMcadBridge.SolidWorks.Smoke.exe --sync-preview <assembly>
--package <package> --output <dir>`. Read-only; использует уже открытую
146-ю сборку (`SW-DOC-165`) и не закрывает её.

Проверены оба пакета: текущий `ee1b86bf-beea-4137-a6a8-1f37e7eb8355` и
подтверждённый `ce9bf18d-c9ad-46a8-9a22-2f024623fdf6`. Результат одинаков.

| Поле | Значение |
|---|---|
| `inventoryDiagnostics` | top=131, nested=21, checked=131, duplicates=[] |
| `inventoryVerified` | `true` (`verified`) |
| `EMB-PREVIEW-006` | **отсутствует** |
| `canApply` | **false** |
| Summary | preserve 0, replaceGeometry **106**, add 0, markStale **18**, conflict **6**, unresolved 0 |
| Blockers | 6 × `EMB-PREVIEW-009`: package placement differs from the saved bridge-owned placement |

### Почему preview не no-op

1. **106 × ReplaceGeometry** — 146-я сборка ссылается на part-файлы с
   model-hash именами (`2f763ca4…sldprt`), а текущий пакет запрашивает
   asset-hash имена (`19929178…SLDPRT`). Planner считает native part file
   name версией геометрии, поэтому все 106 top-side компонентов планируются
   на замену reference.
2. **18 × MarkStale** — в placement plan входят только 112 top-side
   компонентов; 18 bottom-side (`C34–C37`, `D9`, `R43–R53`, `U11`, `U12`)
   вне текущего Bottom scope (D-022/D-024), поэтому planner видит их как
   отсутствующие в пакете.
3. **6 × Conflict (P1–P5, T1)** — placement в пакете отличается от
   сохранённого; history 146-й содержит
   `resultStatus=operator-contact-placement-correction`, то есть сборка была
   скорректирована после подтверждённого пакета. Repeat import не применяет
   новую matrix.

Это не `EMB-PREVIEW-006` и не дефект top-level fix; это несоответствие
самой 146-й сборки текущему пакету/пайплайну.

## 5. Доказательство отсутствия изменений

| Проверка | До | После |
|---|---|---|
| Assembly SHA-256 | `89A80347…10D407` | `89A80347…10D407` |
| Sidecar SHA-256 | `67E40B7D…D495E10` | `67E40B7D…D495E10` |
| Altium PID | 16060 | 16060 |
| SOLIDWORKS PID | 3924 | 3924 |

Assembly и sidecar не изменены. Документы не закрывались, процессы не
завершались, Import/Apply/Save/Repeat не выполнялись.

## 6. Решение и следующий шаг

По условию задачи при новом несоответствии нужно остановиться. Import не
запускаю. Варианты (нужно решение оператора):

1. **Рекомендуется:** собрать новую Bridge-owned сборку из текущего пакета
   текущим pipeline (D-026) с asset-hash именами part-файлов и подтвердить
   её baseline; затем повторить preflight. Это устранит 106 ReplaceGeometry
   и 6 placement conflicts.
2. Если 146-я должна остаться целевой — нужна отдельная задача на миграцию
   её part references и/или на приведение placement к подтверждённому
   пакету; в рамках preflight этого не делать.
3. Bottom-компоненты (18) требуют решения по D-022/D-024; без него они
   всегда будут MarkStale при top-only placement plan.

## 7. Проверки

| Проверка | Результат |
|---|---|
| Build HEAD `5793b7d` Release Rebuild | 0 warnings, 0 errors |
| IL: `GetComponents(true)` | подтверждено |
| Installed CLI SHA = built SHA | 4/4 файла |
| Active doc = 146 | подтверждено |
| Sidecar + confirmedSyncId + history | подтверждено |
| Top-level IDs unique | 131, duplicates `[]` |
| Ownership всех top-level | 131/131 |
| Preview | read-only, `EMB-PREVIEW-006` нет, `canApply=false` |
| Assembly/sidecar mutation | нет |

## 8. Commit и PR

- Preflight HEAD: `12c1775cf9f5fdd9710a2767cd28e033e4b7c010`.
- PR #119: https://github.com/YOUASSBEE/EcadMcadBridge/pull/119
- База PR: `agent/BRIDGE-000158-top-level-preview-inventory` (stacked).
