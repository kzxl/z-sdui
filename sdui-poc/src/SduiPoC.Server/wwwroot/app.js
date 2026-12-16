/* SDUi PoC Web Renderer - vanilla JS (không phụ thuộc thư viện).
 * Renderer chỉ đọc UI Definition dạng JSON khai báo và gọi các endpoint runtime.
 * Không có eval(), không có Function(), không chèn HTML từ dữ liệu máy chủ.
 */
(function () {
  "use strict";

  var PAGE_ID = "mds.materials.list";
  var NS = "sdui-poc.v1";

  // Hồ sơ runtime của renderer này: server dùng để chọn phiên bản UI Definition
  // tương thích (capability negotiation). Component không khai báo = không hỗ trợ.
  var CLIENT_PROFILE = {
    runtime: "web",
    runtimeVersion: "1.1.0",
    components: [
      "page@1.0.0", "toolbar@1.0.0", "button@1.0.0", "dataGrid@1.1.0",
      "form@1.0.0", "textField@1.0.0", "lookUp@1.0.0", "select@1.0.0"
    ],
    capabilities: ["grid.paging", "grid.sort", "grid.rowStyling", "form.validation", "form.lookup"]
  };

  var state = {
    user: "admin",
    session: null,
    definition: null,
    offline: false,
    loading: false,
    rows: [],
    selectedId: null,
    page: 1,
    pageSize: 50,
    maxPageSize: 200,
    totalCount: 0,
    totalPages: 1,
    sortField: null,
    sortDirection: "asc",
    gridNode: null,
    toolbarButtons: [],
    pager: null,
    lookups: {},
    // Chống race: mỗi lần loadPage/loadRows có sequence riêng + AbortController;
    // response cũ về muộn bị bỏ qua, không ghi đè state/cache của lượt mới.
    loadSeq: 0,
    rowsSeq: 0,
    loadAbort: null,
    rowsAbort: null
  };

  // -------------------------------------------------------------------------
  // Tiện ích DOM (chỉ dùng textContent, không innerHTML với dữ liệu máy chủ)
  // -------------------------------------------------------------------------
  function el(tag, className, text) {
    var node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined && text !== null) node.textContent = String(text);
    return node;
  }

  function $(id) { return document.getElementById(id); }

  function toast(message, kind) {
    var root = $("toastRoot");
    if (!root) return;
    var item = el("div", "toast " + (kind || ""), message);
    root.appendChild(item);
    window.setTimeout(function () {
      if (item.parentNode) item.parentNode.removeChild(item);
    }, 4200);
  }

  function setStatus(message, isError) {
    var node = $("status");
    if (!node) return;
    node.textContent = message || "";
    node.className = "status" + (isError ? " error" : "");
  }

  function setDefinitionInfo() {
    var node = $("definitionInfo");
    if (!node || !state.session) return;
    var tag = state.session.definitionEtag || "";
    var channel = state.session.channel === "preview" ? " \u2022 preview" : "";
    node.textContent = "v" + state.session.version + " \u2022 " + tag.substring(0, 18) + "\u2026" + channel;
  }

  // -------------------------------------------------------------------------
  // Cache cục bộ (localStorage)
  // -------------------------------------------------------------------------
  function readJson(key) {
    try {
      var raw = window.localStorage.getItem(key);
      return raw ? JSON.parse(raw) : null;
    } catch (e) { return null; }
  }

  function writeJson(key, value) {
    try { window.localStorage.setItem(key, JSON.stringify(value)); } catch (e) { /* quota / private mode */ }
  }

  function previewParam() {
    try { return new URLSearchParams(window.location.search).get("preview") || ""; }
    catch (e) { return ""; }
  }

  function definitionCacheKey(version) { return NS + ".definition." + PAGE_ID + "." + version; }
  function sessionCacheKey(user, preview) {
    var p = preview !== undefined ? preview : previewParam();
    var u = user !== undefined ? user : state.user;
    return NS + ".session." + PAGE_ID + "." + u + (p ? ".preview." + p : "");
  }

  function newAbortController() {
    return typeof AbortController !== "undefined" ? new AbortController() : null;
  }

  // -------------------------------------------------------------------------
  // HTTP
  // -------------------------------------------------------------------------
  function ApiError(message, status) {
    this.name = "ApiError";
    this.message = message;
    this.status = status || 0;
  }
  ApiError.prototype = Object.create(Error.prototype);

  async function rawRequest(url, options) {
    var opts = options || {};
    var headers = Object.assign({ "X-Demo-User": opts.user || state.user }, opts.headers || {});
    var fetchOpts = { method: opts.method || "GET", headers: headers, cache: "no-store" };
    if (opts.signal) fetchOpts.signal = opts.signal;
    if (opts.body !== undefined) fetchOpts.body = JSON.stringify(opts.body);
    var response;
    try {
      response = await window.fetch(url, fetchOpts);
    } catch (netErr) {
      if (netErr && netErr.name === "AbortError") {
        throw new ApiError("Yêu cầu đã bị hủy.", -1);
      }
      throw new ApiError("Không kết nối được máy chủ.", 0);
    }
    var text = "";
    try { text = await response.text(); } catch (e) { text = ""; }
    var data = null;
    if (text) {
      try { data = JSON.parse(text); } catch (e2) { data = null; }
    }
    return { status: response.status, ok: response.ok, data: data, text: text };
  }

  function errorMessage(r) {
    if (r && r.data) {
      if (r.data.error && r.data.error.message) return r.data.error.message;
      if (r.data.message) return r.data.message;
      if (r.data.title) return r.data.title;
    }
    return "Lỗi máy chủ (HTTP " + (r ? r.status : "?") + ").";
  }

  // -------------------------------------------------------------------------
  // Luồng tải trang: session -> definition (ETag/304, fallback cache offline)
  // -------------------------------------------------------------------------
  async function fetchSession(user, preview, signal) {
    var params = new URLSearchParams();
    params.set("runtime", CLIENT_PROFILE.runtime);
    params.set("runtimeVersion", CLIENT_PROFILE.runtimeVersion);
    params.set("components", CLIENT_PROFILE.components.join(","));
    params.set("capabilities", CLIENT_PROFILE.capabilities.join(","));
    if (preview) params.set("preview", preview);
    var r = await rawRequest(
      "/api/ui/session/" + encodeURIComponent(PAGE_ID) + "?" + params.toString(),
      { method: "GET", user: user, signal: signal });
    if (!r.ok) throw new ApiError(errorMessage(r), r.status);
    return r.data;
  }

  async function fetchDefinition(session, user, signal) {
    var cacheKey = definitionCacheKey(session.version);
    var cached = readJson(cacheKey);
    var headers = {};
    if (cached && cached.etag === session.definitionEtag) {
      headers["If-None-Match"] = cached.etag;
    }
    var r = await rawRequest(session.definitionUrl,
      { method: "GET", headers: headers, user: user, signal: signal });
    if (r.status === 304 && cached) return cached.definition;
    if (!r.ok) throw new ApiError(errorMessage(r), r.status);
    if (!r.data) throw new ApiError("UI Definition không phải JSON hợp lệ.", r.status);
    writeJson(cacheKey, { etag: session.definitionEtag, definition: r.data });
    return r.data;
  }

  async function loadPage(initial) {
    // Snapshot người dùng + preview + sequence cho riêng lượt tải này; request
    // cũ đang bay bị abort và mọi response cũ về muộn đều bị bỏ qua.
    var user = state.user;
    var preview = previewParam();
    var loadId = ++state.loadSeq;
    state.rowsSeq++;
    if (state.rowsAbort) { state.rowsAbort.abort(); state.rowsAbort = null; }
    if (state.loadAbort) state.loadAbort.abort();
    var controller = newAbortController();
    state.loadAbort = controller;
    var signal = controller ? controller.signal : undefined;
    var isStale = function () { return loadId !== state.loadSeq; };

    setStatus("Đang thiết lập phiên và tải UI Definition...");
    state.offline = false;
    var badge = $("offlineBadge");
    if (badge) badge.hidden = true;

    // 1) Session
    var session;
    try {
      session = await fetchSession(user, preview, signal);
      if (isStale()) return;
      writeJson(sessionCacheKey(user, preview), session);
    } catch (err) {
      if (isStale()) return;
      if (err.status === 0) {
        var cachedSession = readJson(sessionCacheKey(user, preview));
        if (cachedSession) {
          session = cachedSession;
          state.offline = true;
        } else {
          setStatus("Không kết nối được máy chủ và chưa có cache cho người dùng này.", true);
          return;
        }
      } else {
        setStatus(err.message, true);
        return;
      }
    }

    // 2) Definition: chỉ fallback cache khi lỗi mạng (status 0); lỗi HTTP
    //    như 403/404/500 phải hiển thị đúng lỗi, không âm thầm dùng UI cũ.
    var definition;
    try {
      definition = await fetchDefinition(session, user, signal);
      if (isStale()) return;
    } catch (err2) {
      if (isStale()) return;
      if (err2.status === 0) {
        var cachedDef = readJson(definitionCacheKey(session.version));
        if (cachedDef && cachedDef.definition) {
          definition = cachedDef.definition;
          state.offline = true;
        } else {
          setStatus("Không kết nối được máy chủ và chưa có UI Definition trong cache.", true);
          return;
        }
      } else {
        setStatus(err2.message, true);
        return;
      }
    }

    if (isStale()) return;
    state.session = session;
    state.definition = definition;
    if (badge) badge.hidden = !state.offline;

    var needsRender = initial || !state.renderedVersion || state.renderedVersion !== session.version;
    if (needsRender) {
      renderPage(definition);
      state.renderedVersion = session.version;
    }
    setDefinitionInfo();
    applyPermissionVisibility();

    if (state.offline) {
      state.rows = [];
      state.loading = false;
      renderRows();
      updatePager();
      setStatus("Ngoại tuyến: đang hiển thị UI Definition đã cache (chỉ đọc). Dữ liệu máy chủ chưa tải.");
      return;
    }
    await loadRows(1);
  }

  // -------------------------------------------------------------------------
  // Predicate & permission (chỉ phục vụ UX; server vẫn kiểm tra quyền)
  // -------------------------------------------------------------------------
  function can(permission) {
    if (!permission) return true;
    if (!state.session || !state.session.effectivePermissions) return false;
    return state.session.effectivePermissions.indexOf(permission) >= 0;
  }

  function evalPredicate(pred) {
    if (!pred) return true;
    if (pred.permission) return can(pred.permission);
    if (pred.all && pred.all.length) return pred.all.every(evalPredicate);
    if (pred.any && pred.any.length) return pred.any.some(evalPredicate);
    if (pred.not) return !evalPredicate(pred.not);
    return true;
  }

  function findNode(node, predicate) {
    if (!node) return null;
    if (predicate(node)) return node;
    var children = node.children || [];
    for (var i = 0; i < children.length; i++) {
      var found = findNode(children[i], predicate);
      if (found) return found;
    }
    return null;
  }

  // -------------------------------------------------------------------------
  // Render trang (chỉ dựng DOM một lần cho mỗi version)
  // -------------------------------------------------------------------------
  function renderPage(def) {
    var root = $("pageRoot");
    root.innerHTML = "";
    state.toolbarButtons = [];
    state.lookups = {};
    state.selectedId = null;
    state.page = 1;
    state.rows = [];
    state.totalCount = 0;
    state.totalPages = 1;

    var header = el("div", "page-header");
    header.appendChild(el("h1", "", def.title || def.id));
    root.appendChild(header);

    var card = el("div", "card");

    // Toolbar
    var toolbarNode = findNode(def.layout, function (n) { return n.type === "toolbar"; });
    var toolbar = el("div", "toolbar");
    if (toolbarNode && toolbarNode.children) {
      toolbarNode.children.forEach(function (btn) {
        var cls = btn.style === "danger" ? "danger" : (btn.style === "primary" ? "primary" : "");
        var button = el("button", cls, btn.label || btn.id);
        button.type = "button";
        button.dataset.nodeId = btn.id;
        button.addEventListener("click", function () { onToolbarAction(btn); });
        toolbar.appendChild(button);
        state.toolbarButtons.push({ element: button, node: btn });
      });
    }
    card.appendChild(toolbar);

    // Grid
    var gridNode = findNode(def.layout, function (n) { return n.type === "dataGrid"; });
    state.gridNode = gridNode;
    var ds = gridNode ? def.dataSources[gridNode.dataSource] : null;
    state.pageSize = (ds && ds.pageSize) || 50;
    state.maxPageSize = (ds && ds.maxPageSize) || state.pageSize;
    var defaultSort = (ds && ds.defaultSort && ds.defaultSort.length) ? ds.defaultSort[0] : null;
    state.sortField = defaultSort ? defaultSort.field : null;
    state.sortDirection = defaultSort && defaultSort.direction ? defaultSort.direction : "asc";

    // Grid: đọc semantic props (mọi renderer hiểu) + rendererHints namespace "web".
    var gridHints = hintsFor(gridNode, "web");
    var gridWrapClass = "grid-wrap";
    if (hintBool(gridHints, "stickyHeader", false)) gridWrapClass += " sticky-header";
    var gridWrap = el("div", gridWrapClass);
    var tableClass = "grid";
    if (gridNode && gridNode.stripedRows) tableClass += " striped";
    if (gridNode && gridNode.dense) tableClass += " dense";
    var table = el("table", tableClass);
    var thead = el("thead");
    var headRow = el("tr");
    (gridNode && gridNode.columns ? gridNode.columns : []).forEach(function (col) {
      var th = el("th", col.sortable ? "sortable" : "");
      th.appendChild(el("span", "", col.label || col.field));
      if (col.sortable) {
        var ind = el("span", "sort-indicator", "");
        ind.dataset.sortField = col.field;
        th.appendChild(ind);
        th.addEventListener("click", function () { onSortClick(col.field); });
      }
      headRow.appendChild(th);
    });
    thead.appendChild(headRow);
    table.appendChild(thead);
    var tbody = el("tbody");
    tbody.id = "gridBody";
    table.appendChild(tbody);
    gridWrap.appendChild(table);
    card.appendChild(gridWrap);

    // Pager
    var pager = el("div", "pager");
    var pagerInfo = el("span", "page-info");
    var prev = el("button", "", "Trước");
    prev.type = "button";
    prev.addEventListener("click", function () { loadRows(state.page - 1); });
    var indicator = el("span", "page-indicator");
    var next = el("button", "", "Sau");
    next.type = "button";
    next.addEventListener("click", function () { loadRows(state.page + 1); });
    var pagerActions = el("div", "pager-actions");
    pagerActions.appendChild(prev);
    pagerActions.appendChild(indicator);
    pagerActions.appendChild(next);
    pager.appendChild(pagerInfo);
    pager.appendChild(pagerActions);
    card.appendChild(pager);
    state.pager = { info: pagerInfo, prev: prev, next: next, indicator: indicator };

    root.appendChild(card);

    renderRows();
    updatePager();
    updateSortIndicators();
    applyPermissionVisibility();
  }

  function applyPermissionVisibility() {
    state.toolbarButtons.forEach(function (item) {
      var visible = evalPredicate(item.node.visibleWhen);
      item.element.hidden = !visible;
      var needsSelection = !!item.node.requiresSelection;
      item.element.disabled = !visible || state.offline || (needsSelection && !state.selectedId);
      if (state.offline) item.element.title = "Ngoại tuyến: không thể thao tác";
      else if (needsSelection && !state.selectedId) item.element.title = "Hãy chọn một dòng";
      else item.element.title = "";
    });
  }

  function updateSortIndicators() {
    var indicators = document.querySelectorAll(".sort-indicator");
    for (var i = 0; i < indicators.length; i++) {
      var ind = indicators[i];
      if (ind.dataset.sortField === state.sortField) {
        ind.textContent = state.sortDirection === "asc" ? "\u25B2" : "\u25BC";
      } else {
        ind.textContent = "";
      }
    }
  }

  function updatePager() {
    if (!state.pager) return;
    var total = Number(state.totalCount || 0);
    state.pager.info.textContent = "Tổng " + total.toLocaleString("vi-VN") + " bản ghi - " + state.pageSize + " dòng/trang";
    state.pager.indicator.textContent = "Trang " + state.page + " / " + state.totalPages;
    state.pager.prev.disabled = state.offline || state.page <= 1;
    state.pager.next.disabled = state.offline || state.page >= state.totalPages;
  }

  // Renderer chỉ đọc namespace của chính nó; namespace renderer khác bị bỏ qua.
  function hintsFor(node, renderer) {
    if (!node || !node.rendererHints) return {};
    var ns = node.rendererHints[renderer];
    return (ns && typeof ns === "object") ? ns : {};
  }

  function hintBool(hints, key, fallback) {
    if (!Object.prototype.hasOwnProperty.call(hints, key)) return fallback;
    return hints[key] === "true" || hints[key] === "1";
  }

  function pad2(n) { return (n < 10 ? "0" : "") + n; }

  function formatDate(value, format) {
    if (!value) return "";
    var d = new Date(value);
    if (isNaN(d.getTime())) return String(value);
    if (format === "dd/MM/yyyy") {
      return pad2(d.getDate()) + "/" + pad2(d.getMonth() + 1) + "/" + d.getFullYear();
    }
    return pad2(d.getDate()) + "/" + pad2(d.getMonth() + 1) + "/" + d.getFullYear() +
      " " + pad2(d.getHours()) + ":" + pad2(d.getMinutes());
  }

  function renderCell(td, col, row) {
    var value = row[col.field];
    if (col.type === "enum" && col.options) {
      var label = value === null || value === undefined ? "" : String(value);
      for (var i = 0; i < col.options.length; i++) {
        if (col.options[i].value === value) { label = col.options[i].label; break; }
      }
      td.appendChild(el("span", "pill " + (value === "Active" ? "ok" : "off"), label));
    } else if (col.type === "datetime") {
      td.textContent = formatDate(value, col.format);
    } else {
      td.textContent = value === null || value === undefined ? "" : String(value);
    }
  }

  // Chỉ cập nhật vùng grid (không dựng lại toolbar/trang).
  function renderRows() {
    var tbody = $("gridBody");
    if (!tbody) return;
    tbody.innerHTML = "";
    var columns = (state.gridNode && state.gridNode.columns) ? state.gridNode.columns : [];

    if (state.loading) {
      var loadingRow = el("tr", "empty");
      var loadingCell = el("td", "", "Đang tải dữ liệu...");
      loadingCell.colSpan = Math.max(1, columns.length);
      loadingRow.appendChild(loadingCell);
      tbody.appendChild(loadingRow);
      return;
    }
    if (!state.rows.length) {
      var emptyRow = el("tr", "empty");
      var emptyCell = el("td", "", state.offline ? "Ngoại tuyến - chưa có dữ liệu." : "Không có dữ liệu.");
      emptyCell.colSpan = Math.max(1, columns.length);
      emptyRow.appendChild(emptyCell);
      tbody.appendChild(emptyRow);
      return;
    }

    state.rows.forEach(function (row) {
      var tr = el("tr", row.id === state.selectedId ? "selected" : "");
      tr.dataset.id = row.id;
      columns.forEach(function (col) {
        var td = el("td");
        renderCell(td, col, row);
        tr.appendChild(td);
      });
      tr.addEventListener("click", function () { selectRow(row.id); });
      tr.addEventListener("dblclick", function () { selectRow(row.id); triggerDefaultEdit(); });
      tbody.appendChild(tr);
    });
  }

  function selectRow(id) {
    state.selectedId = id;
    var tbody = $("gridBody");
    if (tbody) {
      var rows = tbody.querySelectorAll("tr");
      for (var i = 0; i < rows.length; i++) {
        rows[i].classList.toggle("selected", rows[i].dataset.id === id);
      }
    }
    applyPermissionVisibility();
  }

  function selectedRow() {
    if (!state.selectedId) return null;
    for (var i = 0; i < state.rows.length; i++) {
      if (state.rows[i].id === state.selectedId) return state.rows[i];
    }
    return null;
  }

  function triggerDefaultEdit() {
    for (var i = 0; i < state.toolbarButtons.length; i++) {
      var item = state.toolbarButtons[i];
      if (item.element.hidden || item.element.disabled) continue;
      var action = state.definition.actions[item.node.action];
      if (action && action.type === "openForm" && action.mode === "edit") {
        onToolbarAction(item.node);
        return;
      }
    }
  }

  // -------------------------------------------------------------------------
  // Tải dữ liệu grid (phân trang phía server)
  // -------------------------------------------------------------------------
  async function loadRows(targetPage) {
    if (state.offline) {
      setStatus("Ngoại tuyến: chỉ hiển thị dữ liệu đã có.", true);
      return;
    }
    if (!state.gridNode || !state.session) return;
    var desiredPage = targetPage && targetPage > 0 ? targetPage : state.page;
    var requestId = ++state.rowsSeq;
    if (state.rowsAbort) state.rowsAbort.abort();
    var controller = newAbortController();
    state.rowsAbort = controller;
    var signal = controller ? controller.signal : undefined;
    var user = state.user;
    var gridNode = state.gridNode;
    var definitionVersion = state.session.version;
    var started = Date.now();
    state.loading = true;
    renderRows();
    setStatus("Đang tải dữ liệu...");

    var body = {
      definitionVersion: definitionVersion,
      page: desiredPage,
      pageSize: state.pageSize,
      sortField: state.sortField,
      sortDirection: state.sortDirection
    };

    var r;
    try {
      r = await rawRequest(
        "/api/ui/runtime/query/" + encodeURIComponent(PAGE_ID) + "/" + encodeURIComponent(gridNode.dataSource),
        { method: "POST", headers: { "Content-Type": "application/json" }, body: body, user: user, signal: signal });
    } catch (err) {
      if (requestId !== state.rowsSeq) return;
      state.loading = false;
      renderRows();
      setStatus(err.message, true);
      return;
    }

    if (requestId !== state.rowsSeq) return;
    state.loading = false;
    if (r.status === 409 && r.data && r.data.error &&
        (r.data.error.code === "UI_VERSION_CONFLICT" || r.data.error.code === "UI_VERSION_REVOKED")) {
      toast("Phiên bản giao diện đã thay đổi. Đang tải lại...", "warn");
      await loadPage(false);
      return;
    }
    if (!r.ok) {
      var msg = errorMessage(r);
      renderRows();
      updatePager();
      setStatus(msg, true);
      toast(msg, "error");
      return;
    }

    var data = r.data || {};
    state.rows = data.items || [];
    state.page = data.page || 1;
    state.pageSize = data.pageSize || state.pageSize;
    state.totalCount = data.totalCount || 0;
    state.totalPages = data.totalPages || 1;
    if (state.selectedId && !state.rows.some(function (x) { return x.id === state.selectedId; })) {
      state.selectedId = null;
    }
    renderRows();
    updatePager();
    applyPermissionVisibility();
    updateSortIndicators();
    setStatus("Đã tải " + state.rows.length + " / " + Number(state.totalCount).toLocaleString("vi-VN") +
      " bản ghi (" + (Date.now() - started) + " ms, gọi localhost).");
  }

  function onSortClick(field) {
    if (state.offline) return;
    if (state.sortField === field) {
      state.sortDirection = state.sortDirection === "asc" ? "desc" : "asc";
    } else {
      state.sortField = field;
      state.sortDirection = "asc";
    }
    updateSortIndicators();
    loadRows(1);
  }

  // -------------------------------------------------------------------------
  // Gọi action (form / command) - server quyết định API mapping & phân quyền
  // -------------------------------------------------------------------------
  async function postAction(actionId, body) {
    var url = "/api/ui/runtime/actions/" + encodeURIComponent(PAGE_ID) + "/" + encodeURIComponent(actionId);
    var r = await rawRequest(url, { method: "POST", headers: { "Content-Type": "application/json" }, body: body });
    return r;
  }

  async function handleVersionConflict(r) {
    if (r && r.status === 409 && r.data && r.data.error &&
        (r.data.error.code === "UI_VERSION_CONFLICT" || r.data.error.code === "UI_VERSION_REVOKED")) {
      toast("Phiên bản giao diện đã thay đổi. Đang tải lại...", "warn");
      closeModal();
      await loadPage(false);
      return true;
    }
    return false;
  }

  function applyEffectivePermissions(data) {
    if (data && data.effectivePermissions) {
      state.session.effectivePermissions = data.effectivePermissions;
      applyPermissionVisibility();
    }
  }

  async function refreshIfRequested(data) {
    if (!data || !data.refresh || !state.gridNode) return;
    if (data.refresh.indexOf(state.gridNode.id) >= 0) {
      await loadRows(state.page);
    }
  }

  async function onToolbarAction(btnNode) {
    var actionId = btnNode.action;
    var action = state.definition.actions[actionId];
    if (!action) return;
    if (state.offline) { toast("Ngoại tuyến: không thể thao tác.", "warn"); return; }
    if (btnNode.requiresSelection && !state.selectedId) { toast("Hãy chọn một dòng.", "warn"); return; }

    if (action.type === "openForm") {
      await openFormAction(actionId, action);
      return;
    }
    if (action.type === "command") {
      if (action.confirm) {
        var ok = window.confirm(action.confirm.title ? action.confirm.title + "\n" + action.confirm.message : action.confirm.message);
        if (!ok) return;
      }
      var selected = selectedRow();
      var bindSelection = !!btnNode.requiresSelection && selected !== null;
      var body = {
        definitionVersion: state.session.version,
        recordId: bindSelection ? selected.id : null,
        payload: null,
        rowVersion: bindSelection ? selected.rowVersion : null,
        idempotencyKey: makeIdempotencyKey()
      };
      var r;
      try { r = await postAction(actionId, body); }
      catch (err) { toast(err.message, "error"); return; }
      if (await handleVersionConflict(r)) return;
      if (!r.ok || !r.data || !r.data.ok) {
        toast(errorMessage(r), "error");
        return;
      }
      applyEffectivePermissions(r.data);
      if (r.data.message) toast(r.data.message, "ok");
      await refreshIfRequested(r.data);
    }
  }

  function makeIdempotencyKey() {
    if (window.crypto && window.crypto.randomUUID) return window.crypto.randomUUID();
    return "idem-" + Date.now() + "-" + Math.random().toString(16).slice(2);
  }

  async function loadLookups(formDef) {
    var fields = formDef.fields || [];
    for (var i = 0; i < fields.length; i++) {
      var f = fields[i];
      if (f.component === "lookUp" && f.dataSource && !state.lookups[f.dataSource]) {
        var url = "/api/ui/runtime/lookup/" + encodeURIComponent(PAGE_ID) + "/" + encodeURIComponent(f.dataSource) +
          "?version=" + encodeURIComponent(state.session.version);
        var r = await rawRequest(url, { method: "POST", headers: { "Content-Type": "application/json" }, body: {} });
        if (!r.ok) throw new ApiError(errorMessage(r), r.status);
        state.lookups[f.dataSource] = (r.data && r.data.items) ? r.data.items : [];
      }
    }
  }

  async function openFormAction(actionId, action) {
    var formDef = state.definition.forms[action.form];
    if (!formDef) { toast("Không tìm thấy form trong UI Definition.", "error"); return; }

    var selected = selectedRow();
    if (action.mode === "edit" && !selected) { toast("Hãy chọn một dòng.", "warn"); return; }

    var loadBody = {
      definitionVersion: state.session.version,
      recordId: action.mode === "edit" ? selected.id : null,
      payload: null,
      rowVersion: action.mode === "edit" ? selected.rowVersion : null,
      idempotencyKey: null
    };
    setStatus("Đang chuẩn bị form...");
    var r;
    try { r = await postAction(actionId, loadBody); }
    catch (err) { setStatus("", false); toast(err.message, "error"); return; }
    if (await handleVersionConflict(r)) return;
    if (!r.ok || !r.data || !r.data.ok) {
      setStatus("", false);
      toast(errorMessage(r), "error");
      return;
    }

    try { await loadLookups(formDef); }
    catch (lkErr) { setStatus("", false); toast(lkErr.message, "error"); return; }

    setStatus("", false);
    openModal(formDef, action, actionId, r.data.record || {}, r.data.rowVersion || "");
  }

  // -------------------------------------------------------------------------
  // Modal form + validation
  // -------------------------------------------------------------------------
  function closeModal() {
    var root = $("modalRoot");
    if (root) root.innerHTML = "";
  }

  function clientValidate(formDef, values) {
    var errors = {};
    var fields = formDef.fields || [];
    for (var i = 0; i < fields.length; i++) {
      var f = fields[i];
      var raw = values[f.field];
      var value = raw === undefined || raw === null ? "" : String(raw).trim();
      if (f.required && !value) {
        errors[f.field] = f.label + " là bắt buộc.";
        continue;
      }
      var rules = f.validators || [];
      for (var j = 0; j < rules.length; j++) {
        var rule = rules[j];
        if (!value) continue;
        if (rule.rule === "maxLength") {
          var max = parseInt(rule.value, 10);
          if (!isNaN(max) && value.length > max) {
            errors[f.field] = rule.message || (f.label + " tối đa " + max + " ký tự.");
          }
        } else if (rule.rule === "pattern") {
          try {
            if (!(new RegExp(rule.value)).test(value)) {
              errors[f.field] = rule.message || (f.label + " không đúng định dạng.");
            }
          } catch (e) {
            // Fail-closed: pattern không parse được trên JS thì không cho submit
            // thay vì âm thầm bỏ qua validation (gate đã chặn pattern loại này).
            errors[f.field] = f.label + ": quy tắc kiểm tra không hợp lệ.";
          }
        }
      }
    }
    return errors;
  }

  function showFieldErrors(fieldErrors) {
    var modal = $("modalRoot");
    if (!modal) return;
    var inputs = modal.querySelectorAll("[data-field-input]");
    for (var i = 0; i < inputs.length; i++) inputs[i].classList.remove("invalid");
    var errorNodes = modal.querySelectorAll("[data-error-for]");
    for (var k = 0; k < errorNodes.length; k++) errorNodes[k].textContent = "";
    var byField = fieldErrors || {};
    Object.keys(byField).forEach(function (field) {
      var errNode = modal.querySelector('[data-error-for="' + field + '"]');
      if (errNode) errNode.textContent = byField[field];
      var input = modal.querySelector('[data-field-input="' + field + '"]');
      if (input) input.classList.add("invalid");
    });
  }

  function openModal(formDef, action, actionId, record, rowVersion) {
    var modalRoot = $("modalRoot");
    modalRoot.innerHTML = "";
    var mode = action.mode || "create";
    var isEdit = mode === "edit";

    var backdrop = el("div", "modal-backdrop");
    var modal = el("div", "modal");
    modal.setAttribute("role", "dialog");
    modal.setAttribute("aria-modal", "true");

    var header = el("div", "modal-header");
    header.appendChild(el("h2", "", (formDef.title || formDef.id) + " - " + (isEdit ? "Cập nhật" : "Thêm mới")));
    modal.appendChild(header);

    var form = el("form");
    form.noValidate = true;
    var body = el("div", "modal-body");

    var fields = formDef.fields || [];
    for (var i = 0; i < fields.length; i++) {
      var f = fields[i];
      var wrapper = el("div", "field");
      var id = "field-" + f.field;
      var label = el("label", "", f.label);
      label.setAttribute("for", id);
      if (f.required) {
        var req = el("span", "req", " *");
        label.appendChild(req);
      }
      wrapper.appendChild(label);

      var input;
      if (f.component === "select") {
        input = el("select");
        var emptyOpt = el("option", "", "-- Chọn --");
        emptyOpt.value = "";
        input.appendChild(emptyOpt);
        (f.options || []).forEach(function (opt) {
          var option = el("option", "", opt.label);
          option.value = opt.value;
          input.appendChild(option);
        });
      } else if (f.component === "lookUp") {
        input = el("select");
        var emptyLookup = el("option", "", "-- Chọn --");
        emptyLookup.value = "";
        input.appendChild(emptyLookup);
        var items = state.lookups[f.dataSource] || [];
        items.forEach(function (item) {
          var option = el("option", "", item.name);
          option.value = item.id;
          input.appendChild(option);
        });
      } else {
        input = el("input");
        input.type = "text";
        if (f.placeholder) input.placeholder = f.placeholder;
      }
      input.id = id;
      input.name = f.field;
      input.dataset.fieldInput = f.field;
      input.value = record[f.field] !== undefined && record[f.field] !== null ? String(record[f.field]) : "";
      if (isEdit && f.readOnlyOnEdit) input.disabled = true;
      wrapper.appendChild(input);

      var errorNode = el("div", "field-error");
      errorNode.dataset.errorFor = f.field;
      wrapper.appendChild(errorNode);
      body.appendChild(wrapper);
    }
    form.appendChild(body);

    var footer = el("div", "modal-footer");
    var cancelBtn = el("button", "", "Hủy");
    cancelBtn.type = "button";
    cancelBtn.addEventListener("click", closeModal);
    var saveBtn = el("button", "primary", "Lưu");
    saveBtn.type = "submit";
    footer.appendChild(cancelBtn);
    footer.appendChild(saveBtn);
    form.appendChild(footer);
    modal.appendChild(form);
    backdrop.appendChild(modal);
    modalRoot.appendChild(backdrop);

    form.addEventListener("submit", async function (evt) {
      evt.preventDefault();
      var values = {};
      var inputs = modal.querySelectorAll("[data-field-input]");
      for (var n = 0; n < inputs.length; n++) {
        var inp = inputs[n];
        values[inp.dataset.fieldInput] = inp.value;
      }
      if (isEdit) {
        // code bị readOnlyOnEdit -> vẫn gửi lại giá trị hiện tại để server đối chiếu
        (formDef.fields || []).forEach(function (ff) {
          if (values[ff.field] === undefined) values[ff.field] = "";
        });
      }

      var clientErrors = clientValidate(formDef, values);
      if (Object.keys(clientErrors).length > 0) {
        showFieldErrors(clientErrors);
        return;
      }
      showFieldErrors({});
      saveBtn.disabled = true;
      saveBtn.textContent = "Đang lưu...";

      var submitActionId = action.submitAction;
      var submitDef = state.definition.actions[submitActionId];
      if (!submitDef) {
        saveBtn.disabled = false;
        saveBtn.textContent = "Lưu";
        toast("Không tìm thấy action lưu trong UI Definition.", "error");
        return;
      }
      var submitBody = {
        definitionVersion: state.session.version,
        recordId: isEdit ? record.id : null,
        payload: values,
        rowVersion: isEdit ? rowVersion : null,
        idempotencyKey: makeIdempotencyKey()
      };

      var r;
      try { r = await postAction(submitActionId, submitBody); }
      catch (err) {
        saveBtn.disabled = false;
        saveBtn.textContent = "Lưu";
        toast(err.message, "error");
        return;
      }
      if (await handleVersionConflict(r)) return;

      if (!r.ok || !r.data || !r.data.ok) {
        saveBtn.disabled = false;
        saveBtn.textContent = "Lưu";
        var fieldErrors = {};
        var errObj = r.data && r.data.error ? r.data.error : null;
        if (errObj && errObj.fieldErrors && errObj.fieldErrors.length) {
          errObj.fieldErrors.forEach(function (fe) { fieldErrors[fe.field] = fe.message; });
          showFieldErrors(fieldErrors);
        }
        toast(errorMessage(r), "error");
        return;
      }

      var successAction = submitDef.onSuccess || action.onSuccess || {};
      closeModal();
      applyEffectivePermissions(r.data);
      if (r.data.message) toast(r.data.message, "ok");
      if (successAction.refresh && state.gridNode && successAction.refresh.indexOf(state.gridNode.id) >= 0) {
        await loadRows(state.page);
      }
    });
  }

  // -------------------------------------------------------------------------
  // Khởi động
  // -------------------------------------------------------------------------
  function init() {
    var select = $("userSelect");
    if (select) {
      select.value = state.user;
      select.addEventListener("change", function () {
        state.user = select.value;
        state.selectedId = null;
        state.renderedVersion = null;
        state.rows = [];
        state.totalCount = 0;
        state.page = 1;
        renderRows();
        updatePager();
        loadPage(true);
      });
    }
    document.addEventListener("keydown", function (evt) {
      if (evt.key === "Escape") closeModal();
    });
    loadPage(true);
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", init);
  } else {
    init();
  }
})();
