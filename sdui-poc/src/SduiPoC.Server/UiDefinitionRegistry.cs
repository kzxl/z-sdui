using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sdui.Contracts;

namespace SduiPoC.Server;

public enum DefinitionStatus
{
    Draft,
    Published,
    Revoked
}

public sealed class UiDefinitionVersion
{
    public string PageId { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public DefinitionStatus Status { get; set; }
    public string Notes { get; set; } = string.Empty;
    public DateTime? PublishedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public byte[] RawJson { get; init; } = Array.Empty<byte>();
    public UiPageDefinition Definition { get; init; } = new();
    public string ETag { get; init; } = string.Empty;
}

public sealed class ClientProfile
{
    public string Runtime { get; set; } = string.Empty;
    public string RuntimeVersion { get; set; } = string.Empty;
    public Dictionary<string, string> Components { get; set; } = new(StringComparer.Ordinal);
    public HashSet<string> Capabilities { get; set; } = new(StringComparer.Ordinal);

    public bool IsLegacy => string.IsNullOrWhiteSpace(Runtime);

    public static ClientProfile Legacy()
    {
        return new ClientProfile();
    }
}

public sealed class NegotiationResult
{
    public UiDefinitionVersion? Version { get; set; }
    public string Channel { get; set; } = "stable";
    public int StatusCode { get; set; } = 200;
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
}

public sealed class RuntimeVersionResult
{
    public UiDefinitionVersion? Version { get; set; }
    public int StatusCode { get; set; } = 200;
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
}

public sealed class DefinitionMutationResult
{
    public bool Ok { get; set; }
    public int StatusCode { get; set; } = 200;
    public string ErrorCode { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public List<ValidationIssue> Issues { get; set; } = new();
    public UiDefinitionVersion? Version { get; set; }
}

public sealed class UiVersionSnapshot
{
    public string Version { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool Active { get; set; }
    public string Etag { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public DateTime? PublishedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public List<string> RequiredCapabilities { get; set; } = new();
}

public sealed class PageVersionsSnapshot
{
    public string PageId { get; set; } = string.Empty;
    public string? ActiveVersion { get; set; }
    public List<UiVersionSnapshot> Versions { get; set; } = new();
}

/// <summary>
/// Kho version bất biến của UI Definition kèm con trỏ active (stable channel),
/// draft cho preview, publish/rollback và capability negotiation theo client.
/// </summary>
public sealed class UiDefinitionRegistry
{
    private sealed class PageState
    {
        public Dictionary<string, UiDefinitionVersion> Versions { get; } = new(StringComparer.Ordinal);
        public string? ActiveVersion { get; set; }
    }

    private readonly ComponentRegistry _components;
    private readonly ApiContractCatalog _contract;
    private readonly Dictionary<string, PageState> _pages = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // Gate phải từ chối property lạ thay vì âm thầm bỏ qua rồi lưu rawJson
        // chứa dữ liệu ngoài allowlist.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public ComponentRegistry Components => _components;
    public ApiContractCatalog Contract => _contract;

    public UiDefinitionRegistry(ComponentRegistry components, ApiContractCatalog contract)
    {
        _components = components;
        _contract = contract;

        var sampleDir = Path.Combine(AppContext.BaseDirectory, "samples");
        Seed(Path.Combine(sampleDir, "material-list.page.json"), DefinitionStatus.Published, true,
            "Bản phát hành ổn định đầu tiên (baseline).");
        Seed(Path.Combine(sampleDir, "material-list-1.1.0.page.json"), DefinitionStatus.Draft, false,
            "Bản nháp 1.1.0: thêm stripedRows/dense (semantic props) và rendererHints theo namespace.");
    }

    public UiPageDefinition Deserialize(byte[] rawJson)
    {
        return JsonSerializer.Deserialize<UiPageDefinition>(rawJson, _jsonOptions)
            ?? throw new InvalidOperationException("UI Definition không hợp lệ (null).");
    }

    private void Seed(string path, DefinitionStatus status, bool active, string notes)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Không tìm thấy UI Definition mẫu.", path);
        }
        var raw = File.ReadAllBytes(path);
        UiPageDefinition def;
        try
        {
            def = Deserialize(raw);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("UI Definition mẫu không phải JSON hợp lệ: " + path, ex);
        }

        var issues = DefinitionValidator.Validate(def, _components, _contract);
        if (issues.Count > 0)
        {
            throw new InvalidOperationException(
                "Publish gate từ chối UI Definition mẫu " + Path.GetFileName(path) + ":\n" +
                string.Join("\n", issues.Select(i => "  - " + i)));
        }

        var version = BuildVersion(def, raw, status, notes, status == DefinitionStatus.Published ? DateTime.UtcNow : null);
        var page = GetOrCreatePage(def.Id);
        page.Versions[version.Version] = version;
        if (active) page.ActiveVersion = version.Version;
    }

    private static UiDefinitionVersion BuildVersion(UiPageDefinition def, byte[] raw, DefinitionStatus status, string notes, DateTime? publishedAt)
    {
        var hash = SHA256.HashData(raw);
        return new UiDefinitionVersion
        {
            PageId = def.Id,
            Version = def.Version,
            Status = status,
            Notes = notes ?? string.Empty,
            PublishedAt = publishedAt,
            RawJson = raw,
            Definition = def,
            ETag = "sha256-" + Convert.ToHexString(hash).ToLowerInvariant()
        };
    }

    private PageState GetOrCreatePage(string pageId)
    {
        if (!_pages.TryGetValue(pageId, out var page))
        {
            page = new PageState();
            _pages[pageId] = page;
        }
        return page;
    }

    // -----------------------------------------------------------------
    // Đọc version
    // -----------------------------------------------------------------
    public UiDefinitionVersion? GetVersionForFetch(string pageId, string version, bool canPreviewDraft)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(pageId, out var page)) return null;
            if (!page.Versions.TryGetValue(version, out var found)) return null;
            if (found.Status == DefinitionStatus.Draft && !canPreviewDraft) return null;
            // Version đã thu hồi không còn phục vụ cho bất kỳ client nào (kể cả cache cũ).
            if (found.Status == DefinitionStatus.Revoked) return null;
            return found;
        }
    }

    public RuntimeVersionResult ResolveForRuntime(string pageId, string definitionVersion, bool canPreviewDraft)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(pageId, out var page))
            {
                return new RuntimeVersionResult { StatusCode = 404, ErrorCode = "PAGE_NOT_FOUND", ErrorMessage = "Không tìm thấy trang." };
            }
            if (!page.Versions.TryGetValue(definitionVersion ?? string.Empty, out var found))
            {
                return new RuntimeVersionResult { StatusCode = 409, ErrorCode = "UI_VERSION_CONFLICT", ErrorMessage = "Phiên bản UI Definition không tồn tại. Vui lòng tải lại trang." };
            }
            if (found.Status == DefinitionStatus.Revoked)
            {
                return new RuntimeVersionResult { StatusCode = 409, ErrorCode = "UI_VERSION_REVOKED", ErrorMessage = "Phiên bản UI Definition đã bị thu hồi. Vui lòng tải lại trang." };
            }
            if (found.Status == DefinitionStatus.Draft && !canPreviewDraft)
            {
                return new RuntimeVersionResult { StatusCode = 409, ErrorCode = "UI_VERSION_CONFLICT", ErrorMessage = "Phiên bản UI Definition chưa được publish. Vui lòng tải lại trang." };
            }
            return new RuntimeVersionResult { Version = found };
        }
    }

    public NegotiationResult Negotiate(string pageId, ClientProfile profile, string? previewVersion, bool canPreviewDraft)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(pageId, out var page))
            {
                return new NegotiationResult { StatusCode = 404, ErrorCode = "PAGE_NOT_FOUND", ErrorMessage = "Không tìm thấy trang." };
            }

            if (!string.IsNullOrWhiteSpace(previewVersion))
            {
                if (!canPreviewDraft)
                {
                    return new NegotiationResult { StatusCode = 403, ErrorCode = "PREVIEW_FORBIDDEN", ErrorMessage = "Bạn không có quyền xem trước bản nháp UI." };
                }
                if (!page.Versions.TryGetValue(previewVersion, out var preview))
                {
                    return new NegotiationResult { StatusCode = 404, ErrorCode = "VERSION_NOT_FOUND", ErrorMessage = "Không tìm thấy phiên bản xem trước." };
                }
                if (preview.Status == DefinitionStatus.Revoked)
                {
                    return new NegotiationResult { StatusCode = 404, ErrorCode = "VERSION_NOT_FOUND", ErrorMessage = "Phiên bản xem trước đã bị thu hồi." };
                }
                return new NegotiationResult { Version = preview, Channel = "preview" };
            }

            UiDefinitionVersion? active = null;
            if (!string.IsNullOrEmpty(page.ActiveVersion) && page.Versions.TryGetValue(page.ActiveVersion, out var activeFound))
            {
                active = activeFound;
            }

            // Client cũ không khai báo runtime/capability: trả về bản active như trước.
            if (profile.IsLegacy)
            {
                if (active == null)
                    return new NegotiationResult { StatusCode = 404, ErrorCode = "NO_PUBLISHED_VERSION", ErrorMessage = "Trang chưa có phiên bản published." };
                return new NegotiationResult { Version = active, Channel = "stable" };
            }

            if (active != null && active.Status == DefinitionStatus.Published && IsCompatible(active.Definition, profile))
            {
                return new NegotiationResult { Version = active, Channel = "stable" };
            }

            // Active không tương thích với client này (hoặc chưa có active): chọn bản
            // published mới nhất còn tương thích. Nhờ vậy client cũ giữ được UI cũ
            // trong khi client mới nhận bản mới, không rơi vào vòng lặp 409.
            UiDefinitionVersion? fallback = null;
            foreach (var candidate in page.Versions.Values
                .Where(v => v.Status == DefinitionStatus.Published && IsCompatible(v.Definition, profile))
                .OrderByDescending(v => SemVer.ParseOrZero(v.Version)))
            {
                fallback = candidate;
                break;
            }
            if (fallback != null)
            {
                return new NegotiationResult { Version = fallback, Channel = "stable" };
            }

            return new NegotiationResult
            {
                StatusCode = 409,
                ErrorCode = "NO_COMPATIBLE_UI_VERSION",
                ErrorMessage = "Không có phiên bản UI tương thích với runtime/component/capability của client."
            };
        }
    }

    private static bool IsCompatible(UiPageDefinition def, ClientProfile profile)
    {
        var compat = def.Compatibility;
        if (compat == null) return false;

        if (compat.MinRuntime == null || !compat.MinRuntime.TryGetValue(profile.Runtime, out var minRuntimeText))
            return false;
        if (!SemVer.TryParse(minRuntimeText, out var minRuntime)) return false;
        if (!SemVer.TryParse(profile.RuntimeVersion, out var runtimeVersion)) return false;
        if (runtimeVersion < minRuntime) return false;

        foreach (var req in compat.RequiredComponents ?? new List<UiComponentRequirement>())
        {
            if (req == null || string.IsNullOrWhiteSpace(req.Name)) return false;
            if (!profile.Components.TryGetValue(req.Name, out var clientText)) return false;
            if (!SemVer.TryParse(req.MinVersion, out var required) || !SemVer.TryParse(clientText, out var clientVersion)) return false;
            if (clientVersion < required) return false;
        }

        foreach (var capability in compat.RequiredCapabilities ?? new List<string>())
        {
            if (string.IsNullOrWhiteSpace(capability) || !profile.Capabilities.Contains(capability)) return false;
        }
        return true;
    }

    // -----------------------------------------------------------------
    // Lifecycle: draft -> publish -> active -> rollback/revoke
    // -----------------------------------------------------------------
    public DefinitionMutationResult CreateDraft(string pageId, UiPageDefinition? def, byte[] rawJson, string? notes)
    {
        if (def == null)
        {
            return Invalid("UI Definition là null.");
        }
        if (!string.Equals(def.Id, pageId, StringComparison.Ordinal))
        {
            return Invalid("id trong definition ('" + (def.Id ?? "null") + "') không khớp pageId trên URL ('" + pageId + "').",
                new ValidationIssue { Code = "PAGE_ID_MISMATCH", Path = "$.id", Message = "id phải bằng " + pageId });
        }

        var issues = DefinitionValidator.Validate(def, _components, _contract);
        if (issues.Count > 0)
        {
            return Invalid("Publish gate từ chối UI Definition (" + issues.Count + " lỗi).", issues.ToArray());
        }

        lock (_gate)
        {
            if (!_pages.TryGetValue(pageId, out var page))
            {
                return Fail(404, "PAGE_NOT_FOUND", "Trang chưa tồn tại trong registry.");
            }
            if (page.Versions.ContainsKey(def.Version))
            {
                return Fail(409, "VERSION_EXISTS", "Phiên bản " + def.Version + " đã tồn tại (version bất biến).");
            }
            var version = BuildVersion(def, rawJson, DefinitionStatus.Draft, notes ?? string.Empty, null);
            page.Versions[version.Version] = version;
            return new DefinitionMutationResult { Ok = true, StatusCode = 201, Version = version };
        }
    }

    public DefinitionMutationResult Publish(string pageId, string version, string? notes)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(pageId, out var page))
                return Fail(404, "PAGE_NOT_FOUND", "Không tìm thấy trang.");
            if (!page.Versions.TryGetValue(version, out var found))
                return Fail(404, "VERSION_NOT_FOUND", "Không tìm thấy phiên bản.");
            if (found.Status != DefinitionStatus.Draft)
                return Fail(409, "VERSION_NOT_DRAFT", "Chỉ bản nháp mới publish được.");

            var issues = DefinitionValidator.Validate(found.Definition, _components, _contract);
            if (issues.Count > 0)
            {
                return new DefinitionMutationResult
                {
                    Ok = false,
                    StatusCode = 422,
                    ErrorCode = "DEFINITION_INVALID",
                    ErrorMessage = "Publish gate từ chối UI Definition.",
                    Issues = issues,
                    Version = found
                };
            }

            found.Status = DefinitionStatus.Published;
            found.PublishedAt = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(notes)) found.Notes = notes!;
            page.ActiveVersion = found.Version;
            return new DefinitionMutationResult { Ok = true, StatusCode = 200, Version = found };
        }
    }

    public DefinitionMutationResult Rollback(string pageId, string version)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(pageId, out var page))
                return Fail(404, "PAGE_NOT_FOUND", "Không tìm thấy trang.");
            if (!page.Versions.TryGetValue(version, out var found))
                return Fail(404, "VERSION_NOT_FOUND", "Không tìm thấy phiên bản.");
            if (found.Status != DefinitionStatus.Published)
                return Fail(422, "VERSION_NOT_PUBLISHED", "Chỉ rollback về phiên bản đã publish.");
            page.ActiveVersion = found.Version;
            return new DefinitionMutationResult { Ok = true, StatusCode = 200, Version = found };
        }
    }

    public DefinitionMutationResult Revoke(string pageId, string version)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(pageId, out var page))
                return Fail(404, "PAGE_NOT_FOUND", "Không tìm thấy trang.");
            if (!page.Versions.TryGetValue(version, out var found))
                return Fail(404, "VERSION_NOT_FOUND", "Không tìm thấy phiên bản.");
            if (found.Status != DefinitionStatus.Published)
                return Fail(409, "VERSION_NOT_PUBLISHED", "Chỉ thu hồi được phiên bản đã publish và chưa thu hồi.");
            if (string.Equals(page.ActiveVersion, version, StringComparison.Ordinal))
                return Fail(409, "VERSION_ACTIVE", "Không thể thu hồi phiên bản đang active; hãy rollback trước.");
            found.Status = DefinitionStatus.Revoked;
            found.RevokedAt = DateTime.UtcNow;
            return new DefinitionMutationResult { Ok = true, StatusCode = 200, Version = found };
        }
    }

    public DefinitionMutationResult DeleteVersion(string pageId, string version)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(pageId, out var page))
                return Fail(404, "PAGE_NOT_FOUND", "Không tìm thấy trang.");
            if (!page.Versions.TryGetValue(version, out var found))
                return Fail(404, "VERSION_NOT_FOUND", "Không tìm thấy phiên bản.");
            // Published/Revoked là bất biến (client có thể cache 1 năm); chỉ bản nháp mới xóa được.
            // Muốn vô hiệu hóa bản đã publish thì dùng revoke (sau khi rollback nếu đang active).
            if (found.Status != DefinitionStatus.Draft)
                return Fail(409, "VERSION_IMMUTABLE",
                    "Chỉ xóa được bản nháp; phiên bản đã publish hoặc thu hồi được giữ bất biến (dùng revoke để thu hồi).");
            if (page.Versions.Count <= 1)
                return Fail(409, "VERSION_LAST", "Không thể xóa phiên bản cuối cùng của trang.");
            page.Versions.Remove(version);
            return new DefinitionMutationResult { Ok = true, StatusCode = 200, Version = found };
        }
    }

    public DefinitionMutationResult GetMutationSnapshot(string pageId, string version)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(pageId, out var page))
                return Fail(404, "PAGE_NOT_FOUND", "Không tìm thấy trang.");
            if (!page.Versions.TryGetValue(version, out var found))
                return Fail(404, "VERSION_NOT_FOUND", "Không tìm thấy phiên bản.");
            return new DefinitionMutationResult { Ok = true, StatusCode = 200, Version = found };
        }
    }

    public PageVersionsSnapshot? ListVersions(string pageId)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(pageId, out var page)) return null;
            return new PageVersionsSnapshot
            {
                PageId = pageId,
                ActiveVersion = page.ActiveVersion,
                Versions = page.Versions.Values
                    .OrderByDescending(v => SemVer.ParseOrZero(v.Version))
                    .Select(v => new UiVersionSnapshot
                    {
                        Version = v.Version,
                        Status = v.Status switch
                        {
                            DefinitionStatus.Draft => "draft",
                            DefinitionStatus.Published => "published",
                            _ => "revoked"
                        },
                        Active = string.Equals(page.ActiveVersion, v.Version, StringComparison.Ordinal),
                        Etag = v.ETag,
                        Notes = v.Notes,
                        PublishedAt = v.PublishedAt,
                        RevokedAt = v.RevokedAt,
                        RequiredCapabilities = v.Definition.Compatibility?.RequiredCapabilities ?? new List<string>()
                    }).ToList()
            };
        }
    }

    public bool PageExists(string pageId)
    {
        lock (_gate) return _pages.ContainsKey(pageId);
    }

    public bool IsPublishedVersion(string pageId, string version)
    {
        lock (_gate)
        {
            return _pages.TryGetValue(pageId, out var page) &&
                   page.Versions.TryGetValue(version, out var found) &&
                   found.Status == DefinitionStatus.Published;
        }
    }

    public IReadOnlyCollection<string> GetSortableFields(UiDefinitionVersion version, string dataSourceId)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        CollectSortable(version.Definition.Layout, dataSourceId, result);
        return result;
    }

    private static void CollectSortable(UiNode? node, string dataSourceId, HashSet<string> result)
    {
        if (node == null) return;
        if (node.Type == "dataGrid" && string.Equals(node.DataSource, dataSourceId, StringComparison.Ordinal) && node.Columns != null)
        {
            foreach (var col in node.Columns)
            {
                if (col != null && col.Sortable && !string.IsNullOrWhiteSpace(col.Field)) result.Add(col.Field);
            }
        }
        if (node.Children != null)
        {
            foreach (var child in node.Children) CollectSortable(child, dataSourceId, result);
        }
    }

    private static DefinitionMutationResult Fail(int statusCode, string code, string message)
    {
        return new DefinitionMutationResult
        {
            Ok = false,
            StatusCode = statusCode,
            ErrorCode = code,
            ErrorMessage = message
        };
    }

    private static DefinitionMutationResult Invalid(string message, params ValidationIssue[] issues)
    {
        return new DefinitionMutationResult
        {
            Ok = false,
            StatusCode = 422,
            ErrorCode = "DEFINITION_INVALID",
            ErrorMessage = message,
            Issues = issues.ToList()
        };
    }
}
