namespace Aspire.Hosting.AspireC4;

/// <summary>
/// Asserts the C# sample AppHost draws the shared <see cref="SampleAppHostContract"/>. It covers
/// <c>TestAppHost</c>; <c>AspireC4.AppHosts.IntegrationTests</c> asserts the same contract against the
/// TypeScript, Go and Python samples.
/// </summary>
[ClassDataSource<Fixtures.TestAppHostFixture>(Shared = SharedType.PerTestSession)]
public sealed class SampleAppHostContractTests(Fixtures.TestAppHostFixture fixture)
{
	[Before(Test)]
	public void SkipWhenNoContainerRuntime()
	{
		if (fixture.SkipReason is not null)
			Skip.Test(fixture.SkipReason);
	}

	[Test]
	public async Task StartAsync_WhenAppStarts_DrawsTheSharedSampleArchitecture(CancellationToken cancellationToken)
	{
		// Arrange
		var model = await File.ReadAllTextAsync(fixture.ModelPath, cancellationToken);

		// Act
		var violations = SampleAppHostContract.Verify(model);

		// Assert
		await Assert.That(violations).IsEmpty().Because(string.Join(Environment.NewLine, violations));
	}

	[Test]
	public async Task StartAsync_WhenAppStarts_DrawsTheSharedSampleErDiagram(CancellationToken cancellationToken)
	{
		// Arrange
		var model = await fixture.ReadErModelAsync(cancellationToken);

		// Act
		var violations = SampleAppHostContract.VerifyErModel(model);

		// Assert
		await Assert.That(violations).IsEmpty().Because(string.Join(Environment.NewLine, violations));
	}
}
