using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Sdui.Contracts;

namespace SduiPoC.WinForms
{
    public sealed class SduiApiException : Exception
    {
        public int StatusCode { get; private set; }
        public string ErrorCode { get; private set; }
        public List<UiFieldError> FieldErrors { get; private set; }

        public bool IsNetworkError
        {
            get { return StatusCode == 0; }
        }

        public SduiApiException(int statusCode, string errorCode, string message, List<UiFieldError> fieldErrors = null)
            : base(message)
        {
            StatusCode = statusCode;
            ErrorCode = errorCode;
            FieldErrors = fieldErrors ?? new List<UiFieldError>();
        }
    }

    /// <summary>
    /// Client runtime dùng chung cho Desktop Renderer: gọi các endpoint BFF,
    /// gửi X-Demo-User (PoC) và cache UI Definition theo version + ETag.
    /// Tương thích .NET Framework 4.6.2 / C# 6.
    /// </summary>
    public sealed class SduiClient
    {
        private static readonly JsonSerializerSettings JsonSettings = CreateSettings();

        private readonly HttpClient _http;
        private readonly string _baseUrl;
        private readonly string _user;
        private readonly string _cacheDir;
        private readonly List<string> _components;
        private readonly List<string> _capabilities;

        public string BaseUrl { get { return _baseUrl; } }
        public string User { get { return _user; } }
        public string CacheDirectory { get { return _cacheDir; } }
        public bool LastDefinitionFromCache { get; private set; }

        // Hồ sơ runtime của renderer này (gửi kèm session để server chọn
        // phiên bản UI Definition tương thích - capability negotiation).
        public string Runtime { get; private set; }
        public string RuntimeVersion { get; private set; }
        // Chỉ dùng khi xem trước bản nháp (server yêu cầu quyền ui.preview).
        public string PreviewVersion { get; set; }

        public SduiClient(string baseUrl, string user)
        {
            _baseUrl = (string.IsNullOrEmpty(baseUrl) ? "http://localhost:5080" : baseUrl).TrimEnd('/');
            _user = string.IsNullOrEmpty(user) ? "admin" : user;
            Runtime = "winforms";
            RuntimeVersion = "1.1.0";
            _components = new List<string>
            {
                "page@1.0.0", "toolbar@1.0.0", "button@1.0.0", "dataGrid@1.1.0",
                "form@1.0.0", "textField@1.0.0", "lookUp@1.0.0", "select@1.0.0"
            };
            _capabilities = new List<string>
            {
                "grid.paging", "grid.sort", "grid.rowStyling", "form.validation", "form.lookup"
            };
            _http = new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(30);
            _cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SduiPoC",
                "cache");
            Directory.CreateDirectory(_cacheDir);
        }

        private static JsonSerializerSettings CreateSettings()
        {
            var settings = new JsonSerializerSettings();
            // camelCase cho property, nhưng KHÔNG đổi key của Dictionary (action/form/dataSource id).
            settings.ContractResolver = new DefaultContractResolver
            {
                NamingStrategy = new CamelCaseNamingStrategy
                {
                    ProcessDictionaryKeys = false,
                    OverrideSpecifiedNames = false
                }
            };
            settings.NullValueHandling = NullValueHandling.Ignore;
            return settings;
        }

        // -----------------------------------------------------------------
        // Session
        // -----------------------------------------------------------------
        public async Task<PageSessionResponse> GetSessionAsync(string pageId)
        {
            var query = new StringBuilder();
            AppendQuery(query, "runtime", Runtime);
            AppendQuery(query, "runtimeVersion", RuntimeVersion);
            AppendQuery(query, "components", string.Join(",", _components.ToArray()));
            AppendQuery(query, "capabilities", string.Join(",", _capabilities.ToArray()));
            if (!string.IsNullOrEmpty(PreviewVersion))
            {
                AppendQuery(query, "preview", PreviewVersion);
            }
            var path = "/api/ui/session/" + Uri.EscapeDataString(pageId) +
                (query.Length > 0 ? "?" + query : string.Empty);
            var result = await SendAsync(HttpMethod.Get, path, null, null).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return JsonConvert.DeserializeObject<PageSessionResponse>(result.Body, JsonSettings);
            }
            throw BuildException(result);
        }

        private static void AppendQuery(StringBuilder builder, string key, string value)
        {
            if (builder.Length > 0) builder.Append('&');
            builder.Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(value ?? string.Empty));
        }

        public void SaveSessionCache(PageSessionResponse session)
        {
            if (session == null) return;
            try
            {
                File.WriteAllText(SessionCachePath(session.PageId), JsonConvert.SerializeObject(session, JsonSettings), Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public PageSessionResponse ReadSessionCache(string pageId)
        {
            try
            {
                var path = SessionCachePath(pageId);
                if (!File.Exists(path)) return null;
                return JsonConvert.DeserializeObject<PageSessionResponse>(File.ReadAllText(path, Encoding.UTF8), JsonSettings);
            }
            catch (Exception)
            {
                return null;
            }
        }

        // -----------------------------------------------------------------
        // UI Definition: ETag/304 + cache đĩa theo (pageId, version)
        // -----------------------------------------------------------------
        public async Task<UiPageDefinition> GetDefinitionAsync(PageSessionResponse session)
        {
            LastDefinitionFromCache = false;
            var jsonPath = DefinitionJsonPath(session.PageId, session.Version);
            var etagPath = jsonPath + ".etag";
            // Cache lỗi/khoá/không đúng version phải được coi là cache miss,
            // không được ném IOException/JsonException ra ngoài làm sập luồng UI.
            var cachedJson = TryReadText(jsonPath);
            var cachedEtag = TryReadText(etagPath);
            if (cachedEtag != null) cachedEtag = cachedEtag.Trim();
            var cachedDef = TryDeserializeCachedDefinition(cachedJson, session);

            var headers = new Dictionary<string, string>();
            if (cachedDef != null && !string.IsNullOrEmpty(cachedEtag) && cachedEtag == session.DefinitionEtag)
            {
                headers["If-None-Match"] = cachedEtag;
            }

            HttpResult result;
            try
            {
                result = await SendAsync(HttpMethod.Get, session.DefinitionUrl, null, headers).ConfigureAwait(false);
            }
            catch (SduiApiException ex)
            {
                if (ex.IsNetworkError && cachedDef != null)
                {
                    LastDefinitionFromCache = true;
                    return cachedDef;
                }
                throw;
            }

            if (result.StatusCode == 304)
            {
                if (cachedDef != null)
                {
                    // 304 = cache còn hợp lệ (server vẫn liên lạc được), KHÔNG phải offline.
                    return cachedDef;
                }
                // Server trả 304 nhưng cache đã hỏng: tải lại toàn bộ không kèm If-None-Match.
                result = await SendAsync(HttpMethod.Get, session.DefinitionUrl, null, new Dictionary<string, string>()).ConfigureAwait(false);
            }
            if (!result.IsSuccess)
            {
                throw BuildException(result);
            }

            var definition = JsonConvert.DeserializeObject<UiPageDefinition>(result.Body, JsonSettings);
            if (definition == null)
            {
                throw new SduiApiException(result.StatusCode, "INVALID_DEFINITION", "UI Definition không hợp lệ.");
            }
            try
            {
                File.WriteAllText(jsonPath, result.Body, Encoding.UTF8);
                File.WriteAllText(etagPath, session.DefinitionEtag ?? string.Empty, Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return definition;
        }

        private static string TryReadText(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static UiPageDefinition TryDeserializeCachedDefinition(string json, PageSessionResponse session)
        {
            if (string.IsNullOrEmpty(json) || session == null) return null;
            try
            {
                var definition = JsonConvert.DeserializeObject<UiPageDefinition>(json, JsonSettings);
                if (definition == null || definition.Layout == null) return null;
                if (!string.Equals(definition.Id, session.PageId, StringComparison.Ordinal)) return null;
                if (!string.Equals(definition.Version, session.Version, StringComparison.Ordinal)) return null;
                return definition;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public UiPageDefinition ReadCachedDefinition(PageSessionResponse session)
        {
            var json = TryReadText(DefinitionJsonPath(session.PageId, session.Version));
            return TryDeserializeCachedDefinition(json, session);
        }

        // -----------------------------------------------------------------
        // Runtime endpoints
        // -----------------------------------------------------------------
        public async Task<QueryResponse> QueryAsync(string pageId, string dataSource, QueryRequest request)
        {
            var path = "/api/ui/runtime/query/" + Uri.EscapeDataString(pageId) + "/" + Uri.EscapeDataString(dataSource);
            var result = await SendAsync(HttpMethod.Post, path, request, null).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return JsonConvert.DeserializeObject<QueryResponse>(result.Body, JsonSettings);
            }
            throw BuildException(result);
        }

        public async Task<LookupResponse> LookupAsync(string pageId, string dataSource, string definitionVersion = null)
        {
            var path = "/api/ui/runtime/lookup/" + Uri.EscapeDataString(pageId) + "/" + Uri.EscapeDataString(dataSource);
            if (!string.IsNullOrEmpty(definitionVersion))
            {
                path += "?version=" + Uri.EscapeDataString(definitionVersion);
            }
            var result = await SendAsync(HttpMethod.Post, path, null, null).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return JsonConvert.DeserializeObject<LookupResponse>(result.Body, JsonSettings);
            }
            throw BuildException(result);
        }

        public async Task<ActionResponse> ActionAsync(string pageId, string actionId, ActionRequest request)
        {
            var path = "/api/ui/runtime/actions/" + Uri.EscapeDataString(pageId) + "/" + Uri.EscapeDataString(actionId);
            var result = await SendAsync(HttpMethod.Post, path, request, null).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return JsonConvert.DeserializeObject<ActionResponse>(result.Body, JsonSettings);
            }
            throw BuildException(result);
        }

        // -----------------------------------------------------------------
        // Nội bộ
        // -----------------------------------------------------------------
        private async Task<HttpResult> SendAsync(HttpMethod method, string path, object body, Dictionary<string, string> extraHeaders)
        {
            using (var request = new HttpRequestMessage(method, _baseUrl + path))
            {
                request.Headers.TryAddWithoutValidation("X-Demo-User", _user);
                if (extraHeaders != null)
                {
                    foreach (var header in extraHeaders)
                    {
                        request.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    }
                }
                if (body != null)
                {
                    var json = JsonConvert.SerializeObject(body, JsonSettings);
                    request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                }

                HttpResponseMessage response;
                try
                {
                    response = await _http.SendAsync(request).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    throw new SduiApiException(0, "NETWORK_ERROR", "Không kết nối được máy chủ: " + ex.Message);
                }

                using (response)
                {
                    var text = response.Content != null
                        ? await response.Content.ReadAsStringAsync().ConfigureAwait(false)
                        : string.Empty;
                    return new HttpResult { StatusCode = (int)response.StatusCode, Body = text };
                }
            }
        }

        private static SduiApiException BuildException(HttpResult result)
        {
            try
            {
                var envelope = JsonConvert.DeserializeObject<ErrorEnvelope>(result.Body, JsonSettings);
                if (envelope != null && envelope.Error != null)
                {
                    return new SduiApiException(
                        result.StatusCode,
                        envelope.Error.Code ?? "ERROR",
                        envelope.Error.Message ?? ("Lỗi máy chủ (" + result.StatusCode + ")."),
                        envelope.Error.FieldErrors);
                }
            }
            catch (JsonException) { }
            return new SduiApiException(result.StatusCode, "HTTP_" + result.StatusCode, "Lỗi máy chủ (" + result.StatusCode + ").");
        }

        private string SessionCachePath(string pageId)
        {
            var suffix = string.IsNullOrEmpty(PreviewVersion) ? string.Empty : "-preview-" + Sanitize(PreviewVersion);
            return Path.Combine(_cacheDir, "session-" + Sanitize(pageId) + "-" + Sanitize(_user) + suffix + ".json");
        }

        private string DefinitionJsonPath(string pageId, string version)
        {
            return Path.Combine(_cacheDir, "definition-" + Sanitize(pageId) + "-" + Sanitize(version) + ".json");
        }

        private static string Sanitize(string value)
        {
            if (string.IsNullOrEmpty(value)) return "empty";
            var builder = new StringBuilder(value.Length);
            foreach (var ch in value)
            {
                builder.Append(char.IsLetterOrDigit(ch) || ch == '.' || ch == '-' || ch == '_' ? ch : '_');
            }
            return builder.ToString();
        }

        private sealed class ErrorEnvelope
        {
            public UiActionError Error { get; set; }
        }

        private sealed class HttpResult
        {
            public int StatusCode { get; set; }
            public string Body { get; set; }

            public bool IsSuccess
            {
                get { return StatusCode >= 200 && StatusCode < 300; }
            }
        }
    }
}
