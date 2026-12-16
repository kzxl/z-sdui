// Smoke test cho SDUI PoC (Node 18+; dùng fetch có sẵn).
// Chạy: node tests/smoke-test.mjs [baseUrl]
// In kết quả PASS/FAIL và các số đo của PoC (nhãn [ĐO POC]).

import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = dirname(fileURLToPath(import.meta.url));
const sample110 = JSON.parse(
  readFileSync(join(__dirname, "..", "samples", "material-list-1.1.0.page.json"), "utf8"));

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

async function postRawDraft(rawText, user) {
  const headers = { "Content-Type": "application/json" };
  if (user) headers["X-Demo-User"] = user;
  const res = await fetch(baseUrl + "/api/ui/admin/pages/" + PAGE_ID + "/drafts", {
    method: "POST",
    headers,
    body: rawText
  });
  const text = await res.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = null; }
  return { status: res.status, text, data };
}

function errorCode(r) {
  return r.data && r.data.error ? r.data.error.code : null;
}

function findNode(node, type) {
  if (!node) return null;
  if (node.type === type) return node;
  for (const child of node.children || []) {
    const found = findNode(child, type);
    if (found) return found;
  }
  return null;
}

function deepClone(value) {
  return JSON.parse(JSON.stringify(value));
}

function issueCodes(r) {
  return (r.data && r.data.error && r.data.error.issues ? r.data.error.issues : []).map(i => i.code);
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

  // 8. Vòng đời UI Definition: draft -> preview -> publish -> rollback,
  //    capability negotiation và publish gate (DTO/contract/registry/hints).
  const adminVersionsUrl = "/api/ui/admin/pages/" + PAGE_ID + "/versions";
  r = await call("GET", adminVersionsUrl, "editor");
  check(r.status === 403 && errorCode(r) === "FORBIDDEN", "Editor gọi admin versions = 403 FORBIDDEN");

  r = await call("GET", adminVersionsUrl, "admin");
  check(r.status === 200 && r.data.pageId === PAGE_ID && Array.isArray(r.data.versions), "Admin list versions = 200");
  check(r.data.activeVersion === "1.0.0", "Active version ban đầu = 1.0.0", "active=" + r.data.activeVersion);

  // Đưa registry về trạng thái seed xác định (idempotent khi chạy lại smoke test).
  if (r.data.activeVersion !== "1.0.0") {
    await call("POST", "/api/ui/admin/pages/" + PAGE_ID + "/rollback", "admin", { version: "1.0.0" });
  }
  // Chỉ bản nháp mới xóa được; Published/Revoked là bất biến và có thể còn sót
  // từ lần chạy smoke trước (cùng server) nên chọn version test kế tiếp chưa dùng.
  for (const v of r.data.versions) {
    if (v.status === "draft" && (v.version === "1.1.0" || /^1\.[23]\.\d+$/.test(v.version) || /^9\./.test(v.version))) {
      const del = await call("DELETE", adminVersionsUrl + "/" + v.version, "admin");
      check(del.status === 200, "Dọn draft " + v.version + " cũ trước khi test (idempotent)", "status=" + del.status);
    }
  }
  r = await call("GET", adminVersionsUrl, "admin");
  let lifecyclePatch = 0;
  while (r.data.versions.some(v => v.version === "1.2." + lifecyclePatch)) lifecyclePatch++;
  const lifecycleVersion = "1.2." + lifecyclePatch;
  let rollbackPatch = lifecyclePatch + 1;
  while (r.data.versions.some(v => v.version === "1.2." + rollbackPatch)) rollbackPatch++;
  const rollbackDraftVersion = "1.2." + rollbackPatch;

  async function postDraft(def, user, notes) {
    const query = notes ? "?notes=" + encodeURIComponent(notes) : "";
    return call("POST", "/api/ui/admin/pages/" + PAGE_ID + "/drafts" + query, user || "admin", def);
  }

  // 8a. Publish gate: một draft sai nhiều loại drift phải bị từ chối 422 kèm chẩn đoán.
  const bad = deepClone(sample110);
  bad.version = "9.8.0";
  const badGrid = findNode(bad.layout, "dataGrid");
  badGrid.title = "DataGrid không được phép có title";
  badGrid.rendererHints.silverlight = { foo: "1" };
  badGrid.rendererHints.web.inlineScript = "alert(1)";
  badGrid.rendererHints.winforms.columnHeadersHeight = "tall";
  badGrid.columns[3].type = "string";
  delete badGrid.columns[3].options;
  bad.compatibility.requiredCapabilities.push("grid.unsafeHtml");
  bad.actions["material.delete"].operation = "material.list";
  delete bad.actions["material.submitUpdate"].operation;
  bad.forms["material.form"].fields.push({ field: "ghostField", label: "Ghost", component: "textField" });
  bad.layout.children.push({ type: "html", id: "badHtml" });

  r = await postDraft(bad, "editor");
  check(r.status === 403 && errorCode(r) === "FORBIDDEN", "Editor tạo draft = 403 FORBIDDEN");

  r = await postDraft(bad, "admin");
  const codes = issueCodes(r);
  check(r.status === 422 && errorCode(r) === "DEFINITION_INVALID" && Array.isArray(r.data.error.issues) && r.data.error.issues.length >= 9,
    "Publish gate từ chối draft drift = 422 DEFINITION_INVALID kèm issues", "issues=" + codes.length);
  check(codes.includes("COMPONENT_PROP_NOT_ALLOWED"), "Gate: prop không nằm trong allowlist component (COMPONENT_PROP_NOT_ALLOWED)");
  check(codes.includes("UNKNOWN_RENDERER_HINT"), "Gate: rendererHints namespace lạ (UNKNOWN_RENDERER_HINT)");
  check(codes.includes("UNKNOWN_RENDERER_HINT_KEY"), "Gate: rendererHints key lạ (UNKNOWN_RENDERER_HINT_KEY)");
  check(codes.includes("INVALID_RENDERER_HINT_VALUE"), "Gate: rendererHints sai kiểu giá trị (INVALID_RENDERER_HINT_VALUE)");
  check(codes.includes("UNKNOWN_CAPABILITY"), "Gate: capability chưa đăng ký (UNKNOWN_CAPABILITY)");
  check(codes.includes("GRID_COLUMN_TYPE_MISMATCH"), "Gate: kiểu cột grid lệch API contract (GRID_COLUMN_TYPE_MISMATCH)");
  check(codes.includes("ACTION_OPERATION_DRIFT"), "Gate: action map sai operation (ACTION_OPERATION_DRIFT)");
  check(codes.includes("ACTION_OPERATION_REQUIRED"), "Gate: action thiếu operation (ACTION_OPERATION_REQUIRED)");
  check(codes.includes("FORM_FIELD_NOT_IN_CONTRACT"), "Gate: form field không có trong input contract (FORM_FIELD_NOT_IN_CONTRACT)");
  check(codes.includes("COMPONENT_NOT_REGISTERED"), "Gate: layout component chưa đăng ký (COMPONENT_NOT_REGISTERED)");
  check(r.data.error.issues.every(i => typeof i.path === "string" && i.path.startsWith("$") && typeof i.message === "string"),
    "Gate: mỗi issue có code + JSON path + message");

  r = await call("GET", adminVersionsUrl, "admin");
  check(!r.data.versions.some(v => v.version === "9.8.0"), "Draft bị từ chối không được lưu vào registry");

  // 8a-2. Probe regression (P0): pattern policy, constraint contract, defaultSort
  //       sortable, property lạ và key trùng trong JSON thô.
  function gateDraft(version, mutate) {
    const def = deepClone(sample110);
    def.version = version;
    mutate(def);
    return def;
  }
  function formField(def, fieldName) {
    return def.forms["material.form"].fields.find(f => f.field === fieldName);
  }

  r = await postDraft(gateDraft("9.1.0", d => {
    formField(d, "code").validators.find(v => v.rule === "pattern").value = "(?i)^[a-z]+$";
  }), "admin");
  check(r.status === 422 && issueCodes(r).includes("PATTERN_INVALID"),
    "Gate: pattern .NET-only (?i) bị từ chối (PATTERN_INVALID)", "status=" + r.status + ", codes=" + issueCodes(r).join(","));

  r = await postDraft(gateDraft("9.1.1", d => {
    formField(d, "code").validators.find(v => v.rule === "pattern").value = "^(a+)+$";
  }), "admin");
  check(r.status === 422 && issueCodes(r).includes("PATTERN_INVALID"),
    "Gate: pattern backtracking (a+)+ bị từ chối (PATTERN_INVALID)", "status=" + r.status);

  r = await postDraft(gateDraft("9.2.0", d => {
    formField(d, "name").validators.find(v => v.rule === "maxLength").value = "5";
  }), "admin");
  check(r.status === 422 && issueCodes(r).includes("FORM_MAX_LENGTH_DRIFT"),
    "Gate: maxLength lệch contract bị từ chối (FORM_MAX_LENGTH_DRIFT)", "codes=" + issueCodes(r).join(","));

  r = await postDraft(gateDraft("9.2.1", d => {
    formField(d, "name").validators.push({ rule: "pattern", value: "^[0-9]+$" });
  }), "admin");
  check(r.status === 422 && issueCodes(r).includes("FORM_PATTERN_DRIFT"),
    "Gate: form pattern lệch contract bị từ chối (FORM_PATTERN_DRIFT)", "codes=" + issueCodes(r).join(","));

  r = await postDraft(gateDraft("9.2.2", d => {
    formField(d, "code").required = false;
  }), "admin");
  check(r.status === 422 && issueCodes(r).includes("FORM_REQUIRED_DRIFT"),
    "Gate: required lệch contract bị từ chối (FORM_REQUIRED_DRIFT)", "codes=" + issueCodes(r).join(","));

  r = await postDraft(gateDraft("9.3.0", d => {
    d.dataSources.materials.defaultSort = [{ field: "uomName", direction: "asc" }];
  }), "admin");
  check(r.status === 422 && issueCodes(r).includes("DEFAULT_SORT_FIELD_NOT_SORTABLE"),
    "Gate: defaultSort không sortable bị từ chối (DEFAULT_SORT_FIELD_NOT_SORTABLE)", "codes=" + issueCodes(r).join(","));

  r = await postDraft(gateDraft("9.4.0", d => { d.script = "alert(1)"; }), "admin");
  check((r.status === 400 || r.status === 422) && !!errorCode(r),
    "Gate: property lạ cấp root bị từ chối", "status=" + r.status + ", code=" + errorCode(r));

  r = await postDraft(gateDraft("9.4.1", d => { findNode(d.layout, "dataGrid").eval = "alert(1)"; }), "admin");
  check((r.status === 400 || r.status === 422) && !!errorCode(r),
    "Gate: property lạ trong layout node bị từ chối", "status=" + r.status + ", code=" + errorCode(r));

  const dupRaw = JSON.stringify(gateDraft("9.4.2", () => {})).replace(
    '"version":"9.4.2"', '"version":"9.4.2","title":"Trùng key"');
  r = await postRawDraft(dupRaw, "admin");
  check(r.status === 422 && errorCode(r) === "DEFINITION_INVALID" && issueCodes(r).includes("DUPLICATE_KEY"),
    "Gate: JSON key trùng bị từ chối (DUPLICATE_KEY)", "status=" + r.status + ", codes=" + issueCodes(r).join(","));

  const dupCaseRaw = JSON.stringify(gateDraft("9.4.3", () => {})).replace(
    '"version":"9.4.3"', '"version":"9.4.3","VERSION":"9.4.3"');
  r = await postRawDraft(dupCaseRaw, "admin");
  check(r.status === 422 && issueCodes(r).includes("DUPLICATE_KEY"),
    "Gate: JSON key trùng khác hoa thường bị từ chối (DUPLICATE_KEY)", "status=" + r.status);

  r = await call("GET", adminVersionsUrl, "admin");
  check(!r.data.versions.some(v => v.version.startsWith("9.")), "Các draft 9.x bị từ chối không lưu vào registry");

  r = await call("GET", "/api/ui/contract", "admin");
  const createContract = r.data && Array.isArray(r.data.operations)
    ? r.data.operations.find(o => o.id === "material.create") : null;
  check(!!createContract && createContract.inputFields.code.maxLength === 30 &&
    createContract.inputFields.code.pattern === "^[A-Za-z0-9_-]+$" &&
    createContract.inputFields.name.required === true &&
    createContract.inputFields.name.maxLength === 200,
    "Contract manifest phơi constraint required/maxLength/pattern cho designer");

  // 8b. Tạo draft hợp lệ 1.1.0 từ sample.
  r = await postDraft(sample110, "admin", "Smoke lifecycle 1.1.0");
  check(r.status === 201 && r.data.version === "1.1.0" && r.data.status === "draft", "Admin tạo draft 1.1.0 hợp lệ = 201");
  r = await postDraft(sample110, "admin");
  check(r.status === 409 && errorCode(r) === "VERSION_EXISTS", "Tạo trùng version = 409 VERSION_EXISTS (version bất biến)");

  // 8c. Preview draft: chỉ admin (ui.preview), channel=preview, no-store.
  r = await call("GET", "/api/ui/session/" + PAGE_ID + "?preview=1.1.0", "admin");
  check(r.status === 200 && r.data.version === "1.1.0" && r.data.channel === "preview", "Admin preview draft 1.1.0 = 200 channel preview");
  check((r.headers.get("cache-control") || "").includes("no-store"),
    "Session preview có Cache-Control: no-store", r.headers.get("cache-control"));

  r = await call("GET", "/api/ui/session/" + PAGE_ID + "?preview=1.1.0", "editor");
  check(r.status === 403 && errorCode(r) === "PREVIEW_FORBIDDEN", "Editor preview draft = 403 PREVIEW_FORBIDDEN");

  r = await call("GET", "/api/ui/definitions/" + PAGE_ID + "/versions/1.1.0", "editor");
  check(r.status === 404, "Editor đọc definition draft = 404");
  r = await call("GET", "/api/ui/definitions/" + PAGE_ID + "/versions/1.1.0", "admin");
  check(r.status === 200 && (r.headers.get("cache-control") || "").includes("no-store"),
    "Admin đọc definition draft = 200, Cache-Control no-store", r.headers.get("cache-control"));

  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "admin", {
    definitionVersion: "1.1.0", page: 1, pageSize: 2, sortField: "code", sortDirection: "asc"
  });
  check(r.status === 200 && r.data.definitionVersion === "1.1.0", "Admin query với draft 1.1.0 (preview) = 200");
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "editor", {
    definitionVersion: "1.1.0", page: 1, pageSize: 2, sortField: "code", sortDirection: "asc"
  });
  check(r.status === 409 && errorCode(r) === "UI_VERSION_CONFLICT", "Editor query draft chưa publish = 409 UI_VERSION_CONFLICT");

  // 8d. Publish: dùng draft lifecycle riêng để giữ 1.1.0 luôn là draft seed cho CompatCheck.
  const lifecycleDraft = deepClone(sample110);
  lifecycleDraft.version = lifecycleVersion;
  r = await postDraft(lifecycleDraft, "admin", "Smoke lifecycle " + lifecycleVersion);
  check(r.status === 201 && r.data.version === lifecycleVersion && r.data.status === "draft",
    "Admin tạo draft lifecycle " + lifecycleVersion + " hợp lệ = 201");
  r = await call("POST", "/api/ui/admin/pages/" + PAGE_ID + "/versions/" + lifecycleVersion + "/publish", "editor", {});
  check(r.status === 403 && errorCode(r) === "FORBIDDEN", "Editor publish = 403 FORBIDDEN");
  r = await call("POST", "/api/ui/admin/pages/" + PAGE_ID + "/versions/" + lifecycleVersion + "/publish", "admin", { notes: "Publish " + lifecycleVersion + " từ smoke test" });
  check(r.status === 200 && r.data.version === lifecycleVersion && r.data.active === true, "Admin publish " + lifecycleVersion + " = 200, active");
  r = await call("POST", "/api/ui/admin/pages/" + PAGE_ID + "/versions/" + lifecycleVersion + "/publish", "admin", {});
  check(r.status === 409 && errorCode(r) === "VERSION_NOT_DRAFT", "Publish lại bản đã publish = 409 VERSION_NOT_DRAFT");

  // 8e. Capability negotiation.
  const components11 = encodeURIComponent(
    "page@1.0.0,toolbar@1.0.0,button@1.0.0,dataGrid@1.1.0,form@1.0.0,textField@1.0.0,lookUp@1.0.0,select@1.0.0");
  const components10 = encodeURIComponent(
    "page@1.0.0,toolbar@1.0.0,button@1.0.0,dataGrid@1.0.0,form@1.0.0,textField@1.0.0,lookUp@1.0.0,select@1.0.0");
  const capsFull = encodeURIComponent("grid.paging,grid.sort,grid.rowStyling,form.validation,form.lookup");
  const capsNoStyling = encodeURIComponent("grid.paging,grid.sort,form.validation,form.lookup");
  const fullProfile = "runtime=web&runtimeVersion=1.1.0&components=" + components11 + "&capabilities=" + capsFull;

  r = await call("GET", "/api/ui/session/" + PAGE_ID + "?" + fullProfile, "viewer");
  check(r.status === 200 && r.data.version === lifecycleVersion && r.data.channel === "stable", "Client đủ capability nhận active " + lifecycleVersion + " (stable)");

  r = await call("GET", "/api/ui/session/" + PAGE_ID + "?runtime=web&runtimeVersion=1.1.0&components=" + components10 + "&capabilities=" + capsFull, "viewer");
  check(r.status === 200 && r.data.version === "1.0.0" && r.data.channel === "stable", "Client chỉ có dataGrid@1.0.0 nhận fallback 1.0.0");

  r = await call("GET", "/api/ui/session/" + PAGE_ID + "?runtime=web&runtimeVersion=1.1.0&components=" + components11 + "&capabilities=" + capsNoStyling, "viewer");
  check(r.status === 200 && r.data.version === "1.0.0", "Client thiếu capability grid.rowStyling nhận fallback 1.0.0");

  r = await call("GET", "/api/ui/session/" + PAGE_ID + "?runtime=winforms&runtimeVersion=1.1.0&components=" + components11 + "&capabilities=" + capsFull, "viewer");
  check(r.status === 200 && r.data.version === lifecycleVersion, "WinForms runtime đủ capability nhận " + lifecycleVersion);

  r = await call("GET", "/api/ui/session/" + PAGE_ID + "?runtime=wpf&runtimeVersion=9.0.0&components=" + components11 + "&capabilities=" + capsFull, "viewer");
  check(r.status === 409 && errorCode(r) === "NO_COMPATIBLE_UI_VERSION", "Runtime không hỗ trợ = 409 NO_COMPATIBLE_UI_VERSION");

  r = await call("GET", "/api/ui/session/" + PAGE_ID, "viewer");
  check(r.status === 200 && r.data.version === lifecycleVersion && r.data.channel === "stable", "Legacy session (không khai báo runtime) nhận active " + lifecycleVersion);

  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: "1.0.0", page: 1, pageSize: 1, sortField: "code", sortDirection: "asc"
  });
  check(r.status === 200 && r.data.definitionVersion === "1.0.0", "Client cũ render 1.0.0 vẫn query được khi active = " + lifecycleVersion);
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: lifecycleVersion, page: 1, pageSize: 1, sortField: "code", sortDirection: "asc"
  });
  check(r.status === 200 && r.data.definitionVersion === lifecycleVersion, "Query theo " + lifecycleVersion + " đã publish = 200");

  r = await call("GET", "/api/ui/definitions/" + PAGE_ID + "/versions/" + lifecycleVersion, "viewer");
  const published11 = r.data;
  const publishedGrid = findNode(published11 && published11.layout, "dataGrid");
  check(r.status === 200 && (r.headers.get("cache-control") || "").includes("immutable"), "Definition " + lifecycleVersion + " published có Cache-Control immutable");
  check(publishedGrid && publishedGrid.stripedRows === true && publishedGrid.dense === true &&
    publishedGrid.rendererHints.web.stickyHeader === "true" &&
    publishedGrid.rendererHints.winforms.columnHeadersHeight === "38" &&
    publishedGrid.rendererHints.devexpress.allowGrouping === "false",
    "Definition " + lifecycleVersion + " chứa semantic props + rendererHints theo namespace");
  r = await call("POST", "/api/ui/runtime/lookup/" + PAGE_ID + "/uoms?version=" + lifecycleVersion, "viewer", {});
  check(r.status === 200 && r.data.items.length === 5, "Lookup theo version " + lifecycleVersion + " = 200, 5 items");

  // 8f. Rollback + bất biến Published/Revoked + revoke + khôi phục trạng thái seed.
  r = await call("DELETE", adminVersionsUrl + "/" + lifecycleVersion, "admin");
  check(r.status === 409 && errorCode(r) === "VERSION_IMMUTABLE", "Không thể xóa version đã publish (kể cả đang active) = 409 VERSION_IMMUTABLE", "status=" + r.status + ", code=" + errorCode(r));

  const draft120 = deepClone(sample110);
  draft120.version = rollbackDraftVersion;
  r = await postDraft(draft120, "admin", "Draft kiểm thử rollback " + rollbackDraftVersion);
  check(r.status === 201, "Tạo draft " + rollbackDraftVersion + " cho kiểm thử rollback = 201");
  r = await call("POST", "/api/ui/admin/pages/" + PAGE_ID + "/rollback", "admin", { version: rollbackDraftVersion });
  check(r.status === 422 && errorCode(r) === "VERSION_NOT_PUBLISHED", "Rollback về bản draft = 422 VERSION_NOT_PUBLISHED");
  r = await call("DELETE", adminVersionsUrl + "/" + rollbackDraftVersion, "admin");
  check(r.status === 200, "Xóa draft " + rollbackDraftVersion + " = 200");

  r = await call("POST", "/api/ui/admin/pages/" + PAGE_ID + "/rollback", "admin", { version: "1.0.0" });
  check(r.status === 200 && r.data.activeVersion === "1.0.0", "Rollback về 1.0.0 = 200");
  r = await call("GET", "/api/ui/session/" + PAGE_ID, "viewer");
  check(r.status === 200 && r.data.version === "1.0.0", "Sau rollback, legacy session nhận 1.0.0");
  r = await call("GET", "/api/ui/session/" + PAGE_ID + "?" + fullProfile, "viewer");
  check(r.status === 200 && r.data.version === "1.0.0", "Sau rollback, client đầy đủ capability cũng nhận active 1.0.0");

  // H8: Published non-active vẫn bất biến, không xóa được và vẫn phục vụ client ghim version.
  r = await call("DELETE", adminVersionsUrl + "/" + lifecycleVersion, "admin");
  check(r.status === 409 && errorCode(r) === "VERSION_IMMUTABLE", "Published không active vẫn không xóa được = 409 VERSION_IMMUTABLE", "status=" + r.status + ", code=" + errorCode(r));
  r = await call("GET", "/api/ui/definitions/" + PAGE_ID + "/versions/" + lifecycleVersion, "viewer");
  check(r.status === 200, "Definition " + lifecycleVersion + " vẫn tải được sau khi xóa bị từ chối = 200", "status=" + r.status);

  // H9: rollback chỉ đổi con trỏ active; muốn vô hiệu hóa thật thì revoke.
  r = await call("POST", "/api/ui/admin/pages/" + PAGE_ID + "/versions/" + lifecycleVersion + "/revoke", "editor");
  check(r.status === 403 && errorCode(r) === "FORBIDDEN", "Editor revoke version = 403 FORBIDDEN");
  r = await call("POST", "/api/ui/admin/pages/" + PAGE_ID + "/versions/1.0.0/revoke", "admin");
  check(r.status === 409 && errorCode(r) === "VERSION_ACTIVE", "Revoke version đang active = 409 VERSION_ACTIVE", "status=" + r.status + ", code=" + errorCode(r));
  r = await call("POST", "/api/ui/admin/pages/" + PAGE_ID + "/versions/" + lifecycleVersion + "/revoke", "admin");
  check(r.status === 200 && r.data.version === lifecycleVersion && r.data.status === "revoked", "Revoke published non-active = 200 revoked", "status=" + r.status + ", code=" + errorCode(r));
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: lifecycleVersion, page: 1, pageSize: 1, sortField: "code", sortDirection: "asc"
  });
  check(r.status === 409 && errorCode(r) === "UI_VERSION_REVOKED", "Client ghim version đã revoke nhận 409 UI_VERSION_REVOKED", "status=" + r.status + ", code=" + errorCode(r));
  r = await call("POST", "/api/ui/runtime/lookup/" + PAGE_ID + "/uoms?version=" + lifecycleVersion, "viewer", {});
  check(r.status === 409 && errorCode(r) === "UI_VERSION_REVOKED", "Lookup theo version đã revoke nhận 409 UI_VERSION_REVOKED");
  r = await call("GET", "/api/ui/definitions/" + PAGE_ID + "/versions/" + lifecycleVersion, "viewer");
  check(r.status === 404, "Definition version đã revoke không còn phát hành = 404");
  r = await call("GET", "/api/ui/session/" + PAGE_ID + "?preview=" + lifecycleVersion, "admin");
  check(r.status === 404 && errorCode(r) === "VERSION_NOT_FOUND", "Preview version đã revoke = 404 VERSION_NOT_FOUND");
  r = await call("POST", "/api/ui/admin/pages/" + PAGE_ID + "/rollback", "admin", { version: lifecycleVersion });
  check(r.status === 422 && errorCode(r) === "VERSION_NOT_PUBLISHED", "Rollback về version đã revoke = 422 VERSION_NOT_PUBLISHED");
  r = await call("DELETE", adminVersionsUrl + "/" + lifecycleVersion, "admin");
  check(r.status === 409 && errorCode(r) === "VERSION_IMMUTABLE", "Version đã revoke vẫn bất biến, không xóa được = 409 VERSION_IMMUTABLE");
  r = await call("GET", adminVersionsUrl, "admin");
  const revokedEntry = r.data.versions.find(v => v.version === lifecycleVersion);
  check(r.status === 200 && revokedEntry && revokedEntry.status === "revoked" && revokedEntry.active === false,
    "Admin list versions phản ánh trạng thái revoked + không active", JSON.stringify(revokedEntry || null));
  r = await call("POST", "/api/ui/runtime/query/" + PAGE_ID + "/materials", "viewer", {
    definitionVersion: "1.0.0", page: 1, pageSize: 1, sortField: "code", sortDirection: "asc"
  });
  check(r.status === 200 && r.data.definitionVersion === "1.0.0", "Version 1.0.0 published vẫn query bình thường sau revoke version khác");

  r = await call("GET", adminVersionsUrl, "admin");
  check(r.status === 200 && r.data.activeVersion === "1.0.0" &&
    r.data.versions.some(v => v.version === "1.1.0" && v.status === "draft") &&
    r.data.versions.some(v => v.version === "1.0.0" && v.status === "published" && v.active === true),
    "Trạng thái cuối: 1.0.0 published active + 1.1.0 draft (đúng seed cho CompatCheck)");

  console.log("\n=== SỐ ĐO POC (không phải benchmark chuẩn) ===");
  console.log("Definition size: " + definitionBytes + " bytes");
  console.log("Query 50 rows response: " + query50Bytes + " bytes, " + query50Ms.toFixed(1) + " ms (client-side, localhost)");
  console.log("Query 200 rows response: " + query200Bytes + " bytes, " + query200Ms.toFixed(1) + " ms (client-side, localhost)");
  console.log("Tổng kiểm tra: " + (passed + failed) + " | PASS: " + passed + " | FAIL: " + failed);
  if (failed > 0) process.exit(1);
}

main().catch((err) => { console.error("Smoke test lỗi:", err); process.exit(2); });
