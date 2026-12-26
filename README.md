# AspireC4.Hosting

[![NuGet version](https://img.shields.io/nuget/v/AspireC4.Hosting.svg)](https://www.nuget.org/packages/AspireC4.Hosting)
[![Release](https://github.com/purview-dev/aspirec4/actions/workflows/release.yml/badge.svg)](https://github.com/purview-dev/aspirec4/actions/workflows/release.yml)

**AspireC4.Hosting** is an [Aspire](https://learn.microsoft.com/en-us/dotnet/aspire/) extension library that generates live [LikeC4](https://likec4.dev) diagrams from the Aspire resource graph — and, opt-in, a live **Entity Framework Core ER diagram** of your `DbContext` types beside it.

**Documentation:** [AspireC4 documentation](https://purview.dev/docs/aspirec4/)

## Packages

| Package | Install into | Purpose |
| --- | --- | --- |
| [`AspireC4.Hosting`](src/src/AspireC4/README.md) | AppHost | The LikeC4 architecture diagram |
| [`AspireC4.Hosting.EntityFrameworkCore`](src/src/EntityFrameworkCore/README.md) | AppHost | An ER diagram of your EF Core `DbContext` types |
| [`AspireC4.EntityFrameworkCore`](src/src/EntityFrameworkCore.Analyzers/README.md) | The project declaring a `DbContext` (optional) | Captures fluent configuration for the ER diagram |
| [`AspireC4.EntityFrameworkCore.ModelDump`](src/src/EntityFrameworkCore.ModelDump/README.md) | The project owning the EF Core provider (optional) | Dumps the real EF model at build time |

Each package ships its own README on NuGet; this document is the complete reference.

### Use one diagram or both

`AspireC4.Hosting` is the **base** package: it is what registers AspireC4, generates the LikeC4
architecture diagram and owns the dashboard integration. Everything else hangs off it.

- **Architecture only** (the common case): install `AspireC4.Hosting` and call `AddAspireC4()`.
- **Architecture and ER diagram**: additionally install `AspireC4.Hosting.EntityFrameworkCore` and call
  `.WithEntityFrameworkDiagram()` on the builder `AddAspireC4()` returns. The ER diagram is additive: the
  two nest under one `aspirec4` dashboard row, and the architecture diagram links to the ER diagram.
- **ER diagram only**: install `AspireC4.Hosting.EntityFrameworkCore` (it brings `AspireC4.Hosting` in)
  and call `AddAspireC4EntityFramework()` — the ER diagram with no architecture diagram. This and
  `.WithEntityFrameworkDiagram()` are alternatives, never both.
- **ER diagram at full fidelity**: optionally add `AspireC4.EntityFrameworkCore` (to the project that
  declares the `DbContext`) and/or `AspireC4.EntityFrameworkCore.ModelDump` (to the project that owns
  the EF Core provider). Both are opt-in by package reference alone.

The same split applies to dependencies: the ER diagram needs the projects that own your `DbContext`
types to be registered as .NET project resources, with `AddProject<Projects.X>(...)` or, on Aspire 17,
`AddDotnetProject(name, path)`.

## Requirements

- **The .NET 11 SDK** to build. The AppHost itself can target `net10.0` or `net11.0`: the libraries
  ship both assets. The SDK requirement comes from the bundled source generators, which run inside the
  compiler and are built against Roslyn 5.12. An older SDK reports `CS9057` and skips them, which
  drops the `ASPIREC4xxx` validation and the `[LikeC4Registry]` types.
- **Aspire 17 or later** — a `Microsoft.NET.Sdk` AppHost referencing `Aspire.Hosting.AppHost`. Aspire 13
  is out of support and is no longer built or tested against; see
  [Requirements](https://purview.dev/docs/aspirec4/requirements/#aspire).
- **Docker** is used by default to run the LikeC4 sidecar container.
- Optional: a local Node.js CLI runtime (`npx`, `pnpm`, `yarn`, `bun`, or `deno`) if you call `.WithLocalCLI()`.

**.NET 8 and .NET 9 are not supported.** [Requirements](https://purview.dev/docs/aspirec4/requirements/) owns the detail: the
target frameworks each package ships, what each optional package needs, and what happens when a
requirement is missing. How this repository is built is in
[Toolchain and support matrix](https://purview.dev/docs/aspirec4/contributing/toolchain/).

## Installation

Add AspireC4 to the AppHost project:

```bash
dotnet add package AspireC4.Hosting
```

On **Aspire 17 and later** the AppHost is a `Microsoft.NET.Sdk` project (Aspire 17 obsoletes
`Aspire.AppHost.Sdk`):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <PackageReference Include="Aspire.Hosting.AppHost" />
    <PackageReference Include="AspireC4.Hosting" />
  </ItemGroup>
</Project>
```

.NET projects are added as project resources with `AddDotnetProject(name, path)`.

## Quick start

```csharp
var builder = DistributedApplication.CreateBuilder(args);

builder.AddAspireC4();

builder.Build().Run();
```

This writes `./.aspirec4/likec4/model.gen.c4`, starts the LikeC4 server, and refreshes the diagram as the Aspire app changes.

> [!NOTE]
> **Upgrading from 13.5 or earlier?** Generated output moved to `./.aspirec4/` and, once a second
> diagram is registered, the architecture diagram's dashboard resource is renamed. For an upgrade that
> changes nothing else, call `options.WithLegacyLayout()` — it restores both the old paths
> (`./likec4/gen/`, `./erd/gen/`) and the flat `aspirec4` / `aspirec4-er` names. See
> [Upgrading from before 13.6](#upgrading-from-before-136).

## Screenshots

Both are captured from the sample AppHost in this repository (`src/src/TestAppHost`) and stored in
[`docs/images/screenshots/`](docs/images/screenshots/), so the links below stay valid however often the
diagrams are regenerated. Run `dotnet run --project src/src/TestAppHost` to refresh them.

| Architecture diagram (`AddAspireC4()`) | ER diagram (`WithEntityFrameworkDiagram()`) |
| --- | --- |
| ![AspireC4 architecture diagram of the sample AppHost: a Node app referencing Redis Commander, local Redis and Postgres in a local dev group, PgWeb, Azure Redis and Azure Postgres, with labelled relationships](docs/images/screenshots/architecture-diagram.png) | ![AspireC4 interactive ER diagram of the sample AppHost: five DbContext groups of tables with primary and foreign key badges and crow's-foot relationship edges](docs/images/screenshots/entity-framework-er-diagram.png) |

Every diagram also exports its views on startup, to `./.aspirec4/images/` beside the AppHost — see
[Export the views as images](#export-the-views-as-images). Those exported files are the simplest way to
add your own screenshots to a pull request, a wiki or a design document.

## Configuration

Configure the diagram through `AspireC4DiagramOptions`:

| Property | Default | Description |
| --- | --- | --- |
| `Title` | `null` | Title shown in the LikeC4 app |
| `ViewTitle` | `"Architecture"` | Title shown in the generated view |
| `ViewDescription` | `null` | Optional view description |
| `OutputDirectory` | `"./.aspirec4/likec4/"` | Directory where the generated `.c4` file is written |
| `ProjectDirectory` | `null` | An existing LikeC4 project to generate into and serve — see [Using your own LikeC4 project](#using-your-own-likec4-project) |
| `UseLegacyLayout` | `false` | Restores the pre-13.6 paths and dashboard names — see [Upgrading from before 13.6](#upgrading-from-before-136) |
| `FileName` | `"model.gen"` | Generated file name without extension |
| `DisableHMR` | `false` | Disable Hot Module Replacement |
| `HMRPort` | `null` (dynamically allocated) | HMR port used by the LikeC4 server and browser when it supports configurable HMR ports; set a fixed port when needed |
| `ContainerImageTag` | `null` (`latest`) | Pin the `ghcr.io/likec4/likec4` image tag |
| `AutoIconsEnabled` | `true` | Recognise each resource's technology and icon — its framework (`package.json`, `pyproject.toml`, or a .NET project's SDK and packages: ASP.NET Core, gRPC, YARP…), Aspire type (Azure services named as Azure names them, with Azurite and emulators labelled) or container image — and fuzzy-match the rest. See [Technology and icons](docs/wiki/Generated-Output.md#technology-and-icons) |
| `TechnologyOverrides` | `[]` | App-wide rules that name the technology and icon by package, resource type or container image, before the built-in catalogue: `WithPackageTechnology`, `WithResourceTypeTechnology`, `WithContainerImageTechnology`. See [Overriding it](docs/wiki/Generated-Output.md#overriding-it) |
| `HideFromDashboard` | `false` | Hide the LikeC4 sidecar from the Aspire dashboard |
| `DashboardLinkDisplayName` | `"Architecture Diagram"` | Name used for the diagram link when hidden from the dashboard |
| `IncludeAspireDashboardLinks` | `true` | Add Aspire dashboard links to diagram elements |
| `ExportImages` | `true` | Write every view out as an image whenever the model changes — see [Export the views as images](#export-the-views-as-images) |
| `ImageFormats` | `{Png}` | `Png` and/or `Jpg`. **No SVG** — `likec4 export` does not offer one |
| `ImageExportDirectory` | `null` (`./.aspirec4/images/`) | Where images are written; relative paths resolve against the AppHost directory. Shared with the ER diagram |
| `ImageExportTimeoutSeconds` | `300` | How long to wait for one `likec4 export` invocation |
| `ContainerRuntimeCommand` | `"docker"` | Runtime for the one-shot export container; `podman` where that is what Aspire uses |

## Common options

### Local CLI

```csharp
builder.AddAspireC4().WithLocalCLI();
```

### Hide from the dashboard

```csharp
builder.AddAspireC4(options => options.WithHideFromDashboard());
```

### Start the diagram on demand

Each diagram row carries **Start**, **Stop** and **Restart** that drive the hidden sidecar, and, when both
diagrams are registered, the shared `aspirec4` parent row offers **Start All** / **Stop All** /
**Restart All** that drive both. The rows read with a human-readable type label — `AspireC4 architecture
diagram`, `AspireC4 ER diagram`, and `AspireC4 diagrams` for the parent.

By default `AddAspireC4()` starts the LikeC4 server with the application. To make it opt-in, call the
standard Aspire `WithExplicitStart()` on the returned builder:

```csharp
builder.AddAspireC4().WithExplicitStart();
```

AspireC4 moves the annotation to the sidecar and defers the launch-time work — the LikeC4 version probe and
the image export — until the diagram is started, so an explicitly-started diagram costs nothing at launch.
`WithExplicitStart()` applies the same way to the ER diagram (`WithEntityFrameworkDiagram()` and the
standalone `AddAspireC4EntityFramework()`), and the AppHost CLI can start any of them too. See
[Dashboard Integration](https://purview.dev/docs/aspirec4/dashboard-integration/).

### Disable HMR

```csharp
builder.AddAspireC4(options => options.WithHMRDisabled());
```

### Exclude the sidecar from the diagram

The LikeC4 sidecar is excluded automatically. Set `WithIncludeAspireC4InternalResource(true)` in the options callback if you want to inspect it.

### Exclude resource types

`ParameterResource` — passwords and secrets added with `AddParameter()`/`WithParameter()` — is excluded
already. Add or remove types in the options callback:

```csharp
builder.AddAspireC4(options => options
    .WithExcludedResourceType<SomeInternalResource>()
    .WithoutExcludedResourceType<ParameterResource>());
```

A resource is excluded when its runtime type is, or derives from, an excluded type. The set is evaluated
against the whole resource graph on every generation, so it does not matter whether a resource is added
before or after `AddAspireC4()`. TypeScript, Go and Python AppHosts exclude by full type name
(`withExcludedResourceType("Acme.Hosting.InternalResource")`). See
[Customizing Resources](https://purview.dev/docs/aspirec4/configuration/customizing-resources/#type-based-exclusion).

### Automatic metadata

Every element carries `aspire-name` and `aspire-type` metadata. It also records where the resource comes
from. A local .NET, Node, Bun, Python or Go project gets its `project-path`, relative to the AppHost, and
the runtime version its own files declare (`dotnet-target-framework`, `node-version`, `python-version`,
`go-version`, …). A container gets its full `container-image` reference, such as
`mcr.microsoft.com/mssql/server:2025-latest`, and its tag or digest. A key you set with `WithMetadata`
wins, and `WithAutoIncludeAspireMetadata(AspireMetadataInclusion.Links)` turns all of it off. The keys and
the files they are read from are listed in
[Customizing Resources](https://purview.dev/docs/aspirec4/configuration/customizing-resources/#where-each-resource-comes-from).

### Export the views as images

On by default. Every view is written out as a PNG whenever the generated model changes, so a diagram can
be attached to a pull request or pasted into a wiki without running the server.

**Both diagrams export into one folder**, `./.aspirec4/images/`, so there is a single place to look:

```text
apphost/.aspirec4/images/
  architecture-index.png        <- architecture diagram, one file per view
  architecture-services.png
  schema.svg                    <- ER diagram
  schema.png
```

The architecture diagram's files carry an `architecture-` prefix, because `likec4 export` names each
file after its view id and a bare `index.png` says nothing in a shared folder. The ER diagram's row in
the dashboard carries an **Images** property with the resolved path, and an **Open Diagram Images**
command that opens the folder — the dashboard cannot navigate to a `file://` path itself, so the
AppHost opens it for you.

`ImageExportDirectory` is resolved from the **AppHost directory**, not from `OutputDirectory`, which is
what lets both diagrams land in the same place. Setting it on only one of the two splits them apart.

```csharp
builder.AddAspireC4(options => options.WithoutImageExport());            // opt out
builder.AddAspireC4(options => options
    .WithImageExport(LikeC4ImageFormat.Png, LikeC4ImageFormat.Jpg)
    .WithImageExportDirectory("docs/diagrams")   // relative to the AppHost directory
);
```

**There is no SVG option for the architecture diagram.** `likec4 export` renders by screenshotting each
view in a headless browser and offers only `png` and `jpg`. The ER diagram *does* export SVG, because it
renders through d2 instead.

That headless browser has two consequences. Export takes tens of seconds and needs a Chromium: container
mode (the default) gets one from the `ghcr.io/likec4/likec4` image, which already carries it, while
`WithLocalCLI()` mode needs a Playwright Chromium installed on the host. And it runs in the background,
so startup is never delayed. A failure is reported and leaves the generated `.c4` file untouched.

#### When export actually runs

Nothing is rendered — and **no container is started** — unless the output would differ:

- **Unchanged model, same session.** The resource state churn that regenerates an identical model
  exports nothing.
- **Restart.** A stamp file beside the images records what they were rendered from, so restarting the
  AppHost over an unchanged model runs nothing. Without it, every restart would re-render, because the
  in-memory change detection starts empty each time.
- **Changed formats, or deleted images.** Both re-export: the stamp covers the requested formats, and
  is only trusted when the files it describes are still there.
- **Publish.** `aspire publish` generates the model and manifest and exports nothing at all. An export
  is fire-and-forget, so on publish it would be killed part-way through — and publish is expected to be
  hermetic, which reaching for a container runtime a build agent may not have would break.

#### Source control

You need no `.gitignore` entry. AspireC4 writes one beside each thing it generates, naming exactly the
files it writes, and leaves a `.gitignore` it did not write alone:

- `likec4/` and `erd/` — the generated models and viewer are ignored. The architecture model carries
  this run's ports, links and run states, so tracking it would dirty every working tree.
- `images/` — only the `.aspirec4-*` stamps are ignored. **The images stay visible to git**: a diagram
  in a pull request is documentation, and an image is replaced only when its bytes change.

Every file is also written only when its content changes — compared against the file on disk, and with
no timestamp in the header — so restarting an unchanged application touches nothing.
`WithoutGitIgnoreFileGeneration()` turns the ignore files off for a repository that commits the model
deliberately. See [Source control](https://purview.dev/docs/aspirec4/generated-output/#source-control).

#### Your own LikeC4 files

Put hand-written `.c4` files — people, external systems, `extend` blocks, extra views — in a
`likec4-extensions/` folder beside the AppHost and they are included automatically. Generated elements
are named after their Aspire resources, so those files can extend and reference them. This replaces a
separate LikeC4 project reading a committed model. See
[Extending the generated model](https://purview.dev/docs/aspirec4/generated-output/#extending-the-generated-model).

The two diagrams differ in how well their image export caches:

- **ER diagram** — fully cached. Derived from your EF model alone, so restarting the AppHost over an
  unchanged schema renders nothing at all. This is the one that matters most, since it is also the one
  that can pull a browser image under `WithViewerFidelityExport()`.
- **Architecture diagram** — usually re-rendered on each run, to the same pixels. Its model is a picture
  of a *running* system, and the run-state tags settle during startup, so the stamp rarely matches; a
  re-render that comes out identical leaves the existing image file untouched. The cost is a
  background render, not a changed file.
Set `ContainerRuntimeCommand` to `podman` where that is the runtime Aspire itself is using.

## Upgrading to 17.0

17.0 moves AspireC4 to Aspire 17 as its only supported line. C# AppHosts need no code change; TypeScript
AppHosts rename a few binding calls (`withLinkNode` → `withLink` and others).
It also reports background failures on the dashboard and resolves the real LikeC4 version for the
`latest` tag. The [Migration Guide](docs/wiki/Migration.md#170--aspire-17-and-polyglot-api-names-that-match-c)
has the list.

## Upgrading from before 13.6

13.6 changed two things, both breaking:

- Generated output moved under one root: `./.aspirec4/likec4/` (was `./likec4/gen/`) and
  `./.aspirec4/erd/` (was `./erd/gen/`). Remove your old `.gitignore` entries: AspireC4 now writes its own.
- When more than one diagram is registered, they nest under a shared dashboard parent and the
  architecture diagram's resource is renamed from `aspirec4` to `aspirec4-likec4`. With only
  `AddAspireC4()`, nothing changes.

### Legacy mode (keeping the pre-13.6 layout)

Both changes revert together with one switch, for a zero-change upgrade:

```csharp
builder.AddAspireC4(configure: options => options.WithLegacyLayout());
```

or, without touching code:

```json
{
  "AspireC4": {
    "UseLegacyLayout": true
  }
}
```

With legacy mode on, the architecture diagram writes to `./likec4/gen/`, the ER diagram to
`./erd/gen/`, and the diagrams stay flat in the dashboard as `aspirec4` and `aspirec4-er` with no
parent row. An `OutputDirectory` you set explicitly still wins over the legacy default, and the switch
does not affect `WithLikeC4ProjectFolder(...)` — generated output always stays beneath a hand-authored
project.

It is a compatibility shim that will be removed in a future major version — prefer adopting the new
layout. The full details, including what to update when you drop it, are in the
[migration guide](https://purview.dev/docs/aspirec4/migration/).

## Using your own LikeC4 project

Point AspireC4 at a LikeC4 project you already maintain and it serves that directory instead of its own:
your `likec4.config.json`, `.c4` sources and views are all in play, and the generated model joins them as
one more file. AspireC4 writes to `.aspirec4/` beneath the project and never generates a config over yours.

```csharp
builder.AddAspireC4(configure: options => options
    .WithLikeC4ProjectFolder("../../architecture"));

builder.AddProject<Projects.Api>("api")
       // Attach Aspire's live state to the element the project already declares,
       // rather than adding a duplicate beside it.
       .WithLikeC4Element("cloud.backend.api");
```

The generated model emits an `extend` block for a mapped resource (LikeC4 DSL, shown as code):

```text
model {
  extend cloud.backend.api {
    #aspire-run-state-running
    link http://localhost:5123 'Endpoint: http'
    metadata { aspire-name 'api' }
  }
}
```

Only tags, links, metadata, relationships and nested elements are applied — LikeC4's `extend` body accepts
nothing else, so your project stays the single source of each element's title, technology, description and
icon. See [Generated Output](https://purview.dev/docs/aspirec4/generated-output/) for the details.

## Entity Framework Core ER diagrams

This is an **optional diagram**: add it beside the architecture one with
`AddAspireC4().WithEntityFrameworkDiagram()`, or on its own with `AddAspireC4EntityFramework()` — the ER
diagram with no architecture diagram. Install nothing else and you still get the architecture diagram;
install this only where you want the schema view too.

`AspireC4.Hosting.EntityFrameworkCore` adds a live ER diagram generated from your Entity Framework Core
`DbContext` types, hosted alongside the architecture diagram and linked from it. The default `Interactive`
renderer draws a browser viewer; `Mermaid`, `Dbml` and `D2` emit text formats instead (see
[Renderers](#renderers)).

The AppHost package is all that is required. `WithEntityFrameworkDiagram()` finds every associated
`DbContext` automatically — reading a build-time dump or a source-generated descriptor where a project
carries one, and falling back to the assembly's metadata otherwise:

```bash
# AppHost project
dotnet add package AspireC4.Hosting.EntityFrameworkCore
```

```csharp
var builder = DistributedApplication.CreateBuilder(args);

builder.AddAspireC4()
       .WithEntityFrameworkDiagram(configure: options => options
           .LayoutEngine = D2LayoutEngine.Elk);

builder.AddProject<Projects.Api>("api");

builder.Build().Run();
```

Two packages upgrade a project's fidelity, and both are opt-in by reference alone — see
[How the model is read](#how-the-model-is-read):

```bash
# The project that owns the DbContext and that you control: captures fluent configuration
dotnet add package AspireC4.EntityFrameworkCore

# The project that owns the EF Core provider and a design-time DbContext factory:
# writes the real model, composite keys included
dotnet add package AspireC4.EntityFrameworkCore.ModelDump
```

This writes `./.aspirec4/erd/schema.gen.json` and its viewer (or `schema.gen.d2` with the d2 renderer), starts a viewer sidecar, and
adds an **ER Diagram** link to each contributing project in the dashboard and on its element in the
architecture diagram.

### Dashboard layout

Both diagrams write beneath a single `./.aspirec4/` root in the AppHost directory, and each writes the
`.gitignore` that keeps its generated files out of git.

> [!NOTE]
> The ER diagram's `./.aspirec4/erd/` default follows the architecture diagram's legacy switch:
> `WithLegacyLayout()` restores `./erd/gen/` too, because the two diagrams must agree. An
> `OutputDirectory` set on `WithEntityFrameworkDiagram` still wins. See
> [Legacy mode](#legacy-mode-keeping-the-pre-136-layout).

With only the architecture diagram registered, the dashboard shows the one `aspirec4` row it always
has. Registering a second diagram nests them under a shared parent instead:

```text
aspirec4                 # parent row, added only when there is more than one diagram
├── aspirec4-likec4      # the architecture diagram
└── aspirec4-er          # the ER diagram
```

### Configuration

| Property | Default | Description |
| --- | --- | --- |
| `Renderer` | `Interactive` | `Interactive`, `Mermaid`, `Dbml` or `D2` — see [Renderers](#renderers) |
| `Title` | `null` | Title shown in the generated diagram |
| `DiscoverAllProjects` | `true` | Scan every project resource for `DbContext` types. `WithProjectOptInOnly()` restricts it to projects marked with `WithEntityFrameworkModel()` |
| `IncludedContexts` | empty | When non-empty, only these contexts appear. `WithIncludedContexts(...)` |
| `ExcludedContexts` | empty | Contexts to omit, matched by short or fully-qualified name. `WithExcludedContexts(...)` |
| `OutputDirectory` | `"./.aspirec4/erd/"` | Directory the generated files are written to. Follows the architecture diagram's legacy switch when left at its default |
| `FileName` | `"schema.gen"` | Generated file name without extension |
| `UseSubgraphs` | `true` | Mermaid only — group entities into one `subgraph` per `DbContext` (needs Mermaid 11.17+) |
| `LayoutEngine` | `Elk` | D2 only. `Dagre`, `Elk` or `Tala`. **dagre cannot target `sql_table` rows** |
| `ShowNullability` | `true` | Render nullable columns with a trailing `?` |
| `GroupBySchema` | `true` | Group tables into d2 containers by database schema |
| `GroupByContext` | `true` | Group by `DbContext` when more than one is discovered |
| `DomainTypeDisplay` | `DomainTypeFirst` | How a column shows its domain type — a value object, an enum or a union — beside the database type: `DomainTypeFirst` (`AssetId (guid)`, `ActorType (int, enum)`), `DatabaseFirst`, `DomainTypeOnly`, `DatabaseOnly` |
| `ContainerImageTag` | `null` (`v0.9.0`) | Pin the [`d2lang/d2`](https://hub.docker.com/r/d2lang/d2/) image tag |
| `UseViewerServer` | `true` | Serve the viewer so the dashboard can link to it; set `false` where there is no container runtime |
| `ViewerServerImageTag` | `null` (`1.29-alpine`) | Pin the `nginx` image tag used to serve the viewer |
| `HideFromDashboard` | `false` | Hide the d2 sidecar from the Aspire dashboard |
| `DashboardLinkDisplayName` | `"ER Diagram"` | Name used for the diagram link |
| `ExportImages` | `true` | Write the diagram out as an image whenever it changes — see [Exporting the ER diagram as an image](#exporting-the-er-diagram-as-an-image) |
| `ImageFormats` | `{Svg, Png}` | Formats to export. `WithImageExport(...)` |
| `ImageExportDirectory` | `null` (`./.aspirec4/images/`) | Where images are written; relative paths resolve against the AppHost directory. Shared with the architecture diagram |
| `D2Command` | `null` | A local `d2` binary to export with; `null` runs the container. Set by `WithLocalD2CLI()` |
| `ContainerRuntimeCommand` | `"docker"` | Runtime for the one-shot export container; `podman` where that is what Aspire uses |
| `GenerateGitIgnoreFile` | `true` | Write a `.gitignore` naming the generated files. `WithoutGitIgnoreFileGeneration()` |
| `ExportTimeoutSeconds` | `120` | How long to wait for one d2 invocation before abandoning it |
| `UseViewerFidelityExport` | `false` | Render images through the viewer in a headless browser so they match its own export. Pulls a ~3.7 GB browser image; `Interactive` only |
| `ViewerExportImage` | `null` | Override the browser image, including its tag |
| `ViewerExportTimeoutSeconds` | `600` | How long to wait for a viewer-fidelity export, which may be pulling the image |
| `Styles` | `[]` | Style rules matching tables, columns, types and relationships by pattern. `WithStyle`, `WithTableStyle`, `WithColumnStyle`, `WithTypeStyle` |
| `TableStyleCallbacks` / `ColumnStyleCallbacks` / `RelationshipStyleCallbacks` | `[]` | Per-element callbacks run after the rules on every regeneration. `OnTableStyle`, `OnColumnStyle`, `OnRelationshipStyle` |
| `ContextPalette` | `[]` (built-in six) | The colours each `DbContext` is drawn in. `WithContextPalette(...)`, or `WithContextPaletteColours(...)` with one CSS colour string per context (the form TypeScript, Go and Python call as `withContextPalette`) |
| `LayoutDirection` | `Down` | `Down`, `Right`, `Up` or `Left`. Viewer, d2 and Mermaid. `WithLayout(...)` |
| `NodeSpacing` / `LayerSpacing` / `ContextSpacing` | `72` / `120` / `88` | Viewer spacing, in pixels. `WithLayout(...)` |
| `EdgeStyle` | `Bezier` | `Bezier`, `SmoothStep`, `Step` or `Straight`. `WithEdgeStyle(...)` |
| `EdgeAnimation` / `AnimateTransitions` | `Normal` / `true` | Flowing relationship lines and gliding tables. `WithAnimation(...)`, `WithoutAnimation()` |
| `HighlightOnHover` | `true` | Hovering a table picks out its relationships and fades the rest |
| `Theme` / `ViewerBackground` / `TableDisplay` | `Auto` / `Lines` / `Columns` | Where the viewer starts. `WithViewerDefaults(...)` |
| `ShowLegend` / `ShowTooltips` | `false` / `true` | The legend panel, and hover detail on columns and headers. `WithLegend()` |
| `ShowDescriptions` / `DescriptionSources` | `false` / `All` | Show a description per table and column, from attributes, XML docs or comments. `WithDescriptions(...)` |

### Styling, layout and descriptions

Style rules match by pattern, using `*` and `?`, on any combination of context, table, column and type.
Each takes a colour for light and dark, or one colour for both. Callbacks then adjust each element's
style from the model on every regeneration:

```csharp
builder.AddAspireC4()
       .WithEntityFrameworkDiagram(configure: options => options
           .WithTableStyle("Order*", s => s.WithAccent("#dc2626", "#f87171").WithBadge("SALES"))
           .WithStyle(rule => rule.ForTable("Order*").ForType("decimal").WithAccent("#16a34a"))
           .WithColumnStyle("Email", s => s.WithBadge("PII"), table: "Customers")
           .OnColumnStyle(ctx => { if (ctx.Column.IsForeignKey) ctx.Style.WithForeground("#2563eb"); })
           .WithLayout(ErdLayoutDirection.Right, layerSpacing: 160)
           .WithEdgeStyle(ErdEdgeStyle.SmoothStep)
           .WithDescriptions()
           .WithLegend());
```

Descriptions are off by default. Each one comes from `[Description]`, `[Display(Description = …)]` or
`[DisplayName]`, then the XML `<summary>`, then `[Comment]`/`HasComment`. The metadata reader and the
build-time dump read XML documentation from the documentation file, so those projects need
`GenerateDocumentationFile`.

The interactive viewer applies everything. Mermaid, d2 and DBML apply table and relationship colours,
direction and descriptions where their formats allow, in the light theme and with hex colours only.
[ER Diagram Styling](docs/wiki/configuration/ER-Diagram-Styling.md) has the full mapping.

### Renderers

Every text format is a **lossy projection** of the model. Only the interactive renderer consumes the
descriptor directly, which is why it is the default.

| Renderer | Output | Fidelity | Use it for |
| --- | --- | --- | --- |
| `Interactive` *(default)* | `.json` + viewer | **Full** — column-level edges, grouping, key badges, crow's-foot cardinality | The primary experience |
| `Dbml` | `.dbml` | High — column-level refs and precision types survive | Interchange: dbdiagram.io, SQL generation |
| `Mermaid` | `.mmd` + preview | Low — edges join entities, not columns; one flat grouping level | Publishing: GitHub, Azure DevOps, wikis |
| `D2` | `.d2` + live sidecar | High — column-level edges, nested containers | Live local viewing |

Known limitations, by renderer:

- **Mermaid** emits a local preview alongside the `.mmd` for eyeballing the output before pasting it
  somewhere that renders Mermaid natively. The preview is deliberately minimal — render, pan, zoom,
  theme and export — because Mermaid's job here is publishing, not being the primary experience. It cannot attach an edge
  to a column, so the participating columns are carried in the edge label instead. Its attribute-type grammar permits parentheses but **not commas**, so `decimal(18,2)`
  is emitted as `decimal(18_2)` — the precision is kept rather than dropped. Grouping is one flat
  `subgraph` level, so the schema tier is lost. GitHub was confirmed to render the subgraph output in
  October 2026; set `UseSubgraphs = false` for a renderer pinned to a Mermaid older than 11.17.
- **DBML** renders nowhere on its own — it is an interchange format for tools such as dbdiagram.io.
- **D2** needs the container (or a local `d2` binary) and renders nowhere else.
- **Interactive** needs its JavaScript dependencies vendored once per output directory — see below.

#### Cardinality mapping

EF's own `IsUnique`/`IsRequired` are runtime concepts, so both are derived statically: a foreign key is
*unique* when its columns are the primary key or carry a unique index, and *required* when they are
non-nullable. The principal side is always `||`, because a foreign key references exactly one row.

The interactive renderer draws the same mapping as crow's-foot notation, so both renderers say the
same thing about a relationship.

| Unique | Required | Mermaid | Meaning |
| --- | --- | --- | --- |
| yes | yes | `\|\|--\|\|` | one-to-one, mandatory |
| yes | no | `\|\|--o\|` | one-to-zero-or-one |
| no | yes | `\|\|--\|{` | one-to-one-or-many |
| no | no | `\|\|--o{` | one-to-zero-or-many |

Lines are always identifying (`--`). Delete behaviour and ownership are runtime EF concepts that static
analysis cannot recover, and guessing non-identifying would be misleading.

### Using the viewer

The interactive viewer is a tool for reading a schema, not just a picture of one.

**Search** (`/` or `Ctrl`/`Cmd`+`K` to focus) matches table *and* column names. Matching tables are
highlighted, everything else — including the relationships into it — recedes, and the row that caused
a match is marked on the card, so a hit on a column is visible without hunting for it. The counter
shows your position in the results; `Enter` travels to the next match and `Shift`+`Enter` to the
previous, bringing each into view. `Esc` clears.

**Relationships** are labelled with the relationship's name in both directions — `Blog ⇄ Posts` — so a
direction the model does not declare shows as `?` rather than being hidden. Where neither navigation
exists it falls back to the foreign key's constraint name, then its columns. Edges are drawn from the
model, so nothing can be connected by hand: the handles are anchors, not a drawing surface.

**Layout.** Drag a table and the box around its `DbContext` follows, growing or shrinking to wrap its
tables; the arrangement is remembered per model, so a reload keeps it and a regenerated diagram (whose
model has changed) falls back to a fresh layout.

**View** (the toolbar's `View` control) chooses how much of each table is drawn: `Columns` (the
default — every column with its type and key badges) or `Names` (the table name alone, for reading a
large schema at a glance).

**Settings** (the toolbar's *Settings* button) holds the theme (`Auto`, the default, following the
operating system; `Light`; `Dark`), the edge animation speed (or off), the background pattern, and a
motion override. A pinned theme is applied before the page paints, so there is no flash of the wrong
theme. The Mermaid preview shares the theme — pinning it in one applies it to both.

**Export** writes `PNG` or `SVG` of the *whole* diagram at its natural size, not a capture of the
window, so nothing scrolled out of view is lost. PNG is rendered at 2× for printing and zooming. Both
honour the current theme, so a diagram exported in dark mode is dark.

The Mermaid preview carries the same theme control and the same PNG/SVG export; beyond that it stays
deliberately minimal — render, pan, zoom — because Mermaid's job here is publishing. Note that
animated edges are browser-only and do not appear in any exported image.

### Recipes

```sh
just erd-vendor --embed               # rebuild the viewer's bundled JS after a dependency bump
just erd-check                        # drive the interactive viewer in a real browser
just erd-mermaid-check                # drive the Mermaid preview in a real browser
just erd-svg .aspirec4/erd/schema.gen.mmd   # render Mermaid to SVG via mermaid-cli 12 in a container
```

### How the viewer is served

The interactive and Mermaid renderers write static files rather than running a server, so a small
`nginx` sidecar serves the output directory. That is what gives the resource a real URL in the
dashboard — a `file://` link cannot be navigated to from the dashboard's own origin — and it makes
every generated export downloadable from the same place.

Set `UseViewerServer = false` where no container runtime is available. The diagram is still
generated, and the dashboard offers a command that opens it locally instead.

The viewer's JavaScript ships with the package, gzipped, and is written out beside the diagram on
first generation — there is no setup step. Only what the chosen renderer needs is written.

The viewer loads its dependencies from `./vendor/` rather than a CDN, so a generated diagram keeps
working offline. They are genuinely bundled with `bun build`; fetching ESM modules from a CDN at
vendoring time does **not** work, because the responses are re-export stubs pointing at absolute CDN
paths.

Existing files are never overwritten, so a locally rebuilt bundle survives regeneration. Run
`bunx playwright install chromium` once before `just erd-check`.

Animated edges are browser-only and will not appear in the SVG output.

### How the model is read

Every project resource is scanned for `DbContext` types. Each context is recovered from the best source
available, and the diagram records which one was used:

| Source | When | Fidelity |
| --- | --- | --- |
| **Dump** | The project — or one it references — references `AspireC4.EntityFrameworkCore.ModelDump` | `Full` — the real EF model, composite foreign keys included |
| **Descriptor** | The project references the analyzer-only `AspireC4.EntityFrameworkCore` package | `Full` — includes fluent `OnModelCreating` configuration |
| **Metadata** | Otherwise | `Approximate` — conventions and data annotations only |

The metadata path opens the built assembly with a reflection-only load context, so no code in it runs —
the same guarantee as the descriptor path, which reads the attribute straight out of assembly metadata.
This is what makes `WithEntityFrameworkDiagram()` work with no per-project configuration, and it is the
only way a shared or third-party assembly — one you cannot add a package to — contributes at all.

Because `OnModelCreating` is a method body, it is absent from metadata: a project without the analyzer
still appears, but fluent renames, default schemas and `Ignore` calls do not. `MetadataContextsFound` in
the loader diagnostics, and the `Approximate` fidelity on each context, record which happened, so a
partial model is never mistaken for a complete one.

#### Filtering

`WithExcludedContexts(...)` and `WithIncludedContexts(...)` accept short names (`IdentityDbContext`) or
fully-qualified type names (`Shared.Data.IdentityDbContext`), case-insensitively; an exclusion always
wins. This is how a context shared by several projects — an `IdentityDbContext` in a common library
nobody owns — is kept out without editing that library. The same filters are available per project
through the `WithEntityFrameworkModel(options => ...)` overload. Because the same context can reach the
diagram from more than one project, contexts are de-duplicated by fully-qualified type name; when both
an approximate and a full description exist, the full one wins.

#### Authoritative dump (opt-in)

The two recovered sources above never touch the service. Where you own the project and want the exact
model — composite foreign keys included — add the dump package to the project that owns the EF Core
**provider** and a design-time `DbContext` factory:

```bash
dotnet add package AspireC4.EntityFrameworkCore.ModelDump
```

That reference *is* the opt-in. The build then runs the dump tool, which builds each context's real
`IModel` and writes the diagram contract to `obj/aspirec4/ef/`. That directory is never copied to
`bin/` or `publish/` and is gitignored, so the dump has no deployment footprint. The AppHost reads it —
from that project and from every project it references — in preference to the descriptor and the
metadata reader, and falls back when it is missing or older than the built assembly.

Set `<AspireC4EfModelDumpConnectionString>` when the design-time factory needs one to build its
options — the model is never opened, so any syntactically valid value works.

Because the model is recovered **statically**, it is a close approximation rather than a guaranteed
match for the migrated schema.

**Recovered from metadata** (every project):

- `DbSet<T>` properties, and entity types reachable through navigation properties.
- `[Key]`, `[Required]`, `[MaxLength]`, `[StringLength]`, `[Table]`, `[Column]`, `[ForeignKey]`,
  `[NotMapped]`, `[Index(IsUnique = true)]`.
- EF naming conventions for primary keys (`Id` / `<Type>Id`) and foreign keys (`<Nav>Id` /
  `<PrincipalType>Id`).
- A column's **domain type** — a value object, an enum or a union — is shown beside its real database
  type, controlled by `DomainTypeDisplay`: `AssetId (guid)`, `ActorType (int, enum)`. **Scalar** value
  objects are recognised from Purview's `[Scalar<T>]`, `[Scalar(typeof(T))]` and `[Scalar("Name")]`, from
  `IScalarValueObject<TSelf, TValue>`, or from the shape of a struct with a public `Value` — struct or
  class, nullable or not — and become one column of the wrapped type, through which foreign keys
  resolve. **Complex** value objects — Purview's `[ValueObject]` (whose `EFMapping` defaults to
  `ComplexType`), EF's `[ComplexType]`, or an `[Owned]` reference — are flattened into the owner's table;
  one mapped to JSON is one `json` column, as is a collection of primitives or value objects. **Unions**
  are marked `union`. The full table is in
  [Value objects, enums and unions](https://purview.dev/docs/aspirec4/entity-framework-diagrams/#value-objects-enums-and-unions).

**Also recovered from a descriptor** (analyzer-referenced projects):

- Fluent configuration in `OnModelCreating`: direct calls, source-declared helper methods (including
  generic helpers and local builder variables), and same-assembly `IEntityTypeConfiguration<T>` classes
  applied through `ApplyConfigurationsFromAssembly` or `ApplyConfiguration` — `HasDefaultSchema`,
  `ToTable`, `HasKey`, `Ignore`, `HasIndex(...).IsUnique()`, and `Property(...)` with `HasColumnName`,
  `HasColumnType`, `HasMaxLength`, `IsRequired`, `HasComment`.
- Column comments, from `[Comment]` or `HasComment`.

**Derived in both cases:**

- Relationship cardinality and join tables, both **derived** rather than read from EF: a foreign key
  is unique when its columns are the key or carry a unique index, required when they are non-nullable,
  and a table is a join table when every key column is also a foreign key and there is more than one.
- Relationships themselves are derived from navigation properties, from **either end**: a reference
  navigation on the dependent with the `<Nav>Id` convention, or only a collection on the principal, where
  EF's naming finds the key — and when the dependent declares none, EF's shadow foreign key is shown. A
  relationship configured only fluently — `HasOne`/`HasForeignKey` with no navigation, or a composite
  foreign key whose columns do not match the convention — needs the model dump.

**Not captured.** These need either runtime model-building or analysis beyond what is sensible
statically, and are silently absent rather than guessed at: fluently configured complex and owned types
(`ComplexProperty`, `OwnsOne`, `OwnsMany`, `ToJson`), TPH/TPT/TPC inheritance mapping, delete behaviour,
sequences, check constraints, and value conversions such as an enum's `HasConversion<string>()`. The
model dump sees the first and the last. Relationships that
cross a `DbContext` boundary are deliberately not drawn — EF models a relationship inside one context,
so an edge across that boundary would be invented rather than observed.

Configuration whose source is unavailable — a helper from a referenced package,
`ApplyConfigurationsFromAssembly` targeting a referenced assembly or using a non-null predicate filter,
or a configuration class whose `Configure` body is metadata-only — is reported as `ASPIREC4010`. An
entity that appears keyless while configuration is incomplete is not separately reported as
`ASPIREC4009`, because the unseen configuration may supply its key. Store types are generic (`int`,
`varchar`, `guid`, …) rather than provider-specific, since the provider is not knowable at compile time;
an explicit `[Column(TypeName = "...")]` or `HasColumnType("...")` always wins.

### Local CLI instead of a container

```csharp
builder.AddAspireC4()
       .WithEntityFrameworkDiagram()
       .WithLocalD2CLI();          // after WithEntityFrameworkDiagram
```

d2 ships as a Go binary. Unlike the LikeC4 sidecar, there is **no npm CLI fallback** — the
`@d2lang/d2` npm package is a WASM library with no executable. Install d2 (scoop, Homebrew,
`install.sh`, or `go install`) so it is on `PATH`, or pass an explicit path:
`WithLocalD2CLI("/opt/d2/bin/d2")`.

### Exporting the ER diagram as an image

On by default. `schema.svg` and `schema.png` are written to `./.aspirec4/images/` — the same folder the
architecture diagram exports to — whenever the diagram changes. The name drops the `.gen` marker, which
earns its place on a generated source file you hand-edit beside but not on an image.

```csharp
builder.AddAspireC4()
       .WithEntityFrameworkDiagram(configure: options => options.WithoutImageExport());

builder.AddAspireC4()
       .WithEntityFrameworkDiagram(configure: options => options.WithImageExport(ErdImageFormat.Svg));
```

**Export always renders through d2, whatever `Renderer` is set to.** The interactive renderer is a
browser application with no headless path, so an image of it could only be produced by driving a
browser; d2 is the only format that both renders images itself and keeps column-level edges, so routing
every renderer through it gives one toolchain and one appearance. Two things follow:

- Export needs either the `d2lang/d2` container or a local `d2` binary. `WithLocalD2CLI()` sets
  `D2Command` for you; set it directly to render locally while leaving the sidecar or viewer alone.
  Where neither is available, call `WithoutImageExport()`.
- `schema.gen.d2` is written alongside the diagram even for the other renderers, purely to be rendered.
  It is byte-identical to what the `D2` renderer writes.

Export runs in the background, so startup is never delayed, and only when it would change something — a
stamp beside the images means a restart over an unchanged model runs nothing at all, not even a
container. It is skipped entirely during `aspire publish`. See
[When export actually runs](#when-export-actually-runs). Failures are logged to the diagram resource
and leave the diagram itself untouched.

Prefer SVG for a large schema — a raster of the whole thing is unreadable at any sensible size. The
viewer also has **Save as SVG / PNG** buttons for exporting what is currently on screen.

#### Matching the viewer exactly

The d2 render is a *different diagram*, not a differently-styled one: d2 draws `sql_table` shapes with
its own theme and layout, while the viewer draws React Flow cards with context colours, key badges,
complex-type groups and crow's-foot markers. If the exported file must be the one the viewer's own
**Save as SVG / PNG** control produces, opt into the viewer render:

```csharp
builder.AddAspireC4()
       .WithEntityFrameworkDiagram(configure: options => options.WithViewerFidelityExport());
```

That loads the generated viewer in a headless browser and calls the very function the toolbar button
calls, so the file is identical. It is **off by default** because the viewer only runs in a browser:
turning it on pulls `mcr.microsoft.com/playwright` (around 3.7 GB) and makes an export take seconds
rather than milliseconds. Point `ViewerExportImage` at a mirror or an image you have already cached if
the default is inconvenient.

It applies only to the `Interactive` renderer — the one that has a viewer. Any other renderer exports
through d2 regardless, and says so in the log rather than failing.

### Overriding the output directory

Prefer the `configure` callback over configuration for `OutputDirectory`. The sidecar's bind mount is
fixed when the AppHost builder runs, so a value supplied through configuration changes where the file
is written but **not** what the container serves. The callback is applied in time for both.

## TypeScript, Go and Python AppHosts

AspireC4 works from every Aspire AppHost language. A TypeScript, Go or Python AppHost declares
`AspireC4.Hosting` in the `packages` of its `aspire.config.json`, and `aspire restore` generates the
binding for that language under `.aspire/modules/` (never edit it; restore again). The method names match
C#, in each language's spelling:

| AppHost | Entry point | Example call | Sample | Run it |
| --- | --- | --- | --- | --- |
| TypeScript | `apphost.mts` | `withLikeC4ConnectionReference(cache, { configure })` | [`samples/typescript-app-host`](samples/typescript-app-host) | `just ts-run` |
| Go | `apphost.go` | `WithLikeC4ConnectionReference(cache, &aspire.WithLikeC4ConnectionReferenceOptions{...})` | [`samples/go-app-host`](samples/go-app-host) | `just go-run` |
| Python (experimental in Aspire 17) | `apphost.py` | `with_like_c4_connection_reference(cache, configure=...)` | [`samples/python-app-host`](samples/python-app-host) | `just py-run` |

```json
{
  "appHost": { "path": "apphost.mts", "language": "typescript/nodejs" },
  "sdk": { "version": "17.0.1" },
  "packages": {
    "Aspire.Hosting.JavaScript": "17.0.1",
    "AspireC4.Hosting": "<version>"
  }
}
```

```typescript
import { createBuilder } from "./.aspire/modules/aspire.mjs";

const builder = await createBuilder();

await builder
	.addAspireC4({ configure: async (options) => options.withTitle("My distributed application") })
	.withServerLikeC4Details({ configure: async (options) => options.withLabel("Architecture diagram") });

const app = await builder.build();
await app.run();
```

Replace `<version>` with the current `AspireC4.Hosting` release (the NuGet badge above); keep the Aspire pins
at 17 or later. The samples point `AspireC4.Hosting` at the local project instead.

What differs from a C# AppHost:

- **Label the LikeC4 server with `WithServerLikeC4Details`.** Go and Python bindings cannot pass
  `ConfigureServer`'s `IResource` callback argument.
- **Exclude resource types by full type name** (`withExcludedResourceType("…")`); a binding cannot pass a
  C# type argument.
- **No compile-time registry validation**, because the AppHost does not compile C#.
- **The ER diagram still reads only .NET EF Core projects**, added with `addDotnetProject`.

These, and every other capability, are tabled per implementation — with the exceptions — in the
[feature support and proof matrix](https://purview.dev/docs/aspirec4/apphosts/#feature-support-and-proof-matrix).

All four sample AppHosts — C#, TypeScript, Go and Python — build the same
graph and are checked against one shared contract on every pull request and release
(`just test-apphosts` runs the polyglot ones locally). See
[AppHost languages](https://purview.dev/docs/aspirec4/apphosts/) for the comparison and the
[TypeScript](https://purview.dev/docs/aspirec4/apphosts/typescript/), [Go](https://purview.dev/docs/aspirec4/apphosts/go/) and
[Python](https://purview.dev/docs/aspirec4/apphosts/python/) pages.

## Compile-time registry validation

AspireC4 includes an incremental source generator built on `Purview.SourceGeneratorFramework`. It can validate constant
values passed to:

- `.WithTag()`
- `.WithKind()`
- `.WithLikeC4Group()`
- `.WithMetadata()`

The generator injects the registry attributes and enums automatically. Do not declare or reference a separate source
generator package.

### Registry class

Add one `[LikeC4Registry]` class to the AppHost assembly. Its accessibility and nesting do not matter. Values are
declared as `const string` fields in conventionally named nested classes:

```csharp
using Aspire.Hosting.AspireC4;

[LikeC4Registry]
internal static class ArchitectureRegistry
{
    public static class Tags
    {
        public const string External = "external";
        public const string LocalDevelopment = "local-dev";
    }

    public static class ElementKinds
    {
        public const string Service = "service";
    }

    public static class RelationshipKinds
    {
        public const string Async = "async";
    }

    public static class Groups
    {
        public const string Platform = "Platform";
    }

    public static class MetadataKeys
    {
        public const string AzureSku = "Azure_SKU";
    }
}
```

Supported nested-class names are:

| Registry type | Accepted class names |
| --- | --- |
| Tag | `Tag`, `Tags` |
| Element kind | `ElementKind`, `ElementKinds`, `Element`, `Elements` |
| Relationship kind | `RelationshipKind`, `RelationshipKinds`, `Relationship`, `Relationships` |
| Group | `Group`, `Groups` |
| Metadata key | `MetadataKey`, `MetadataKeys` |

Use the constants at call sites to make refactoring safe:

```csharp
builder.AddProject<Projects.Api>("api")
    .WithLikeC4Details(details =>
        details
            .WithTag(ArchitectureRegistry.Tags.External)
            .WithKind(ArchitectureRegistry.ElementKinds.Service)
            .WithMetadata(ArchitectureRegistry.MetadataKeys.AzureSku, "Standard_LRS")
    )
    .WithLikeC4Group(ArchitectureRegistry.Groups.Platform);
```

### Individual registry fields

For a flat registry, annotate each constant with `[KnownType]`:

```csharp
[LikeC4Registry]
internal static class ArchitectureRegistry
{
    [KnownType(LikeC4RegistryType.Tag)]
    public const string External = "external";

    [KnownType(LikeC4RegistryType.Group, Strict = LikeC4Severity.Warning)]
    public const string Platform = "Platform";
}
```

Do not declare the same registry type using both a named nested class and `[KnownType]` fields. Doing so produces
`ASPIREC4005`.

### Validation severity

Without an explicit strict setting, a registry class enables suggestion-level validation. Severity can be configured at
three levels, from broadest to most specific:

1. The `AspireC4Strict` MSBuild property.
2. `[LikeC4Registry(Strict = ...)]` for the registry.
3. `[Severity(...)]` on a named nested class, or `KnownType.Strict` on an individual field.

```csharp
[LikeC4Registry(Strict = LikeC4Severity.Warning)]
internal static class ArchitectureRegistry
{
    [Severity(LikeC4Severity.Error)]
    public static class Tags
    {
        public const string External = "external";
    }

    [KnownType(LikeC4RegistryType.Group, Strict = LikeC4Severity.Off)]
    public const string UnvalidatedGroup = "Temporary";
}
```

`LikeC4Severity` supports `Inherit`, `Off`, `Suggestion`, `Warning`, and `Error`.

The project-wide setting can be placed in the AppHost project or `Directory.Build.props`:

```xml
<PropertyGroup>
  <AspireC4Strict>warning</AspireC4Strict>
</PropertyGroup>
```

Accepted `AspireC4Strict` values are:

| Value | Behavior |
| --- | --- |
| `off` or an unset/unknown value | Disables DSL-file strict validation |
| `suggestion` | Reports undeclared DSL values as suggestions |
| `warning` | Reports undeclared DSL values as warnings |
| `error`, `true`, `yes`, or `all` | Reports undeclared DSL values as errors |
| `allincludingmetadata` | Error-level validation including metadata keys |

Metadata-key comparison is case-insensitive and normalizes punctuation and whitespace to underscores. For example,
`Azure SKU`, `azure sku`, and `Azure_SKU` identify the same key.

To disable all AspireC4 source-generator diagnostics while retaining the injected registry types:

```xml
<PropertyGroup>
  <DisableAspireC4SourceGenerator>true</DisableAspireC4SourceGenerator>
</PropertyGroup>
```

### Validate LikeC4 files

Add `.c4` or `.likec4` specification files as compiler additional files, then set `AspireC4Strict`:

```xml
<ItemGroup>
  <AdditionalFiles Include="likec4/**/*.c4" />
  <AdditionalFiles Include="likec4/**/*.likec4" />
</ItemGroup>

<PropertyGroup>
  <AspireC4Strict>warning</AspireC4Strict>
</PropertyGroup>
```

Tags, element kinds, and relationship kinds in `specification` blocks are merged with registry-class definitions.

### Diagnostics

| ID | Meaning |
| --- | --- |
| `ASPIREC4001` | A tag passed to `.WithTag()` is undeclared |
| `ASPIREC4002` | An element or relationship kind passed to `.WithKind()` is undeclared |
| `ASPIREC4003` | More than one class in the assembly has `[LikeC4Registry]` |
| `ASPIREC4004` | A group passed to `.WithLikeC4Group()` is undeclared |
| `ASPIREC4005` | A registry type uses both a nested class and `[KnownType]` fields |
| `ASPIREC4006` | A metadata key passed to `.WithMetadata()` is undeclared |
| `ASPIREC4007` | A nested class in the registry uses a name that is not a recognized registry type |

## Breaking changes in the Source Generator Framework migration

The move to the current `Purview.SourceGeneratorFramework` changed the registry rules, the generated file names and
the packaging. The [Migration Guide](docs/wiki/Migration.md#source-generator-migration) lists each change and what to do.

## Documentation

- [Homepage](https://purview.dev/projects/aspirec4/)
- [Documentation](https://purview.dev/docs/aspirec4/)


