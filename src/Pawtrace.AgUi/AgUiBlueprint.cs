using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Pawtrace.AgUi;

/// <summary>Loads an agent's blueprint from its server, so the flow view draws the agent that really runs.</summary>
public static class AgUiBlueprint
{
    /// <summary>
    /// GETs <paramref name="url"/> (for the server sample, <c>http://localhost:5179/blueprint</c>) and
    /// reads it with <see cref="AgentBlueprint.FromJson"/>. Throws <see cref="AgUiConnectionException"/>
    /// when the server cannot be reached or answers with an error, and <see cref="FormatException"/> when
    /// the answer is not a Pawtrace blueprint.
    /// </summary>
    public static async Task<AgentBlueprint> LoadAsync(HttpClient http, string url, CancellationToken cancellationToken = default)
    {
        if (http is null)
        {
            throw new ArgumentNullException(nameof(http));
        }

        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new AgUiConnectionException(url, ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new AgUiConnectionException(url, (int)response.StatusCode, response.ReasonPhrase);
            }

            return AgentBlueprint.FromJson(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        }
    }
}
