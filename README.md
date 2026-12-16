# SDUI PoC — Server-Driven UI cho ERP WinForms/Web

PoC kèm báo cáo nghiên cứu khả thi tại [`bao-cao-sdui-erp.md`](bao-cao-sdui-erp.md).

Mục tiêu: chứng minh **một UI Definition JSON duy nhất** (`samples/material-list.page.json` — trang "Danh mục vật tư") được render trên **hai renderer**:
- **Web Renderer** (vanilla JS trong `wwwroot/`, chạy trên trình duyệt);
- **Desktop Renderer** WinForms biên dịch cho **.NET Framework 4.6.2 / C# 6** (dùng control chuẩn WinForms thay cho DevExpress vì môi trường không cài assembly DevExpress).

Server (ASP.NET Core `net10.0`) đóng vai trò BFF + UI Management runtime: session, definition (ETag/304), query phân trang trên 40.000 bản ghi in-memory, lookup, action CRUD, phân quyền theo người dùng demo, kiểm tra version, optimistic concurrency. Không có mã C#/JS nào từ server được thực thi.

## Cấu trúc

```text
.
├── bao-cao-sdui-erp.md                 Báo cáo nghiên cứu 14 mục (tiếng Việt)
├── schemas/ui-definition.schema.json   JSON Schema 2020-12 cho UI Definition
├── samples/material-list.page.json     UI Definition mẫu (mds.materials.list@1.0.0)
└── sdui-poc/
    ├── SduiPoC.sln
    ├── samples/material-list.page.json  (bản copy dùng khi chạy server)
    ├── src/
    │   ├── Sdui.Contracts/              DTO dùng chung (netstandard2.0, C# 6)
    │   ├── SduiPoC.Server/              Server net10.0 + wwwroot web renderer
    │   └── SduiPoC.WinForms/            Shell WinForms net462/C# 6
    └── tests/
        ├── SduiPoC.CompatCheck/         Console kiểm chứng tự động trên net462
        ├── smoke-test.mjs               Smoke test API + web data flow (Node 18+)
        └── compat-report.txt            Kết quả CompatCheck gần nhất (22/22 PASS)
```

## Yêu cầu môi trường

- .NET SDK 10 hoặc 11 (đã build bằng SDK 11.0.101; server target `net10.0`, WinForms/CompatCheck target `net462` với package `Microsoft.NETFramework.ReferenceAssemblies`).
- Node.js 18+ (cho `smoke-test.mjs`).
- Trình duyệt hiện đại (cho Web Renderer).

## Chạy & kiểm chứng

```bash
cd sdui-poc

# 1. Build
dotnet build SduiPoC.sln

# 2. Chạy server (cổng 5080)
dotnet run --project src/SduiPoC.Server --urls http://localhost:5080

# 3. Web Renderer: mở http://localhost:5080/ (chọn user admin / editor / viewer)

# 4. Smoke test API + web (cần server đang chạy)
node tests/smoke-test.mjs http://localhost:5080

# 5. Kiểm chứng Desktop Renderer trên .NET Framework 4.6.2 / C# 6
tests/SduiPoC.CompatCheck/bin/Debug/net462/SduiPoC.CompatCheck.exe http://localhost:5080 tests/compat-report.txt

# 6. Chạy shell WinForms tương tác (tham số: baseUrl, demoUser)
src/SduiPoC.WinForms/bin/Debug/net462/SduiPoC.WinForms.exe http://localhost:5080 editor

# 7. Validate UI Definition bằng JSON Schema (từ thư mục gốc)
npx --yes ajv-cli@5 validate -s schemas/ui-definition.schema.json -d samples/material-list.page.json --spec=draft2020 --strict=false
```

Người dùng demo (header `X-Demo-User`, chỉ dùng cho PoC):
- `admin`: `material.read`, `material.create`, `material.edit`, `material.delete`
- `editor`: `material.read`, `material.create`, `material.edit`
- `viewer`: `material.read`

## Kết quả kiểm chứng đã chạy

- `dotnet build SduiPoC.sln`: thành công, 0 warning, 0 error.
- `smoke-test.mjs`: **46/46 PASS** (gồm 401/403/404/409/422, phân trang 40.000 dòng, clamp pageSize 5000→200, ETag/304, CRUD, trùng mã, concurrency, version conflict, dọn dữ liệu test về 40.000).
- `CompatCheck` (net462/C# 6, CLR 4.0.30319.42000): **22/22 PASS**, exit code 0.
- Web Renderer kiểm tra qua trình duyệt: tải 50 dòng; viewer ẩn cả 3 nút; editor thấy Thêm/Sửa, ẩn Xóa; thêm mới có validate hai phía; trùng mã báo lỗi inline; xóa có xác nhận; pager cập nhật 40.000 → 40.001 → 40.000.
- JSON Schema: file mẫu hợp lệ; thêm field `"script"` vào node bị từ chối (`additionalProperties`).

Số đo PoC (client-side, localhost, in-memory — không phải benchmark production):
- Definition: 6.122 bytes; lần 2 với `If-None-Match`: HTTP 304, 0 byte body.
- Query 50 dòng: 9.992 bytes / 13,6 ms; 200 dòng: 39.681 bytes / 11,3 ms; 5 dòng lần đầu: 1.087 bytes / 60,1 ms.
- WinForms net462 tải trang + 50 dòng: khoảng 51–72 ms ở các lần chạy.

## Hạn chế PoC

- Chưa tích hợp DevExpress thật (không có assembly trong môi trường build); ánh xạ DevExpress nằm trong báo cáo (mục 5.2, 11.6).
- Xác thực demo bằng header; chưa có OAuth 2.0/OIDC + PKCE; chưa có phân quyền theo dữ liệu.
- Store in-memory 40.000 dòng; chưa có SQL Server, chưa dedup `IdempotencyKey`.
- Web renderer dùng vanilla JS để chứng minh schema (production đề xuất React + Ant Design).
- Chưa có benchmark RAM/CPU/startup WebView2; chưa có publish/rollback admin UI; offline chỉ đọc.
