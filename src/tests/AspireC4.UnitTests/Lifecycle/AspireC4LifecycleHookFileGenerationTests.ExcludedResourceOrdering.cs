using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.AspireC4.LikeC4.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Aspire.Hosting.AspireC4.Lifecycle;

/// <summary>
/// Covers exclusion by resource type across registration order.
/// </summary>
/// <remarks>
/// The exclusion set is resolved from configuration when the model is generated, not when the diagram is
/// added, so a resource registered <b>after</b> <c>AddAspireC4()</c> has to be omitted exactly like one
/// registered before it. Every other test of this feature hands the set to
/// <c>ModelBuilder.Build</c> directly, which cannot see that ordering at all.
/// </remarks>
partial class AspireC4LifecycleHookFileGenerationTests
{
	[Test]
	public async Task WriteC4FileAsync_WithAnExcludedTypeRegisteredAfterAddAspireC4_OmitsTheElement(
		CancellationToken cancellationToken
	)
	{
		// Arrange
		var directory = CreateTempDirectory();
		var telemetry = IAspireC4LifecycleHookTelemetry.Mock();
		var appBuilder = CreateAppBuilder();
		appBuilder.AddAspireC4(configure: opts =>
		{
			ConfigureForWrite(opts, directory);
			opts.WithExcludedResourceType<InternalToolingResource>();
		});

		// The ordering under test: both resources are registered after the AspireC4 resource.
		appBuilder.AddResource(new InternalToolingResource("tooling"));
		appBuilder.AddContainer("api", "acme/api");

		using var sut = CreateLifecycleHookFor(appBuilder, directory, telemetry.Object);

		try
		{
			// Act
			await sut.WriteC4FileAsync(CreateModelFor(appBuilder), cancellationToken);
			var model = await File.ReadAllTextAsync(Path.Combine(directory, "model.gen.c4"), cancellationToken);

			// Assert
			await Assert.That(model).DoesNotContain("tooling");
			await Assert.That(model).Contains("api");
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[Test]
	public async Task WriteC4FileAsync_WithAnExcludedTypeRegisteredBeforeAddAspireC4_OmitsTheElement(
		CancellationToken cancellationToken
	)
	{
		// The other half of the pairing: the same exclusion, the opposite registration order.
		// Arrange
		var directory = CreateTempDirectory();
		var telemetry = IAspireC4LifecycleHookTelemetry.Mock();
		var appBuilder = CreateAppBuilder();
		appBuilder.AddResource(new InternalToolingResource("tooling"));
		appBuilder.AddAspireC4(configure: opts =>
		{
			ConfigureForWrite(opts, directory);
			opts.WithExcludedResourceType<InternalToolingResource>();
		});
		appBuilder.AddContainer("api", "acme/api");

		using var sut = CreateLifecycleHookFor(appBuilder, directory, telemetry.Object);

		try
		{
			// Act
			await sut.WriteC4FileAsync(CreateModelFor(appBuilder), cancellationToken);
			var model = await File.ReadAllTextAsync(Path.Combine(directory, "model.gen.c4"), cancellationToken);

			// Assert
			await Assert.That(model).DoesNotContain("tooling");
			await Assert.That(model).Contains("api");
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[Test]
	public async Task WriteC4FileAsync_WithASubclassOfAnExcludedTypeRegisteredAfterAddAspireC4_OmitsTheElement(
		CancellationToken cancellationToken
	)
	{
		// Exclusion is by assignability, not by exact type, and that has to hold for a resource
		// registered after the diagram as much as for one registered before it.
		// Arrange
		var directory = CreateTempDirectory();
		var telemetry = IAspireC4LifecycleHookTelemetry.Mock();
		var appBuilder = CreateAppBuilder();
		appBuilder.AddAspireC4(configure: opts =>
		{
			ConfigureForWrite(opts, directory);
			opts.WithExcludedResourceType<InternalToolingResource>();
		});
		appBuilder.AddResource(new SpecialisedToolingResource("tooling"));
		appBuilder.AddContainer("api", "acme/api");

		using var sut = CreateLifecycleHookFor(appBuilder, directory, telemetry.Object);

		try
		{
			// Act
			await sut.WriteC4FileAsync(CreateModelFor(appBuilder), cancellationToken);
			var model = await File.ReadAllTextAsync(Path.Combine(directory, "model.gen.c4"), cancellationToken);

			// Assert
			await Assert.That(model).DoesNotContain("tooling");
			await Assert.That(model).Contains("api");
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	/// <summary>
	/// Turns off everything the write would otherwise do beyond the model itself, and points the output
	/// at the test's own directory.
	/// </summary>
	static void ConfigureForWrite(AspireC4DiagramOptions opts, string outputDirectory)
	{
		opts.OutputDirectory = outputDirectory;
		opts.FormatGeneratedFile = false;
		opts.GenerateGitIgnoreFile = false;
		opts.GenerateConfigFile = false;
		opts.ExportImages = false;
	}

	/// <summary>
	/// Builds the hook from the AppHost's own service provider, so the <c>configure</c> callback — and
	/// therefore the exclusion set — reaches it the same way it does at runtime.
	/// </summary>
	static AspireC4LifecycleHook CreateLifecycleHookFor(
		IDistributedApplicationBuilder appBuilder,
		string directory,
		IAspireC4LifecycleHookTelemetry telemetry
	)
	{
		AspireC4DiagramOptions diagramOptions;
		using (var provider = appBuilder.Services.BuildServiceProvider())
		{
			diagramOptions = provider.GetRequiredService<IOptions<AspireC4DiagramOptions>>().Value;
		}

		return CreateLifecycleHookSut(
			diagramOptions,
			new ContainerWorkspaceOptions { AppHostDirectory = directory },
			telemetry
		);
	}

	static DistributedApplicationModel CreateModelFor(IDistributedApplicationBuilder appBuilder) =>
		new(appBuilder.Resources);

	class InternalToolingResource(string name) : ContainerResource(name);

	sealed class SpecialisedToolingResource(string name) : InternalToolingResource(name);
}
