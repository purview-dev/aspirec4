using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.AspireC4.ApplicationModel;
using Aspire.Hosting.AspireC4.EntityFrameworkCore.ApplicationModel;
using Microsoft.Extensions.Configuration;

namespace Aspire.Hosting;

/// <summary>
/// Tests for the standalone ER diagram entry point, <c>AddAspireC4EntityFramework()</c>, which runs the
/// ER diagram without the LikeC4 architecture diagram.
/// </summary>
public sealed partial class AspireC4EfResourceBuilderExtensionsTests
{
	[Test]
	public async Task AddAspireC4EntityFramework_RegistersTheDiagramAndNoArchitectureDiagram()
	{
		// The whole point of the standalone path: the ER diagram works on its own, with no LikeC4
		// resource and no shared parent row.
		// Arrange
		var appBuilder = CreateAppBuilder();

		// Act
		appBuilder.AddAspireC4EntityFramework();

		// Assert
		await Assert.That(appBuilder.Resources.OfType<AspireC4EfResource>().Count()).IsEqualTo(1);
		await Assert.That(appBuilder.Resources.OfType<AspireC4Resource>()).IsEmpty();
		await Assert.That(appBuilder.Resources.OfType<AspireC4DiagramGroupResource>()).IsEmpty();
	}

	[Test]
	public async Task AddAspireC4EntityFramework_WithDefaultRenderer_AddsAViewerServer()
	{
		// Arrange
		var appBuilder = CreateAppBuilder();

		// Act
		appBuilder.AddAspireC4EntityFramework();

		// Assert
		await Assert.That(appBuilder.Resources.OfType<ErdViewerServerResource>().Count()).IsEqualTo(1);
		await Assert.That(GetDiagram(appBuilder).InnerResource).IsTypeOf<ErdViewerServerResource>();
	}

	[Test]
	public async Task AddAspireC4EntityFramework_WithD2Renderer_AddsTheContainer()
	{
		// Arrange
		var appBuilder = CreateAppBuilder();

		// Act
		appBuilder.AddAspireC4EntityFramework(configure: o => o.Renderer = ErdRenderer.D2);

		// Assert
		await Assert.That(appBuilder.Resources.OfType<D2ServerResource>().Count()).IsEqualTo(1);
		await Assert.That(appBuilder.Resources.OfType<ErdViewerServerResource>()).IsEmpty();
	}

	[Test]
	public async Task AddAspireC4EntityFramework_NestsTheSidecarUnderTheDiagram()
	{
		// Arrange
		var appBuilder = CreateAppBuilder();

		// Act
		appBuilder.AddAspireC4EntityFramework();
		var sidecar = appBuilder.Resources.OfType<ErdViewerServerResource>().Single();

		// Assert
		await Assert.That(GetParent(sidecar)).IsSameReferenceAs(GetDiagram(appBuilder));
	}

	[Test]
	public async Task AddAspireC4EntityFramework_ByDefault_UsesTheAspireC4Root()
	{
		// Arrange
		var appBuilder = CreateAppBuilder();

		// Act
		appBuilder.AddAspireC4EntityFramework();

		// Assert
		await Assert.That(GetDiagram(appBuilder).OutputDirectory).EndsWith(Path.Combine(".aspirec4", "erd"));
	}

	[Test]
	public async Task AddAspireC4EntityFramework_WithTheLegacyLayoutConfigured_UsesThePre136OutputDirectory()
	{
		// The standalone path has no architecture diagram to own the layout choice, so it reads the same
		// configuration key the architecture diagram would have read.
		// Arrange
		var appBuilder = CreateAppBuilder();
		appBuilder.Configuration.AddInMemoryCollection(
			new Dictionary<string, string?> { ["AspireC4:UseLegacyLayout"] = "true" }
		);

		// Act
		appBuilder.AddAspireC4EntityFramework();

		// Assert
		await Assert.That(GetDiagram(appBuilder).OutputDirectory).EndsWith(Path.Combine("erd", "gen"));
	}

	[Test]
	public async Task AddAspireC4EntityFramework_CalledTwice_Throws()
	{
		// Registering the ER diagram two ways — standalone and beside the architecture diagram — would
		// duplicate the resource, so it is a clear error rather than a confusing duplicate-name failure.
		// Arrange
		var appBuilder = CreateAppBuilder();
		appBuilder.AddAspireC4EntityFramework();

		// Act & Assert
		await Assert.That(() => appBuilder.AddAspireC4EntityFramework()).Throws<InvalidOperationException>();
	}

	[Test]
	public async Task AddAspireC4EntityFramework_ThenWithEntityFrameworkDiagram_Throws()
	{
		// Arrange
		var appBuilder = CreateAppBuilder();
		appBuilder.AddAspireC4EntityFramework();

		// Act & Assert
		await Assert
			.That(() => appBuilder.AddAspireC4().WithEntityFrameworkDiagram())
			.Throws<InvalidOperationException>();
	}
}
