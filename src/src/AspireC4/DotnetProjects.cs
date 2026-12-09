namespace Aspire.Hosting.AspireC4;

/// <summary>
/// Recognises a .NET project resource in one place.
/// </summary>
/// <remarks>
/// Aspire 17's <c>DotnetProjectResource</c>, added with <c>AddDotnetProject</c>, implements
/// <see cref="IDotnetProgramResource"/>; matching the interface draws a project resource as a project
/// without depending on the concrete type.
/// </remarks>
static class DotnetProjects
{
	public static bool IsDotnetProject(IResource resource) => resource is IDotnetProgramResource;

	public static IEnumerable<IResource> In(DistributedApplicationModel appModel) =>
		appModel.Resources.Where(IsDotnetProject);
}
