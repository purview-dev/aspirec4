using Aspire.Hosting.AspireC4.Lifecycle;
using Aspire.Hosting.AspireC4.LikeC4;

namespace Aspire.Hosting.AspireC4.ApplicationModel;

/// <summary>
/// Covers the shared dashboard group row — the parent the diagrams nest under once a second diagram is
/// registered.
/// </summary>
/// <remarks>
/// The row is dashboard chrome, not architecture, so it must never reach the generated model, and
/// neither must the diagram rows it parents. Grouping re-registers the architecture diagram under a new
/// name, which is exactly the kind of reordering that could quietly lose an exclusion.
/// </remarks>
public sealed class AspireC4DiagramGroupingTests
{
	[Test]
	public async Task EnsureGroup_WithTheDefaultOptions_LeavesEveryAspireC4RowOutOfTheModel()
	{
		// Arrange
		var appBuilder = CreateAppBuilder();
		var c4 = appBuilder.AddAspireC4();
		AspireC4DiagramGrouping.EnsureGroup(c4);
		appBuilder.AddContainer("api", "acme/api");

		// The sidecar is excluded by the lifecycle hook before the first generation; this is the same
		// call, so the model below is the one the first write produces.
		AspireC4LifecycleHook.ExcludeSidecarFromModel(c4.Resource.InnerResource, includeInternalResource: false);

		// Act
		var model = ModelBuilder.Build([.. appBuilder.Resources]);
		var names = model.Elements.Select(e => e.Name).ToArray();

		// Assert
		await Assert.That(names).IsEquivalentTo(["api"]);
		await Assert.That(names).DoesNotContain("aspirec4");
		await Assert.That(names).DoesNotContain("aspirec4-likec4");
	}

	[Test]
	public async Task EnsureGroup_WithTheInternalResourceIncluded_LeavesTheGroupRowOutAnyway()
	{
		// The sidecar is opt-in, but the group row is chrome either way, so it is excluded whatever the
		// option says.
		// Arrange
		var appBuilder = CreateAppBuilder();
		var c4 = appBuilder.AddAspireC4(configure: opts => opts.WithIncludeAspireC4InternalResource(true));
		AspireC4DiagramGrouping.EnsureGroup(c4);
		AspireC4LifecycleHook.ExcludeSidecarFromModel(c4.Resource.InnerResource, includeInternalResource: true);

		// Act
		var model = ModelBuilder.Build([.. appBuilder.Resources]);
		var names = model.Elements.Select(e => e.Name).ToArray();

		// Assert
		await Assert.That(names).IsEquivalentTo(["aspirec4"]);
	}
}
