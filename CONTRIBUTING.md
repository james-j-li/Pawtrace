# Contributing to Pawtrace

Thanks for helping. Pawtrace is MIT licensed and open to everyone. Small pull requests need no
issue first; for a new component or a public API change, open an issue so the design can be agreed.

## Set up

You need the .NET SDK 10.0.303 or later (pinned with NetWasm.Sdk in `global.json`), and Node 22 with
Playwright for the browser checks. BlaizioNw comes from NuGet; its source is also a submodule, which
the styles build reads:

```sh
git clone --recurse-submodules https://github.com/james-j-li/pawtrace
cd pawtrace
# in an existing clone: git submodule update --init external/blaizio-netwasm
```

`UseBlaizioSource` (in `Directory.Build.props`, default `false`) builds against the submodule's source
instead of the packages: pass `-p:UseBlaizioSource=true` for work that needs an unreleased BlaizioNw
change.

## Run what CI runs

```sh
dotnet build Pawtrace.slnx
dotnet test tests/Pawtrace.Tests --no-build
dotnet test tests/Pawtrace.AgUi.Tests --no-build   # starts the server sample in-process
dotnet publish site -c Release -o artifacts/site && cp artifacts/site/index.html artifacts/site/404.html
for t in tests/e2e/*.mjs; do [ "${t##*/}" = serve.mjs ] || node "$t" artifacts/site; done   # needs playwright
```

`tests/e2e/live.mjs` starts the server sample with `dotnet run --no-build` (so `dotnet` must be on the
`PATH`, and the solution built), or uses the agent at `AGENT_URL` when that is set.

After changing classes in `src/Pawtrace` or `site/`, rebuild the stylesheets and commit them:

```sh
cd styles && pnpm install && pnpm build
```

## Rules

- Theme tokens only (`bg-card`, `text-muted-foreground`, `border-border`, `text-primary`,
  `text-destructive`, ...): no hard-coded colours. Everything must look right in Nova and Nova Calm,
  light and dark, on a desktop and on a 390px phone.
- Class strings are literals, so Tailwind finds them.
- No reflection: NetWasm compiles ahead of time.
- Logic that can be tested without a DOM (mapping a run to the flow, layout, replay) lives apart from
  rendering and has unit tests. Behaviour that needs a browser gets a check in `tests/e2e/`.
- Motion stops under `prefers-reduced-motion`; colour is never the only signal.
