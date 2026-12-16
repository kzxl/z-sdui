using System.Text.RegularExpressions;
using Sdui.Contracts;

namespace SduiPoC.Server;

public sealed class DemoUser
{
    public string Id { get; init; }
    public string DisplayName { get; init; }
    public HashSet<string> Permissions { get; init; } = new(StringComparer.Ordinal);
}

public static class Program
{
    private static readonly Regex CodePattern = new("^[A-Za-z0-9_-]+$", RegexOptions.Compiled);

    // Every action in the definition must have a server-side handler. The client
    // can only reference these IDs; it cannot choose a SQL query or an API URL.
    private static readonly HashSet<string> ImplementedActionHandlers = new(StringComparer.Ordinal)
    {
        "material.create",
        "material.edit",
        "material.delete",
        "material.submitCreate",
        "material.submitUpdate"
    };

    private static readonly Dictionary<string, DemoUser> DemoUsers = BuildDemoUsers();

    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
            options.SerializerOptions.PropertyNameCaseInsensitive = true;
        });

        builder.Services.AddSingleton<DefinitionCatalog>();
        builder.Services.AddSingleton<MaterialStore>();

        var app = builder.Build();

        // Startup publish gate: fail fast if the definition and the server
        // implementation have drifted apart.
        var catalog = app.Services.GetRequiredService<DefinitionCatalog>();
        foreach (var actionId in catalog.Definition.Actions.Keys)
        {
            if (!ImplementedActionHandlers.Contains(actionId))
            {
                throw new InvalidOperationException("UI Definition tham chiếu action chưa có handler: " + actionId);
            }
        }

        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

        // -----------------------------------------------------------------
        // 1. Page session: version selection + effective permissions (user-specific, no-store).
        // -----------------------------------------------------------------
        app.MapGet("/api/ui/session/{pageId}", (string pageId, HttpContext ctx, DefinitionCatalog catalog) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();

            var def = catalog.Definition;
            if (!string.Equals(def.Id, pageId, StringComparison.Ordinal))
                return Results.Json(new { error = new { code = "NOT_FOUND", message = "Không tìm thấy trang." } }, statusCode: 404);
            if (!user.Permissions.Contains(def.RequiredPermission))
                return Results.Json(new { error = new { code = "FORBIDDEN", message = "Bạn không có quyền truy cập trang này." } }, statusCode: 403);

            ctx.Response.Headers.CacheControl = "no-store";
            var session = new PageSessionResponse
            {
                PageId = def.Id,
                Version = def.Version,
                DefinitionEtag = catalog.ETag,
                DefinitionUrl = $"/api/ui/definitions/{Uri.EscapeDataString(def.Id)}/versions/{Uri.EscapeDataString(def.Version)}",
                EffectivePermissions = user.Permissions.OrderBy(p => p, StringComparer.Ordinal).ToList(),
                UserId = user.Id,
                UserDisplayName = user.DisplayName
            };
            return Results.Ok(session);
        });

        // -----------------------------------------------------------------
        // 2. Immutable, cacheable UI Definition by version (ETag + 304).
        // -----------------------------------------------------------------
        app.MapGet("/api/ui/definitions/{pageId}/versions/{version}", (
            string pageId, string version, HttpContext ctx, DefinitionCatalog catalog) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();

            var def = catalog.Definition;
            if (!string.Equals(def.Id, pageId, StringComparison.Ordinal) ||
                !string.Equals(def.Version, version, StringComparison.Ordinal))
                return Results.Json(new { error = new { code = "NOT_FOUND", message = "Không tìm thấy phiên bản UI Definition." } }, statusCode: 404);

            ctx.Response.Headers.ETag = "\"" + catalog.ETag + "\"";
            ctx.Response.Headers.CacheControl = "private, max-age=31536000, immutable";

            var ifNoneMatch = ctx.Request.Headers.IfNoneMatch.ToString();
            if (ifNoneMatch.Split(',').Any(tag => string.Equals(tag.Trim().Trim('"'), catalog.ETag, StringComparison.Ordinal)))
            {
                return Results.StatusCode(304);
            }

            return Results.Bytes(catalog.RawJson, "application/json; charset=utf-8");
        });

        // -----------------------------------------------------------------
        // 3. Query a data grid (server-side paging, validated sort fields).
        // -----------------------------------------------------------------
        app.MapPost("/api/ui/runtime/query/{pageId}/{dataSource}", (
            string pageId, string dataSource, QueryRequest req, HttpContext ctx,
            DefinitionCatalog catalog, MaterialStore store) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();

            var def = catalog.Definition;
            if (!string.Equals(def.Id, pageId, StringComparison.Ordinal))
                return Results.Json(new { error = new { code = "NOT_FOUND", message = "Không tìm thấy trang." } }, statusCode: 404);
            if (!user.Permissions.Contains(def.RequiredPermission))
                return Results.Json(new { error = new { code = "FORBIDDEN", message = "Bạn không có quyền đọc dữ liệu." } }, statusCode: 403);
            if (!string.Equals(req.DefinitionVersion, def.Version, StringComparison.Ordinal))
                return VersionConflict();
            if (!def.DataSources.TryGetValue(dataSource, out var ds) || ds.Kind != "query")
                return Results.Json(new { error = new { code = "DATA_SOURCE_NOT_FOUND", message = "dataSource không hợp lệ." } }, statusCode: 404);

            var page = req.Page > 0 ? req.Page : 1;
            var pageSize = req.PageSize > 0 ? req.PageSize : ds.PageSize;
            pageSize = Math.Clamp(pageSize, 1, Math.Max(1, ds.MaxPageSize));

            var sortField = string.IsNullOrWhiteSpace(req.SortField)
                ? (ds.DefaultSort?.FirstOrDefault()?.Field ?? "code")
                : req.SortField;
            var sortDirection = string.IsNullOrWhiteSpace(req.SortDirection)
                ? (ds.DefaultSort?.FirstOrDefault()?.Direction ?? "asc")
                : req.SortDirection;
            if (!catalog.GetSortableFields(dataSource).Contains(sortField))
                return Results.Json(new { error = new { code = "INVALID_SORT_FIELD", message = "Trường sắp xếp không được phép." } }, statusCode: 400);
            if (sortDirection != "asc" && sortDirection != "desc")
                return Results.Json(new { error = new { code = "INVALID_SORT_DIRECTION", message = "Hướng sắp xếp phải là asc hoặc desc." } }, statusCode: 400);

            // Fetch once; if the requested page is beyond the end (e.g. after a
            // delete on the last page), clamp to the last page and fetch again.
            var requestedPage = req.Page > 0 ? req.Page : 1;
            page = requestedPage;
            var result = store.Query(requestedPage, pageSize, sortField, sortDirection);
            var totalPages = Math.Max(1, (int)Math.Ceiling(result.TotalCount / (double)pageSize));
            if (requestedPage > totalPages)
            {
                page = totalPages;
                result = store.Query(totalPages, pageSize, sortField, sortDirection);
            }

            return Results.Ok(new QueryResponse
            {
                DefinitionVersion = def.Version,
                Items = result.Items,
                Page = page,
                PageSize = pageSize,
                TotalCount = result.TotalCount,
                TotalPages = totalPages
            });
        });

        // -----------------------------------------------------------------
        // 4. Lookup data source.
        // -----------------------------------------------------------------
        app.MapPost("/api/ui/runtime/lookup/{pageId}/{dataSource}", (
            string pageId, string dataSource, HttpContext ctx, DefinitionCatalog catalog, MaterialStore store) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();

            var def = catalog.Definition;
            if (!string.Equals(def.Id, pageId, StringComparison.Ordinal))
                return Results.Json(new { error = new { code = "NOT_FOUND", message = "Không tìm thấy trang." } }, statusCode: 404);
            if (!user.Permissions.Contains(def.RequiredPermission))
                return Results.Json(new { error = new { code = "FORBIDDEN", message = "Bạn không có quyền đọc dữ liệu." } }, statusCode: 403);
            if (!def.DataSources.TryGetValue(dataSource, out var ds) || ds.Kind != "lookup")
                return Results.Json(new { error = new { code = "DATA_SOURCE_NOT_FOUND", message = "dataSource không hợp lệ." } }, statusCode: 404);

            return Results.Ok(new LookupResponse
            {
                DataSource = dataSource,
                Items = store.GetUoms().Select(u => new LookupItem { Id = u.Id, Name = u.Name }).ToList()
            });
        });

        // -----------------------------------------------------------------
        // 5. Invoke an action. API mapping and authorization live here, not in the client.
        // -----------------------------------------------------------------
        app.MapPost("/api/ui/runtime/actions/{pageId}/{actionId}", (
            string pageId, string actionId, ActionRequest req, HttpContext ctx,
            DefinitionCatalog catalog, MaterialStore store) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();

            var def = catalog.Definition;
            if (!string.Equals(def.Id, pageId, StringComparison.Ordinal))
                return Results.Json(new { error = new { code = "NOT_FOUND", message = "Không tìm thấy trang." } }, statusCode: 404);
            if (!def.Actions.TryGetValue(actionId, out var action))
                return Results.Json(new { error = new { code = "ACTION_NOT_FOUND", message = "Action không tồn tại." } }, statusCode: 404);
            if (!string.Equals(req.DefinitionVersion, def.Version, StringComparison.Ordinal))
                return VersionConflict();
            if (!user.Permissions.Contains(action.Permission))
                return Fail(403, "FORBIDDEN", "Bạn không có quyền thực hiện thao tác này.");

            switch (actionId)
            {
                case "material.create":
                    return OkAction(
                        new Dictionary<string, string>
                        {
                            ["code"] = string.Empty,
                            ["name"] = string.Empty,
                            ["uomId"] = string.Empty,
                            ["status"] = "Active"
                        },
                        rowVersion: string.Empty,
                        refresh: null,
                        message: null,
                        user: user);

                case "material.edit":
                {
                    if (string.IsNullOrWhiteSpace(req.RecordId))
                        return Fail(400, "VALIDATION_ERROR", "Thiếu recordId.");
                    var existing = store.GetById(req.RecordId);
                    if (existing == null) return NotFoundRecord();
                    return OkAction(store.ToRow(existing), existing.RowVersion, null, null, user);
                }

                case "material.delete":
                {
                    if (string.IsNullOrWhiteSpace(req.RecordId) || string.IsNullOrWhiteSpace(req.RowVersion))
                        return Fail(400, "VALIDATION_ERROR", "Thiếu recordId hoặc rowVersion.");
                    var deleted = store.Delete(req.RecordId, req.RowVersion, out var writeError);
                    if (!deleted) return WriteFailure(writeError);
                    return OkAction(null, null, action.OnSuccess?.Refresh, "Đã xóa vật tư.", user);
                }

                case "material.submitCreate":
                {
                    if (!ValidateMaterialInput(req.Payload, store, null, out var errors, out var code, out var name, out var uomId, out var status))
                        return ValidationFailure(errors);
                    var created = store.Create(code, name, uomId, status);
                    if (created == null)
                    {
                        return Fail(409, "DUPLICATE_CODE", "Mã vật tư đã tồn tại.", new List<UiFieldError>
                        {
                            new UiFieldError { Field = "code", Message = "Mã vật tư đã tồn tại." }
                        });
                    }
                    return OkAction(store.ToRow(created), created.RowVersion, action.OnSuccess?.Refresh, "Đã thêm vật tư.", user);
                }

                case "material.submitUpdate":
                {
                    if (string.IsNullOrWhiteSpace(req.RecordId) || string.IsNullOrWhiteSpace(req.RowVersion))
                        return Fail(400, "VALIDATION_ERROR", "Thiếu recordId hoặc rowVersion.");
                    var existing = store.GetById(req.RecordId);
                    if (existing == null) return NotFoundRecord();
                    if (!string.Equals(existing.RowVersion, req.RowVersion, StringComparison.Ordinal))
                    {
                        return Fail(409, "CONCURRENCY_CONFLICT", "Dữ liệu đã được người khác cập nhật. Vui lòng tải lại danh sách.");
                    }
                    if (!ValidateMaterialInput(req.Payload, store, existing, out var errors, out var code, out var name, out var uomId, out var status))
                        return ValidationFailure(errors);

                    var updated = store.Update(req.RecordId, req.RowVersion, name, uomId, status, out var writeError);
                    if (updated == null) return WriteFailure(writeError);
                    return OkAction(store.ToRow(updated), updated.RowVersion, action.OnSuccess?.Refresh, "Đã cập nhật vật tư.", user);
                }

                default:
                    return Fail(404, "ACTION_NOT_FOUND", "Action chưa được cài đặt.");
            }
        });

        app.Run();
    }

    private static Dictionary<string, DemoUser> BuildDemoUsers()
    {
        return new Dictionary<string, DemoUser>(StringComparer.OrdinalIgnoreCase)
        {
            ["admin"] = new DemoUser
            {
                Id = "admin",
                DisplayName = "Quản trị viên (toàn quyền)",
                Permissions = new HashSet<string>(StringComparer.Ordinal)
                {
                    "material.read", "material.create", "material.edit", "material.delete"
                }
            },
            ["editor"] = new DemoUser
            {
                Id = "editor",
                DisplayName = "Nhân viên nhập liệu (không được xóa)",
                Permissions = new HashSet<string>(StringComparer.Ordinal)
                {
                    "material.read", "material.create", "material.edit"
                }
            },
            ["viewer"] = new DemoUser
            {
                Id = "viewer",
                DisplayName = "Người xem (chỉ đọc)",
                Permissions = new HashSet<string>(StringComparer.Ordinal)
                {
                    "material.read"
                }
            }
        };
    }

    // Demo authentication only: the header is a stand-in for an OAuth 2.0 / OIDC token.
    private static DemoUser? GetUser(HttpContext ctx)
    {
        var header = ctx.Request.Headers["X-Demo-User"].ToString();
        if (string.IsNullOrWhiteSpace(header)) return null;
        return DemoUsers.TryGetValue(header.Trim(), out var user) ? user : null;
    }

    private static IResult Unauthorized()
    {
        return Results.Json(new { error = new { code = "UNAUTHORIZED", message = "Thiếu hoặc sai X-Demo-User (chỉ dùng cho PoC)." } }, statusCode: 401);
    }

    private static IResult VersionConflict()
    {
        return Results.Json(new { error = new { code = "UI_VERSION_CONFLICT", message = "Phiên bản UI Definition đã thay đổi. Vui lòng tải lại trang." } }, statusCode: 409);
    }

    private static IResult NotFoundRecord()
    {
        return Fail(404, "NOT_FOUND", "Không tìm thấy bản ghi.");
    }

    private static IResult WriteFailure(WriteError error)
    {
        if (error.NotFound) return NotFoundRecord();
        if (error.Conflict)
        {
            return Fail(409, "CONCURRENCY_CONFLICT", "Dữ liệu đã được người khác cập nhật. Vui lòng tải lại danh sách.");
        }
        return Fail(500, "INTERNAL_ERROR", "Không thể lưu dữ liệu.");
    }

    private static IResult ValidationFailure(List<UiFieldError> errors)
    {
        return Fail(422, "VALIDATION_ERROR", "Dữ liệu không hợp lệ.", errors);
    }

    private static IResult Fail(int statusCode, string code, string message, List<UiFieldError>? fieldErrors = null)
    {
        return Results.Json(new ActionResponse
        {
            Ok = false,
            Error = new UiActionError { Code = code, Message = message, FieldErrors = fieldErrors ?? new List<UiFieldError>() }
        }, statusCode: statusCode);
    }

    private static IResult OkAction(
        Dictionary<string, string>? record,
        string? rowVersion,
        List<string>? refresh,
        string? message,
        DemoUser user)
    {
        return Results.Ok(new ActionResponse
        {
            Ok = true,
            Record = record,
            RowVersion = rowVersion,
            Refresh = refresh ?? new List<string>(),
            Message = message,
            EffectivePermissions = user.Permissions.OrderBy(p => p, StringComparer.Ordinal).ToList()
        });
    }

    private static bool ValidateMaterialInput(
        Dictionary<string, string>? payload,
        MaterialStore store,
        Material? existing,
        out List<UiFieldError> errors,
        out string code,
        out string name,
        out string uomId,
        out string status)
    {
        errors = new List<UiFieldError>();
        code = GetValue(payload, "code").Trim();
        name = GetValue(payload, "name").Trim();
        uomId = GetValue(payload, "uomId").Trim();
        status = GetValue(payload, "status").Trim();

        if (existing == null)
        {
            if (code.Length == 0)
                errors.Add(new UiFieldError { Field = "code", Message = "Mã vật tư là bắt buộc." });
            else if (code.Length > 30)
                errors.Add(new UiFieldError { Field = "code", Message = "Mã vật tư tối đa 30 ký tự." });
            else if (!CodePattern.IsMatch(code))
                errors.Add(new UiFieldError { Field = "code", Message = "Mã chỉ gồm chữ, số, dấu gạch dưới hoặc gạch ngang." });
        }
        else if (code.Length > 0 && !string.Equals(code, existing.Code, StringComparison.Ordinal))
        {
            errors.Add(new UiFieldError { Field = "code", Message = "Không được đổi mã vật tư." });
        }

        if (name.Length == 0)
            errors.Add(new UiFieldError { Field = "name", Message = "Tên vật tư là bắt buộc." });
        else if (name.Length > 200)
            errors.Add(new UiFieldError { Field = "name", Message = "Tên vật tư tối đa 200 ký tự." });

        if (uomId.Length == 0)
            errors.Add(new UiFieldError { Field = "uomId", Message = "Đơn vị tính là bắt buộc." });
        else if (!store.UomExists(uomId))
            errors.Add(new UiFieldError { Field = "uomId", Message = "Đơn vị tính không hợp lệ." });

        if (status != "Active" && status != "Inactive")
            errors.Add(new UiFieldError { Field = "status", Message = "Trạng thái không hợp lệ." });

        return errors.Count == 0;
    }

    private static string GetValue(Dictionary<string, string>? payload, string key)
    {
        if (payload != null && payload.TryGetValue(key, out var value) && value != null) return value;
        return string.Empty;
    }
}
