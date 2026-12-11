using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Aspire.Hosting.AspireC4.ApplicationModel;
using Aspire.Hosting.AspireC4.LikeC4.Annotations;
using Aspire.Hosting.AspireC4.LikeC4.Runtime;
using Aspire.Hosting.Eventing;
using Aspire.Hosting.Lifecycle;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Aspire.Hosting.AspireC4.Lifecycle;

/// <summary>
/// Aspire eventing subscriber that generates the LikeC4 <c>.c4</c> model file before the
/// application starts, and dynamically regenerates it whenever a resource changes state at runtime.
/// </summary>
[SuppressMessage(
	"Maintainability",
	"CA1506:Avoid excessive class coupling",
	Justification = "This class is complex because it handles many different resource types and state changes. However, I will come back to this at somepoint."
)]
sealed partial class AspireC4LifecycleHook(
	IOptions<AspireC4DiagramOptions> options,
	IOptions<ContainerWorkspaceOptions> workspaceOptions,
	ResourceNotificationService resourceNotificationService,
	ResourceLoggerService resourceLoggerService,
	IAspireC4LifecycleHookTelemetry telemetry,
	IConfiguration configuration
) : IDistributedApplicationEventingSubscriber, IDisposable
{
	// Well-known Aspire resource name for the dashboard process.
	public const string AspireDashboardResourceName = "aspire-dashboard";

	readonly ConcurrentDictionary<string, string?> _resourceStates = new(StringComparer.OrdinalIgnoreCase);

	// Maps resource name → externally-accessible endpoint URLs (from resource snapshots).
	// Populated by WatchResourceStatesAsync; used by WriteC4FileAsync to pass the correct
	// public-port URLs to LikeC4ModelBuilder.Build() instead of reading AllocatedEndpoint.
	readonly ConcurrentDictionary<string, ImmutableArray<(string Url, string Name)>> _resourceExternalUrls = new(
		StringComparer.OrdinalIgnoreCase
	);

	// Discovered at runtime once the aspire-dashboard resource starts.
	volatile string? _dashboardBaseUrl;

	// Discovered at runtime once the LikeC4 server is Running.
	// Contains the full public URL (scheme + host + port + path) from the server's snapshot,
	// e.g. "http://localhost:51234/view/index". Used by the dashboard command handler.
	volatile string? _diagramUrl;

	// Debounce: runs one write once a burst of state changes has settled, superseding the write of a
	// generation that a newer state change replaced. It owns its token source, so a superseded
	// generation no longer reads a disposed token and reports a regeneration failure that never was.
	readonly DebouncedWorkScheduler _regenerationScheduler = new(TimeSpan.FromMilliseconds(300), work =>
		_ = Task.Run(work, CancellationToken.None)
	);

	// The header-stripped body of the last .c4 file written to disk.
	// Used to skip writes when the generated content has not changed, preventing needless
	// file-system churn (and git noise) from state-change events.
	volatile string? _lastRawBody;

	// The resolved or configured exact version of the LikeC4 image (e.g. "1.57.0").
	// Set either from a pinned ContainerImageTag or by the latest-version check at startup.
	// When non-null, it is injected as a "Version" metadata property on the AspireC4Resource.
	volatile string? _resolvedLikeC4Version;

	public Task SubscribeAsync(
		IDistributedApplicationEventing eventing,
		DistributedApplicationExecutionContext executionContext,
		CancellationToken cancellationToken
	)
	{
		// Recorded before anything subscribes, because WriteC4FileAsync is reached from the publish path
		// too and has no other way to tell the two apart.
		_isPublishMode = executionContext.IsPublishMode;

		eventing.Subscribe<BeforeStartEvent>(
			async (evt, ct) =>
			{
				var aspirec4Resource = evt.Model.Resources.OfType<AspireC4Resource>().FirstOrDefault();
				_diagramResource = aspirec4Resource;
				var serverResource = aspirec4Resource?.InnerResource as LikeC4ServerResource;
				var localServerResource = aspirec4Resource?.InnerResource as LikeC4LocalServerResource;

				// The sidecar is diagram tooling, not architecture. Recorded here — before the first write
				// and before the publish branch below — because the callbacks that used to add it only run
				// when a container or CLI process starts: after this write, and never on publish.
				ExcludeSidecarFromModel(aspirec4Resource?.InnerResource, options.Value.IncludeAspireC4InternalResource);

				if (executionContext.IsPublishMode)
				{
					await WriteC4FileAsync(evt.Model, ct);
					telemetry.PublishMode();
					return;
				}

				// The consumer calls .WithExplicitStart() on the outer row, but Aspire starts the inner
				// sidecar, so the annotation has to move across before anything decides what starts. Done
				// here rather than when the builder runs because .WithExplicitStart() is called after
				// AddAspireC4() returns.
				var explicitStart =
					aspirec4Resource is not null
					&& DiagramLifecycle.PropagateExplicitStart(aspirec4Resource, aspirec4Resource.InnerResource);

				if (explicitStart)
				{
					// An export starts a container and a browser; hold it back until the diagram is started.
					_exportDeferred = true;
				}
				else if (localServerResource is not null)
				{
					await TryResolveLocalCLIVersionAsync(ct);
				}

				if (serverResource is not null)
				{
					SetupContainerBindMount(evt.Model, serverResource);

					// Recorded before the first write so the dashboard shows the version from the outset:
					// the probed version for "latest", or the tag itself when it is pinned, the check is off,
					// or the probe fails. Deferred when the diagram is explicitly started, because the probe
					// launches a throwaway container — the very launch-time cost being opted out of.
					if (!explicitStart)
					{
						await ResolveContainerVersionAsync(ct);
					}

					await WriteC4FileAsync(evt.Model, ct);
				}

				// Make the visible row a real control surface for the hidden sidecar: Start/Stop/Restart
				// forward to it, and an explicitly-started diagram resolves its version and writes its
				// model on demand rather than at launch.
				if (aspirec4Resource is { InnerResource: { } innerResource })
				{
					DiagramLifecycle.AddLifecycleCommands(
						aspirec4Resource,
						innerResource,
						beforeStart: explicitStart
							? _ => RunDeferredStartupAsync(evt.Model, aspirec4Resource, ct)
							: null
					);

					if (explicitStart)
					{
						_ = RunDeferredStartupOnStartAsync(evt.Model, aspirec4Resource, innerResource, ct);
					}
				}

				// The shared parent of the diagrams runs nothing itself; its state and its actions are
				// driven from the children it nests.
				SetupDiagramGroup(evt.Model, ct);

				// Always keep the inner server resource hidden — AspireC4Resource is the single
				// dashboard entry. Its state, URLs, and properties are forwarded from the inner.
				if (aspirec4Resource?.InnerResource is not null)
				{
					_ = KeepServerHiddenAsync(aspirec4Resource.InnerResource, ct);
				}

				if (options.Value.HideFromDashboard)
				{
					// When HideFromDashboard is set, also suppress the outer resource and
					// surface the diagram URL on all project resources instead.
					if (aspirec4Resource is not null)
					{
						_ = KeepServerHiddenAsync(aspirec4Resource, ct);
					}

					SetupDashboardIntegration(evt.Model, options.Value.DashboardLinkDisplayName, ct);
				}

				// Fire-and-forget: watch for resource state changes and regenerate the file.
				// The ct is the application lifetime token; it is cancelled on shutdown.
				_ = WatchResourceStatesAsync(
					evt.Model,
					options.Value.ExcludedResourceTypes.Count > 0 ? options.Value.ExcludedResourceTypes : null,
					options.Value.ExcludedResourceTypeNames.Count > 0 ? options.Value.ExcludedResourceTypeNames : null,
					ct
				);

				// Forward inner resource state, URLs, and properties to AspireC4Resource so
				// it is the single useful dashboard entry and consumers watching by the outer
				// resource name (e.g., integration tests) receive correct state updates.
				// Also forward console logs so they are visible on the outer resource's
				// Console tab in the dashboard.
				if (aspirec4Resource is not null)
				{
					// Immediately surface the resolved version on the outer resource so the
					// dashboard shows it before the inner container emits its first state notification.
					if (_resolvedLikeC4Version is not null)
					{
						await resourceNotificationService.PublishUpdateAsync(aspirec4Resource, s =>
							s with
							{
								Properties = WithLikeC4Version(s.Properties),
							}
						);
					}

					_ = ForwardInnerResourceStateAsync(aspirec4Resource, ct);
					_ = ForwardInnerResourceLogsAsync(aspirec4Resource, ct);
				}

				if (options.Value.IncludeAspireDashboardLinks)
				{
					_ = WatchDashboardUrlAsync(evt.Model, ct);
				}
			}
		);

		return Task.CompletedTask;
	}

	/// <summary>
	/// Keeps the LikeC4 sidecar out of the generated model unless the consumer asked to see it.
	/// </summary>
	/// <remarks>
	/// Applied when the application starts rather than when the diagram is added, because
	/// <see cref="AspireC4DiagramOptions.IncludeAspireC4InternalResource"/> can be turned on through
	/// configuration, which is only visible once the options are resolved. It has to run before the
	/// first model is written: a callback on the container's or CLI's arguments runs at process start,
	/// which is later than that write and does not happen at all on publish.
	/// </remarks>
	/// <param name="sidecar">
	/// The inner server resource — the container, or the local CLI that replaced it.
	/// </param>
	/// <param name="includeInternalResource">
	/// The resolved <see cref="AspireC4DiagramOptions.IncludeAspireC4InternalResource"/>.
	/// </param>
	internal static void ExcludeSidecarFromModel(IResource? sidecar, bool includeInternalResource)
	{
		if (sidecar is null || includeInternalResource)
		{
			return;
		}

		if (sidecar.Annotations.OfType<ExcludeFromLikeC4Annotation>().Any())
		{
			return;
		}

		sidecar.Annotations.Add(new ExcludeFromLikeC4Annotation());
	}
}
