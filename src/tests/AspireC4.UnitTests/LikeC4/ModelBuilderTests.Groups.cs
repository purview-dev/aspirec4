using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.AspireC4.LikeC4;
using Aspire.Hosting.AspireC4.LikeC4.Annotations;
using Aspire.Hosting.AspireC4.LikeC4.Generators;

namespace Aspire.Hosting.AspireC4;

/// <summary>
/// Covers exclusion interacting with view groups: a resource in a <c>group 'label' { include … }</c>
/// block has to be excluded exactly like an ungrouped one, and a group must never survive with a member
/// the model no longer contains.
/// </summary>
partial class ModelBuilderTests
{
	[Test]
	public async Task Build_WithAGroupedResourceThatMatchesAnExcludedType_LeavesTheGroupWithItsVisibleMembers()
	{
		// Arrange
		var api = CreateContainerResource("api");
		api.Annotations.Add(new LikeC4GroupAnnotation("Platform"));
		GroupedToolingResource tooling = new("tooling");
		tooling.Annotations.Add(new LikeC4GroupAnnotation("Platform"));
		HashSet<Type> excludedTypes = [typeof(GroupedToolingResource)];

		// Act
		var model = ModelBuilder.Build([api, tooling], excludedResourceTypes: excludedTypes);

		// Assert
		await Assert.That(model.Elements.Select(e => e.Name)).DoesNotContain("tooling");
		await Assert.That(model.Elements.Select(e => e.Name)).Contains("api");
		await Assert.That(model.Elements.Single().Group).IsEqualTo("Platform");
	}

	[Test]
	public async Task Build_WithAGroupedResourceExcludedByAnnotation_LeavesItOutOfTheGroup()
	{
		// Arrange
		var api = CreateContainerResource("api");
		api.Annotations.Add(new LikeC4GroupAnnotation("Platform"));
		var cache = CreateContainerResource("cache");
		cache.Annotations.Add(new LikeC4GroupAnnotation("Platform"));
		cache.Annotations.Add(new ExcludeFromLikeC4Annotation());

		// Act
		var model = ModelBuilder.Build([api, cache]);

		// Assert
		await Assert.That(model.Elements.Select(e => e.Name)).DoesNotContain("cache");
		await Assert.That(model.Elements.Select(e => e.Name)).Contains("api");
	}

	[Test]
	public async Task Build_WhenEveryMemberOfAGroupIsExcluded_EmitsNoGroupBlock()
	{
		// A group block is derived from the elements in it, so once they are all excluded there is
		// nothing left to name — the generated view must not carry a stray `group` header.
		// Arrange
		GroupedToolingResource first = new("first-tool");
		first.Annotations.Add(new LikeC4GroupAnnotation("Platform"));
		GroupedToolingResource second = new("second-tool");
		second.Annotations.Add(new LikeC4GroupAnnotation("Platform"));
		HashSet<Type> excludedTypes = [typeof(GroupedToolingResource)];

		// Act
		var model = ModelBuilder.Build([first, second], excludedResourceTypes: excludedTypes);
		var dsl = LikeC4DSLGenerator.Generate(model, new AspireC4DiagramOptions());

		// Assert
		await Assert.That(model.Elements).IsEmpty();
		await Assert.That(dsl).DoesNotContain("group 'Platform'");
	}

	sealed class GroupedToolingResource(string name) : ContainerResource(name);
}
