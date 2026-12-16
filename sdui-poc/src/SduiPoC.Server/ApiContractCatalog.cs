using System.Text.Json;

namespace SduiPoC.Server;

public sealed class ContractField
{
    public string Type { get; set; } = string.Empty;
    public List<string> EnumValues { get; set; } = new();
    public bool Required { get; set; }
    public int? MaxLength { get; set; }
    public string? Pattern { get; set; }
}

public sealed class ContractOperation
{
    public string Kind { get; set; } = string.Empty;
    public string Permission { get; set; } = string.Empty;
    public Dictionary<string, ContractField> Input { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, ContractField> Output { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Catalog operation/field/permission của API (contract file). Trong PoC file
/// được viết tay tại contracts/api-contract.json; ở hệ thống thật nên sinh tự
/// động từ DTO/OpenAPI để trở thành một nguồn sự thật duy nhất chống DTO drift.
/// </summary>
public sealed class ApiContractCatalog
{
    public string ContractVersion { get; }
    public HashSet<string> KnownPermissions { get; }
    public Dictionary<string, ContractOperation> Operations { get; }

    public ApiContractCatalog()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "contracts", "api-contract.json");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Không tìm thấy API contract.", path);
        }

        var doc = JsonSerializer.Deserialize<ContractDocument>(File.ReadAllBytes(path), new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidOperationException("API contract không hợp lệ (null).");

        ContractVersion = string.IsNullOrWhiteSpace(doc.ContractVersion) ? "1.0" : doc.ContractVersion;
        KnownPermissions = new HashSet<string>(doc.Permissions ?? new List<string>(), StringComparer.Ordinal);
        var operations = new Dictionary<string, ContractOperation>(StringComparer.Ordinal);
        foreach (var pair in doc.Operations ?? new Dictionary<string, ContractOperation>())
        {
            var op = pair.Value ?? throw new InvalidOperationException("Operation null: " + pair.Key);
            op.Input ??= new Dictionary<string, ContractField>(StringComparer.Ordinal);
            op.Output ??= new Dictionary<string, ContractField>(StringComparer.Ordinal);
            foreach (var field in op.Input.Values.Concat(op.Output.Values))
            {
                if (field == null) throw new InvalidOperationException("Field null trong operation: " + pair.Key);
                field.EnumValues ??= new List<string>();
                if (field.MaxLength.HasValue && field.MaxLength.Value <= 0)
                    throw new InvalidOperationException("maxLength trong contract phải > 0 (" + pair.Key + ").");
                if (!string.IsNullOrEmpty(field.Pattern) && !PatternPolicy.TryValidate(field.Pattern, out var patternError))
                    throw new InvalidOperationException("Pattern trong contract không hợp lệ (" + pair.Key + "): " + patternError);
            }
            operations[pair.Key] = op;
        }
        Operations = operations;
    }

    public bool TryGetOperation(string? id, out ContractOperation operation)
    {
        if (!string.IsNullOrEmpty(id) && Operations.TryGetValue(id, out var found))
        {
            operation = found;
            return true;
        }
        operation = null!;
        return false;
    }

    /// <summary>Kiểu cột của dataGrid có tương thích kiểu field trong API contract không.</summary>
    public static bool IsColumnTypeCompatible(string? columnType, ContractField field)
    {
        switch (columnType)
        {
            case "string":
                return field.Type == "string";
            case "datetime":
                return field.Type == "datetime";
            case "enum":
                return field.Type == "enum";
            case "bool":
                return field.Type == "bool";
            case "number":
                return field.Type == "int" || field.Type == "decimal" || field.Type == "number";
            default:
                return false;
        }
    }

    public static bool IsFormComponentTypeCompatible(string? component, ContractField field)
    {
        switch (component)
        {
            case "textField":
                return field.Type == "string";
            case "lookUp":
                return field.Type == "string";
            case "select":
                return field.Type == "enum";
            default:
                return false;
        }
    }

    public object ToManifest()
    {
        return new
        {
            contractVersion = ContractVersion,
            permissions = KnownPermissions.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            operations = Operations.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new
            {
                id = p.Key,
                kind = p.Value.Kind,
                permission = p.Value.Permission,
                inputFields = p.Value.Input.ToDictionary(f => f.Key, f => new
                {
                    type = f.Value.Type,
                    enumValues = f.Value.EnumValues,
                    required = f.Value.Required,
                    maxLength = f.Value.MaxLength,
                    pattern = f.Value.Pattern
                }),
                outputFields = p.Value.Output.ToDictionary(f => f.Key, f => new
                {
                    type = f.Value.Type,
                    enumValues = f.Value.EnumValues,
                    required = f.Value.Required,
                    maxLength = f.Value.MaxLength,
                    pattern = f.Value.Pattern
                })
            }).ToArray()
        };
    }

    private sealed class ContractDocument
    {
        public string? ContractVersion { get; set; }
        public List<string>? Permissions { get; set; }
        public Dictionary<string, ContractOperation>? Operations { get; set; }
    }
}
