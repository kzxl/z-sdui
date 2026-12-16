using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Sdui.Contracts;

namespace SduiPoC.WinForms
{
    /// <summary>
    /// Self-test chạy trên .NET Framework (net462, C# 6):
    /// - Mở ShellForm thật, chờ ShellForm tự tải UI Definition + query từ server.
    /// - Kiểm tra control được dựng động (toolbar, cột grid, dữ liệu, trạng thái nút).
    /// - Gọi SduiClient thật (Newtonsoft.Json) để kiểm tra ETag, version conflict, CRUD, phân quyền.
    /// Kết quả ghi ra file report để có thể đọc từ CI/terminal.
    /// </summary>
    public static class SelfTest
    {
        private static readonly StringBuilder Log = new StringBuilder();
        private static int _passed;
        private static int _failed;

        private static void Check(bool condition, string name, string detail = null)
        {
            if (condition)
            {
                _passed++;
                Log.AppendLine("PASS  " + name + (string.IsNullOrEmpty(detail) ? string.Empty : "  [" + detail + "]"));
            }
            else
            {
                _failed++;
                Log.AppendLine("FAIL  " + name + (string.IsNullOrEmpty(detail) ? string.Empty : "  [" + detail + "]"));
            }
        }

        public static int Run(string baseUrl, string user, string reportPath)
        {
            Log.Length = 0;
            _passed = 0;
            _failed = 0;
            Log.AppendLine("== SduiPoC.CompatCheck (net462 / C# 6, CLR " + Environment.Version + ") ==");

            try
            {
                var client = new SduiClient(baseUrl, user);
                var form = new ShellForm(client);
                form.Shown += async delegate(object s, EventArgs e)
                {
                    try
                    {
                        await InspectFormAsync(form, client, baseUrl);
                    }
                    catch (Exception ex)
                    {
                        Check(false, "SelfTest exception", ex.GetType().Name + ": " + ex.Message);
                    }
                    finally
                    {
                        Log.AppendLine("Tổng kiểm tra: " + (_passed + _failed) + " | PASS: " + _passed + " | FAIL: " + _failed);
                        try { File.WriteAllText(reportPath, Log.ToString(), Encoding.UTF8); } catch (Exception) { }
                        form.Close();
                    }
                };
                Application.Run(form);
            }
            catch (Exception ex)
            {
                Log.AppendLine("FATAL " + ex);
                try { File.WriteAllText(reportPath, Log.ToString(), Encoding.UTF8); } catch (Exception) { }
                return 2;
            }
            return _failed == 0 ? 0 : 1;
        }

        private static async Task InspectFormAsync(ShellForm form, SduiClient client, string baseUrl)
        {
            const string pageId = "mds.materials.list";

            bool ready = await WaitUntil(delegate { return GetStatus(form).StartsWith("Đã tải"); }, 15000);
            Check(ready, "ShellForm tải session + UI Definition + query thành công", GetStatus(form));

            var grid = GetField<DataGridView>(form, "_grid");
            var header = GetField<Label>(form, "_headerLabel");
            var definition = GetField<UiPageDefinition>(form, "_definition");

            Check(definition != null && definition.Id == pageId && definition.Version == "1.0.0",
                "WinForms renderer tải cùng UI Definition từ server (mds.materials.list@1.0.0)",
                definition != null ? definition.Id + "@" + definition.Version : "null");
            Check(header != null && header.Text.Contains("v1.0.0"), "Header hiển thị version runtime", header != null ? header.Text : "null");
            Check(grid != null && grid.Columns.Count == 5, "Grid dựng 5 cột từ dataGrid.columns", grid != null ? "columns=" + grid.Columns.Count : "null");
            Check(grid != null && grid.Rows.Count == 50, "Grid bind 50 dòng đầu tiên (phân trang server)", grid != null ? "rows=" + grid.Rows.Count : "null");

            if (grid != null && grid.Rows.Count > 0)
            {
                string firstCode = Convert.ToString(grid.Rows[0].Cells[0].Value);
                string statusLabel = Convert.ToString(grid.Rows[0].Cells[3].Value);
                Check(firstCode == "VT-00001", "Dòng đầu tiên = VT-00001 (sort mặc định từ definition)", firstCode);
                Check(statusLabel == "Đang dùng", "Enum status được map sang nhãn hiển thị", statusLabel);
            }

            var buttonsBefore = ReadToolbar(form);
            var addBefore = FindButton(buttonsBefore, "Thêm");
            var editBefore = FindButton(buttonsBefore, "Sửa");
            var deleteBefore = FindButton(buttonsBefore, "Xóa");
            Check(buttonsBefore.Count == 3, "Toolbar dựng đủ 3 nút từ UI Definition", "count=" + buttonsBefore.Count);
            Check(addBefore.Visible && addBefore.Enabled, "Editor: nút Thêm visible + enabled");
            Check(editBefore.Visible && !editBefore.Enabled, "Chưa chọn dòng: nút Sửa visible nhưng disabled (requiresSelection)");
            Check(!deleteBefore.Visible, "Editor: nút Xóa bị ẩn theo visibleWhen.permission=material.delete");

            if (grid != null && grid.Rows.Count > 0)
            {
                grid.CurrentCell = grid.Rows[0].Cells[0];
                grid.Rows[0].Selected = true;
                await Task.Delay(150);
                var buttonsAfter = ReadToolbar(form);
                var editAfter = FindButton(buttonsAfter, "Sửa");
                var selectedIdField = typeof(ShellForm).GetField("_selectedId", BindingFlags.Instance | BindingFlags.NonPublic);
                string selectedId = selectedIdField != null ? Convert.ToString(selectedIdField.GetValue(form)) : "?";
                Check(editAfter.Visible && editAfter.Enabled, "Chọn 1 dòng: nút Sửa được bật",
                    "selectedId=" + selectedId + ", currentRow=" + (grid.CurrentRow != null ? Convert.ToString(grid.CurrentRow.Tag) : "null") +
                    ", selectedRows=" + grid.SelectedRows.Count + ", editEnabled=" + editAfter.Enabled);
            }

            // ---- SduiClient trên net462: session, cache ETag, version conflict ----
            var session = await client.GetSessionAsync(pageId);
            Check(session != null && session.Version == "1.0.0", "SduiClient.GetSessionAsync = 1.0.0");
            var def1 = await client.GetDefinitionAsync(session);
            var def2 = await client.GetDefinitionAsync(session);
            Check(def1 != null && def2 != null && !client.LastDefinitionFromCache, "Definition lần 2 nhận 304 và dùng cache ETag (vẫn online)", "offlineFallback=" + client.LastDefinitionFromCache);

            // ---- H7: cache đĩa hỏng/bị khóa phải là cache miss, không làm sập UI ----
            var cachePath = Path.Combine(client.CacheDirectory, "definition-mds.materials.list-1.0.0.json");
            File.WriteAllText(cachePath, "{ not-json", Encoding.UTF8);
            var defAfterCorrupt = await client.GetDefinitionAsync(session);
            Check(defAfterCorrupt != null && defAfterCorrupt.Version == "1.0.0" && !client.LastDefinitionFromCache,
                "Cache definition hỏng (JSON lỗi) được coi là cache miss và tự tải lại từ server");
            using (var lockStream = new FileStream(cachePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var defWhileLocked = await client.GetDefinitionAsync(session);
                Check(defWhileLocked != null && defWhileLocked.Version == "1.0.0" && !client.LastDefinitionFromCache,
                    "Cache definition bị khóa đọc (IOException) không làm sập client, tự tải lại từ server");
            }

            bool conflict = false;
            try
            {
                var badReq = new QueryRequest();
                badReq.DefinitionVersion = "0.0.1";
                badReq.Page = 1;
                badReq.PageSize = 50;
                badReq.SortField = "code";
                badReq.SortDirection = "asc";
                await client.QueryAsync(pageId, "materials", badReq);
            }
            catch (SduiApiException ex)
            {
                conflict = ex.StatusCode == 409 && ex.ErrorCode == "UI_VERSION_CONFLICT";
            }
            Check(conflict, "Query với definitionVersion cũ bị từ chối 409 UI_VERSION_CONFLICT");

            // ---- Hồ sơ runtime + preview draft + rendererHints (1.1.0) ----
            Check(session.Channel == "stable", "Session theo hồ sơ client nhận channel stable", session.Channel);

            var previewClient = new SduiClient(baseUrl, "admin");
            previewClient.PreviewVersion = "1.1.0";
            UiPageDefinition previewDef = null;
            bool previewOk = false;
            try
            {
                var previewSession = await previewClient.GetSessionAsync(pageId);
                previewOk = previewSession != null && previewSession.Version == "1.1.0" && previewSession.Channel == "preview";
                if (previewOk) previewDef = await previewClient.GetDefinitionAsync(previewSession);
            }
            catch (SduiApiException) { }
            Check(previewOk, "Admin preview draft 1.1.0 qua SduiClient = channel preview");
            var previewGrid = FindNode(previewDef != null ? previewDef.Layout : null, "dataGrid");
            Check(previewGrid != null && previewGrid.StripedRows && previewGrid.Dense,
                "Definition 1.1.0 có semantic props stripedRows + dense");
            Dictionary<string, string> winHints = null;
            Check(previewGrid != null && previewGrid.RendererHints != null &&
                previewGrid.RendererHints.TryGetValue("winforms", out winHints) &&
                winHints["columnHeadersHeight"] == "38" && winHints["rowHeadersVisible"] == "false",
                "Definition 1.1.0 có rendererHints.winforms đúng allowlist");

            var editorPreview = new SduiClient(baseUrl, client.User);
            editorPreview.PreviewVersion = "1.1.0";
            bool previewForbidden = false;
            try
            {
                await editorPreview.GetSessionAsync(pageId);
            }
            catch (SduiApiException ex)
            {
                previewForbidden = ex.StatusCode == 403 && ex.ErrorCode == "PREVIEW_FORBIDDEN";
            }
            Check(previewForbidden, "Editor preview draft bị 403 PREVIEW_FORBIDDEN");

            // ---- CRUD bằng SduiClient (Newtonsoft.Json trên net462) ----
            var admin = new SduiClient(baseUrl, "admin");
            var adminSession = await admin.GetSessionAsync(pageId);
            Check(adminSession.EffectivePermissions.Contains("material.delete"), "Admin có material.delete");

            var loadCreate = new ActionRequest();
            loadCreate.DefinitionVersion = adminSession.Version;
            var loadResponse = await admin.ActionAsync(pageId, "material.create", loadCreate);
            Check(loadResponse != null && loadResponse.Ok && loadResponse.Record != null && loadResponse.Record["status"] == "Active",
                "net462 client: action material.create trả default status=Active");

            string code = "VT-NET462-" + DateTime.Now.ToString("HHmmss");
            var createReq = new ActionRequest();
            createReq.DefinitionVersion = adminSession.Version;
            createReq.IdempotencyKey = Guid.NewGuid().ToString("N");
            createReq.Payload = new Dictionary<string, string>();
            createReq.Payload["code"] = code;
            createReq.Payload["name"] = "Vật tư tạo từ net462";
            createReq.Payload["uomId"] = "U01";
            createReq.Payload["status"] = "Active";

            var created = await admin.ActionAsync(pageId, "material.submitCreate", createReq);
            bool createOk = created != null && created.Ok && created.Record != null && created.Record["code"] == code && !string.IsNullOrEmpty(created.RowVersion);
            Check(createOk, "net462 client: submitCreate thành công", created != null && created.Record != null ? created.Record["id"] : "null");
            if (!createOk) return;

            string id = created.Record["id"];
            string rowVersion = created.RowVersion;

            bool forbidden = false;
            try
            {
                var editorDelete = new ActionRequest();
                editorDelete.DefinitionVersion = adminSession.Version;
                editorDelete.RecordId = id;
                editorDelete.RowVersion = rowVersion;
                await client.ActionAsync(pageId, "material.delete", editorDelete);
            }
            catch (SduiApiException ex)
            {
                forbidden = ex.StatusCode == 403 && ex.ErrorCode == "FORBIDDEN";
            }
            Check(forbidden, "net462 client: editor gọi material.delete bị 403 FORBIDDEN");

            var updateReq = new ActionRequest();
            updateReq.DefinitionVersion = adminSession.Version;
            updateReq.RecordId = id;
            updateReq.RowVersion = rowVersion;
            updateReq.Payload = new Dictionary<string, string>();
            updateReq.Payload["code"] = code;
            updateReq.Payload["name"] = "Vật tư net462 đã sửa";
            updateReq.Payload["uomId"] = "U02";
            updateReq.Payload["status"] = "Inactive";

            var updated = await admin.ActionAsync(pageId, "material.submitUpdate", updateReq);
            bool updateOk = updated != null && updated.Ok && updated.Record != null &&
                updated.Record["name"] == "Vật tư net462 đã sửa" && updated.RowVersion != rowVersion;
            Check(updateOk, "net462 client: submitUpdate thành công và rowVersion đổi");
            if (!updateOk) return;

            bool stale = false;
            try
            {
                await admin.ActionAsync(pageId, "material.submitUpdate", updateReq);
            }
            catch (SduiApiException ex)
            {
                stale = ex.StatusCode == 409 && ex.ErrorCode == "CONCURRENCY_CONFLICT";
            }
            Check(stale, "net462 client: submitUpdate với rowVersion cũ bị 409 CONCURRENCY_CONFLICT");

            var deleteReq = new ActionRequest();
            deleteReq.DefinitionVersion = adminSession.Version;
            deleteReq.RecordId = id;
            deleteReq.RowVersion = updated.RowVersion;
            var deleted = await admin.ActionAsync(pageId, "material.delete", deleteReq);
            Check(deleted != null && deleted.Ok && deleted.Message == "Đã xóa vật tư.",
                "net462 client: material.delete dọn dữ liệu test thành công");

            // ---- Renderer áp dụng semantic props + rendererHints.winforms ----
            if (previewDef != null && grid != null)
            {
                var buildPage = typeof(ShellForm).GetMethod("BuildPage", BindingFlags.Instance | BindingFlags.NonPublic);
                if (buildPage != null)
                {
                    buildPage.Invoke(form, new object[] { previewDef });
                    bool applied = grid.RowTemplate.Height == 24 &&
                        grid.ColumnHeadersHeight == 38 &&
                        grid.RowHeadersVisible == false &&
                        grid.AlternatingRowsDefaultCellStyle.BackColor == Color.FromArgb(247, 249, 252);
                    Check(applied, "WinForms renderer áp dụng stripedRows/dense + rendererHints.winforms (height=38, dense=24, striped)",
                        "rowHeight=" + grid.RowTemplate.Height + ", headerHeight=" + grid.ColumnHeadersHeight +
                        ", rowHeaders=" + grid.RowHeadersVisible + ", altColor=" + grid.AlternatingRowsDefaultCellStyle.BackColor);
                }
            }
        }

        private static UiNode FindNode(UiNode node, string type)
        {
            if (node == null) return null;
            if (node.Type == type) return node;
            if (node.Children != null)
            {
                foreach (var child in node.Children)
                {
                    var found = FindNode(child, type);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private static async Task<bool> WaitUntil(Func<bool> condition, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (condition()) return true;
                await Task.Delay(100);
            }
            return condition();
        }

        private static T GetField<T>(object target, string name) where T : class
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            return field != null ? field.GetValue(target) as T : null;
        }

        private static string GetStatus(ShellForm form)
        {
            var label = GetField<Label>(form, "_statusLabel");
            return label != null ? label.Text : string.Empty;
        }

        private static List<ButtonState> ReadToolbar(ShellForm form)
        {
            var result = new List<ButtonState>();
            var field = typeof(ShellForm).GetField("_toolbarItems", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null) return result;
            var items = field.GetValue(form) as IEnumerable;
            if (items == null) return result;
            foreach (var item in items)
            {
                var buttonProperty = item.GetType().GetProperty("Button");
                var button = buttonProperty != null ? buttonProperty.GetValue(item, null) as Button : null;
                if (button != null)
                {
                    var state = new ButtonState();
                    state.Text = button.Text;
                    state.Visible = button.Visible;
                    state.Enabled = button.Enabled;
                    result.Add(state);
                }
            }
            return result;
        }

        private static ButtonState FindButton(List<ButtonState> states, string text)
        {
            foreach (var state in states)
            {
                if (state.Text == text) return state;
            }
            return new ButtonState();
        }

        private sealed class ButtonState
        {
            public string Text { get; set; }
            public bool Visible { get; set; }
            public bool Enabled { get; set; }
        }
    }
}
