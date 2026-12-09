# Getting Started

This guide walks through installing AspireC4 and generating your first live architecture diagram.

## Prerequisites

- **The .NET 11 SDK** to build the AppHost, which can target `net10.0` or `net11.0`. An older SDK skips AspireC4's source generator.
- **Aspire 17 or later** — a `Microsoft.NET.Sdk` AppHost referencing `Aspire.Hosting.AppHost`. Aspire 13 is out of support and is not built or tested against; see [Requirements](Requirements.md#aspire).
- **Docker** is used by default to run the LikeC4 sidecar container.
- Optional: a local Node.js CLI runtime (`npx`, `pnpm`, `yarn`, `bun`, or `deno`) if you call `.WithLocalCLI()`.

[Requirements](Requirements.md) owns the detail: why the SDK matters, the target frameworks each package ships, and what the optional packages need.

## Installation

Add AspireC4 to the AppHost project:

```bash
dotnet add package AspireC4.Hosting
dotnet add package Aspire.Hosting.AppHost
```

An AppHost project should contain the equivalent of:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <PackageReference Include="Aspire.Hosting.AppHost" />
    <PackageReference Include="AspireC4.Hosting" />
  </ItemGroup>
</Project>
```

> [!NOTE]
> The generator, registry attributes, and enums are injected automatically by the `AspireC4.Hosting` package. Do not declare or reference a separate `AspireC4.SourceGenerators` package.

## Quick start

Add the visualization to your AppHost:

```csharp
var builder = DistributedApplication.CreateBuilder(args);

builder.AddAspireC4();

builder.Build().Run();
```

That is all it takes. On startup AspireC4:

1. Writes the generated model to `./.aspirec4/likec4/model.gen.c4` (relative to the AppHost's directory).
2. Starts the official `ghcr.io/likec4/likec4` container as a sidecar resource named `aspirec4`.
3. Refreshes the diagram whenever the Aspire application changes — for example when a resource transitions to `Running` or `Exited`.

Open the Aspire dashboard and select the `aspirec4` resource (or its **View LikeC4 Diagram** link) to see the live diagram.

> [!NOTE]
> **Upgrading an existing AppHost?** 17.0 adds Aspire 17 and renames a few TypeScript binding calls; from
> an older release, generated output also moved under `./.aspirec4/`, and `WithLegacyLayout()` keeps the
> old paths and dashboard rows. See [Migration](Migration.md).

## What you get

The architecture diagram is the base: drawn from the Aspire resource graph, with each resource's kind,
technology, relationships, groups and live state. The optional **Entity Framework Core ER diagram** sits
beside it, built from your `DbContext` types and linked from the architecture diagram — see
[Entity Framework Core ER Diagrams](Entity-Framework-Diagrams.md).

| Architecture diagram (`AddAspireC4()`) | ER diagram (`WithEntityFrameworkDiagram()`) |
| --- | --- |
| ![AspireC4 architecture diagram of the sample AppHost, with a local dev group and labelled relationships](https://raw.githubusercontent.com/purview-dev/aspirec4/main/docs/images/screenshots/architecture-diagram.png) | ![AspireC4 interactive ER diagram of the sample AppHost, with one group per DbContext, key badges and crow's-foot relationship edges](https://raw.githubusercontent.com/purview-dev/aspirec4/main/docs/images/screenshots/entity-framework-er-diagram.png) |

Both are captured from the sample AppHost in the repository. Every view is also exported to
`./.aspirec4/images/` on startup — a PNG per architecture view, and SVG and PNG for the ER diagram —
which is the quickest way to see your own result without opening the dashboard.

## Customize the diagram

Pass a configuration callback to `AddAspireC4`:

```csharp
builder.AddAspireC4(options =>
    options
        .WithTitle("My distributed application")
        .WithViewTitle("Architecture")
        .WithViewDescription("Generated from the Aspire resource graph")
);
```

See [Configuration](configuration/README.md) for the full options reference and [Customizing Resources](configuration/Customizing-Resources.md) for per-resource details.

## Add an ER diagram too (optional)

The architecture diagram is the base: `AddAspireC4()` is all you need, and you can stop there. To add a
linked ER diagram of your Entity Framework Core `DbContext` types as well, install the second AppHost
package and call one more method on the builder `AddAspireC4()` returns:

```bash
dotnet add package AspireC4.Hosting.EntityFrameworkCore
```

```csharp
var builder = DistributedApplication.CreateBuilder(args);

builder.AddAspireC4()
       .WithEntityFrameworkDiagram();

builder.AddProject<Projects.Api>("api");

builder.Build().Run();
```

The dashboard then shows both diagrams under one `aspirec4` parent row, and each contributing project is
linked to the ER diagram. Output moves to `./.aspirec4/erd/`, beside the architecture diagram's
`./.aspirec4/likec4/`.

Two more optional packages raise the fidelity of the ER model — `AspireC4.EntityFrameworkCore` in the
project declaring the `DbContext`, and `AspireC4.EntityFrameworkCore.ModelDump` in the project owning the
EF Core provider. Both are opt-in by reference alone. See
[Entity Framework Core ER Diagrams](Entity-Framework-Diagrams.md).

## Use a local CLI instead of Docker

When Docker is not available, or you prefer a local Node.js-based workflow:

```csharp
builder.AddAspireC4().WithLocalCLI();
```

The first runtime available on the system `PATH` is selected automatically (npx → pnpm → yarn → bun → deno). See [Local CLI Runtimes](configuration/Local-CLI.md).

## Run the TypeScript sample

AspireC4 works from C#, TypeScript, Go and Python AppHosts, with the same API names in each. See [AppHost languages](apphosts/README.md) for how they compare, and the [TypeScript](apphosts/TypeScript.md), [Go](apphosts/Go.md) and [Python](apphosts/Python.md) pages for each API and a runnable sample.

## Next pages

- [Configuration](configuration/README.md)
- [Customizing Resources](configuration/Customizing-Resources.md)
- [Entity Framework Core ER Diagrams](Entity-Framework-Diagrams.md)
- [Generated Output](Generated-Output.md)
- [Dashboard Integration](Dashboard-Integration.md)
- [Source Generator Validation](configuration/Source-Generator.md)