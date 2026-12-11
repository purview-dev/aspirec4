using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.AspireC4.ApplicationModel;
using Aspire.Hosting.AspireC4.LikeC4;
using Aspire.Hosting.AspireC4.LikeC4.Annotations;

namespace Aspire.Hosting.AspireC4.Lifecycle;

/// <summary>
/// Covers keeping the LikeC4 sidecar out of the generated model.
/// </summary>
/// <remarks>
/// <para>
/// The exclusion is applied when the application starts, before the first write. It used to be added
/// from the sidecar's own argument callback, which only runs when its container or CLI process starts —
/// later than that write, and never at all on publish — so the first model (and every published one)
/// drew the sidecar even though it had not been opted into.
/// </para>
/// <para>
/// Kept apart from <see cref="AspireC4LifecycleHookTests"/>, which is already at the analyzers'
/// class-coupling limit, as <see cref="AspireC4LifecycleHookFileGenerationTests"/> is.
/// </para>
/// </remarks>
public sealed class AspireC4LifecycleHookSidecarExclusionTests
{
	[Test]
	public async Task ExcludeSidecarFromModel_WhenTheInternalResourceIsNotIncluded_OmitsItFromTheModel()
	{
		// Arrange
		var sidecar = CreateSidecar();
		var api = CreateContainer("api");

		// Act
		AspireC4LifecycleHook.ExcludeSidecarFromModel(sidecar, includeInternalResource: false);
		var model = ModelBuilder.Build([sidecar, api]);

		// Assert
		await Assert.That(model.Elements.Select(e => e.Name)).IsEquivalentTo(["api"]);
	}

	[Test]
	public async Task ExcludeSidecarFromModel_WhenTheInternalResourceIsIncluded_LeavesItInTheModel()
	{
		// Arrange
		var sidecar = CreateSidecar();

		// Act
		AspireC4LifecycleHook.ExcludeSidecarFromModel(sidecar, includeInternalResource: true);
		var model = ModelBuilder.Build([sidecar]);

		// Assert
		await Assert.That(model.Elements.Select(e => e.Name)).IsEquivalentTo(["aspirec4"]);
	}

	[Test]
	public async Task ExcludeSidecarFromModel_CalledMoreThanOnce_AddsASingleExclusion()
	{
		// Arrange
		var sidecar = CreateSidecar();

		// Act
		AspireC4LifecycleHook.ExcludeSidecarFromModel(sidecar, includeInternalResource: false);
		AspireC4LifecycleHook.ExcludeSidecarFromModel(sidecar, includeInternalResource: false);

		// Assert
		await Assert.That(sidecar.Annotations.OfType<ExcludeFromLikeC4Annotation>()).Count().IsEqualTo(1);
	}

	static LikeC4ServerResource CreateSidecar()
	{
		LikeC4ServerResource sidecar = new("aspirec4-server");
		sidecar.Annotations.Add(new LikeC4DSLIdAnnotation("aspirec4"));
		return sidecar;
	}

	static ContainerResource CreateContainer(string name) => new(name);
}
