// A run store on a server: the AI usage page asks it over HTTP, and the browser's recorder posts each
// finished run to it. The endpoints (docs/usage.md; the server sample answers them, backed by an
// InMemoryChatRunStore):
//   POST {base}                  a run (ChatRunRecord JSON)                  -> 2xx
//   GET  {base}?{query}          a page: {"items":[...],"total":n}
//   GET  {base}/summary?{query}&bucket=day&offset=60    a ChatUsageSummary
//   GET  {base}/facets           {"count":n,"first":..,"last":..,"models":[..],"agents":[..]}
//   GET  {base}/{id}             one run with its steps, or 404
// {query} is ChatRunJson.ToQueryString (from, to, model, agent, outcome, text, sort, desc, skip, take).
using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Pawtrace.Usage;

namespace Pawtrace.AgUi;

/// <summary>An <see cref="IChatRunStore"/> that keeps and queries runs on a server over HTTP.</summary>
public sealed class HttpChatRunStore : IChatRunStore
{
    private readonly HttpClient _http;
    private readonly string _base;
    private readonly AgUiOptions? _options;

    /// <param name="http">The client to send with.</param>
    /// <param name="baseUrl">Where the runs are: "http://localhost:5179/runs".</param>
    /// <param name="options">The agent's options, for their headers and access token (optional).</param>
    public HttpChatRunStore(HttpClient http, string baseUrl, AgUiOptions? options = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _base = string.IsNullOrWhiteSpace(baseUrl) ? throw new ArgumentException("The runs' address is required.", nameof(baseUrl)) : baseUrl.TrimEnd('/');
        _options = options;
    }

    /// <summary>Raised after a run was saved through this store.</summary>
    public event Action? Changed;

    public async Task SaveAsync(ChatRunRecord record, CancellationToken ct = default)
    {
        if (record is null)
        {
            throw new ArgumentNullException(nameof(record));
        }

        using var content = new StringContent(ChatRunJson.Write(record), Encoding.UTF8, "application/json");
        await SendAsync(HttpMethod.Post, _base, content, ct).ConfigureAwait(false);
        Changed?.Invoke();
    }

    public async Task<ChatRunRecord?> GetAsync(string id, CancellationToken ct = default)
    {
        var json = await SendAsync(HttpMethod.Get, _base + "/" + Uri.EscapeDataString(id ?? ""), null, ct, allowNotFound: true).ConfigureAwait(false);
        return json is null ? null : ChatRunJson.ReadRecord(json);
    }

    public async Task<ChatRunPage> QueryAsync(ChatRunQuery query, CancellationToken ct = default)
    {
        var json = await SendAsync(HttpMethod.Get, _base + "?" + ChatRunJson.ToQueryString(query), null, ct).ConfigureAwait(false);
        return ChatRunJson.ReadPage(json!);
    }

    public async Task<ChatUsageSummary> SummarizeAsync(ChatRunQuery query, ChatUsageBucket bucket, TimeSpan offset = default, CancellationToken ct = default)
    {
        var url = _base + "/summary?" + ChatRunJson.ToQueryString(query) + "&" + ChatRunJson.ToQueryString(bucket, offset);
        var json = await SendAsync(HttpMethod.Get, url, null, ct).ConfigureAwait(false);
        return ChatRunJson.ReadSummary(json!);
    }

    public async Task<ChatRunFacets> FacetsAsync(CancellationToken ct = default)
    {
        var json = await SendAsync(HttpMethod.Get, _base + "/facets", null, ct).ConfigureAwait(false);
        return ChatRunJson.ReadFacets(json!);
    }

    // Sends a request and returns the body (null for a 404 when allowed); throws AgUiConnectionException
    // when the server cannot be reached or answers with an error.
    private async Task<string?> SendAsync(HttpMethod method, string url, HttpContent? content, CancellationToken ct, bool allowNotFound = false)
    {
        using var message = new HttpRequestMessage(method, url) { Content = content };
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (_options is not null)
        {
            foreach (var header in _options.Headers)
            {
                message.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            if (_options.AccessToken is { } token && await token(ct).ConfigureAwait(false) is { Length: > 0 } bearer)
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            }
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(message, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new AgUiConnectionException(url, ex);
        }

        using (response)
        {
            if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new AgUiConnectionException(url, (int)response.StatusCode, response.ReasonPhrase);
            }

            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
    }
}
