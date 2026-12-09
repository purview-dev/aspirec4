using Aspire.Hosting.ApplicationModel;

namespace Aspire.Hosting.AspireC4.Lifecycle;

public sealed partial class DiagramLifecycleTests
{
	[Test]
	public async Task AggregateState_WithNoChildren_IsWaiting()
	{
		// Act
		var state = DiagramLifecycle.AggregateState([]);

		// Assert
		await Assert.That(state.Text).IsEqualTo(KnownResourceStates.Waiting);
	}

	[Test]
	public async Task AggregateState_WhenEveryChildIsRunning_IsRunning()
	{
		// Act
		var state = DiagramLifecycle.AggregateState([KnownResourceStates.Running, KnownResourceStates.Running]);

		// Assert
		await Assert.That(state.Text).IsEqualTo(KnownResourceStates.Running);
	}

	[Test]
	public async Task AggregateState_WhenAChildIsStarting_IsStarting()
	{
		// A Running sibling must not hide a child still coming up.
		// Act
		var state = DiagramLifecycle.AggregateState([KnownResourceStates.Running, KnownResourceStates.Starting]);

		// Assert
		await Assert.That(state.Text).IsEqualTo(KnownResourceStates.Starting);
	}

	[Test]
	public async Task AggregateState_WhenAChildFailed_IsAFailureWithTheErrorStyle()
	{
		// A failure anywhere must win over a sibling that is running.
		// Act
		var state = DiagramLifecycle.AggregateState([KnownResourceStates.Running, KnownResourceStates.FailedToStart]);

		// Assert
		await Assert.That(state.Text).IsEqualTo(KnownResourceStates.FailedToStart);
		await Assert.That(state.Style).IsEqualTo(KnownResourceStateStyles.Error);
	}

	[Test]
	public async Task AggregateState_WhenEveryChildStopped_IsExited()
	{
		// Act
		var state = DiagramLifecycle.AggregateState([KnownResourceStates.Exited, KnownResourceStates.Finished]);

		// Assert
		await Assert.That(state.Text).IsEqualTo(KnownResourceStates.Exited);
	}

	[Test]
	public async Task AggregateState_WhenOneStoppedAndOneRunning_IsRunning()
	{
		// Stopping one diagram while the other still runs must not send the group back to Waiting: the
		// group is up as long as any diagram it nests is up.
		// Act
		var state = DiagramLifecycle.AggregateState([KnownResourceStates.Running, KnownResourceStates.Exited]);

		// Assert
		await Assert.That(state.Text).IsEqualTo(KnownResourceStates.Running);
	}

	[Test]
	public async Task AggregateState_WhenAChildIsStopping_IsStopping()
	{
		// Act
		var state = DiagramLifecycle.AggregateState([KnownResourceStates.Running, KnownResourceStates.Stopping]);

		// Assert
		await Assert.That(state.Text).IsEqualTo(KnownResourceStates.Stopping);
	}

	[Test]
	public async Task AggregateState_WhenNothingHasStartedAndOneStopped_IsWaiting()
	{
		// Nothing is running, so the group is not up — but it is not "exited" either, because a child
		// that has not started yet is not a child that stopped.
		// Act
		var state = DiagramLifecycle.AggregateState([KnownResourceStates.Waiting, KnownResourceStates.Exited]);

		// Assert
		await Assert.That(state.Text).IsEqualTo(KnownResourceStates.Waiting);
	}

	[Test]
	public async Task AddGroupCommands_WithChildren_AddsTheFanOutCommands()
	{
		// Arrange
		var group = CreateResource("aspirec4");
		IReadOnlyList<IResource> children = [CreateResource("aspirec4-likec4"), CreateResource("aspirec4-er")];
		DiagramGroupState state = new(children);

		// Act
		DiagramLifecycle.AddGroupCommands(group, state);

		// Assert
		var names = group.Annotations.OfType<ResourceCommandAnnotation>().Select(a => a.Name).ToList();
		await Assert.That(names).Contains(KnownResourceCommands.StartCommand);
		await Assert.That(names).Contains(KnownResourceCommands.StopCommand);
		await Assert.That(names).Contains(KnownResourceCommands.RestartCommand);
	}

	[Test]
	public async Task AddGroupCommands_WithNoChildren_AddsNothing()
	{
		// Arrange
		var group = CreateResource("aspirec4");

		// Act
		DiagramLifecycle.AddGroupCommands(group, new DiagramGroupState([]));

		// Assert
		await Assert.That(group.Annotations.OfType<ResourceCommandAnnotation>().Any()).IsFalse();
	}
}
