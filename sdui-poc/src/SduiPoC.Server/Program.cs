using System.Text.Json;
using System.Text.RegularExpressions;
using Sdui.Contracts;

namespace SduiPoC.Server;

public sealed class DemoUser
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public HashSet<string> Permissions { get; init; } = new(StringComparer.Ordinal);
}

public static class Program
{
    private static readonly Regex CodePattern = new("^[A-Za-z0-9_-]+$", RegexOptions.Compiled);

    private static readonly Dictionary<string, DemoUser> DemoUsers = BuildDemoUsers();

    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.SerializerOptions.PropertyNameCaseInsensitive = true;
        });

        builder.Services.AddSingleton<ComponentRegistry>();
        builder.Services.AddSingleton<ApiContractCatalog>();
        builder.Services.AddSingleton<UiDefinitionRegistry>();
        builder.Services.AddSingleton<MaterialStore>();

        var app = builder.Build();

        // Fail fast: publish gate kiểm tra các sample seed ngay khi khởi động
        // (component registry + capability + API contract + action handler).
        _ = app.Services.GetRequiredService<UiDefinitionRegistry>();

        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

        // -----------------------------------------------------------------
        // 0. Registry + API contract manifests (designer/client biết
        //    component, prop, hint, capability và operation hợp lệ).
        // -----------------------------------------------------------------
        app.MapGet("/api/ui/registry", (HttpContext ctx, ComponentRegistry components) =>
        {
            if (GetUser(ctx) == null) return Unauthorized();
            return Results.Ok(components.ToManifest());
        });

        app.MapGet("/api/ui/contract", (HttpContext ctx, ApiContractCatalog contract) =>
        {
            if (GetUser(ctx) == null) return Unauthorized();
            return Results.Ok(contract.ToManifest());
        });

        // -----------------------------------------------------------------
        // 1. Page session: version negotiation (runtime/components/capabilities)
        //    + preview draft + effective permissions (no-store).
        // -----------------------------------------------------------------
        app.MapGet("/api/ui/session/{pageId}", (string pageId, HttpContext ctx, UiDefinitionRegistry registry) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();

            var profile = ParseClientProfile(ctx);
            var previewVersion = ctx.Request.Query["preview"].ToString();
            var result = registry.Negotiate(pageId, profile, previewVersion, CanPreview(user));
            if (result.Version == null)
            {
                return Error(result.StatusCode, result.ErrorCode ?? "NO_UI_VERSION", result.ErrorMessage ?? "Không thể chọn phiên bản UI.");
            }

            var version = result.Version;
            var def = version.Definition;
            if (!user.Permissions.Contains(def.RequiredPermission))
                return Error(403, "FORBIDDEN", "Bạn không có quyền truy cập trang này.");

            ctx.Response.Headers.CacheControl = "no-store";
            var session = new PageSessionResponse
            {
                PageId = def.Id,
                Version = version.Version,
                DefinitionEtag = version.ETag,
                DefinitionUrl = "/api/ui/definitions/" + Uri.EscapeDataString(def.Id) + "/versions/" + Uri.EscapeDataString(version.Version),
                EffectivePermissions = user.Permissions.OrderBy(p => p, StringComparer.Ordinal).ToList(),
                UserId = user.Id,
                UserDisplayName = user.DisplayName,
                Channel = result.Channel
            };
            return Results.Ok(session);
        });

        // -----------------------------------------------------------------
        // 2. Immutable, cacheable UI Definition by version (ETag + 304).
        //    Draft chỉ đọc được với quyền ui.preview (admin/designer).
        // -----------------------------------------------------------------
        app.MapGet("/api/ui/definitions/{pageId}/versions/{version}", (
            string pageId, string version, HttpContext ctx, UiDefinitionRegistry registry) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();

            var found = registry.GetVersionForFetch(pageId, version, CanPreview(user));
            if (found == null)
                return Error(404, "NOT_FOUND", "Không tìm thấy phiên bản UI Definition.");
            if (!user.Permissions.Contains(found.Definition.RequiredPermission))
                return Error(403, "FORBIDDEN", "Bạn không có quyền đọc UI Definition này.");

            ctx.Response.Headers.ETag = "\"" + found.ETag + "\"";
            ctx.Response.Headers.CacheControl = found.Status == DefinitionStatus.Published
                ? "private, max-age=31536000, immutable"
                : "no-store";

            if (found.Status == DefinitionStatus.Published)
            {
                var ifNoneMatch = ctx.Request.Headers.IfNoneMatch.ToString();
                if (ifNoneMatch.Split(',').Any(tag => string.Equals(tag.Trim().Trim('"'), found.ETag, StringComparison.Ordinal)))
                {
                    return Results.StatusCode(304);
                }
            }

            return Results.Bytes(found.RawJson, "application/json; charset=utf-8");
        });

        // -----------------------------------------------------------------
        // 3. Query a data grid (server-side paging, validated sort fields).
        //    Definition version là version client đang render (client chưa hỗ
        //    trợ bản mới vẫn có thể gọi bản published cũ).
        // -----------------------------------------------------------------
        app.MapPost("/api/ui/runtime/query/{pageId}/{dataSource}", (
            string pageId, string dataSource, QueryRequest req, HttpContext ctx,
            UiDefinitionRegistry registry, MaterialStore store) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();

            var resolved = registry.ResolveForRuntime(pageId, req.DefinitionVersion, CanPreview(user));
            if (resolved.Version == null) return RuntimeError(resolved);
            var version = resolved.Version;
            var def = version.Definition;

            if (!user.Permissions.Contains(def.RequiredPermission))
                return Error(403, "FORBIDDEN", "Bạn không có quyền đọc dữ liệu.");
            if (def.DataSources == null || !def.DataSources.TryGetValue(dataSource, out var ds) || ds == null || ds.Kind != "query")
                return Error(404, "DATA_SOURCE_NOT_FOUND", "dataSource không hợp lệ.");

            var requestedPage = req.Page > 0 ? req.Page : 1;
            var pageSize = req.PageSize > 0 ? req.PageSize : ds.PageSize;
            pageSize = Math.Clamp(pageSize, 1, Math.Max(1, ds.MaxPageSize));

            var defaultSort = ds.DefaultSort?.FirstOrDefault();
            var sortableFields = registry.GetSortableFields(version, dataSource);
            string sortField;
            if (!string.IsNullOrWhiteSpace(req.SortField))
            {
                sortField = req.SortField;
                if (!sortableFields.Contains(sortField))
                    return Error(400, "INVALID_SORT_FIELD", "Trường sắp xếp không được phép.");
            }
            else if (defaultSort != null && !string.IsNullOrWhiteSpace(defaultSort.Field) && sortableFields.Contains(defaultSort.Field))
            {
                sortField = defaultSort.Field;
            }
            else if (sortableFields.Count > 0)
            {
                // Phòng thủ cho definition cũ: gate đã chặn defaultSort không sortable,
                // nhưng runtime vẫn không trả 400 cho query mặc định.
                sortField = sortableFields.OrderBy(f => f, StringComparer.Ordinal).First();
            }
            else
            {
                return Error(400, "INVALID_SORT_FIELD", "Trường sắp xếp không được phép.");
            }
            var sortDirection = string.IsNullOrWhiteSpace(req.SortDirection)
                ? (defaultSort?.Direction ?? "asc")
                : req.SortDirection;
            if (sortDirection != "asc" && sortDirection != "desc")
                return Error(400, "INVALID_SORT_DIRECTION", "Hướng sắp xếp phải là asc hoặc desc.");

            var page = requestedPage;
            var result = store.Query(requestedPage, pageSize, sortField, sortDirection);
            var totalPages = Math.Max(1, (int)Math.Ceiling(result.TotalCount / (double)pageSize));
            if (requestedPage > totalPages)
            {
                page = totalPages;
                result = store.Query(totalPages, pageSize, sortField, sortDirection);
            }

            return Results.Ok(new QueryResponse
            {
                DefinitionVersion = version.Version,
                Items = result.Items,
                Page = page,
                PageSize = pageSize,
                TotalCount = result.TotalCount,
                TotalPages = totalPages
            });
        });

        // -----------------------------------------------------------------
        // 4. Lookup data source (version-aware qua query ?version=).
        // -----------------------------------------------------------------
        app.MapPost("/api/ui/runtime/lookup/{pageId}/{dataSource}", (
            string pageId, string dataSource, HttpContext ctx, UiDefinitionRegistry registry, MaterialStore store) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();

            var versionText = ctx.Request.Query["version"].ToString();
            UiDefinitionVersion? version;
            if (string.IsNullOrWhiteSpace(versionText))
            {
                var legacy = registry.Negotiate(pageId, ClientProfile.Legacy(), null, false);
                if (legacy.Version == null)
                    return Error(legacy.StatusCode, legacy.ErrorCode ?? "NO_UI_VERSION", legacy.ErrorMessage ?? "Không có phiên bản UI.");
                version = legacy.Version;
            }
            else
            {
                var resolved = registry.ResolveForRuntime(pageId, versionText, CanPreview(user));
                if (resolved.Version == null) return RuntimeError(resolved);
                version = resolved.Version;
            }

            var def = version.Definition;
            if (!user.Permissions.Contains(def.RequiredPermission))
                return Error(403, "FORBIDDEN", "Bạn không có quyền đọc dữ liệu.");
            if (def.DataSources == null || !def.DataSources.TryGetValue(dataSource, out var ds) || ds == null || ds.Kind != "lookup")
                return Error(404, "DATA_SOURCE_NOT_FOUND", "dataSource không hợp lệ.");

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
            UiDefinitionRegistry registry, MaterialStore store) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();

            var resolved = registry.ResolveForRuntime(pageId, req.DefinitionVersion, CanPreview(user));
            if (resolved.Version == null) return RuntimeError(resolved);
            var def = resolved.Version.Definition;

            if (def.Actions == null || !def.Actions.TryGetValue(actionId, out var action) || action == null)
                return Error(404, "ACTION_NOT_FOUND", "Action không tồn tại.");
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

        // -----------------------------------------------------------------
        // 6. Admin/lifecycle API: draft -> preview -> publish -> rollback/revoke.
        //    Yêu cầu permission ui.publish (demo: admin).
        // -----------------------------------------------------------------
        app.MapGet("/api/ui/admin/pages/{pageId}/versions", (string pageId, HttpContext ctx, UiDefinitionRegistry registry) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();
            if (!CanPublish(user)) return Error(403, "FORBIDDEN", "Cần quyền ui.publish.");
            var snapshot = registry.ListVersions(pageId);
            if (snapshot == null) return Error(404, "PAGE_NOT_FOUND", "Không tìm thấy trang.");
            return Results.Ok(snapshot);
        });

        app.MapPost("/api/ui/admin/pages/{pageId}/drafts", async (string pageId, HttpContext ctx, UiDefinitionRegistry registry) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();
            if (!CanPublish(user)) return Error(403, "FORBIDDEN", "Cần quyền ui.publish.");

            using var ms = new MemoryStream();
            const int maxDefinitionBytes = 1024 * 1024;
            var buffer = new byte[8192];
            int read;
            while ((read = await ctx.Request.Body.ReadAsync(buffer, ctx.RequestAborted)) > 0)
            {
                if (ms.Length + read > maxDefinitionBytes)
                    return Error(413, "DEFINITION_TOO_LARGE", "UI Definition vượt quá giới hạn 1 MB.");
                ms.Write(buffer, 0, read);
            }
            var raw = ms.ToArray();
            if (raw.Length == 0) return Error(400, "EMPTY_BODY", "Body phải là JSON UI Definition.");

            UiPageDefinition? def;
            try { def = registry.Deserialize(raw); }
            catch (JsonException ex) { return Error(400, "INVALID_JSON", "Body không phải JSON UI Definition hợp lệ: " + ex.Message); }

            List<ValidationIssue> rawIssues;
            try { rawIssues = RawDefinitionGate.FindDuplicateKeys(raw); }
            catch (JsonException ex) { return Error(400, "INVALID_JSON", "Body không phải JSON hợp lệ: " + ex.Message); }
            if (rawIssues.Count > 0)
            {
                return Results.Json(new
                {
                    error = new
                    {
                        code = "DEFINITION_INVALID",
                        message = "UI Definition vi phạm cấu trúc JSON (property trùng).",
                        issues = rawIssues
                    }
                }, statusCode: 422);
            }

            var notes = ctx.Request.Query["notes"].ToString();
            var result = registry.CreateDraft(pageId, def, raw, notes);
            if (!result.Ok) return MutationError(result);
            return Results.Json(new
            {
                pageId,
                version = result.Version!.Version,
                status = "draft",
                etag = result.Version.ETag,
                issues = Array.Empty<object>()
            }, statusCode: 201);
        });

        app.MapPost("/api/ui/admin/pages/{pageId}/versions/{version}/publish", async (string pageId, string version, HttpContext ctx, UiDefinitionRegistry registry) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();
            if (!CanPublish(user)) return Error(403, "FORBIDDEN", "Cần quyền ui.publish.");

            string? notes = null;
            var body = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                        doc.RootElement.TryGetProperty("notes", out var notesElement) &&
                        notesElement.ValueKind == JsonValueKind.String)
                    {
                        notes = notesElement.GetString();
                    }
                }
                catch (JsonException)
                {
                    return Error(400, "INVALID_JSON", "Body notes không phải JSON hợp lệ.");
                }
            }

            var result = registry.Publish(pageId, version, notes);
            if (!result.Ok) return MutationError(result);
            return Results.Ok(new
            {
                pageId,
                version = result.Version!.Version,
                status = "published",
                active = true,
                etag = result.Version.ETag,
                notes = result.Version.Notes,
                publishedAt = result.Version.PublishedAt
            });
        });

        app.MapPost("/api/ui/admin/pages/{pageId}/rollback", async (string pageId, HttpContext ctx, UiDefinitionRegistry registry) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();
            if (!CanPublish(user)) return Error(403, "FORBIDDEN", "Cần quyền ui.publish.");

            var body = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
            string? targetVersion = null;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("version", out var versionElement) &&
                    versionElement.ValueKind == JsonValueKind.String)
                {
                    targetVersion = versionElement.GetString();
                }
            }
            catch (JsonException)
            {
                return Error(400, "INVALID_JSON", "Body rollback phải là JSON { \"version\": \"x.y.z\" }.");
            }
            if (string.IsNullOrWhiteSpace(targetVersion))
                return Error(400, "VERSION_REQUIRED", "Thiếu version cần rollback.");

            var result = registry.Rollback(pageId, targetVersion);
            if (!result.Ok) return MutationError(result);
            return Results.Ok(new
            {
                pageId,
                activeVersion = result.Version!.Version,
                status = "published",
                etag = result.Version.ETag
            });
        });

        app.MapPost("/api/ui/admin/pages/{pageId}/versions/{version}/revoke", (string pageId, string version, HttpContext ctx, UiDefinitionRegistry registry) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();
            if (!CanPublish(user)) return Error(403, "FORBIDDEN", "Cần quyền ui.publish.");
            var result = registry.Revoke(pageId, version);
            if (!result.Ok) return MutationError(result);
            return Results.Ok(new
            {
                pageId,
                version = result.Version!.Version,
                status = "revoked",
                revokedAt = result.Version.RevokedAt,
                etag = result.Version.ETag
            });
        });

        app.MapDelete("/api/ui/admin/pages/{pageId}/versions/{version}", (string pageId, string version, HttpContext ctx, UiDefinitionRegistry registry) =>
        {
            var user = GetUser(ctx);
            if (user == null) return Unauthorized();
            if (!CanPublish(user)) return Error(403, "FORBIDDEN", "Cần quyền ui.publish.");
            var result = registry.DeleteVersion(pageId, version);
            if (!result.Ok) return MutationError(result);
            return Results.Ok(new { pageId, deletedVersion = version });
        });

        app.Run();
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------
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
                    "material.read", "material.create", "material.edit", "material.delete",
                    "ui.publish", "ui.preview"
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

    private static bool CanPublish(DemoUser user) => user.Permissions.Contains("ui.publish");
    private static bool CanPreview(DemoUser user) => user.Permissions.Contains("ui.preview");

    private static ClientProfile ParseClientProfile(HttpContext ctx)
    {
        var query = ctx.Request.Query;
        var profile = new ClientProfile
        {
            Runtime = query["runtime"].ToString().Trim(),
            RuntimeVersion = query["runtimeVersion"].ToString().Trim()
        };

        var components = query["components"].ToString();
        if (!string.IsNullOrWhiteSpace(components))
        {
            foreach (var part in components.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = part.Trim();
                var at = trimmed.LastIndexOf('@');
                if (at > 0 && at < trimmed.Length - 1)
                {
                    profile.Components[trimmed.Substring(0, at).Trim()] = trimmed.Substring(at + 1).Trim();
                }
            }
        }

        var capabilities = query["capabilities"].ToString();
        if (!string.IsNullOrWhiteSpace(capabilities))
        {
            foreach (var cap in capabilities.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = cap.Trim();
                if (trimmed.Length > 0) profile.Capabilities.Add(trimmed);
            }
        }
        return profile;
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
        return Error(401, "UNAUTHORIZED", "Thiếu hoặc sai X-Demo-User (chỉ dùng cho PoC).");
    }

    private static IResult Error(int statusCode, string code, string message)
    {
        return Results.Json(new { error = new { code, message } }, statusCode: statusCode);
    }

    private static IResult RuntimeError(RuntimeVersionResult result)
    {
        return Error(result.StatusCode, result.ErrorCode ?? "RUNTIME_ERROR", result.ErrorMessage ?? "Không thể xử lý phiên bản UI.");
    }

    private static IResult MutationError(DefinitionMutationResult result)
    {
        if (result.Issues.Count > 0)
        {
            return Results.Json(new
            {
                error = new
                {
                    code = string.IsNullOrEmpty(result.ErrorCode) ? "DEFINITION_INVALID" : result.ErrorCode,
                    message = result.ErrorMessage,
                    issues = result.Issues
                }
            }, statusCode: result.StatusCode);
        }
        return Error(result.StatusCode, string.IsNullOrEmpty(result.ErrorCode) ? "MUTATION_FAILED" : result.ErrorCode, result.ErrorMessage);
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
        else if (code.Length == 0)
        {
            errors.Add(new UiFieldError { Field = "code", Message = "Mã vật tư là bắt buộc." });
        }
        else if (code.Length > 30)
        {
            errors.Add(new UiFieldError { Field = "code", Message = "Mã vật tư tối đa 30 ký tự." });
        }
        else if (!CodePattern.IsMatch(code))
        {
            errors.Add(new UiFieldError { Field = "code", Message = "Mã chỉ gồm chữ, số, dấu gạch dưới hoặc gạch ngang." });
        }
        else if (!string.Equals(code, existing.Code, StringComparison.Ordinal))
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
