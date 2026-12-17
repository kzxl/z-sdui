# z-sdui — Server-Driven UI for WinForms/Web ERP

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

Feasibility research and a refined proof of concept (PoC) for a **Server-Driven UI (SDUI)** architecture targeting legacy and modern ERP clients.

The PoC renders a single JSON UI Definition (`mds.materials.list`) with two independent renderers:

- **Web Renderer** — vanilla JavaScript in `sdui-poc/src/SduiPoC.Server/wwwroot/`.
- **Desktop Renderer** — WinForms targeting **.NET Framework 4.6.2 / C# 6** (uses standard WinForms controls instead of DevExpress because DevExpress assemblies are not available in the build environment).

The ASP.NET Core `net10.0` server acts as a BFF and UI management runtime: it negotiates versions based on client capabilities, manages `draft/published/active/rollback/revoke` lifecycle, serves ETag/304 caching, runs a paged in-memory store of 40,000 rows, provides lookup and CRUD actions, demo permissions, optimistic concurrency, and a **publish gate** that prevents DTO/API contract drift. No C#, JavaScript, SQL, or expression code sent by the server is executed on the client.

## Documentation

- 14-section research report (Vietnamese): [`bao-cao-sdui-erp.md`](bao-cao-sdui-erp.md)
- Architecture refinement, lifecycle decisions, verification results, and limitations (Vietnamese): [`docs/tinh-chinh-demo.md`](docs/tinh-chinh-demo.md)
- JSON Schema 2020-12: [`schemas/ui-definition.schema.json`](schemas/ui-definition.schema.json)
- Sample definitions: [`samples/material-list.page.json`](samples/material-list.page.json) (`1.0.0`, published/active) and [`samples/material-list-1.1.0.page.json`](samples/material-list-1.1.0.page.json) (draft preview)

## Refined Architecture

1. **Renderer-neutral schema**: components, actions, and validators are allowlisted. Semantic props such as `stripedRows` and `dense` work across renderers; renderer-specific settings live in `rendererHints` namespaces (`web`, `winforms`, `devexpress`), and each renderer reads only its own namespace.
2. **Component Registry** (`ComponentRegistry.cs`): single source of truth for components, props, hint types, capabilities, validators, action types, and runtimes; exposed through `GET /api/ui/registry`.
3. **UI Definition Registry** (`UiDefinitionRegistry.cs`): immutable versions with `Draft → Published → Active`. Draft preview requires `ui.preview`. Rollback only moves the active pointer to a Published, non-revoked version. `revoke` moves a non-active Published version to `revoked`, so pinned clients receive `409 UI_VERSION_REVOKED`. Only Draft versions can be deleted; Published/Revoked versions are immutable (`409 VERSION_IMMUTABLE`) because clients may cache them for up to one year.
4. **Capability negotiation**: the session carries `runtime`, `runtimeVersion`, `components` (`name@version`), `capabilities`, and an optional `preview` version. If the active version is compatible it is returned; otherwise the newest compatible Published version is selected (Revoked versions are ignored); if none exist the server returns `409 NO_COMPATIBLE_UI_VERSION`. Legacy clients that omit runtime receive the active version. Clients rendering an older Published version can continue querying/acting until that version is revoked.
5. **API contract and DTO drift gate** (`contracts/api-contract.json`, `DefinitionValidator.cs`): data sources, columns, form, actions, and compatibility are checked against operations, fields, data types, enums, permissions, and action handlers. The contract declares `required`, `maxLength`, and `pattern`, and the gate compares them with form validators. `defaultSort` must reference a column with `sortable=true`. Patterns follow `PatternPolicy` (shared .NET/JS syntax, bounded length/quantifiers, compiled with `NonBacktracking`). Raw JSON rejects unknown properties and duplicate keys. Failures return `422 DEFINITION_INVALID` with `issues[{ code, path, message }]`.
6. **Client caching and resilience**: Published definitions are cached by `(pageId, version, etag)` with `304` handling; drafts use `no-store`; offline mode uses the cached stable version read-only; preview cache is isolated. The Web renderer only falls back to cache on network errors (`status 0`) and surfaces HTTP 403/404/500 errors. Each `loadPage`/`loadRows` uses user snapshots, sequence numbers, and `AbortController` so late responses cannot overwrite state or cache. WinForms treats corrupt, locked, or mismatched definition caches as a cache miss, and routes `async void` handlers through an exception-safe wrapper so the message loop cannot crash.

## Repository Layout

```text
.
├── README.md
├── bao-cao-sdui-erp.md                    14-section research report (Vietnamese)
├── docs/tinh-chinh-demo.md                Architecture refinement + verification (Vietnamese)
├── schemas/ui-definition.schema.json      JSON Schema for UI Definition 1.0/1.1
├── samples/
│   ├── material-list.page.json            mds.materials.list@1.0.0
│   └── material-list-1.1.0.page.json      mds.materials.list@1.1.0 (draft)
└── sdui-poc/
    ├── SduiPoC.sln
    ├── contracts/api-contract.json        API contract used by the publish gate
    ├── samples/                           Copy installed by the server build
    ├── src/
    │   ├── Sdui.Contracts/                Shared DTOs (netstandard2.0, C# 6)
    │   ├── SduiPoC.Server/                net10.0 server + wwwroot web renderer
    │   └── SduiPoC.WinForms/              WinForms net462/C# 6 shell
    └── tests/
        ├── SduiPoC.CompatCheck/           Console self-test on net462
        └── smoke-test.mjs                 API, lifecycle, gate, and negotiation smoke test
```

## Requirements

- .NET SDK 10+ (server targets `net10.0`; WinForms and CompatCheck target `net462` via `Microsoft.NETFramework.ReferenceAssemblies`).
- Node.js 18+ for `smoke-test.mjs`; `npx` for `ajv-cli`.
- A modern browser for the Web Renderer.

## Quick Start and Verification

```bash
cd sdui-poc

# 1. Build the whole solution
dotnet build SduiPoC.sln

# 2. Run the server (port 5080 in this example)
dotnet run --project src/SduiPoC.Server --urls http://localhost:5080

# 3. Web Renderer
#    - stable:  http://localhost:5080/                (admin by default; editor/viewer selectable)
#    - preview: http://localhost:5080/?preview=1.1.0  (admin with ui.preview only)

# 4. API smoke test: lifecycle, publish gate, negotiation (server must be running)
node tests/smoke-test.mjs http://localhost:5080

# 5. Desktop self-test on net462/C# 6 (run after smoke test so seed state is 1.0.0 active + 1.1.0 draft)
./tests/SduiPoC.CompatCheck/bin/Debug/net462/SduiPoC.CompatCheck.exe http://localhost:5080 tests/compat-report.txt

# 6. Interactive WinForms shell: [baseUrl] [demoUser] [previewVersion]
src/SduiPoC.WinForms/bin/Debug/net462/SduiPoC.WinForms.exe http://localhost:5080 admin
src/SduiPoC.WinForms/bin/Debug/net462/SduiPoC.WinForms.exe http://localhost:5080 admin 1.1.0

# 7. Validate both samples with JSON Schema (run from repository root)
npx --yes ajv-cli@5 validate --spec=draft2020 -s schemas/ui-definition.schema.json -d "samples/*.page.json"
```

`smoke-test.mjs` resets the registry to a deterministic seed state before testing (rollback if needed, delete old test drafts, allocate unused `1.2.x` lifecycle versions because Published/Revoked versions are immutable), cleans up test records, and leaves `1.0.0` published/active plus `1.1.0` draft.

## Demo Users and Permissions

The `X-Demo-User` header is for the PoC only:

- `admin`: `material.read`, `material.create`, `material.edit`, `material.delete`, `ui.publish`, `ui.preview`
- `editor`: `material.read`, `material.create`, `material.edit`
- `viewer`: `material.read`

## Main API

Runtime and user endpoints:

- `GET /api/health`
- `GET /api/ui/registry`, `GET /api/ui/contract`
- `GET /api/ui/session/{pageId}?runtime=&runtimeVersion=&components=&capabilities=&preview=`
- `GET /api/ui/definitions/{pageId}/versions/{version}` (ETag/304; drafts require `ui.preview`)
- `POST /api/ui/runtime/query/{pageId}/{dataSource}`
- `POST /api/ui/runtime/lookup/{pageId}/{dataSource}?version=`
- `POST /api/ui/runtime/actions/{pageId}/{actionId}`

Lifecycle administration (`ui.publish` required):

- `GET /api/ui/admin/pages/{pageId}/versions`
- `POST /api/ui/admin/pages/{pageId}/drafts?notes=...` (body is the JSON UI Definition)
- `POST /api/ui/admin/pages/{pageId}/versions/{version}/publish` (optional body `{ "notes": "..." }`)
- `POST /api/ui/admin/pages/{pageId}/rollback` (body `{ "version": "1.0.0" }`)
- `POST /api/ui/admin/pages/{pageId}/versions/{version}/revoke` (non-active Published → Revoked)
- `DELETE /api/ui/admin/pages/{pageId}/versions/{version}` (Draft only; Published/Revoked are immutable)

Git Bash examples (server on `localhost:5080`):

```bash
PAGE=mds.materials.list
AUTH="X-Demo-User: admin"

# List versions
curl -s -H "$AUTH" "http://localhost:5080/api/ui/admin/pages/$PAGE/versions"

# Publish seed draft 1.1.0 and preview it
curl -s -X POST -H "$AUTH" -H "Content-Type: application/json" \
  -d '{"notes":"Publish 1.1.0"}' \
  "http://localhost:5080/api/ui/admin/pages/$PAGE/versions/1.1.0/publish"
curl -s -H "$AUTH" "http://localhost:5080/api/ui/session/$PAGE?preview=1.1.0"

# Roll back to 1.0.0
curl -s -X POST -H "$AUTH" -H "Content-Type: application/json" \
  -d '{"version":"1.0.0"}' \
  "http://localhost:5080/api/ui/admin/pages/$PAGE/rollback"

# Revoke a non-active Published version (pinned clients receive 409 UI_VERSION_REVOKED)
curl -s -X POST -H "$AUTH" \
  "http://localhost:5080/api/ui/admin/pages/$PAGE/versions/1.1.0/revoke"

# Create a new draft from a file (useful for testing the publish gate)
curl -s -X POST -H "$AUTH" -H "Content-Type: application/json" \
  --data-binary @samples/material-list-1.1.0.page.json \
  "http://localhost:5080/api/ui/admin/pages/$PAGE/drafts?notes=Thu%20draft"
```

## Verification Results

- `dotnet build SduiPoC.sln`: succeeded, **0 warnings, 0 errors**.
- JSON Schema (`ajv-cli@5`, draft2020): both `material-list.page.json` and `material-list-1.1.0.page.json` are valid.
- `smoke-test.mjs`: **121/121 PASS**, covering auth 401, permission 403, pagination over 40,000 rows, `pageSize` clamping 5000 → 200, ETag/304, CRUD, duplicate code rejection, optimistic concurrency, version conflicts, draft preview (`channel=preview`, editor receives `403 PREVIEW_FORBIDDEN`, draft read returns `404`), publish gate returning 13 issue types (`COMPONENT_PROP_NOT_ALLOWED`, `UNKNOWN_RENDERER_HINT`, `UNKNOWN_RENDERER_HINT_KEY`, `INVALID_RENDERER_HINT_VALUE`, `UNKNOWN_CAPABILITY`, `GRID_COLUMN_TYPE_MISMATCH`, `ACTION_OPERATION_DRIFT`, `ACTION_OPERATION_REQUIRED`, `FORM_FIELD_NOT_IN_CONTRACT`, `COMPONENT_NOT_REGISTERED`, etc.) plus z-probe regressions (`PATTERN_INVALID` for .NET-only/backtracking patterns, `FORM_MAX_LENGTH_DRIFT`, `FORM_PATTERN_DRIFT`, `FORM_REQUIRED_DRIFT`, `DEFAULT_SORT_FIELD_NOT_SORTABLE`, unknown root/layout properties rejected, `DUPLICATE_KEY` for duplicate keys, contract manifest exposing constraints), publish, capability negotiation (full client → active; missing `dataGrid@1.1.0` or `grid.rowStyling` → fallback `1.0.0`; unknown runtime → `409 NO_COMPATIBLE_UI_VERSION`; legacy → active), rollback, immutability of Published/Revoked versions (`409 VERSION_IMMUTABLE`), revoke (`409 VERSION_ACTIVE` when active; pinned client receives `409 UI_VERSION_REVOKED`; lookup/definition/preview/rollback blocked), draft deletion, and seed restoration.
- `CompatCheck` (net462/C# 6, CLR `4.0.30319.42000`): **30/30 PASS**, exit code 0 — loads UI Definition 1.0.0, grid/toolbar/CRUD/ETag, corrupt JSON definition cache and read-locked cache (`IOException`) treated as cache miss, draft preview 1.1.0 through `SduiClient`, editor receives `403`, and the WinForms renderer applies `stripedRows`/`dense` plus `rendererHints.winforms` (`columnHeadersHeight=38`, `rowHeadersVisible=false`, row height `24`, alternating row colors).
- Web Renderer manual browser checks:
  - `/` (stable): `v1.0.0`, 50 rows loaded, grid without `striped`/`dense`/`sticky-header` classes.
  - `/?preview=1.1.0` (admin): `v1.1.0 • preview`, `table.grid.striped.dense`, `div.grid-wrap.sticky-header`, 50 rows loaded.
  - Fault injection: definition endpoint returns HTTP 500 → shows `Injected definition 500` error without offline cache fallback; switching `editor` → `viewer` while the editor request is delayed still keeps the viewer session, and the viewer cache is not overwritten by the editor session (only `material.read`, Add/Edit/Delete buttons hidden).

PoC measurements (localhost, in-memory — **not production benchmarks**):

- Definition 1.0.0: 7,175 bytes; second request with `If-None-Match`: 304, 0-byte body.
- Query 50 rows: 9,992 bytes / ~17.5 ms; 200 rows: 39,681 bytes / ~10.2 ms; first 5-row query ~57 ms.
- WinForms net462 load page + 50 rows: ~64–73 ms across runs.

## PoC Limitations

- The version registry is in-memory: restarting the server restores the seed (`1.0.0` published/active, `1.1.0` draft). There is no database or publish/revoke audit log. Revoked versions remain immutable for the process lifetime; smoke tests allocate new `1.2.x` lifecycle versions on every run to avoid touching the seed.
- The publish gate inspects raw JSON (unknown properties, duplicate keys), then validates DTOs, registry, API contract, and constraints. It does not yet run the JSON Schema 2020-12 file directly on the server (the schema is still used in CI/designer). Production should run the same JSON Schema validator server-side to avoid two sources of truth.
- `contracts/api-contract.json` is maintained manually; production should generate it from OpenAPI or typed DTO metadata.
- Client runtime profiles are declared in renderer code; production should derive them from build manifests/versions.
- DevExpress is not integrated with a real assembly (none is available in the build environment). `rendererHints.devexpress` is allowlisted and gate-protected, but the renderer uses standard WinForms controls. DevExpress mapping is described in the research report (sections 5.2 and 11.6).
- Demo authentication uses a header; there is no OAuth 2.0/OIDC + PKCE and no row-level authorization.
- In-memory store with 40,000 rows; no SQL Server integration and no `IdempotencyKey` deduplication.
- The Web renderer uses vanilla JavaScript to prove the schema; production recommends React + Ant Design.
- No admin UI for draft/publish/rollback; operations use the API. Offline mode is read-only.
- No RAM/CPU/WebView2 startup benchmark has been performed.

## License

Released under the [MIT License](LICENSE).
