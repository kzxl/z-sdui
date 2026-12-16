# Tinh chỉnh PoC SDUI — phương án tối ưu có kiểm chứng

Tài liệu này ghi lại các quyết định kỹ thuật của bản tinh chỉnh demo trong repo `z-sdui`.
Báo cáo nền vẫn là [`../bao-cao-sdui-erp.md`](../bao-cao-sdui-erp.md) (14 mục, nghiên cứu khả thi ban đầu);
phần dưới đây mô tả lớp tinh chỉnh đã được **hiện thực và chạy kiểm chứng**, không chỉ nêu ý tưởng.

## 1. Vấn đề cần tinh chỉnh

Bản PoC đầu tiên chứng minh được một UI Definition JSON render trên Web và WinForms, nhưng còn
những điểm yếu nếu đưa vào vận hành thật:

| Điểm yếu bản đầu | Rủi ro khi vận hành | Cách tinh chỉnh |
| --- | --- | --- |
| Chỉ có một definition cố định trong bộ nhớ | Không có draft/preview/publish/rollback/revoke | `UiDefinitionRegistry`: version bất biến + trạng thái Draft/Published/Revoked + con trỏ active |
| Client lấy bừa phiên bản mới nhất | Client cũ có thể nhận schema không hỗ trợ | Capability negotiation theo runtime/component/capability |
| Prop đặc thù renderer dễ lẫn vào schema chung | Schema phình to, khó hỗ trợ renderer mới | Semantic props dùng chung + `rendererHints` theo namespace có allowlist |
| Kiểm tra action thủ công bằng danh sách ID | UI và API có thể lệch field/type/enum/permission | API contract catalog + publish gate trả chẩn đoán theo `code`/`path`/`message` |
| Không có cơ chế báo lỗi cấu trúc chi tiết | Admin/designer phải đoán lỗi | `ValidationIssue[]` trong response 422 |

Nguyên tắc giữ nguyên từ báo cáo nền: **không gửi mã C#/JavaScript/SQL/expression xuống client**;
chỉ component/prop/action/validator/hint nằm trong allowlist đã đăng ký; tách UI Definition khỏi
business logic; không yêu cầu viết lại ERP.

## 2. Sáu thay đổi kiến trúc

### 2.1. Schema trung lập renderer: semantic props + `rendererHints` theo namespace

- Component/item mang ý nghĩa nghiệp vụ dùng chung: `page`, `toolbar`, `button`, `dataGrid`, `form`,
  `textField`, `lookUp`, `select`.
- Thuộc tính điều khiển hành vi hiển thị ở mức khái niệm nằm ở cấp node: `stripedRows`, `dense`.
  Cả Web và WinForms đều đọc hai prop này.
- Cấu hình sâu đặc thù từng renderer nằm trong `rendererHints`, ví dụ:

```json
"stripedRows": true,
"dense": true,
"rendererHints": {
  "web": { "stickyHeader": "true" },
  "winforms": { "columnHeadersHeight": "38", "rowHeadersVisible": "false" },
  "devexpress": { "allowGrouping": "false", "columnAutoWidth": "false" }
}
```

- Quy tắc: mỗi renderer **chỉ đọc namespace của mình** (`web` bỏ qua `winforms`/`devexpress` và ngược lại).
  Namespace, tên hint và kiểu giá trị phải có trong `ComponentRegistry`; hint lạ bị publish gate từ chối.
- Giá trị hint là chuỗi trong transport PoC và được renderer parse có kiểm tra kiểu
  (`bool`, `int`), không eval.

Lý do chọn cách này thay vì nhét thẳng `DevExpress` property names vào schema:
schema vẫn điều khiển được cả Web/DevExpress/WinForms; khi cần một control mới chỉ mở rộng registry
và renderer tương ứng, không phá client khác. Đây là câu trả lời cụ thể cho yêu cầu
"không cố định cho DevExpress, cần cấu hình sâu thì mở rộng render engine".

### 2.2. Component Registry và allowlist

`ComponentRegistry.cs` là nguồn sự thật duy nhất cho:

- component + version + prop được phép + namespace/khóa/kiểu `rendererHints`;
- component nào là form component (`textField`, `lookUp`, `select`);
- allowlist validator: `required`, `maxLength`, `pattern`;
- allowlist action type: `openForm`, `command`;
- runtime đã đăng ký: `web`, `winforms`;
- capability đã đăng ký: `grid.paging`, `grid.sort`, `grid.rowStyling`, `grid.grouping`,
  `form.validation`, `form.lookup`;
- schema version hỗ trợ: `1.0`, `1.1`.

Manifest được phơi qua `GET /api/ui/registry` để designer/công cụ kiểm tra thay vì đoán.

### 2.3. Vòng đời definition: Draft → Published (immutable) → Active → Rollback → Revoked

`UiDefinitionRegistry.cs` quản lý theo từng `pageId`:

- **Version bất biến**: cùng `id@version` không thể ghi đè (`409 VERSION_EXISTS`).
- **Draft**: tạo qua `POST .../drafts`, validate ngay; draft chỉ admin/designer có quyền `ui.preview`
  xem được. Client thường nhận `404` khi đọc draft hoặc `403 PREVIEW_FORBIDDEN` khi yêu cầu preview.
- **Published**: publish từ draft (`POST .../versions/{version}/publish`); version được đánh dấu bất biến,
  có `ETag` SHA-256, `Cache-Control: private, max-age=31536000, immutable`; đồng thời trở thành active.
- **Active**: con trỏ phiên bản stable cho client mới/legacy. Rollback (`POST .../rollback`) chỉ trỏ về
  version đã published và chưa bị thu hồi; rollback chỉ đổi con trỏ active, không vô hiệu hóa bản cũ.
- **Revoked**: `POST .../versions/{version}/revoke` chuyển một bản Published (không active; nếu đang
  active phải rollback trước → `409 VERSION_ACTIVE`) sang trạng thái `revoked`. Bản revoked:
  - không còn được negotiation chọn và không phát hành qua `GET definitions` (404, kể cả preview);
  - client đang ghim version đó khi query/lookup/action nhận `409 UI_VERSION_REVOKED`; web/WinForms
    coi đây là tín hiệu reload giống `UI_VERSION_CONFLICT`;
  - không rollback về được (`422 VERSION_NOT_PUBLISHED`), không publish lại (`409 VERSION_NOT_DRAFT`),
    không xóa được (`409 VERSION_IMMUTABLE`).
- **Xóa**: chỉ xóa được bản `draft` (`409 VERSION_IMMUTABLE` với Published/Revoked vì client có thể cache
  tới 1 năm theo `immutable`); bản cuối cùng của trang không xóa được (`409 VERSION_LAST`).
- Draft trả `Cache-Control: no-store`, không trả `304`; published trả `304` theo `If-None-Match`.

Trạng thái seed khi khởi động: `1.0.0` Published + active, `1.1.0` Draft (dùng cho test preview/publish).
Vì registry hiện in-memory, khởi động lại server đưa về đúng trạng thái seed này.

### 2.4. Capability negotiation khi lấy session

Client gửi hồ sơ runtime qua query khi gọi `GET /api/ui/session/{pageId}`:

```text
runtime=web
runtimeVersion=1.1.0
components=page@1.0.0,toolbar@1.0.0,button@1.0.0,dataGrid@1.1.0,form@1.0.0,textField@1.0.0,lookUp@1.0.0,select@1.0.0
capabilities=grid.paging,grid.sort,grid.rowStyling,form.validation,form.lookup
preview=1.1.0   (tùy chọn, cần quyền ui.preview)
```

Thuật toán chọn phiên bản:

1. Có `preview`: bắt buộc quyền `ui.preview`; trả đúng version đó với `channel=preview`.
2. Không khai báo `runtime` (client cũ): trả version active (giữ tương thích ngược).
3. Có `runtime`: nếu active tương thích thì trả active; nếu không, chọn version Published mới nhất
   còn tương thích (theo SemVer giảm dần), trả `channel=stable`.
4. Không có version Published nào tương thích: `409 NO_COMPATIBLE_UI_VERSION`.

Tương thích được kiểm tra theo đúng `compatibility` trong definition:
`minRuntime[runtime]` tồn tại và `runtimeVersion` client ≥ mức tối thiểu; mọi `requiredComponents`
được client khai báo với version ≥ `minVersion`; mọi `requiredCapabilities` client đều có.

Hệ quả quan trọng: khi server đã publish `1.1.0` (cần `grid.rowStyling` + `dataGrid@1.1.0`),
client cũ chỉ có `dataGrid@1.0.0` vẫn nhận `1.0.0`, không rơi vào vòng lặp lỗi. Runtime query/action
vẫn chấp nhận bất kỳ version **Published** nào khớp `definitionVersion` client đang render
(không bắt buộc phải bằng active), nên client đang chạy bản cũ không bị `409` oan.

### 2.5. API Contract & publish gate chống DTO drift

`contracts/api-contract.json` mô tả operation/input/output/permission/enum của API (trong production
nên sinh từ OpenAPI/typed DTO metadata; PoC dùng file khai báo làm nguồn thay thế).

Publish gate (`DefinitionValidator.cs`) đối chiếu:

- `dataSources.operation` tồn tại, đúng `kind` (query/lookup), field nằm trong output, `defaultSort`
  phải là cột `sortable=true` của dataGrid dùng dataSource đó;
- cột grid: field nằm trong `dataSource.fields` + contract output, `type` tương thích kiểu contract,
  option của cột enum nằm trong enum contract;
- form: component đã đăng ký là form component; field nằm trong input của operation submit;
  `select` chỉ dùng cho field enum và option ⊆ enum; `maxLength`/`pattern` chỉ trên field kiểu string;
  validator `required`/`maxLength`/`pattern` phải khớp constraint metadata trong contract;
  pattern phải qua `PatternPolicy` (cú pháp dùng chung .NET/JS, giới hạn độ dài/lượng hóa,
  compile `RegexOptions.NonBacktracking`); `loadRecord` yêu cầu field có trong output của operation load;
- JSON thô: từ chối property lạ (`JsonUnmappedMemberHandling.Disallow`) và key trùng trong cùng object
  (kể cả khác hoa thường); body draft giới hạn 1 MB;
- action: `operation` bắt buộc, permission action phải khớp permission operation, action ID phải có
  handler server và map đúng operation (`ServerActionMap`);
- layout: component/prop/validator/hint theo registry, `visibleWhen` chỉ dùng permission đã biết;
- compatibility: runtime, component, capability đều đã đăng ký.

Khi sai, server trả `422 DEFINITION_INVALID` với danh sách:

```json
{
  "error": {
    "code": "DEFINITION_INVALID",
    "message": "Publish gate từ chối UI Definition (13 lỗi).",
    "issues": [
      { "code": "GRID_COLUMN_TYPE_MISMATCH", "path": "$.layout...columns[3].type", "message": "..." }
    ]
  }
}
```

Đây là điểm bịt lỗ hổng "DTO dùng ở UI và Web có thể gãy logic nếu không đồng bộ" đã nêu ở trao đổi trước.

### 2.6. Cache client unchanged, chỉ mở rộng theo version + resilience

- Session vẫn `no-store`.
- Definition published cache theo `(pageId, version, etag)`; gửi `If-None-Match`, nhận `304` khi còn hợp lệ.
- Web cache trong `localStorage`; WinForms cache file dưới `%LocalAppData%\SduiPoC\cache`.
- Offline: dùng session + definition đã cache gần nhất, chuyển giao diện sang chỉ đọc.
- **Chỉ fallback cache khi lỗi mạng** (`status 0` ở web; `IsNetworkError` ở WinForms). HTTP 403/404/500
  phải hiển thị đúng lỗi thay vì âm thầm dùng definition cũ; WinForms coi cache hỏng JSON, bị khóa đọc
  (`IOException`) hoặc sai `id/version` là cache miss rồi tải lại từ server (kể cả khi server trả `304`).
- **Chống race trên web**: mỗi lượt `loadPage`/`loadRows` snapshot `user`/`preview`/`definitionVersion`
  và có sequence + `AbortController`; response về muộn của lượt cũ bị bỏ qua và không ghi vào cache key
  của người dùng khác. Đổi người dùng xóa dữ liệu grid cũ trước khi tải phiên mới.
- **WinForms không crash vì async void**: các handler UI (`Load`, phân trang, toolbar, sort, double-click,
  nút Lưu) đi qua wrapper bắt exception; `HttpRequestMessage` được dispose; lỗi ngoài `SduiApiException`
  khi tải definition được báo lên thanh trạng thái.
- Preview dùng khóa cache riêng để không ghi đè bản stable của người dùng.
- Lookup nhận `?version=` để lấy đúng ngữ cảnh definition; query/action gửi `definitionVersion` như cũ.

## 3. Luồng chính

```text
Vòng đời definition
--------------------
sample 1.1.0 ──POST drafts──▶ Draft 1.1.0 ──publish──▶ Published 1.1.0 (active)
                                  │                          │
                                  │ preview (ui.preview)     │ rollback 1.0.0
                                  ▼                          ▼
                         channel=preview              Published 1.0.0 (active)
                                                             │
                              Published 1.1.0 (non-active) ──revoke──▶ Revoked 1.1.0
                                                             │            │
                                                      client ghim ──▶ 409 UI_VERSION_REVOKED
```

```text
Negotiation
-----------
Client profile ──GET session?runtime=..&components=..&capabilities=..──▶ Registry
   active compatible? ──yes──▶ active (stable)
   no ──▶ newest Published compatible? ──yes──▶ fallback (stable)
                                     └─no──▶ 409 NO_COMPATIBLE_UI_VERSION
```

## 4. Hợp đồng API tinh chỉnh

| Method | Endpoint | Quyền | Mục đích |
| --- | --- | --- | --- |
| GET | `/api/ui/registry` | đã đăng nhập | Manifest component/runtime/capability/validator/action |
| GET | `/api/ui/contract` | đã đăng nhập | Manifest operation/field/type/enum/permission |
| GET | `/api/ui/session/{pageId}` | đã đăng nhập + quyền trang | Negotiate version + effective permissions |
| GET | `/api/ui/definitions/{pageId}/versions/{version}` | đã đăng nhập (draft cần `ui.preview`) | Definition immutable, ETag/304 |
| POST | `/api/ui/runtime/query/{pageId}/{dataSource}` | quyền trang | Phân trang server-side |
| POST | `/api/ui/runtime/lookup/{pageId}/{dataSource}?version=` | quyền trang | Lookup theo version |
| POST | `/api/ui/runtime/actions/{pageId}/{actionId}` | permission của action | CRUD/command |
| GET | `/api/ui/admin/pages/{pageId}/versions` | `ui.publish` | Danh sách version (draft/published/revoked) + active |
| POST | `/api/ui/admin/pages/{pageId}/drafts?notes=` | `ui.publish` | Tạo draft (body = JSON definition) |
| POST | `/api/ui/admin/pages/{pageId}/versions/{version}/publish` | `ui.publish` | Publish + đặt active |
| POST | `/api/ui/admin/pages/{pageId}/rollback` | `ui.publish` | Body `{ "version": "1.0.0" }` |
| POST | `/api/ui/admin/pages/{pageId}/versions/{version}/revoke` | `ui.publish` | Thu hồi Published không active → Revoked |
| DELETE | `/api/ui/admin/pages/{pageId}/versions/{version}` | `ui.publish` | Chỉ xóa bản draft |

Mã lỗi đáng chú ý: `VERSION_EXISTS`, `VERSION_NOT_DRAFT`, `VERSION_NOT_PUBLISHED`,
`VERSION_ACTIVE`, `VERSION_LAST`, `VERSION_IMMUTABLE`, `PREVIEW_FORBIDDEN`,
`NO_COMPATIBLE_UI_VERSION`, `UI_VERSION_CONFLICT`, `UI_VERSION_REVOKED`,
`DEFINITION_INVALID` (kèm `issues`).

## 5. Ma trận hành vi negotiation (đã kiểm bằng smoke test)

| Client gửi lên | Active/Published hiện tại | Kết quả |
| --- | --- | --- |
| Đủ `dataGrid@1.1.0` + `grid.rowStyling` | 1.1.0 active | 1.1.0, `stable` |
| Chỉ `dataGrid@1.0.0` | 1.1.0 active, 1.0.0 còn published | 1.0.0, `stable` |
| `dataGrid@1.1.0` nhưng thiếu `grid.rowStyling` | như trên | 1.0.0, `stable` |
| Runtime `wpf` | chỉ có web/winforms | `409 NO_COMPATIBLE_UI_VERSION` |
| Không gửi tham số runtime (legacy) | 1.1.0 active | 1.1.0, `stable` |
| Admin `?preview=1.1.0` (draft) | 1.1.0 Draft | 1.1.0, `preview` |
| Editor `?preview=1.1.0` | 1.1.0 Draft | `403 PREVIEW_FORBIDDEN` |
| Editor đọc definition draft | 1.1.0 Draft | `404` |
| Query `definitionVersion=1.0.0` khi active 1.1.0 | 1.0.0 Published | `200` |
| Query `definitionVersion=1.1.0` sau khi 1.1.0 bị revoke | 1.1.0 Revoked | `409 UI_VERSION_REVOKED` |
| Xóa version Published (active hoặc không active) | Published | `409 VERSION_IMMUTABLE` |
| Revoke version đang active | Active Published | `409 VERSION_ACTIVE` |

## 6. Cấu trúc mã chính

```text
sdui-poc/
├── contracts/api-contract.json                 API contract (DTO drift gate)
├── samples/material-list.page.json             1.0.0 (schema 1.1, action.operation, capabilities)
├── samples/material-list-1.1.0.page.json       Draft 1.1.0 (stripedRows/dense/rendererHints)
├── src/SduiPoC.Server/
│   ├── ComponentRegistry.cs                    Allowlist component/prop/hint/capability
│   ├── ApiContractCatalog.cs                   Đọc contract + kiểm tra kiểu field/component
│   ├── DefinitionValidator.cs                  Publish gate + ValidationIssue
│   ├── UiDefinitionRegistry.cs                 Version, active, draft/publish/rollback, negotiation
│   ├── ServerActionMap.cs                      Action ID ↔ operation mong đợi
│   ├── SemVer.cs                               So sánh version x.y.z
│   ├── Program.cs                              Endpoints runtime + admin
│   └── wwwroot/app.js, styles.css              Web renderer
├── src/SduiPoC.WinForms/
│   ├── SduiClient.cs                           Hồ sơ runtime + preview + lookup version
│   ├── ShellForm.cs                            Áp semantic props + rendererHints.winforms
│   └── SelfTest.cs                             Self-test net462/C# 6
└── tests/smoke-test.mjs                        Smoke API + lifecycle + gate + negotiation
```

## 7. Kiểm chứng đã chạy

| Hạng mục | Lệnh | Kết quả |
| --- | --- | --- |
| Build | `dotnet build SduiPoC.sln` | Thành công, 0 warning, 0 error |
| JSON Schema | `npx -y ajv-cli@5 validate --spec=draft2020 -s schemas/ui-definition.schema.json -d "samples/*.page.json"` | Cả 1.0.0 và 1.1.0 hợp lệ |
| Smoke API | `node tests/smoke-test.mjs http://localhost:5080` | **121/121 PASS**, gồm gate 13 issues, regression P0 (pattern policy, constraint contract, defaultSort sortable, property lạ/key trùng), preview, publish, negotiation, fallback, rollback, bất biến Published/Revoked, revoke + `409 UI_VERSION_REVOKED` cho query/lookup, definition/preview/rollback bị chặn, dọn/khôi phục seed |
| Desktop net462 | `SduiPoC.CompatCheck.exe http://localhost:5080 tests/compat-report.txt` | **30/30 PASS**, exit code 0, CLR 4.0.30319.42000; gồm cache definition hỏng JSON + bị khóa đọc (`IOException`) là cache miss |
| Web Renderer (trình duyệt) | Mở `/` và `/?preview=1.1.0` | Stable: `v1.0.0`, 50 dòng, không class striped; Preview (admin): `v1.1.0 • preview`, `grid striped dense`, `grid-wrap sticky-header`, 50 dòng |
| Web fault injection | Override `fetch` trong browser | Definition HTTP 500 → hiện lỗi `Injected definition 500`, không fallback offline; đổi nhanh `editor` (request bị delay 450 ms) → `viewer` vẫn giữ session viewer, cache viewer không bị ghi đè (userId `viewer`, chỉ `material.read`) |

Số đo PoC lần chạy gần nhất (localhost, in-memory, **không phải benchmark chuẩn**):
definition 1.0.0 = 7.175 bytes; query 50 dòng = 9.992 bytes / 17,5 ms; query 200 dòng = 39.681 bytes / 10,2 ms;
WinForms net462 tải trang + 50 dòng khoảng 64–73 ms.

## 8. Hạn chế có chủ ý & việc cần làm khi lên production

1. **Registry in-memory**: version/draft/revoke mất khi restart; production cần lưu DB/bảng `UiDefinition`,
   `UiDefinitionVersion`, `UiPageActive` + khóa lạc quan khi publish/rollback/revoke, audit log người
   publish/revoke. Version `revoked` được giữ bất biến (không xóa) để client cache 1 năm không bị tái sử
   dụng sai; smoke test vì vậy chọn version lifecycle `1.2.x` mới mỗi lần chạy trên cùng server.
2. **Publish gate chưa chạy trực tiếp JSON Schema validator phía server**: gate đã từ chối property lạ
   (strict deserialize) và key trùng ở raw JSON, nhưng luật schema 2020-12 vẫn chỉ chạy trong CI/designer;
   production nên dùng cùng một JSON Schema validator ở server để tránh hai nguồn luật lệch nhau.
3. **Contract thủ công**: `api-contract.json` là nguồn thay thế (đã có metadata
   `required`/`maxLength`/`pattern` cho field input); production nên sinh từ OpenAPI/typed DTO
   và đưa so khớp contract vào CI khi API đổi; server validation cũng nên sinh/đọc từ cùng metadata.
4. **Hồ sơ client đang khai báo trong code renderer**: production nên lấy từ manifest registry/version
   build của client để tránh lệch khi nâng cấp; negotiation đã hỗ trợ sẵn tham số này.
5. **Xác thực demo bằng header `X-Demo-User`**: production dùng OAuth 2.0/OIDC + PKCE, token ngắn hạn,
   phân quyền theo permission + dữ liệu; không đưa `ui.publish`/`ui.preview` xuống client thường.
6. **Chưa tích hợp DevExpress thật**: `rendererHints.devexpress` đã được bảo vệ trong registry/gate nhưng
   renderer WinForms PoC dùng control chuẩn; adapter DevExpress (`GridControl`, `LookUpEdit`,
   `DXErrorProvider`) là bước triển khai theo báo cáo nền.
7. **IdempotencyKey chưa dedup**, store in-memory 40.000 dòng, offline chỉ đọc, chưa có admin UI
   (thao tác draft/publish/rollback/revoke qua API/curl hoặc có thể bổ sung màn hình quản trị sau).
8. **Không đo RAM/CPU/startup WebView2**; mọi số thời gian ở trên chỉ để tham khảo khi demo localhost.

## 9. Kết luận kỹ thuật

Phương án tối ưu cho bối cảnh hiện tại là **schema khai báo trung lập + registry/API contract gate ở
server + vòng đời version có kiểm soát + capability negotiation + renderer mỏng đọc semantic props và
hint theo namespace**. Nó giữ được UI WinForms/DevExpress hiện có (không rewrite, không đổi trải nghiệm
người dùng), cho phép triển khai từng màn hình theo schema, đồng thời chặn được hai rủi ro lớn nhất:
client cũ nhận UI không tương thích và UI/API lệch DTO. Phần còn thiếu để lên production là hạ tầng
lưu trữ/audit, xác thực thật, sinh contract tự động và tích hợp DevExpress — không phải thay đổi lại
kiến trúc đã chọn.
