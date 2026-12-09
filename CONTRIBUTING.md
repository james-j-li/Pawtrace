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

`UseBlaizioSource` (in `Directory.Build.props`, default `false`) builds against BlaizioNw's source
instead of the packages: pass `-p:UseBlaizioSource=true` for work that needs an unreleased BlaizioNw
change. The source is the repository at `BlaizioSourceRoot`, by default the submodule
(`external/blaizio-netwasm/`); `-p:BlaizioSourceRoot=../blaizio-netwasm/` uses a clone beside this one.

## The demos in another site

The scripted demos are a library of their own, `samples/Pawtrace.Demos` (not packed):
`SupportAgentDemo.Render(options)` (the agent flow demo) and `DataAnalystDemo.Render(options)` ("Ask
your data") each return the chat beside the debugger, which fills the box it is placed in;
`AiUsageDemo.Render(options)` returns the AI usage page over 100,000 runs made in the browser, plus the
runs the other two record into `DemoOptions.RunStore` (`UsageData.Store` by default). `DemoOptions`
says how: `FullHeight` (the demo is the page, or `false`: it is embedded under the page's own `h1`),
`HowItWorksHref` (a route or an absolute URL for the note's link; none by default), `Fast`,
`Breakpoint` (where chat and flow sit side by side), `ChatSize` and `ChatMaxWidth` (0 for a demo in a
content area narrower than the screen), `OnPaneChange`, `RunStore`. This site's `/flow`, `/data` and `/usage` are
three such hosts; BlaizioNw's website is another, with Pawtrace as a submodule in its `external/pawtrace`.

A host that has BlaizioNw's source itself builds Pawtrace against it, so that one BlaizioNw is compiled:
a `pawtrace.host.props` in any folder above Pawtrace's is imported by Pawtrace's `Directory.Build.props`
before anything else, and sets

```xml
<Project>
  <PropertyGroup>
    <UseBlaizioSource>true</UseBlaizioSource>
    <BlaizioSourceRoot>$(MSBuildThisFileDirectory)../</BlaizioSourceRoot>  <!-- the host's root -->
  </PropertyGroup>
</Project>
```

Its site then references `src/Pawtrace`, `src/Pawtrace.Views` and `samples/Pawtrace.Demos` as projects
(Pawtrace's own submodule need not be checked out). For the styles, its Tailwind input imports
Pawtrace's after BlaizioNw's; `styles/pawtrace.source.css` brings Pawtrace's rules and the `@source`
lines for its components, views and demos:

```css
@import "<blaizio-netwasm>/styles/input.css";
@import "<pawtrace>/styles/pawtrace.source.css";
```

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
- On a touch screen (`pointer-coarse:`) every control of the components and the demos is at least 44px
  in both directions.
