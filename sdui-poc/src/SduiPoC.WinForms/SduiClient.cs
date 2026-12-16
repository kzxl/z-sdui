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

        public string BaseUrl { get { return _baseUrl; } }
        public string User { get { return _user; } }
        public string CacheDirectory { get { return _cacheDir; } }
        public bool LastDefinitionFromCache { get; private set; }

        public SduiClient(string baseUrl, string user)
        {
            _baseUrl = (string.IsNullOrEmpty(baseUrl) ? "http://localhost:5080" : baseUrl).TrimEnd('/');
            _user = string.IsNullOrEmpty(user) ? "admin" : user;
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
            var result = await SendAsync(HttpMethod.Get, "/api/ui/session/" + Uri.EscapeDataString(pageId), null, null).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return JsonConvert.DeserializeObject<PageSessionResponse>(result.Body, JsonSettings);
            }
            throw BuildException(result);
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
            var cachedJson = File.Exists(jsonPath) ? File.ReadAllText(jsonPath, Encoding.UTF8) : null;
            var cachedEtag = File.Exists(etagPath) ? File.ReadAllText(etagPath, Encoding.UTF8).Trim() : null;

            var headers = new Dictionary<string, string>();
            if (cachedJson != null && !string.IsNullOrEmpty(cachedEtag) && cachedEtag == session.DefinitionEtag)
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
                if (ex.IsNetworkError && cachedJson != null)
                {
                    LastDefinitionFromCache = true;
                    return JsonConvert.DeserializeObject<UiPageDefinition>(cachedJson, JsonSettings);
                }
                throw;
            }

            if (result.StatusCode == 304 && cachedJson != null)
            {
                // 304 = cache còn hợp lệ (server vẫn liên lạc được), KHÔNG phải offline.
                return JsonConvert.DeserializeObject<UiPageDefinition>(cachedJson, JsonSettings);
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

        public UiPageDefinition ReadCachedDefinition(PageSessionResponse session)
        {
            try
            {
                var path = DefinitionJsonPath(session.PageId, session.Version);
                if (!File.Exists(path)) return null;
                return JsonConvert.DeserializeObject<UiPageDefinition>(File.ReadAllText(path, Encoding.UTF8), JsonSettings);
            }
            catch (Exception)
            {
                return null;
            }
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

        public async Task<LookupResponse> LookupAsync(string pageId, string dataSource)
        {
            var path = "/api/ui/runtime/lookup/" + Uri.EscapeDataString(pageId) + "/" + Uri.EscapeDataString(dataSource);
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
            var request = new HttpRequestMessage(method, _baseUrl + path);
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
            return Path.Combine(_cacheDir, "session-" + Sanitize(pageId) + "-" + Sanitize(_user) + ".json");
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
