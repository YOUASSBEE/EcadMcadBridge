---
id: BRIDGE-000171
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-05T05:00:00+03:00
updated: 2026-12-05T05:00:00+03:00
base: agent/BRIDGE-000168-standoffheight-placement
branch: agent/BRIDGE-000171-initial-import
commit: c7e4a2f
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/129
related: [BRIDGE-000168, BRIDGE-000169]
---

# BRIDGE-000171 — Initial Import Implementation

## 1. Итог

Реализованы production-компоненты Initial Import:

- **NativePcbBuilder** — native editable PCB из `BoardSnapshot`;
- **InitialAssemblyService** — native PCB + 130 component path + GetID + sidecar/history;
- **CLI `--initial-import`** — полный backend-путь;
- **unit tests** для fail-closed native PCB validation.

**Не реализовано:** initial path в Panel Import (UI). Это остаётся единственным незакрытым пунктом vertical slice; runtime E2E не запускался.

## 2. NativePcbBuilder

`src/EcadMcadBridge.SolidWorks/Importing/NativePcbBuilder.cs`

- outline: `BoardSnapshot.Outline` Outer contour (line segments; arc fail-closed);
- cutouts: `ContourRole.Hole` contours;
- pad holes: `snapshot.Pads[].Hole` (15 THT holes), diameter/slot;
- thickness: `BoardSnapshot.Properties.Thickness`;
- color: package board STEP `COLOUR_RGB` (передаётся из InitialAssemblyService);
- features: `PCB_Outline_Extrude`, editable sketch/extrude;
- verification after Save/Reopen: 1 body, bbox, thickness, ≥15 cylinder faces, feature name, color.

Нет hardcoded 70×50, координат, отверстий или цвета.

## 3. InitialAssemblyService

`src/EcadMcadBridge.SolidWorks/Assemblies/InitialAssemblyService.cs`

1. Build native PCB.
2. Import component assets (`SolidWorksImportService`, board asset excluded).
3. Create assembly with native PCB fixed board + all placement requests via `SolidWorksPlacedAssemblyService`.
4. Reopen and read live `Component2.GetID()` for every occurrence.
5. Build sidecar entities/board/identities.
6. Create Verified initial history entry and `ConfirmedSyncId`/`ConfirmedPackageId`.
7. Write sidecar.

Placement uses the request transforms from `SolidWorksPlacementRequestBuilder` (BRIDGE-000168 contract). No ReplaceReference. Bottom not activated.

## 4. CLI

`--initial-import <assembly> --package <package> --output <dir>`:

- validates target has no sidecar;
- builds import/placement plans;
- runs InitialAssemblyService;
- writes `smoke-result.json` and console progress `initial-progress|...`.

No separate schema changes: package already contains `pads[].hole`.

## 4.1 Import UI initial path

- `IBridgeUiBackend.InitialImportAsync` + `ProcessBridgeUiBackend` calls `--initial-import`.
- `BridgeOutputParser.ParseInitialImport` parses result.
- Presenter `ImportCoreAsync`:
  - resolves target from active assembly/settings/default `Acceptance\BRIDGE-000171\Dev_board_initial.SLDASM`;
  - if sidecar missing, active assembly absent and file absent → `RunInitialImportAsync`;
  - if existing file without sidecar → fail-closed, never overwrite user assembly;
  - if sidecar exists → existing Preview/Apply path unchanged;
  - `RunExclusiveAsync` prevents concurrent double creation; `RunInitialImportAsync` re-checks file/sidecar before creation.
- Progress/stages/correlation ID/errors flow through the existing import status fields.


## 5. Tests / build

- `NativePcbBuilderTests`: missing thickness/outline/holes fail before CAD.
- `dotnet build EcadMcadBridge.sln -c Release`: **0 warnings / 0 errors**.
- `dotnet test -c Release`: **1162 passed** (Core 371, SolidWorks 459, Altium 332), 0 failed.

## 6. Что проверено только offline

- NativePcbBuilder validation paths (fake ISldWorks, invalid snapshots).
- InitialAssemblyService/CLI compile and path construction; no runtime CAD.
- Placement audit 130 from BRIDGE-000168.

## 7. Не реализовано

- **Panel Import initial path**: кнопка Import всё ещё вызывает preview/apply и требует существующую Assembly/sidecar. Нужно добавить `InitialImportAsync` в UI backend и ветку в presenter.
- Runtime E2E не запускался (запрещено без согласованного плана).
- NativePcbBuilder/InitialAssemblyService не проверены в реальном SOLIDWORKS.

## 8. План runtime E2E (после UI wiring)

1. Release build.
2. Установить Add-in+CLI после штатного закрытия Altium.
3. Открыть Dev_board.PcbDoc; нажать Import при отсутствии sidecar.
4. Проверить native PCB: outline/thickness/15 holes/4 cutouts/color.
5. Проверить 130 Top occurrences, GetID/sidecar/history.
6. Save → Close/Reopen → Repeat Import → NoOp.
7. Остановиться при любом расхождении.

## 9. PR

- HEAD: `c4cd9d2d02d7b652af0d44e133137425c0c1a06c`.
- PR: заполняется после создания.

## 11. Offline UI verification (BRIDGE-000171 continuation)

Added presenter tests:
- no active assembly + no target + no sidecar → InitialImportAsync once, PreviewAsync zero;
- existing target without sidecar → fail-closed, InitialImportAsync zero;
- valid sidecar → preview path, InitialImportAsync zero;
- existing busy test → second click does not start a second import;
- initial package export asserts board.ExportCalls == 1;
- parser test for initial-import JSON.

Install kit SHA-256:
- EcadMcadBridge.dll: B27F9616AEF9A361A2FB2B3A2672B07844469B210F9735656C1ED39209FBAA53
- EcadMcadBridge.Core.dll: C8337ED391154E8DFFBBCAD9B60303A5B42B2457FCDBA95E55DFE17158B9F82E
- EcadMcadBridge.SolidWorks.Smoke.exe: 0C13CA59E07A1EAA118BE92063C75B9AB1EDE8CAC68FE872FDD45FD206EE1F29
- EcadMcadBridge.SolidWorks.Smoke.dll: 548E31EC4DD68570D718B96FFE0AC98CFCD6C6F89DB5D4D98E2EE397E6C45E25
- EcadMcadBridge.SolidWorks.dll: 97AC2FE6EE3B0D04A208BAF96F05F1D3A429865BE25862040CD0509F4E466F75

Build: 0 warnings / 0 errors. Tests: 1166 passed (Core 371, SolidWorks 459, Altium 336).
HEAD: 094a351. Runtime E2E not run.
