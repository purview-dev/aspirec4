# AspireC4.Hosting

[![NuGet version](https://img.shields.io/nuget/v/AspireC4.Hosting.svg)](https://www.nuget.org/packages/AspireC4.Hosting)

An [Aspire](https://learn.microsoft.com/en-us/dotnet/aspire/) integration that generates a live
[LikeC4](https://likec4.dev) architecture diagram from your AppHost's resource graph, and hosts it in
the Aspire dashboard. A companion package adds, opt-in, a live **Entity Framework Core ER diagram** of
your `DbContext` types beside it — see
[ER diagrams from Entity Framework Core](#er-diagrams-from-entity-framework-core).

## Prerequisites

- **The .NET 11 SDK** to build the AppHost. The package's source generator runs inside the compiler
  and is built against Roslyn 5.12; an older SDK reports `CS9057` and skips it, which drops the
  `ASPIREC4xxx` validation and the `[LikeC4Registry]` types.
- **A `net10.0` or `net11.0` AppHost.** This package ships both assets; an AppHost targeting
  `net10.0` (the Aspire AppHost framework) resolves the `net10.0` one. .NET 8 and .NET 9 are not
  supported.
- **Aspire 17 or later** — a `Microsoft.NET.Sdk` AppHost referencing `Aspire.Hosting.AppHost`. Aspire 13 is
  out of support and is not built or tested against.
- **Docker** (or Podman) for the default LikeC4 sidecar container.
- Optional: a local Node.js CLI runtime (`npx`, `pnpm`, `yarn`, `bun` or `deno`) if you call
  `.WithLocalCLI()` instead.

The [requirements page](https://purview.dev/docs/aspirec4/requirements/)
has the detail behind each of these.

Container image exports verify bind sharing through `Purview.Containers.Environment`, using
`alpine:3.19` by default. Offline environments must preload the probe image or set
`CONTAINER_ENVIRONMENT_PROBE_IMAGE`. For a daemon inside WSL or a shared remote filesystem,
also install `Purview.Containers.Aspire` and call `builder.AddContainerEnvironment()`
to adapt the live sidecar's mounts. See the
[container environment guide](https://github.com/purview-dev/containers/blob/main/src/src/Environment/Sdk/README.md)
for verified path mappings, write permissions and remote-host limitations.

## Installation

Add the package to the **AppHost** project:

```bash
dotnet add package AspireC4.Hosting
```

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <PackageReference Include="Aspire.Hosting.AppHost" />
    <PackageReference Include="AspireC4.Hosting" />
  </ItemGroup>
</Project>
```

## Quick start

```csharp
var builder = DistributedApplication.CreateBuilder(args);

builder.AddAspireC4();

builder.AddProject<Projects.Api>("api");

builder.Build().Run();
```

When the AppHost starts, this writes `./.aspirec4/likec4/model.gen.c4` and starts the LikeC4 server.
The diagram refreshes as the Aspire app changes. Open it from the `aspirec4` resource in the dashboard.

## Screenshots

Both diagrams — the architecture diagram from `AddAspireC4()`, and the optional ER diagram from
`WithEntityFrameworkDiagram()` — are captured from the sample AppHost in this
[repository](https://github.com/purview-dev/aspirec4) and stored in `docs/images/screenshots/`.

| Architecture diagram (`AddAspireC4()`) | ER diagram (`WithEntityFrameworkDiagram()`) |
| --- | --- |
| ![AspireC4 architecture diagram of the sample AppHost: a Node app referencing Redis Commander, local Redis and Postgres in a local dev group, PgWeb, Azure Redis and Azure Postgres, with labelled relationships](https://raw.githubusercontent.com/purview-dev/aspirec4/main/docs/images/screenshots/architecture-diagram.png) | ![AspireC4 interactive ER diagram of the sample AppHost: five DbContext groups of tables with primary and foreign key badges and crow's-foot relationship edges](https://raw.githubusercontent.com/purview-dev/aspirec4/main/docs/images/screenshots/entity-framework-er-diagram.png) |

Your own diagrams export their views to `./.aspirec4/images/` on startup (`ExportImages`) — a PNG per
architecture view, and SVG and PNG for the ER diagram — which is the easiest way to capture one. The ER
diagram is not part of this package: it is added by
[`AspireC4.Hosting.EntityFrameworkCore`](#er-diagrams-from-entity-framework-core) on the builder
`AddAspireC4()` returns.

## Configuration

Configure the diagram in the `configure` callback, or through the `AspireC4` configuration section.

```csharp
builder.AddAspireC4(configure: options => options
    .WithTitle("Orders platform")
    .WithViewTitle("Architecture")
    .WithHideFromDashboard());
```

| Property | Default | Description |
| --- | --- | --- |
| `Title` | `null` | Title shown in the LikeC4 app |
| `ViewTitle` | `"Architecture"` | Title of the generated view |
| `ViewDescription` | `null` | Optional view description |
| `OutputDirectory` | `"./.aspirec4/likec4/"` | Where the generated `.c4` file is written |
| `ProjectDirectory` | `null` | An existing LikeC4 project to generate into and serve |
| `FileName` | `"model.gen"` | Generated file name without extension |
| `DisableHMR` | `false` | Disable Hot Module Replacement |
| `HMRPort` | `null` | Fixed HMR port. Allocated dynamically by default |
| `ContainerImageTag` | `null` (`latest`) | Pin the `ghcr.io/likec4/likec4` image tag |
| `AutoIconsEnabled` | `true` | Recognise each resource's technology and icon from its framework (including a .NET project's flavour), Aspire type or container image, and fuzzy-match the rest. See [Technology and icons](https://purview.dev/docs/aspirec4/generated-output/#technology-and-icons) |
| `TechnologyOverrides` | `[]` | App-wide rules that name the technology and icon by package, resource type or container image, before the built-in catalogue: `WithPackageTechnology`, `WithResourceTypeTechnology`, `WithContainerImageTechnology`. See [Overriding it](https://purview.dev/docs/aspirec4/generated-output/#overriding-it) |
| `HideFromDashboard` | `false` | Hide the LikeC4 sidecar from the dashboard |
| `IncludeAspireDashboardLinks` | `true` | Link diagram elements back to the Aspire dashboard |
| `ExportImages` | `true` | Export every view as an image to `./.aspirec4/images/` when the model changes |
| `ImageFormats` | `{Png}` | `Png` and/or `Jpg` |
| `UseLegacyLayout` | `false` | Restore the original output paths and dashboard names |
| `ExtensionsDirectory` | `"./likec4-extensions"` | Hand-written `.c4` files beside the AppHost, included automatically when the folder exists |
| `GenerateGitIgnoreFile` | `true` | Write `.gitignore` files that keep the generated model out of git |

### Run LikeC4 locally instead of in a container

```csharp
builder.AddAspireC4().WithLocalCLI();
```

### Source control and your own LikeC4 files

Add nothing to `.gitignore`: AspireC4 writes its own beside the generated files, naming only what it
writes, and never replaces one it did not write. The exported images stay visible to git so they can be
committed. Files are written only when their content changes, so restarting an unchanged application
touches nothing.

Hand-written `.c4` files — people, external systems, `extend` blocks for generated elements, extra
views — go in a `likec4-extensions/` folder beside the AppHost, which is included automatically. See
[Source control](https://purview.dev/docs/aspirec4/generated-output/#source-control)
and
[Extending the generated model](https://purview.dev/docs/aspirec4/generated-output/#extending-the-generated-model).

### Use your own LikeC4 project

Serve a LikeC4 project you already maintain. The generated model is added to it as one more file, and
your `likec4.config.json`, `.c4` sources and views are left alone.

```csharp
builder.AddAspireC4(configure: options => options
    .WithLikeC4ProjectFolder("../../architecture"));

builder.AddProject<Projects.Api>("api")
       .WithLikeC4Element("cloud.backend.api");   // attach live state to an element you declared
```

## Describing resources

```csharp
var db = builder.AddPostgres("pg").AddDatabase("orders");

builder.AddProject<Projects.Api>("api")
    .WithLikeC4Details(details => details
        .WithLabel("Public API")
        .WithTechnology(".NET")
        .WithDescription("The public HTTP API surface.")
        .WithIcon("tech:dotnet")
        .WithTag("backend"))
    .WithLikeC4ConnectionReference(db, opts => opts.WithLabel("Persists orders"))   // also calls WithReference
    .WithLikeC4Group("Platform");

builder.AddContainer("debug-tools", "busybox")
    .ExcludeFromLikeC4();
```

Each element also records where it comes from, with no code: a local .NET, Node, Bun, Python or Go
project gets its `project-path` (relative to the AppHost) and its runtime version, and a container gets its
full `container-image` reference and tag. See
[where each resource comes from](https://purview.dev/docs/aspirec4/configuration/customizing-resources/#where-each-resource-comes-from).

## Compile-time validation

The package includes a source generator that checks the values passed to `.WithTag()`, `.WithKind()`,
`.WithLikeC4Group()` and `.WithMetadata()` against a registry class in your AppHost. You do not need
to reference anything else.

```csharp
using Aspire.Hosting.AspireC4;

[LikeC4Registry(Strict = LikeC4Severity.Warning)]
internal static class ArchitectureRegistry
{
    public static class Tags
    {
        public const string Backend = "backend";
    }

    public static class Groups
    {
        public const string Platform = "Platform";
    }
}
```

Set the project-wide severity with `<AspireC4Strict>warning</AspireC4Strict>`, and add your `.c4`
files as `<AdditionalFiles>` to validate against their `specification` blocks too. The diagnostics are
`ASPIREC4001` to `ASPIREC4007`.

## TypeScript AppHosts

The same API is exported to TypeScript AppHosts in camel case (`addAspireC4`, `withLikeC4Details`, …).
Add `"AspireC4.Hosting"` to the `packages` in `aspire.config.json` and run `aspire restore`.

## ER diagrams from Entity Framework Core

Add [`AspireC4.Hosting.EntityFrameworkCore`](https://www.nuget.org/packages/AspireC4.Hosting.EntityFrameworkCore)
to the AppHost and call `.WithEntityFrameworkDiagram()` to add a live ER diagram of your `DbContext`
types, linked from the architecture diagram.

It is **additive, and optional**: `AddAspireC4()` stays exactly as it is, and
`WithEntityFrameworkDiagram()` is an extension on the builder it returns, so the two diagrams run side by
side — or you keep the architecture diagram on its own and never install the package. The ER diagram has
its own renderers (`Interactive` by default, plus `Mermaid`, `Dbml` and `D2`) and options; see that
package's README.

## More information

- [Full documentation](https://purview.dev/docs/aspirec4/)
- [Repository, samples and the complete option reference](https://github.com/purview-dev/aspirec4)
