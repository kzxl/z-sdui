namespace SduiPoC.Server;

/// <summary>
/// Descriptor của một component đã đăng ký. Thêm component mới hoặc nâng cấp
/// hành vi/props nghĩa là thêm/cập nhật descriptor và mapping ở renderer,
/// không sửa đặc tả chung và không gắn schema vào control của một hãng cụ thể.
/// </summary>
public sealed class ComponentDescriptor
{
    public string Name { get; init; } = string.Empty;
    public string Version { get; init; } = "1.0.0";
    public bool FormComponent { get; init; }
    public string[] AllowedProps { get; init; } = Array.Empty<string>();
    // namespace -> hint key -> kiểu giá trị ("bool", "int", "string")
    public Dictionary<string, Dictionary<string, string>> RendererHints { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Component/capability registry của server: nguồn sự thật cho publish gate,
/// session negotiation và endpoint /api/ui/registry (để form designer/client
/// biết component nào, prop nào, hint nào là hợp lệ).
/// </summary>
public sealed class ComponentRegistry
{
    public static readonly HashSet<string> SupportedSchemaVersions = new(StringComparer.Ordinal) { "1.0", "1.1" };

    public static readonly HashSet<string> AllowedValidatorRules = new(StringComparer.Ordinal)
    {
        "required", "maxLength", "pattern"
    };

    public static readonly HashSet<string> AllowedActionTypes = new(StringComparer.Ordinal)
    {
        "openForm", "command"
    };

    // Runtime mới (ví dụ wpf) chỉ cần đăng ký ở đây + khai báo trong definition.
    public static readonly HashSet<string> KnownRuntimes = new(StringComparer.Ordinal)
    {
        "web", "winforms"
    };

    // Capability là hợp đồng giữa UI Definition và khả năng renderer.
    public static readonly HashSet<string> KnownCapabilities = new(StringComparer.Ordinal)
    {
        "grid.paging", "grid.sort", "grid.rowStyling", "grid.grouping",
        "form.validation", "form.lookup"
    };

    private readonly Dictionary<string, ComponentDescriptor> _components;

    public ComponentRegistry()
    {
        var descriptors = new[]
        {
            new ComponentDescriptor
            {
                Name = "page",
                Version = "1.0.0",
                AllowedProps = new[] { "title", "children" }
            },
            new ComponentDescriptor
            {
                Name = "toolbar",
                Version = "1.0.0",
                AllowedProps = new[] { "children" }
            },
            new ComponentDescriptor
            {
                Name = "button",
                Version = "1.0.0",
                AllowedProps = new[] { "label", "icon", "style", "action", "requiresSelection", "visibleWhen" }
            },
            new ComponentDescriptor
            {
                Name = "dataGrid",
                Version = "1.1.0",
                AllowedProps = new[]
                {
                    "dataSource", "rowKey", "selectionMode", "columns", "stripedRows", "dense",
                    "rendererHints", "visibleWhen"
                },
                RendererHints = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
                {
                    ["web"] = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["stickyHeader"] = "bool"
                    },
                    ["winforms"] = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["columnHeadersHeight"] = "int",
                        ["rowHeadersVisible"] = "bool"
                    },
                    // Extension đặc thù DevExpress: chỉ renderer DevExpress đọc; renderer
                    // khác bỏ qua an toàn. Publish gate vẫn kiểm tra namespace/key/kiểu.
                    ["devexpress"] = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["allowGrouping"] = "bool",
                        ["columnAutoWidth"] = "bool"
                    }
                }
            },
            new ComponentDescriptor
            {
                Name = "form",
                Version = "1.0.0",
                AllowedProps = new[] { "title", "children" }
            },
            new ComponentDescriptor
            {
                Name = "textField",
                Version = "1.0.0",
                FormComponent = true,
                AllowedProps = new[] { "label", "placeholder" }
            },
            new ComponentDescriptor
            {
                Name = "lookUp",
                Version = "1.0.0",
                FormComponent = true,
                AllowedProps = new[] { "label", "dataSource", "valueField", "textField" }
            },
            new ComponentDescriptor
            {
                Name = "select",
                Version = "1.0.0",
                FormComponent = true,
                AllowedProps = new[] { "label", "options" }
            }
        };

        _components = descriptors.ToDictionary(d => d.Name, StringComparer.Ordinal);
    }

    public IEnumerable<ComponentDescriptor> Components => _components.Values;

    public bool TryGet(string? name, out ComponentDescriptor descriptor)
    {
        if (!string.IsNullOrEmpty(name) && _components.TryGetValue(name, out var found))
        {
            descriptor = found;
            return true;
        }
        descriptor = null!;
        return false;
    }

    public bool IsFormComponent(string? name)
    {
        return TryGet(name, out var descriptor) && descriptor.FormComponent;
    }

    public object ToManifest()
    {
        return new
        {
            schemaVersions = SupportedSchemaVersions.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            runtimes = KnownRuntimes.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            capabilities = KnownCapabilities.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            components = Components.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => new
            {
                name = c.Name,
                version = c.Version,
                formComponent = c.FormComponent,
                allowedProps = c.AllowedProps,
                rendererHints = c.RendererHints
            }).ToArray()
        };
    }

    public static bool IsValidHintValue(string expectedType, string? value)
    {
        if (value == null) return false;
        switch (expectedType)
        {
            case "bool":
                return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);
            case "int":
                return int.TryParse(value, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out _);
            case "string":
                return value.Length > 0 && value.Length <= 200;
            default:
                return false;
        }
    }
}
