using Microsoft.Extensions.DependencyInjection;

namespace Aspire.Hosting.AspireC4.Lifecycle;

/// <summary>
/// Shared lifecycle plumbing for AspireC4's visible diagram rows.
/// </summary>
/// <remarks>
/// <para>
/// A diagram row runs no process of its own: the work is done by an inner sidecar that is kept
/// hidden, so the visible row is the single useful dashboard entry. These helpers bridge the two,
/// carrying the annotations and the Start/Stop/Restart commands that make the visible row a real
/// control surface for the resource behind it.
/// </para>
/// <para>
/// The EF Core hook reuses these through <c>InternalsVisibleTo</c>, exactly as it already reuses
/// <see cref="ApplicationModel.AspireC4DiagramGrouping"/>, so the architecture and ER diagrams behave
/// identically and the two libraries stay decoupled.
/// </para>
/// </remarks>
static class DiagramLifecycle
{
	/// <summary>Whether the resource was registered with <c>WithExplicitStart()</c>.</summary>
	internal static bool HasExplicitStart(IResource resource) =>
		resource.TryGetLastAnnotation<ExplicitStartupAnnotation>(out _);

	/// <summary>
	/// Copies <see cref="ExplicitStartupAnnotation"/> from the visible row onto its hidden sidecar.
	/// </summary>
	/// <remarks>
	/// The consumer calls <c>.WithExplicitStart()</c> on the builder <c>AddAspireC4()</c> returns — the
	/// outer row — but it is the inner sidecar that Aspire starts, so without this the annotation would
	/// have no effect and the server would start at launch. Idempotent, and a no-op when there is no
	/// sidecar (a file-only renderer) or the annotation is already present.
	/// </remarks>
	/// <returns><see langword="true"/> when the visible row is explicitly started.</returns>
	internal static bool PropagateExplicitStart(IResource visible, IResource? inner)
	{
		if (!HasExplicitStart(visible))
		{
			return false;
		}

		if (inner is not null && !ReferenceEquals(visible, inner) && !HasExplicitStart(inner))
		{
			inner.Annotations.Add(new ExplicitStartupAnnotation());
		}

		return true;
	}

	/// <summary>
	/// Adds Start/Stop/Restart commands to <paramref name="visible"/> that forward to the matching
	/// command on <paramref name="inner"/>.
	/// </summary>
	/// <remarks>
	/// The dashboard executes a command against the row it appears on, and that row has no process to
	/// start: the command therefore forwards to the hidden sidecar through
	/// <see cref="ResourceCommandService"/>. The canonical <see cref="KnownResourceCommands"/> names are
	/// used so the AppHost CLI and the dashboard treat them as the built-in actions.
	/// </remarks>
	/// <param name="visible">The row the commands appear on.</param>
	/// <param name="inner">The hidden sidecar that actually runs.</param>
	/// <param name="beforeStart">
	/// Optional work to run before a Start command forwards, awaited first. Used to resolve the version
	/// and generate the model on demand when the diagram is explicitly started.
	/// </param>
	internal static void AddLifecycleCommands(
		IResource visible,
		IResource inner,
		Func<CancellationToken, Task>? beforeStart = null
	)
	{
		AddCommand(
			visible,
			inner,
			KnownResourceCommands.StartCommand,
			"Start",
			"Starts the diagram's server.",
			"Play",
			enabledWhenRunning: false,
			beforeStart
		);
		AddCommand(
			visible,
			inner,
			KnownResourceCommands.StopCommand,
			"Stop",
			"Stops the diagram's server.",
			"Stop",
			enabledWhenRunning: true,
			beforeStart: null
		);
		AddCommand(
			visible,
			inner,
			KnownResourceCommands.RestartCommand,
			"Restart",
			"Restarts the diagram's server.",
			"ArrowClockwise",
			enabledWhenRunning: true,
			beforeStart: null
		);
	}

	static void AddCommand(
		IResource visible,
		IResource inner,
		string name,
		string displayName,
		string description,
		string iconName,
		bool enabledWhenRunning,
		Func<CancellationToken, Task>? beforeStart
	)
	{
		// A diagram that has already added the command — or one whose own hook did — keeps it.
		if (visible.Annotations.OfType<ResourceCommandAnnotation>().Any(a => a.Name == name))
		{
			return;
		}

		visible.Annotations.Add(
			new ResourceCommandAnnotation(
				name: name,
				displayName: displayName,
				// The visible row's state is forwarded from the inner sidecar, so it is the sidecar's
				// run state that decides whether the action applies.
				updateState: context =>
					IsRunning(context) == enabledWhenRunning
						? ResourceCommandState.Enabled
						: ResourceCommandState.Disabled,
				executeCommand: async context =>
				{
					if (beforeStart is not null)
					{
						await beforeStart(context.CancellationToken).ConfigureAwait(false);
					}

					var service = context.Services.GetRequiredService<ResourceCommandService>();

					return await service
						.ExecuteCommandAsync(inner, name, context.CancellationToken)
						.ConfigureAwait(false);
				},
				displayDescription: description,
				parameter: null,
				confirmationMessage: null,
				iconName: iconName,
				iconVariant: IconVariant.Filled,
				isHighlighted: false
			)
		);
	}

	/// <summary>Whether the row described by an update-state context is currently running.</summary>
	static bool IsRunning(UpdateCommandStateContext context) => IsRunning(context.ResourceSnapshot.State?.Text);

	/// <summary>Whether a resource state text is the running state.</summary>
	internal static bool IsRunning(string? state) =>
		string.Equals(state, KnownResourceStates.Running, StringComparison.Ordinal);

	/// <summary>The child rows the dashboard nests directly under <paramref name="parent"/>.</summary>
	internal static IReadOnlyList<IResource> ChildrenOf(IResource parent, IEnumerable<IResource> all)
	{
		// Aspire's own parent relationship type, as the dashboard reads it off the snapshot.
		const string parentType = "Parent";

		return
		[
			.. all.Where(resource =>
				resource
					.Annotations.OfType<ResourceRelationshipAnnotation>()
					.Any(relationship =>
						relationship.Type == parentType && ReferenceEquals(relationship.Resource, parent)
					)
			),
		];
	}

	/// <summary>
	/// Adds Start/Stop/Restart commands to <paramref name="group"/> that fan out to its child rows.
	/// </summary>
	/// <remarks>
	/// The group runs nothing itself, so its Start/Stop/Restart simply invoke the same-named command on
	/// every child that has one — each child then forwards to its own sidecar. A child without the
	/// command (a file-only ER renderer, which has no process to start) is skipped.
	/// <para>
	/// Each action's availability follows the children, not the group's aggregate: Start All is offered
	/// while <em>any</em> diagram is down (so a single stopped diagram can be brought back from the parent
	/// row) and Stop/Restart All while <em>any</em> is up. <paramref name="state"/> carries those live child
	/// states, because the group's own snapshot holds only the aggregate.
	/// </para>
	/// </remarks>
	internal static void AddGroupCommands(IResource group, DiagramGroupState state)
	{
		if (state.Children.Count == 0)
		{
			return;
		}

		foreach (var (name, displayName, description, iconName) in GroupCommands)
		{
			if (group.Annotations.OfType<ResourceCommandAnnotation>().Any(a => a.Name == name))
			{
				continue;
			}

			group.Annotations.Add(
				new ResourceCommandAnnotation(
					name: name,
					displayName: displayName,
					updateState: _ =>
						GroupCommandEnabled(name, state) ? ResourceCommandState.Enabled : ResourceCommandState.Disabled,
					executeCommand: context => FanOutAsync(context, state.Children, name),
					displayDescription: description,
					parameter: null,
					confirmationMessage: null,
					iconName: iconName,
					iconVariant: IconVariant.Filled,
					isHighlighted: false
				)
			);
		}
	}

	static readonly (string Name, string DisplayName, string Description, string Icon)[] GroupCommands =
	[
		(KnownResourceCommands.StartCommand, "Start All", "Starts every diagram in the group.", "Play"),
		(KnownResourceCommands.StopCommand, "Stop All", "Stops every diagram in the group.", "Stop"),
		(KnownResourceCommands.RestartCommand, "Restart All", "Restarts every diagram in the group.", "ArrowClockwise"),
	];

	/// <summary>Whether a group action applies, from the children's live states.</summary>
	/// <remarks>
	/// Start is offered while any diagram can be started; Stop and Restart while any can be stopped — a
	/// group whose diagrams disagree offers both, rather than one action being unavailable.
	/// </remarks>
	internal static bool GroupCommandEnabled(string name, DiagramGroupState state) =>
		name == KnownResourceCommands.StartCommand ? state.CanStart : state.CanStop;

	[System.Diagnostics.CodeAnalysis.SuppressMessage(
		"Design",
		"CA1031:Do not catch general exception types",
		Justification = "One child failing to act must not stop the others; each failure is reported back"
	)]
	static async Task<ExecuteCommandResult> FanOutAsync(
		ExecuteCommandContext context,
		IReadOnlyList<IResource> children,
		string name
	)
	{
		var service = context.Services.GetRequiredService<ResourceCommandService>();

		List<string> failures = [];

		foreach (var child in children)
		{
			// A child that does not offer the action is not an error: the group's Start still starts
			// every diagram that can be started.
			if (!child.Annotations.OfType<ResourceCommandAnnotation>().Any(a => a.Name == name))
			{
				continue;
			}

			try
			{
				var result = await service
					.ExecuteCommandAsync(child, name, context.CancellationToken)
					.ConfigureAwait(false);

				if (!result.Success)
				{
					failures.Add($"{child.Name}: {result.Message}");
				}
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex)
			{
				failures.Add($"{child.Name}: {ex.Message}");
			}
		}

		return failures.Count == 0 ? CommandResults.Success() : CommandResults.Failure(string.Join("; ", failures));
	}

	/// <summary>Collapses the children's states into the single state the group row shows.</summary>
	/// <remarks>
	/// Ordered worst-first: a failure anywhere must not be hidden by a sibling that is running.
	/// </remarks>
	internal static ResourceStateSnapshot AggregateState(IEnumerable<string?> childStates)
	{
		List<string?> states = [.. childStates];

		if (states.Count == 0)
		{
			return new ResourceStateSnapshot(KnownResourceStates.Waiting, null);
		}

		if (states.Any(IsFailure))
		{
			return new ResourceStateSnapshot(KnownResourceStates.FailedToStart, KnownResourceStateStyles.Error);
		}

		if (states.Any(state => state == KnownResourceStates.Starting))
		{
			return new ResourceStateSnapshot(KnownResourceStates.Starting, null);
		}

		if (states.Any(state => state == KnownResourceStates.Stopping))
		{
			return new ResourceStateSnapshot(KnownResourceStates.Stopping, null);
		}

		// At least one diagram is up, so the group is up — even when a sibling was stopped. Testing for
		// "all Running" here instead dropped the mixed case (one Running, one Exited) through to Waiting,
		// so stopping a single diagram left the parent claiming it was still waiting to start.
		if (states.Any(state => state == KnownResourceStates.Running))
		{
			return new ResourceStateSnapshot(KnownResourceStates.Running, null);
		}

		if (states.All(IsStopped))
		{
			return new ResourceStateSnapshot(KnownResourceStates.Exited, null);
		}

		return new ResourceStateSnapshot(KnownResourceStates.Waiting, null);
	}

	static bool IsFailure(string? state) =>
		state == KnownResourceStates.FailedToStart || state == KnownResourceStates.RuntimeUnhealthy;

	static bool IsStopped(string? state) =>
		state == KnownResourceStates.Exited || state == KnownResourceStates.Finished;
}
