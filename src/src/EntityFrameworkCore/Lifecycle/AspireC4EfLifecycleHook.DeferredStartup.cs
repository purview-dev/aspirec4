using Aspire.Hosting.AspireC4.EntityFrameworkCore.ApplicationModel;

namespace Aspire.Hosting.AspireC4.EntityFrameworkCore.Lifecycle;

sealed partial class AspireC4EfLifecycleHook
{
	/// <summary>
	/// Whether image export is held back until an explicitly-started diagram is actually started.
	/// </summary>
	/// <remarks>
	/// An export shells out to d2, which starts a container on the default renderer path; that is the
	/// launch-time cost <c>.WithExplicitStart()</c> exists to avoid. Set when the diagram is explicitly
	/// started, cleared by <see cref="RunDeferredStartupAsync"/>.
	/// </remarks>
	volatile bool _exportDeferred;

	/// <summary>0 until the deferred startup work has run once, 1 afterwards.</summary>
	int _deferredStartupRan;

	/// <summary>Whether a change to the diagram should be exported to images right now.</summary>
	bool ExportAllowed => !_exportDeferred;

	/// <summary>
	/// Runs the work held back at startup — writing the diagram and, with it, the export — the first
	/// time an explicitly-started diagram is started.
	/// </summary>
	/// <remarks>
	/// Guarded so a Start, a Restart and the watcher below cannot each run it. The diagram body is
	/// compared to skip no-op writes, so the remembered body is cleared first: without that the write
	/// would be skipped as unchanged and the export the deferral held back would never run.
	/// </remarks>
	async Task RunDeferredStartupAsync(
		DistributedApplicationModel model,
		AspireC4EfResource resource,
		CancellationToken cancellationToken
	)
	{
		if (Interlocked.CompareExchange(ref _deferredStartupRan, 1, 0) != 0)
		{
			return;
		}

		_exportDeferred = false;
		_lastRawBody = null;

		await _background
			.RunAsync(
				"generate the diagram on demand",
				resource,
				() => WriteDiagramAsync(model, resource, cancellationToken),
				writesDiagram: true,
				cancellationToken
			)
			.ConfigureAwait(false);
	}

	/// <summary>
	/// Runs the deferred startup when the sidecar starts by any route, not only through the Start
	/// command the dashboard offers — an <c>aspire resource start</c> from the CLI is covered too.
	/// </summary>
	async Task RunDeferredStartupOnStartAsync(
		DistributedApplicationModel model,
		AspireC4EfResource resource,
		IResource innerResource,
		CancellationToken cancellationToken
	)
	{
		try
		{
			await foreach (
				var notification in resourceNotificationService.WatchAsync(cancellationToken).ConfigureAwait(false)
			)
			{
				if (notification.Resource.Name != innerResource.Name)
				{
					continue;
				}

				var state = notification.Snapshot.State?.Text;

				if (
					!string.Equals(state, KnownResourceStates.Starting, StringComparison.Ordinal)
					&& !string.Equals(state, KnownResourceStates.Running, StringComparison.Ordinal)
				)
				{
					continue;
				}

				await RunDeferredStartupAsync(model, resource, cancellationToken).ConfigureAwait(false);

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
			ErdLog.BackgroundTaskFailed(
				resourceLoggerService.GetLogger(resource),
				"deferred startup watcher",
				ex.Message,
				ex
			);
		}
#pragma warning restore CA1031
	}
}
