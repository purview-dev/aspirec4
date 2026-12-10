using Aspire.Hosting.AspireC4.ApplicationModel;

namespace Aspire.Hosting.AspireC4.Lifecycle;

sealed partial class AspireC4LifecycleHook
{
	/// <summary>
	/// Whether image export is held back until an explicitly-started diagram is actually started.
	/// </summary>
	/// <remarks>
	/// An export starts a container and a headless browser, which is exactly the launch-time cost
	/// <c>.WithExplicitStart()</c> exists to avoid. Set when the diagram is explicitly started, cleared
	/// by <see cref="RunDeferredStartupAsync"/>.
	/// </remarks>
	volatile bool _exportDeferred;

	/// <summary>0 until the deferred startup work has run once, 1 afterwards.</summary>
	int _deferredStartupRan;

	/// <summary>Whether a change to the model should be exported to images right now.</summary>
	bool ExportAllowed => !_exportDeferred;

	/// <summary>
	/// Runs the work held back at startup — resolving the LikeC4 version and writing the model — the
	/// first time an explicitly-started diagram is started.
	/// </summary>
	/// <remarks>
	/// Runs before the Start command forwards to the sidecar, so the version is resolved (and the model
	/// written) before the container evaluates its arguments. Guarded so a Start, a Restart and the
	/// watcher below cannot each run it.
	/// </remarks>
	async Task RunDeferredStartupAsync(
		DistributedApplicationModel appModel,
		AspireC4Resource? aspirec4Resource,
		CancellationToken cancellationToken
	)
	{
		if (Interlocked.CompareExchange(ref _deferredStartupRan, 1, 0) != 0)
		{
			return;
		}

		_exportDeferred = false;

		try
		{
			switch (aspirec4Resource?.InnerResource)
			{
				case LikeC4ServerResource:
					await ResolveContainerVersionAsync(cancellationToken);
					break;
				case LikeC4LocalServerResource:
					await TryResolveLocalCLIVersionAsync(cancellationToken);
					break;
				default:
					break;
			}

			// Cleared so the write that follows counts as a change and re-runs the export that the
			// deferral held back, even when a state-change regeneration already wrote the same bytes.
			_lastRawBody = null;

			await WriteC4FileAsync(appModel, cancellationToken);
		}
		catch (OperationCanceledException)
		{
			// Shutdown.
		}
#pragma warning disable CA1031 // The deferred work is fire-and-forget from a command or a watcher.
		catch (Exception ex)
		{
			ReportWatcherFailed("deferred startup", ex);
		}
#pragma warning restore CA1031
	}

	/// <summary>
	/// Runs the deferred startup when the sidecar starts by any route, not only through the Start
	/// command the dashboard offers — an <c>aspire resource start</c> from the CLI is covered too.
	/// </summary>
	async Task RunDeferredStartupOnStartAsync(
		DistributedApplicationModel appModel,
		AspireC4Resource? aspirec4Resource,
		IResource innerResource,
		CancellationToken cancellationToken
	)
	{
		try
		{
			await foreach (var notification in resourceNotificationService.WatchAsync(cancellationToken))
			{
				if (notification.Resource.Name != innerResource.Name)
				{
					continue;
				}

				// KnownResourceStates members are static readonly rather than const, so they cannot be
				// used in a pattern; compare the text instead.
				var state = notification.Snapshot.State?.Text;

				if (
					!string.Equals(state, KnownResourceStates.Starting, StringComparison.Ordinal)
					&& !string.Equals(state, KnownResourceStates.Running, StringComparison.Ordinal)
				)
				{
					continue;
				}

				await RunDeferredStartupAsync(appModel, aspirec4Resource, cancellationToken);

				return;
			}
		}
		catch (OperationCanceledException)
		{
			// Normal on shutdown.
		}
#pragma warning disable CA1031
		catch (Exception ex)
		{
			ReportWatcherFailed("deferred startup watcher", ex);
		}
#pragma warning restore CA1031
	}
}
