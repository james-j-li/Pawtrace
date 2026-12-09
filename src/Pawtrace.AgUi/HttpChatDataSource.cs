// Datasets from the agent's server: GET {base}/{id} answers the typed-column JSON of ChatDatasetJson (see
// docs/views.md). The server sample serves its datasets at /datasets/{id}. Each dataset is fetched once
// and kept; a failed fetch is tried again on the next request.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Pawtrace.Data;

namespace Pawtrace.AgUi;

/// <summary>An <see cref="IChatDataSource"/> that loads datasets over HTTP, as typed-column JSON.</summary>
public sealed class HttpChatDataSource : IChatDataSource
{
    private readonly HttpClient _http;
    private readonly string _base;
    private readonly AgUiOptions? _options;
    private readonly object _gate = new();
    private readonly Dictionary<string, Task<ChatDataset>> _loaded = new(StringComparer.Ordinal);

    /// <param name="http">The client to fetch with.</param>
    /// <param name="baseUrl">Where the datasets are: "http://localhost:5179/datasets" fetches http://localhost:5179/datasets/{id}.</param>
    /// <param name="options">The agent's options, for their headers and access token (optional).</param>
    public HttpChatDataSource(HttpClient http, string baseUrl, AgUiOptions? options = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _base = string.IsNullOrWhiteSpace(baseUrl) ? throw new ArgumentException("The datasets' address is required.", nameof(baseUrl)) : baseUrl.TrimEnd('/') + "/";
        _options = options;
    }

    public Task<ChatDataset> GetAsync(string id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return Task.FromException<ChatDataset>(new ChatDatasetNotFoundException(id ?? ""));
        }

        lock (_gate)
        {
            if (_loaded.TryGetValue(id, out var task) && !task.IsFaulted && !task.IsCanceled)
            {
                return task;
            }

            task = Fetch(id, ct);
            _loaded[id] = task;
            return task;
        }
    }

    private async Task<ChatDataset> Fetch(string id, CancellationToken ct)
    {
        var url = _base + Uri.EscapeDataString(id);
        using var message = new HttpRequestMessage(HttpMethod.Get, url);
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
            response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new AgUiConnectionException(url, ex);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new ChatDatasetNotFoundException(id);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new AgUiConnectionException(url, (int)response.StatusCode, response.ReasonPhrase);
            }

            using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            var dataset = await ChatDatasetJson.ReadAsync(stream, id, ct).ConfigureAwait(false);
            return dataset.Id == id ? dataset : new ChatDataset(id, dataset.Columns, dataset.Title);
        }
    }
}
