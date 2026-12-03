# Bridge deployment and CLI discovery

The Add-in and the Bridge CLI are one product. A deployment artifact contains both, plus a
versioned installation manifest, so the Add-in never depends on the Git repository or the
current working directory.

## Layout

```text
EcadMcadBridge/
    Extensions/
        EcadMcadBridge/
            EcadMcadBridge.dll
            EcadMcadBridge.Core.dll
            EcadMcadBridge.deps.json
            EcadMcadBridge.ins
            EcadMcadBridge.rcs
    Tools/
        EcadMcadBridge.SolidWorks.Smoke/
            EcadMcadBridge.SolidWorks.Smoke.exe
            ... runtime dependencies
    manifests/
        bridge-installation.json
    INSTALL.md
```

`BridgeInstallationLayout` finds the root by walking only the ancestors of the loaded Add-in
(maximum four levels) looking for `manifests/bridge-installation.json`. It never uses
`Environment.CurrentDirectory` and never scans a disk. The layout above uses a shared root;
placing `Tools` and `manifests` inside `Extensions/EcadMcadBridge` is equally valid and is the
recommended way to keep the installed files together.

## CLI discovery precedence

1. `BridgeUiSettings.CliPath` (absolute path explicitly set in the panel).
2. `ECAD_MCAD_BRIDGE_CLI` environment variable.
3. `manifests/bridge-installation.json` → `cliRelativePath`.
4. `<installation root>/Tools/EcadMcadBridge.SolidWorks.Smoke/EcadMcadBridge.SolidWorks.Smoke.exe`.

An explicit settings or environment path is an override: if it is relative, missing, has the
wrong executable name, cannot be started, or has an incompatible version, discovery fails with
that source and **does not** silently fall back. Only an absent override continues to the next
source.

The resolver checks the absolute path, the fixed executable name, a bounded `--version` probe
(exit code 0 and a `productVersion=` line), and version compatibility. It never searches for
arbitrary executables.

## Manifest schema

```json
{
  "schemaVersion": 1,
  "productVersion": "0.4.1",
  "addinVersion": "0.4.1",
  "cliVersion": "0.4.1",
  "cliRelativePath": "Tools/EcadMcadBridge.SolidWorks.Smoke/EcadMcadBridge.SolidWorks.Smoke.exe",
  "minimumSupportedCliVersion": "0.4.1",
  "supportedAltiumVersionRange": "26.0-26.99",
  "installationId": "guid",
  "manifestFingerprint": "lowercase sha256 hex"
}
```

- `schemaVersion` must be `1`; an unknown major schema is rejected.
- All fields are required; `installationId` must be a GUID.
- `cliRelativePath` must be relative and must not contain `..`.
- `cliVersion` must be at least `minimumSupportedCliVersion`.
- `addinVersion` must match the loaded Add-in version.
- The probed CLI version must equal `cliVersion`.
- `manifestFingerprint` is SHA-256 over the newline-separated canonical fields:
  `schemaVersion`, `productVersion`, `addinVersion`, `cliVersion`, normalized
  `cliRelativePath`, `minimumSupportedCliVersion`, `supportedAltiumVersionRange`,
  lower-case `installationId` (no trailing newline).
- `supportedAltiumVersionRange` is declared for diagnostics; this release targets Altium 26
  and does not add an undocumented Altium version API.
- The manifest contains no secrets or personal data.

## Build the artifact

```powershell
dotnet build EcadMcadBridge.sln -c Release
powershell -NoProfile -ExecutionPolicy Bypass `
    -File tools/deploy/Build-BridgeDeployment.ps1 `
    -OutputRoot C:\temp\EcadMcadBridge-deployment -Force -Verify
```

The output is local and is not committed. It contains the Add-in, CLI, runtime dependencies,
manifest, `INSTALL.md`, and an installation id. `-Verify` runs the CLI `--version` probe.

## Install and update

Follow the generated `INSTALL.md`. In summary:

- Install `Extensions/EcadMcadBridge`, `Tools` and `manifests` as a set.
- Do not touch `%LOCALAPPDATA%\EcadMcadBridge\ui-settings.json`; user overrides and the
  assembly/comment history are preserved across updates.
- Replacing the Add-in requires Altium to be restarted; the panel never replaces loaded DLLs.
- Uninstall removes only the managed installation directories. The settings file is kept
  unless the operator removes it separately.

## Settings

The panel shows Add-in, CLI, SOLIDWORKS and overall Bridge status independently. The CLI row
has `Browse...`, `Validate` and `Clear`; the resolved version and source are shown in the
runtime row. Clearing the override re-enables environment/manifest/installation-root
discovery without restarting Altium.
