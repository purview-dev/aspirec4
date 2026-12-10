using System.ComponentModel;
using System.Globalization;
using Aspire.Hosting.AspireC4;
using Aspire.Hosting.AspireC4.ApplicationModel;
using Aspire.Hosting.AspireC4.EntityFrameworkCore.Annotations;
using Aspire.Hosting.AspireC4.EntityFrameworkCore.ApplicationModel;
using Aspire.Hosting.AspireC4.EntityFrameworkCore.D2;
using Aspire.Hosting.AspireC4.EntityFrameworkCore.Lifecycle;
using Aspire.Hosting.Lifecycle;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

#pragma warning disable IDE0130 // Namespace matches Aspire's own, so the API is ambient in AppHosts.
namespace Aspire.Hosting;

#pragma warning restore IDE0130

/// <summary>
/// AppHost extension methods for the AspireC4 Entity Framework Core ER diagram.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class AspireC4EfResourceBuilderExtensions
{
	const string DefaultResourceName = "aspirec4-er";
	const string ServerResourceSuffix = "-server";

	/// <summary>
	/// Adds a live ER diagram generated from the Entity Framework Core models of the application's
	/// projects — the ER diagram on its own, without the LikeC4 architecture diagram.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Use this when only the ER diagram is wanted; it needs no <c>AddAspireC4()</c> and starts no LikeC4
	/// server. When both diagrams are wanted, call <c>AddAspireC4().WithEntityFrameworkDiagram()</c>
	/// instead: the two then nest under one <c>aspirec4</c> dashboard row and the architecture diagram
	/// links to the ER diagram.
	/// </para>
	/// <para>
	/// This and <c>WithEntityFrameworkDiagram()</c> are alternatives, not to be combined — register the
	/// ER diagram one way or the other.
	/// </para>
	/// </remarks>
	/// <param name="builder">The Aspire distributed application builder.</param>
	/// <param name="port">Host port for the diagram. <see langword="null"/> allocates dynamically.</param>
	/// <param name="configure">Optional options callback.</param>
	[AspireExport(RunSyncOnBackgroundThread = true)]
	public static IResourceBuilder<AspireC4EfResource> AddAspireC4EntityFramework(
		this IDistributedApplicationBuilder builder,
		int? port = null,
		Action<AspireC4EfDiagramOptions>? configure = null
	)
	{
		ArgumentNullException.ThrowIfNull(builder);

		// No architecture diagram owns the layout choice on this path, so the ER diagram reads the same
		// configuration key the architecture diagram would have read.
		var usesLegacyLayout = builder.Configuration.GetValue<bool?>(
			AspireC4DiagramOptions.UseLegacyLayoutConfigurationKey
		) ?? false;

		return RegisterDiagram(builder, configure, port, usesLegacyLayout).Diagram;
	}

	/// <summary>
	/// Adds a live d2 ER diagram generated from the Entity Framework Core models of the projects opted
	/// in with <see cref="WithEntityFrameworkModel{T}(IResourceBuilder{T}, string?)"/>, nested beside the
	/// LikeC4 architecture diagram.
	/// </summary>
	/// <param name="builder">The AspireC4 resource builder.</param>
	/// <param name="port">Host port for the diagram. <see langword="null"/> allocates dynamically.</param>
	/// <param name="configure">Optional options callback.</param>
	[AspireExport(RunSyncOnBackgroundThread = true)]
	public static IResourceBuilder<AspireC4Resource> WithEntityFrameworkDiagram(
		this IResourceBuilder<AspireC4Resource> builder,
		int? port = null,
		Action<AspireC4EfDiagramOptions>? configure = null
	)
	{
		ArgumentNullException.ThrowIfNull(builder);

		var (diagram, options) = RegisterDiagram(
			builder.ApplicationBuilder,
			configure,
			port,
			builder.Resource.UsesLegacyLayout
		);

		// This is the second diagram, so the architecture diagram and this one now nest under a shared
		// parent instead of sitting in the dashboard as two unrelated rows — unless this diagram is
		// hidden, which would leave the parent with a single visible child and no reason to exist.
		if (!options.HideFromDashboard && AspireC4DiagramGrouping.EnsureGroup(builder) is { } group)
		{
			diagram.WithParentRelationship(group);
		}

		return builder;
	}

	/// <summary>
	/// Registers the ER diagram resource and its sidecar, and nothing else — a caller that has an
	/// architecture diagram adds the grouping that only a second diagram needs.
	/// </summary>
	static (IResourceBuilder<AspireC4EfResource> Diagram, AspireC4EfDiagramOptions Options) RegisterDiagram(
		IDistributedApplicationBuilder appBuilder,
		Action<AspireC4EfDiagramOptions>? configure,
		int? port,
		bool usesLegacyLayout
	)
	{
		// Registering the ER diagram two ways — standalone and beside the architecture diagram — would
		// duplicate the resource, so it is a clear error rather than a confusing duplicate-name failure.
		if (appBuilder.Resources.OfType<AspireC4EfResource>().Any())
		{
			throw new InvalidOperationException(
				$"An ER diagram is already registered. Call either {nameof(AddAspireC4EntityFramework)}() or "
					+ $"{nameof(WithEntityFrameworkDiagram)}(), once, not both."
			);
		}

		AspireC4EfDiagramOptions snapshot = new();
		configure?.Invoke(snapshot);

		// Configuration is also bound here, not just into the options framework, so the builder-time
		// snapshot agrees with what the lifecycle hook resolves at runtime. The viewer server's bind
		// mount is fixed when the builder runs and cannot follow a later change, so a divergence
		// would leave it serving a directory the diagram is not written to.
		ConfigurationBinder.Bind(appBuilder.Configuration.GetSection(AspireC4EfDiagramOptions.SectionName), snapshot);

		// Registered through the options framework rather than Options.Create so later Configure
		// callbacks are not suppressed — the same constraint the LikeC4 side documents.
		var services = appBuilder.Services;

		services
			.AddOptions<AspireC4EfDiagramOptions>()
			.Configure(options => configure?.Invoke(options))
			.BindConfiguration(AspireC4EfDiagramOptions.SectionName);

		// The architecture diagram owns the choice of layout for the whole integration, so the ER
		// diagram follows it rather than exposing a second switch that could disagree. Applied after
		// the options are registered, and only to a default value, so an OutputDirectory set through
		// either the callback or configuration still wins.
		if (usesLegacyLayout)
		{
			if (AspireC4EfDiagramOptions.IsDefaultOutputDirectory(snapshot.OutputDirectory))
			{
				snapshot.OutputDirectory = AspireC4EfDiagramOptions.LegacyOutputDirectory;
			}

			// PostConfigure runs after every Configure and after configuration binding, so this sees
			// the final value and the runtime options cannot drift from the snapshot above.
			services.PostConfigure<AspireC4EfDiagramOptions>(static options =>
			{
				if (AspireC4EfDiagramOptions.IsDefaultOutputDirectory(options.OutputDirectory))
				{
					options.OutputDirectory = AspireC4EfDiagramOptions.LegacyOutputDirectory;
				}
			});
		}

		services.AddEventingSubscriber<AspireC4EfLifecycleHook>();

		var outputDirectory = ResolveOutputDirectory(appBuilder.AppHostDirectory, snapshot.OutputDirectory);
		Directory.CreateDirectory(outputDirectory);

		// d2 serves itself. The interactive and Mermaid renderers write static files, which are served
		// by a small web server so the dashboard has a real URL to link to; DBML has no viewer at all.
#pragma warning disable IDE0072 // Add missing cases
		IResource? inner = snapshot.Renderer switch
		{
			ErdRenderer.D2 => CreateServerResource(appBuilder, snapshot, outputDirectory, port).Resource,
			ErdRenderer.Interactive or ErdRenderer.Mermaid when snapshot.UseViewerServer => CreateViewerServerResource(
				appBuilder,
				snapshot,
				outputDirectory,
				port
			).Resource,
			_ => null,
		};
#pragma warning restore IDE0072 // Add missing cases

		var diagram = appBuilder
			.AddResource(
				new AspireC4EfResource(DefaultResourceName)
				{
					OutputDirectory = outputDirectory,
					AppHostDirectory = appBuilder.AppHostDirectory,
					InnerResource = inner,
					UsesLegacyLayout = usesLegacyLayout,
				}
			)
			.ExcludeFromLikeC4()
			.ExcludeFromManifest()
			// Aspire 17's human-readable type label: the row reads "AspireC4 ER diagram" rather than
			// "ERDiagram".
			.WithResourceTypeDisplayName("AspireC4 ER diagram")
			// Without an initial state the dashboard shows the resource as Unknown forever: it runs no
			// process of its own, so nothing else would ever publish one. The lifecycle hook moves it
			// to Running once the diagram has been written.
			.WithInitialState(
				new CustomResourceSnapshot
				{
					ResourceType = "ERDiagram",
					IsHidden = false,
					State = KnownResourceStates.Starting,
					Properties = [],
				}
			);

		// The sidecar is an implementation detail of this diagram rather than a peer of it. The legacy
		// layout leaves it flat, as it was before 13.6.
		if (inner is not null && !usesLegacyLayout)
		{
			appBuilder.CreateResourceBuilder(inner).WithParentRelationship(diagram.Resource);
		}

		return (diagram, snapshot);
	}

	/// <summary>Includes this project's Entity Framework Core model in the ER diagram.</summary>
	/// <param name="builder">The project resource builder.</param>
	/// <param name="label">Optional label for this project's group in the diagram.</param>
	[AspireExport]
	public static IResourceBuilder<T> WithEntityFrameworkModel<T>(
		this IResourceBuilder<T> builder,
		string? label = null
	)
		where T : IResource
	{
		ArgumentNullException.ThrowIfNull(builder);

		return builder.WithEntityFrameworkModel(options => options.Label = label);
	}

	/// <summary>
	/// Includes this project's Entity Framework Core model in the ER diagram, with per-project filters.
	/// </summary>
	/// <remarks>
	/// Opting in is not required — every project is scanned by default. Use this to pin a project in
	/// when automatic discovery is disabled, to label its group, or to include or exclude specific
	/// contexts from this project alone.
	/// </remarks>
	/// <param name="builder">The project resource builder.</param>
	/// <param name="configure">Callback that configures this project's contribution.</param>
	[AspireExportIgnore]
	public static IResourceBuilder<T> WithEntityFrameworkModel<T>(
		this IResourceBuilder<T> builder,
		Action<AspireC4EfProjectOptions> configure
	)
		where T : IResource
	{
		ArgumentNullException.ThrowIfNull(builder);
		ArgumentNullException.ThrowIfNull(configure);

		AspireC4EfProjectOptions options = new();
		configure(options);

		return builder.WithAnnotation(
			new AspireC4EfProjectAnnotation(options),
			ResourceAnnotationMutationBehavior.Replace
		);
	}

	/// <summary>
	/// Switches the ER diagram sidecar from the default container to a locally installed <c>d2</c>
	/// binary.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Unlike the LikeC4 sidecar there is no JavaScript-runtime fallback: d2 ships as a Go binary, and
	/// the <c>@d2lang/d2</c> npm package is a WASM library with no executable. <c>d2</c> must be on
	/// <c>PATH</c> — installed via scoop, Homebrew, <c>install.sh</c> or <c>go install</c>.
	/// </para>
	/// <para>
	/// Call this <b>after</b> <see cref="WithEntityFrameworkDiagram"/>, which creates the container this
	/// replaces.
	/// </para>
	/// </remarks>
	/// <param name="builder">The AspireC4 resource builder.</param>
	/// <param name="command">The executable to run. Defaults to <c>d2</c> resolved from <c>PATH</c>.</param>
	[AspireExport(MethodName = "withLocalD2CLI")]
	public static IResourceBuilder<AspireC4Resource> WithLocalD2CLI(
		this IResourceBuilder<AspireC4Resource> builder,
		string? command = null
	)
	{
		ArgumentNullException.ThrowIfNull(builder);

		ReplaceSidecarWithLocalD2(builder.ApplicationBuilder, command);

		return builder;
	}

	/// <summary>Replaces the ER diagram's container sidecar with a local <c>d2</c> executable.</summary>
	static void ReplaceSidecarWithLocalD2(IDistributedApplicationBuilder appBuilder, string? command)
	{
		var diagram = appBuilder.Resources.OfType<AspireC4EfResource>().FirstOrDefault()
			?? throw new InvalidOperationException(
				$"No ER diagram resource was found. Call {nameof(AddAspireC4EntityFramework)}() or "
					+ $"{nameof(WithEntityFrameworkDiagram)}() before {nameof(WithLocalD2CLI)}()."
			);

		if (diagram.InnerResource is null)
		{
			throw new InvalidOperationException(
				$"{nameof(WithLocalD2CLI)}() only applies to the {nameof(ErdRenderer.D2)} renderer. "
					+ $"Set {nameof(AspireC4EfDiagramOptions.Renderer)} to {nameof(ErdRenderer.D2)} in "
					+ $"{nameof(WithEntityFrameworkDiagram)}()."
			);
		}

		appBuilder.Resources.Remove(diagram.InnerResource);

		// Someone who has replaced the sidecar with a local binary has said that this machine renders d2
		// without a container, so image export should take them at their word rather than pulling the
		// image anyway. PostConfigure runs last, so this is not overwritten by configuration binding.
		var localCommand = command ?? D2LocalServerResource.DefaultCommand;

		appBuilder.Services.PostConfigure<AspireC4EfDiagramOptions>(options => options.D2Command ??= localCommand);

		// The container variant registers no health check, so unlike the LikeC4 sidecar there is no
		// stale service-level registration to clean up here.
		D2LocalServerResource local = new(
			DefaultResourceName + ServerResourceSuffix,
			localCommand,
			diagram.OutputDirectory
		);

		appBuilder
			.AddResource(local)
			.WithArgs(context =>
			{
				var options = context
					.ExecutionContext.Services.GetRequiredService<IOptions<AspireC4EfDiagramOptions>>()
					.Value;

				context.Args.Add("--watch");
				context.Args.Add("--host");
				context.Args.Add("0.0.0.0");
				context.Args.Add("--port");
				context.Args.Add(D2ServerResource.DefaultPort.ToString(CultureInfo.InvariantCulture));
				context.Args.Add("--browser");
				context.Args.Add("0");
				context.Args.Add("--layout");
				context.Args.Add(options.LayoutEngine.ToEngineName());
				context.Args.Add(Path.Combine(diagram.OutputDirectory, $"{options.FileName}.d2"));

				// d2 writes the compiled SVG on every pass; keeping it out of the generated-diagram
				// directory stops it appearing as untracked build output in the consumer's repository.
				context.Args.Add(Path.Combine(Path.GetTempPath(), $"{options.FileName}.svg"));

				return Task.CompletedTask;
			})
			.WithHttpEndpoint(targetPort: D2ServerResource.DefaultPort, name: AspireC4EfResource.HttpEndpointName)
			.WithUrlForEndpoint(AspireC4EfResource.HttpEndpointName, url =>
			{
				url.DisplayText = "View ER Diagram";
				url.DisplayLocation = UrlDisplayLocation.SummaryAndDetails;
			})
			.ExcludeFromLikeC4()
			.ExcludeFromManifest();

		// Replaces the container, so it inherits the container's place under the diagram row — or stays
		// flat, as the container did, when the legacy layout is in force.
		if (!diagram.UsesLegacyLayout)
		{
			appBuilder.CreateResourceBuilder(local).WithParentRelationship(diagram);
		}

		diagram.InnerResource = local;
	}

	/// <summary>
	/// Creates the static file server for the renderers that write a viewer rather than running one.
	/// </summary>
	/// <remarks>
	/// The whole output directory is served, not just the viewer, so every generated export is
	/// downloadable from the same URL.
	/// </remarks>
	static IResourceBuilder<ErdViewerServerResource> CreateViewerServerResource(
		IDistributedApplicationBuilder builder,
		AspireC4EfDiagramOptions options,
		string outputDirectory,
		int? port
	) =>
		builder
			.AddResource(new ErdViewerServerResource(DefaultResourceName + ServerResourceSuffix))
			.WithImage(ErdViewerServerResource.DefaultImage)
			.WithImageTag(options.ViewerServerImageTag ?? ErdViewerServerResource.DefaultTag)
			.WithImageRegistry(ErdViewerServerResource.DefaultRegistry)
			.WithBindMount(outputDirectory, ErdViewerServerResource.WebRoot, isReadOnly: true)
			.WithHttpEndpoint(
				port: port,
				targetPort: ErdViewerServerResource.DefaultPort,
				name: AspireC4EfResource.HttpEndpointName
			)
			.WithUrlForEndpoint(AspireC4EfResource.HttpEndpointName, url =>
			{
				url.DisplayText = "View ER Diagram";
				url.DisplayLocation = UrlDisplayLocation.SummaryAndDetails;
			})
			.WithHttpHealthCheck("/", statusCode: 200, endpointName: AspireC4EfResource.HttpEndpointName)
			.ExcludeFromLikeC4()
			.ExcludeFromManifest();

	static IResourceBuilder<D2ServerResource> CreateServerResource(
		IDistributedApplicationBuilder builder,
		AspireC4EfDiagramOptions options,
		string outputDirectory,
		int? port
	)
	{
		var file = $"{D2ServerResource.WorkspacePath}/{options.FileName}.d2";

		return builder
			.AddResource(new D2ServerResource(DefaultResourceName + ServerResourceSuffix))
			.WithImage(D2ServerResource.DefaultImage)
			.WithImageTag(options.ContainerImageTag ?? D2ServerResource.DefaultTag)
			.WithImageRegistry(D2ServerResource.DefaultRegistry)
			.WithBindMount(outputDirectory, D2ServerResource.WorkspacePath, isReadOnly: true)
			.WithHttpEndpoint(
				port: port,
				targetPort: D2ServerResource.DefaultPort,
				name: AspireC4EfResource.HttpEndpointName
			)
			.WithUrlForEndpoint(AspireC4EfResource.HttpEndpointName, url =>
			{
				url.DisplayText = "View ER Diagram";
				url.DisplayLocation = UrlDisplayLocation.SummaryAndDetails;
			})
			.WithArgs(
				"--watch",
				// Without an explicit host d2 binds to localhost inside the container and the
				// published port never reaches it.
				"--host",
				"0.0.0.0",
				"--port",
				D2ServerResource.DefaultPort.ToString(CultureInfo.InvariantCulture),
				// d2 opens a browser by default, which has nothing to open in a container.
				"--browser",
				"0",
				// dagre, the default, cannot target individual sql_table rows.
				"--layout",
				options.LayoutEngine.ToEngineName(),
				file,
				// d2 --watch writes the compiled SVG to disk on every compile, defaulting to a path
				// beside the input. The workspace is mounted read-only, so without an explicit
				// writable output path every compile fails with "read-only file system" — the server
				// still answers 200 but never renders anything. /tmp is writable by the image's
				// non-root user; a tmpfs mount is not, as it lands root-owned.
				$"/tmp/{options.FileName}.svg"
			)
			.ExcludeFromManifest();
	}

	/// <summary>
	/// Resolves the configured output directory to an absolute path without a trailing separator, so it
	/// compares and combines consistently however it was written — matching the architecture diagram.
	/// </summary>
	static string ResolveOutputDirectory(string appHostDirectory, string outputDirectory) =>
		Path.TrimEndingDirectorySeparator(
			Path.IsPathRooted(outputDirectory)
				? outputDirectory
				: Path.GetFullPath(Path.Combine(appHostDirectory, outputDirectory))
		);
}
