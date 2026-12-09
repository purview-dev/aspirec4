using System.Text.Json;
using Aspire.Hosting.ApplicationModel;

namespace Aspire.Hosting.AspireC4;

/// <summary>
/// Integration tests for the standalone ER diagram: <c>TestAppHost.ErdOnly</c> calls
/// <c>AddAspireC4EntityFramework()</c> and no <c>AddAspireC4()</c>, and this proves the ER diagram runs
/// on its own with no LikeC4 architecture diagram.
/// </summary>
[ClassDataSource<Fixtures.ErdOnlyAppHostFixture>(Shared = SharedType.PerTestSession)]
public sealed class ErdOnlyHostTests(Fixtures.ErdOnlyAppHostFixture fixture)
{
	[Before(Test)]
	public void SkipWhenNoContainerRuntime()
	{
		if (fixture.SkipReason is not null)
			Skip.Test(fixture.SkipReason);
	}

	[Test]
	public async Task StartAsync_WhenOnlyTheErDiagramIsRegistered_ReachesRunning()
	{
		// The fixture waits for the ER diagram row, so by now it must be Running.
		// Arrange
		// (app started by the shared fixture)

		// Act
		var snapshot = fixture.GetResourceSnapshot("aspirec4-er");

		// Assert
		await Assert.That(snapshot).IsNotNull();
		await Assert.That(snapshot!.State).IsEqualTo(KnownResourceStates.Running);
	}

	[Test]
	public async Task StartAsync_WhenOnlyTheErDiagramIsRegistered_HasNoArchitectureDiagram()
	{
		// This is the whole point of the standalone path: no architecture resource, and none of the
		// grouping names that only exist when a second diagram nests under the first.
		// Arrange
		// (app started by the shared fixture)

		// Act
		var architecture = fixture.GetResource("aspirec4");
		var nestedArchitecture = fixture.GetResource("aspirec4-likec4");

		// Assert
		await Assert.That(architecture).IsNull();
		await Assert.That(nestedArchitecture).IsNull();
	}

	[Test]
	public async Task StartAsync_WhenOnlyTheErDiagramIsRegistered_HasNoArchitectureOutput()
	{
		// No LikeC4 server means no `.c4` model is written beside the ER diagram's output.
		// Arrange
		// (app started by the shared fixture)

		// Act
		var c4Files = Directory.Exists(fixture.ErOutputDirectory)
			? Directory.GetFiles(fixture.ErOutputDirectory, "*.c4", SearchOption.AllDirectories)
			: [];

		// Assert
		await Assert.That(c4Files).IsEmpty();
	}

	[Test]
	[Timeout(120_000)]
	public async Task StartAsync_WhenOnlyTheErDiagramIsRegistered_WritesTheErModel(CancellationToken cancellationToken)
	{
		// The diagram is written even though nothing on the dashboard asked for it.
		// Arrange
		// (app started by the shared fixture)

		// Act
		var contexts = await WaitForContextsAsync(cancellationToken);

		// Assert
		await Assert.That(contexts).IsGreaterThan(0);
	}

	/// <summary>Reads the generated ER model, waiting until at least one context has been discovered.</summary>
	async Task<int> WaitForContextsAsync(CancellationToken cancellationToken)
	{
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		cts.CancelAfter(TimeSpan.FromSeconds(30));

		try
		{
			while (true)
			{
				if (File.Exists(fixture.ErDiagramPath))
				{
					try
					{
						var json = await File.ReadAllTextAsync(fixture.ErDiagramPath, cts.Token);

						using var document = JsonDocument.Parse(json);

						if (
							document.RootElement.TryGetProperty("contexts", out var contexts)
							&& contexts.GetArrayLength() > 0
						)
						{
							return contexts.GetArrayLength();
						}
					}
					catch (JsonException)
					{
						// Written mid-flight, or not a model at all.
					}
				}

				await Task.Delay(TimeSpan.FromMilliseconds(250), cts.Token);
			}
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			var directory = fixture.ErOutputDirectory;
			var listing = Directory.Exists(directory)
				? string.Join(", ", Directory.GetFiles(directory).Select(Path.GetFileName))
				: "(directory missing)";

			throw new TimeoutException(
				$"The ER model at '{fixture.ErDiagramPath}' had no contexts after 30s. "
					+ $"Directory '{directory}' contains: {listing}."
			);
		}
	}
}
