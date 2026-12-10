using Aspire.Hosting.ApplicationModel;

namespace Aspire.Hosting.AspireC4.Lifecycle;

/// <summary>
/// Unit tests for the shared diagram lifecycle helpers, which the architecture and ER hooks both use.
/// </summary>
public sealed partial class DiagramLifecycleTests
{
	[Test]
	public async Task PropagateExplicitStart_WhenTheOuterIsExplicitlyStarted_AnnotatesTheInner()
	{
		// Arrange
		var outer = CreateResource("aspirec4");
		var inner = CreateResource("aspirec4-server");
		outer.Annotations.Add(new ExplicitStartupAnnotation());

		// Act
		var result = DiagramLifecycle.PropagateExplicitStart(outer, inner);

		// Assert
		await Assert.That(result).IsTrue();
		await Assert.That(DiagramLifecycle.HasExplicitStart(inner)).IsTrue();
	}

	[Test]
	public async Task PropagateExplicitStart_WhenTheOuterIsNotExplicitlyStarted_LeavesTheInnerAlone()
	{
		// Arrange
		var outer = CreateResource("aspirec4");
		var inner = CreateResource("aspirec4-server");

		// Act
		var result = DiagramLifecycle.PropagateExplicitStart(outer, inner);

		// Assert
		await Assert.That(result).IsFalse();
		await Assert.That(DiagramLifecycle.HasExplicitStart(inner)).IsFalse();
	}

	[Test]
	public async Task PropagateExplicitStart_WhenTheInnerAlreadyCarriesIt_DoesNotDuplicate()
	{
		// Arrange
		var outer = CreateResource("aspirec4");
		var inner = CreateResource("aspirec4-server");
		outer.Annotations.Add(new ExplicitStartupAnnotation());
		inner.Annotations.Add(new ExplicitStartupAnnotation());

		// Act
		DiagramLifecycle.PropagateExplicitStart(outer, inner);

		// Assert
		await Assert.That(inner.Annotations.OfType<ExplicitStartupAnnotation>().Count()).IsEqualTo(1);
	}

	[Test]
	public async Task PropagateExplicitStart_WithNoInnerStopsAtReportingTheOuterState()
	{
		// Arrange
		var outer = CreateResource("aspirec4");
		outer.Annotations.Add(new ExplicitStartupAnnotation());

		// Act
		var result = DiagramLifecycle.PropagateExplicitStart(outer, inner: null);

		// Assert
		await Assert.That(result).IsTrue();
	}

	[Test]
	public async Task ChildrenOf_ReturnsOnlyTheRowsNestedUnderTheParent()
	{
		// Arrange
		var group = CreateResource("aspirec4");
		var likeC4 = CreateResource("aspirec4-likec4");
		var er = CreateResource("aspirec4-er");
		var unrelated = CreateResource("api");

		likeC4.Annotations.Add(new ResourceRelationshipAnnotation(group, "Parent"));
		er.Annotations.Add(new ResourceRelationshipAnnotation(group, "Parent"));
		unrelated.Annotations.Add(new ResourceRelationshipAnnotation(CreateResource("other"), "Parent"));

		// Act
		var children = DiagramLifecycle.ChildrenOf(group, [group, likeC4, er, unrelated]);

		// Assert
		await Assert.That(children.Select(c => c.Name)).IsEquivalentTo(["aspirec4-likec4", "aspirec4-er"]);
	}

	[Test]
	public async Task AddLifecycleCommands_AddsTheThreeForwardingCommands()
	{
		// Arrange
		var visible = CreateResource("aspirec4-likec4");
		var inner = CreateResource("aspirec4-server");

		// Act
		DiagramLifecycle.AddLifecycleCommands(visible, inner);

		// Assert
		var names = visible.Annotations.OfType<ResourceCommandAnnotation>().Select(a => a.Name).ToList();
		await Assert.That(names).Contains(KnownResourceCommands.StartCommand);
		await Assert.That(names).Contains(KnownResourceCommands.StopCommand);
		await Assert.That(names).Contains(KnownResourceCommands.RestartCommand);
	}

	[Test]
	public async Task AddLifecycleCommands_CalledTwice_DoesNotDuplicate()
	{
		// Arrange
		var visible = CreateResource("aspirec4-likec4");
		var inner = CreateResource("aspirec4-server");

		// Act
		DiagramLifecycle.AddLifecycleCommands(visible, inner);
		DiagramLifecycle.AddLifecycleCommands(visible, inner);

		// Assert
		await Assert
			.That(
				visible
					.Annotations.OfType<ResourceCommandAnnotation>()
					.Count(a => a.Name == KnownResourceCommands.StartCommand)
			)
			.IsEqualTo(1);
	}

	static TestResource CreateResource(string name) => new(name);

	/// <summary>A minimal concrete resource, because <see cref="Resource"/> itself is abstract.</summary>
	sealed class TestResource(string name) : Resource(name);
}
