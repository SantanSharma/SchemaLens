# SchemaLens

A schema compare cockpit for SQL Server and Azure SQL Database. SchemaLens gives database developers a clean three-pane review experience for `.dacpac`, live database, and SSDT-project drift, with a normalized domain model, golden-fixture testing, and both a standalone web cockpit and a Visual Studio extension.

## Status

Phases 0–6 complete: engine + risk classifier + risk warning codes + minimal API with session-backed artifact downloads + cockpit (list/diff/graph + filters + downloads) + CLI with artifact flags. **58/58 .NET tests green.** Phase 0.6 VSIX shell and live-database endpoint are deferred (need the VS2022 SDK workload / a running SQL Server, respectively).

## Solution layout

| Path                        | Purpose                                                                                                                 |
| --------------------------- | ----------------------------------------------------------------------------------------------------------------------- |
| `src/SchemaCompare.Core`    | Compare engine wrapper over DacFx 170.x, normalized domain model, risk classifier, artifact writers.                    |
| `src/SchemaCompare.Api`     | ASP.NET Core minimal API. Local-only HTTP surface on `127.0.0.1:<port>` with per-session bearer token.                  |
| `src/SchemaCompare.Cli`     | `dotnet tool` global CLI (`schemalens compare`, `schemalens engine`).                                                   |
| `src/SchemaCompare.Vsix`    | (Deferred) Visual Studio 2022 extension (AsyncPackage + ToolWindow + WebView2) hosting the web cockpit.                 |
| `tests/SchemaCompare.Tests` | xUnit harness — golden fixtures, normalizer tests, API integration tests (WebApplicationFactory), CLI in-process tests. |
| `tests/fixtures`            | `.dacpac` pairs plus expected normalized JSON.                                                                          |
| `web`                       | Vite + React + TypeScript cockpit (Monaco + React Flow).                                                                |
| `docs`                      | Architecture notes, decisions, runbooks.                                                                                |

## Prerequisites

- **.NET 8 SDK 8.0.319 or later 8.0.x** (pinned via `global.json` with `rollForward: latestFeature`). Check with `dotnet --list-sdks`. Install from <https://dot.net/download> if missing.
- **Node.js 20+ and npm 10+**. Check with `node --version` and `npm --version`.
- **PowerShell 5.1+** (Windows) or PowerShell 7+ (cross-platform). All command examples below use PowerShell syntax.
- _Optional, only for the deferred `SchemaCompare.Vsix`:_ Visual Studio 2022 17.8+ with the **Visual Studio extension development** workload.
- _Optional, only for live-database compare or producing your own `.dacpac` fixtures:_ [`sqlpackage`](https://learn.microsoft.com/sql/tools/sqlpackage/sqlpackage-download) on PATH.

## Quickstart — fresh clone to a running cockpit

```pwsh
# 1. Clone
git clone <repo-url> SchemaLens
cd SchemaLens

# 2. Restore + build + test the .NET side (one-shot)
dotnet restore
dotnet build -c Debug
dotnet test  -c Debug      # expect: Passed 58, Failed 0

# 3. Install cockpit deps + verify it builds
cd web
npm install
npm run build              # produces dist/ — sanity check only
cd ..
```

That leaves you with a green test run and a clean web build. Move to **Run the cockpit end-to-end** below to actually use it.

> **Heads up — Vite + localhost on Windows.** Vite's dev server binds to the IPv6 loopback (`::1`) and resolves `localhost` to it. Always open the cockpit at **`http://localhost:5173`**, _not_ `http://127.0.0.1:5173` — the IPv4 address will refuse connection. The API, by contrast, binds to the IPv4 loopback `127.0.0.1` and must be reached at that exact address.

## Run the cockpit end-to-end

1. **Start the API** (terminal A). Pin a port so the cockpit URL stays stable.

   ```pwsh
   cd e:\code_with_santan\SchemaLens
   $env:SCHEMALENS_PORT = '5101'
   dotnet run --project src/SchemaCompare.Api -c Debug
   ```

   The first two stdout lines you care about are:

   ```text
   SCHEMALENS_URL=http://127.0.0.1:5101
   SCHEMALENS_TOKEN=<base64url, 43 chars>
   ```

   Copy the token. It is regenerated on every API start and is the only credential the cockpit needs.

2. **Start the cockpit** (terminal B).

   ```pwsh
   cd e:\code_with_santan\SchemaLens\web
   npm run dev
   ```

   Vite serves the cockpit at **`http://localhost:5173`**. CORS is allow-listed for that origin. If Vite reports `Port 5173 is in use, trying another one...`, a previous run is still alive — kill it before continuing (otherwise CORS will reject your requests):

   ```pwsh
   Get-NetTCPConnection -LocalPort 5173 -State Listen |
     Select-Object -ExpandProperty OwningProcess -Unique |
     ForEach-Object { Stop-Process -Id $_ -Force }
   ```

3. **Connect**. In the browser:
   - Paste `http://127.0.0.1:5101` into `Base URL`.
   - Paste the `SCHEMALENS_TOKEN` value into `Bearer token`.
   - Click **Verify & Continue**. The API's `/api/engine` endpoint confirms identity and the token is saved in `sessionStorage` (cleared when the tab closes).

4. **Compare two dacpacs**.
   - Pick a _source_ `.dacpac` (baseline).
   - Pick a _target_ `.dacpac` (candidate).
   - Click **Run Compare**. The cockpit POSTs both files to `/api/compare/upload` as multipart form data.

5. **Review**.
   - **Changes** pane (left): risk-colored list. Click a row.
   - **Diff** pane (middle, default): side-by-side Monaco diff of source vs target T-SQL.
   - **Graph** pane (middle, toggle in header): React Flow blast-radius view — nodes colored by risk, grouped by object type, click any node to jump to it.
   - **Details** pane (right): action, object type, risk, summary, notes.
   - Footer shows totals and per-risk-tier counts.

## Use the CLI (headless / CI)

The CLI talks straight to DacFx — no API required.

```pwsh
# Identity
dotnet run --project src/SchemaCompare.Cli -- engine

# Diff two dacpacs as JSON to stdout
dotnet run --project src/SchemaCompare.Cli -- compare `
  --source baseline.dacpac --target candidate.dacpac

# Markdown report to a file
dotnet run --project src/SchemaCompare.Cli -- compare `
  -s baseline.dacpac -t candidate.dacpac `
  --format markdown --out report.md

# CI gate: exit 2 if any High or Critical risk is included
dotnet run --project src/SchemaCompare.Cli -- compare `
  -s baseline.dacpac -t candidate.dacpac --fail-on high

# 'destructive' is an alias for 'high' that reads naturally in CI configs
dotnet run --project src/SchemaCompare.Cli -- compare `
  -s baseline.dacpac -t candidate.dacpac --fail-on destructive

# Emit all three artifact files in one run (coexist with --format/--out)
dotnet run --project src/SchemaCompare.Cli -- compare `
  -s baseline.dacpac -t candidate.dacpac `
  --out-html report.html `
  --out-script deploy.sql `
  --out-json result.json
```

Exit codes: **0** success; **1** argument/IO error; **2** changes met or exceeded `--fail-on` threshold.

To install as a global tool:

```pwsh
dotnet pack src/SchemaCompare.Cli -c Release -o ./nupkg
dotnet tool install --global --add-source ./nupkg schemalens
schemalens compare -s baseline.dacpac -t candidate.dacpac --format markdown
```

## API surface

All `/api/*` routes except `/api/health` require `Authorization: Bearer <SCHEMALENS_TOKEN>`.

| Method | Path                             | Body                                     | Returns                                                |
| ------ | -------------------------------- | ---------------------------------------- | ------------------------------------------------------ |
| GET    | `/api/health`                    | —                                        | `{ status, engine, ... }`                              |
| GET    | `/api/engine`                    | —                                        | `EngineInfo`                                           |
| POST   | `/api/compare/dacpacs`           | `{ sourcePath, targetPath }`             | `CompareResultEnvelope` (`{ sessionId, ..., result }`) |
| POST   | `/api/compare/upload`            | multipart with parts `source` + `target` | `CompareResultEnvelope`                                |
| GET    | `/api/sessions/{id}`             | —                                        | `CompareResultEnvelope`                                |
| POST   | `/api/sessions/{id}/report`      | —                                        | `text/html` (self-contained report)                    |
| POST   | `/api/sessions/{id}/script`      | —                                        | `text/plain` (T-SQL deploy script)                     |
| POST   | `/api/sessions/{id}/json`        | —                                        | `application/json` (canonical `CompareResult`)         |
| POST   | `/api/sessions/{id}/diagnostics` | —                                        | `application/zip` (redacted bundle)                    |

The session store is in-memory and bounded (FIFO eviction at 50 entries) — matches spec §10 "ephemeral by default." Restarting the API drops all sessions.

JSON is camelCase with string enums (`"add"`, `"drop"`, `"alter"`, `"low"`, `"high"`, …).

## Downloading artifacts from the cockpit

Once a compare completes, four buttons appear in the header:

| Button      | What you get                                                                                                                                          |
| ----------- | ----------------------------------------------------------------------------------------------------------------------------------------------------- |
| Report      | Self-contained HTML compare report (summary, endpoints, changes, warnings). Open in any browser.                                                      |
| Script      | T-SQL deploy script generated by DacFx (target updated to match source).                                                                              |
| JSON        | Canonical `CompareResult` JSON — same shape as the API and the CLI `--out` payload.                                                                   |
| Diagnostics | ZIP bundle with `result.json`, `engine-info.json`, `summary.txt`, `options.json`. All text run through the connection-string redactor before zipping. |

All four are served by `/api/sessions/{id}/*` against the session id stored in the cockpit's envelope state. No data is persisted on the server beyond the in-memory session entry.

## Risk warning codes

Every `Warning` returned by the engine carries a stable code consumers can filter or document against. Codes live on both top-level `CompareResult.warnings` and per-`ChangeItem.warnings`.

| Code                   | Meaning                                                                           | Severity |
| ---------------------- | --------------------------------------------------------------------------------- | -------- |
| `DROP_TABLE`           | A table is being dropped — all rows are deleted.                                  | Error    |
| `DROP_OBJECT`          | A non-table object is being dropped — dependents may break.                       | Warning  |
| `COLUMN_NARROWING`     | A `(N)VARCHAR`/`(N)CHAR`/numeric column is being shrunk — existing data may fail. | Warning  |
| `COLUMN_TYPE_CHANGE`   | A column's SQL type changed — conversion may fail or silently truncate.           | Warning  |
| `NULLABLE_TO_NOT_NULL` | A column went from `NULL` to `NOT NULL` — existing NULL rows will violate.        | Warning  |
| `COLLATION_CHANGE`     | A column's collation changed — sort order / case sensitivity may change.          | Info     |

More codes (`DROP_COLUMN`, `INDEX_REBUILD`, `PERMISSION_CHANGE`, `VIEW_REFRESH_CHAIN`, `SECURITY_POLICY_CHANGE`, `TABLE_DATA_MOTION`) are reserved for follow-up work as the engine learns to detect each case.

## Security model (SEC-01..06)

- The bearer token is generated at API start via `RandomNumberGenerator` (32 bytes, base64url), printed to stdout exactly once, and **never** written to the logger or any HTTP response.
- Constant-time comparison via `CryptographicOperations.FixedTimeEquals`.
- Kestrel binds to loopback only (`127.0.0.1`). The token has no value off-host.
- Cockpit stores the token in `sessionStorage` (per-tab, cleared on close), not `localStorage`.
- CORS is pinned to the Vite dev origins (`http://localhost:5173`, `http://127.0.0.1:5173`).

## Troubleshooting

| Symptom                                                         | Fix                                                                                                                          |
| --------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------- |
| Cockpit `Verify & Continue` fails with `401`                    | Token mismatch — copy the latest `SCHEMALENS_TOKEN` from the API terminal again.                                             |
| `Verify & Continue` fails with `Failed to fetch`                | The API isn't running, or `SCHEMALENS_URL` differs from what you typed. Check terminal A.                                    |
| `npm run build` complains about missing types                   | `cd web && npm install` first.                                                                                               |
| `dotnet build` fails with `IDE0009`                             | A formatter stripped `this.` prefixes from instance-field accesses. `.editorconfig` requires them; restore and rebuild.      |
| Cockpit shows zero changes for clearly-different dacpacs        | The dacpacs were built from different `Name` model headers but identical SQL. Use the same model name on both sides.         |
| Browser can't reach the cockpit at `http://127.0.0.1:5173`      | Vite binds IPv6 only on Windows. Use `http://localhost:5173` instead.                                                        |
| Filter chips don't filter / risk colors all gray                | Stale cockpit bundle from before the camelCase normalizer landed. Hard-refresh the browser (Ctrl+F5) or rerun `npm run dev`. |
| `npm run dev` says `Port 5173 is in use, trying another one...` | An orphaned Vite is squatting on 5173. Kill it with the PowerShell snippet under step 2 of "Run the cockpit end-to-end."     |
| `dotnet test` fails because `SchemaLens.Core.dll` is locked     | The dev API is still running and holding the DLL. Stop it: `Get-Process SchemaLens.Api \| Stop-Process -Force`.              |

## License

TBD.
