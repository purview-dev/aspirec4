using Aspire.Hosting.ApplicationModel;

namespace Aspire.Hosting.AspireC4.Lifecycle;

/// <summary>
/// Unit tests for the group's children-state tracker, which feeds the group row's aggregate and — unlike
/// the aggregate — decides whether the group's Start All / Stop All / Restart All apply.
/// </summary>
public sealed class DiagramGroupStateTests
{
	static DiagramGroupState CreateState(params string[] childNames) =>
		new([.. childNames.Select(name => new TestResource(name))]);

	[Test]
	public async Task CanStartAndCanStop_WhenOneDiagramIsStoppedAndAnotherRuns_OfferBoth()
	{
		// The bug this guards: reading only the group's aggregate left Start All disabled when a single
		// diagram was stopped, because the group still read as Running.
		// Arrange
		var state = CreateState("aspirec4-likec4", "aspirec4-er");
		state.Record("aspirec4-likec4", KnownResourceStates.Exited);
		state.Record("aspirec4-er", KnownResourceStates.Running);

		// Act & Assert
		await Assert.That(state.CanStart).IsTrue();
		await Assert.That(state.CanStop).IsTrue();
	}

	[Test]
	public async Task CanStart_WhenEveryDiagramRuns_IsFalse()
	{
		// Arrange
		var state = CreateState("aspirec4-likec4", "aspirec4-er");
		state.Record("aspirec4-likec4", KnownResourceStates.Running);
		state.Record("aspirec4-er", KnownResourceStates.Running);

		// Act & Assert
		await Assert.That(state.CanStart).IsFalse();
		await Assert.That(state.CanStop).IsTrue();
	}

	[Test]
	public async Task CanStop_WhenEveryDiagramIsStopped_IsFalse()
	{
		// Arrange
		var state = CreateState("aspirec4-likec4", "aspirec4-er");
		state.Record("aspirec4-likec4", KnownResourceStates.Exited);
		state.Record("aspirec4-er", KnownResourceStates.Finished);

		// Act & Assert
		await Assert.That(state.CanStart).IsTrue();
		await Assert.That(state.CanStop).IsFalse();
	}

	[Test]
	public async Task CanStart_WhenNothingHasBeenRecorded_IsTrueSoTheGroupOffersStart()
	{
		// Arrange
		var state = CreateState("aspirec4-likec4", "aspirec4-er");

		// Act & Assert
		await Assert.That(state.CanStart).IsTrue();
		await Assert.That(state.CanStop).IsFalse();
	}

	[Test]
	public async Task Record_WithAResourceThatIsNotAChild_ReturnsFalse()
	{
		// Arrange
		var state = CreateState("aspirec4-likec4", "aspirec4-er");

		// Act
		var changed = state.Record("data-service", KnownResourceStates.Running);

		// Assert
		await Assert.That(changed).IsFalse();
	}

	[Test]
	public async Task Record_WithAnUnchangedState_ReturnsFalse()
	{
		// Arrange
		var state = CreateState("aspirec4-likec4", "aspirec4-er");
		state.Record("aspirec4-likec4", KnownResourceStates.Running);

		// Act
		var changed = state.Record("aspirec4-likec4", KnownResourceStates.Running);

		// Assert
		await Assert.That(changed).IsFalse();
	}

	[Test]
	public async Task Aggregate_IsTheChildrensAggregate()
	{
		// Arrange
		var state = CreateState("aspirec4-likec4", "aspirec4-er");
		state.Record("aspirec4-likec4", KnownResourceStates.Exited);
		state.Record("aspirec4-er", KnownResourceStates.Running);

		// Act
		var aggregate = state.Aggregate();

		// Assert
		await Assert.That(aggregate.Text).IsEqualTo(KnownResourceStates.Running);
	}

	[Test]
	public async Task GroupCommandEnabled_StartFollowsCanStart()
	{
		// Arrange — one stopped, one running
		var state = CreateState("aspirec4-likec4", "aspirec4-er");
		state.Record("aspirec4-likec4", KnownResourceStates.Exited);
		state.Record("aspirec4-er", KnownResourceStates.Running);

		// Act & Assert
		await Assert.That(DiagramLifecycle.GroupCommandEnabled(KnownResourceCommands.StartCommand, state)).IsTrue();
		await Assert.That(DiagramLifecycle.GroupCommandEnabled(KnownResourceCommands.StopCommand, state)).IsTrue();
		await Assert.That(DiagramLifecycle.GroupCommandEnabled(KnownResourceCommands.RestartCommand, state)).IsTrue();
	}

	[Test]
	public async Task GroupCommandEnabled_StopAndRestartFollowCanStop()
	{
		// Arrange — both stopped
		var state = CreateState("aspirec4-likec4", "aspirec4-er");
		state.Record("aspirec4-likec4", KnownResourceStates.Exited);
		state.Record("aspirec4-er", KnownResourceStates.Exited);

		// Act & Assert
		await Assert.That(DiagramLifecycle.GroupCommandEnabled(KnownResourceCommands.StartCommand, state)).IsTrue();
		await Assert.That(DiagramLifecycle.GroupCommandEnabled(KnownResourceCommands.StopCommand, state)).IsFalse();
		await Assert.That(DiagramLifecycle.GroupCommandEnabled(KnownResourceCommands.RestartCommand, state)).IsFalse();
	}

	/// <summary>A minimal concrete resource, because <see cref="Resource"/> itself is abstract.</summary>
	sealed class TestResource(string name) : Resource(name);
}
