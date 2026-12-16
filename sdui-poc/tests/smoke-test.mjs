// Smoke test cho SDUI PoC (Node 18+; dùng fetch có sẵn).
// Chạy: node tests/smoke-test.mjs [baseUrl]
// In kết quả PASS/FAIL và các số đo của PoC (nhãn [ĐO POC]).

const baseUrl = (process.argv[2] || "http://localhost:5080").replace(/\/$/, "");
const PAGE_ID = "mds.materials.list";
let passed = 0;
let failed = 0;

function check(condition, name, detail) {
  if (condition) {
    passed++;
    console.log("PASS  " + name + (detail ? "  [" + detail + "]" : ""));
  } else {
    failed++;
    console.log("FAIL  " + name + (detail ? "  [" + detail + "]" : ""));
  }
}

async function call(method, path, user, body, extraHeaders) {
  const headers = {};
  if (user) headers["X-Demo-User"] = user;
  if (extraHeaders) Object.assign(headers, extraHeaders);
  if (body !== undefined) headers["Content-Type"] = "application/json";
  const started = performance.now();
  const res = await fetch(baseUrl + path, {
    method,
    headers,
    body: body !== undefined ? JSON.stringify(body) : undefined
  });
  const text = await res.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = null; }
  return { status: res.status, headers: res.headers, text, data, bytes: Buffer.byteLength(text, "utf8"), ms: performance.now() - started };
}

function errorCode(r) {
  return r.data && r.data.error ? r.data.error.code : null;
}

async function main() {
  // 1. Health
  let r = await call("GET", "/api/health");
  check(r.status === 200, "GET /api/health = 200");

  // 2. Auth
  r = await call("GET", "/api/ui/session/" + PAGE_ID);
  check(r.status === 401, "Session thiếu X-Demo-User = 401");

  // 3. Session
  r = await call("GET", "/api/ui/session/" + PAGE_ID, "viewer");
  check(r.status === 200, "Session viewer = 200");
  check(r.data && r.data.version === "1.0.0", "Session trả version 1.0.0");
  check(r.data && r.data.effectivePermissions.length === 1 && r.data.effectivePermissions[0] === "material.read", "Viewer chỉ có material.read");
  check((r.headers.get("cache-control") || "").includes("no-store"), "Session có Cache-Control: no-store", r.headers.get("cache-control"));
  const session = r.data;

  // 4. Definition + ETag + 304
  const sessionAdmin = (await call("GET", "/api/ui/session/" + PAGE_ID, "admin")).data;
  r = await call("GET", sessionAdmin.definitionUrl, "admin");
  check(r.status === 200, "GET UI Definition = 200");
  const etag = r.headers.get("etag");
  check(!!etag, "Definition trả ETag", etag);
  check((r.headers.get("cache-control") || "").includes("immutable"), "Definition có Cache-Control immutable", r.headers.get("cache-control"));
  const definitionBytes = r.bytes;
  const definition = r.data;
  check(definition && definition.layout && definition.actions["material.create"], "Definition parse được và có layout/actions");

  r = await call("GET", sessionAdmin.definitionUrl, "admin", undefined, { "If-None-Match": etag });
  check(r.status === 304, "GET Definition với If-None-Match khớp = 304", "body=" + r.bytes + " bytes");

  r = await call("GET", "/api/ui/definitions/" + PAGE_ID + "/versions/9.9.9", "admin");
  check(r.status === 404, "Definition version không tồn tại = 404");

  // 5. Query + paging
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: "1.0.0", page: 1, pageSize: 5, sortField: "code", sortDirection: "asc"
  });
  check(r.status === 200, "Query viewer page 1 size 5 = 200");
  check(r.data.totalCount === 40000, "Tổng số vật tư seed = 40,000", "totalCount=" + r.data.totalCount);
  check(r.data.items.length === 5, "Chỉ trả 5 dòng (không trả 40,000 dòng)", "bytes=" + r.bytes + ", ms=" + r.ms.toFixed(1));
  check(r.data.items[0].code === "VT-00001", "Sắp xếp asc theo code: dòng đầu VT-00001", r.data.items[0].code);
  check(r.data.totalPages === 8000, "totalPages với pageSize=5 = 8000", "totalPages=" + r.data.totalPages);

  // pageSize clamp (yêu cầu 5000 -> tối đa 200)
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: "1.0.0", page: 1, pageSize: 5000, sortField: "code", sortDirection: "asc"
  });
  const query200Bytes = r.bytes;
  const query200Ms = r.ms;
  check(r.status === 200 && r.data.pageSize === 200 && r.data.items.length === 200, "pageSize bị chặn ở maxPageSize=200", "bytes=" + r.bytes + ", ms=" + r.ms.toFixed(1));

  // 50 rows payload
  const r50 = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: "1.0.0", page: 1, pageSize: 50, sortField: "code", sortDirection: "asc"
  });
  const query50Bytes = r50.bytes;
  const query50Ms = r50.ms;
  check(r50.status === 200 && r50.data.items.length === 50, "Query mặc định 50 dòng = 200", "bytes=" + r50.bytes + ", ms=" + r50.ms.toFixed(1));

  // sort desc by name
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: "1.0.0", page: 1, pageSize: 3, sortField: "name", sortDirection: "desc"
  });
  check(r.status === 200 && r.data.items[0].code === "VT-40000", "Sắp xếp desc theo name: dòng đầu VT-40000", r.data.items[0].name);

  // page beyond end -> clamp to last page
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: "1.0.0", page: 999999, pageSize: 50, sortField: "code", sortDirection: "asc"
  });
  check(r.status === 200 && r.data.page === 800 && r.data.items.length === 50, "Page vượt cuối bị kẹp về trang 800", "page=" + r.data.page + ", items=" + r.data.items.length);

  // invalid sort field -> 400
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: "1.0.0", page: 1, pageSize: 50, sortField: "name;DROP TABLE", sortDirection: "asc"
  });
  check(r.status === 400 && errorCode(r) === "INVALID_SORT_FIELD", "Sort field ngoài allowlist = 400 INVALID_SORT_FIELD");
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: "1.0.0", page: 1, pageSize: 50, sortField: "code", sortDirection: "sideways"
  });
  check(r.status === 400 && errorCode(r) === "INVALID_SORT_DIRECTION", "Sort direction sai = 400 INVALID_SORT_DIRECTION");

  // version mismatch -> 409
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: "0.9.0", page: 1, pageSize: 50, sortField: "code", sortDirection: "asc"
  });
  check(r.status === 409 && errorCode(r) === "UI_VERSION_CONFLICT", "Query với definitionVersion cũ = 409 UI_VERSION_CONFLICT");

  // lookup
  r = await call("POST", "/api/ui/runtime/lookup/" + PAGE_ID + "/uoms", "viewer", {});
  check(r.status === 200 && r.data.items.length === 5, "Lookup uom = 200, 5 items");

  // 6. Permission denial on actions
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.create", "viewer", { definitionVersion: "1.0.0" });
  check(r.status === 403 && errorCode(r) === "FORBIDDEN", "Viewer gọi material.create (load form) = 403 FORBIDDEN");
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.submitCreate", "viewer", {
    definitionVersion: "1.0.0", payload: { code: "VT-X", name: "X", uomId: "U01", status: "Active" }
  });
  check(r.status === 403 && errorCode(r) === "FORBIDDEN", "Viewer gửi submitCreate = 403 FORBIDDEN");
  check((await call("GET", "/api/ui/session/" + PAGE_ID, "viewer")).data.totalCount === undefined, "Viewer không nhận totalCount từ session");

  // 7. Editor CRUD
  const editorSession = (await call("GET", "/api/ui/session/" + PAGE_ID, "editor")).data;
  check(editorSession.effectivePermissions.indexOf("material.delete") < 0, "Editor không có quyền material.delete");

  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.create", "editor", { definitionVersion: "1.0.0" });
  check(r.status === 200 && r.data.ok && r.data.record.status === "Active", "Editor load form create = 200, default Active");

  // validation failure
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.submitCreate", "editor", {
    definitionVersion: "1.0.0",
    payload: { code: "bad code!", name: "", uomId: "NOPE", status: "??" }
  });
  check(r.status === 422 && errorCode(r) === "VALIDATION_ERROR" && r.data.error.fieldErrors.length === 4, "Server validate payload sai = 422 với 4 field errors", JSON.stringify(r.data.error.fieldErrors.map(e => e.field)));

  // valid create
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.submitCreate", "editor", {
    definitionVersion: "1.0.0",
    idempotencyKey: "smoke-create-1",
    payload: { code: "VT-SMOKE-001", name: "Vật tư kiểm thử", uomId: "U01", status: "Active" }
  });
  check(r.status === 200 && r.data.ok && r.data.record.code === "VT-SMOKE-001", "Editor tạo vật tư = 200", "message=" + r.data.message);
  const createdId = r.data.record.id;
  let rowVersion = r.data.rowVersion;
  check(!!createdId && !!rowVersion, "Server trả record.id + rowVersion", createdId);

  // duplicate code
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.submitCreate", "editor", {
    definitionVersion: "1.0.0",
    payload: { code: "VT-SMOKE-001", name: "Trùng mã", uomId: "U01", status: "Active" }
  });
  check(r.status === 409 && errorCode(r) === "DUPLICATE_CODE", "Tạo trùng mã = 409 DUPLICATE_CODE");
  check(r.data.error.fieldErrors.some(e => e.field === "code"), "DUPLICATE_CODE có field error cho code");

  // editor delete -> 403
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.delete", "editor", {
    definitionVersion: "1.0.0", recordId: createdId, rowVersion: rowVersion
  });
  check(r.status === 403 && errorCode(r) === "FORBIDDEN", "Editor gọi material.delete = 403 FORBIDDEN");

  // edit load
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.edit", "admin", {
    definitionVersion: "1.0.0", recordId: createdId, rowVersion: rowVersion
  });
  check(r.status === 200 && r.data.ok && r.data.record.code === "VT-SMOKE-001", "Admin load form edit = 200");
  const loadedRowVersion = r.data.rowVersion;

  // update with correct rowVersion
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.submitUpdate", "admin", {
    definitionVersion: "1.0.0", recordId: createdId, rowVersion: loadedRowVersion,
    payload: { code: "VT-SMOKE-001", name: "Vật tư kiểm thử (đã sửa)", uomId: "U02", status: "Inactive" }
  });
  check(r.status === 200 && r.data.ok && r.data.record.name === "Vật tư kiểm thử (đã sửa)" && r.data.record.uomId === "U02", "Admin cập nhật = 200");
  const newRowVersion = r.data.rowVersion;
  check(newRowVersion !== loadedRowVersion, "rowVersion đổi sau cập nhật");

  // stale update -> 409
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.submitUpdate", "admin", {
    definitionVersion: "1.0.0", recordId: createdId, rowVersion: loadedRowVersion,
    payload: { code: "VT-SMOKE-001", name: "Ghi đè lỗi thời", uomId: "U02", status: "Inactive" }
  });
  check(r.status === 409 && errorCode(r) === "CONCURRENCY_CONFLICT", "Cập nhật với rowVersion cũ = 409 CONCURRENCY_CONFLICT");

  // immutable code
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.submitUpdate", "admin", {
    definitionVersion: "1.0.0", recordId: createdId, rowVersion: newRowVersion,
    payload: { code: "VT-SMOKE-002", name: "Đổi mã", uomId: "U02", status: "Inactive" }
  });
  check(r.status === 422 && r.data.error.fieldErrors.some(e => e.field === "code"), "Đổi code khi cập nhật = 422 (readOnlyOnEdit)");

  // delete with stale version
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.delete", "admin", {
    definitionVersion: "1.0.0", recordId: createdId, rowVersion: loadedRowVersion
  });
  check(r.status === 409 && errorCode(r) === "CONCURRENCY_CONFLICT", "Xóa với rowVersion cũ = 409 CONCURRENCY_CONFLICT");

  // delete success
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.delete", "admin", {
    definitionVersion: "1.0.0", recordId: createdId, rowVersion: newRowVersion
  });
  check(r.status === 200 && r.data.ok && r.data.message === "Đã xóa vật tư.", "Admin xóa = 200", r.data.message);
  check(r.data.refresh && r.data.refresh.indexOf("materialsGrid") >= 0, "ActionResponse.refresh có materialsGrid");

  // delete again -> 404
  r = await call("POST", "/api/ui/runtime/actions/" + PAGE_ID + "/material.delete", "admin", {
    definitionVersion: "1.0.0", recordId: createdId, rowVersion: newRowVersion
  });
  check(r.status === 404 && errorCode(r) === "NOT_FOUND", "Xóa bản ghi đã xóa = 404 NOT_FOUND");

  // total back to 40000
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: "1.0.0", page: 1, pageSize: 1, sortField: "code", sortDirection: "asc"
  });
  check(r.data.totalCount === 40000, "Tổng số bản ghi trở lại 40,000 sau khi xóa");

  console.log("\n=== SỐ ĐO POC (không phải benchmark chuẩn) ===");
  console.log("Definition size: " + definitionBytes + " bytes");
  console.log("Query 50 rows response: " + query50Bytes + " bytes, " + query50Ms.toFixed(1) + " ms (client-side, localhost)");
  console.log("Query 200 rows response: " + query200Bytes + " bytes, " + query200Ms.toFixed(1) + " ms (client-side, localhost)");
  console.log("Tổng kiểm tra: " + (passed + failed) + " | PASS: " + passed + " | FAIL: " + failed);
  if (failed > 0) process.exit(1);
}

main().catch((err) => { console.error("Smoke test lỗi:", err); process.exit(2); });
