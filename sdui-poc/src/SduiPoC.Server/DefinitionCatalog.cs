using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sdui.Contracts;

namespace SduiPoC.Server;

/// <summary>
/// Loads the single page definition used by the PoC and acts as a minimal
/// "publish gate": the definition is rejected at startup if it references a
/// component, validator, data source, form, action or permission-shaped field
/// that the runtime/registry does not support.
/// </summary>
public sealed class DefinitionCatalog
{
    public static readonly HashSet<string> SupportedComponents = new(StringComparer.Ordinal)
    {
        "page", "toolbar", "button", "dataGrid", "form", "textField", "lookUp", "select"
    };

    public static readonly HashSet<string> AllowedFormComponents = new(StringComparer.Ordinal)
    {
        "textField", "lookUp", "select"
    };

    public static readonly HashSet<string> AllowedValidatorRules = new(StringComparer.Ordinal)
    {
        "required", "maxLength", "pattern"
    };

    public static readonly HashSet<string> AllowedActionTypes = new(StringComparer.Ordinal)
    {
        "openForm", "command"
    };

    public UiPageDefinition Definition { get; }
    public byte[] RawJson { get; }
    public string ETag { get; }

    private readonly Dictionary<string, HashSet<string>> _sortableFields;

    public DefinitionCatalog()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "samples", "material-list.page.json");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Không tìm thấy UI Definition mẫu.", path);
        }

        RawJson = File.ReadAllBytes(path);
        Definition = JsonSerializer.Deserialize<UiPageDefinition>(RawJson, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidOperationException("UI Definition không hợp lệ (null).");

        var hash = SHA256.HashData(RawJson);
        ETag = "sha256-" + Convert.ToHexString(hash).ToLowerInvariant();
        _sortableFields = ValidateAndCollectSortableFields(Definition);
    }

    public IReadOnlyCollection<string> GetSortableFields(string dataSourceId)
    {
        return _sortableFields.TryGetValue(dataSourceId, out var fields) ? fields : Array.Empty<string>();
    }

    private static Dictionary<string, HashSet<string>> ValidateAndCollectSortableFields(UiPageDefinition def)
    {
        if (def.SchemaVersion != "1.0")
            throw new InvalidOperationException("schemaVersion không được runtime hỗ trợ: " + def.SchemaVersion);
        if (string.IsNullOrWhiteSpace(def.Id) || string.IsNullOrWhiteSpace(def.Version) || string.IsNullOrWhiteSpace(def.Module))
            throw new InvalidOperationException("Thiếu id/version/module.");
        if (string.IsNullOrWhiteSpace(def.RequiredPermission))
            throw new InvalidOperationException("Thiếu requiredPermission.");
        if (def.Layout == null || def.Layout.Type != "page")
            throw new InvalidOperationException("Layout gốc phải là component 'page'.");
        if (def.DataSources == null || def.Forms == null || def.Actions == null)
            throw new InvalidOperationException("Thiếu dataSources/forms/actions.");

        foreach (var requirement in def.Compatibility?.RequiredComponents ?? new List<UiComponentRequirement>())
        {
            if (!SupportedComponents.Contains(requirement.Name))
                throw new InvalidOperationException("Component chưa đăng ký: " + requirement.Name);
        }

        var nodeIds = new HashSet<string>(StringComparer.Ordinal);
        var sortable = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        ValidateNode(def, def.Layout, nodeIds, sortable);

        foreach (var pair in def.Forms)
        {
            var form = pair.Value ?? throw new InvalidOperationException("Form null: " + pair.Key);
            if (!string.Equals(form.Id, pair.Key, StringComparison.Ordinal))
                throw new InvalidOperationException("Form id không khớp key: " + pair.Key);
            if (form.Fields == null || form.Fields.Count == 0)
                throw new InvalidOperationException("Form rỗng: " + pair.Key);

            foreach (var field in form.Fields)
            {
                if (string.IsNullOrWhiteSpace(field.Field))
                    throw new InvalidOperationException("Form field thiếu field: " + pair.Key);
                if (!AllowedFormComponents.Contains(field.Component))
                    throw new InvalidOperationException("Form component chưa đăng ký: " + field.Component);
                if (!string.IsNullOrWhiteSpace(field.DataSource))
                {
                    if (!def.DataSources.TryGetValue(field.DataSource, out var lookup) || lookup.Kind != "lookup")
                        throw new InvalidOperationException("Lookup dataSource không hợp lệ: " + field.DataSource);
                }
                foreach (var validator in field.Validators ?? new List<UiValidator>())
                {
                    if (!AllowedValidatorRules.Contains(validator.Rule))
                        throw new InvalidOperationException("Validator không nằm trong allowlist: " + validator.Rule);
                    if (validator.Rule == "maxLength" && (!int.TryParse(validator.Value, out var max) || max <= 0))
                        throw new InvalidOperationException("maxLength phải là số dương.");
                    if (validator.Rule == "pattern")
                    {
                        try { _ = new Regex(validator.Value ?? string.Empty); }
                        catch (ArgumentException ex) { throw new InvalidOperationException("Pattern không hợp lệ.", ex); }
                    }
                }
            }
        }

        foreach (var pair in def.Actions)
        {
            var action = pair.Value ?? throw new InvalidOperationException("Action null: " + pair.Key);
            if (string.IsNullOrWhiteSpace(action.Permission))
                throw new InvalidOperationException("Action thiếu permission: " + pair.Key);
            if (!AllowedActionTypes.Contains(action.Type))
                throw new InvalidOperationException("Action type không hợp lệ: " + action.Type);
            if (action.Type == "openForm")
            {
                if (!def.Forms.ContainsKey(action.Form ?? string.Empty))
                    throw new InvalidOperationException("Action trỏ tới form không tồn tại: " + action.Form);
                if (!def.Actions.ContainsKey(action.SubmitAction ?? string.Empty) ||
                    def.Actions[action.SubmitAction].Type != "command")
                    throw new InvalidOperationException("submitAction không hợp lệ: " + action.SubmitAction);
            }
            foreach (var target in action.OnSuccess?.Refresh ?? new List<string>())
            {
                if (!nodeIds.Contains(target))
                    throw new InvalidOperationException("Refresh target không tồn tại: " + target);
            }
        }

        return sortable;
    }

    private static void ValidateNode(
        UiPageDefinition def,
        UiNode node,
        HashSet<string> nodeIds,
        Dictionary<string, HashSet<string>> sortable)
    {
        if (node == null) throw new InvalidOperationException("Layout node null.");
        if (!SupportedComponents.Contains(node.Type))
            throw new InvalidOperationException("Layout component chưa đăng ký: " + node.Type);
        if (string.IsNullOrWhiteSpace(node.Id) || !nodeIds.Add(node.Id))
            throw new InvalidOperationException("Node thiếu id hoặc trùng id: " + node.Id);

        if (!string.IsNullOrWhiteSpace(node.Action) && !def.Actions.ContainsKey(node.Action))
            throw new InvalidOperationException("Action không tồn tại: " + node.Action);

        if (node.Type == "dataGrid")
        {
            if (node.DataSource == null || !def.DataSources.TryGetValue(node.DataSource, out var ds) || ds.Kind != "query")
                throw new InvalidOperationException("dataGrid trỏ tới dataSource không hợp lệ.");
            var fields = new HashSet<string>(ds.Fields ?? new List<string>(), StringComparer.Ordinal);
            var sortableFields = new HashSet<string>(StringComparer.Ordinal);
            if (node.Columns == null || node.Columns.Count == 0)
                throw new InvalidOperationException("dataGrid phải có cột.");
            foreach (var column in node.Columns)
            {
                if (string.IsNullOrWhiteSpace(column.Field) || !fields.Contains(column.Field))
                    throw new InvalidOperationException("Cột không nằm trong dataSource.fields: " + column.Field);
                if (column.Sortable) sortableFields.Add(column.Field);
            }
            sortable[node.DataSource] = sortableFields;
        }

        foreach (var child in node.Children ?? new List<UiNode>())
        {
            ValidateNode(def, child, nodeIds, sortable);
        }
    }
}
