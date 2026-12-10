# Dashboard Integration

AspireC4 integrates with the Aspire dashboard so the diagram is easy to reach and links back to resource telemetry.

## The sidecar resource

`AddAspireC4()` creates an `aspirec4` resource (name configurable via the `name` parameter) of container type. Its state, URLs, and properties are forwarded from the inner LikeC4 server resource, which is always kept hidden. The dashboard shows:

- A **View LikeC4 Diagram** URL on the resource, opening `/view/index` (or the `DefaultViewId`).
- The **LikeC4 Version** property, resolved from the pinned tag or the startup version check.
- The server's console logs, relayed onto the outer resource's Console tab.
- A human-readable type label — **AspireC4 architecture diagram** — rather than the raw `Container` type.

## Grouping multiple diagrams

With only the architecture diagram registered, `aspirec4` is a single flat row. Registering a second diagram — `WithEntityFrameworkDiagram()` — nests both under a shared parent that takes over the `aspirec4` name:

```text
aspirec4                 # parent row, added only when there is more than one diagram
├── aspirec4-likec4      # the architecture diagram, renamed as it is nested
└── aspirec4-er          # the ER diagram, with its own sidecar nested beneath it
```

The parent runs nothing; it exists so the diagrams read as one feature rather than unrelated rows. It is not created when there is only one diagram to show, including when `HideFromDashboard` was set in the `AddAspireC4()` callback — a parent with one child is just an extra click. Each row carries a human-readable type label — **AspireC4 architecture diagram**, **AspireC4 ER diagram** and **AspireC4 diagrams** for the parent.

The grouping decision is made when the builder runs. Setting `HideFromDashboard` through configuration rather than the callback therefore leaves the parent in place.

Grouping and the `-likec4` rename replaced the original flat rows. `WithLegacyLayout()` keeps the flat `aspirec4` / `aspirec4-er` pair for an upgrade that changes nothing — see [Migration](Migration.md).

The parent row shows the **aggregate** of its children's states — `Running` while any diagram beneath it is up, a failure if any child failed, and `Exited` only once every child has stopped — rather than a fixed state, and it offers **Start All**, **Stop All** and **Restart All** that drive every diagram beneath it. Each action is offered while it would do something: **Start All** while any diagram is down (so a single stopped diagram can be brought back from the parent row), and **Stop All** / **Restart All** while any is up.

## Starting, stopping and restarting the diagrams

Each diagram row runs no process of its own — the work is done by the inner sidecar, which is kept hidden. To keep the row a useful single entry, AspireC4 forwards the standard lifecycle actions to that sidecar:

- **Start**, **Stop** and **Restart** appear on the diagram's row (and on the ER diagram's row) and forward to the sidecar. The actions are enabled by the sidecar's run state: Start while it is not running, Stop and Restart while it is.
- The server's console output stays on the row's Console tab, and its state and URLs are forwarded as before.

### Opting out of starting at launch

`AddAspireC4()` starts the LikeC4 server with the application. To make the diagram opt-in, call the standard Aspire `WithExplicitStart()` on the returned builder:

```csharp
builder.AddAspireC4().WithExplicitStart();
```

AspireC4 moves the annotation to the sidecar and defers the launch-time work — the LikeC4 version probe and the image export — until the diagram is actually started, so an explicitly-started diagram costs nothing at launch. The same applies to the ER diagram (`WithEntityFrameworkDiagram()` followed by `WithExplicitStart()`). Start the diagram on demand from the **Start** action on its row, or from the AppHost CLI.

## Hiding the sidecar

When `HideFromDashboard` is set (via `WithHideFromDashboard(displayName)`), the `aspirec4` resource is also hidden and the diagram is instead surfaced on every **project** resource as:

- A **link** (`architecture-diagram`) injected into the project resource's URLs once the server is running.
- A **command** (`likec4-architecture-diagram`) that opens the diagram. The command is disabled until the LikeC4 server is `Running`.

`DashboardLinkDisplayName` controls the label shown (default `Architecture Diagram`).

## Dashboard links on diagram elements

`IncludeAspireDashboardLinks` (default `true`) adds links from each LikeC4 element back to the Aspire dashboard's console logs and structured logs pages for that resource. This requires `AutoIncludeAspireMetadata` to include `Links` (the default `All` includes it). The links are constructed at runtime once the dashboard URL is discovered.

### Security: browser tokens in links

`IncludeAspireTokenInDashboardLinks` (default `false`) embeds the Aspire browser token in those dashboard links so the browser is authenticated when the link is clicked (`/login?t=…&returnUrl=…`).

> [!WARNING]
> The token grants the same access as a browser session and is written into the generated diagram file, which may be shared or stored in an insecure location/source control. Only enable it if you understand the implications. Consider excluding the generated `.c4` file from source control and sharing it only over secure channels. For normal development, keep it disabled and navigate to the dashboard manually.

## View selection

The dashboard link opens `/view/{DefaultViewId}` (`index` by default — the ID of the auto-generated view). Set `DefaultViewId` to `null`/empty to link to the server root instead, which is useful when you prefer the LikeC4 server's own landing page. If you change `GeneratedViewId` in the generated file, set `DefaultViewId` to the same value so the dashboard link still opens the correct diagram.

## Hot Module Replacement

HMR keeps the diagram up to date in the browser as the file regenerates. The HMR endpoint is exposed in the dashboard (details view) and, on Windows/Docker Desktop, `CHOKIDAR_USEPOLLING`/`CHOKIDAR_INTERVAL` environment variables are set on the container so file changes are detected via polling. Disable HMR with `WithHMRDisabled()`. See [Configuration](configuration/README.md) for `HMRPort` behavior across LikeC4 versions.

## Next pages

- [Generated Output](Generated-Output.md)
- [Entity Framework Core ER Diagrams](Entity-Framework-Diagrams.md)
- [Configuration](configuration/README.md)