using System;
using System.Collections.Generic;

namespace Sdui.Contracts
{
    // ---------------------------------------------------------------------
    // UI Definition (declarative, renderer-independent).
    // No C#, JavaScript, SQL or executable expressions are allowed in it.
    // ---------------------------------------------------------------------

    public class UiPageDefinition
    {
        public string SchemaVersion { get; set; }
        public string Id { get; set; }
        public string Version { get; set; }
        public string Module { get; set; }
        public string Title { get; set; }
        public string RequiredPermission { get; set; }
        public UiCompatibility Compatibility { get; set; }
        public Dictionary<string, UiDataSource> DataSources { get; set; }
        public UiNode Layout { get; set; }
        public Dictionary<string, UiFormDefinition> Forms { get; set; }
        public Dictionary<string, UiActionDefinition> Actions { get; set; }
    }

    public class UiCompatibility
    {
        public Dictionary<string, string> MinRuntime { get; set; }
        public List<UiComponentRequirement> RequiredComponents { get; set; }
        public List<string> RequiredCapabilities { get; set; }
    }

    public class UiComponentRequirement
    {
        public string Name { get; set; }
        public string MinVersion { get; set; }
    }

    public class UiDataSource
    {
        public string Kind { get; set; }
        public string Operation { get; set; }
        public string Mode { get; set; }
        public int PageSize { get; set; }
        public int MaxPageSize { get; set; }
        public List<UiSort> DefaultSort { get; set; }
        public List<string> Fields { get; set; }
        public string ValueField { get; set; }
        public string TextField { get; set; }
    }

    public class UiSort
    {
        public string Field { get; set; }
        public string Direction { get; set; }
    }

    public class UiNode
    {
        public string Type { get; set; }
        public string Id { get; set; }
        public string Title { get; set; }
        public string Label { get; set; }
        public string Icon { get; set; }
        public string Style { get; set; }
        public string Action { get; set; }
        public string DataSource { get; set; }
        public string RowKey { get; set; }
        public string SelectionMode { get; set; }
        public bool RequiresSelection { get; set; }
        // Semantic props shared by every renderer (not control-specific property names).
        public bool StripedRows { get; set; }
        public bool Dense { get; set; }
        // Deep, renderer-specific configuration in an isolated namespace
        // (for example "web", "winforms", "devexpress"). Values are strings in the
        // PoC transport and are parsed/validated using the component registry.
        public Dictionary<string, Dictionary<string, string>> RendererHints { get; set; }
        public UiPredicate VisibleWhen { get; set; }
        public List<UiNode> Children { get; set; }
        public List<UiColumn> Columns { get; set; }
    }

    public class UiColumn
    {
        public string Field { get; set; }
        public string Label { get; set; }
        public string Type { get; set; }
        public int Width { get; set; }
        public bool Sortable { get; set; }
        public string Format { get; set; }
        public List<UiOption> Options { get; set; }
    }

    public class UiFormDefinition
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public List<UiFormField> Fields { get; set; }
    }

    public class UiFormField
    {
        public string Field { get; set; }
        public string Label { get; set; }
        public string Component { get; set; }
        public bool Required { get; set; }
        public bool ReadOnlyOnEdit { get; set; }
        public string Placeholder { get; set; }
        public string DataSource { get; set; }
        public string ValueField { get; set; }
        public string TextField { get; set; }
        public int Span { get; set; }
        public List<UiOption> Options { get; set; }
        public List<UiValidator> Validators { get; set; }
    }

    public class UiOption
    {
        public string Value { get; set; }
        public string Label { get; set; }
    }

    public class UiValidator
    {
        public string Rule { get; set; }
        public string Value { get; set; }
        public string Message { get; set; }
    }

    public class UiActionDefinition
    {
        public string Type { get; set; }
        public string Operation { get; set; }
        public string Form { get; set; }
        public string Mode { get; set; }
        public bool LoadRecord { get; set; }
        public string Permission { get; set; }
        public string SubmitAction { get; set; }
        public UiConfirm Confirm { get; set; }
        public UiOnSuccess OnSuccess { get; set; }
    }

    public class UiConfirm
    {
        public string Title { get; set; }
        public string Message { get; set; }
    }

    public class UiOnSuccess
    {
        public bool CloseForm { get; set; }
        public List<string> Refresh { get; set; }
    }

    // Structured predicate only; there is no "expression" or "script" field.
    public class UiPredicate
    {
        public string Permission { get; set; }
        public List<UiPredicate> All { get; set; }
        public List<UiPredicate> Any { get; set; }
        public UiPredicate Not { get; set; }
    }

    // ---------------------------------------------------------------------
    // Runtime protocol DTOs (Web Renderer and WinForms Renderer share these).
    // Values are strings in the PoC to keep the contract simple. Production
    // actions should use typed request/response DTOs per operation.
    // ---------------------------------------------------------------------

    public class PageSessionResponse
    {
        public string PageId { get; set; }
        public string Version { get; set; }
        public string DefinitionEtag { get; set; }
        public string DefinitionUrl { get; set; }
        public List<string> EffectivePermissions { get; set; }
        public string UserId { get; set; }
        public string UserDisplayName { get; set; }
        // "stable" for a published version, "preview" for an explicit preview draft.
        public string Channel { get; set; }
    }

    public class QueryRequest
    {
        public string DefinitionVersion { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        public string SortField { get; set; }
        public string SortDirection { get; set; }
    }

    public class QueryResponse
    {
        public string DefinitionVersion { get; set; }
        public List<Dictionary<string, string>> Items { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int TotalCount { get; set; }
        public int TotalPages { get; set; }
    }

    public class LookupItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    public class LookupResponse
    {
        public string DataSource { get; set; }
        public List<LookupItem> Items { get; set; }
    }

    public class ActionRequest
    {
        public string DefinitionVersion { get; set; }
        public string RecordId { get; set; }
        public Dictionary<string, string> Payload { get; set; }
        public string RowVersion { get; set; }
        public string IdempotencyKey { get; set; }
    }

    public class ActionResponse
    {
        public bool Ok { get; set; }
        public Dictionary<string, string> Record { get; set; }
        public string RowVersion { get; set; }
        public List<string> Refresh { get; set; }
        public string Message { get; set; }
        public List<string> EffectivePermissions { get; set; }
        public UiActionError Error { get; set; }
    }

    public class UiActionError
    {
        public string Code { get; set; }
        public string Message { get; set; }
        public List<UiFieldError> FieldErrors { get; set; }
    }

    public class UiFieldError
    {
        public string Field { get; set; }
        public string Message { get; set; }
    }
}
