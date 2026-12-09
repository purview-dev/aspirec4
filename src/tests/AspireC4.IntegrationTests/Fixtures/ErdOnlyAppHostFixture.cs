using System.Diagnostics;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using ErdOnlyAppHost = Projects.TestAppHost_ErdOnly;

namespace Aspire.Hosting.AspireC4.Fixtures;

/// <summary>
/// Starts the standalone ER-diagram AppHost (<c>TestAppHost.ErdOnly</c>, which calls
/// <c>AddAspireC4EntityFramework()</c> and no <c>AddAspireC4()</c>) once per test session, so the tests
/// can prove the ER diagram runs with no LikeC4 architecture diagram.
/// </summary>
public sealed class ErdOnlyAppHostFixture : TUnit.Aspire.AspireFixture<ErdOnlyAppHost>
{
	/// <summary>Set when the container runtime is unavailable; consuming tests should skip when non-null.</summary>
	public string? SkipReason { get; private set; }

	DistributedApplication? _app;
	AppHostRunLock? _appHostRunLock;

	protected override bool EnableTelemetryCollection => false;

	/// <summary>As in the combined fixture: three minutes, because `just test` runs every project at once.</summary>
	protected override TimeSpan ResourceTimeout => TimeSpan.FromMinutes(3);

	/// <summary>The ER diagram's output directory, read back off the resource so it matches what is served.</summary>
	public string ErOutputDirectory =>
		(GetResource("aspirec4-er") as EntityFrameworkCore.ApplicationModel.AspireC4EfResource)?.OutputDirectory
		?? string.Empty;

	/// <summary>Path of the generated ER model. The default renderer emits JSON.</summary>
	public string ErDiagramPath => Path.Combine(ErOutputDirectory, "schema.gen.json");

	/// <summary>Finds a resource in the running application model, so tests can assert what is (not) there.</summary>
	public IResource? GetResource(string resourceName) =>
		_app
			?.Services.GetRequiredService<DistributedApplicationModel>()
			.Resources.FirstOrDefault(r => r.Name.Equals(resourceName, StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// Turns image export off — it drives a headless browser and is covered elsewhere. The diagram's
	/// default output directory (<c>./.aspirec4/erd/</c> beside the AppHost, git-ignored) is used as-is,
	/// exactly as the combined fixture does, because the viewer server's bind mount is fixed at builder
	/// time and must match where the diagram is written.
	/// </summary>
	protected override void ConfigureBuilder(IDistributedApplicationTestingBuilder builder)
	{
		builder.Services.PostConfigure<EntityFrameworkCore.AspireC4EfDiagramOptions>(static opts =>
			opts.ExportImages = false
		);
	}

	/// <summary>
	/// Waits for the ER diagram row to reach Running. The default <c>AllHealthy</c> wait is unsuitable: the
	/// hidden <c>__dotnet-project-build</c> resource completes into a terminal <c>Finished</c> state, which
	/// Aspire's fail-fast treats as a startup failure.
	/// </summary>
	protected override async Task WaitForResourcesAsync(DistributedApplication app, CancellationToken cancellationToken)
	{
		_app = app;

		var notificationService = app.Services.GetRequiredService<ResourceNotificationService>();

		string? lastObservedState = null;
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		cts.CancelAfter(ResourceTimeout);

		try
		{
			await foreach (var evt in notificationService.WatchAsync(cts.Token))
			{
				if (!evt.Resource.Name.Equals("aspirec4-er", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				lastObservedState = evt.Snapshot.State?.Text;

				if (lastObservedState == KnownResourceStates.Running)
				{
					return;
				}

				if (
					lastObservedState == KnownResourceStates.FailedToStart
					|| lastObservedState == KnownResourceStates.RuntimeUnhealthy
					|| lastObservedState == KnownResourceStates.Exited
				)
				{
					throw new InvalidOperationException(
						$"The ER diagram resource reached terminal state '{lastObservedState}' instead of Running."
					);
				}
			}
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			throw new TimeoutException(
				$"The ER diagram resource did not reach Running within {ResourceTimeout.TotalSeconds}s. "
					+ $"Last observed state: '{lastObservedState ?? "(none)"}'"
			);
		}
	}

	public override async Task InitializeAsync()
	{
		if (!await IsContainerRuntimeAvailableAsync(RunCancellationToken))
		{
			var runtime = Environment.GetEnvironmentVariable("ASPIRE_CONTAINER_RUNTIME") ?? "docker";
			var reason = $"Container runtime '{runtime}' is not available on this machine.";

			if (RequiredEnvironment.DockerRequired)
			{
				throw new InvalidOperationException(
					$"{reason} It is required here ({RequiredEnvironment.RequireDockerVariable}, or GitHub Actions)."
				);
			}

			SkipReason = reason;
			return;
		}

		// Held until DisposeAsync so this AppHost does not run beside the other suites' AppHosts.
		_appHostRunLock = await AppHostRunLock.AcquireAsync(RunCancellationToken);

		await base.InitializeAsync();
	}

	public override async ValueTask DisposeAsync()
	{
		await base.DisposeAsync();

		_appHostRunLock?.Dispose();
		_appHostRunLock = null;
	}

	static async Task<bool> IsContainerRuntimeAvailableAsync(CancellationToken cancellationToken)
	{
		var runtime = Environment.GetEnvironmentVariable("ASPIRE_CONTAINER_RUNTIME") ?? "docker";
		try
		{
			using var proc = Process.Start(
				new ProcessStartInfo
				{
					FileName = runtime,
					Arguments = "info",
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					UseShellExecute = false,
					CreateNoWindow = true,
				}
			);
			if (proc is null)
				return false;

			await proc.WaitForExitAsync(cancellationToken);
			return proc.ExitCode == 0;
		}
		// Intentionally swallow all exceptions — this method probes availability.
#pragma warning disable CA1031
		catch
		{
			return false;
		}
#pragma warning restore CA1031
	}
}
