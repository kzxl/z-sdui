# Báo cáo nghiên cứu khả thi: Nền tảng Server-Driven UI cho ERP WinForms/Web

**Phiên bản:** 1.0 — **Ngày:** 16/12/2026
**Phạm vi:** MDS, MLG2, RAF, MOP (WinForms/.NET Framework 4.6.2/DevExpress 24.2 + ASP.NET Web API/SQL Server)
**Tài liệu kèm theo:** PoC trong [`sdui-poc/`](sdui-poc/), schema trong [`schemas/ui-definition.schema.json`](schemas/ui-definition.schema.json), ví dụ trong [`samples/material-list.page.json`](samples/material-list.page.json).

> **Quy ước bằng chứng.** Trong toàn báo cáo:
> - `[NGUỒN]` = số liệu/khẳng định lấy từ tài liệu chính thức (có liên kết tham khảo ở cuối báo cáo).
> - `[ĐO POC]` = số đo thực tế trong môi trường PoC cục bộ (ghi rõ điều kiện đo, không đại diện cho production).
> - `[ƯỚC LƯỢNG]` = nhận định kiến trúc/kinh nghiệm, không phải benchmark.
> Đánh giá `++ / + / 0 / - / --` trong bảng so sánh là **đánh giá kiến trúc dựa trên tài liệu**, không phải số đo hiệu năng.

---

## 1. Executive Summary

### 1.1 Câu trả lời ngắn cho câu hỏi cuối cùng

**Có — nhưng chỉ khả thi có điều kiện (conditionally feasible), không khả thi theo cách diễn đạt tuyệt đối.**

Có thể xây dựng một lớp giao diện tập trung, trong đó:
- **UI Definition khai báo dạng JSON** được quản lý trên server, dùng chung cho nhiều ERP và cho cả Web lẫn WinForms;
- **Business logic, quyền, validation, API mapping nằm ở backend dùng chung** (không nằm trong UI Definition);
- **Web Renderer** (đề xuất React + Ant Design) và **Desktop Renderer** (WinForms + DevExpress, khởi đầu trên .NET Framework 4.6.2/4.8.1 với DevExpress 24.2) cùng render **một UI Definition duy nhất** cho lớp màn hình CRUD/danh sách/form/grid;
- Client không cần cài lại khi UI thay đổi, chỉ tải version mới của definition.

**Không khả thi / không nên làm** nếu hiểu mục tiêu là:
1. **Mọi màn hình của 4 ERP, kể cả màn hình phức tạp** (master-detail nhiều tầng, pivot, scheduler, biểu đồ đặc thù, báo cáo, wizard phức tạp) đều được mô tả hết bằng một schema và render tự động — chi phí thiết kế schema và hai renderer sẽ vượt lợi ích;
2. **Mọi máy khách, kể cả Windows 7**, chạy được Desktop Shell hiện đại tải UI từ server: .NET 10/11 không hỗ trợ Windows 7 [S3]; WebView2 Runtime trên Windows 7 bị đóng băng ở bản 109, không còn bản vá bảo mật [S9]; DevExpress/.NET hiện đại cũng không còn hỗ trợ Win7;
3. **"Một shell nhỏ duy nhất"** thay thế hoàn toàn WinForms/DevExpress ngay lập tức mà không cần phát triển song song hay đụng tới các màn hình cũ;
4. Server gửi **C# hoặc JavaScript tùy ý** để client thực thi — điều này bị loại từ thiết kế vì lý do bảo mật.

### 1.2 Các phát hiện chính

| # | Phát hiện | Loại bằng chứng |
|---|---|---|
| 1 | **.NET 9 và .NET 8 đều hết hỗ trợ ngày 10/11/2026**; .NET 10 LTS (hỗ trợ đến 14/11/2028) là đích đến hợp lý, không phải .NET 9. | [NGUỒN] [S2] |
| 2 | **.NET Framework 4.6.2 hết hỗ trợ ngày 13/01/2027** — chỉ còn khoảng 1 tháng từ ngày báo cáo. Cần nâng lên .NET Framework 4.8.1 (cập nhật tại chỗ) cho các app cũ hoặc chuyển dần sang .NET 10. | [NGUỒN] [S1][S12] |
| 3 | **.NET 10 chỉ hỗ trợ Windows 10 bản LTSC/Enterprise (21H2, 1809, 1607) và Windows 11**; Windows 10 22H2 phổ thông và Windows 7/8.1 không nằm trong danh sách hỗ trợ chính thức của .NET 10. | [NGUỒN] [S3] |
| 4 | **Windows 10 kết thúc hỗ trợ 14/10/2025**; ESU doanh nghiệp tối đa 3 năm; ESU người dùng cá nhân đến 12/10/2027. Edge/WebView2 vẫn cập nhật trên Windows 10 22H2 đến ít nhất 10/2028 nhưng điều đó không làm .NET 10 hỗ trợ chính thức Windows 10 22H2. | [NGUỒN] [S5][S6][S7][S3] |
| 5 | **DevExpress v24.2 hỗ trợ tối thiểu .NET Framework 4.6.2 và .NET 8**; từ **v26.2+, DevExpress yêu cầu tối thiểu .NET 10 + Visual Studio 2026** cho các nền tảng .NET mới, trong khi nhánh .NET Framework 4.6.2 vẫn giữ nguyên (VS 2022). | [NGUỒN] [S12][S13] |
| 6 | **WebView2 là giải pháp khả thi cho lớp web nhúng trên Windows 10/11** (Evergreen tự cập nhật hoặc Fixed Version >250 MB, không chạy từ UNC, không tự cập nhật), nhưng **không phải lựa chọn an toàn cho Windows 7** vì bản 109 bị đóng băng, không còn security update. | [NGUỒN] [S8][S9] |
| 7 | **Đã chứng minh bằng PoC**: cùng file [`material-list.page.json`](samples/material-list.page.json) được render bởi Web Renderer (vanilla JS, chạy trong trình duyệt) và Desktop Renderer WinForms **biên dịch cho net462 / C# 6** (control chuẩn thay cho DevExpress). Không có mã C#/JS nào từ server được thực thi. | [ĐO POC] |
| 8 | **Kiểm thử PoC đạt**: 46/46 check API + web renderer; 22/22 check trên .NET Framework 4.6.2 thật (CompatCheck); JSON Schema 2020-12 chấp nhận file mẫu và từ chối field `script` lạ. | [ĐO POC] |
| 9 | **40.000 dòng không bao giờ được gửi một lần**: PoC seed 40.000 vật tư, mọi query đều phân trang phía server; response 50 dòng ≈ 9.992 bytes, 200 dòng ≈ 39.681 bytes trên localhost. | [ĐO POC] |
| 10 | **Mua sẵn (XAF) hoặc nền tảng low-code/form-builder** là các lựa chọn thay thế cần cân nhắc, nhưng XAF tự sinh UI từ business model (không phải cơ chế server đẩy JSON và giữ DevExpress WinForms cũ), còn form-builder không giải quyết grid/DevExpress/ERP desktop. | [NGUỒN] [S14][S15] |

### 1.3 Khuyến nghị

1. **Chọn mô hình Hybrid C (một UI Definition — hai renderer) cho phạm vi hẹp**: các màn hình CRUD/danh sách/form có cấu trúc tương tự Danh mục vật tư. Dùng backend ASP.NET Core **.NET 10 LTS** làm BFF + UI Management module (modular monolith trước, chưa tách microservice) [S2][S13].
2. **Web Renderer** với React + Ant Design (PoC dùng vanilla JS để chứng minh schema, không có nghĩa production nên viết lại bằng vanilla JS).
3. **Desktop Renderer** dùng WinForms + DevExpress:
   - **Giai đoạn chuyển tiếp:** giữ .NET Framework 4.6.2/.NET 4.8.1 + DevExpress 24.2 để chạy cạnh các màn hình hiện hữu; xử lý mốc EOL 4.6.2 (13/01/2027) bằng nâng cấp tại chỗ lên 4.8.1 và/hoặc chuyển dần các module mới sang .NET 10 + DevExpress ≥ v26.2 [S1][S12][S13].
   - **Không đưa schema vào các màn hình đặc thù DevExpress** khi chưa có nhu cầu thực tế; giữ màn hình native/DevExpress hiện có và chỉ migrate dần các màn hình đủ điều kiện.
4. **Không gửi mã thực thi từ server.** Chỉ JSON khai báo, component đã đăng ký, event/action ID trong allowlist, validator allowlist, predicate có cấu trúc; API mapping và handler nằm ở server.
5. **Windows 7:** không đưa vào phạm vi shell hiện đại. Phương án cầu nối: RemoteApp/RDS cho máy Win7 (có chi phí RDS CAL, phụ thuộc mạng) hoặc nâng cấp OS; các app net462/DevExpress 24.2 native hiện có vẫn có thể chạy desktop renderer đơn giản nếu không dùng WebView2.
6. **Triển khai theo giai đoạn 0→4** (mục 13), có tiêu chí go/no-go rõ ràng; **không viết lại toàn bộ ERP**.

### 1.4 Thẻ điểm mức khả thi

| Kịch bản | Kết luận | Lý do chính |
|---|---|---|
| Lớp UI khai báo dùng chung cho màn hình CRUD/grid/form, chạy trên Win10 LTSC/Win11 + trình duyệt hiện đại | **Khả thi** | Schema + registry + BFF giải quyết được; PoC đã chứng minh hai renderer dùng cùng định nghĩa. |
| Một shell nhỏ duy nhất thay thế toàn bộ WinForms/DevExpress của 4 ERP, không phát triển song song | **Không khả thi / không nên** | Màn hình phức tạp không mô tả hết bằng schema; rủi ro renderer divergence; chi phí vượt lợi ích; Win7 bị loại. |
| Toàn bộ khách hàng gồm Windows 7 dùng WebView2/Blazor Hybrid/.NET 10 | **Không khả thi** | .NET 10 không hỗ trợ Win7; WebView2 bản cuối là 109, không còn security update; Blazor Hybrid cần .NET hiện đại [S3][S9][S19]. |
| Windows 7 tiếp tục dùng app WinForms/DevExpress native cũ hoặc RemoteApp, chuyển đổi dần | **Khả thi như phương án cầu nối** | Giữ tương thích cũ; RemoteApp tập trung triển khai nhưng cần RDS CAL và mạng [S25][S26]. |

---

## 2. Feasibility Analysis

### 2.1 Giả định và phạm vi phân tích

- Hệ thống hiện tại: WinForms, runtime .NET Framework 4.6.2, DevExpress 24.2, backend ASP.NET Web API, SQL Server; 4 ERP độc lập MDS, MLG2, RAF, MOP; khách hàng có Windows 7 và Windows 10/11.
- Mục tiêu: giảm công sức cài đặt/cập nhật/triển khai trên từng client; cho phép thay đổi UI/module trên server; một module chạy trên Web, WinForms Desktop, có thể Mobile sau này; **chia sẻ UI Definition và business logic, không nhất thiết chung renderer**.
- Giả định phương án backend đích là **.NET 10 LTS** thay cho ".NET 9": tại thời điểm 16/12/2026, .NET 9 (và .NET 8) đã hết hỗ trợ từ 10/11/2026, còn .NET 10 LTS hỗ trợ đến 14/11/2028 [S2].
- Các ước lượng chi phí/thời gian trong báo cáo đều là `[ƯỚC LƯỢNG]` và cần được hiệu chỉnh sau Phase 0.

### 2.2 Thúc ép về vòng đời nền tảng (platform lifecycle)

| Thành phần | Sự thật [NGUỒN] | Hệ quả cho thiết kế |
|---|---|---|
| .NET Framework 4.6.2 | Hết hỗ trợ **13/01/2027** [S1]. .NET Framework 4.6.1 trở xuống đã retired 26/04/2022; 4.8/4.8.1 không có ngày kết thúc cố định [S1]. | Không thể là nền tảng dài hạn cho renderer/backend mới. Có thể nâng cấp tại chỗ lên 4.8.1; DevExpress 24.2 .NET Framework assemblies chạy được trên 4.8.1 [S12]. |
| .NET 8 / .NET 9 | Hỗ trợ kết thúc **10/11/2026** [S2]. | Không chọn .NET 8/9 làm đích. |
| .NET 10 LTS | Phát hành 11/11/2025; hỗ trợ đến **14/11/2028**; .NET 11 là STS đến 14/11/2028 [S2]. | Đích backend và desktop mới. |
| Windows hỗ trợ .NET 10/11 | Windows 11; **Windows 10 chỉ bản LTSC/Enterprise (21H2, 1809, 1607)**; Windows Server 2012+; Windows 8.1 ❌; Windows 7 SP1 ESU ❌. "Không còn phiên bản .NET nào hỗ trợ Windows 7 và 8.1; bản cuối là .NET 6, kết thúc 12/11/2024" [S3]. | Windows 10 22H2 phổ thông và Windows 7 không chạy .NET 10 officially. Cần kế hoạch OS. |
| Windows 10 | Kết thúc hỗ trợ 14/10/2025; doanh nghiệp ESU tối đa 3 năm; người dùng ESU đến 12/10/2027 [S5][S6]. | Không thể coi Win10 22H2 là nền tảng lâu dài; LTSC/Win11 là đích. |
| Edge / WebView2 Runtime trên Win10 22H2 | Tiếp tục nhận cập nhật **đến ít nhất tháng 10/2028**, không cần ESU [S7]. | Nếu chỉ xét trình duyệt nhúng, WebView2 còn dùng được trên Win10 22H2; nhưng host .NET 10 thì không được hỗ trợ chính thức trên bản không-LTSC. Host .NET Framework 4.8.1 + WebView2 là khả thi về kỹ thuật. |
| WebView2 trên Windows 7/8/8.1 | Edge 109 và WebView2 Runtime **109 là bản cuối hỗ trợ**; WebView2 SDK 1.0.1519.0+ không còn hỗ trợ; bản ≤109 "không nhận tính năng mới, bản vá bảo mật hay sửa lỗi" [S9]. | Không dùng WebView2 cho Win7. Fixed version >109 không chạy trên Win7 [S8][S9]. |
| DevExpress | v24.2: tối thiểu .NET 8 và .NET Framework 4.6.2 [S12]. v26.2+: tối thiểu **.NET 10 + VS 2026** cho .NET-based, .NET Framework 4.6.2 không đổi + VS 2022 [S13]. | Chuyển WinForms lên .NET 10 cần nâng DevExpress ≥ v26.2 và VS 2026. Giữ DevExpress 24.2 + net462/4.8.1 là cầu nối ngắn hạn. |
| Blazor Hybrid | Razor components chạy in-process trên thiết bị, render qua WebView nhúng; yêu cầu .NET hiện đại (tutorial dùng `Microsoft.AspNetCore.Components.WebView.WindowsForms`, .NET 10) [S19][S20]. | Không dùng cho net462/Win7. Là lựa chọn cho app .NET 10 mới trên Win10 LTSC/Win11. |

### 2.3 Đánh giá khả thi theo khía cạnh kỹ thuật

| Khía cạnh | Khả thi? | Phân tích |
|---|---|---|
| **UI Definition dùng chung** | Có | JSON khai báo + JSON Schema 2020-12 + publish gate kiểm tra ngữ nghĩa. PoC đã định nghĩa trang Danh mục vật tư với toolbar, grid, form, action, validator, permission; cùng một file chạy trên hai renderer [ĐO POC]. |
| **Không gửi code thực thi** | Có | Mọi thứ client làm là: gọi session, tải definition, dựng control từ registry, gọi query/lookup/action theo **ID**. Server ánh xạ action → handler (trong PoC là `switch` theo action ID), không nhận URL/SQL từ client. Schema `additionalProperties:false` chặn field lạ như `script`. |
| **Web + WinForms cùng definition** | Có, trong phạm vi lớp CRUD/grid/form | Đã chứng minh với trang Danh mục vật tư: Web (DOM + fetch) và WinForms (`ShellForm` dựng `FlowLayoutPanel`, `DataGridView`, `FormDialog`) cùng đọc `mds.materials.list@1.0.0`. DevExpress chưa được compile trong môi trường này (không có assembly) — ánh xạ được thiết kế tương ứng 1-1 (mục 5, mục 11.6). |
| **Grid 40.000 dòng** | Có, nếu phân trang phía server | Không gửi 40.000 dòng; PoC seed 40.000 dòng và chỉ trả 50/200 dòng mỗi trang [ĐO POC]. Với SQL Server production cần index, projection, keyset pagination cho deep paging [S29]; DevExpress Server Mode là tùy chọn cho lưới native lớn [S16]. |
| **Bảo mật** | Có, nếu tuân thủ nguyên tắc | Phân quyền kiểm tra ở server mỗi request (OWASP) [S28]; UI chỉ ẩn/hiện cho UX. Xác thực OAuth 2.0/OIDC + PKCE qua trình duyệt hệ thống theo RFC 8252 [S27]. Không lưu secret trong app native. |
| **Offline** | Có giới hạn | PoC: cache UI Definition theo `(pageId, version)` + ETag, khi mất mạng dùng definition đã cache và **chỉ đọc**; không hỗ trợ ghi offline (tránh tranh chấp dữ liệu phức tạp). |
| **Custom components** | Có, có kiểm soát | Component custom là binary cài cục bộ, ký số, đăng ký theo tên/version, allowlist theo tenant; **không tải DLL/JS từ server definition**. |
| **Rollback & versioning** | Có | Version bất biến (SemVer [S30]); con trỏ active version theo trang/tenant; rollback = trỏ lại version cũ; client chỉ tải version được session chỉ định. |
| **Windows 7** | Không cho stack hiện đại | Chỉ còn khả thi với app native net462/DevExpress 24.2 hiện hữu (không WebView2) hoặc RemoteApp/RDS; cần nâng cấp OS để dùng WebView2/Blazor/.NET 10 [S3][S9]. |
| **Hiệu năng** | Chưa kết luận toàn diện | PoC chỉ đo localhost/in-memory [ĐO POC]; chưa đo RAM/CPU/startup của WebView2/DevExpress trên máy thật. Cần benchmark Phase 0/2 (mục 9) trước khi chốt ràng buộc phi chức năng. |
| **Chi phí bảo trì** | Rủi ro trung bình–cao | Phải duy trì schema, publish gate, hai renderer, component registry, test hồi quy đa này; đổi lại giảm triển khai lặp lại. Chỉ hợp lý nếu số màn hình đủ điều kiện đủ nhiều và được tái sử dụng giữa 4 ERP. |

### 2.4 So sánh với các giải pháp thay thế (buy vs build)

| Phương án | Bản chất | Ưu điểm cho bối cảnh | Hạn chế / lý do không chọn làm chính |
|---|---|---|---|
| **Tự xây SDUI schema + 2 renderer (đề xuất)** | UI Definition JSON + registry + BFF + Web/WinForms renderer | Giữ business logic tập trung; giữ DevExpress cho WinForms; một định nghĩa cho web và desktop; kiểm soát bảo mật/không mã thực thi; có thể rollout từng màn hình. | Chi phí xây dựng/duy trì schema + 2 renderer; không phủ màn hình phức tạp; cần kỷ luật versioning/test. |
| **DevExpress XAF** | Framework low-code của DevExpress tự sinh UI WinForms và ASP.NET Core Blazor từ business model (EF Core/XPO) [S14][S15] | Tận dụng DevExpress; giảm code UI thủ công; một business model cho WinForms + Blazor. | Là mô hình "model-driven" gắn chặt XAF/XPO/Entity Framework và license DevExpress; **không phải** cơ chế server đẩy JSON xuống shell hiện hữu; thay đổi kiến trúc/lock-in lớn; muốn Web + WinForms đều dùng XAF thường phải viết lại business layer; WinForms mới của XAF cũng không giải quyết Win7 + .NET hiện đại. Đáng đánh giá thử nhưng không thay thế trực tiếp cho 4 ERP hiện hữu. |
| **Form builder / SDUI open-source (JSON Forms, Form.io, SurveyJS…)** | Render form từ JSON schema (thường React) | Nhanh cho form đơn giản; cộng đồng, có sẵn renderer web. | Tập trung vào form, không phải ERP grid/toolbar/action/permission/DevExpress; renderer mobile/desktop .NET hạn chế; vẫn phải tự làm BFF, phân quyền, versioning, grid. Có thể học hỏi ý tưởng schema, không phù hợp làm nền tảng chính cho WinForms/DevExpress. |
| **Viết lại hoàn toàn sang Web (React/Angular) + PWA** | Thay WinForms bằng web app | Một codebase web; mobile dễ; cập nhật tập trung. | Viết lại toàn bộ ERP — vi phạm nguyên tắc không rewrite; Win7 trình duyệt đóng băng (Chromium 109) [S9][S21]; mất lợi thế DevExpress/Windows API; rủi ro dự án rất cao. |
| **RemoteApp / RDS** | Chạy ứng dụng trên server, stream xuống client Win7/Win10 | Tập trung triển khai/cập nhật; Win7 vẫn dùng được app .NET Framework hiện tại; không sửa app. | Cần RDS CAL (per-user/per-device) [S26], hạ tầng server, mạng ổn định; độ trễ hiển thị; **không phải** SDUI, không giải quyết tách UI/business; chi phí bản quyền/hạ tầng. Phù hợp làm cầu nối Win7. |
| **Mua/license nền tảng low-code ngoài** | Nền tảng BPM/low-code | Có thể nhanh cho một số màn hình. | Lock-in, chi phí license nhiều năm, khó tích hợp DevExpress/WinForms/SQL Server hiện hữu, rủi ro bảo mật dữ liệu ERP. |

**Kết luận buy-vs-build:** Tự xây một **lớp SDUI tối giản** là hợp lý nếu chấp nhận phạm vi hẹp (CRUD/grid/form). XAF là lựa chọn thay thế đáng để PoC song song ở Phase 0 nếu lãnh đạo muốn giảm code UI thay vì giữ schema trung lập; nhưng không nên triển khai XAF song song với lớp SDUI (tránh over-engineering hai framework).

### 2.5 Phân tích 12 vấn đề kiến trúc (tóm tắt — chi tiết ở các mục sau)

| # | Vấn đề | Giải pháp trong thiết kế | Bằng chứng / mục |
|---|---|---|---|
| 1 | **Server cập nhật UI không cần cài lại client** | UI Definition lưu trên server theo version; session trả `version` + `definitionUrl`; client tải definition mới (ETag/304) và render lại; không rebuild app. | Mục 4.4, 7.2; PoC: definition tải từ `/api/ui/definitions/...` [ĐO POC] |
| 2 | **Hỗ trợ nhiều phiên bản UI Runtime** | `compatibility.minRuntime` (web/winforms) + `requiredComponents[{name,minVersion}]`; server chọn version tương thích với runtime; client gửi version runtime trong session (đề xuất); Semantic Versioning. | Mục 5.1, 6.3, 10; [S30] |
| 3 | **Kiểm soát truy cập cả UI lẫn Backend** | UI dùng `visibleWhen`/permission chỉ để UX; **mọi endpoint và action đều kiểm tra quyền phía server** (deny by default, validate mỗi request). | Mục 8.3; [S28]; PoC: viewer/editor bị 403 khi gọi action không được phép [ĐO POC] |
| 4 | **UI Definition không chứa business logic nhạy cảm** | Definition chỉ chứa bố cục, component, nhãn, validator khai báo, tham chiếu `operation`/`action` ID; không có SQL, URL API, công thức giá/thuế, mã thực thi. Business logic nằm ở server; definition được coi là tài liệu công khai (có thể cache). | Mục 6.1, 6.2, 8.1 |
| 5 | **Xử lý event/callback** | UI chỉ khai báo `action` ID (openForm/command); event allowlist (click, submit, selection, sort, page) → client gửi `ActionRequest`/`QueryRequest` cho runtime endpoint; server ánh xạ action → handler/API và trả `refresh` theo node ID. Không có callback URL/expression. | Mục 5.3, 7.5, 7.6; PoC: `material.submitCreate` → refresh `materialsGrid` |
| 6 | **Hỗ trợ Custom Components** | Component registry hai tầng: server registry (khai báo) + client registry (cài đặt cục bộ). Custom component là DLL/assembly ký số, version rõ ràng, allowlist tenant; fallback nếu thiếu; **không tải binary/script từ server**. | Mục 5.4 |
| 7 | **Cache UI khi offline** | Tách cache definition bất biến (theo version, ETag, cache private/immutable) khỏi session (`no-store`); client cache đĩa/localStorage; mất mạng → dùng definition đã cache, chỉ đọc. | Mục 7.7; PoC: cache file + ETag/304 trong WinForms client; web dùng localStorage |
| 8 | **Không reload toàn bộ UI khi chỉ một component đổi** | Action response có `refresh:[nodeId...]`; renderer chỉ gọi lại dataSource và cập nhật đúng vùng đó (PoC: chỉ tbody + pager của grid, không dựng lại toolbar/trang). | Mục 7.6; `OnSuccess.refresh`; PoC web: tạo/xóa xong chỉ grid/pager cập nhật |
| 9 | **Rollback UI khi lỗi** | Version bất biến (không sửa nội dung version đã phát hành) [S30]; triển khai theo con trỏ `activeVersion`/kênh canary; rollback = đổi con trỏ về version cũ; definition gắn hash SHA-256/ETag để kiểm tra toàn vẹn. | Mục 4.5, 6.4, 13 |
| 10 | **Quản lý module dùng chung nhiều ERP** | `module` + namespace ID (`mds.materials.list`), kho definition theo module, registry component dùng chung, permission theo module; module chỉ dùng chung khi thực sự giống nhau, phần khác biệt tách bằng page/version/tenant. | Mục 4.2, 6.1, 13 |
| 11 | **Kiểm soát tương thích UI Definition ↔ API** | SemVer cho definition; client gửi `definitionVersion` trong mọi request runtime; server trả `409 UI_VERSION_CONFLICT` khi lệch; publish gate kiểm tra action handler tồn tại, field/dataSource/form/validator hợp lệ; hợp đồng API có version + contract test khi publish. | Mục 7.8, 6.5; PoC: query version sai → 409; startup fail-fast nếu thiếu handler |
| 12 | **Grid lớn ~40.000 dòng** | Phân trang phía server (`pageSize`/`maxPageSize`, clamp 200), sắp xếp allowlist, projection cột cần dùng, index + tie-breaker duy nhất; cân nhắc keyset pagination cho deep paging; DevExpress Server/Instant Feedback cho lưới native nếu cần; không trả toàn bộ 40.000 dòng. | Mục 9.4; [S29][S16]; PoC: 40.000 seed, chỉ trả ≤200 dòng/trang [ĐO POC] |

### 2.6 Kết luận khả thi

Khả thi về mặt kỹ thuật cho **lớp UI CRUD/grid/form dùng chung trên nền tảng được hỗ trợ (Win10 LTSC, Win11, trình duyệt hiện đại)**; **không khả thi** cho mục tiêu "mọi màn hình, mọi thiết bị, kể cả Win7, chỉ bằng một shell nhỏ". Yếu tố quyết định thành bại không phải công nghệ render mà là: (a) kỷ luật phạm vi (chỉ migrate màn hình đủ điều kiện), (b) nền tảng OS/.NET/DevExpress được nâng cấp đúng lộ trình, (c) kiểm soát bảo mật và versioning chặt.

---

## 3. Technology Comparison

### 3.1 Phương pháp và chú giải

- Các tiêu chí bắt buộc: **RAM, CPU, Startup, Network, Windows 7, Windows 10/11, DevExpress, Offline, Security, Deployment, Extensibility, Maintenance**; bổ sung **Chi phí & licensing** để phản ánh chi phí dài hạn.
- Đánh giá `++` (rất tốt) → `--` (rất kém) là **đánh giá định tính dựa trên kiến trúc/tài liệu**, không phải benchmark. Nơi có số liệu cứng, ghi rõ nguồn; nơi không có, ghi `[ƯỚC LƯỢNG]`.
- Không có số đo RAM/CPU/startup cho WebView2, Electron hay DevExpress trong môi trường này; báo cáo không bịa số MB/ms. Các con số duy nhất được trích là từ tài liệu (ví dụ Fixed Version >250 MB [S8]) hoặc đo PoC (nhãn `[ĐO POC]`).

Các phương án được so sánh:
- **A. WinForms + WebView2**: shell WinForms nhúng WebView2, tải web UI (React/AntD) từ server.
- **B. SDUI + Native WinForms renderer**: server trả JSON, client dựng control WinForms/DevExpress.
- **C. Hybrid UI renderer**: một UI Definition, hai renderer Web (React+AntD) và Desktop (WinForms+DevExpress) — **đề xuất**.
- **D1. Blazor Hybrid**: Razor components chạy in-process, render qua `BlazorWebView`/WebView2.
- **D2. Electron**: Chromium + Node đóng gói.
- **D3. Tauri / Photino.NET**: WebView hệ điều hành (WebView2 trên Windows) + backend Rust/.NET.
- **D4. Avalonia**: UI desktop đa nền tảng kiểu XAML.
- **D5. RemoteApp/RDS**: stream app từ server.
- **D6. PWA**: web app cài như app, service worker offline.
- **D7. XAF**: framework metadata-driven của DevExpress (mua sẵn) — baseline buy-vs-build.

### 3.2 Bảng so sánh tổng hợp

| Tiêu chí | A. WinForms + WebView2 | B. Native WinForms SDUI | **C. Hybrid 2 renderer** | D1. Blazor Hybrid | D2. Electron | D3. Tauri / Photino.NET | D4. Avalonia | D5. RemoteApp/RDS | D6. PWA | D7. XAF |
|---|---|---|---|---|---|---|---|---|---|---|
| **RAM** | - (thêm tiến trình Chromium bên cạnh shell) [S10] | ++ (native, không thêm browser engine) | + (WinForms nhẹ; web phụ thuộc trình duyệt) | - (WebView2 in-process + .NET) [S19] | -- (đóng gói Chromium + Node mỗi app) [S21] | + (dùng WebView2 chung) | ++ (render native) | + (mỏng ở client, nặng ở server) | + (dùng trình duyệt sẵn có) | + (WinForms native; Blazor cần WebView) |
| **CPU** | 0 đến - (render DOM/JS + IPC) | ++ | + (native tốt; web tùy độ phức tạp) | 0 | - | 0 | + | + (phụ thuộc server + mạng) | 0 | + |
| **Startup** | 0 (khởi tạo WebView2 + tải UI) | ++ | + (native nhanh; web chậm hơn) | 0 | - | 0 | + | -- (kết nối RDS) | 0 (tải trang) | 0 |
| **Network** | 0 (cần mạng; có cache) | + (cần mạng cho data; definition cache được) | + (ETag/304; definition 6.122 bytes [ĐO POC]) | 0 | 0 | 0 | + | -- (stream hiển thị liên tục) | 0 | 0 |
| **Windows 7** | -- (WebView2 ≤109 đóng băng, không security update [S9]; .NET 10 không hỗ trợ [S3]) | ++ nếu giữ net462/4.8.1 + DevExpress 24.2 | ++ cho nhánh native net462; **--** cho web/nhánh .NET 10 | -- (cần .NET hiện đại [S19][S20]) | -- (Electron 23+ bỏ Win7 [S21]) | -- (phụ thuộc WebView2 109) | ❌ không nằm trong danh sách hỗ trợ [S24] | ++ (cầu nối Win7 hiệu quả) | -- (Chromium 109 là bản cuối [S9]) | ✅ nhánh WinForms cũ; ❌ nhánh Blazor mới |
| **Windows 10/11** | ++ (WebView2 cập nhật trên Win10 22H2 đến ≥10/2028 [S7]; .NET 10 chỉ LTSC/Win11 [S3]) | ++ (net462/4.8.1 mọi Win10/11; net10 cần dev hạ tầng & DevExpress ≥26.2 [S3][S13]) | ++ (chọn renderer theo OS) | + (Win10 LTSC/Win11) | + (Win10+) | + | + (Win10 22H2 x64 Tier 2 [S24]) | + | + | + |
| **DevExpress** | + (host WinForms vẫn dùng DevExpress; UI web không dùng control DevExpress) | ++ (GridControl, TextEdit, LookUpEdit, DateEdit, XtraForm, DXErrorProvider) | ++ (native side dùng trực tiếp DevExpress) | 0 (UI Blazor components, không phải WinForms controls) | 0 | 0 | -- (không dùng được DevExpress WinForms) | + (app cũ giữ nguyên) | + (không liên quan) | ++ (WinForms/Blazor XAF) |
| **Offline** | - (definition cache được; dữ liệu cần API/service worker) | + (cache definition + dữ liệu đã tải; chỉ đọc) | + (như B, kèm web cache) | 0 (phụ thuộc cách lưu dữ liệu) | + (có thể bundle offline nhưng data vẫn cần API) | 0 | + | -- (gần như không offline) | + (service worker cache) | + (XAF có offline/DataSync tùy phiên bản) |
| **Security** | + nếu cấu hình WebView2 đúng (tắt host object, kiểm origin, validate message [S11]) | ++ (bề mặt tấn công nhỏ, không chạy web code) | ++ (native ít rủi ro; web có CSP/XSS cần kiểm soát; không mã thực thi từ server) | + (cùng WebView2; cần kiểm soát host interop) | - (bề mặt Chromium+Node lớn, cập nhật thường xuyên) | 0 | + | + (dữ liệu tập trung ở server nhưng phiên RDS nhạy cảm) | + (phụ thuộc browser, CSP) | + (framework lớn, cần cấu hình phân quyền) |
| **Deployment** | 0 (cần WebView2 Runtime: Evergreen cài/ tự cập nhật hoặc Fixed >250 MB, không chạy UNC [S8]) | + (một exe/ClickOnce; DevExpress DLLs) | + (web không cần cài; desktop cài như hiện tại; definition tải từ server) | 0 (phụ thuộc WebView2 Runtime + .NET runtime) | - (installer lớn, cập nhật app theo bản Electron) | + (installer nhỏ, dùng WebView2) | + | ++ (chỉ cài RDS client; app ở server) | ++ (URL, không cài) | 0 |
| **Extensibility** | + (hệ sinh thái web lớn) | 0 (phụ thuộc bộ control/DevExpress; custom component phải viết C#) | ++ (Web ecosystem + control native; component registry 2 tầng) | + (component Razor tĩnh; dynamic UI vẫn phải tự xây [S19]) | + | + | 0 | 0 | + | 0 (theo khuôn XAF) |
| **Maintenance** | 0 (hai technology stack: .NET + JS web; WebView2 updates) | 0 (schema + renderer native; không có web) | - (schema + 2 renderer + test đa nền tảng; bù lại tái sử dụng definition) | 0 (một stack .NET; nhưng không dynamic SDUI sẵn có) | - (2 stack, version Electron/Chromium) | 0 (2 stack .NET + Rust/JS) | 0 | + (ít code client, app cũ giữ nguyên) | + (một codebase web) | + (ít code UI; nhưng lock-in XAF) |
| **Chi phí & licensing** | + (WebView2 miễn phí; DevExpress giữ nguyên) | + (không thêm license runtime) | + (AntD/React MIT; WebView2 miễn phí; DevExpress hiện hữu) | + (WebView2 miễn phí) | + (Electron MIT; ít nhất) | + (MIT; WebView2 miễn phí) | + (MIT) | - (RDS CAL theo user/device [S26] + hạ tầng) | + | 0 đến - (license DevExpress full XAF/Blazor có thể tăng) |

> Ghi chú: `✅`/`❌` trong cột Windows 7/Win10/11 diễn tả "có/không nằm trong hỗ trợ chính thức theo tài liệu", không phải đánh giá chung.

### 3.3 Phân tích theo từng nhóm công nghệ

#### A. WinForms + WebView2

- **Mô hình:** shell WinForms mỏng (có thể giữ đăng nhập/Windows API/single sign-on) nhúng `CoreWebView2`; Web Renderer (React + Ant Design) tải từ server; cầu nối JS↔C# bằng `PostWebMessageAsJson`/`WebMessageReceived` khi cần Windows API.
- **Điểm mạnh:** tận dụng kế hoạch web UI và DevExpress WinForms host; WebView2 Runtime được cập nhật trên Win10 22H2 đến ≥10/2028 [S7]; nhiều mức phân phối (Evergreen bootstrapper ~2 MB online, standalone offline, Fixed Version >250 MB không tự cập nhật, không chạy từ UNC/network, v120+ cần icacls cho unpackaged app trên Win10) [S8]; bảo mật tốt nếu tắt host object (`AreHostObjectsAllowed=false`), kiểm tra origin trước `PostWebMessageAsJson`/`ExecuteScript`, validate message, tránh proxy tổng quát, chạy host ở quyền không elevated [S11].
- **Điểm yếu:** thêm tiến trình Chromium (browser process + renderer + GPU/audio helpers; các instance cùng `CoreWebView2Environment`/user data folder thường chia sẻ process group) [S10] → RAM/CPU/startup cao hơn native về bản chất (không có số đo cụ thể trong tài liệu Microsoft; cấm bịa số MB); **không dùng được cho Windows 7** với bản cập nhật bảo mật [S9]; hai stack công nghệ (C# + JS web); nếu xây toàn bộ UI web từ đầu thì thực chất là rewrite web, không phải "một shell nhỏ".
- **Khi nào chọn:** các trang web-heavy/biểu mẫu phức tạp/màn hình mới trên Win10/Win11, hoặc khi muốn thống nhất code UI web cho cả browser và desktop trên nền tảng được hỗ trợ.

#### B. SDUI + Native WinForms Renderer

- **Mô hình:** server trả JSON khai báo; client dựng control native (`grid → DevExpress GridControl`, `textbox → TextEdit`, `select → LookUpEdit`, `date → DateEdit`, `form → XtraForm`, `button → SimpleButton`), dùng `DXErrorProvider` cho lỗi validate.
- **Điểm mạnh:** màn hình native hiệu năng tốt, không phụ thuộc browser engine; giữ tương thích WinForms/DevExpress và Windows 7 nếu biên dịch net462/4.8.1 + DevExpress 24.2; bảo mật ít bề mặt web; deploy giống app hiện tại.
- **Điểm yếu:** UI chỉ chạy WinForms (không có web miễn phí); phải tự xây renderer động (layout, binding, validation, event, vòng đời control) và duy trì với hai phiên bản DevExpress/.NET; schema vẫn không phủ hết màn hình phức tạp; **không đáp ứng yêu cầu "một module chạy cả Web lẫn Desktop"** trừ khi ghép với Web Renderer (thành C).

#### C. Hybrid UI Renderer (đề xuất)

- **Mô hình:** **một UI Definition trung lập renderer**; Web Renderer (React+AntD) và Desktop Renderer (WinForms+DevExpress) cùng tuân thủ một bộ component/event/validator allowlist; business logic dùng chung qua BFF.
- **Điểm mạnh:** đáp ứng yêu cầu Web + WinForms + có đường lên Mobile sau này (thêm renderer thứ ba nếu schema đủ trung lập); Native renderer giữ được DevExpress và Win7 cũ (nhánh net462/4.8.1) trong giai đoạn chuyển tiếp; Web renderer phục vụ trình duyệt và nền tảng mới; không mã thực thi từ server.
- **Điểm yếu & biện pháp:** nguy cơ **renderer divergence** (cùng definition nhưng hiển thị/hành xử khác nhau) → giảm bằng bộ semantic component tối thiểu, contract test dùng chung, golden JSON fixture, kiểm thử visual/regression; chi phí duy trì 2 renderer → giảm bằng cách chỉ hỗ trợ tập component nhỏ ban đầu và tận dụng cây component AntD/DevExpress.
- **Kết luận:** phù hợp nhất với bối cảnh 4 ERP có cả web lẫn WinForms, miễn là phạm vi bị giới hạn nghiêm ngặt (CRUD/grid/form).

#### D1. Blazor Hybrid

Razor components chạy native in-process và render vào WebView nhúng; không chạy trong browser, không dùng WebAssembly [S19]; tutorial WinForms dùng `Microsoft.AspNetCore.Components.WebView.WindowsForms` và `BlazorWebView` trên WebView2 [S20]. **Hạn chế:** chỉ chạy trên .NET hiện đại (không net462/Win7); bản thân Blazor không phải SDUI từ server — muốn render động từ JSON vẫn phải xây `DynamicComponent`/`RenderTreeBuilder` + registry, tức là vẫn phải làm schema/registry như C nhưng bị khóa vào .NET mới + WebView2. Phù hợp nếu sau này tách riêng app desktop mới trên Win11, không phải bước đi đầu tiên cho 4 ERP hiện hữu.

#### D2. Electron

Electron 22 (Chromium 108) là bản major cuối hỗ trợ Windows 7/8/8.1; Electron 23+ chỉ hỗ trợ Windows 10+ [S21]. Electron đóng gói Chromium + Node trong từng app → installer/RAM lớn hơn đáng kể so với native (định tính; cần đo nếu cân nhắc). Không tận dụng DevExpress WinForms, không hợp với shop .NET/WinForms và yêu cầu Win7. Loại.

#### D3. Tauri / Photino.NET

- **Tauri v2** dùng WebView2 trên Windows [S22] → thực chất cùng ràng buộc WebView2 (Win7 kẹt ở 109) và thêm toolchain Rust; không mạnh cho đội .NET/WinForms.
- **Photino.NET** là wrapper .NET cho Photino.Native, dùng WebView2 trên Windows; không hỗ trợ net462 và yêu cầu build Windows 10+ [S23] → không giải quyết Win7, không thay thế WinForms/DevExpress. Có thể dùng cho công cụ nội bộ nhỏ, không phải nền tảng ERP.

#### D4. Avalonia

Avalonia hỗ trợ Windows 11 24H2 (Tier 1), Win11 22H2 (Tier 2), Win10 22H2 x64 (Tier 2), các bản Win10/11 cũ hơn Tier 3; không có Windows 7 trong danh sách; desktop tối thiểu .NET 8 [S24]. Là UI framework native đa nền tảng nhưng **không dùng được DevExpress WinForms** bên trong → phải viết lại UI hiện hữu; trái nguyên tắc tận dụng DevExpress và không rewrite. Loại cho giai đoạn này; chỉ cân nhắc cho app mới nếu không cần DevExpress (ví dụ mobile/desktop đa nền tảng).

#### D5. RemoteApp/RDS

Xuất bản desktop/RemoteApp từ server; client Win7/Win10 chỉ cần Remote Desktop client; tập trung cài đặt/cập nhật [S25]. Chi phí: RDS CAL per-user/per-device [S26], hạ tầng, mạng, độ trễ. **Không tạo ra SDUI/khả năng tải UI động** — chỉ là giải pháp giảm công cài đặt. Hữu ích làm **cầu nối cho nhóm Win7** trong lúc chờ nâng cấp OS hoặc loại bỏ dần.

#### D6. PWA

Service worker/cache cho phép offline web app; nhưng trên Win7 trình duyệt Chromium dừng ở 109, không còn cập nhật bảo mật (Edge 109/WebView2 109 [S9]; Electron 22 = Chromium 108 [S21]) → PWA không an toàn trên Win7. Trên Win10/Win11, PWA là kênh phân phối tốt cho **Web Renderer** (không cần cài đặt), không thay thế Desktop Renderer cho màn hình cần Windows API/DevExpress.

#### D7. XAF (DevExpress Application Framework)

XAF tập trung vào business logic, tự sinh UI cho desktop (WinForms) hoặc web (ASP.NET Core Blazor) từ business model [S14]; UI được sinh tự động dựa trên business model và Application [S15]. Đây là **giải pháp buy** mạnh nếu bắt đầu dự án mới trên DevExpress. Với 4 ERP hiện hữu, XAF đòi hỏi chuyển đổi business layer sang XPO/EF Core + XAF Module, không phải chỉ thêm một lớp trên WinForms cũ; không phải server-driven JSON cho shell hiện hữu; rủi ro chi phí/license/lock-in. Khuyến nghị: đánh giá 1–2 tuần trong Phase 0 nếu muốn so sánh buy-vs-build, nhưng không chọn đồng thời với C.

### 3.4 Shortlist

| Vị trí | Phương án | Lý do |
|---|---|---|
| **Chính** | **C. Hybrid 2 renderer (React+AntD Web; WinForms+DevExpress Desktop)** | Đáp ứng yêu cầu Web + Desktop, tận dụng DevExpress, một definition, kiểm soát bảo mật tốt nhất. |
| **Thay thế chiến lược cần PoC so sánh** | **D7. XAF** | Nếu mục tiêu là giảm code UI tối đa và có thể chấp nhận chuyển đổi mô hình trên nền DevExpress. |
| **Cầu nối Win7** | **D5. RemoteApp/RDS** + giữ app native hiện hữu | Không dùng WebView2/.NET 10 trên Win7. |
| **Bổ sung sau (khi cần)** | **A. WebView2 shell / D1 Blazor Hybrid** | Cho các trang web-heavy trên Win10/Win11 sau khi đã có Web Renderer và nền tảng .NET 10/DevExpress ≥26.2; không bắt buộc trong PoC. |
| **Loại** | Electron, Tauri, Photino.NET, Avalonia, PWA-only | Không giải quyết Win7 + DevExpress + không rewrite; chi phí chuyển đổi cao. |

---

## 4. Architecture Proposal

### 4.1 Nguyên tắc thiết kế

1. **Không over-engineering:** khởi đầu là **modular monolith** trong backend ASP.NET Core hiện hữu/.NET 10 LTS; chưa tách UI Management thành microservice riêng, chưa thêm message broker/CQRS/event bus khi chưa có nhu cầu.
2. **Tách UI Definition khỏi Business Logic:** definition chỉ mô tả bố cục/component/label/quyền hiển thị/tham chiếu action/dataSource; mọi xử lý nghiệp vụ, truy vấn, kiểm tra quyền, validation thật nằm ở Shared Business Services/BFF.
3. **Server-side API Mapping:** client chỉ gọi 4 nhóm endpoint runtime theo `pageId`/`dataSource`/`actionId`; server ánh xạ sang service/query nội bộ. Không có URL API, SQL, biểu thức trong definition.
4. **Không gửi mã thực thi từ server:** chỉ JSON khai báo + allowlist component/action/validator/predicate; client không `eval`, không `Reflection.Emit`, không `Type.GetType` từ dữ liệu server, không tải DLL/JS từ UI server.
5. **Một UI Definition — nhiều renderer:** schema trung lập; Web Renderer và Desktop Renderer là hai adapter của cùng semantic component registry.
6. **Tương thích hệ thống cũ:** Desktop Renderer chạy trên net462/4.8.1 + DevExpress 24.2 trong giai đoạn chuyển tiếp; app hiện hữu không bị buộc viết lại; các màn hình chưa đủ điều kiện giữ nguyên native.
7. **Bất biến & truy vết:** mọi version definition đã phát hành là bất biến, có hash, audit log, rollback bằng con trỏ.

### 4.2 Sơ đồ kiến trúc tổng thể

```mermaid
flowchart LR
    subgraph Client["Client (máy người dùng)"]
        WR["Web Renderer<br/>React + Ant Design<br/>(PoC: vanilla JS)"]
        DR["Desktop Renderer<br/>WinForms + DevExpress<br/>(PoC: control chuẩn, net462/C# 6)"]
        BR["Trình duyệt hiện đại / PWA"]
        BR --> WR
    end

    subgraph Edge["Biên / API Gateway"]
        GW["API Gateway / BFF<br/>AuthN (OAuth2/OIDC), rate limit, routing"]
    end

    subgraph UIM["UI Management Server (modular monolith ban đầu)"]
        SES["UI Runtime<br/>session / definition / query / lookup / action"]
        DEF["UI Definition Storage<br/>(version, hash, status)"]
        MOD["Module Registry<br/>MDS, MLG2, RAF, MOP"]
        CMP["Component Registry<br/>(semantic component + allowlist)"]
        VER["Version Management<br/>publish gate / canary / rollback"]
    end

    subgraph Core["Backend dùng chung"]
        AUTH["Authentication & Authorization<br/>OIDC, permission catalog"]
        SVC["Shared Business Services<br/>MaterialService, ..."]
        DATA[("SQL Server<br/>nghiệp vụ + metadata UI")]
    end

    WR -->|HTTPS JSON| GW
    DR -->|HTTPS JSON| GW
    GW --> SES
    GW --> AUTH
    SES --> DEF
    SES --> CMP
    SES --> SVC
    VER --> DEF
    VER --> CMP
    VER --> MOD
    SVC --> DATA
    DEF --> DATA
    AUTH --> DATA
```

Các thành phần bắt buộc và vai trò:

| Thành phần | Vai trò | Cách triển khai ban đầu (tránh over-engineering) |
|---|---|---|
| **UI Management Server** | Cung cấp runtime API cho renderer + quản trị definition | Module trong cùng ASP.NET Core backend (hoặc project riêng trong cùng solution, deploy chung) |
| **Module Registry** | Danh mục module (MDS, MLG2, RAF, MOP), namespace, owner, trạng thái | Bảng `UiModules` + cấu hình; chưa cần service riêng |
| **Component Registry** | Danh sách semantic component, version, platform hỗ trợ, event/validator allowlist | Bảng `UiComponents` (server) + registry cứng trong từng renderer (client) |
| **UI Definition Storage** | Lưu definition JSON theo `(pageId, version)` bất biến, hash, trạng thái draft/published/deprecated | Bảng `UiDefinitions` (PageId, Version, Module, Json, Sha256, Status, CreatedBy, CreatedAt) |
| **UI Runtime** | Session, tải definition, query/lookup, thực thi action, kiểm quyền, version conflict | Endpoint trong `Program.cs`/controller; dùng chung `Sdui.Contracts` DTO |
| **Web Renderer** | Render definition trong trình duyệt | React + Ant Design (production); PoC vanilla JS |
| **Desktop Renderer** | Render definition bằng WinForms + DevExpress | `ShellForm`, `FormDialog`, component adapter; PoC control chuẩn |
| **API Gateway / BFF** | Điểm vào duy nhất, xác thực token, rate limit, CORS/CSRF phù hợp, định tuyến nội bộ | YARP/Ocelot hoặc module middleware hiện hữu; có thể gộp BFF với backend ban đầu |
| **Shared Business Services** | Nghiệp vụ dùng chung (Material, UOM…), transaction, validation authoritative | Service layer hiện hữu, expose qua action handler/query handler |
| **Authentication & Authorization** | Đăng nhập OIDC, phát hành/kiểm tra token, permission catalog, phân quyền theo vai trò/tenant | IdentityServer/Entra ID/Keycloak hoặc hệ thống SSO hiện có |
| **Version Management** | Validate/publish/canary/rollback, audit | Bảng `UiDeployments` (con trỏ active theo page/tenant/kênh), audit log; thao tác admin qua API/UI quản trị (chưa có trong PoC) |
| **Metadata CSDL** | 3–4 bảng metadata + bảng nghiệp vụ | SQL Server hiện hữu; definition JSON lưu `nvarchar(max)` + hash SHA-256; có thể lưu file kèm index DB nếu muốn |

### 4.3 Mô hình dữ liệu metadata tối thiểu

```text
UiModules        (ModuleCode PK, Name, Owner, Status)
UiDefinitions    (PageId, Version, ModuleCode, SchemaVersion, Json, Sha256, Status,
                  CreatedBy, CreatedAt, PublishedBy, PublishedAt,  PK(PageId, Version))
UiDeployments    (PageId, TenantId, Channel, ActiveVersion, UpdatedBy, UpdatedAt,
                  PK(PageId, TenantId, Channel))
UiComponentRegistry (Name, Platform, MinVersion, PropsSchemaJson, EventsJson, IsEnabled)
UiAuditLog       (Id, At, Actor, Operation, PageId, Version, Result, Detail)
```

Không cần bảng business-rule riêng trong definition; nếu cần metadata cho form field/validator thì đã nằm trong JSON và được publish gate kiểm tra.

### 4.4 Các luồng request chính

**Luồng 1 — Đăng nhập (production):**
1. Người dùng mở app/trình duyệt → app khởi tạo authorization request với PKCE (`code_challenge`), mở **trình duyệt hệ thống** (external user-agent) theo RFC 8252 [S27].
2. IdP xác thực → redirect về loopback/URI đã đăng ký → app nhận authorization code + đổi token bằng `code_verifier`. Không lưu client secret trong app native [S27].
3. App giữ access token trong bộ nhớ; refresh token (nếu có) lưu bằng DPAPI (Windows) hoặc secure storage; tuyệt đối không đặt trang đăng nhập trong WebView2 nhúng [S27][S11].

**Luồng 2 — Mở trang / tải UI Definition:**
1. Renderer gọi `GET /api/ui/session/{pageId}` (Bearer token production; PoC dùng `X-Demo-User`).
2. Server xác thực, kiểm tra quyền trang (`requiredPermission`), chọn active version tương thích, trả `PageSessionResponse { pageId, version, definitionEtag, definitionUrl, effectivePermissions, userId, userDisplayName }` với `Cache-Control: no-store`.
3. Renderer gọi `GET /api/ui/definitions/{pageId}/versions/{version}` kèm `If-None-Match` nếu đã có cache. Server trả `200` + JSON + `ETag` + `Cache-Control: private, max-age=31536000, immutable` hoặc `304 Not Modified` [S33].
4. Renderer kiểm tra `compatibility` (minRuntime, requiredComponents); nếu thiếu component → dùng fallback hoặc báo lỗi có kiểm soát.
5. Renderer dựng control từ registry, áp dụng `visibleWhen`/permission để ẩn/hiện (UX), gọi dataSource ban đầu.

**Luồng 3 — Query grid (phân trang server):**
1. Renderer gửi `POST /api/ui/runtime/query/{pageId}/{dataSource}` với `definitionVersion`, `page`, `pageSize`, `sortField`, `sortDirection`.
2. Server kiểm tra quyền, `definitionVersion` (lệch → `409 UI_VERSION_CONFLICT`), dataSource hợp lệ, `sortField` nằm trong allowlist (cột sortable của definition) → nếu không `400 INVALID_SORT_FIELD`; `pageSize` clamp `[1, maxPageSize]`.
3. Server gọi Shared Business Service/query đã mapping sẵn (PoC: `MaterialStore.Query`) → trả `QueryResponse { definitionVersion, items, page, pageSize, totalCount, totalPages }`.
4. Chỉ vùng grid được cập nhật.

**Luồng 4 — Action (Thêm/Sửa/Xóa):**
1. Người dùng bấm nút → renderer tra action ID trong definition (ví dụ `material.create` là `openForm`, `mode=create`).
2. Renderer gọi runtime action để **load form** (`ActionRequest { definitionVersion, recordId?, rowVersion?, ... }`); server kiểm quyền action, trả `record` mặc định hoặc bản ghi hiện tại + `rowVersion`.
3. Renderer tải lookup cần thiết (ví dụ `uoms`) qua `/runtime/lookup/...`.
4. Người dùng nhập liệu → client validate theo allowlist (`required`, `maxLength`, `pattern`) chỉ để UX → gửi action `submitAction` (ví dụ `material.submitCreate`) với payload.
5. Server **kiểm tra lại toàn bộ** (quyền, validation, nghiệp vụ, trùng mã, optimistic concurrency qua `rowVersion`), thực hiện trong transaction, trả `ActionResponse { ok, record, rowVersion, refresh:[...], message, effectivePermissions }` hoặc lỗi có `fieldErrors`.
6. Renderer chỉ refresh các node ID trong `refresh` (ví dụ `materialsGrid`), cập nhật lại `effectivePermissions` nếu server trả về.

**Luồng 5 — Thay đổi trên server (publish / canary / rollback):**
1. Tác giả tạo/sửa definition (JSON) → server chạy **publish gate**: JSON Schema + kiểm tra ngữ nghĩa (component đăng ký, tham chiếu action/form/dataSource/field, validator allowlist, regex compile, target refresh tồn tại, action handler đã cài đặt, quyền hợp lệ) → tính hash SHA-256.
2. Publish version mới (bất biến). Có thể gán cho kênh/thử nghiệm (tenant/cohort) qua `UiDeployments`.
3. Client mở trang/refresh session nhận version mới → tải definition mới (cache bust bằng version/ETag) → render. Các request cũ còn gửi version cũ sẽ nhận `409 UI_VERSION_CONFLICT` và client tự tải lại session/definition.
4. Nếu lỗi → rollback bằng cách trỏ `ActiveVersion` về version trước; không sửa/xóa version đã phát hành [S30].

### 4.5 Ranh giới tin cậy

- **Server tin cậy:** definition, registry, quyền, handler. **Client không tin cậy:** mọi thứ client gửi lên (payload, recordId, version, sortField…) đều phải kiểm tra lại.
- **UI Definition không phải bí mật:** được coi là tài liệu công khai, có thể cache; tuyệt đối không chứa mật khẩu, connection string, công thức nghiệp vụ nhạy cảm, URL nội bộ.
- **Browser/WebView2:** nội dung web renderer được cô lập trong sandbox của trình duyệt; chỉ mở cầu nối native tối thiểu (nếu dùng WebView2) và kiểm tra origin/message [S11].
- **Admin/publish:** kênh quản trị dùng xác thực mạnh + phân quyền riêng + audit; không dùng chung quyền với người dùng nghiệp vụ.

---

## 5. Component System Design

### 5.1 Component Registry

Mỗi component được đăng ký với một **hợp đồng semantic** (không phải tên control cụ thể):

```json
{
  "name": "dataGrid",
  "version": "1.0.0",
  "platforms": {
    "web":     { "implementation": "AntTable",      "minVersion": "1.0.0" },
    "winforms":{ "implementation": "XtraGridControl","minVersion": "1.0.0" }
  },
  "props": ["dataSource", "rowKey", "selectionMode", "columns"],
  "readonlyProps": [],
  "events": ["selectRow", "sortColumn", "pageChange", "rowDoubleClick"],
  "capabilities": ["serverPaging", "sorting", "singleSelect"]
}
```

- **Hai tầng registry:**
  - **Server registry** (bảng `UiComponentRegistry` + allowlist hard-code trong publish gate): biết component nào được phép dùng trong definition, trên nền tảng nào, version tối thiểu, thuộc tính/event hợp lệ.
  - **Client registry** (trong Web Renderer/Desktop Renderer): map `name → implementation` đã biên dịch sẵn trong app. Client chỉ render component có trong registry của chính nó; không tự tải component mới từ server.
- **Tương thích version:** definition khai báo `compatibility.minRuntime` và `requiredComponents[{name,minVersion}]`; client kiểm tra ở bước tải trang. Nếu client cũ hơn yêu cầu → hiển thị thông báo "cần cập nhật Desktop Shell/Web Renderer" thay vì render sai. Server cũng có thể lọc version phù hợp theo runtime client (đề xuất mở rộng: client gửi `X-Runtime-Name`/`X-Runtime-Version` trong session; PoC chưa làm).
- **Allowlist thuộc tính:** mỗi component chỉ nhận đúng tập prop đã đăng ký (schema `additionalProperties:false`); không truyền CSS thô, không biểu thức, không tên class .NET.

### 5.2 Ánh xạ semantic component → renderer

| Semantic component | Vai trò | Web Renderer (đề xuất React + AntD) | Desktop Renderer (WinForms + DevExpress) | PoC (control chuẩn) |
|---|---|---|---|---|
| `page` | Bố cục trang | `Layout`/`Card` + title | `XtraForm`/`Panel` + tiêu đề | `Form` + header label |
| `toolbar` | Thanh nút | `Space`/`Flex` | `Panel`/`BarManager` | `FlowLayoutPanel` |
| `button` | Hành động | `Button` (type/danger theo `style`) | `SimpleButton`/`BarButtonItem` | `Button` |
| `dataGrid` | Lưới dữ liệu | `Table` (server paging) | `GridControl` (có thể bật Server Mode/Instant Feedback [S16]) | `DataGridView` |
| `form` | Form thêm/sửa | `Modal` + `Form` | `XtraForm` (dialog) | `FormDialog` |
| `textField` | Nhập chuỗi | `Input` | `TextEdit` | `TextBox` |
| `lookUp` | Chọn từ nguồn lookup | `Select` + `showSearch` | `LookUpEdit` | `ComboBox` (DropDownList) |
| `select` | Chọn tập giá trị cố định | `Select` | `ComboBoxEdit` | `ComboBox` |
| `date` (mở rộng) | Chọn ngày | `DatePicker` | `DateEdit` | `DateTimePicker` (chưa dùng trong PoC) |
| `validator` | Validation khai báo | `Form.Item` rules/validateStatus | `DXValidationProvider`/code kiểm tra | `ErrorProvider`/label lỗi |
| `errorProvider` | Hiển thị lỗi cạnh field | inline error dưới field | `DXErrorProvider` (chỉ hỗ trợ editor kế thừa `BaseEdit` [S18]) | `Label` đỏ cạnh field |

**Nguyên tắc tương đương hành vi:** cùng một definition phải cho cùng kết quả nghiệp vụ và cùng tập quyền được phép; khác biệt chỉ ở "trang phục" hiển thị. Các test contract dùng chung (golden cases) kiểm tra: nút nào hiện theo permission, cột nào sắp xếp được, validator nào chặn giá trị nào, action nào gọi và refresh node nào.

### 5.3 Vòng đời component & xử lý sự kiện

**Vòng đời chuẩn (cả hai renderer):**
1. **Resolve:** đọc node từ definition, tra registry theo `type` + kiểm tra version.
2. **Create/Configure:** khởi tạo control với prop allowlist (không truyền nguyên object lạ).
3. **Mount/Layout:** gắn vào cây cha (WinForms: thực hiện trên UI thread; Web: React render).
4. **Bind:** gắn dataSource (grid) hoặc record/lookup (form), đăng ký event vào allowlist event của component.
5. **Refresh/Update:** khi data hoặc permission thay đổi, chỉ cập nhật vùng bị ảnh hưởng (partial refresh theo `refresh`).
6. **Validate:** client validation (UX) và hiển thị `fieldErrors` từ server.
7. **Dispose/Unmount:** WinForms hủy control/form, dọn event handler, hủy request đang chạy (CancellationToken), tránh rò rỉ khi mở/đóng form nhiều lần; Web: cleanup effect/listener.

**Xử lý sự kiện — chỉ qua allowlist:**
- Event hợp lệ ở mức runtime gồm các loại tổng quát: `click` (button → action ID), `submit` (form → action ID của `submitAction`), `rowSelect` (grid → cập nhật `selectedRowId`/`rowVersion`), `sort`/`page` (grid → gọi query), `cancel` (đóng dialog). **Không có event tùy ý kiểu `onClick: "eval(...)"` hay tên hàm JS/C# trên server.**
- Khi event xảy ra, renderer **không tự quyết định API**: nó gửi action ID/dataSource ID + version + dữ liệu có cấu trúc tới runtime endpoint cố định; server tự ánh xạ.
- WinForms: event từ control chạy trên UI thread; handler `async void` chỉ gọi `SduiClient`, mọi cập nhật control sau `await` tự quay về UI thread nhờ `SynchronizationContext`; khi form đóng phải hủy các thao tác chưa xong. Trong PoC, `_busy` ngăn double-click liên tiếp và `_suppressSelection` tránh event selection phát sinh khi đang dựng lại grid.

### 5.4 Custom Components

- **Định nghĩa:** component ngoài tập chuẩn (ví dụ `signaturePad`, `cameraCapture`, `barcodeScanner`, `accountingGrid` đặc thù) được viết bằng chính công nghệ của renderer (React component / DevExpress UserControl/Derived Editor), đóng gói và **phát hành cùng phiên bản Shell/Web Renderer** — không tải từ server.
- **Đăng ký:**
  1. Server registry khai báo tên, version, nền tảng, props/events allowlist (cùng schema).
  2. Client registry biên dịch kèm implementation; assembly được ký (strong name/Authenticode) và kiểm tra toàn vẹn trước khi nạp.
  3. Việc nạp assembly thực hiện **tĩnh/khai báo trong code** (`new MySignatureComponent()`), **không dùng `Assembly.LoadFrom` theo URL/path do server gửi**, không chạy script download từ server.
- **Tenant allowlist:** server quyết định tenant/module nào được dùng component nào (ví dụ chỉ MDS dùng `signaturePad`); nếu definition yêu cầu component mà client không có trong registry (hoặc tenant không cho phép) → renderer hiển thị `fallback` (ví dụ placeholder "Cần cài bản Shell mới để dùng chức năng này") thay vì crash hoặc bỏ qua âm thầm; publish gate có thể cảnh báo nếu component chưa được bật cho mọi tenant đích.
- **Quy trình đưa component mới:** chỉ khi có ≥1 nhu cầu thực tế, tránh đưa mọi control DevExpress thành "custom component" từ đầu (over-engineering). Bản đầu chỉ cần 8 component chuẩn của PoC.
- **Rủi ro:** custom component là mã chạy trên máy người dùng → phải qua review code, ký số, quản lý phiên bản Shell (nếu không, definition mới dùng component mới sẽ làm client cũ không render được — publish gate phải chặn theo `minRuntime`/`requiredComponents`).

### 5.5 Layout động và giới hạn có chủ đích

- Bố cục ban đầu chỉ gồm cây `page → toolbar/children + dataGrid + form modal`; thuộc tính layout giới hạn ở `width`, `span`, `style` (default/primary/danger), `icon` (tên icon trong bộ đã đăng ký).
- Không hỗ trợ tọa độ tuyệt đối, CSS tùy ý, biểu thức điều kiện phức tạp, master-detail nhiều cấp trong schema v1. Các màn hình cần bố cục đặc thù giữ nguyên native cho đến khi có yêu cầu lặp lại ở nhiều nơi (≥2–3 trang/ERP) mới bổ sung component mới.
- **Điều kiện để một màn hình chuyển sang SDUI (screen eligibility checklist):**
  - Thuộc dạng danh sách + thêm/sửa/xóa hoặc form nhập liệu đơn giản;
  - Không yêu cầu control đặc thù chưa có trong registry;
  - Nghiệp vụ đã có service/API tách khỏi UI;
  - Có ≥2 người dùng hoặc ≥2 ERP cần cùng giao diện tương tự, hoặc tần suất thay đổi UI cao (lợi ích bù chi phí schema).

---

## 6. UI Definition Schema

### 6.1 Nguyên tắc thiết kế schema

1. **Khai báo, không thực thi:** mọi giá trị là dữ liệu tĩnh (chuỗi, số, boolean, enum, mảng, object có cấu trúc). Không field tên `script`, `code`, `expression`, `onClick`, `url`, `sql`, `formula`…; JSON Schema đặt `additionalProperties:false` ở mọi cấp để chặn field lạ ngay từ validate.
2. **Allowlist tường minh:** `type` của node, `component` của form field, `rule` của validator, `type` của action, `kind` của dataSource đều là enum; thêm component/validator mới phải phát hành schema + runtime version mới và qua publish gate.
3. **Predicate có cấu trúc:** `visibleWhen` chỉ hỗ trợ `{permission}`, `all`, `any`, `not` — không biểu thức chuỗi, không eval.
4. **Tách tham chiếu:** definition tham chiếu `dataSource`, `action`, `form` bằng ID; không nhúng URL API hay câu SQL.
5. **SemVer & bất biến:** `version` dạng `MAJOR.MINOR.PATCH` [S30]; đã publish thì không sửa; thay đổi tương thích ngược tăng MINOR/PATCH, thay đổi phá vỡ tăng MAJOR; `schemaVersion` của bản thân định dạng là `"1.0"`.
6. **Khai báo tương thích runtime:** `compatibility.minRuntime.{web,winforms}` + `compatibility.requiredComponents`.
7. **Không chứa dữ liệu/secret:** không mật khẩu, không connection string, không công thức nghiệp vụ riêng tư, không dữ liệu cá nhân.

### 6.2 Cấu trúc schema 1.0

File schema: [`schemas/ui-definition.schema.json`](schemas/ui-definition.schema.json) — JSON Schema Draft 2020-12 [S31].

| Trường gốc | Ý nghĩa | Ràng buộc chính |
|---|---|---|
| `schemaVersion` | Phiên bản định dạng | Hằng `"1.0"` |
| `id` | Định danh trang | `module.entity.action` chữ thường, ví dụ `mds.materials.list` |
| `version` | Phiên bản definition | SemVer |
| `module` | Mã ERP/module | 2–32 ký tự (MDS, MLG2, RAF, MOP…) |
| `title` | Tiêu đề hiển thị | 1–160 ký tự |
| `requiredPermission` | Quyền tối thiểu để mở trang | Dạng `resource.action` |
| `compatibility` | Runtime tối thiểu + component bắt buộc | `minRuntime`, `requiredComponents[{name,minVersion}]` |
| `dataSources` | Nguồn dữ liệu khai báo | `kind = query | lookup`; query có `mode`, `pageSize`, `maxPageSize`, `fields`, `defaultSort`; lookup có `valueField`, `textField` |
| `layout` | Cây node giao diện | `type ∈ {page, toolbar, button, dataGrid, form, textField, lookUp, select}` |
| `forms` | Định nghĩa form theo `formId` | `fields[{field,label,component,required,readOnlyOnEdit,options,dataSource,validators}]` |
| `actions` | Hành động theo `actionId` | `type ∈ {openForm, command}`, `permission`, `form`, `mode`, `submitAction`, `confirm`, `onSuccess{closeForm,refresh}` |

### 6.3 Ví dụ rút gọn (schema trung gian độc lập renderer)

Ví dụ tối giản đúng tinh thần "page MaterialList, version 1, layout grid gồm Code/Name":

```json
{
  "schemaVersion": "1.0",
  "id": "mds.materials.list",
  "version": "1.0.0",
  "module": "MDS",
  "title": "Danh mục vật tư",
  "requiredPermission": "material.read",
  "compatibility": {
    "minRuntime": { "web": "1.0.0", "winforms": "1.0.0" },
    "requiredComponents": [
      { "name": "page", "minVersion": "1.0.0" },
      { "name": "dataGrid", "minVersion": "1.0.0" }
    ]
  },
  "dataSources": {
    "materials": {
      "kind": "query",
      "operation": "material.list",
      "mode": "serverPaging",
      "pageSize": 50,
      "maxPageSize": 200,
      "defaultSort": [{ "field": "code", "direction": "asc" }],
      "fields": ["id", "code", "name", "rowVersion"]
    }
  },
  "layout": {
    "type": "page",
    "id": "page",
    "title": "Danh mục vật tư",
    "children": [{
      "type": "dataGrid",
      "id": "materialsGrid",
      "dataSource": "materials",
      "rowKey": "id",
      "selectionMode": "single",
      "columns": [
        { "field": "code", "label": "Mã vật tư", "type": "string", "width": 130, "sortable": true },
        { "field": "name", "label": "Tên vật tư", "type": "string", "sortable": true }
      ]
    }]
  },
  "forms": {},
  "actions": {}
}
```

Bản đầy đủ đang dùng trong PoC: [`samples/material-list.page.json`](samples/material-list.page.json) (kích thước 6.122 bytes [ĐO POC]), gồm toolbar 3 nút, grid 5 cột, form 4 field, 5 action và các validator/ràng buộc hiển thị theo quyền.

Trích đoạn quan trọng trong bản đầy đủ:

```json
"validators": [
  { "rule": "maxLength", "value": "30" },
  { "rule": "pattern", "value": "^[A-Za-z0-9_-]+$",
    "message": "Mã chỉ gồm chữ, số, dấu gạch dưới hoặc gạch ngang" }
]
```

```json
"material.delete": {
  "type": "command",
  "permission": "material.delete",
  "confirm": { "title": "Xác nhận xóa", "message": "Bạn có chắc muốn xóa vật tư này?" },
  "onSuccess": { "closeForm": false, "refresh": ["materialsGrid"] }
}
```

### 6.4 Thành phần schema theo miền

- **Predicate hiển thị:** chỉ `permission`, `all`, `any`, `not`. Ví dụ nút "Xóa" có `visibleWhen: { "permission": "material.delete" }` — chỉ là gợi ý UX; server vẫn chặn nếu người dùng không có quyền (đã test: editor gọi `material.delete` → 403).
- **Columns:** `field`, `label`, `type` (`string|number|datetime|enum|bool`), `width`, `sortable`, `format`, `options` (bắt buộc với `enum`). Publish gate kiểm tra `field` thuộc `dataSource.fields`; `sortable` xác định allowlist sort của server (chống injection qua sortField).
- **Form fields:** `component ∈ {textField, lookUp, select}`; `required`; `readOnlyOnEdit` (ví dụ `code` không đổi khi sửa); `options` (select); `dataSource` + `valueField`/`textField` (lookUp phải trỏ tới lookup dataSource hợp lệ); `validators` allowlist `{required, maxLength, pattern}` với `maxLength` là số nguyên dương, `pattern` compile được bằng `Regex`.
- **Actions:** `openForm` phải có `form` tồn tại, `mode ∈ {create, edit}`, `submitAction` trỏ tới action `command`; `command` có thể có `confirm`; `onSuccess.refresh` phải là danh sách node ID tồn tại trong layout; `permission` bắt buộc.
- **DataSources:** `query` phải có `mode=serverPaging`, `pageSize`, `maxPageSize` (PoC: 50/200), `fields`; `operation` chỉ là định danh, không phải URL (ví dụ `material.list`). `lookup` có `valueField`, `textField`.

### 6.5 Publish gate — kiểm tra ngữ nghĩa trước khi phát hành

Publish gate trong PoC (`DefinitionCatalog.cs`) chạy lúc khởi động và thất bại nhanh nếu definition ↔ server lệch nhau. Các kiểm tra đã cài đặt:

| Kiểm tra | Mục đích | Bằng chứng |
|---|---|---|
| JSON Schema + diễn giải contract (bỏ field lạ) | Chặn field ngoài allowlist | Schema test: thêm `"script"` vào node → `invalid` (`additionalProperties`) |
| `schemaVersion == "1.0"`, các trường bắt buộc, root node `page` | Đúng phiên bản định dạng | Khởi động server thành công |
| Mọi node thuộc component đã đăng ký, ID node duy nhất | Không render component lạ | `SupportedComponents = page, toolbar, button, dataGrid, form, textField, lookUp, select` |
| `button.action` tồn tại trong `actions` | Không nút chết | — |
| `dataGrid.dataSource` tồn tại và `kind = query`; cột có `field` thuộc `fields`; ghi nhận tập sortable | Chống sort field lạ | PoC: `sortField="name;DROP TABLE"` → 400 `INVALID_SORT_FIELD` |
| Form: key trùng `id`; component ∈ allowlist; lookUp trỏ dataSource `lookup`; validator ∈ `{required,maxLength,pattern}`; `maxLength` nguyên dương; `pattern` compile được | Chặn validator lạ/ReDoS pattern hỏng | — |
| Action: có `permission`; `type` hợp lệ; `openForm` có form tồn tại + `submitAction` là command; `refresh` trỏ node tồn tại | Không action treo | — |
| Mọi action ID có handler cài đặt ở server | Fail-fast khi thiếu handler | `ImplementedActionHandlers` so khớp `catalog.Definition.Actions.Keys`, nếu thiếu ném lỗi lúc startup |
| Hash SHA-256 toàn văn JSON → ETag | Bất biến/toàn vẹn/cache | ETag `sha256-8e70c5f3…` [ĐO POC] |

**Khuyến nghị bổ sung cho production (chưa có trong PoC):** kiểm tra permission có trong permission catalog; kiểm tra `operation` có handler query/lookup tương ứng; kiểm tra `pattern` có độ dài/độ phức tạp giới hạn (tránh ReDoS) và timeout khi chạy; contract test tự động gọi thử query/load action với dữ liệu mẫu trước khi publish; giới hạn kích thước definition; kiểm tra trùng lặp ID trên toàn bộ definition (hiện kiểm tra theo cây node).

### 6.6 Tiến hóa schema

- **Thay đổi tương thích ngược (MINOR):** thêm component mới vào registry, thêm field tùy chọn (có default), thêm action type mới — client cũ không dùng đến thì bỏ qua an toàn nhờ `compatibility.requiredComponents`.
- **Thay đổi phá vỡ (MAJOR):** đổi nghĩa field, bỏ component/validator cũ, đổi cấu trúc action → tăng `version` MAJOR của definition/`schemaVersion` của schema; server từ chối definition cũ hoặc giữ renderer version tương ứng; có giai đoạn song song nếu cần.
- **Không sửa version đã publish** [S30]; sửa lỗi = publish version mới (PATCH).
- Bản thân `Sdui.Contracts` (DTO) đặt `netstandard2.0`/C# 6 để dùng chung giữa server .NET 10 (System.Text.Json) và client .NET Framework 4.6.2 (Newtonsoft.Json) mà không cần sinh lại code.

---

## 7. API & Communication Protocol

### 7.1 Vì sao dùng BFF/runtime endpoint thay vì để client gọi API nghiệp vụ trực tiếp

- UI Definition không chứa URL/SQL; **API mapping nằm ở server** (`operation: "material.list"` → handler `MaterialStore.Query`; action `material.submitCreate` → handler validate/tạo). Đổi API/DB không cần phát hành lại definition/client.
- Mọi request đều đi qua một cửa kiểm soát: xác thực, phân quyền theo trang/action, kiểm tra version, validate dữ liệu, ghi audit, giới hạn tần suất/kích thước.
- Client không thể tự chế sort field, action ID lạ, hay gọi endpoint nghiệp vụ không được phép vì server chỉ expose các runtime endpoint đã kiểm tra.

### 7.2 Danh sách endpoint runtime (PoC)

| Method & Route | Mục đích | Request chính | Response chính | Cache / bảo mật |
|---|---|---|---|---|
| `GET /api/health` | Kiểm tra sống | — | `{status:"ok"}` | không cần auth (chỉ nội bộ) |
| `GET /api/ui/session/{pageId}` | Thiết lập phiên trang: version active, URL definition, quyền hiệu lực | Header `X-Demo-User` (PoC) / Bearer (production) | `PageSessionResponse` | `Cache-Control: no-store`; kiểm tra quyền `requiredPermission` (403 nếu thiếu) |
| `GET /api/ui/definitions/{pageId}/versions/{version}` | Tải UI Definition bất biến | `If-None-Match` (ETag) | 200 JSON hoặc 304 | `ETag`, `Cache-Control: private, max-age=31536000, immutable`; yêu cầu đăng nhập; 404 nếu sai page/version |
| `POST /api/ui/runtime/query/{pageId}/{dataSource}` | Lấy trang dữ liệu grid/lookup dạng query | `QueryRequest` | `QueryResponse` | Auth + quyền đọc; `definitionVersion` khớp (409); `sortField` allowlist (400); `pageSize` clamp |
| `POST /api/ui/runtime/lookup/{pageId}/{dataSource}` | Lấy dữ liệu combobox/lookup | (rỗng) + version ngữ cảnh | `LookupResponse` | Auth + quyền đọc; dataSource phải `kind=lookup` |
| `POST /api/ui/runtime/actions/{pageId}/{actionId}` | Load form / thực thi command / submit | `ActionRequest` | `ActionResponse` (200) hoặc lỗi có cấu trúc (4xx/409/422) | Auth + quyền theo `action.permission` (403); version khớp (409); validate server (422); optimistic concurrency (409) |

**Endpoint quản trị đề xuất (chưa cài trong PoC, cần cho production):**

| Method & Route | Mục đích |
|---|---|
| `POST /api/ui/admin/definitions/{pageId}/versions` | Tạo draft definition (JSON) → chạy schema + publish gate → lưu status `Draft`/`Validated` |
| `POST /api/ui/admin/definitions/{pageId}/versions/{version}/publish` | Publish (bất biến), gán tenant/channel, ghi audit |
| `POST /api/ui/admin/deployments/{pageId}/activate` | Đổi active version (canary/rollback) |
| `GET /api/ui/admin/definitions/{pageId}/versions` | Liệt kê version, trạng thái, hash |
| `GET /api/ui/admin/audit` | Truy vết thao tác publish/rollback/action |

### 7.3 Header & content type

- **PoC:** `X-Demo-User: admin|editor|viewer` (chỉ là header mô phỏng; ghi rõ trong code là stand-in cho OAuth 2.0/OIDC).
- **Production:** `Authorization: Bearer <access token>` (JWT ngắn hạn); mọi request qua HTTPS; `Content-Type: application/json; charset=utf-8`.
- **Cache:** client tự gửi `If-None-Match` với ETag đã lưu; session không bao giờ cache; definition được cache theo version (bất biến). Không đặt dữ liệu nhạy cảm trong URL/query string.

### 7.4 DTO & ví dụ JSON

**Session:**

```json
{
  "pageId": "mds.materials.list",
  "version": "1.0.0",
  "definitionEtag": "sha256-8e70c5f396eefe698e2763cb97f9d484cf4deee07984a703713b1e52dffab63e",
  "definitionUrl": "/api/ui/definitions/mds.materials.list/versions/1.0.0",
  "effectivePermissions": ["material.read", "material.create", "material.edit", "material.delete"],
  "userId": "admin",
  "userDisplayName": "Quản trị viên (toàn quyền)"
}
```

**Query request/response (rút gọn):**

```json
// POST /api/ui/runtime/query/mds.materials.list/materials
{ "definitionVersion": "1.0.0", "page": 1, "pageSize": 50,
  "sortField": "code", "sortDirection": "asc" }
```

```json
{
  "definitionVersion": "1.0.0",
  "items": [
    { "id": "M000001", "code": "VT-00001", "name": "Vật tư mẫu 00001",
      "uomId": "U01", "uomName": "Cái", "status": "Active",
      "updatedAt": "2025-01-01T08:00:00Z", "rowVersion": "..." }
  ],
  "page": 1, "pageSize": 50, "totalCount": 40000, "totalPages": 800
}
```

**Action request/response:**

```json
// POST /api/ui/runtime/actions/mds.materials.list/material.submitCreate
{
  "definitionVersion": "1.0.0",
  "recordId": null,
  "payload": { "code": "VT-001", "name": "Vật tư A", "uomId": "U01", "status": "Active" },
  "rowVersion": null,
  "idempotencyKey": "6f1c0b3a-..."
}
```

```json
{
  "ok": true,
  "record": { "id": "M...", "code": "VT-001", "name": "Vật tư A", "uomId": "U01",
              "uomName": "Cái", "status": "Active", "updatedAt": "2026-12-16T...Z", "rowVersion": "..." },
  "rowVersion": "...",
  "refresh": ["materialsGrid"],
  "message": "Đã thêm vật tư.",
  "effectivePermissions": ["material.read", "material.create", "material.edit", "material.delete"],
  "error": null
}
```

**Lỗi có cấu trúc (ví dụ validation 422):**

```json
{
  "ok": false,
  "error": {
    "code": "VALIDATION_ERROR",
    "message": "Dữ liệu không hợp lệ.",
    "fieldErrors": [
      { "field": "code", "message": "Mã vật tư là bắt buộc." },
      { "field": "name", "message": "Tên vật tư là bắt buộc." }
    ]
  }
}
```

### 7.5 Bảng mã lỗi

| HTTP | `error.code` | Khi nào | Client xử lý |
|---|---|---|---|
| 401 | `UNAUTHORIZED` | Thiếu/sai thông tin xác thực | Chuyển luồng đăng nhập; không retry mù |
| 403 | `FORBIDDEN` | Thiếu quyền trang/action | Hiển thị thông báo; làm mới session/permissions |
| 404 | `NOT_FOUND` | Không thấy trang/bản ghi | Thông báo; làm mới danh sách |
| 404 | `ACTION_NOT_FOUND`, `DATA_SOURCE_NOT_FOUND` | Client gửi ID lạ hoặc definition không khớp | Tải lại definition |
| 409 | `UI_VERSION_CONFLICT` | `definitionVersion` lệch version server | Tải lại session + definition; renderer dựng lại trang theo version mới |
| 409 | `DUPLICATE_CODE` (+`fieldErrors`) | Trùng mã nghiệp vụ | Hiển thị lỗi cạnh field `code` |
| 409 | `CONCURRENCY_CONFLICT` | `rowVersion` cũ (bản ghi đã bị sửa/xóa) | Thông báo tải lại; giữ/đóng form tùy UX |
| 422 | `VALIDATION_ERROR` (+`fieldErrors`) | Dữ liệu vi phạm quy tắc server | Gắn lỗi vào từng field |
| 400 | `INVALID_SORT_FIELD`, `INVALID_SORT_DIRECTION` | Sort ngoài allowlist | Không xảy ra với UI hợp lệ; log cảnh báo |
| 500 | `INTERNAL_ERROR` | Lỗi không mong đợi | Thông báo chung; log correlation ID (production) |

### 7.6 Action protocol & partial refresh

- **Hai loại action:** `openForm` (mở form, có thể load record hiện tại nếu `mode=edit`) và `command` (thực thi trực tiếp, có thể có `confirm`); `submitAction` của form luôn là một `command` khác để tách rõ "mở form" và "ghi dữ liệu".
- **Không hard-code nghiệp vụ trong renderer:** renderer đọc `action.type`, `action.mode`, `action.form`, `action.confirm`, `action.submitAction`, `action.onSuccess` từ definition. Quy ước duy nhất của PoC: command có `requiresSelection: true` sẽ gửi `recordId` + `rowVersion` của dòng đang chọn (dùng cho `material.delete`), và field `rowVersion` trong record được dùng làm khóa lạc quan.
- **Partial refresh:** `onSuccess.refresh` liệt kê node ID cần làm mới; renderer gọi lại dataSource của đúng node đó. PoC: sau khi thêm/sửa/xóa, chỉ `materialsGrid` (tbody + pager) được cập nhật; toolbar, header, form definition không dựng lại. Trong web, điều này được kiểm chứng qua DOM: tổng bản ghi đổi 40.000 → 40.001 → 40.000 mà không reload trang.
- **Optimistic concurrency:** mọi bản ghi trả về kèm `rowVersion` (PoC: GUID đổi sau mỗi lần cập nhật); `submitUpdate`/`delete` bắt buộc gửi `rowVersion` hiện tại; lệch → `409 CONCURRENCY_CONFLICT`. Đây là điều kiện cần khi nhiều người dùng cùng sửa một bản ghi.
- **Idempotency:** client gửi `idempotencyKey` cho action ghi (PoC đã gửi qua `Guid.NewGuid()`/`crypto.randomUUID()` nhưng **server chưa lưu/dedup** — ghi rõ là giới hạn PoC). Production: lưu key + kết quả theo `(userId, actionId, key)` trong TTL (ví dụ 10–30 phút) để tránh tạo trùng khi mạng timeout/retry.

### 7.7 Cache, offline và độ tươi dữ liệu

- **UI Definition:** bất biến theo version → cache an toàn (`private, max-age=31536000, immutable` + ETag/304 [S33]). Web dùng `localStorage` key theo `pageId + version`; WinForms dùng file trong `%LocalAppData%\SduiPoC\cache\definition-{pageId}-{version}.json` + file `.etag`.
- **Session/quyền:** luôn `no-store`; không cache quyền qua phiên đăng nhập khác. Khi mất mạng, PoC dùng session cache **chỉ để hiển thị definition đã cache ở chế độ chỉ đọc** (badge "NGOẠI TUYẾN - DÙNG CACHE (CHỈ ĐỌC)"); mọi nút thao tác bị vô hiệu hóa. Khi online trở lại, người dùng tải lại để lấy session/dữ liệu mới.
- **Dữ liệu grid:** không cache lâu dài trong PoC; production nếu cần offline đọc dữ liệu danh mục có thể cache có thời hạn + đánh dấu thời điểm tải, nhưng phải chấp nhận dữ liệu cũ; **không hỗ trợ ghi offline** trong phạm vi này vì cần giải quyết xung đột/outbox phức tạp.
- **Lỗi mạng vs 304:** đã sửa một lỗi thực tế trong quá trình PoC — HTTP 304 (cache còn hợp lệ) không được hiểu là offline; chỉ khi request ném lỗi mạng và có cache mới chuyển sang chế độ offline.

### 7.8 Kiểm soát tương thích Definition ↔ API

1. **Runtime version handshake:** mọi request query/action gửi `definitionVersion`; server so khớp version active (PoC: một trang một version active) → lệch trả `409 UI_VERSION_CONFLICT`; client tải lại session/definition. Khi production có nhiều version song song, server dùng `(pageId, version)` để chọn handler tương thích hoặc từ chối mềm.
2. **Publish gate liên kết definition với code:** startup fail-fast nếu action ID không có handler; đề xuất thêm kiểm tra `operation` có handler query/lookup, contract test gọi thử handler với dữ liệu mẫu trước khi publish.
3. **API versioning:** endpoint runtime có prefix `/api/ui/` (hoặc `/api/v1/ui/` trong production); thay đổi phá vỡ DTO → tăng version API và phát hành renderer tương ứng; DTO dùng chung trong `Sdui.Contracts` để compiler bắt lỗi khi đổi field.
4. **Tương thích ngược:** chỉ thêm field tùy chọn vào DTO/definition trong cùng major; client cũ bỏ qua field lạ; server không bắt buộc field mới cho client cũ cho đến khi major tăng.
5. **Hợp đồng API bên ngoài (nếu có):** mô tả bằng OpenAPI 3.1 [S34] cho admin/partner; runtime nội bộ vẫn nên có tài liệu schema DTO.

---

## 8. Security Design

### 8.1 Nguyên tắc vàng: không gửi mã thực thi từ server

Đây là ràng buộc cứng của thiết kế, được kiểm chứng ở 3 lớp:

| Lớp | Cơ chế | Bằng chứng |
|---|---|---|
| **Schema** | JSON Schema 2020-12 với `additionalProperties:false` ở mọi cấp; `type`/`component`/`rule`/action đều là enum allowlist; không có trường kiểu biểu thức/script/URL/SQL | Test tiêu cực: thêm `"script":"window.evil()"` vào node bị schema từ chối (`must NOT have additional properties`) |
| **Publish gate** | Kiểm tra ngữ nghĩa phía server trước khi phát hành: component đăng ký, action/form/dataSource tồn tại, validator allowlist, regex compile, action handler đã cài đặt, refresh target tồn tại | `DefinitionCatalog.cs`; server fail-fast lúc khởi động nếu thiếu handler |
| **Runtime/Client** | Client chỉ dựng control từ registry biên dịch sẵn; dữ liệu server chỉ gán qua `textContent` (web) hoặc property control (WinForms); **không `eval`, `new Function`, `innerHTML` với dữ liệu server, `Reflection.Emit`, `Type.GetType`, `Assembly.Load` theo dữ liệu server, không tải DLL/JS từ UI server** | `app.js` chỉ dùng `textContent`; `ShellForm`/`FormDialog` map component bằng bảng cố định; không có dynamic code loading |

Không có "escape hatch" kiểu `expression`, `customScript`, `apiUrl` trong definition. Nếu cần hành vi mới → phát triển component/action type mới phía server + client và phát hành runtime version mới.

### 8.2 Mô hình mối đe dọa và biện pháp

| Mối đe dọa | Kịch bản | Biện pháp |
|---|---|---|
| **Definition bị sửa đổi trên đường truyền / cache** | Kẻ tấn công MITM hoặc sửa file cache để chèn nội dung lạ | HTTPS bắt buộc + TLS; ETag/hash SHA-256 kiểm tra toàn vẹn; cache file trong thư mục người dùng có kiểm tra hash khi đọc (khuyến nghị production; PoC lưu ETag kèm file); CSP nghiêm ngặt cho web renderer |
| **XSS / HTML injection qua dữ liệu hoặc definition** | Tên vật tư chứa `<script>` hoặc definition bị thao túng | Web renderer chỉ dùng `textContent`/React escaping, không `dangerouslySetInnerHTML`/`innerHTML` với dữ liệu server; CSP `default-src 'self'` (không `unsafe-eval`; hạn chế `unsafe-inline`); không inline script (PoC `index.html` chỉ có `<script src="app.js">`) |
| **Vượt quyền từ client** | Người dùng sửa DOM/bật nút ẩn hoặc gọi thẳng API action không được phép | **Không tin client:** mọi endpoint/action kiểm tra permission phía server, deny by default [S28]; UI predicate chỉ là UX; test PoC: viewer bấm/gọi `material.create` → 403; editor gọi `material.delete` → 403 |
| **Leo thang đặc quyền / IDOR** | Gửi `recordId` của bản ghi không thuộc phạm vi được phép | Kiểm tra quyền theo dữ liệu (tenant/đơn vị/owner) trong Shared Business Service cho từng bản ghi, không chỉ theo action; không để lộ sự tồn tại của bản ghi (404/403 nhất quán) |
| **Replay / tạo trùng giao dịch** | Mạng timeout, client retry hoặc kẻ tấn công phát lại request tạo mới | `IdempotencyKey` bắt buộc cho action ghi; production lưu `(userId, actionId, key)` + kết quả trong TTL; kiểm tra `rowVersion` cho sửa/xóa; PoC mới gửi key, chưa dedup (giới hạn đã ghi) |
| **Đánh cắp token** | Token lưu file/log bị đọc; hoặc đăng nhập trong WebView2 nhúng bị lừa | OAuth 2.0 [S17] cho native app dùng **trình duyệt hệ thống** + PKCE theo RFC 8252 [S27]; **không** dùng embedded webview cho đăng nhập; không lưu client secret trong app; access token trong bộ nhớ; refresh token mã hóa DPAPI (Windows) nếu cần; không ghi log token |
| **Thiếu kiểm soát quyền khi publish** | Người dùng thường phát hành definition chứa action nguy hiểm | Kênh admin riêng, RBAC chặt (ví dụ `ui.definition.publish`, `ui.deployment.rollback`), phê duyệt 2 người cho môi trường production, audit bất biến, version bất biến + hash |
| **Supply chain component** | Custom component chứa mã độc | Component là binary nội bộ, ký số, review code, cài cùng bản phát hành Shell; **không tải binary/script từ server**; allowlist theo tenant; kiểm tra chữ ký trước khi dùng |
| **DoS: payload lớn, regex xấu, pageSize lớn** | Gửi payload khổng lồ; regex pattern gây ReDoS; yêu cầu 40.000 dòng | Giới hạn body size; validate regex khi publish + timeout khi chạy; `pageSize` clamp `maxPageSize=200` (PoC đã test `pageSize=5000` → 200); `sortField` allowlist; rate limit ở gateway |
| **SSRF qua mapping** | Client gửi URL lạ để server gọi ra ngoài | Definition không chứa URL; server chỉ dùng bảng handler/operation nội bộ theo `operation` ID; không nhận URL từ client |
| **WebView2 host bị lạm dụng** | Web page gọi host object/mở điều hướng độc hại | Cấu hình WebView2 theo hướng dẫn bảo mật: `AreHostObjectsAllowed=false`, tắt script/message nếu không dùng, kiểm tra origin trước `PostWebMessageAsJson`/`ExecuteScript`, validate message, chặn điều hướng ngoài origin, tránh generic proxy, host chạy không elevated, WebView2 không chạy dưới tài khoản SYSTEM [S11] |
| **Rò rỉ dữ liệu offline/cache** | File cache trên máy dùng chung chứa dữ liệu nhạy cảm | Definition không chứa dữ liệu nghiệp vụ/secret; cache dữ liệu (nếu có) đặt trong hồ sơ người dùng, xóa khi đăng xuất; không lưu token/ảnh nhạy cảm trong cache definition; cân nhắc mã hóa DPAPI cho cache dữ liệu trên máy chia sẻ |
| **Audit thiếu** | Không truy được ai đã publish/rollback/xóa | Ghi audit cho publish/rollback và action ghi (actor, pageId, version, actionId, recordId, kết quả, thời điểm, correlation ID); không ghi nội dung nhạy cảm |

### 8.3 Xác thực & phân quyền

- **Xác thực:** OAuth 2.0/OIDC [S17][S27]. Với app native (WinForms): authorization code + PKCE, mở system browser; app không giữ client secret. Với web renderer: chuẩn BFF (cookie phiên HttpOnly + SameSite, hoặc Bearer token trong bộ nhớ nếu API-first) — không lưu token dài hạn trong `localStorage`. Token ngắn hạn, có cơ chế refresh an toàn. PoC dùng header `X-Demo-User` chỉ để minh họa luồng và phân quyền phía server; **không dùng cho production**.
- **Phân quyền:** theo OWASP Authorization Cheat Sheet [S28]: least privilege; deny by default; kiểm tra mỗi request; không dựa vào check phía client; kiểm tra nhất quán ở UI/BFF/service; tập trung xử lý lỗi 403; audit/test phân quyền.
  - **UI layer:** `visibleWhen` (permission) và `effectivePermissions` từ session chỉ quyết định hiển thị nút/chức năng.
  - **Runtime layer:** mỗi endpoint kiểm tra `requiredPermission` của trang hoặc `action.permission`; mọi truy cập trái phép trả 403 thống nhất.
  - **Service layer:** kiểm tra quyền theo dữ liệu (tenant, đơn vị, trạng thái bản ghi) trong handler.
  - **Publish/admin layer:** quyền riêng, không cấp qua permission nghiệp vụ.
- **Nguyên tắc quyền hiệu lực:** server trả `effectivePermissions` trong session và trong response action khi thay đổi; client cập nhật lại ẩn/hiện. Vẫn kiểm tra lại ở server cho từng request (không dựa vào `effectivePermissions` client gửi lên).

### 8.4 Validation

- **Server là nguồn sự thật:** mọi quy tắc (bắt buộc, độ dài, pattern, trùng mã, trạng thái hợp lệ, `code` bất biến khi sửa, quyền, concurrency) đều được kiểm tra ở server (PoC: `ValidateMaterialInput` và handler). Client validation chỉ để phản hồi nhanh.
- **Allowlist validator:** `required`, `maxLength`, `pattern`. Không hỗ trợ `min/max` biểu thức, không regex do người dùng nhập từ server mà không kiểm duyệt.
- **Chống lệch giữa client/server:** bộ quy tắc trong definition và server phải khớp; publish gate đề xuất gọi thử validation mẫu; test hai phía dùng cùng bộ golden cases (PoC smoke test gửi payload rỗng → 422 với 4 field errors; pattern sai bị chặn cả client và server).
- **Giới hạn đầu vào:** độ dài `code` ≤ 30, `name` ≤ 200; status ∈ {Active, Inactive}; `pageSize` ≤ maxPageSize; giới hạn kích thước body HTTP.

### 8.5 Bảo mật khi cân nhắc WebView2 (phương án A/D1 sau này)

Nếu sau này bổ sung WebView2 shell hoặc Blazor Hybrid, bắt buộc áp dụng [S11][S19]:
- Chạy host ở quyền người dùng thường (không elevated, không SYSTEM); WebView2 không hỗ trợ chạy dưới tài khoản SYSTEM.
- Nội dung được tải từ origin HTTPS cố định của công ty; chặn `NavigationStarting`/`FrameNavigationStarting` tới origin khác; mở link ngoài bằng trình duyệt hệ thống.
- Không bật host object tổng quát (`AreHostObjectsAllowed=false`); nếu cần giao tiếp dùng `PostWebMessageAsJson`/`WebMessageReceived` với JSON đã validate theo schema, kiểm tra `Source` origin, whitelist loại message; không `ExecuteScript` với dữ liệu chưa kiểm soát.
- Tắt `AreDefaultScriptDialogsEnabled`; hạn chế DevTools ở bản phát hành; cập nhật WebView2 Runtime đều đặn (hoặc quản lý Fixed Version trong môi trường kiểm soát).
- Với WebView2 Fixed Version: lưu ý >250 MB, không tự cập nhật, không chạy từ network/UNC, v120+ cần `icacls` cho app unpackaged trên Windows 10 [S8].

### 8.6 Bảo mật vận hành (ops)

- Quản lý bí mật (connection string, khóa ký) trong secret store của hạ tầng; không đưa vào definition/code/log.
- Dependency scanning và cập nhật vá bảo mật cho backend (ASP.NET Core/.NET 10 LTS), thư viện web (React/AntD), DevExpress, Newtonsoft.Json (hoặc System.Text.Json).
- Tách môi trường dev/staging/prod; definition phát hành qua pipeline có kiểm tra schema/publish gate; không sửa DB production bằng tay.
- Logging tập trung với correlation ID; cảnh báo khi có nhiều 403/409/5xx bất thường; không log payload chứa dữ liệu cá nhân đầy đủ.

---

## 9. Performance Analysis

### 9.1 Quy tắc trình bày số liệu

- **Không có số liệu hiệu năng giả định nào được trình bày như số thực tế.** Mọi con số dưới đây thuộc một trong ba nhãn: `[NGUỒN]` (tài liệu chính thức), `[ĐO POC]` (đo thực tế trong PoC, localhost, in-memory, không đại diện production), `[ƯỚC LƯỢNG]` (nhận định kiến trúc, cần benchmark).
- PoC **không đo** RAM, CPU, startup của WebView2/Electron/DevExpress, không đo trên SQL Server thật, không đo tải đồng thời. Các hạng mục này nằm trong kế hoạch benchmark (mục 9.6), không được bịa số.

### 9.2 So sánh hiệu năng định tính giữa các lựa chọn renderer

| Renderer | RAM | CPU | Startup | Căn cứ |
|---|---|---|---|---|
| Native WinForms/DevExpress (B) | Thấp nhất trong các phương án (không có browser engine) | Thấp | Nhanh nhất | `[ƯỚC LƯỢNG]` kiến trúc; cần đo trên app hiện hữu làm baseline |
| WebView2 shell (A) | Cao hơn native: thêm browser process + renderer process + GPU/audio helper processes; các WebView dùng chung user data folder/env thường cùng process group [S10] | Cao hơn native khi render web phức tạp | Chậm hơn native (khởi tạo runtime + tải/tạo DOM) | `[NGUỒN]` mô hình process [S10]; **không có số MB/ms chính thức từ Microsoft**; `[ƯỚC LƯỢNG]` cho thứ hạng |
| Electron | Nặng nhất: đóng gói Chromium + Node trong từng app [S21] | Cao | Chậm | `[NGUỒN]` kiến trúc [S21]; `[ƯỚC LƯỢNG]` thứ hạng |
| Tauri/Photino.NET | Dùng WebView2 chung trên Windows [S22][S23] → tương tự WebView2 về runtime, installer nhỏ hơn (không bundle Chromium) | Tương tự WebView2 + lớp backend | Tương tự WebView2 | `[NGUỒN]` [S22][S23] |
| Avalonia | Native render, không browser engine; thấp hơn WebView2, cao hơn WinForms nhẹ có thể tùy UI | Thấp–trung bình | Nhanh | `[ƯỚC LƯỢNG]` |
| RemoteApp/RDS | Client mỏng, RAM/CPU dồn về server (tính theo số phiên đồng thời) | Trên server | Phụ thuộc kết nối RDS | `[ƯỚC LƯỢNG]` |
| Web browser (C – Web Renderer) | Phụ thuộc trình duyệt đang mở | Tương tự web app | Tải trang lần đầu | `[ƯỚC LƯỢNG]` |

> Kết luận định tính: nếu RAM/startup trên máy trạm là ưu tiên số 1 → native WinForms/DevExpress (B/C) thắng. Nếu cần UI web phong phú trên máy Win10/Win11 cấu hình đủ → WebView2 (A) chấp nhận được nhưng phải đo thực tế trên máy yếu nhất của khách hàng. Không dùng "cảm giác" để chốt ràng buộc phi chức năng.

### 9.3 Kích thước & băng thông (đo PoC)

| Hạng mục | Kích thước / thời gian | Điều kiện |
|---|---|---|
| UI Definition `material-list.page.json` | **6.122 bytes** | `[ĐO POC]` |
| Query 5 dòng (trang đầu, lần gọi đầu tiên) | 1.087 bytes, **60,1 ms** | `[ĐO POC]` client-side, localhost, in-memory; lần đầu gồm warm-up |
| Query 50 dòng | 9.992 bytes, **13,6 ms** | `[ĐO POC]` client-side, localhost |
| Query 200 dòng | 39.681 bytes, **11,3 ms** | `[ĐO POC]` client-side, localhost |
| Query `pageSize=5000` | Bị clamp còn 200 → 39.681 bytes | `[ĐO POC]` kiểm tra giới hạn |
| Definition lần 2 với `If-None-Match` khớp | HTTP 304, **0 byte body** | `[ĐO POC]` |
| WinForms (net462) tải trang + 50 dòng | khoảng **51–72 ms** (các lần chạy khác nhau) | `[ĐO POC]` localhost, in-memory |

**Diễn giải:** payload query tăng gần tuyến tính theo số dòng (≈ 200 bytes/dòng với dữ liệu mẫu), **không phụ thuộc tổng số 40.000 dòng** vì chỉ trả trang hiện tại. Thời gian client-side trên localhost biến động giữa các lần chạy (lần đo lại sau đó cho 50 dòng ≈ 5,9 ms và 200 dòng ≈ 7,1 ms), do đó các con số mili-giây **không** dùng để suy ra latency production (SQL Server + mạng + đồng thời + xác thực). Chúng chỉ xác nhận: (a) định dạng DTO/JSON đủ gọn, (b) cơ chế phân trang/ETag hoạt động đúng.

### 9.4 Thiết kế cho lưới ~40.000 dòng (và lớn hơn)

**Nguyên tắc:** không bao giờ gửi toàn bộ 40.000 dòng trong một payload; grid luôn phân trang/lọc/sắp xếp phía server.

1. **Phân trang server:** `page`/`pageSize` (mặc định 50, tối đa 200) — PoC đã cài đặt và clamp; `page` vượt quá `totalPages` được kẹp về trang cuối (PoC: `page=999999` → trang 800, 50 dòng [ĐO POC]).
2. **Sắp xếp an toàn:** chỉ cho phép `sortField` thuộc các cột `sortable` do publish gate xác nhận; thứ tự luôn có tie-breaker duy nhất (`code` hoặc `id`) để phân trang ổn định.
3. **SQL Server (production, `[ƯỚC LƯỢNG]`):**
   - **Offset pagination** (`ORDER BY ... OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY`): đơn giản, cho phép nhảy trang tùy ý, nhưng càng sâu càng phải quét nhiều dòng bị bỏ qua [S29]; phù hợp cho trang đầu và tập 40.000 dòng nếu index tốt.
   - **Keyset/seek pagination** (`WHERE (sortKey, id) > (@lastKey, @lastId) ORDER BY sortKey, id`): hiệu quả ổn định khi đi tới/trước, cần index phù hợp; không hỗ trợ nhảy trang ngẫu nhiên [S29] → dùng cho "trang sau/trang trước" hoặc cuộn liên tục (nếu bỏ nhảy số trang).
   - **Index:** unique index trên `code` (kiểm tra trùng đồng thời chống race bằng constraint, không chỉ `if exists`); index tổ hợp `(name, code)`, `(status, code)`, `(updatedAt DESC, code)` theo các cột sortable; tránh `SELECT *` — chỉ chiếu các cột trong `dataSource.fields`; dùng `COUNT(*)` tối ưu hoặc ước lượng khi bảng rất lớn.
   - **Truy vấn đếm `totalCount`:** PoC đếm trên mảng trong bộ nhớ; production nên chạy count cùng lúc/cache ngắn hoặc dùng `sys.dm_db_partition_stats`/count tối ưu nếu chấp nhận xấp xỉ; benchmark để chọn.
4. **Nén & cache:** bật response compression (Brotli/gzip) ở gateway/server; `ETag`/`private, immutable` cho definition; dữ liệu grid không cache lâu dài. `Cache-Control` không áp dụng cho query/action (dữ liệu động).
5. **Native DevExpress:** nếu Desktop Renderer cần cuộn/lọc/sắp xếp mượt trên tập rất lớn, DevExpress `GridControl` hỗ trợ **Server Mode và Instant Feedback** cho nguồn dữ liệu lớn: việc lọc/sắp xếp/nhóm được thực hiện phía server [S16]. Lưu ý tài liệu DevExpress nêu giới hạn (ví dụ không hỗ trợ trong `GridLookUpEdit`) [S16]; đây là tối ưu tùy chọn phía renderer, không thay thế API phân trang chung vì Web Renderer vẫn cần query paged. Cần đánh giá thêm chi phí tích hợp với schema trước khi bật.
6. **Web renderer:** Ant Design `Table` hỗ trợ phân trang server-side; virtual scroll chỉ nên dùng cho tập dữ liệu nhỏ đã tải hết [S32], không dùng để thay thế phân trang cho 40.000 dòng.
7. **Partial refresh:** sau mỗi action chỉ tải lại trang hiện tại của grid (PoC: 50 dòng) thay vì toàn bộ trang; giảm DOM re-render và request.

### 9.5 Tác động của thay đổi UI lên hiệu năng

- Thay definition (không rebuild client) làm tăng/giảm số cột, validator, action; đổi UI không đổi schema DTO nên không phát sinh chi phí phát hành app. Tuy nhiên một definition quá lớn (nhiều component/cột) làm tăng thời gian parse/render — cần giới hạn kích thước definition (khuyến nghị e.g. vài chục KB; đo khi có dữ liệu thực) và tách trang khi quá lớn.
- Tải definition lần đầu sau khi đổi version chậm hơn 304 (vẫn rất nhỏ: 6 KB [ĐO POC]).
- Mỗi phiên bản client chỉ hỗ trợ allowlist component/validator hữu hạn → xác suất gặp lỗi "cần cập nhật Shell" thấp nếu publish gate kiểm tra `requiredComponents[].minVersion`.

### 9.6 Kế hoạch benchmark bắt buộc (Phase 0/2)

| Hạng mục đo | Cấu hình / phương pháp | Mục tiêu |
|---|---|---|
| **Baseline hiện tại** | Máy trạm mẫu (máy yếu nhất khách hàng dùng), app WinForms/DevExpress hiện hữu mở trang danh sách tương đương; đo startup, RAM working set, CPU idle + thao tác, thời gian mở trang/lọc/sắp xếp | Có baseline để so sánh, không đoán |
| **API + SQL Server** | 40.000 dòng thật (và dataset 1 triệu dòng nếu dự kiến tăng), SQL Server có index theo thiết kế; đo p50/p95 latency, throughput với 1/10/50 người dùng đồng thời; so sánh offset vs keyset cho trang 1/100/800 | Xác nhận `[ƯỚC LƯỢNG]` ở 9.4; chọn chiến lược phân trang |
| **Web Renderer** | Chrome/Edge trên máy mẫu; đo thời gian tải trang, thời gian render 50/200 dòng, memory tab, độ mượt thao tác | Xác nhận ngưỡng UX |
| **Desktop Renderer (DevExpress)** | GridControl thường vs Server Mode; đo RAM, CPU, thời gian mở form, lọc/sort 40k | Xác nhận lựa chọn Server Mode |
| **WebView2 shell (nếu xem xét A/D1)** | Đo working set tổng của nhóm process (`msedgewebview2.exe` + host), startup, CPU khi idle/sử dụng; so sánh Evergreen vs Fixed | Chốt có cần WebView2 cho nhóm màn hình nào không |
| **Mạng & payload** | Đo bytes response 50/200 dòng, 304, sau nén gzip/Brotli; test mạng LAN/VPN/độ trễ cao | Xác nhận yêu cầu băng thông |
| **Ngưỡng chấp nhận** | Đặt sau khi có baseline: ví dụ API p95 ≤ 1× baseline trang tương đương; RAM client ≤ +X% so với baseline; startup ≤ Y giây; không chốt số cứng trước khi đo | Go/no-go |

> Các ngưỡng `[ƯỚC LƯỢNG]` phải do nhóm dự án chốt sau Phase 0 dựa trên baseline thực tế; báo cáo này không bịa số liệu.

---

## 10. Compatibility Matrix

### 10.1 Ma trận OS × lựa chọn công nghệ

Ký hiệu: ✅ hỗ trợ chính thức/theo tài liệu; ⚠️ chạy được nhưng có điều kiện/cảnh báo (hết hỗ trợ, bảo mật, cấu hình đặc biệt); ❌ không hỗ trợ/không khuyến nghị; — không áp dụng.

| OS (máy khách) | WinForms net462/4.8.1 + DevExpress 24.2 (hiện tại) | WinForms .NET 10 + DevExpress ≥ v26.2 | WebView2 Evergreen (host net48.1) | WebView2 (bản 109 trên Win7) | Blazor Hybrid (.NET 10/11) | Web/PWA (Edge/Chromium ≥110) |
|---|---|---|---|---|---|---|
| **Windows 7 SP1** | ⚠️ Chạy được (4.6.2 cài được trên Win7 SP1 [S4]) nhưng .NET Framework 4.6.2 hết hỗ trợ 13/01/2027 [S1]; Win7 đã hết hỗ trợ mở rộng 01/2023 | ❌ .NET 10 không hỗ trợ Win7 [S3] | ❌ WebView2 Runtime ≤109 là bản cuối, không có security update [S9] | ❌ Không nhận bản vá bảo mật; SDK 1.0.1519.0+ bỏ hỗ trợ Win7 [S9] | ❌ cần .NET hiện đại [S19][S20] | ❌ Edge 109/Chromium 109 là bản cuối [S9][S21] |
| **Windows 10 22H2 (Home/Pro)** | ⚠️ Chạy tốt về kỹ thuật (4.8.1); OS hết hỗ trợ 14/10/2025 [S5]; ESU người dùng đến 12/10/2027 [S6]; nên nâng 4.6.2 → 4.8.1 | ❌ Không nằm trong danh sách OS hỗ trợ .NET 10 (chỉ Win10 LTSC/Enterprise) [S3] | ✅ WebView2/Edge tiếp tục cập nhật trên Win10 22H2 đến ít nhất 10/2028, không cần ESU [S7]; host net48.1 | — (bản 109 quá cũ, không dùng) | ❌ .NET 10/11 không hỗ trợ chính thức bản không-LTSC [S3] | ✅ trình duyệt còn cập nhật đến ≥10/2028 [S7] |
| **Windows 10 LTSC 2019 (1809)** | ✅ | ✅ .NET 10 hỗ trợ Win10 LTSC 1809 [S3]; DevExpress ≥ v26.2 [S13] | ✅ | — | ✅ | ✅ |
| **Windows 10 LTSC 2021 (21H2)** | ✅ | ✅ [S3][S13] | ✅ | — | ✅ | ✅ |
| **Windows 11 23H2/24H2/25H2/26H1** | ✅ | ✅ [S3][S13] | ✅ | — | ✅ | ✅ |
| **Windows Server 2016/2019/2022 (host backend/RDS)** | ✅ (RDS host app hiện hữu) | ✅ backend .NET 10 (Windows Server 2012+ theo [S3]) | — | — | — | ✅ |

**Ghi chú quan trọng cho ma trận:**
- Cột "WinForms .NET 10 + DevExpress ≥ v26.2" chưa áp dụng ngay hôm nay: DevExpress v26.2 yêu cầu tối thiểu .NET 10 + Visual Studio 2026, còn nhánh .NET Framework 4.6.2 của DevExpress giữ nguyên (VS 2022) [S13]. v26.1 vẫn hỗ trợ .NET 8 + VS 2022 (theo [S12][S13]).
- DevExpress v24.2: tối thiểu .NET Framework 4.6.2 và .NET 8; assembly .NET Framework chạy trên .NET Framework 4.8.1 [S12]. Vì vậy nhánh desktop hiện tại nên nâng runtime lên **.NET Framework 4.8.1** trước mốc 13/01/2027 mà không cần đổi DevExpress.
- WebView2 không chạy được với môi trường mạng/UNC cho Fixed Version và Fixed Version >250 MB, không tự cập nhật [S8] — nếu chọn phải có kế hoạch cập nhật.
- Windows 10 22H2 phổ thông: nếu doanh nghiệp còn máy loại này, kế hoạch nâng lên LTSC/Win11 hoặc chấp nhận rủi ro không được hỗ trợ chính thức cho app .NET 10/Blazor Hybrid; WebView2 + host .NET Framework 4.8.1 là vùng đệm kỹ thuật.

### 10.2 Ma trận phiên bản thành phần (tóm tắt)

| Thành phần | Phiên bản PoC / hiện tại | Khuyến nghị đích | Ghi chú |
|---|---|---|---|
| Backend BFF/UI Management | PoC: .NET 10 | **.NET 10 LTS** (EOS 14/11/2028) | Không chọn .NET 9/8 (EOS 10/11/2026) [S2] |
| WinForms Desktop Renderer (nhánh tương thích) | net462, C# 6, control chuẩn | net462 → nâng 4.8.1 + DevExpress 24.2 (cầu nối) | .NET Framework 4.6.2 EOS 13/01/2027 [S1][S12] |
| WinForms Desktop Renderer (nhánh mới) | — | .NET 10 + DevExpress ≥ v26.2 + VS 2026 | Chỉ chạy trên Win10 LTSC/Win11 [S3][S13] |
| Web Renderer | PoC: vanilla JS | React + Ant Design (bản LTS nội bộ, kiểm soát dependency) | Có thể đóng gói PWA cho trình duyệt |
| Hợp đồng dùng chung | `netstandard2.0`, C# 6, Newtonsoft.Json | Giữ `netstandard2.0`/`net462`-compatible; cân nhắc System.Text.Json khi bỏ hẳn net462 | Đảm bảo server .NET 10 và client net462 dùng chung DTO |
| WebView2 | — | Chỉ cân nhắc sau Phase 2 trên Win10/Win11 | Evergreen khuyến nghị; Fixed Version cần kế hoạch cập nhật [S8] |
| Blazor Hybrid | — | Chỉ cho app mới .NET 10/11 trên OS hỗ trợ | Không cho Win7/Win10 bản không-LTSC [S3][S19] |

---

## 11. Prototype Implementation Plan

### 11.1 Mục tiêu PoC

Chứng minh trên một trang thực tế (Danh mục vật tư):
1. UI Definition tải từ server, không hard-code UI trong client;
2. Grid phân trang trên tập 40.000 dòng; form thêm/sửa; validation hai phía; CRUD; phân quyền Thêm/Sửa/Xóa theo người dùng;
3. **Cùng một UI Definition** render trên Web Renderer và Desktop Renderer WinForms biên dịch cho **.NET Framework 4.6.2 / C# 6**;
4. Không có mã C#/JS nào từ server được thực thi.

### 11.2 Cấu trúc solution

```text
sdui-poc/
├── SduiPoC.sln
├── samples/material-list.page.json          ← bản copy dùng khi chạy server (link từ ..\..\samples)
├── src/
│   ├── Sdui.Contracts/                      netstandard2.0, C# 6
│   │   ├── Sdui.Contracts.csproj
│   │   └── UiContracts.cs                   (UiPageDefinition, UiNode, UiFormDefinition, UiActionDefinition,
│   │                                         PageSessionResponse, QueryRequest/Response, ActionRequest/Response, lỗi...)
│   ├── SduiPoC.Server/                      net10.0, ASP.NET Core minimal API
│   │   ├── Program.cs                       (endpoint runtime, demo users, action handlers)
│   │   ├── DefinitionCatalog.cs             (load + publish gate + ETag SHA-256 + sortable allowlist)
│   │   ├── MaterialStore.cs                 (seed 40.000 vật tư in-memory, query/create/update/delete + rowVersion)
│   │   └── wwwroot/{index.html, styles.css, app.js}   (Web Renderer vanilla JS)
│   └── SduiPoC.WinForms/                    net462, LangVersion 6, WinExe
│       ├── Program.cs                       (khởi động shell hoặc --selftest)
│       ├── SduiClient.cs                    (HttpClient + cache đĩa + ETag/304 + lỗi có cấu trúc)
│       ├── ShellForm.cs                     (dựng toolbar/grid từ definition, paging, sort, permission)
│       ├── FormDialog.cs                    (form động từ UiFormDefinition, validate, lỗi field)
│       ├── FormSubmitResult.cs
│       └── SelfTest.cs                      (kiểm chứng tự động trên net462)
└── tests/
    ├── SduiPoC.CompatCheck/                 net462 console chạy SelfTest("editor")
    ├── smoke-test.mjs                       Node 18+ kiểm thử API + renderer data flow (46 check)
    └── compat-report.txt                    kết quả lần chạy gần nhất (22/22 PASS)
schemas/ui-definition.schema.json            JSON Schema 2020-12
samples/material-list.page.json              UI Definition mẫu
```

### 11.3 Cách một definition chạy trên hai renderer

```text
                   ┌─────────────────────────────┐
                   │ samples/material-list.page.json │  (cùng 1 file, mds.materials.list@1.0.0)
                   └───────────────┬─────────────┘
        GET session/definition     │      GET session/definition
        ┌──────────────────────────┴──────────────────────────┐
        ▼                                                     ▼
┌──────────────────────┐                           ┌──────────────────────────┐
│ Web Renderer (app.js)│                           │ ShellForm (net462)       │
│ renderPage(def)      │                           │ LoadPageAsync → BuildPage│
│  page → header       │                           │  toolbar → Buttons       │
│  toolbar → buttons   │                           │  dataGrid → DataGridView │
│  dataGrid → <table>  │                           │  form → FormDialog       │
│  visibleWhen/permission│                         │  EvalPredicate/Can()     │
└─────────┬────────────┘                           └───────────┬──────────────┘
          │ POST /runtime/query, /runtime/action                │ SduiClient.QueryAsync/ActionAsync
          └───────────────────────────┬────────────────────────┘
                                      ▼
                        ┌───────────────────────────┐
                        │ SduiPoC.Server (.NET 10)  │
                        │ runtime endpoints + gate  │
                        │ MaterialStore (40k rows)  │
                        └───────────────────────────┘
```

Điểm chung thể hiện qua mã:
- Cả hai đọc `layout.children` để tìm `toolbar` và `dataGrid`; cột lấy từ `dataGrid.columns` (`field`, `label`, `width`, `sortable`, `type`, `options`, `format`).
- Cả hai áp dụng `visibleWhen` bằng cùng logic predicate (`permission`, `all`, `any`, `not`) và kiểm tra `action.permission` với `effectivePermissions`.
- Cả hai gọi cùng 4 endpoint; cùng gửi `definitionVersion`; cùng xử lý `409 UI_VERSION_CONFLICT` bằng tải lại session/definition; cùng gửi `IdempotencyKey`.
- Cả hai chỉ làm mới grid khi `onSuccess.refresh` chứa `materialsGrid`; không dựng lại toàn trang.

### 11.4 DTO & mã C# 6 tiêu biểu (biên dịch thật trên net462)

DTO dùng chung (trích `UiContracts.cs`, `netstandard2.0`, C# 6 — không dùng record/init/tuple):

```csharp
public class PageSessionResponse
{
    public string PageId { get; set; }
    public string Version { get; set; }
    public string DefinitionEtag { get; set; }
    public string DefinitionUrl { get; set; }
    public List<string> EffectivePermissions { get; set; }
    public string UserId { get; set; }
    public string UserDisplayName { get; set; }
}

public class QueryRequest
{
    public string DefinitionVersion { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public string SortField { get; set; }
    public string SortDirection { get; set; }
}

public class ActionRequest
{
    public string DefinitionVersion { get; set; }
    public string RecordId { get; set; }
    public Dictionary<string, string> Payload { get; set; }
    public string RowVersion { get; set; }
    public string IdempotencyKey { get; set; }
}
```

Gọi API & cache trong `SduiClient` (rút gọn; lưu ý C# 6: `async` không có tham số `out`, dùng thuộc tính `LastDefinitionFromCache`; JSON camelCase với `CamelCaseNamingStrategy` và `ProcessDictionaryKeys = false` để giữ đúng key của `Payload`):

```csharp
public async Task<UiPageDefinition> GetDefinitionAsync(PageSessionResponse session)
{
    LastDefinitionFromCache = false;
    string cachedJson = ReadCachedDefinition(session);
    string cachedEtag = ReadCachedEtag(session);
    HttpResult res = await SendAsync(HttpMethod.Get, session.DefinitionUrl, null,
        cachedJson != null ? cachedEtag : null).ConfigureAwait(false);

    if (res.StatusCode == 304 && cachedJson != null)
    {
        // 304: cache ETag còn hợp lệ — vẫn ONLINE, không phải offline fallback
        return JsonConvert.DeserializeObject<UiPageDefinition>(cachedJson, JsonSettings);
    }
    if (!res.IsSuccess)
    {
        if (res.StatusCode == 0 && cachedJson != null)
        {
            LastDefinitionFromCache = true;   // chỉ fallback khi lỗi mạng
            return JsonConvert.DeserializeObject<UiPageDefinition>(cachedJson, JsonSettings);
        }
        throw BuildException(res);
    }
    WriteCachedDefinition(session, res.Body, res.ETag);   // lưu definition + etag
    return JsonConvert.DeserializeObject<UiPageDefinition>(res.Body, JsonSettings);
}
```

Dựng toolbar/grid từ definition trong `ShellForm.BuildPage` (rút gọn, C# 6):

```csharp
UiNode toolbar = FindNode(def.Layout, "toolbar");
if (toolbar != null && toolbar.Children != null)
{
    foreach (UiNode btnNode in toolbar.Children)
    {
        Button b = new Button();
        b.Text = btnNode.Label;
        b.Tag = btnNode.Id;
        UiActionDefinition act;
        if (def.Actions != null && def.Actions.TryGetValue(btnNode.Action, out act))
        {
            ToolbarItem item = new ToolbarItem();
            item.Button = b;
            item.Node = btnNode;
            item.Action = act;
            _toolbarItems.Add(item);
            b.Click += async delegate(object s, EventArgs e) { await OnToolbarActionAsync(btnNode); };
            _toolbarPanel.Controls.Add(b);
        }
    }
}
// Cột grid: DataGridViewTextBoxColumn { Name = col.Field, HeaderText = col.Label,
// FillWeight = col.Width > 0 ? col.Width : 140, SortMode = DataGridViewColumnSortMode.NotSortable }
```

Validate form khai báo (`FormDialog.ClientValidate`, C# 6) — chỉ để UX, server kiểm tra lại:

```csharp
foreach (UiFormField f in _form.Fields)
{
    string v;
    if (!values.TryGetValue(f.Field, out v)) v = "";
    if (f.Required && string.IsNullOrWhiteSpace(v)) { errors[f.Field] = "Bắt buộc nhập."; continue; }
    if (f.Validators == null) continue;
    foreach (UiValidator rule in f.Validators)
    {
        if (rule.Rule == "maxLength")
        {
            int max;
            if (int.TryParse(rule.Value, out max) && v.Length > max)
                errors[f.Field] = string.Format("Tối đa {0} ký tự.", max);
        }
        else if (rule.Rule == "pattern" && v.Length > 0)
        {
            bool ok;
            try { ok = Regex.IsMatch(v, rule.Value); } catch (ArgumentException) { ok = false; }
            if (!ok) errors[f.Field] = string.IsNullOrEmpty(rule.Message) ? "Giá trị không hợp lệ." : rule.Message;
        }
    }
}
```

### 11.5 Cách chạy và kiểm chứng

Yêu cầu: .NET SDK 10 hoặc 11 (PoC build bằng SDK 11.0.101, server target `net10.0`, client target `net462` có package `Microsoft.NETFramework.ReferenceAssemblies`), Node 18+ cho smoke test.

```bash
# 1) Build toàn solution
cd sdui-poc
dotnet build SduiPoC.sln

# 2) Chạy server (cổng 5080)
dotnet run --project src/SduiPoC.Server --urls http://localhost:5080

# 3) Web Renderer: mở http://localhost:5080/ trên trình duyệt (chọn user admin/editor/viewer)

# 4) Smoke test API + renderer data flow (cần server đang chạy)
node tests/smoke-test.mjs http://localhost:5080

# 5) Kiểm chứng Desktop Renderer trên .NET Framework 4.6.2 (C# 6)
tests/SduiPoC.CompatCheck/bin/Debug/net462/SduiPoC.CompatCheck.exe http://localhost:5080 tests/compat-report.txt

# 6) Chạy shell WinForms tương tác
src/SduiPoC.WinForms/bin/Debug/net462/SduiPoC.WinForms.exe http://localhost:5080 editor

# 7) Validate UI Definition bằng JSON Schema 2020-12 (tùy chọn)
npx --yes ajv-cli@5 validate -s ../schemas/ui-definition.schema.json -d ../samples/material-list.page.json --spec=draft2020 --strict=false
```

Ghi chú: đường dẫn `schemas/` và `samples/` nằm ở thư mục cha của `sdui-poc/` (bản copy `sdui-poc/samples/material-list.page.json` được dùng khi build/chạy server).

### 11.6 Ánh xạ DevExpress (thiết kế — chưa compile trong môi trường PoC)

Môi trường thực hiện báo cáo **không cài assembly DevExpress**, nên Desktop Renderer PoC dùng control chuẩn WinForms (đã compile và kiểm thử trên net462/C# 6). Khi tích hợp DevExpress 24.2, chỉ thay lớp control implementation, giữ nguyên schema/DTO/logic:

| Semantic | WinForms PoC (đã compile) | Thay bằng DevExpress 24.2 (dự kiến, chưa compile) |
|---|---|---|
| button | `System.Windows.Forms.Button` | `DevExpress.XtraEditors.SimpleButton` (hoặc `BarButtonItem`) |
| grid | `DataGridView` | `DevExpress.XtraGrid.GridControl` + `GridView`; tùy chọn bật Server Mode/Instant Feedback cho dữ liệu lớn [S16] |
| textField | `TextBox` | `DevExpress.XtraEditors.TextEdit` |
| lookUp | `ComboBox` (DropDownList) bind `ComboItem` | `DevExpress.XtraEditors.LookUpEdit` (hoặc `SearchLookUpEdit` nếu cần tìm kiếm) |
| select | `ComboBox` | `DevExpress.XtraEditors.ComboBoxEdit` |
| date (mở rộng) | `DateTimePicker` | `DevExpress.XtraEditors.DateEdit` |
| form dialog | `Form` | `DevExpress.XtraEditors.XtraForm` |
| error provider | `Label` lỗi cạnh field | `DevExpress.XtraEditors.DXErrorProvider.DXErrorProvider` (hiển thị lỗi cho editor kế thừa `BaseEdit` [S18]) + `DXValidationProvider`/code kiểm tra allowlist |

Đoạn mã minh họa (không biên dịch, cần DevExpress assembly):

```csharp
// using DevExpress.XtraEditors; using DevExpress.XtraGrid;
private Control CreateText(UiFormField f)
{
    TextEdit edit = new TextEdit();                 // thay TextBox
    edit.Properties.NullValuePrompt = f.Placeholder; // placeholder từ definition
    return edit;
}
private Control CreateLookUp(UiFormField f, List<LookupItem> items)
{
    LookUpEdit edit = new LookUpEdit();             // thay ComboBox
    edit.Properties.DataSource = items;
    edit.Properties.ValueMember = f.ValueField;     // "id"
    edit.Properties.DisplayMember = f.TextField;    // "name"
    edit.Properties.NullText = "-- Chọn --";
    return edit;
}
// Grid: GridControl gc = new GridControl(); GridView gv = gc.MainView as GridView;
//       gc.DataSource = serverPagedDataSource;  // hoặc dùng Server Mode cho lưới native lớn
```

Rủi ro cần xử lý khi tích hợp thật: `DXErrorProvider` cần `BaseEdit`/control tương thích và vòng đời container; `LookUpEdit` binding khác `ComboBox` (`EditValue` kiểu object); `GridControl` cấu hình cột động qua `GridView.Columns` cần map `visibleIndex`, `caption`, `fieldName`, `width`; Server Mode yêu cầu nguồn dữ liệu triển khai giao diện riêng và có giới hạn (ví dụ không hỗ trợ `GridLookUpEdit`) [S16]. Tất cả phải được compile + test trên DevExpress 24.2/net462 (4.8.1) trước khi thay PoC.

### 11.7 Kết quả kiểm chứng

| Hạng mục | Kết quả | Bằng chứng |
|---|---|---|
| Build solution (server net10.0, WinForms net462/C# 6, CompatCheck net462/C# 6, Contracts netstandard2.0/C# 6) | **0 warning, 0 error** | `dotnet build SduiPoC.sln` |
| Smoke test API + Web Renderer data flow | **46/46 PASS** | `node tests/smoke-test.mjs http://localhost:5080` |
| Kiểm chứng Desktop Renderer trên .NET Framework 4.6.2 (CLR 4.0.30319.42000) | **22/22 PASS, exit code 0** | `tests/compat-report.txt` |
| Kiểm chứng Web Renderer bằng trình duyệt | PASS các luồng: tải trang 50 dòng; viewer ẩn cả 3 nút; editor thấy Thêm/Sửa (Sửa bật sau khi chọn dòng), ẩn Xóa; thêm mới có validate client + server; trùng mã báo lỗi inline; xóa có xác nhận; sau thêm/xóa pager cập nhật 40.000 ↔ 40.001 và dữ liệu test đã dọn sạch | Kiểm tra DOM/state qua browser automation (môi trường không xuất được ảnh chụp viewport) |
| JSON Schema 2020-12 | File mẫu `valid`; thêm `"script"` vào node bị từ chối (`additionalProperties`) | `ajv-cli@5 --spec=draft2020` |
| Phân quyền server | viewer gọi tạo mới → 403; editor gọi xóa → 403; thiếu header → 401; admin đủ quyền | smoke test + CompatCheck |
| Concurrency | Sửa/xóa với `rowVersion` cũ → 409 `CONCURRENCY_CONFLICT` | smoke test + CompatCheck |
| Version conflict | Query/action với `definitionVersion` cũ → 409 `UI_VERSION_CONFLICT` | smoke test + CompatCheck |
| Cache/offline | Definition lần 2 → 304 (vẫn online, không phải offline fallback); mất mạng có cache → offline chỉ đọc | SelfTest + code WinForms/web |
| Dọn dữ liệu test | Tổng bản ghi trở lại 40.000 sau khi test xóa bản ghi tạo mới | smoke test + browser flow |

Số đo PoC: xem mục 9.3 (tất cả gắn nhãn `[ĐO POC]`, localhost, in-memory).

### 11.8 Hạn chế của PoC (trung thực)

- **Chưa tích hợp DevExpress thật** (chỉ dùng control chuẩn WinForms); chưa có UI/DB admin cho publish/rollback/canary; definition nạp từ file và một version active.
- **Xác thực demo** bằng header `X-Demo-User`; chưa có OAuth/OIDC/PKCE, chưa có phân quyền theo dữ liệu.
- **In-memory store** 40.000 dòng (chưa phải SQL Server, index, khóa, transaction thật); `IdempotencyKey` gửi nhưng server chưa dedup.
- **Web Renderer vanilla JS** để chứng minh schema/DTO, chưa phải React + AntD; chưa có CSP/UI test tự động; chưa có tải đồng thời.
- **Chưa benchmark** RAM/CPU/startup WebView2 (WebView2 chưa được dựng trong PoC), chưa có kịch bản offline ghi dữ liệu (chỉ đọc), chưa có multi-tenant/canary/rollback runtime.
- Chỉ có một trang/definition; chưa test nhiều trang dùng chung component hoặc custom component.

---

## 12. Risks & Limitations

| # | Rủi ro / Hạn chế | Xác suất | Tác động | Giảm thiểu / Quản lý |
|---|---|---|---|---|
| 1 | **Schema không phủ được màn hình phức tạp** (master-detail, wizard nhiều bước, pivot, chart, báo cáo, màn hình DevExpress đặc thù) dẫn tới phình schema hoặc viết lại DevExpress trong web | Cao | Cao | Dùng **screen eligibility checklist** (mục 5.5); chỉ migrate CRUD/grid/form; giữ màn hình phức tạp native; thêm component mới chỉ khi có ≥2–3 nhu cầu lặp lại; không hứa "mọi màn hình". |
| 2 | **Renderer divergence**: cùng definition nhưng Web và WinForms hiển thị/hành xử khác nhau | Trung bình–cao | Cao | Bộ semantic component tối thiểu; golden JSON fixtures + contract test dùng chung (permission, validator, action/refresh); test visual/regression; đưa khác biệt đã biết thành tài liệu. |
| 3 | **Windows 7 không chạy được WebView2/.NET 10/Blazor**; WebView2 bản 109 không còn bản vá bảo mật [S3][S9] | Cao | Cao | Không đưa Win7 vào shell hiện đại; cầu nối RemoteApp/RDS [S25][S26] hoặc nâng cấp OS/Win10 LTSC/Win11; app native net462/4.8.1 + DevExpress 24.2 chỉ là giải pháp tạm và có rủi ro bảo mật riêng của OS. |
| 4 | **.NET Framework 4.6.2 hết hỗ trợ 13/01/2027**; DevExpress 24.2 gắn net462; chuyển lên .NET 10 yêu cầu DevExpress ≥ v26.2 + VS 2026 [S1][S12][S13] | Cao | Cao | Nâng 4.6.2 → 4.8.1 ngay (cập nhật tại chỗ, giữ DevExpress 24.2); lập kế hoạch nâng DevExpress/.NET 10 cho desktop nhánh mới trong Phase 3; tránh phụ thuộc tính năng mới DevExpress trước khi nâng. |
| 5 | **Windows 10 22H2 hết hỗ trợ 14/10/2025** (ESU người dùng đến 12/10/2027; doanh nghiệp tối đa 3 năm); .NET 10 chỉ hỗ trợ Win10 LTSC/Enterprise [S3][S5][S6] | Cao | Trung bình–cao | Kiểm kê OS; kế hoạch nâng Win10 LTSC/Win11 trước khi chuẩn hóa .NET 10 trên desktop; vùng đệm WebView2 + host net48.1 chỉ là kỹ thuật, không phải chính sách hỗ trợ chính thức của .NET 10. |
| 6 | **Vượt quyền từ client** (bật nút ẩn/gọi API trực tiếp) | Trung bình | Cao | Kiểm tra quyền server-side mỗi request (OWASP) [S28]; kiểm tra theo dữ liệu trong service; test bảo mật tự động viewer/editor/admin; không bao giờ tin `effectivePermissions` client gửi lên. |
| 7 | **Chèn mã độc qua definition/XSS/custom component** | Thấp–trung bình | Cao | Schema `additionalProperties:false`; publish gate; CSP + `textContent`/React escaping; không `innerHTML`/`eval`; custom component ký số, cài cục bộ, review code; không tải binary từ server. |
| 8 | **Lệch version definition ↔ API/Runtime** khiến client gọi sai hoặc render sai | Trung bình | Trung bình–cao | SemVer + `definitionVersion` mọi request + 409 reload [S30]; publish gate fail-fast + contract test trước publish; `requiredComponents`/`minRuntime`; hỗ trợ song song nhiều version khi cần. |
| 9 | **Hiệu năng lưới/SQL và concurrency** (count chậm, offset sâu, khóa dòng, nhiều người sửa) | Trung bình | Trung bình–cao | Benchmark SQL Server thật (mục 9.6); index + keyset cho deep paging [S29]; `maxPageSize=200`; `rowVersion` optimistic concurrency; `IdempotencyKey` dedup; tùy chọn DevExpress Server Mode [S16]. |
| 10 | **Rò rỉ dữ liệu/token qua cache, log, máy dùng chung** | Trung bình | Cao | Token trong bộ nhớ/DPAPI; cache definition không chứa dữ liệu nghiệp vụ; xóa cache khi đăng xuất; không log token/PII; mã hóa cache dữ liệu nếu có; CSP. |
| 11 | **Chi phí & độ phức tạp bảo trì tăng** (schema, 2 renderer, test ma trận, OAuth, publish pipeline) | Trung bình–cao | Trung bình | Phạm vi hẹp ban đầu; tái sử dụng schema/fixture; codegen tài liệu từ schema; đo lường lợi ích (số màn hình dùng chung, thời gian triển khai giảm); đánh giá lại sau mỗi phase, dừng mở rộng nếu ROI thấp. |
| 12 | **Kỳ vọng sai ("một shell nhỏ thay tất cả")** dẫn tới thất bại dự án | Trung bình | Cao | Truyền thông kết luận "khả thi có điều kiện"; định nghĩa rõ phạm vi Phase 1 (3–5 màn hình CRUD); không cam kết thay thế toàn bộ DevExpress. |
| 13 | **Phụ thuộc nhà cung cấp/license** (DevExpress, XAF nếu chọn, RDS CAL, AntD/React OSS) | Trung bình | Trung bình | Rà soát license trước Phase 1; giữ UI Definition/schema trung lập để có thể đổi renderer; tránh XAF nếu muốn giữ tính trung lập schema. |
| 14 | **Ghi offline và xung đột dữ liệu** nếu mở rộng sau này | Trung bình | Trung bình–cao | Giữ offline ở mức chỉ đọc trong phạm vi này; nếu cần ghi offline phải thiết kế outbox/idempotency/conflict resolution riêng và đánh giá lại. |
| 15 | **Over-engineering**: thêm abstraction/component/version khi chưa có nhu cầu | Trung bình | Trung bình | Nguyên tắc YAGNI: chỉ thêm khi ≥2 trang/ERP cần hoặc yêu cầu bảo mật/vận hành bắt buộc; modular monolith trước; 8 component chuẩn ban đầu. |

**Hạn chế của báo cáo:** chưa có benchmark phần cứng thực, chưa tích hợp DevExpress thật, chưa triển khai thử với dữ liệu SQL Server và người dùng đồng thời; các đánh giá định tính cần được xác nhận bằng PoC mở rộng ở Phase 0–1.

---

## 13. Migration Roadmap

Nguyên tắc: **không viết lại toàn bộ ERP**; triển khai theo lát cắt màn hình; mỗi phase có tiêu chí go/no-go; hệ thống cũ chạy song song trong suốt quá trình chuyển đổi. Ước lượng thời gian là `[ƯỚC LƯỢNG]`, cần hiệu chỉnh sau Phase 0.

### Phase 0 — Đánh giá & chuẩn bị (2–4 tuần `[ƯỚC LƯỢNG]`)

- **Kiểm kê 4 ERP (MDS, MLG2, RAF, MOP):** danh sách màn hình theo module; phân loại theo eligibility checklist (CRUD/grid/form vs phức tạp/đặc thù); ước lượng màn hình dùng chung được giữa các ERP.
- **Kiểm kê hạ tầng người dùng:** tỷ lệ Win7, Win10 22H2, Win10 LTSC, Win11; khả năng nâng OS; hiện diện WebView2 Runtime; ràng buộc mạng/VPN.
- **Rà soát vòng đời:** xác nhận lộ trình nâng .NET Framework 4.6.2 → 4.8.1 (trước 13/01/2027); kế hoạch DevExpress 24.2 → ≥ v26.2 + .NET 10 + VS 2026 cho nhánh desktop mới.
- **Baseline benchmark** theo mục 9.6; **threat model**; đánh giá nhanh XAF (1–2 tuần) nếu cần so sánh buy-vs-build.
- **Đầu ra:** báo cáo phạm vi, danh sách 3–5 màn hình pilot, ngưỡng hiệu năng/bảo mật, quyết định go/no-go Phase 1.

### Phase 1 — Nền tảng & PoC mở rộng (4–8 tuần `[ƯỚC LƯỢNG]`)

- Backend **.NET 10 LTS**: BFF + UI Management module; SQL Server metadata (`UiModules`, `UiDefinitions`, `UiDeployments`, `UiComponentRegistry`, `UiAuditLog`); publish gate + validate schema 2020-12; API runtime; OAuth 2.0/OIDC + PKCE (system browser cho desktop).
- **Schema 1.0** + 8 component chuẩn; **Web Renderer** React + Ant Design; **Desktop Renderer** net462→4.8.1 + DevExpress 24.2 (thay control chuẩn bằng DevExpress, giữ nguyên schema/DTO/logic đã kiểm chứng).
- Migrate **3–5 màn hình CRUD/grid/form** giá trị cao từ MDS (ví dụ Danh mục vật tư, nhà cung cấp, kho…) chạy song song với màn hình cũ (feature flag/chọn trang).
- Hạ tầng test: unit, contract 2 renderer, smoke API, security tests (phân quyền/concurrency), schema tests.
- **Go/no-go:** 3–5 màn hình chạy ổn trên staging; benchmark đạt ngưỡng Phase 0; không có lỗ hổng bảo mật nghiêm trọng; chi phí migrate một màn hình thấp hơn ngưỡng chấp nhận so với làm WinForms truyền thống.

### Phase 2 — Mở rộng có kiểm soát (8–12 tuần `[ƯỚC LƯỢNG]`)

- Mở rộng thêm màn hình đủ điều kiện (ưu tiên màn hình lặp lại giữa MDS/MLG2/RAF/MOP); bổ sung component mới khi có nhu cầu lặp lại; custom component đầu tiên (nếu có) theo quy trình ký số + allowlist.
- Vận hành: publish/canary/rollback UI, audit log, dashboard lỗi; cache offline chỉ đọc; idempotency persisted; benchmark SQL Server với dữ liệu thật (40.000+ dòng), tối ưu index/paging; tùy chọn DevExpress Server Mode.
- Quy trình đào tạo tác giả schema; công cụ soạn/validate JSON.
- **Go/no-go:** tỷ lệ màn hình dùng chung đạt mục tiêu; thời gian triển khai UI mới giảm rõ so với baseline; không tăng sự cố vận hành; ROI dương.

### Phase 3 — Hiện đại hóa nền tảng & Win7 (song song, 3–6 tháng `[ƯỚC LƯỢNG]`)

- **Windows 7:** lập kế hoạch thay thế/nâng cấp OS; trong thời gian chờ dùng RemoteApp/RDS cho nhóm Win7 [S25][S26] hoặc giữ màn hình native hiện hữu (không WebView2). Không phát triển tính năng mới dựa trên WebView2 cho Win7.
- **Windows 10 22H2:** nâng lên Win10 LTSC 2021/Win11 (hoặc chấp nhận rủi ro có văn bản); kiểm kê thiết bị.
- **.NET Framework:** nâng 4.6.2 → 4.8.1 (giữ DevExpress 24.2) làm bước đệm bắt buộc trước 13/01/2027; sau đó lập kế hoạch desktop renderer nhánh mới trên **.NET 10 + DevExpress ≥ v26.2 + VS 2026** cho Win10 LTSC/Win11 [S3][S13].
- **Đánh giá WebView2/Blazor Hybrid** chỉ cho các trang web-heavy/ứng dụng mới trên OS được hỗ trợ, sau khi Web Renderer ổn định và có benchmark; không bắt buộc cho thành công của SDUI.
- **Go/no-go:** tỷ lệ máy Win7/Win10 22H2 giảm dưới ngưỡng kế hoạch; nhánh desktop net48.1/DevExpress 24.2 được hỗ trợ ổn định.

### Phase 4 — Hợp nhất & tối ưu dài hạn

- Chia sẻ module/definition giữa 4 ERP theo Module Registry; loại bỏ dần các màn hình trùng lặp; giữ màn hình phức tạp native (không ép chuyển).
- Rà soát định kỳ schema (SemVer), component registry, license, bảo mật, benchmark; đánh giá có cần thêm renderer thứ ba (mobile) — chỉ khi có nhu cầu thật.
- Vận hành BFF/UI Management ở chế độ cô lập phù hợp (có thể tách service nếu lưu lượng/đội ngũ đòi hỏi, không tách sớm).

### Điểm rollback & nguyên tắc dừng

- Mỗi màn hình SDUI có thể bị loại khỏi phạm vi và quay lại màn hình native hiện hữu (gate bằng feature flag/active page list); definition version có thể rollback bằng con trỏ `ActiveVersion`.
- Nếu sau Phase 1/2 số màn hình đủ điều kiện quá ít hoặc chi phí migrate > lợi ích: dừng mở rộng, giữ PoC cho mục đích học tập/nghiên cứu, tập trung vào nâng nền tảng (Net/OS/DevExpress) và các giải pháp triển khai khác (ClickOnce/RDS).

---

## 14. Final Recommendation

### 14.1 Trả lời trực tiếp câu hỏi cuối cùng

> **"Có thể xây dựng một nền tảng UI tập trung, trong đó Client chỉ cần một Desktop Shell nhỏ, mọi module và giao diện được tải từ Server, đồng thời hỗ trợ cả Web và Native WinForms mà không phải phát triển hai hệ thống nghiệp vụ độc lập hay không?"**

**Trả lời: Khả thi có điều kiện (conditionally feasible).**

- **Phần khả thi và đã được chứng minh:** tách **UI Definition khai báo** khỏi **business logic dùng chung** ở backend; một định nghĩa JSON trung lập renderer được cả **Web Renderer** và **Desktop Renderer WinForms (net462/C# 6)** hiển thị cho lớp màn hình **CRUD/danh sách/form/grid**; thay đổi UI/module trên server được client nhận không cần cài lại; phân quyền/validation/nghiệp vụ chỉ nằm ở server và được kiểm tra mọi request; không gửi mã thực thi từ server. PoC đã build sạch (0 warning/error), 46/46 check API+web, 22/22 check net462, schema chặn field lạ, và dữ liệu test được dọn sạch.
- **Phần không khả thi/không nên cam kết:**
  1. **"Mọi module, mọi giao diện"**: màn hình phức tạp/đặc thù DevExpress không nên và không thể mô tả hết bằng schema ban đầu; ép chuyển sẽ phình schema hoặc viết lại DevExpress.
  2. **"Mọi máy khách" kể cả Windows 7**: .NET 10 không hỗ trợ Win7 [S3]; WebView2 trên Win7 đóng băng ở bản 109, không còn security update [S9]; Blazor Hybrid cũng yêu cầu .NET hiện đại [S19]. Win7 chỉ còn dùng được app native cũ hoặc RemoteApp/RDS cho tới khi nâng cấp.
  3. **"Không phải phát triển song song" theo nghĩa chỉ viết một lần cho mọi renderer**: vẫn phải duy trì hai renderer (Web + Desktop) dù dùng chung schema/BFF; vẫn phải duy trì một tập component allowlist nhỏ và test contract hai phía.
  4. **Không cần "Desktop Shell nhỏ" theo nghĩa shell JS/Chromium**: với bối cảnh 4 ERP hiện hữu, **native WinForms/DevExpress renderer** hiệu quả hơn là nhúng WebView2 làm shell chung; WebView2/Blazor Hybrid chỉ là bổ sung tùy chọn sau này trên OS được hỗ trợ.

### 14.2 Khuyến nghị hành động

1. **GO có điều kiện cho Phase 0 → Phase 1** theo phạm vi hẹp: 3–5 màn hình CRUD/grid/form của MDS; backend .NET 10 LTS modular monolith + SQL Server; schema 1.0; Web Renderer React + AntD; Desktop Renderer WinForms + DevExpress (nhánh net462 → 4.8.1 + DevExpress 24.2 trước; nhánh .NET 10 + DevExpress ≥ v26.2 cho desktop mới khi OS cho phép).
2. **Điều kiện tiên quyết bắt buộc:**
   - Nâng .NET Framework 4.6.2 lên **4.8.1** cho các app desktop trước 13/01/2027 (hoặc chấp nhận rủi ro có phê duyệt bằng văn bản);
   - Không chọn .NET 9/.NET 8 cho backend mới — dùng **.NET 10 LTS**;
   - Lập kế hoạch OS: chuyển Win7 khỏi phạm vi shell hiện đại (RemoteApp/nâng cấp); chuẩn hóa Win10 LTSC 2021/Win11;
   - Chấp nhận ràng buộc bảo mật: **không gửi C#/JS/SQL/biểu thức từ server**; chỉ JSON khai báo + allowlist; phân quyền/validation server-side; OAuth 2.0/OIDC + PKCE.
3. **Không làm (anti-goals):**
   - Không viết lại toàn bộ ERP; không cố đưa mọi màn hình phức tạp DevExpress vào schema v1;
   - Không tách microservice UI Management ngay từ đầu; không xây framework low-code tổng quát;
   - Không dùng WebView2/.NET 10/Blazor Hybrid cho Windows 7 hay Windows 10 22H2 phổ thông;
   - Không hứa "loại bỏ hoàn toàn việc cài đặt/cập nhật" — client vẫn cần cập nhật khi registry/runtime/component thay đổi (dù ít hơn nhiều so với phát hành lại toàn bộ module).
4. **Tiêu chí thành công (đo ở Phase 2):** giảm thời gian/gắn công triển khai mỗi màn hình mới so với baseline; ≥3–5 màn hình dùng chung ít nhất 2 ERP hoặc được thay đổi UI không phát hành client; benchmark đạt ngưỡng Phase 0; không có sự cố bảo mật nghiêm trọng; chi phí duy trì schema + 2 renderer thấp hơn lợi ích đo được.

### 14.3 Kết luận cuối

Ý tưởng **đúng về hướng** nếu được đóng khung là **"nền tảng UI khai báo dùng chung cho lớp màn hình nghiệp vụ CRUD/grid/form, với BFF nghiệp vụ tập trung và hai renderer Web + WinForms/DevExpress"** — chứ không phải "một shell nhỏ thay thế toàn bộ giao diện ERP trên mọi phiên bản Windows". Ba yếu tố quyết định thành công: **phạm vi màn hình kỷ luật**, **bảo mật không mã thực thi + phân quyền server-side**, và **lộ trình nền tảng .NET/OS/DevExpress được nâng cấp đúng hạn**. Nếu ba điều kiện này được chấp nhận, PoC hiện tại là nền móng kỹ thuật đã được kiểm chứng để bước sang Phase 1; nếu không, nên dừng ở nghiên cứu/PoC và ưu tiên hiện đại hóa nền tảng trước.

---

## References

| Mã | Nguồn | Liên kết |
|---|---|---|
| S1 | Microsoft Learn — .NET Framework lifecycle | https://learn.microsoft.com/en-us/lifecycle/products/microsoft-net-framework |
| S2 | Microsoft — .NET support policy (updated 8/12/2026) | https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core |
| S3 | Microsoft Learn — Install .NET on Windows (supported OS, updated 4/12/2026) | https://learn.microsoft.com/en-us/dotnet/core/install/windows |
| S4 | Microsoft Learn — .NET Framework system requirements | https://learn.microsoft.com/en-us/dotnet/framework/get-started/system-requirements |
| S5 | Microsoft Learn — Windows 10 Extended Security Updates (updated 12/11/2026) | https://learn.microsoft.com/en-us/windows/whats-new/extended-security-updates |
| S6 | Microsoft — Windows 10 consumer Extended Security Updates | https://www.microsoft.com/en-us/windows/extended-security-updates |
| S7 | Microsoft Learn — Microsoft Edge supported operating systems (updated 9/11/2026) | https://learn.microsoft.com/en-us/deployedge/microsoft-edge-supported-operating-systems |
| S8 | Microsoft Learn — WebView2 distribution (updated 2/10/2026) | https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution |
| S9 | Microsoft Edge Blog — Ending support for Windows 7 and Windows 8/8.1 (9/12/2022) | https://blogs.windows.com/msedgedev/2022/12/09/microsoft-edge-and-webview2-ending-support-for-windows-7-and-windows-8-8-1/ |
| S10 | Microsoft Learn — WebView2 process model (updated 12/6/2026) | https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/process-model |
| S11 | Microsoft Learn — WebView2 security (updated 14/9/2026) | https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/security |
| S12 | DevExpress Blog — .NET 8 and .NET Framework 4.6.2 minimally supported in v24.2 (8/7/2024) | https://community.devexpress.com/blogs/news/archive/2024/07/08/net-net-8-and-net-framework-4-6-2-are-minimally-supported-target-frameworks-for-devexpress-libraries-in-v24-2.aspx |
| S13 | DevExpress Support Center — .NET 10 and Visual Studio 2026 minimum supported (updated 3/12/2026) | https://supportcenter.devexpress.com/ticket/details/t1333921/net-10-and-visual-studio-2026-are-now-minimum-supported-versions-for-net-net-core-based |
| S14 | DevExpress Documentation — XAF (Blazor) | https://docs.devexpress.com/Blazor/403132/xaf |
| S15 | DevExpress Documentation — XAF UI construction | https://docs.devexpress.com/eXpressAppFramework/112638/ui-construction |
| S16 | DevExpress Documentation — Large Data Sources: Server and Instant Feedback Modes (WinForms Grid) | https://docs.devexpress.com/WindowsForms/8398/controls-and-libraries/data-grid/data-binding/large-data-sources-server-and-instant-feedback-modes |
| S17 | RFC 6749 — The OAuth 2.0 Authorization Framework | https://www.rfc-editor.org/rfc/rfc6749 |
| S18 | DevExpress Documentation — DXErrorProvider | https://docs.devexpress.com/WindowsForms/DevExpress.XtraEditors.DXErrorProvider.DXErrorProvider |
| S19 | Microsoft Learn — ASP.NET Core Blazor Hybrid (updated 2/12/2026) | https://learn.microsoft.com/en-us/aspnet/core/blazor/hybrid/?view=aspnetcore-11.0 |
| S20 | Microsoft Learn — Build a Windows Forms Blazor app (.NET 10) | https://learn.microsoft.com/en-us/aspnet/core/blazor/hybrid/tutorials/windows-forms?view=aspnetcore-10.0 |
| S21 | Electron Blog — Windows 7 to 8.1 deprecation notice (29/11/2022, updated 16/2/2023) | https://electronjs.org/blog/windows-7-to-8-1-deprecation-notice |
| S22 | Tauri v2 Documentation — Webview Versions (updated 6/12/2026) | https://v2.tauri.app/reference/webview-versions/ |
| S23 | Photino.NET — GitHub repository | https://github.com/tryphotino/photino.NET |
| S24 | Avalonia Documentation — Supported platforms (updated 1/10/2026) | https://docs.avaloniaui.net/docs/supported-platforms |
| S25 | Microsoft Learn — Remote Desktop Services overview (30/10/2025) | https://learn.microsoft.com/en-us/windows-server/remote/remote-desktop-services/overview |
| S26 | Microsoft Learn — RDS client access licenses | https://learn.microsoft.com/en-us/windows-server/remote/remote-desktop-services/rds-client-access-license |
| S27 | RFC 8252 — OAuth 2.0 for Native Apps (BCP 212) | https://www.rfc-editor.org/rfc/rfc8252 |
| S28 | OWASP Cheat Sheet Series — Authorization Cheat Sheet | https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html |
| S29 | Microsoft Learn — EF Core pagination (updated 24/6/2026) | https://learn.microsoft.com/en-us/ef/core/querying/pagination |
| S30 | Semantic Versioning 2.0.0 | https://semver.org/ |
| S31 | JSON Schema — Draft 2020-12 | https://json-schema.org/draft/2020-12/json-schema-core |
| S32 | Ant Design — Table (virtual scroll, pagination) | https://ant.design/components/table/ |
| S33 | RFC 9111 — HTTP Caching | https://www.rfc-editor.org/rfc/rfc9111 |
| S34 | OpenAPI Specification 3.1.0 | https://spec.openapis.org/oas/v3.1.0.html |

*Lưu ý tra cứu: một số trang tài liệu DevExpress chặn truy cập tự động (HTTP 403) khi thu thập nguồn; nội dung được đối chiếu qua kết quả tìm kiếm chính thức của DevExpress và các thông báo/ticket được dẫn ở trên. Các con số/ngày tháng trong báo cáo có thể thay đổi theo cập nhật của nhà cung cấp; cần kiểm tra lại trước khi ra quyết định đầu tư.*

