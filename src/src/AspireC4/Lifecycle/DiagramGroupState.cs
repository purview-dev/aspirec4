namespace Aspire.Hosting.AspireC4.Lifecycle;

/// <summary>
/// The live states of a diagram group's children, shared between the group's state watcher and its
/// Start/Stop/Restart commands.
/// </summary>
/// <remarks>
/// The commands are evaluated against the group's own snapshot, which carries only the aggregate — so it
/// cannot say that one diagram was stopped while another still runs. The watcher records each child's
/// latest state here and the commands read it back, so <b>Start All</b> stays available while any diagram
/// is down and <b>Stop All</b> while any is up.
/// </remarks>
/// <param name="children">The diagram rows the group nests.</param>
sealed class DiagramGroupState(IReadOnlyList<IResource> children)
{
	readonly HashSet<string> _childNames = new(children.Select(child => child.Name), StringComparer.OrdinalIgnoreCase);
	readonly Dictionary<string, string?> _states = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>The diagram rows the group nests.</summary>
	public IReadOnlyList<IResource> Children { get; } = children;

	/// <summary>
	/// Records a child's latest state, returning whether anything changed — <see langword="false"/> for a
	/// resource that is not a child, and for a child whose state is unchanged, so the caller can skip a
	/// republish.
	/// </summary>
	public bool Record(string resourceName, string? state)
	{
		if (!_childNames.Contains(resourceName))
		{
			return false;
		}

		if (_states.TryGetValue(resourceName, out var current) && current == state)
		{
			return false;
		}

		_states[resourceName] = state;

		return true;
	}

	/// <summary>The state the group row shows: the aggregate of its children's.</summary>
	public ResourceStateSnapshot Aggregate() =>
		DiagramLifecycle.AggregateState(Children.Select(child => _states.GetValueOrDefault(child.Name)));

	/// <summary>
	/// Whether there is a diagram to start — any child is not running. Stays available while a single
	/// diagram is stopped, rather than only when the whole group is down.
	/// </summary>
	public bool CanStart => Children.Any(child => !DiagramLifecycle.IsRunning(_states.GetValueOrDefault(child.Name)));

	/// <summary>Whether there is a diagram to stop or restart — any child is running.</summary>
	public bool CanStop => Children.Any(child => DiagramLifecycle.IsRunning(_states.GetValueOrDefault(child.Name)));
}
