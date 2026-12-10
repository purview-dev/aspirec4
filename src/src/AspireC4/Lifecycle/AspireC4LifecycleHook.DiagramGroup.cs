using Aspire.Hosting.AspireC4.ApplicationModel;

namespace Aspire.Hosting.AspireC4.Lifecycle;

sealed partial class AspireC4LifecycleHook
{
	/// <summary>
	/// Wires the shared parent row of the diagrams so it is an honest, controllable summary of the
	/// children it nests.
	/// </summary>
	/// <remarks>
	/// The group runs nothing of its own — it exists only so the diagrams read as one feature. Without
	/// this it would sit at a fixed state and offer no actions; instead its state aggregates the
	/// children's and its Start/Stop/Restart fan out to them.
	/// </remarks>
	void SetupDiagramGroup(DistributedApplicationModel appModel, CancellationToken cancellationToken)
	{
		var group = appModel.Resources.OfType<AspireC4DiagramGroupResource>().FirstOrDefault();

		if (group is null)
		{
			return;
		}

		var children = DiagramLifecycle.ChildrenOf(group, appModel.Resources);

		if (children.Count == 0)
		{
			return;
		}

		// One object holds the children's live states: the watcher records into it and the group's
		// commands read it back, so an action's availability follows the children rather than the
		// aggregate the group row happens to show.
		DiagramGroupState state = new(children);

		DiagramLifecycle.AddGroupCommands(group, state);

		_ = WatchDiagramGroupStateAsync(group, state, cancellationToken);
	}

	/// <summary>
	/// Publishes the group's state as the aggregate of its children's, so the row never claims to be
	/// running while a diagram beneath it is stopped or failed.
	/// </summary>
	async Task WatchDiagramGroupStateAsync(
		IResource group,
		DiagramGroupState state,
		CancellationToken cancellationToken
	)
	{
		try
		{
			await foreach (var notification in resourceNotificationService.WatchAsync(cancellationToken))
			{
				// Records only the children, and only a changed state, so an unchanged notification does
				// not republish the group.
				if (!state.Record(notification.Resource.Name, notification.Snapshot.State?.Text))
				{
					continue;
				}

				await resourceNotificationService.PublishUpdateAsync(group, snapshot =>
					snapshot with
					{
						State = state.Aggregate(),
					}
				);
			}
		}
		catch (OperationCanceledException)
		{
			// Normal on shutdown.
		}
#pragma warning disable CA1031
		catch (Exception ex)
		{
			ReportWatcherFailed("diagram group state", ex);
		}
#pragma warning restore CA1031
	}
}
