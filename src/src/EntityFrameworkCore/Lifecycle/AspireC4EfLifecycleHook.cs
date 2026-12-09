using System.Collections.Immutable;
using Aspire.Hosting.AspireC4.ApplicationModel;
using Aspire.Hosting.AspireC4.EntityFrameworkCore.Annotations;
using Aspire.Hosting.AspireC4.EntityFrameworkCore.ApplicationModel;
using Aspire.Hosting.AspireC4.EntityFrameworkCore.Models;
using Aspire.Hosting.Eventing;
using Aspire.Hosting.Lifecycle;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aspire.Hosting.AspireC4.EntityFrameworkCore.Lifecycle;

/// <summary>
/// Generates the d2 ER diagram on startup and regenerates it when a contributing project restarts.
/// </summary>
/// <remarks>
/// Deliberately a separate subscriber from the LikeC4 hook rather than an extension of it: that hook
/// resolves its resource with <c>OfType&lt;AspireC4Resource&gt;().FirstOrDefault()</c>, and keeping the
/// two independent avoids disturbing that assumption.
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
	"Maintainability",
	"CA1506:Avoid excessive class coupling",
	Justification = "Like the LikeC4 hook, this class spans many resource types and state changes; the helpers it leans on are shared with that hook."
)]
sealed partial class AspireC4EfLifecycleHook(
	IOptions<AspireC4EfDiagramOptions> options,
	ResourceNotificationService resourceNotificationService,
	ResourceLoggerService resourceLoggerService
) : IDistributedApplicationEventingSubscriber
{
	readonly AspireC4EfDiagramOptions _options = options.Value;

	readonly ErdBackgroundTask _background = new(resourceNotificationService, resourceLoggerService);

	/// <summary>The last written body, with the timestamp header stripped, used to skip no-op writes.</summary>
	string? _lastRawBody;

	/// <summary>
	/// The number of contexts in the diagram last written.
	/// </summary>
	/// <remarks>
	/// Used to refuse a regeneration that finds nothing. Replacing a good diagram with an empty one
	/// loses information that cannot be recovered from, whereas keeping the previous file self-corrects
	/// on the next successful read.
	/// </remarks>
	int _writtenContextCount;

	/// <summary>The projects that contributed at least one context to the last load.</summary>
	/// <remarks>
	/// Set by <see cref="WriteDiagramAsync"/>, which runs before cross-linking starts, so the diagram
	/// link is added only to the projects that actually appear in it.
	/// </remarks>
	IReadOnlyList<IResource> _contributors = [];

	/// <summary>
	/// Whether the LikeC4 architecture diagram is present, so the ER diagram only cross-links onto its
	/// elements when there is one — a standalone ER diagram (<c>AddAspireC4EntityFramework()</c>) has none.
	/// </summary>
	bool _hasArchitectureDiagram;

	/// <inheritdoc/>
	public Task SubscribeAsync(
		IDistributedApplicationEventing eventing,
		DistributedApplicationExecutionContext executionContext,
		CancellationToken cancellationToken
	)
	{
		ArgumentNullException.ThrowIfNull(eventing);
		ArgumentNullException.ThrowIfNull(executionContext);

		// Recorded before anything subscribes, because WriteDiagramAsync is reached from the publish
		// path too and has no other way to tell the two apart.
		_isPublishMode = executionContext.IsPublishMode;

		eventing.Subscribe<BeforeStartEvent>(
			async (evt, ct) =>
			{
				var resource = evt.Model.Resources.OfType<AspireC4EfResource>().FirstOrDefault();

				if (resource is null)
				{
					return;
				}

				// Recorded so the cross-linking step knows whether there is an architecture diagram to
				// link the ER diagram from — there is not when the ER diagram is standalone.
				_hasArchitectureDiagram = evt.Model.Resources.OfType<AspireC4Resource>().Any();

				// The outer diagram row carries the standard annotations; the hidden sidecar is what
				// actually starts, so the explicit-start annotation has to move across before Aspire
				// decides what to start. Done here because .WithExplicitStart() is called after
				// WithEntityFrameworkDiagram() returns.
				var explicitStart = AspireC4.Lifecycle.DiagramLifecycle.PropagateExplicitStart(
					resource,
					resource.InnerResource
				);

				if (explicitStart)
				{
					// Exporting shells out to d2 and can start a container; hold it back until started.
					_exportDeferred = true;
				}

				// Added before the first write so the command is on the row from the outset, disabled
				// until the first export resolves a directory for it. Pointless on publish, which has no
				// dashboard to put it on and exports nothing for it to open.
				if (_options.ExportImages && !_isPublishMode)
				{
					AddOpenImagesCommand(resource);
				}

				// A diagram that cannot be generated must not stop the application it describes from
				// starting, so the first write reports its failure on the row like every later one.
				var contexts = 0;
				await _background
					.RunAsync(
						"generate the diagram",
						resource,
						async () => contexts = await WriteDiagramAsync(evt.Model, resource, ct).ConfigureAwait(false),
						writesDiagram: true,
						ct
					)
					.ConfigureAwait(false);

				// Backstop for the descriptor lookup. The diagram is built from each contributing
				// project's build output, which may not exist yet, and the project watch below only
				// fires when a project reaches Running — which never happens when the project runner
				// itself fails. Retrying a bounded number of times lets the diagram converge on the
				// real model instead of staying empty for the life of the application.
				if (contexts == 0)
				{
					_ = _background.Start(
						"retry until a model is found",
						resource,
						() => RetryUntilModelFoundAsync(evt.Model, resource, ct),
						writesDiagram: true,
						ct
					);
				}

				// The sidecar is an implementation detail: the diagram row forwards its URLs and its
				// console output, so it is the single entry worth looking at. Matches how the LikeC4
				// hook treats its own server resource.
				if (resource.InnerResource is not null)
				{
					_ = _background.Start(
						"keep the server hidden",
						resource,
						() => KeepHiddenAsync(resource.InnerResource, ct),
						writesDiagram: false,
						ct
					);
					_ = _background.Start(
						"forward the server's logs",
						resource,
						() => ForwardInnerResourceLogsAsync(resource, ct),
						writesDiagram: false,
						ct
					);

					// Start/Stop/Restart on the diagram row forward to the hidden sidecar, so the row
					// that replaced the sidecar can still drive it. An explicitly-started diagram writes
					// its diagram on demand rather than at launch.
					AspireC4.Lifecycle.DiagramLifecycle.AddLifecycleCommands(
						resource,
						resource.InnerResource,
						beforeStart: explicitStart ? _ => RunDeferredStartupAsync(evt.Model, resource, ct) : null
					);

					if (explicitStart)
					{
						_ = RunDeferredStartupOnStartAsync(evt.Model, resource, resource.InnerResource, ct);
					}
				}

				// Hiding the diagram too leaves the URL cross-linked onto the contributing projects as
				// the only way in, which is the whole point of the option.
				if (_options.HideFromDashboard)
				{
					_ = _background.Start(
						"keep the diagram hidden",
						resource,
						() => KeepHiddenAsync(resource, ct),
						writesDiagram: false,
						ct
					);
				}

				// The descriptor is read from each project's build output, which may not exist on the
				// very first run after a clean. Regenerating once projects start makes that self-healing.
				_ = _background.Start(
					"watch the contributing projects",
					resource,
					() => WatchProjectsAsync(evt.Model, resource, ct),
					writesDiagram: false,
					ct
				);
				_ = _background.Start(
					"link the diagram to its projects",
					resource,
					() => CrossLinkAsync(resource, ct),
					writesDiagram: false,
					ct
				);
				_ = _background.Start(
					"publish the viewer link",
					resource,
					() => PublishViewerAccessAsync(resource, ct),
					writesDiagram: false,
					ct
				);
			}
		);

		return Task.CompletedTask;
	}

	internal async Task<int> WriteDiagramAsync(
		DistributedApplicationModel model,
		AspireC4EfResource resource,
		CancellationToken cancellationToken
	)
	{
		var logger = resourceLoggerService.GetLogger(resource);
		var load = LoadModel(model, _options, logger);

		_contributors = load.Contributors;

		var efModel = load.Model;
		var directory = ResolveOutputDirectory(resource);

		// A pass that finds nothing must not replace a diagram that was already produced. The
		// descriptor is read from a project's build output, which is briefly unreadable while that
		// project is being rebuilt — and reading it a moment too early used to leave an empty diagram
		// on disk for the rest of the run, because the next write is then skipped as a no-op.
		if (efModel.Contexts.Count == 0 && _writtenContextCount > 0)
		{
			ErdLog.NoModelsFoundKeepingExisting(logger, directory);

			return 0;
		}

		var files = ErdOutput.Create(efModel, _options);

		// The first file is the diagram itself. This in-memory check decides whether the diagram changed
		// within this run; it starts empty on every run, so the writes below also compare against the
		// bytes already on disk, which is what keeps a restart of an unchanged application from touching
		// the working tree.
		var body = StripHeader(files[0].Content);

		if (string.Equals(body, _lastRawBody, StringComparison.Ordinal))
		{
			ErdLog.Unchanged(logger);

			// A pass that fails before reaching the model (a project's build output mid-rewrite, say)
			// leaves the row failed; this one succeeded, so the diagram on disk is current again.
			if (_background.ClearFailure())
			{
				await resourceNotificationService
					.PublishUpdateAsync(resource, snapshot => snapshot with { State = KnownResourceStates.Running })
					.ConfigureAwait(false);
			}

			return efModel.Contexts.Count;
		}

		Directory.CreateDirectory(directory);

		foreach (var file in files)
		{
			var path = Path.Combine(directory, file.FileName);

			// Remembered so the dashboard command knows what to open.
			if (file.FileName.Equals("index.html", StringComparison.OrdinalIgnoreCase))
			{
				_viewerPath = path;
			}

			if (await GeneratedOutput.WriteIfChangedAsync(path, file.Content, cancellationToken).ConfigureAwait(false))
			{
				ErdLog.Wrote(logger, path);
			}
		}

		if (_options.GenerateGitIgnoreFile)
		{
			await WriteGitIgnoreAsync(directory, files, logger, cancellationToken).ConfigureAwait(false);
		}

		// Recorded only once every file is on disk. Recording it first meant a write that threw part-way
		// through made every later pass look like a no-op, so the half-written diagram stayed for the run.
		_lastRawBody = body;

		var tables = efModel.Contexts.Sum(c => c.Tables.Count);

		_writtenContextCount = efModel.Contexts.Count;

		ErdLog.Generated(logger, _options.Renderer, efModel.Contexts.Count, tables);

		// A context recovered from metadata cannot show fluent configuration, so say so rather than
		// letting a partial model pass for a complete one.
		var approximate = efModel.Contexts.Count(c => c.Fidelity == EfModelFidelity.Approximate);

		if (approximate > 0)
		{
			ErdLog.ApproximateContexts(logger, approximate, efModel.Contexts.Count);
		}

		if (efModel.Contexts.Count == 0)
		{
			ErdLog.NoModelsFound(logger);
		}

		// The viewer loads its JavaScript from vendor/ rather than a CDN, so the dependencies ship
		// with the package and are written out here. Without this the page loads and renders nothing.
		if (_viewerPath is not null)
		{
			var written = await InteractiveViewer
				.WriteVendorAssetsAsync(directory, _options.Renderer, cancellationToken)
				.ConfigureAwait(false);

			if (written > 0)
			{
				ErdLog.ViewerDependenciesWritten(logger, written);
			}
		}

		// Reached only when the diagram actually changed — the no-op write returns above — so this is
		// the "on detected change" gate for export as well. Fire-and-forget: rendering an image shells
		// out to d2, which must not sit between the application and its own startup.
		// Never on publish, which generates its output and exits — see _isPublishMode.
		// Held back entirely until the diagram is started when it was registered with
		// .WithExplicitStart() — see ExportAllowed.
		if (ShouldExportImages(_options.ExportImages, efModel.Contexts.Count, _isPublishMode) && ExportAllowed)
		{
			// Resolved here rather than inside the export so the dashboard property published below is
			// already correct; the export itself races the publish and could not be relied on for it.
			_imageDirectory = ErdImageExporter.ResolveImageDirectory(_options, resource.AppHostDirectory);

			_ = _background.Start(
				"export the diagram's images",
				resource,
				() => ExportImagesAsync(efModel, directory, resource.AppHostDirectory, logger, cancellationToken),
				writesDiagram: false,
				cancellationToken
			);
		}

		// This resource runs no process of its own, so it has to publish its own state or the
		// dashboard leaves it Unknown with no logs. Running also replaces an earlier failed state.
		_background.ClearFailure();
		await resourceNotificationService
			.PublishUpdateAsync(resource, snapshot =>
				snapshot with
				{
					State = KnownResourceStates.Running,
					Properties = WithDiagramProperties(snapshot.Properties, directory, efModel.Contexts.Count, tables),
				}
			)
			.ConfigureAwait(false);

		return efModel.Contexts.Count;
	}

	/// <summary>
	/// Adds or updates this diagram's properties on a snapshot, leaving every other property in place.
	/// </summary>
	/// <remarks>
	/// Replacing the collection instead would discard what Aspire itself puts there — notably
	/// <c>resource.parentName</c>, which is what the dashboard builds its resource tree from. Aspire
	/// currently re-applies that one on each publish, so the nesting survives either way, but the
	/// dependency is invisible and silent when it breaks: the
	/// <see cref="ResourceRelationshipAnnotation"/> stays intact, so the application model and every
	/// unit test still look correct while the row quietly unnests itself in the dashboard. The LikeC4
	/// hook upserts for the same reason.
	/// </remarks>
	ImmutableArray<ResourcePropertySnapshot> WithDiagramProperties(
		ImmutableArray<ResourcePropertySnapshot> properties,
		string directory,
		int contexts,
		int tables
	)
	{
		ResourcePropertySnapshot[] diagram =
		[
			new("Renderer", _options.Renderer.ToString()),
			new("Output", directory),
			new("Contexts", contexts),
			new("Tables", tables),
			// Shown so the folder can be found without knowing the convention; the command beside it
			// opens the same path. Omitted entirely when export is off, rather than advertising a
			// directory that will stay empty.
			.. _imageDirectory is { } images ? (ResourcePropertySnapshot[])[new("Images", images)] : [],
		];

		// Regeneration republishes on every contributing project restart, so this has to be an upsert:
		// appending unconditionally would grow the row a duplicate set per restart.
		foreach (var property in diagram)
		{
			properties = Upsert(properties, property);
		}

		return properties;
	}

	static ImmutableArray<ResourcePropertySnapshot> Upsert(
		ImmutableArray<ResourcePropertySnapshot> properties,
		ResourcePropertySnapshot property
	)
	{
		for (var i = 0; i < properties.Length; i++)
		{
			if (properties[i].Name.Equals(property.Name, StringComparison.Ordinal))
			{
				return properties.SetItem(i, property);
			}
		}

		return properties.Add(property);
	}

	/// <summary>
	/// Resolves where the diagram is written, preferring the configuration-bound options over the
	/// directory captured when the builder ran.
	/// </summary>
	/// <remarks>
	/// The sidecar's bind mount is fixed at builder time and cannot follow a configuration override, so
	/// overriding <c>OutputDirectory</c> through configuration changes where the file is written but
	/// not what the container serves. Prefer the <c>configure</c> callback unless you only need the
	/// generated file.
	/// </remarks>
	string ResolveOutputDirectory(AspireC4EfResource resource) =>
		string.IsNullOrWhiteSpace(_options.OutputDirectory) ? resource.OutputDirectory
		: Path.IsPathRooted(_options.OutputDirectory) ? _options.OutputDirectory
		: Path.GetFullPath(Path.Combine(resource.AppHostDirectory, _options.OutputDirectory));

	/// <summary>Loads and merges the EF descriptors from every contributing project resource.</summary>
	/// <param name="model">The application model to read the contributing projects from.</param>
	/// <param name="options">The diagram options, which select the projects and filter the contexts.</param>
	/// <param name="logger">
	/// Where to explain a project that produced no model, or <see langword="null"/> to stay silent. The
	/// backstop probe passes <see langword="null"/> so a still-failing lookup is not logged per attempt.
	/// </param>
	internal static EfModelLoad LoadModel(
		DistributedApplicationModel model,
		AspireC4EfDiagramOptions options,
		ILogger? logger = null
	)
	{
		ArgumentNullException.ThrowIfNull(model);
		ArgumentNullException.ThrowIfNull(options);

		List<EfModel> models = [];
		List<IResource> contributors = [];

		foreach (var resource in SelectProjects(model, options))
		{
			if (!resource.TryGetLastAnnotation<IProjectMetadata>(out var metadata))
			{
				continue;
			}

			var projectModel = ApplyProjectFilters(
				EfModelLoader.LoadFromProject(metadata.ProjectPath, out var diagnostics),
				resource
			);

			models.Add(projectModel);

			if (projectModel.Contexts.Count > 0)
			{
				contributors.Add(resource);

				if (logger is not null)
				{
					// Says which discovery source won, which is otherwise only visible when one fails.
					var approximate = projectModel.Contexts.Count(c => c.Fidelity == EfModelFidelity.Approximate);

					ErdLog.ProjectModelLoaded(
						logger,
						diagnostics.ProjectPath,
						projectModel.Contexts.Count,
						diagnostics.DumpStatus,
						diagnostics.DescriptorsFound,
						approximate
					);
				}
			}
			else if (logger is not null && resource.TryGetLastAnnotation<AspireC4EfProjectAnnotation>(out _))
			{
				// Only a project the user opted in explicitly is worth warning about: under automatic
				// discovery, a project with no DbContext is entirely expected.
				ErdLog.ProjectProducedNoModel(
					logger,
					diagnostics.ProjectPath,
					diagnostics.OutputDirectory ?? "(none)",
					diagnostics.AssembliesScanned,
					diagnostics.DescriptorsFound,
					diagnostics.DumpStatus
				);
			}
		}

		var merged = EfModelLoader.Merge(models);
		var filtered = EfContextFilter.Apply(merged, options.IncludedContexts, options.ExcludedContexts);

		return new EfModelLoad(filtered, contributors);
	}

	/// <summary>The project resources the diagram is built from.</summary>
	/// <remarks>
	/// Every project resource is a candidate by default; <c>WithProjectOptInOnly()</c> narrows it to
	/// the projects annotated with <c>WithEntityFrameworkModel()</c>.
	/// </remarks>
	static IEnumerable<IResource> SelectProjects(DistributedApplicationModel model, AspireC4EfDiagramOptions options) =>
		model.Resources.Where(resource =>
			resource.TryGetLastAnnotation<IProjectMetadata>(out _)
			&& (options.DiscoverAllProjects || resource.TryGetLastAnnotation<AspireC4EfProjectAnnotation>(out _))
		);

	/// <summary>Applies a project's own include/exclude filters to its contribution.</summary>
	static EfModel ApplyProjectFilters(EfModel model, IResource resource) =>
		resource.TryGetLastAnnotation<AspireC4EfProjectAnnotation>(out var annotation)
			? EfContextFilter.Apply(model, annotation.Options.IncludedContexts, annotation.Options.ExcludedContexts)
			: model;

	/// <summary>How many times the empty-model backstop re-reads the descriptors.</summary>
	internal const int ModelRetryAttempts = 20;

	/// <summary>How long the empty-model backstop waits between attempts.</summary>
	internal static readonly TimeSpan ModelRetryDelay = TimeSpan.FromSeconds(3);

	/// <summary>
	/// Re-reads the descriptors until a model is found, for the case where nothing else will.
	/// </summary>
	/// <remarks>
	/// The build output a descriptor is read from can appear after startup, and the project watch only
	/// fires when a contributing project reaches <c>Running</c> — which never happens when the project
	/// runner itself fails. Without this the diagram would stay empty for the life of the application.
	/// </remarks>
	async Task RetryUntilModelFoundAsync(
		DistributedApplicationModel model,
		AspireC4EfResource resource,
		CancellationToken cancellationToken
	)
	{
		try
		{
			for (var attempt = 0; attempt < ModelRetryAttempts; attempt++)
			{
				await Task.Delay(ModelRetryDelay, cancellationToken).ConfigureAwait(false);

				// Probed silently: a still-failing lookup would otherwise repeat the per-project
				// warning on every attempt.
				if (LoadModel(model, _options).Model.Contexts.Count == 0)
				{
					continue;
				}

				await WriteDiagramAsync(model, resource, cancellationToken).ConfigureAwait(false);

				return;
			}
		}
		catch (OperationCanceledException)
		{
			// Shutdown.
		}
	}

	async Task WatchProjectsAsync(
		DistributedApplicationModel model,
		AspireC4EfResource resource,
		CancellationToken cancellationToken
	)
	{
		var watched = SelectProjects(model, _options).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

		if (watched.Count == 0)
		{
			return;
		}

		try
		{
			await foreach (var evt in resourceNotificationService.WatchAsync(cancellationToken).ConfigureAwait(false))
			{
				if (watched.Contains(evt.Resource.Name) && evt.Snapshot.State?.Text == KnownResourceStates.Running)
				{
					// Reported per write rather than around the loop: one failed regeneration — a file
					// locked by an editor, say — must not end the watch for the rest of the run.
					await _background
						.RunAsync(
							"regenerate the diagram",
							resource,
							() => WriteDiagramAsync(model, resource, cancellationToken),
							writesDiagram: true,
							cancellationToken
						)
						.ConfigureAwait(false);
				}
			}
		}
		catch (OperationCanceledException)
		{
			// Shutdown.
		}
	}

	/// <summary>
	/// Lists everything this diagram writes into its output directory in a <c>.gitignore</c> there.
	/// </summary>
	/// <remarks>
	/// <c>vendor/</c> holds the viewer's bundled JavaScript, and the d2 source is written beside the
	/// diagram whenever images are exported with a different renderer; both are listed whether or not
	/// they exist yet, so the file does not change as they appear.
	/// </remarks>
	async Task WriteGitIgnoreAsync(
		string directory,
		IReadOnlyList<ErdFile> files,
		ILogger logger,
		CancellationToken cancellationToken
	)
	{
		var result = await GeneratedOutput
			.WriteGitIgnoreAsync(
				directory,
				"The Entity Framework Core ER diagram generated by AspireC4.",
				[.. files.Select(f => f.FileName), $"{_options.FileName}.d2", "vendor/"],
				cancellationToken
			)
			.ConfigureAwait(false);

		if (result == GitIgnoreWrite.KeptUserFile)
		{
			var path = Path.Combine(directory, GeneratedOutput.GitIgnoreFileName);

			ErdLog.GitIgnoreFileKept(logger, path);
		}
	}

	/// <summary>Removes the leading comment header so generated files compare by body alone.</summary>
	internal static string StripHeader(string dsl)
	{
		ArgumentNullException.ThrowIfNull(dsl);

		var lines = dsl.Split('\n');
		var index = 0;

		// Each text format comments differently: d2 uses '#', Mermaid '%%', DBML '//'. JSON carries no
		// header at all, in which case nothing is stripped.
		while (index < lines.Length && IsHeaderComment(lines[index]))
		{
			index++;
		}

		return string.Join("\n", lines.Skip(index)).TrimStart('\n');
	}

	static bool IsHeaderComment(string line)
	{
		var trimmed = line.TrimStart();

		return trimmed.StartsWith('#')
			|| trimmed.StartsWith("%%", StringComparison.Ordinal)
			|| trimmed.StartsWith("//", StringComparison.Ordinal);
	}
}

/// <summary>A loaded model and the project resources that contributed at least one context to it.</summary>
/// <param name="Model">The merged, filtered model.</param>
/// <param name="Contributors">The projects that appear in the diagram.</param>
readonly record struct EfModelLoad(EfModel Model, IReadOnlyList<IResource> Contributors);
