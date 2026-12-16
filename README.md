# z-sdui — Server-Driven UI cho ERP WinForms/Web

Repo quản lý báo cáo nghiên cứu khả thi và PoC đã tinh chỉnh cho kiến trúc **Server-Driven UI**:

- Báo cáo nền 14 mục: [`bao-cao-sdui-erp.md`](bao-cao-sdui-erp.md)
- Quyết định tinh chỉnh demo (vòng đời version, negotiation, registry, API contract gate,
  rendererHints, kết quả kiểm chứng, hạn chế): [`docs/tinh-chinh-demo.md`](docs/tinh-chinh-demo.md)
- Schema: [`schemas/ui-definition.schema.json`](schemas/ui-definition.schema.json) (JSON Schema 2020-12)
- Definition mẫu: [`samples/material-list.page.json`](samples/material-list.page.json) (`1.0.0`, published/active)
  và [`samples/material-list-1.1.0.page.json`](samples/material-list-1.1.0.page.json) (draft preview)

Mục tiêu của PoC: **một UI Definition JSON duy nhất** (`mds.materials.list`) được render trên hai renderer:

- **Web Renderer** — vanilla JS trong `sdui-poc/src/SduiPoC.Server/wwwroot/`;
- **Desktop Renderer** — WinForms biên dịch cho **.NET Framework 4.6.2 / C# 6** (dùng control chuẩn
  WinForms thay cho DevExpress vì môi trường build không có assembly DevExpress).

Server ASP.NET Core `net10.0` đóng vai trò BFF + UI Management runtime: negotiate phiên bản theo
capability client, quản lý draft/published/active/rollback/revoke, cache ETag/304, query phân trang 40.000
bản ghi in-memory, lookup, action CRUD, phân quyền demo, optimistic concurrency và **publish gate**
chống lệch DTO/API contract. Không có mã C#/JS/SQL/expression nào từ server được thực thi trên client.

## Kiến trúc tinh chỉnh (tóm tắt)

1. **Schema trung lập renderer**: component/action/validator trong allowlist; semantic props
   `stripedRows`, `dense` dùng chung mọi renderer; cấu hình sâu đặt trong `rendererHints` theo
   namespace (`web`, `winforms`, `devexpress`) — mỗi renderer chỉ đọc namespace của mình.
2. **Component Registry** (`ComponentRegistry.cs`): nguồn sự thật cho component, prop, kiểu hint,
   capability, validator, action type, runtime; phơi manifest qua `GET /api/ui/registry`.
3. **UI Definition Registry** (`UiDefinitionRegistry.cs`): version bất biến; Draft → Published →
   Active; preview draft cần quyền `ui.preview`; rollback chỉ chuyển con trỏ active về bản Published
   chưa thu hồi; `revoke` chuyển bản Published không active sang `revoked` để vô hiệu hóa thật
   (client ghim bản đó nhận `409 UI_VERSION_REVOKED`); chỉ bản nháp mới xóa được
   (`409 VERSION_IMMUTABLE` với Published/Revoked vì client có thể cache tới 1 năm).
4. **Capability negotiation**: session nhận `runtime`, `runtimeVersion`, `components` (`name@version`),
   `capabilities`, tùy chọn `preview`. Active tương thích thì trả active; nếu không chọn bản Published
   mới nhất còn tương thích (bỏ qua `revoked`); không có thì `409 NO_COMPATIBLE_UI_VERSION`. Client cũ
   (không khai báo runtime) nhận active như trước; client đang render bản Published cũ vẫn query/action
   được cho tới khi bản đó bị `revoke`.
5. **API contract & DTO drift gate** (`contracts/api-contract.json`, `DefinitionValidator.cs`):
   dataSources/columns/form/action/compatibility được đối chiếu operation, field, kiểu dữ liệu, enum,
   permission, action handler; contract khai báo thêm `required`/`maxLength`/`pattern` và gate đối chiếu
   với validator trên form; `defaultSort` phải là cột `sortable=true`; pattern tuân theo `PatternPolicy`
   (cú pháp dùng chung .NET/JS, giới hạn độ dài/lượng hóa, compile `NonBacktracking`); JSON thô bị từ chối
   property lạ và key trùng. Lỗi trả `422 DEFINITION_INVALID` kèm `issues[{ code, path, message }]`.
6. **Cache & resilience client**: published definition cache theo `(pageId, version, etag)` + `304`;
   draft `no-store`; offline dùng bản stable đã cache (chỉ đọc); preview cache khóa riêng.
   Web chỉ fallback cache khi lỗi mạng (`status 0`), lỗi HTTP 403/404/500 hiển thị đúng lỗi; mỗi lượt
   `loadPage`/`loadRows` có snapshot user + sequence + `AbortController` để response cũ về muộn không
   ghi đè state/cache. WinForms coi cache definition hỏng/bị khóa/không đúng version là cache miss, và
   mọi handler `async void` đi qua wrapper bắt exception để không làm sập message loop.

## Cấu trúc repo

```text
.
├── README.md
├── bao-cao-sdui-erp.md                     Báo cáo nghiên cứu 14 mục (bản nền)
├── docs/tinh-chinh-demo.md                 Tài liệu tinh chỉnh kiến trúc + kiểm chứng
├── schemas/ui-definition.schema.json       JSON Schema cho UI Definition 1.0/1.1
├── samples/
│   ├── material-list.page.json             mds.materials.list@1.0.0
│   └── material-list-1.1.0.page.json       mds.materials.list@1.1.0 (draft)
└── sdui-poc/
    ├── SduiPoC.sln
    ├── contracts/api-contract.json         API contract làm nguồn cho publish gate
    ├── samples/                            bản copy được server copy ra output
    ├── src/
    │   ├── Sdui.Contracts/                 DTO dùng chung (netstandard2.0, C# 6)
    │   ├── SduiPoC.Server/                 Server net10.0 + wwwroot web renderer
    │   └── SduiPoC.WinForms/               Shell WinForms net462/C# 6
    └── tests/
        ├── SduiPoC.CompatCheck/            Console self-test trên net462
        └── smoke-test.mjs                  Smoke test API + lifecycle + gate + negotiation
```

## Yêu cầu môi trường

- .NET SDK 10+ (server target `net10.0`; WinForms/CompatCheck target `net462` qua package
  `Microsoft.NETFramework.ReferenceAssemblies`).
- Node.js 18+ (cho `smoke-test.mjs`) và có thể dùng `npx` cho `ajv-cli`.
- Trình duyệt hiện đại cho Web Renderer.

## Chạy & kiểm chứng

```bash
cd sdui-poc

# 1. Build toàn bộ solution
dotnet build SduiPoC.sln

# 2. Chạy server (ví dụ cổng 5080)
dotnet run --project src/SduiPoC.Server --urls http://localhost:5080

# 3. Web Renderer
#    - stable:  http://localhost:5080/                (mặc định admin, chọn được editor/viewer)
#    - preview: http://localhost:5080/?preview=1.1.0  (chỉ admin có ui.preview)

# 4. Smoke test API + vòng đời + publish gate + negotiation (server phải đang chạy)
node tests/smoke-test.mjs http://localhost:5080

# 5. Self-test Desktop net462/C# 6 (chạy sau smoke test để trạng thái seed là 1.0.0 active + 1.1.0 draft)
./tests/SduiPoC.CompatCheck/bin/Debug/net462/SduiPoC.CompatCheck.exe http://localhost:5080 tests/compat-report.txt

# 6. Mở shell WinForms tương tác: [baseUrl] [demoUser] [previewVersion]
src/SduiPoC.WinForms/bin/Debug/net462/SduiPoC.WinForms.exe http://localhost:5080 admin
src/SduiPoC.WinForms/bin/Debug/net462/SduiPoC.WinForms.exe http://localhost:5080 admin 1.1.0

# 7. Validate cả hai sample bằng JSON Schema (chạy từ thư mục gốc repo)
npx --yes ajv-cli@5 validate --spec=draft2020 -s schemas/ui-definition.schema.json -d "samples/*.page.json"
```

Ghi chú: `smoke-test.mjs` tự đưa registry về trạng thái seed xác định trước khi test (rollback nếu cần,
xóa các bản nháp test cũ, chọn version lifecycle `1.2.x` chưa dùng vì Published/Revoked bất biến) và dọn
sạch record test, cuối cùng giữ `1.0.0` published active + `1.1.0` draft.

## Người dùng demo & quyền

Header `X-Demo-User` chỉ dùng cho PoC:

- `admin`: `material.read`, `material.create`, `material.edit`, `material.delete`, `ui.publish`, `ui.preview`
- `editor`: `material.read`, `material.create`, `material.edit`
- `viewer`: `material.read`

## API chính

Runtime/người dùng:

- `GET /api/health`
- `GET /api/ui/registry`, `GET /api/ui/contract`
- `GET /api/ui/session/{pageId}?runtime=&runtimeVersion=&components=&capabilities=&preview=`
- `GET /api/ui/definitions/{pageId}/versions/{version}` (ETag/304; draft cần `ui.preview`)
- `POST /api/ui/runtime/query/{pageId}/{dataSource}`
- `POST /api/ui/runtime/lookup/{pageId}/{dataSource}?version=`
- `POST /api/ui/runtime/actions/{pageId}/{actionId}`

Quản trị vòng đời (cần `ui.publish`):

- `GET /api/ui/admin/pages/{pageId}/versions`
- `POST /api/ui/admin/pages/{pageId}/drafts?notes=...` (body là JSON UI Definition)
- `POST /api/ui/admin/pages/{pageId}/versions/{version}/publish` (body tùy chọn `{ "notes": "..." }`)
- `POST /api/ui/admin/pages/{pageId}/rollback` (body `{ "version": "1.0.0" }`)
- `POST /api/ui/admin/pages/{pageId}/versions/{version}/revoke` (Published không active → Revoked)
- `DELETE /api/ui/admin/pages/{pageId}/versions/{version}` (chỉ bản nháp; Published/Revoked bất biến)

Ví dụ Git Bash (server ở `localhost:5080`):

```bash
PAGE=mds.materials.list
AUTH="X-Demo-User: admin"

# Liệt kê version
curl -s -H "$AUTH" "http://localhost:5080/api/ui/admin/pages/$PAGE/versions"

# Publish draft 1.1.0 (seed) và preview
curl -s -X POST -H "$AUTH" -H "Content-Type: application/json" \
  -d '{"notes":"Publish 1.1.0"}' \
  "http://localhost:5080/api/ui/admin/pages/$PAGE/versions/1.1.0/publish"
curl -s -H "$AUTH" "http://localhost:5080/api/ui/session/$PAGE?preview=1.1.0"

# Rollback về 1.0.0
curl -s -X POST -H "$AUTH" -H "Content-Type: application/json" \
  -d '{"version":"1.0.0"}' \
  "http://localhost:5080/api/ui/admin/pages/$PAGE/rollback"

# Thu hồi version Published không active (client ghim bản này sẽ nhận 409 UI_VERSION_REVOKED)
curl -s -X POST -H "$AUTH" \
  "http://localhost:5080/api/ui/admin/pages/$PAGE/versions/1.1.0/revoke"

# Tạo draft mới từ file (ví dụ thử gate với definition sửa đổi)
curl -s -X POST -H "$AUTH" -H "Content-Type: application/json" \
  --data-binary @samples/material-list-1.1.0.page.json \
  "http://localhost:5080/api/ui/admin/pages/$PAGE/drafts?notes=Thu%20draft"
```

## Kết quả kiểm chứng đã chạy

- `dotnet build SduiPoC.sln`: thành công, **0 warning, 0 error**.
- JSON Schema (`ajv-cli@5`, draft2020): cả `material-list.page.json` và
  `material-list-1.1.0.page.json` hợp lệ.
- `smoke-test.mjs`: **121/121 PASS** — gồm auth 401, phân quyền 403, phân trang 40.000 dòng,
  clamp `pageSize` 5000→200, ETag/304, CRUD, trùng mã, optimistic concurrency, version conflict,
  preview draft (`channel=preview`, editor bị `403 PREVIEW_FORBIDDEN`, đọc draft `404`),
  publish gate trả 13 issue đủ loại (`COMPONENT_PROP_NOT_ALLOWED`, `UNKNOWN_RENDERER_HINT`,
  `UNKNOWN_RENDERER_HINT_KEY`, `INVALID_RENDERER_HINT_VALUE`, `UNKNOWN_CAPABILITY`,
  `GRID_COLUMN_TYPE_MISMATCH`, `ACTION_OPERATION_DRIFT`, `ACTION_OPERATION_REQUIRED`,
  `FORM_FIELD_NOT_IN_CONTRACT`, `COMPONENT_NOT_REGISTERED`), regression từ z-probe
  (`PATTERN_INVALID` cho pattern .NET-only/backtracking, `FORM_MAX_LENGTH_DRIFT`,
  `FORM_PATTERN_DRIFT`, `FORM_REQUIRED_DRIFT`, `DEFAULT_SORT_FIELD_NOT_SORTABLE`,
  property lạ root/layout bị từ chối, `DUPLICATE_KEY` cho key trùng, contract manifest phơi
  constraint), publish, capability negotiation
  (client đủ → active, thiếu `dataGrid@1.1.0` hoặc `grid.rowStyling` → fallback `1.0.0`,
  runtime lạ → `409 NO_COMPATIBLE_UI_VERSION`, legacy → active), rollback, bất biến
  Published/Revoked (`409 VERSION_IMMUTABLE`), revoke (`409 VERSION_ACTIVE` nếu đang active;
  client ghim bản revoke nhận `409 UI_VERSION_REVOKED`, lookup/definition/preview/rollback bị chặn),
  xóa bản nháp và khôi phục seed.
- `CompatCheck` (net462/C# 6, CLR `4.0.30319.42000`): **30/30 PASS**, exit code 0 — gồm tải UI
  Definition 1.0.0, grid/toolbar/CRUD/ETag, cache definition hỏng JSON và cache bị khóa đọc
  (`IOException`) được coi là cache miss, kiểm tra preview draft 1.1.0 qua `SduiClient`, editor bị
  `403`, và renderer WinForms áp dụng `stripedRows`/`dense` + `rendererHints.winforms`
  (`columnHeadersHeight=38`, `rowHeadersVisible=false`, row height `24`, màu hàng xen kẽ).
- Web Renderer kiểm tra thực tế trên trình duyệt:
  - `/` (stable): `v1.0.0`, tải 50 dòng, grid không có class `striped`/`dense`/`sticky-header`;
  - `/?preview=1.1.0` (admin): `v1.1.0 • preview`, `table.grid.striped.dense`,
    `div.grid-wrap.sticky-header`, tải 50 dòng;
  - fault injection: definition trả HTTP 500 → hiển thị lỗi `Injected definition 500`, không
    fallback cache offline; đổi user `editor`→`viewer` khi request editor bị delay → đổi nhanh
    sang `viewer` vẫn giữ session viewer, cache viewer không bị ghi đè bởi session editor (chỉ
    `material.read`, nút Thêm/Sửa/Xóa ẩn).

Số đo PoC (localhost, in-memory — **không phải benchmark production**):

- Definition 1.0.0: 7.175 bytes; lần 2 với `If-None-Match`: 304, 0 byte body.
- Query 50 dòng: 9.992 bytes / ~17,5 ms; 200 dòng: 39.681 bytes / ~10,2 ms; 5 dòng lần đầu ~57 ms.
- WinForms net462 tải trang + 50 dòng: ~64–73 ms ở các lần chạy.

## Hạn chế PoC

- Registry version nằm in-memory: restart server đưa về seed (`1.0.0` published active, `1.1.0` draft);
  chưa có DB/audit log publish/revoke. Version `revoked` được giữ bất biến trong phiên chạy (smoke test
  chọn version lifecycle `1.2.x` mới mỗi lần chạy để không đụng seed).
- Publish gate kiểm tra cấu trúc JSON thô (property lạ, key trùng) rồi validate DTO + registry + API
  contract + constraint; chưa chạy trực tiếp file JSON Schema 2020-12 phía server (schema vẫn dùng ở
  CI/designer). Production nên chạy cùng một JSON Schema validator ở server để tránh hai nguồn luật.
- `contracts/api-contract.json` là nguồn thay thế; production nên sinh từ OpenAPI/typed DTO.
- Hồ sơ runtime của client đang khai báo trong code renderer; production nên lấy từ manifest/version build.
- Chưa tích hợp DevExpress thật (không có assembly trong môi trường build); `rendererHints.devexpress`
  đã được allowlist/gate bảo vệ nhưng renderer dùng control chuẩn WinForms. Ánh xạ DevExpress nằm trong
  báo cáo nền (mục 5.2, 11.6).
- Xác thực demo bằng header; chưa có OAuth 2.0/OIDC + PKCE, chưa phân quyền theo dữ liệu.
- Store in-memory 40.000 dòng; chưa có SQL Server; chưa dedup `IdempotencyKey`.
- Web renderer dùng vanilla JS để chứng minh schema (production đề xuất React + Ant Design).
- Chưa có admin UI cho draft/publish/rollback; thao tác qua API. Offline chỉ đọc.
- Chưa benchmark RAM/CPU/startup WebView2.
