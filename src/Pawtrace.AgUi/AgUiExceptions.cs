using System;
using System.Net.Http;

namespace Pawtrace.AgUi;

/// <summary>
/// The agent could not be reached, or answered with an error status. Its message says what to check;
/// the chat shows it on the reply.
/// </summary>
public sealed class AgUiConnectionException : Exception
{
    public AgUiConnectionException(string endpoint, HttpRequestException inner)
        : base($"Can't reach the agent at {endpoint}. Check that the server is running and that it allows this site's origin (CORS).", inner)
    {
        Endpoint = endpoint;
    }

    public AgUiConnectionException(string endpoint, int statusCode, string? reason)
        : base($"The agent at {endpoint} answered {statusCode} {reason}. Check the address and the server's log.".Replace("  ", " "))
    {
        Endpoint = endpoint;
        StatusCode = statusCode;
    }

    /// <summary>The URL that was called.</summary>
    public string Endpoint { get; }

    /// <summary>The HTTP status, when the server answered.</summary>
    public int? StatusCode { get; }
}

/// <summary>The agent reported that the run failed (AG-UI's RUN_ERROR).</summary>
public sealed class AgUiRunException : Exception
{
    public AgUiRunException(string? message, string? code)
        : base(string.IsNullOrWhiteSpace(message) ? "The agent failed." : message)
    {
        Code = code;
    }

    /// <summary>The error code the agent sent, if any.</summary>
    public string? Code { get; }
}
