// A standalone ER diagram. There is deliberately no AddAspireC4() here: the ER diagram runs on its own,
// with no LikeC4 architecture diagram, no LikeC4 server and no `.c4` model. ErdOnlyHostTests proves it.
var builder = DistributedApplication.CreateBuilder(args);

builder.AddAspireC4EntityFramework();

// The service that owns the sample Entity Framework Core models. No per-project opt-in is needed —
// the diagram discovers every project resource automatically.
#pragma warning disable ASPIREDOTNETPROJECT001 // AddDotnetProject is experimental in Aspire 17.
builder
	.AddDotnetProject("data-service", "../TestAppHost.DataService/TestAppHost.DataService.csproj")
	.WithEntityFrameworkModel(options => options.Label = "Sample Data Service");
#pragma warning restore ASPIREDOTNETPROJECT001

await builder.Build().RunAsync();

// Marker class so integration tests can reference this assembly.
sealed partial class TestAppHostErdOnlyProgram { }
