# Spike: Microsoft's `AGUI.Client` inside NetWasm

**Question.** Can the browser side use the AG-UI .NET client from the AG-UI project
(`AGUI.Client` on NuGet, the client half of the SDK that Microsoft Agent Framework's
`Microsoft.Agents.AI.Hosting.AGUI.AspNetCore` builds on) instead of a parser of our own?

**Date and versions.** 2026-12-09. `AGUI.Client` 1.0.1 (depends on `AGUI.Abstractions` 1.0.1,
`AGUI.Formatting` 1.0.1 and `Microsoft.Extensions.AI` 10.6.0), NetWasm.Sdk 0.16.0, .NET SDK 10.0.404.

**What was tried.** A package reference to `AGUI.Client` in `site/Pawtrace.Site.csproj` and a few
lines that create an `AGUIChatClient(new AGUIChatClientOptions(http, endpoint))` and stream
`GetStreamingResponseAsync(...)`, then `dotnet publish site -c Release`.

**Result: it does not compile under NetWasm.** The NetWasm compiler stops with

```
error NW1004: type identity '[System.Text.Json]System.Text.Json.Schema.JsonSchemaExporterContext' was not found
[package Microsoft.Extensions.AI.Abstractions 10.6.0; lib/net10.0/Microsoft.Extensions.AI.Abstractions.dll]
```

`Microsoft.Extensions.AI.Abstractions` (which `AGUI.Client` needs for its `IChatClient`) uses
`System.Text.Json.Schema`, which NetWasm's framework (`NetWasm.App`) does not have. Referencing a
newer `System.Text.Json` package does not help: NetWasm binds to its own framework assembly. So the
client could not be run in the browser either.

**Decision.** `Pawtrace.AgUi` has its own small server-sent-events reader and AG-UI event model,
serialized with a source-generated `System.Text.Json` context (no reflection). It is tested against
the real wire output of Agent Framework's AG-UI server (see `tests/Pawtrace.AgUi.Tests`). Worth
trying again when NetWasm ships `System.Text.Json.Schema` or `AGUI.Client` drops the
`Microsoft.Extensions.AI` dependency.
