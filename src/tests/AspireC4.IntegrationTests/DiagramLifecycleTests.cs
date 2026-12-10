using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.AspireC4.ApplicationModel;

namespace Aspire.Hosting.AspireC4;

/// <summary>
/// Integration tests for the dashboard lifecycle of the AspireC4 rows: the architecture row, the ER
/// row and the shared group row all expose Start/Stop/Restart, and the group aggregates its children.
/// </summary>
[ClassDataSource<Fixtures.TestAppHostFixture>(Shared = SharedType.PerTestSession)]
public sealed class DiagramLifecycleTests(Fixtures.TestAppHostFixture fixture)
{
	const string GroupResourceName = AspireC4DistributedApplicationBuilderExtensions.AspireC4ResourceName;
	const string ArchitectureResourceName =
		AspireC4DistributedApplicationBuilderExtensions.AspireC4ResourceName
		+ AspireC4DiagramGrouping.LikeC4ResourceSuffix;
	const string ErResourceName = "aspirec4-er";

	[Before(Test)]
	public void SkipWhenNoContainerRuntime()
	{
		if (fixture.SkipReason is not null)
			Skip.Test(fixture.SkipReason);
	}

	[Test]
	public async Task StartAsync_WithBothDiagrams_ExposesLifecycleCommandsOnTheArchitectureRow()
	{
		// Arrange
		// (app started by the shared fixture)

		// Act
		var commands = fixture.GetCommandNames(ArchitectureResourceName);

		// Assert
		await Assert.That(commands).Contains(KnownResourceCommands.StartCommand);
		await Assert.That(commands).Contains(KnownResourceCommands.StopCommand);
		await Assert.That(commands).Contains(KnownResourceCommands.RestartCommand);
	}

	[Test]
	public async Task StartAsync_WithBothDiagrams_ExposesLifecycleCommandsOnTheErRow()
	{
		// Arrange
		// (app started by the shared fixture)

		// Act
		var commands = fixture.GetCommandNames(ErResourceName);

		// Assert
		await Assert.That(commands).Contains(KnownResourceCommands.StartCommand);
		await Assert.That(commands).Contains(KnownResourceCommands.StopCommand);
		await Assert.That(commands).Contains(KnownResourceCommands.RestartCommand);
	}

	[Test]
	public async Task StartAsync_WithBothDiagrams_ExposesFanOutCommandsOnTheGroupRow()
	{
		// The group runs nothing itself, so its actions fan out to the diagrams it nests.
		// Arrange
		// (app started by the shared fixture)

		// Act
		var commands = fixture.GetCommandNames(GroupResourceName);

		// Assert
		await Assert.That(commands).Contains(KnownResourceCommands.StartCommand);
		await Assert.That(commands).Contains(KnownResourceCommands.StopCommand);
		await Assert.That(commands).Contains(KnownResourceCommands.RestartCommand);
	}

	[Test]
	[Timeout(120_000)]
	public async Task StartAsync_WithBothDiagrams_GroupRowAggregatesToRunning(CancellationToken cancellationToken)
	{
		// The group seeded Starting and the watcher replaces it with the aggregate of its children,
		// both of which reach Running once their diagrams are up.
		// Arrange
		// (app started by the shared fixture)

		// Act
		var state = await fixture.WaitForResourceStateAsync(
			GroupResourceName,
			KnownResourceStates.Running,
			cancellationToken
		);

		// Assert
		await Assert.That(state).IsEqualTo(KnownResourceStates.Running);
	}
}
