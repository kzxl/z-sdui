using System.Text.RegularExpressions;
using Sdui.Contracts;

namespace SduiPoC.Server;

public sealed class ValidationIssue
{
    public string Code { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    public override string ToString()
    {
        return Code + " @ " + Path + ": " + Message;
    }
}

/// <summary>
/// Publish gate: kiểm tra UI Definition với component registry, capability,
/// rendererHints allowlist và API contract (operation/field/type/enum/permission).
/// Trả về danh sách issue có code + JSON path để admin/designer sửa được, thay vì
/// ném exception chung chung.
/// </summary>
public static class DefinitionValidator
{
    private static readonly Regex PageIdPattern = new(@"^[a-z][a-z0-9]*(\.[a-z][a-z0-9-]*)+$", RegexOptions.Compiled);
    private static readonly Regex FieldNamePattern = new(@"^[a-z][a-zA-Z0-9]*$", RegexOptions.Compiled);

    public static List<ValidationIssue> Validate(UiPageDefinition? def, ComponentRegistry components, ApiContractCatalog contract)
    {
        var issues = new List<ValidationIssue>();
        void Add(string code, string path, string message)
        {
            issues.Add(new ValidationIssue { Code = code, Path = path, Message = message });
        }

        if (def == null)
        {
            Add("DEFINITION_NULL", "$", "UI Definition là null.");
            return issues;
        }

        if (string.IsNullOrEmpty(def.SchemaVersion) || !ComponentRegistry.SupportedSchemaVersions.Contains(def.SchemaVersion))
            Add("SCHEMA_VERSION_UNSUPPORTED", "$.schemaVersion", "schemaVersion không được runtime hỗ trợ: " + (def.SchemaVersion ?? "null"));
        if (string.IsNullOrWhiteSpace(def.Id) || !PageIdPattern.IsMatch(def.Id))
            Add("INVALID_PAGE_ID", "$.id", "id trang không đúng định dạng (ví dụ mds.materials.list).");
        if (!SemVer.TryParse(def.Version, out _))
            Add("INVALID_VERSION", "$.version", "version phải là SemVer x.y.z.");
        if (string.IsNullOrWhiteSpace(def.Module))
            Add("MISSING_MODULE", "$.module", "Thiếu module.");
        if (string.IsNullOrWhiteSpace(def.Title))
            Add("MISSING_TITLE", "$.title", "Thiếu title.");
        if (string.IsNullOrWhiteSpace(def.RequiredPermission) || !contract.KnownPermissions.Contains(def.RequiredPermission))
            Add("UNKNOWN_PERMISSION", "$.requiredPermission", "requiredPermission không có trong API contract: " + (def.RequiredPermission ?? "null"));

        ValidateCompatibility(def, components, Add);

        // ---------------- dataSources ------------------------------------
        if (def.DataSources == null || def.DataSources.Count == 0)
        {
            Add("MISSING_DATA_SOURCES", "$.dataSources", "Thiếu dataSources.");
        }
        else
        {
            foreach (var pair in def.DataSources)
            {
                var path = "$.dataSources." + pair.Key;
                var ds = pair.Value;
                if (ds == null)
                {
                    Add("DATA_SOURCE_NULL", path, "dataSource là null.");
                    continue;
                }
                if (ds.Kind != "query" && ds.Kind != "lookup")
                    Add("DATA_SOURCE_KIND_INVALID", path + ".kind", "kind phải là query hoặc lookup.");
                if (string.IsNullOrWhiteSpace(ds.Operation))
                    Add("DATA_SOURCE_OPERATION_REQUIRED", path + ".operation", "Thiếu operation.");
                else if (!contract.TryGetOperation(ds.Operation, out var op))
                    Add("UNKNOWN_OPERATION", path + ".operation", "Operation không có trong API contract: " + ds.Operation);
                else
                {
                    if (op.Kind != ds.Kind)
                        Add("OPERATION_KIND_MISMATCH", path + ".kind", "dataSource kind '" + ds.Kind + "' không khớp operation kind '" + op.Kind + "'.");
                    if (!contract.KnownPermissions.Contains(op.Permission))
                        Add("OPERATION_PERMISSION_UNKNOWN", path + ".operation", "Operation permission không có trong contract: " + op.Permission);
                    if (ds.Kind == "query")
                    {
                        if (ds.Mode != "serverPaging")
                            Add("DATA_SOURCE_MODE_INVALID", path + ".mode", "mode phải là serverPaging.");
                        if (ds.PageSize < 1 || ds.PageSize > 200)
                            Add("PAGE_SIZE_INVALID", path + ".pageSize", "pageSize phải trong 1..200.");
                        if (ds.MaxPageSize < ds.PageSize || ds.MaxPageSize > 500)
                            Add("MAX_PAGE_SIZE_INVALID", path + ".maxPageSize", "maxPageSize phải >= pageSize và <= 500.");
                        var fields = ds.Fields ?? new List<string>();
                        if (fields.Count == 0)
                            Add("DATA_SOURCE_FIELDS_REQUIRED", path + ".fields", "Thiếu fields.");
                        else
                        {
                            var seen = new HashSet<string>(StringComparer.Ordinal);
                            foreach (var field in fields)
                            {
                                if (string.IsNullOrWhiteSpace(field) || !seen.Add(field))
                                    Add("DATA_SOURCE_FIELD_DUPLICATE", path + ".fields", "Field rỗng hoặc trùng: " + field);
                                else if (!op.Output.ContainsKey(field))
                                    Add("DATA_SOURCE_FIELD_NOT_IN_CONTRACT", path + ".fields", "Field '" + field + "' không có trong output của operation " + ds.Operation + ".");
                            }
                            if (ds.DefaultSort != null)
                            {
                                for (int i = 0; i < ds.DefaultSort.Count; i++)
                                {
                                    var sortPath = path + ".defaultSort[" + i + "]";
                                    var sort = ds.DefaultSort[i];
                                    if (sort == null || string.IsNullOrWhiteSpace(sort.Field) || !seen.Contains(sort.Field))
                                        Add("DEFAULT_SORT_FIELD_INVALID", sortPath + ".field", "defaultSort.field phải nằm trong dataSource.fields.");
                                    if (sort != null && sort.Direction != "asc" && sort.Direction != "desc")
                                        Add("DEFAULT_SORT_DIRECTION_INVALID", sortPath + ".direction", "defaultSort.direction phải là asc hoặc desc.");
                                }
                            }
                        }
                    }
                    else if (ds.Kind == "lookup")
                    {
                        if (string.IsNullOrWhiteSpace(ds.ValueField) || !op.Output.ContainsKey(ds.ValueField))
                            Add("LOOKUP_VALUE_FIELD_INVALID", path + ".valueField", "valueField không có trong output của lookup operation.");
                        if (string.IsNullOrWhiteSpace(ds.TextField) || !op.Output.ContainsKey(ds.TextField))
                            Add("LOOKUP_TEXT_FIELD_INVALID", path + ".textField", "textField không có trong output của lookup operation.");
                    }
                }
            }
        }

        // ---------------- forms (cấu trúc + kiểu dữ liệu) -----------------
        if (def.Forms == null)
        {
            Add("MISSING_FORMS", "$.forms", "Thiếu forms.");
        }
        else
        {
            foreach (var pair in def.Forms)
            {
                var path = "$.forms." + pair.Key;
                var form = pair.Value;
                if (form == null)
                {
                    Add("FORM_NULL", path, "form là null.");
                    continue;
                }
                if (!string.Equals(form.Id, pair.Key, StringComparison.Ordinal))
                    Add("FORM_ID_MISMATCH", path + ".id", "Form id không khớp key: " + pair.Key);
                if (string.IsNullOrWhiteSpace(form.Title))
                    Add("FORM_TITLE_REQUIRED", path + ".title", "Form thiếu title.");
                if (form.Fields == null || form.Fields.Count == 0)
                {
                    Add("FORM_FIELDS_REQUIRED", path + ".fields", "Form rỗng: " + pair.Key);
                    continue;
                }

                var fieldNames = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < form.Fields.Count; i++)
                {
                    var field = form.Fields[i];
                    var fpath = path + ".fields[" + i + "]";
                    if (field == null)
                    {
                        Add("FORM_FIELD_NULL", fpath, "Form field là null.");
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(field.Field) || !FieldNamePattern.IsMatch(field.Field))
                        Add("FORM_FIELD_NAME_INVALID", fpath + ".field", "field không đúng định dạng.");
                    else if (!fieldNames.Add(field.Field))
                        Add("FORM_FIELD_DUPLICATE", fpath + ".field", "Field bị trùng trong form: " + field.Field);
                    if (!components.TryGet(field.Component, out var compDescriptor) || !compDescriptor.FormComponent)
                        Add("FORM_COMPONENT_NOT_REGISTERED", fpath + ".component", "Form component chưa đăng ký: " + (field.Component ?? "null"));
                    if (field.Component == "select" && (field.Options == null || field.Options.Count == 0))
                        Add("SELECT_OPTIONS_REQUIRED", fpath + ".options", "select phải có options.");
                    if (field.Component == "select" && field.Options != null)
                    {
                        foreach (var option in field.Options)
                        {
                            if (option == null || string.IsNullOrWhiteSpace(option.Value) || string.IsNullOrWhiteSpace(option.Label))
                                Add("OPTION_INVALID", fpath + ".options", "Option thiếu value/label.");
                        }
                    }
                    if (field.Component == "lookUp")
                    {
                        if (string.IsNullOrWhiteSpace(field.DataSource) || def.DataSources == null ||
                            !def.DataSources.TryGetValue(field.DataSource, out var lookupDs) || lookupDs == null || lookupDs.Kind != "lookup")
                        {
                            Add("LOOKUP_DATA_SOURCE_INVALID", fpath + ".dataSource", "Lookup dataSource không hợp lệ: " + (field.DataSource ?? "null"));
                        }
                        else if (string.IsNullOrWhiteSpace(field.ValueField) || string.IsNullOrWhiteSpace(field.TextField))
                        {
                            Add("LOOKUP_FIELD_BINDING_REQUIRED", fpath, "lookUp cần valueField và textField.");
                        }
                    }
                    if (field.Validators != null)
                    {
                        for (int v = 0; v < field.Validators.Count; v++)
                        {
                            var validator = field.Validators[v];
                            var vpath = fpath + ".validators[" + v + "]";
                            if (validator == null || string.IsNullOrWhiteSpace(validator.Rule) || !ComponentRegistry.AllowedValidatorRules.Contains(validator.Rule))
                            {
                                Add("VALIDATOR_NOT_ALLOWED", vpath + ".rule", "Validator không nằm trong allowlist: " + (validator?.Rule ?? "null"));
                                continue;
                            }
                            if (validator.Rule == "maxLength" && (!int.TryParse(validator.Value, out var max) || max <= 0))
                                Add("MAX_LENGTH_INVALID", vpath + ".value", "maxLength phải là số dương.");
                            if (validator.Rule == "pattern")
                            {
                                if (!PatternPolicy.TryValidate(validator.Value, out var patternError))
                                    Add("PATTERN_INVALID", vpath + ".value", "Pattern không hợp lệ hoặc không theo PatternPolicy: " + patternError);
                            }
                        }
                    }
                }
            }
        }

        // ---------------- layout ------------------------------------------
        var nodeIds = new HashSet<string>(StringComparer.Ordinal);
        var sortableFields = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (def.Layout == null || def.Layout.Type != "page")
        {
            Add("LAYOUT_ROOT_INVALID", "$.layout", "Layout gốc phải là component 'page'.");
        }
        else
        {
            ValidateNode(def, def.Layout, "$.layout", components, contract, nodeIds, sortableFields, Add);
        }

        // defaultSort phải sortable trên dataGrid dùng dataSource đó, nếu không
        // runtime query mặc định sẽ trả 400 INVALID_SORT_FIELD ngay sau publish.
        if (def.DataSources != null)
        {
            foreach (var pair in def.DataSources)
            {
                var ds = pair.Value;
                if (ds == null || ds.Kind != "query" || ds.DefaultSort == null) continue;
                sortableFields.TryGetValue(pair.Key, out var sortable);
                for (int i = 0; i < ds.DefaultSort.Count; i++)
                {
                    var sort = ds.DefaultSort[i];
                    if (sort == null) continue;
                    if (sortable == null || !sortable.Contains(sort.Field))
                    {
                        Add("DEFAULT_SORT_FIELD_NOT_SORTABLE",
                            "$.dataSources." + pair.Key + ".defaultSort[" + i + "].field",
                            "defaultSort.field '" + sort.Field + "' phải là cột sortable=true của dataGrid dùng dataSource '" + pair.Key + "'.");
                    }
                }
            }
        }

        // ---------------- actions -----------------------------------------
        var openFormActions = new List<KeyValuePair<string, UiActionDefinition>>();
        if (def.Actions == null || def.Actions.Count == 0)
        {
            Add("MISSING_ACTIONS", "$.actions", "Thiếu actions.");
        }
        else
        {
            foreach (var pair in def.Actions)
            {
                var path = "$.actions." + pair.Key;
                var action = pair.Value;
                if (action == null)
                {
                    Add("ACTION_NULL", path, "Action là null.");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(action.Permission) || !contract.KnownPermissions.Contains(action.Permission))
                    Add("UNKNOWN_PERMISSION", path + ".permission", "Action thiếu permission hoặc permission không có trong contract.");
                if (string.IsNullOrWhiteSpace(action.Type) || !ComponentRegistry.AllowedActionTypes.Contains(action.Type))
                    Add("ACTION_TYPE_INVALID", path + ".type", "Action type không hợp lệ: " + (action.Type ?? "null"));

                if (string.IsNullOrWhiteSpace(action.Operation))
                    Add("ACTION_OPERATION_REQUIRED", path + ".operation", "Action phải khai báo operation trong API contract.");
                else if (!contract.TryGetOperation(action.Operation, out var op))
                    Add("UNKNOWN_OPERATION", path + ".operation", "Operation không có trong API contract: " + action.Operation);
                else if (!string.IsNullOrWhiteSpace(action.Permission) && op.Permission != action.Permission)
                    Add("ACTION_PERMISSION_DRIFT", path + ".permission", "Action permission '" + action.Permission + "' khác operation permission '" + op.Permission + "'.");

                if (!ServerActionMap.ExpectedOperationByAction.TryGetValue(pair.Key, out var expectedOperation))
                    Add("ACTION_NOT_IMPLEMENTED", path, "Action chưa có handler trên server: " + pair.Key);
                else if (!string.Equals(action.Operation, expectedOperation, StringComparison.Ordinal))
                    Add("ACTION_OPERATION_DRIFT", path + ".operation", "Action '" + pair.Key + "' phải map tới operation '" + expectedOperation + "' (đang là '" + (action.Operation ?? "null") + "').");

                if (action.Type == "openForm")
                {
                    if (string.IsNullOrWhiteSpace(action.Form) || def.Forms == null || !def.Forms.ContainsKey(action.Form))
                        Add("ACTION_FORM_NOT_FOUND", path + ".form", "Action trỏ tới form không tồn tại: " + (action.Form ?? "null"));
                    if (action.Mode != "create" && action.Mode != "edit")
                        Add("ACTION_MODE_INVALID", path + ".mode", "openForm.mode phải là create hoặc edit.");
                    if (string.IsNullOrWhiteSpace(action.SubmitAction) || def.Actions == null ||
                        !def.Actions.TryGetValue(action.SubmitAction, out var submitAction) || submitAction == null || submitAction.Type != "command")
                        Add("ACTION_SUBMIT_INVALID", path + ".submitAction", "submitAction phải là command action tồn tại.");
                    openFormActions.Add(pair);
                }
                if (action.OnSuccess?.Refresh != null)
                {
                    foreach (var target in action.OnSuccess.Refresh)
                    {
                        if (!nodeIds.Contains(target))
                            Add("REFRESH_TARGET_NOT_FOUND", path + ".onSuccess.refresh", "Refresh target không tồn tại: " + target);
                    }
                }
            }
        }

        // ---------------- form <-> API contract (DTO drift gate) ----------
        foreach (var pair in openFormActions)
        {
            var action = pair.Value;
            if (def.Forms == null || string.IsNullOrWhiteSpace(action.Form) || !def.Forms.TryGetValue(action.Form, out var formDef) || formDef == null)
                continue;
            if (def.Actions == null || string.IsNullOrWhiteSpace(action.SubmitAction) || !def.Actions.TryGetValue(action.SubmitAction, out var submitAction) || submitAction == null)
                continue;
            if (!contract.TryGetOperation(submitAction.Operation, out var submitOp))
                continue;

            var fields = formDef.Fields ?? new List<UiFormField>();
            for (int i = 0; i < fields.Count; i++)
            {
                var field = fields[i];
                if (field == null) continue;
                var fpath = "$.forms." + action.Form + ".fields[" + i + "]";
                if (string.IsNullOrWhiteSpace(field.Field) || !submitOp.Input.TryGetValue(field.Field, out var cf))
                {
                    Add("FORM_FIELD_NOT_IN_CONTRACT", fpath, "Form field '" + (field?.Field ?? "null") + "' không có trong input của operation " + submitAction.Operation + ".");
                    continue;
                }
                if (!ApiContractCatalog.IsFormComponentTypeCompatible(field.Component, cf))
                    Add("FORM_FIELD_TYPE_MISMATCH", fpath, "Component '" + field.Component + "' không khớp kiểu dữ liệu '" + cf.Type + "' của field '" + field.Field + "' trong contract.");
                if (field.Component == "select" && cf.Type == "enum")
                {
                    foreach (var option in field.Options ?? new List<UiOption>())
                    {
                        if (option != null && !string.IsNullOrEmpty(option.Value) && !cf.EnumValues.Contains(option.Value))
                            Add("ENUM_VALUE_NOT_IN_CONTRACT", fpath + ".options", "Option '" + option.Value + "' không có trong enum của contract cho field '" + field.Field + "'.");
                    }
                }
                if (field.Validators != null)
                {
                    foreach (var validator in field.Validators)
                    {
                        if (validator != null && (validator.Rule == "maxLength" || validator.Rule == "pattern") && cf.Type != "string")
                            Add("VALIDATOR_TYPE_MISMATCH", fpath + ".validators", "Validator '" + validator.Rule + "' chỉ dùng cho field kiểu string (hiện là '" + cf.Type + "').");
                    }
                }
                ValidateContractConstraints(field, cf, fpath, Add);
            }

            if (action.LoadRecord && contract.TryGetOperation(action.Operation, out var loadOp))
            {
                for (int i = 0; i < fields.Count; i++)
                {
                    var field = fields[i];
                    if (field != null && !string.IsNullOrWhiteSpace(field.Field) && !loadOp.Output.ContainsKey(field.Field))
                        Add("FORM_FIELD_NOT_IN_LOAD_CONTRACT", "$.forms." + action.Form + ".fields[" + i + "]", "Field '" + field.Field + "' không có trong output của operation " + action.Operation + " (loadRecord).");
                }
            }
        }

        return issues;
    }

    /// <summary>
    /// Đối chiếu validator khai báo trên form với constraint metadata của API
    /// contract (required/maxLength/pattern). Form và contract phải khớp để
    /// client không chặn dữ liệu hợp lệ hoặc cho qua dữ liệu server sẽ từ chối.
    /// </summary>
    private static void ValidateContractConstraints(
        UiFormField field,
        ContractField contractField,
        string fpath,
        Action<string, string, string> add)
    {
        bool formRequired = field.Required;
        if (formRequired != contractField.Required)
        {
            add("FORM_REQUIRED_DRIFT", fpath + ".required",
                "Form field '" + field.Field + "' required=" + (formRequired ? "true" : "false") +
                " lệch contract required=" + (contractField.Required ? "true" : "false") + ".");
        }

        UiValidator? maxLengthValidator = null;
        UiValidator? patternValidator = null;
        if (field.Validators != null)
        {
            foreach (var validator in field.Validators)
            {
                if (validator == null) continue;
                if (validator.Rule == "maxLength" && maxLengthValidator == null) maxLengthValidator = validator;
                if (validator.Rule == "pattern" && patternValidator == null) patternValidator = validator;
            }
        }

        if (contractField.MaxLength.HasValue)
        {
            if (maxLengthValidator == null)
            {
                add("FORM_MAX_LENGTH_DRIFT", fpath + ".validators",
                    "Contract yêu cầu maxLength=" + contractField.MaxLength.Value + " cho field '" + field.Field + "' nhưng form không khai báo.");
            }
            else if (!int.TryParse(maxLengthValidator.Value, out int formMax) || formMax != contractField.MaxLength.Value)
            {
                add("FORM_MAX_LENGTH_DRIFT", fpath + ".validators",
                    "maxLength trên form ('" + (maxLengthValidator.Value ?? "null") + "') lệch contract (" + contractField.MaxLength.Value + ") cho field '" + field.Field + "'.");
            }
        }
        else if (maxLengthValidator != null)
        {
            add("FORM_MAX_LENGTH_DRIFT", fpath + ".validators",
                "Form khai báo maxLength cho field '" + field.Field + "' nhưng contract không có constraint này.");
        }

        if (!string.IsNullOrEmpty(contractField.Pattern))
        {
            if (patternValidator == null)
            {
                add("FORM_PATTERN_DRIFT", fpath + ".validators",
                    "Contract yêu cầu pattern cho field '" + field.Field + "' nhưng form không khai báo.");
            }
            else if (!string.Equals(patternValidator.Value, contractField.Pattern, StringComparison.Ordinal))
            {
                add("FORM_PATTERN_DRIFT", fpath + ".validators",
                    "Pattern trên form lệch contract cho field '" + field.Field + "'.");
            }
        }
        else if (patternValidator != null)
        {
            add("FORM_PATTERN_DRIFT", fpath + ".validators",
                "Form khai báo pattern cho field '" + field.Field + "' nhưng contract không có constraint này.");
        }
    }

    private static void ValidateCompatibility(
        UiPageDefinition def,
        ComponentRegistry components,
        Action<string, string, string> add)
    {
        var compat = def.Compatibility;
        if (compat == null)
        {
            add("MISSING_COMPATIBILITY", "$.compatibility", "Thiếu compatibility.");
            return;
        }
        if (compat.MinRuntime == null || compat.MinRuntime.Count == 0)
        {
            add("MISSING_MIN_RUNTIME", "$.compatibility.minRuntime", "Thiếu minRuntime.");
        }
        else
        {
            foreach (var pair in compat.MinRuntime)
            {
                var path = "$.compatibility.minRuntime." + pair.Key;
                if (!ComponentRegistry.KnownRuntimes.Contains(pair.Key))
                    add("UNKNOWN_RUNTIME", path, "Runtime chưa được đăng ký: " + pair.Key);
                if (!SemVer.TryParse(pair.Value, out _))
                    add("INVALID_MIN_RUNTIME", path, "minRuntime phải là SemVer x.y.z.");
            }
        }

        if (compat.RequiredComponents == null || compat.RequiredComponents.Count == 0)
        {
            add("MISSING_REQUIRED_COMPONENTS", "$.compatibility.requiredComponents", "Thiếu requiredComponents.");
        }
        else
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < compat.RequiredComponents.Count; i++)
            {
                var req = compat.RequiredComponents[i];
                var path = "$.compatibility.requiredComponents[" + i + "]";
                if (req == null || string.IsNullOrWhiteSpace(req.Name))
                {
                    add("COMPONENT_REQUIREMENT_INVALID", path, "requiredComponent thiếu name.");
                    continue;
                }
                if (!seen.Add(req.Name))
                    add("DUPLICATE_REQUIRED_COMPONENT", path, "requiredComponent bị trùng: " + req.Name);
                if (!components.TryGet(req.Name, out var descriptor))
                {
                    add("COMPONENT_NOT_REGISTERED", path, "Component chưa đăng ký: " + req.Name);
                    continue;
                }
                if (!SemVer.TryParse(req.MinVersion, out var minVersion))
                    add("INVALID_COMPONENT_VERSION", path + ".minVersion", "minVersion không đúng SemVer.");
                else if (!SemVer.TryParse(descriptor.Version, out var registered) || minVersion > registered)
                    add("COMPONENT_VERSION_UNSUPPORTED", path, "Yêu cầu " + req.Name + "@" + req.MinVersion + " vượt quá bản registry hỗ trợ (" + descriptor.Version + ").");
            }
        }

        if (compat.RequiredCapabilities != null)
        {
            foreach (var capability in compat.RequiredCapabilities)
            {
                if (string.IsNullOrWhiteSpace(capability) || !ComponentRegistry.KnownCapabilities.Contains(capability))
                    add("UNKNOWN_CAPABILITY", "$.compatibility.requiredCapabilities", "Capability không được đăng ký: " + (capability ?? "null"));
            }
        }
    }

    private static IEnumerable<string> PresentProps(UiNode node)
    {
        if (!string.IsNullOrEmpty(node.Title)) yield return "title";
        if (!string.IsNullOrEmpty(node.Label)) yield return "label";
        if (!string.IsNullOrEmpty(node.Icon)) yield return "icon";
        if (!string.IsNullOrEmpty(node.Style)) yield return "style";
        if (!string.IsNullOrEmpty(node.Action)) yield return "action";
        if (!string.IsNullOrEmpty(node.DataSource)) yield return "dataSource";
        if (!string.IsNullOrEmpty(node.RowKey)) yield return "rowKey";
        if (!string.IsNullOrEmpty(node.SelectionMode)) yield return "selectionMode";
        if (node.RequiresSelection) yield return "requiresSelection";
        if (node.StripedRows) yield return "stripedRows";
        if (node.Dense) yield return "dense";
        if (node.RendererHints != null && node.RendererHints.Count > 0) yield return "rendererHints";
        if (node.VisibleWhen != null) yield return "visibleWhen";
        if (node.Children != null && node.Children.Count > 0) yield return "children";
        if (node.Columns != null && node.Columns.Count > 0) yield return "columns";
    }

    private static void ValidateNode(
        UiPageDefinition def,
        UiNode node,
        string path,
        ComponentRegistry components,
        ApiContractCatalog contract,
        HashSet<string> nodeIds,
        Dictionary<string, HashSet<string>> sortableFields,
        Action<string, string, string> add)
    {
        if (node == null)
        {
            add("NODE_NULL", path, "Layout node là null.");
            return;
        }
        if (string.IsNullOrWhiteSpace(node.Type) || !components.TryGet(node.Type, out var descriptor))
        {
            add("COMPONENT_NOT_REGISTERED", path + ".type", "Layout component chưa đăng ký: " + (node.Type ?? "null"));
            descriptor = null!;
        }
        if (string.IsNullOrWhiteSpace(node.Id) || !nodeIds.Add(node.Id))
            add("NODE_ID_INVALID", path + ".id", "Node thiếu id hoặc trùng id: " + (node.Id ?? "null"));

        if (descriptor != null)
        {
            var allowed = new HashSet<string>(descriptor.AllowedProps, StringComparer.Ordinal);
            foreach (var prop in PresentProps(node))
            {
                if (!allowed.Contains(prop))
                    add("COMPONENT_PROP_NOT_ALLOWED", path + "." + prop, "Prop '" + prop + "' không được phép cho component '" + node.Type + "'.");
            }
        }

        ValidateRendererHints(node, path, descriptor!, add);
        ValidatePredicate(node.VisibleWhen, path + ".visibleWhen", contract, add);

        if (!string.IsNullOrWhiteSpace(node.Action))
        {
            if (def.Actions == null || !def.Actions.ContainsKey(node.Action))
                add("ACTION_NOT_FOUND", path + ".action", "Action không tồn tại: " + node.Action);
        }

        if (node.Type == "dataGrid")
        {
            if (string.IsNullOrWhiteSpace(node.DataSource) || def.DataSources == null ||
                !def.DataSources.TryGetValue(node.DataSource, out var ds) || ds == null || ds.Kind != "query")
            {
                add("DATA_SOURCE_INVALID", path + ".dataSource", "dataGrid trỏ tới dataSource không hợp lệ.");
            }
            else
            {
                var fieldSet = new HashSet<string>(ds.Fields ?? new List<string>(), StringComparer.Ordinal);
                ContractOperation? op = null;
                if (!string.IsNullOrWhiteSpace(ds.Operation) && contract.TryGetOperation(ds.Operation, out var found)) op = found;

                if (node.Columns == null || node.Columns.Count == 0)
                {
                    add("GRID_COLUMNS_REQUIRED", path + ".columns", "dataGrid phải có cột.");
                }
                else
                {
                    var seenColumns = new HashSet<string>(StringComparer.Ordinal);
                    var sortable = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < node.Columns.Count; i++)
                    {
                        var col = node.Columns[i];
                        var cpath = path + ".columns[" + i + "]";
                        if (col == null || string.IsNullOrWhiteSpace(col.Field))
                        {
                            add("GRID_COLUMN_FIELD_REQUIRED", cpath + ".field", "Cột thiếu field.");
                            continue;
                        }
                        if (!fieldSet.Contains(col.Field))
                            add("GRID_COLUMN_FIELD_NOT_IN_SOURCE", cpath + ".field", "Cột không nằm trong dataSource.fields: " + col.Field);
                        if (!seenColumns.Add(col.Field))
                            add("GRID_COLUMN_DUPLICATE", cpath + ".field", "Cột bị trùng field: " + col.Field);
                        if (op != null)
                        {
                            if (!op.Output.TryGetValue(col.Field, out var cf))
                                add("GRID_COLUMN_FIELD_NOT_IN_CONTRACT", cpath + ".field", "Cột '" + col.Field + "' không có trong output của operation " + ds.Operation + ".");
                            else
                            {
                                if (!ApiContractCatalog.IsColumnTypeCompatible(col.Type, cf))
                                    add("GRID_COLUMN_TYPE_MISMATCH", cpath + ".type", "Kiểu cột '" + (col.Type ?? "null") + "' không khớp kiểu contract '" + cf.Type + "' của field '" + col.Field + "'.");
                                if (col.Type == "enum")
                                {
                                    if (col.Options == null || col.Options.Count == 0)
                                        add("GRID_ENUM_OPTIONS_REQUIRED", cpath + ".options", "Cột enum phải có options.");
                                    else if (cf.Type == "enum")
                                    {
                                        foreach (var option in col.Options)
                                        {
                                            if (option != null && !string.IsNullOrEmpty(option.Value) && !cf.EnumValues.Contains(option.Value))
                                                add("ENUM_VALUE_NOT_IN_CONTRACT", cpath + ".options", "Option '" + option.Value + "' không có trong enum của contract cho field '" + col.Field + "'.");
                                        }
                                    }
                                }
                            }
                        }
                        if (col.Sortable) sortable.Add(col.Field);
                    }
                    if (!sortableFields.TryGetValue(node.DataSource ?? string.Empty, out var allSortable))
                    {
                        allSortable = new HashSet<string>(StringComparer.Ordinal);
                        sortableFields[node.DataSource ?? string.Empty] = allSortable;
                    }
                    foreach (var sortableField in sortable) allSortable.Add(sortableField);
                }
            }
        }

        if (node.Children != null)
        {
            for (int i = 0; i < node.Children.Count; i++)
            {
                ValidateNode(def, node.Children[i], path + ".children[" + i + "]", components, contract, nodeIds, sortableFields, add);
            }
        }
    }

    private static void ValidateRendererHints(
        UiNode node,
        string path,
        ComponentDescriptor descriptor,
        Action<string, string, string> add)
    {
        if (node.RendererHints == null || node.RendererHints.Count == 0) return;
        if (descriptor == null)
        {
            add("RENDERER_HINTS_NOT_ALLOWED", path + ".rendererHints", "Component chưa đăng ký nên không nhận rendererHints.");
            return;
        }
        foreach (var ns in node.RendererHints)
        {
            var nsPath = path + ".rendererHints." + ns.Key;
            if (string.IsNullOrWhiteSpace(ns.Key) || !descriptor.RendererHints.TryGetValue(ns.Key, out var keySchema))
            {
                add("UNKNOWN_RENDERER_HINT", nsPath, "Namespace hint '" + ns.Key + "' chưa được đăng ký cho component '" + node.Type + "'.");
                continue;
            }
            if (ns.Value == null) continue;
            foreach (var hint in ns.Value)
            {
                var hintPath = nsPath + "." + hint.Key;
                if (!keySchema.TryGetValue(hint.Key, out var expectedType))
                {
                    add("UNKNOWN_RENDERER_HINT_KEY", hintPath, "Hint '" + hint.Key + "' không nằm trong allowlist của namespace '" + ns.Key + "'.");
                    continue;
                }
                if (!ComponentRegistry.IsValidHintValue(expectedType, hint.Value))
                    add("INVALID_RENDERER_HINT_VALUE", hintPath, "Hint '" + hint.Key + "' phải có kiểu '" + expectedType + "' (giá trị: '" + (hint.Value ?? "null") + "').");
            }
        }
    }

    private static void ValidatePredicate(
        UiPredicate predicate,
        string path,
        ApiContractCatalog contract,
        Action<string, string, string> add)
    {
        if (predicate == null) return;
        var hasChild = false;
        if (!string.IsNullOrEmpty(predicate.Permission))
        {
            hasChild = true;
            if (!contract.KnownPermissions.Contains(predicate.Permission))
                add("UNKNOWN_PERMISSION", path + ".permission", "Permission trong visibleWhen không có trong contract: " + predicate.Permission);
        }
        if (predicate.All != null && predicate.All.Count > 0)
        {
            hasChild = true;
            for (int i = 0; i < predicate.All.Count; i++)
                ValidatePredicate(predicate.All[i], path + ".all[" + i + "]", contract, add);
        }
        if (predicate.Any != null && predicate.Any.Count > 0)
        {
            hasChild = true;
            for (int i = 0; i < predicate.Any.Count; i++)
                ValidatePredicate(predicate.Any[i], path + ".any[" + i + "]", contract, add);
        }
        if (predicate.Not != null)
        {
            hasChild = true;
            ValidatePredicate(predicate.Not, path + ".not", contract, add);
        }
        if (!hasChild)
            add("INVALID_PREDICATE", path, "Predicate phải có permission/all/any/not.");
    }
}
