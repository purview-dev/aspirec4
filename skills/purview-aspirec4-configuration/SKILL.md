---
name: purview-aspirec4-configuration
description: >-
  Use when tuning AspireC4DiagramOptions - the view and title settings, output directory and
  generated file, the LikeC4 container tag and HMR, icon inference, Aspire metadata injection and
  dashboard links, the dashboard row lifecycle (Start/Stop/Restart and Start All/Stop All/Restart All
  with WithExplicitStart) and row type labels, run-state tags and styles, additional DSL files and image
  aliases, exporting the views as images on startup, and the security note on embedding the Aspire token.
  Also use when
  deciding what to put in .gitignore for .aspirec4/ (nothing - AspireC4 writes its own), when generated
  files change on every run, or when adding hand-written LikeC4 files in likec4-extensions/.
metadata:
  product: AspireC4
  repository: purview-dev/aspirec4
---

# Configuring the diagram

```csharp
builder.AddAspireC4(options =>
    options
        .WithTitle("My App")
        .WithAutoIcons(false)
        .WithHideFromDashboard("Architecture")
);
```

Options also bind from configuration under the **`AspireC4`** section, applied **on top of** the
builder-time snapshot — so `"AspireC4": { "ViewTitle": "Architecture" }` in `appsettings.json`, or a
matching environment variable, overrides the callback. That is the answer to "why is my callback
value being ignored".

Every property has a matching fluent `With*` method.

## View and output

| Property | Default | Description |
| --- | --- | --- |
| `GeneratedViewId` | `null` (`index`) | the view ID emitted in the generated `.c4` file. Change it if it clashes with a hand-authored view |
| `DefaultViewId` | `"index"` | the view ID in the `/view/{id}` URL the dashboard links to; `null`/empty links to the server root |
| `Title` | `null` | title shown in the LikeC4 application |
| `ViewTitle` | `"Architecture"` | title shown in the generated view |
| `ViewDescription` | `null` | optional description; Markdown in recent LikeC4 versions |
| `OutputDirectory` | `"./.aspirec4/likec4/"` | where the generated `.c4` file is written |
| `FileName` | `"model.gen"` | file name, without extension |
| `ProjectDirectory` | `null` | an existing hand-authored LikeC4 project to generate into and serve — `WithLikeC4ProjectFolder(path)` |
| `UseLegacyLayout` | `false` | restores the original paths (`./likec4/gen/`, `./erd/gen/`) and flat dashboard names. A compatibility shim |
| `GenerateConfigFile` | `true` | emit a `likec4.config.json` into the output directory |

## Legacy layout

`UseLegacyLayout` / `WithLegacyLayout()` turns on **legacy mode**: the whole original layout, not just
the architecture diagram's path.

- Architecture output: `./likec4/gen/` instead of `./.aspirec4/likec4/`.
- ER output: `./erd/gen/` instead of `./.aspirec4/erd/`. There is no separate ER switch; the ER diagram
  follows the architecture diagram so the two cannot disagree.
- Dashboard rows stay flat as `aspirec4` and `aspirec4-er`, with no shared parent and no `-likec4`
  suffix.

```csharp
builder.AddAspireC4(options => options.WithLegacyLayout());
```

It can also be set from configuration — `"AspireC4": { "UseLegacyLayout": true }` or
`AspireC4__UseLegacyLayout=true` — and, unlike most options, is read when the builder runs rather than
when the runtime options are resolved. An explicit `OutputDirectory` still wins over the legacy
default, and `WithLikeC4ProjectFolder` is unaffected: generated output always stays beneath the project
being served.

It is a compatibility shim and will be removed in a future major version. Prefer the new layout —
remove the old `likec4/gen/` and `erd/gen/` ignore entries, since AspireC4 writes its own — and update
anything that addresses the `aspirec4` resource by name.

## Server, container and hot reload

| Property | Default | Description |
| --- | --- | --- |
| `ContainerImageTag` | `null` (`latest`) | pin `ghcr.io/likec4/likec4`. **Ignored with `.WithLocalCLI()`** |
| `CheckLatestImageVersion` | `true` | on the `latest` tag, run a throwaway container at startup to resolve the real version, so version-gated features are configured correctly |
| `DisableHMR` | `false` | disable the Hot Module Replacement channel |
| `HMRPort` | `null` (dynamic) | a fixed HMR port where LikeC4 supports it (v1.57+); ignored on older versions, which always use `24678` |
| `ExternalProcessTimeoutSeconds` | `30` | how long to wait for an external process before killing it |
| `FormatGeneratedFile` | `false` | run `npx likec4 format --files <file>` after writing. **Failures are ignored** |

`CheckLatestImageVersion` exists because `latest` does not tell you what it is: a feature gated on
LikeC4 v1.57 cannot be configured correctly without resolving the actual version first. The probe
pulls the image (`--pull always`, like the server), so it waits up to 300 s or
`ExternalProcessTimeoutSeconds`, whichever is larger; when it fails, the tag is used as-is, HMR falls back to the fixed port, and the diagram's Console tab
says why. Pin `ContainerImageTag` to skip it.

## The dashboard

| Property | Default | Description |
| --- | --- | --- |
| `HideFromDashboard` | `false` | hide the sidecar and surface the diagram as a link/command on project resources |
| `DashboardLinkDisplayName` | `"Architecture Diagram"` | the display name when hidden |
| `IncludeAspireDashboardLinks` | `true` | link each element to the dashboard console and structured-logs pages. Requires `AutoIncludeAspireMetadata.Links` |
| `IncludeAspireTokenInDashboardLinks` | `false` | **security risk** — see below |
| `IncludeAspireC4InternalResource` | `false` | include the AspireC4 server resource itself, for debugging |

> **`IncludeAspireTokenInDashboardLinks` embeds the Aspire browser token in generated links.** The
> token grants the same access as a browser session, and it is written **into the diagram file**,
> which may be shared or committed. Keep it off for normal development, and if you do enable it,
> consider excluding the generated file from source control.

### Starting, stopping and restarting the diagrams

Each visible row carries **Start**, **Stop** and **Restart** that forward to the hidden sidecar, and the
shared `aspirec4` parent row offers **Start All** / **Stop All** / **Restart All** that drive every diagram
beneath it. The parent's own state is the aggregate of its children's: it stays **Running** while any
diagram beneath it is up, and only reads as stopped once every one of them has stopped. Its actions follow
the children too — **Start All** is offered while any diagram is down, **Stop All** and **Restart All**
while any is up — so a single stopped diagram can be restarted from the parent row. The rows read with a
human-readable type label — **AspireC4 architecture diagram**, **AspireC4 ER diagram**, and **AspireC4
diagrams** for the parent — rather than the raw resource type.

`AddAspireC4()` starts the LikeC4 server with the application. To make the diagram opt-in, call the standard
Aspire `WithExplicitStart()` on the returned builder:

```csharp
builder.AddAspireC4().WithExplicitStart();
```

AspireC4 moves the annotation to the sidecar and defers the launch-time work — the LikeC4 version probe and
the image export — until the diagram is started, so an explicitly-started diagram costs nothing at launch.
`WithExplicitStart()` works the same way on the ER diagram (`WithEntityFrameworkDiagram()` and the
standalone `AddAspireC4EntityFramework()`); the AppHost CLI can start any of them too.

## Icons, metadata and state

| Property | Default | Description |
| --- | --- | --- |
| `AutoIconsEnabled` | `true` | recognise each resource's technology label and icon — framework from `package.json`/`pyproject.toml`/`requirements.txt` (Astro on Vite reads as Astro) or a .NET project's SDK, packages and framework references (ASP.NET Core, gRPC, YARP, Orleans, Functions, Worker Service; otherwise `.NET`), an installer by its package manager (npm, pnpm, Yarn…), Aspire type (Azure services by their Azure name; Azurite, emulators and `RunAsContainer()` labelled), or container image — then fuzzy-match the rest. A recognised technology never guesses an icon. An explicit `WithTechnology`/`WithIcon` always wins |
| `UseDotIfAvailable` | `true` | use GraphViz `dot` for more accurate icon inference when it is on `PATH` |
| `IconResolvers` | `[]` | custom resolvers, evaluated **before** built-in inference |
| `TechnologyOverrides` | `[]` | app-wide `TechnologyOverride` rules, checked **before** the catalogue: `WithPackageTechnology` (npm, Python, or a .NET package/framework reference/SDK), `WithResourceTypeTechnology` (full or short type name, or `<T>`), `WithContainerImageTechnology`. Package rules are checked before type rules, and type rules before image rules; within a kind, the first registered wins. A rule's icon applies even with auto icons off; a rule without one has its icon matched from the label. Per-resource `WithLikeC4Details` still wins |
| `AutoIncludeAspireMetadata` | `All` | `None`, `Metadata` (`aspire-name`, `aspire-type`, plus `project-path` and the runtime version for local projects, and `container-image` for containers; see `purview-aspirec4-resources`), `Links` (endpoint URLs), or `All` |
| `NormaliseMetadataBehaviour` | `Normalise` | how invalid characters in metadata keys are handled: `Normalise`, `NormaliseLowercase`, or `Throw` |
| `ExcludedResourceTypes` | `{ParameterResource}` | types excluded from the diagram, including subclasses |
| `ExcludedResourceTypeNames` | `{"Aspire.Hosting.Azure.AzureEnvironmentResource"}` | the same by full type name; the only form a TypeScript, Go or Python AppHost can use |
| `StateTagMap` | `{}` | override the `aspire-run-state-*` tag for a given state; `null` suppresses it |
| `IncludeDefaultStateStyles` | `true` | emit default `style element.tag = #aspire-run-state-* {}` rules |

`ParameterResource` is excluded by default because that is where `AddParameter()`/`WithParameter()`
puts passwords and secrets.

## DSL, specification and assets

| Property | Default | Description |
| --- | --- | --- |
| `RelationshipKindSyntax` | `Dot` | `Dot` (`SOURCE .KIND TARGET`) or `Bracket` (`SOURCE -[KIND]-> TARGET`) |
| `ElementKindSpecs` | `[]` | custom element kinds emitted in the `specification {}` block — style, notation, technology |
| `RelationshipKindSpecs` | `[]` | custom relationship kinds in the same block |
| `AdditionalDSLFiles` | `[]` | extra user-managed `.c4` files copied into the output directory and synced to the container volume |
| `AdditionalDSLFolders` | `[]` | directories scanned recursively for `.c4` files, added to `include.paths` in the generated config |
| `ImageAliases` | `{}` | alias definitions (keys begin with `@`) written to `imageAliases` in the generated config |
| `ConfigFileMetadata` | `{}` | extra metadata for the generated `likec4.config.json` |
| `ExtensionsDirectory` | `"./likec4-extensions"` | a folder of hand-written `.c4` files beside the AppHost, **included automatically when it exists**; `null`/empty turns it off |
| `GenerateGitIgnoreFile` | `true` | write `.gitignore` files naming the generated files — see *Source control* below |

### Hand-written LikeC4 files

Put people, external systems, `extend` blocks and extra views in `likec4-extensions/` beside the
AppHost — no call needed. It joins `include.paths` and the container mount exactly like
`WithAdditionalDSLFolder`. Generated element ids are the Aspire resource names, with any character
other than a letter, digit or `_` turned into `_`, so `extend data_service { ... }` and `customer -> data_service` work and stay stable while the resources keep their names. A kind the file uses must
be declared in its own `specification` block. `WithExtensionsFolder(path)` uses another folder;
`WithoutExtensionsFolder()` turns the convention off. It does not apply with `WithLikeC4ProjectFolder`,
whose project already holds the hand-written files. This replaces a separate LikeC4 project that read a
committed `model.gen.c4`.

## Image export

Every view is written out as an image whenever the generated model changes — on by default.

| Property | Default | Description |
| --- | --- | --- |
| `ExportImages` | `true` | write each view out as an image when the generated model changes |
| `ImageFormats` | `{Png}` | `Png` and/or `Jpg`. **There is no SVG** — see below |
| `ImageExportDirectory` | `null` (`./.aspirec4/images/`) | where images are written; relative paths resolve against the **AppHost directory** |
| `ImageExportTimeoutSeconds` | `300` | cap on one `likec4 export` invocation |
| `ContainerRuntimeCommand` | `"docker"` | the runtime for the one-shot export container; set to `podman` where that is what Aspire uses |

**Both diagrams export into the same folder**, `./.aspirec4/images/`, so there is one place to look
rather than one per diagram:

```text
apphost/.aspirec4/images/
  architecture-index.png        <- architecture diagram, one file per view
  architecture-services.png
  schema.svg                    <- ER diagram
  schema.png
```

The architecture diagram's files carry an `architecture-` prefix, because `likec4 export` names a file
after its view id and a bare `index.png` says nothing in a shared folder. The ER diagram row in the
dashboard carries an **Images** property with the resolved path and an **Open Diagram Images** command
that opens the folder.

Because the default is resolved from the AppHost directory rather than from `OutputDirectory`, setting
`ImageExportDirectory` on only one of the two diagrams splits them apart again.

**`likec4 export` has no SVG format.** It renders by screenshotting each view in a headless browser, and
offers only `png` and `jpg`. For a vector, export the model and render it with another tool. The ER
diagram *does* export SVG, because it renders through d2 — see `purview-aspirec4-entityframework`.

Two consequences follow from the headless browser:

- Export takes tens of seconds and needs a Chromium. Container mode (the default) gets one from the
  `ghcr.io/likec4/likec4` image, which already carries it; **`WithLocalCLI()` mode needs a Playwright
  Chromium installed on the host.**
- It runs in the background, so startup is never delayed.

Nothing is rendered, and **no container is started**, unless the output would differ:

| Situation | Exports? |
| --- | --- |
| Identical model regenerated by state churn | no |
| AppHost restarted over an unchanged model | no — a stamp file beside the images records what they were rendered from |
| Model changed, or a format added | yes |
| Images deleted | yes — the stamp is only trusted when the files it describes still exist |
| `aspire publish` | **never** |

Publish is skipped outright: an export is fire-and-forget, so it would be killed part-way through when
publish exits, and publish is expected to be hermetic rather than reaching for a container runtime a
build agent may not have.

### Source control: nothing to add

**Do not add `.aspirec4/` entries to the repository's `.gitignore`.** AspireC4 writes its own, beside
what it generates:

| Directory | `.gitignore` written there ignores | Left visible to git |
| --- | --- | --- |
| `likec4/` (architecture output) | `model.gen.c4`, the generated `likec4.config.json`, copies of `AdditionalDSLFiles` | anything else |
| `erd/` (ER output) | the diagram, the viewer files, `vendor/` | anything else |
| `images/` | the `.aspirec4-*` stamps only | **the exported images** — commit them |

- Each file names exactly what AspireC4 writes, anchored to its directory, so a directory shared with
  hand-written files does not hide them.
- A `.gitignore` AspireC4 did not write is never overwritten; its own start with `# Written by AspireC4.`
- Every generated file is written **only when its bytes change**, compared against the file on disk, and
  the headers carry no timestamp, so a restart of an unchanged application touches nothing.
- A hand-written `**/.aspirec4/` entry still works but also hides the images, which defeats committing them.

`GenerateGitIgnoreFile` (default `true`) / `WithoutGitIgnoreFileGeneration()` turns it off, for a
repository that commits the model on purpose. Expect diffs then: the architecture model carries this
run's ports, dashboard links and run states.

Image export caches differently per diagram:

- **ER diagram** — fully cached. From the EF model alone, so a restart over an unchanged schema renders
  nothing.
- **Architecture diagram** — usually re-rendered on each run, because the run-state tags settle during
  startup and the stamp rarely matches. A render that comes out identical leaves the existing image
  untouched, so the cost is a background render, not a changed file.
Failures are best-effort: they are reported and the generated `.c4` model is unaffected.

```csharp
builder.AddAspireC4(options => options.WithoutImageExport());
builder.AddAspireC4(options => options
    .WithImageExport(LikeC4ImageFormat.Png, LikeC4ImageFormat.Jpg)
    .WithImageExportDirectory("docs/diagrams")   // relative to the AppHost directory
);
```

`WithImageExport()` with no format turns export off, the same as `WithoutImageExport()`.

## The fluent surface

```csharp
WithGeneratedViewId(string?)              WithDefaultViewId(string?)
WithTitle(string?)                        WithViewTitle(string)          WithViewDescription(string?)
WithOutputDirectory(string)               WithFileName(string)
WithHMRDisabled(bool = true)
WithContainerImageTag(string?)            WithCheckLatestImageVersion(bool = true)
WithAutoIcons(bool = true)                WithUseDotIfAvailable(bool)
WithIconResolver(Func<IconResolverContext, string?>)
WithPackageTechnology(string packageName, string technology, string? icon = null)
WithResourceTypeTechnology(string typeName, string technology, string? icon = null)
WithResourceTypeTechnology<T>(string technology, string? icon = null)
WithContainerImageTechnology(string image, string technology, string? icon = null)
WithHideFromDashboard(string displayName = "Architecture Diagram")
WithRelationshipKindSyntax(LikeC4RelationshipKindSyntax)
WithFormatGeneratedFile(bool = true)
WithAutoIncludeAspireMetadata(AspireMetadataInclusion)
WithNormaliseMetadataBehaviour(NormaliseMetadataBehaviour)
WithoutConfigFileGeneration()
WithAspireDashboardLinks(bool = true)     WithAspireTokenInDashboardLinks(bool = true)
WithDefaultStateStyles(bool = true)       WithStateTag(string state, string? tag)
WithElementKindSpec(LikeC4ElementKindSpec)
WithRelationshipKindSpec(LikeC4RelationshipKindSpec)
WithAdditionalDSLFile(string)             WithAdditionalDSLFolder(string)
WithExtensionsFolder(string)              WithoutExtensionsFolder()
WithoutGitIgnoreFileGeneration()
WithImageAliasFolder(string, string)
WithExcludedResourceType<T>()             WithoutExcludedResourceType<T>()
WithExcludedResourceType(string)          WithoutExcludedResourceType(string)
WithIncludeAspireC4InternalResource(bool)
WithLegacyLayout()                        WithLikeC4ProjectFolder(string)
WithImageExport(params LikeC4ImageFormat[])
WithImageExportDirectory(string)          WithoutImageExport()
```

## Related skills

`purview-aspirec4-quickstart` for installing and running it, `purview-aspirec4-resources` for
per-resource customisation, `purview-aspirec4-enrichment` for curating an existing AppHost's diagram
(groups, tag and kind styling, excluding Aspire's build plumbing),
`purview-aspirec4-validation` for the registry that keeps the kind
and tag strings honest, and `purview-aspirec4-entityframework` for the Entity Framework Core ER
diagram and its own options.
