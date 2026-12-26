using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Aspire.Hosting.AspireC4.EntityFrameworkCore.Analyzers.Analysis;

/// <summary>
/// The subset of <c>OnModelCreating</c> fluent configuration the generator interprets.
/// </summary>
/// <remarks>
/// The analyser walks the fluent configuration semantically: it resolves local builder variables,
/// follows source-declared helper methods (including generic helpers), and scans same-assembly
/// <c>IEntityTypeConfiguration&lt;T&gt;</c> classes applied through
/// <c>ApplyConfigurationsFromAssembly</c>. Configuration whose source is unavailable — a helper from
/// a referenced package, or an assembly-scanned class in a referenced assembly — is reported as
/// ASPIREC4010.
/// </remarks>
sealed class FluentConfiguration
{
	const int MaxDepth = 12;
	const int MaxMethodReads = 256;
	const int MaxConfigurationTypes = 512;

	static readonly HashSet<string> BuilderTypeNames =
	[
		with(StringComparer.Ordinal),
		"ModelBuilder",
		"EntityTypeBuilder",
		"PropertyBuilder",
		"IndexBuilder",
		"KeyBuilder",
		"OwnedNavigationBuilder",
		"OwnedEntityBuilder",
		"NavigationBuilder",
		"CollectionNavigationBuilder",
		"ReferenceNavigationBuilder",
		"CollectionCollectionBuilder",
	];

	/// <summary>A per-entity bag of interpreted configuration, keyed by entity display name.</summary>
	public Dictionary<string, EntityConfiguration> Entities { get; } = [with(StringComparer.Ordinal)];

	/// <summary>The schema set via <c>HasDefaultSchema</c>, when found.</summary>
	public string? DefaultSchema { get; private set; }

	/// <summary>Configuration sites the analyser could not interpret.</summary>
	public List<(string Description, Location? Location)> Uninterpretable { get; } = [];

	/// <summary>
	/// Whether part of the model configuration could not be read, so an entity appearing to have no
	/// primary key may still have one configured by code the analyser cannot see.
	/// </summary>
	public bool HasUninterpretableConfiguration => Uninterpretable.Count > 0;

	static readonly Dictionary<ITypeParameterSymbol, ITypeSymbol> EmptyTypeArguments = new(
		SymbolEqualityComparer.Default
	);

	readonly HashSet<IMethodSymbol> _activeMethods = [with(SymbolEqualityComparer.Default)];
	readonly HashSet<INamedTypeSymbol> _appliedConfigurationTypes = [with(SymbolEqualityComparer.Default)];
	readonly HashSet<string> _reportedUninterpretable = [with(StringComparer.Ordinal)];

	Compilation _compilation = null!;
	CancellationToken _cancellationToken;
	int _methodReads;
	bool _scannedCurrentAssembly;

	/// <summary>Reads the supported fluent configuration out of an <c>OnModelCreating</c> body.</summary>
	public static FluentConfiguration Read(
		MethodDeclarationSyntax method,
		SemanticModel semanticModel,
		CancellationToken cancellationToken
	)
	{
		FluentConfiguration config = new()
		{
			_compilation = semanticModel.Compilation,
			_cancellationToken = cancellationToken,
		};

		var frame = Frame.Empty(semanticModel);
		config.ReadMethodBody(method, frame);

		return config;
	}

	/// <summary>Reads the invocations of a configuration method body.</summary>
	void ReadMethodBody(MethodDeclarationSyntax method, Frame frame)
	{
		if (method.Body is { } body)
		{
			ReadNodes(body.DescendantNodes(), frame);
		}
		else if (method.ExpressionBody?.Expression is { } expression)
		{
			ReadNodes(expression.DescendantNodesAndSelf(), frame);
		}
	}

	void ReadNodes(IEnumerable<SyntaxNode> nodes, Frame frame)
	{
		foreach (var node in nodes)
		{
			_cancellationToken.ThrowIfCancellationRequested();

			if (node is InvocationExpressionSyntax invocation)
			{
				VisitInvocation(invocation, frame);
			}
		}
	}

	void VisitInvocation(InvocationExpressionSyntax invocation, Frame frame)
	{
		var name = GetInvokedName(invocation);

		if (name is null)
		{
			return;
		}

		var method = frame.SemanticModel.GetSymbolInfo(invocation, _cancellationToken).Symbol as IMethodSymbol;

		switch (name)
		{
			case EfTypes.Fluent.ApplyConfiguration:
				ApplyExplicitConfiguration(invocation, frame);
				return;

			case EfTypes.Fluent.ApplyConfigurationsFromAssembly:
				ApplyConfigurationsFromAssembly(invocation, frame);
				return;

			case EfTypes.Fluent.HasDefaultSchema:
				if (EvaluateString(invocation, 0, frame, out var schema))
				{
					DefaultSchema = schema;
				}

				return;

			default:
				break;
		}

		var entityType = ResolveConfiguredEntity(invocation, frame);

		if (entityType is not null)
		{
			var entity = GetOrAdd(entityType.ToDisplayString());

			switch (name)
			{
				case EfTypes.Fluent.ToTable:
					if (EvaluateString(invocation, 0, frame, out var tableName))
					{
						entity.TableName = tableName;
					}

					if (EvaluateString(invocation, 1, frame, out var schemaName))
					{
						entity.Schema = schemaName;
					}

					break;

				case EfTypes.Fluent.HasKey:
					foreach (var member in GetLambdaMembers(invocation))
					{
						entity.KeyProperties.Add(member);
					}

					break;

				case EfTypes.Fluent.Ignore:
					foreach (var member in GetLambdaMembers(invocation))
					{
						entity.IgnoredProperties.Add(member);
					}

					break;

				case EfTypes.Fluent.HasIndex:
					// IsUnique() is applied to the chain that owns this HasIndex call.
					if (IsFollowedBy(invocation, EfTypes.Fluent.IsUnique))
					{
						foreach (var member in GetLambdaMembers(invocation))
						{
							entity.UniqueProperties.Add(member);
						}
					}

					break;

				case EfTypes.Fluent.HasColumnName:
				case EfTypes.Fluent.HasColumnType:
				case EfTypes.Fluent.HasMaxLength:
				case EfTypes.Fluent.IsRequired:
				case EfTypes.Fluent.HasComment:
					ApplyPropertyConfiguration(entity, invocation, name, frame);
					break;

				default:
					break;
			}
		}

		if (method is not null)
		{
			TryTraverseHelper(invocation, method, frame);
		}
	}

	EntityConfiguration GetOrAdd(string key)
	{
		if (!Entities.TryGetValue(key, out var entity))
		{
			entity = new EntityConfiguration();
			Entities[key] = entity;
		}

		return entity;
	}

	void ApplyPropertyConfiguration(
		EntityConfiguration entity,
		InvocationExpressionSyntax invocation,
		string name,
		Frame frame
	)
	{
		var propertyName = ResolveConfiguredProperty(invocation, frame);

		if (propertyName is null)
		{
			// Entity<T>().HasComment("…") comments the table rather than a column.
			if (name == EfTypes.Fluent.HasComment && EvaluateString(invocation, 0, frame, out var tableComment))
			{
				entity.Comment = tableComment;
			}

			return;
		}

		var property = entity.GetOrAddProperty(propertyName);

		switch (name)
		{
			case EfTypes.Fluent.HasColumnName:
				if (EvaluateString(invocation, 0, frame, out var columnName))
				{
					property.ColumnName = columnName;
				}

				break;

			case EfTypes.Fluent.HasColumnType:
				if (EvaluateString(invocation, 0, frame, out var columnType))
				{
					property.ColumnType = columnType;
				}

				break;

			case EfTypes.Fluent.HasMaxLength:
				if (EvaluateInt(invocation, 0, frame, out var maxLength))
				{
					property.MaxLength = maxLength;
				}

				break;

			case EfTypes.Fluent.IsRequired:
				// IsRequired() defaults to true; IsRequired(false) makes the column optional.
				property.IsRequired = EvaluateBool(invocation, 0, frame, out var required) ? required : true;
				break;

			case EfTypes.Fluent.HasComment:
				if (EvaluateString(invocation, 0, frame, out var comment))
				{
					property.Comment = comment;
				}

				break;

			default:
				break;
		}
	}

	void TryTraverseHelper(InvocationExpressionSyntax invocation, IMethodSymbol method, Frame callerFrame)
	{
		if (!IsBuilderRelated(method, invocation, callerFrame))
		{
			return;
		}

		var definition = (method.ReducedFrom ?? method).OriginalDefinition;

		if (!TryFindMethodBody(definition, out var declaration))
		{
			if (!IsEfCoreMethod(method))
			{
				ReportUninterpretable(method.ToDisplayString(), invocation.GetLocation());
			}

			return;
		}

		if (_activeMethods.Contains(method))
		{
			ReportUninterpretable($"{method.ToDisplayString()} (recursive)", invocation.GetLocation());
			return;
		}

		if (callerFrame.Depth >= MaxDepth || _methodReads >= MaxMethodReads)
		{
			ReportUninterpretable(method.ToDisplayString(), invocation.GetLocation());
			return;
		}

		var semanticModel = GetSemanticModel(declaration.SyntaxTree, callerFrame);
		Dictionary<ITypeParameterSymbol, ITypeSymbol> typeArguments = new(SymbolEqualityComparer.Default);
		AddMethodTypeArguments(method, definition, callerFrame, typeArguments);
		AddContainingTypeArguments(method, callerFrame, typeArguments);

		var parameters = BuildParameterBindings(invocation, method, definition, callerFrame);
		Frame calleeFrame = new(semanticModel, typeArguments, parameters, callerFrame.Depth + 1);

		_activeMethods.Add(method);
		_methodReads++;

		try
		{
			ReadMethodBody(declaration, calleeFrame);
		}
		finally
		{
			_activeMethods.Remove(method);
		}
	}

	bool TryFindMethodBody(IMethodSymbol definition, out MethodDeclarationSyntax declaration)
	{
		foreach (var reference in definition.DeclaringSyntaxReferences)
		{
			if (
				reference.GetSyntax(_cancellationToken) is MethodDeclarationSyntax method
				&& (method.Body is not null || method.ExpressionBody is not null)
			)
			{
				declaration = method;
				return true;
			}
		}

		declaration = null!;
		return false;
	}

	void AddMethodTypeArguments(
		IMethodSymbol method,
		IMethodSymbol definition,
		Frame callerFrame,
		Dictionary<ITypeParameterSymbol, ITypeSymbol> map
	)
	{
		var count = Math.Min(definition.TypeParameters.Length, method.TypeArguments.Length);

		for (var index = 0; index < count; index++)
		{
			map[definition.TypeParameters[index]] = Substitute(method.TypeArguments[index], callerFrame);
		}
	}

	void AddContainingTypeArguments(
		IMethodSymbol method,
		Frame callerFrame,
		Dictionary<ITypeParameterSymbol, ITypeSymbol> map
	)
	{
		var containing = method.ContainingType;

		if (containing is not INamedTypeSymbol { IsGenericType: true } generic)
		{
			return;
		}

		var original = generic.OriginalDefinition;

		if (original.TypeParameters.Length != generic.TypeArguments.Length)
		{
			return;
		}

		for (var index = 0; index < original.TypeParameters.Length; index++)
		{
			map[original.TypeParameters[index]] = Substitute(generic.TypeArguments[index], callerFrame);
		}
	}

	static Dictionary<IParameterSymbol, BoundArgument> BuildParameterBindings(
		InvocationExpressionSyntax invocation,
		IMethodSymbol method,
		IMethodSymbol definition,
		Frame callerFrame
	)
	{
		Dictionary<IParameterSymbol, BoundArgument> bindings = [with(SymbolEqualityComparer.Default)];
		var parameters = definition.Parameters;
		var arguments = invocation.ArgumentList.Arguments;

		var firstArgument = 0;

		if (method.ReducedFrom is not null && parameters.Length > 0)
		{
			if (GetReceiverExpression(invocation) is { } receiver)
			{
				bindings[parameters[0]] = new BoundArgument(receiver, callerFrame);
			}

			firstArgument = 1;
		}

		for (var index = 0; index < arguments.Count; index++)
		{
			var argument = arguments[index];
			var parameterIndex = firstArgument + index;
			IParameterSymbol? parameter = null;

			if (argument.NameColon is { } named)
			{
				parameter = parameters.FirstOrDefault(p =>
					string.Equals(p.Name, named.Name.Identifier.ValueText, StringComparison.Ordinal)
				);
			}
			else if (parameterIndex < parameters.Length)
			{
				parameter = parameters[parameterIndex];
			}

			if (parameter is not null)
			{
				bindings[parameter] = new BoundArgument(argument.Expression, callerFrame);
			}
		}

		return bindings;
	}

	static bool IsEfCoreMethod(IMethodSymbol method) => IsInEfNamespace(method.OriginalDefinition);

	bool IsBuilderRelated(IMethodSymbol method, InvocationExpressionSyntax invocation, Frame callerFrame)
	{
		var definition = (method.ReducedFrom ?? method).OriginalDefinition;

		if (IsBuilderType(method.ContainingType))
		{
			return true;
		}

		foreach (var parameter in definition.Parameters)
		{
			if (IsBuilderType(parameter.Type))
			{
				return true;
			}
		}

		if (GetReceiverExpression(invocation) is { } receiver)
		{
			var type = callerFrame.SemanticModel.GetTypeInfo(receiver, _cancellationToken).Type;

			if (IsBuilderType(type))
			{
				return true;
			}
		}

		return false;
	}

	static bool IsBuilderType(ITypeSymbol? type)
	{
		if (type is not INamedTypeSymbol named)
		{
			return false;
		}

		var definition = named.OriginalDefinition;

		return IsInEfNamespace(definition) && BuilderTypeNames.Contains(definition.Name);
	}

	static bool IsInEfNamespace(ISymbol symbol)
	{
		var ns = symbol.ContainingNamespace?.ToDisplayString();

		return ns is not null
			&& (ns == EfTypes.EfNamespace || ns.StartsWith(EfTypes.EfNamespace + ".", StringComparison.Ordinal));
	}

	void ApplyExplicitConfiguration(InvocationExpressionSyntax invocation, Frame frame)
	{
		var argument = GetArgument(invocation, 0, "configuration");

		if (argument is null)
		{
			ReportUninterpretable(EfTypes.Fluent.ApplyConfiguration, invocation.GetLocation());
			return;
		}

		var configurationType = ResolveConfigurationType(
			argument,
			frame,
			new HashSet<ISymbol>(SymbolEqualityComparer.Default),
			0
		);

		if (configurationType is null)
		{
			ReportUninterpretable(EfTypes.Fluent.ApplyConfiguration, invocation.GetLocation());
			return;
		}

		ApplyConfigurationType(configurationType, invocation.GetLocation());
	}

	INamedTypeSymbol? ResolveConfigurationType(
		ExpressionSyntax expression,
		Frame frame,
		HashSet<ISymbol> visited,
		int depth
	)
	{
		if (depth > MaxDepth)
		{
			return null;
		}

		expression = UnwrapExpression(expression);

		var typeInfo = frame.SemanticModel.GetTypeInfo(expression, _cancellationToken);
		var typeSymbol = typeInfo.Type ?? typeInfo.ConvertedType;

		if (typeSymbol is null)
		{
			return null;
		}

		var type = Substitute(typeSymbol, frame);

		if (type is INamedTypeSymbol named && IsConcreteConfigurationType(named))
		{
			return named;
		}

		if (expression is InvocationExpressionSyntax)
		{
			return null;
		}

		var symbol = frame.SemanticModel.GetSymbolInfo(expression, _cancellationToken).Symbol;

		if (symbol is IParameterSymbol parameter && TryGetParameterBinding(parameter, frame, out var bound))
		{
			return ResolveConfigurationType(bound.Expression, bound.Frame, visited, depth + 1);
		}

		if (
			symbol is ILocalSymbol or IFieldSymbol or IPropertySymbol
			&& visited.Add(symbol)
			&& TryGetSymbolInitializer(symbol, out var initializer, out var semanticModel)
		)
		{
			var next = frame.WithModel(semanticModel);
			return ResolveConfigurationType(initializer, next, visited, depth + 1);
		}

		return null;
	}

	static bool IsConcreteConfigurationType(INamedTypeSymbol type) =>
		type.TypeKind == TypeKind.Class
		&& !type.IsAbstract
		&& !type.IsGenericType
		&& FindConfigurationInterface(type) is not null;

	void ApplyConfigurationsFromAssembly(InvocationExpressionSyntax invocation, Frame frame)
	{
		var argument = GetArgument(invocation, 0, "assembly");

		if (argument is null)
		{
			ReportUninterpretable(EfTypes.Fluent.ApplyConfigurationsFromAssembly, invocation.GetLocation());
			return;
		}

		var target = ResolveAssemblyTarget(argument, frame, 0);

		if (target != AssemblyTarget.CurrentCompilation)
		{
			var label =
				target == AssemblyTarget.ReferencedAssembly
					? $"{EfTypes.Fluent.ApplyConfigurationsFromAssembly} (referenced assembly)"
					: EfTypes.Fluent.ApplyConfigurationsFromAssembly;

			ReportUninterpretable(label, invocation.GetLocation());
			return;
		}

		var predicate = GetArgument(invocation, 1, "predicate");

		if (predicate is not null && !IsNullArgument(predicate, frame) && !IsAlwaysTruePredicate(predicate, frame))
		{
			ReportUninterpretable(
				$"{EfTypes.Fluent.ApplyConfigurationsFromAssembly} (predicate filter)",
				invocation.GetLocation()
			);
			return;
		}

		ApplyConfigurationsInCurrentAssembly(invocation.GetLocation());
	}

	void ApplyConfigurationsInCurrentAssembly(Location location)
	{
		if (_scannedCurrentAssembly)
		{
			return;
		}

		_scannedCurrentAssembly = true;

		List<INamedTypeSymbol> configurationTypes = [];

		foreach (var type in EnumerateTypes(_compilation.Assembly.GlobalNamespace))
		{
			_cancellationToken.ThrowIfCancellationRequested();

			if (IsConcreteConfigurationType(type))
			{
				configurationTypes.Add(type);
			}
		}

		configurationTypes.Sort(
			(left, right) => StringComparer.Ordinal.Compare(left.ToDisplayString(), right.ToDisplayString())
		);

		foreach (var configurationType in configurationTypes)
		{
			_cancellationToken.ThrowIfCancellationRequested();

			if (_appliedConfigurationTypes.Count >= MaxConfigurationTypes)
			{
				ReportUninterpretable("IEntityTypeConfiguration types", location);
				return;
			}

			ApplyConfigurationType(configurationType, location);
		}
	}

	static IEnumerable<INamedTypeSymbol> EnumerateTypes(INamespaceSymbol ns)
	{
		foreach (var type in ns.GetTypeMembers())
		{
			foreach (var nested in EnumerateNestedTypes(type))
			{
				yield return nested;
			}
		}

		foreach (var child in ns.GetNamespaceMembers())
		{
			foreach (var type in EnumerateTypes(child))
			{
				yield return type;
			}
		}
	}

	static IEnumerable<INamedTypeSymbol> EnumerateNestedTypes(INamedTypeSymbol type)
	{
		yield return type;

		foreach (var nested in type.GetTypeMembers())
		{
			foreach (var child in EnumerateNestedTypes(nested))
			{
				yield return child;
			}
		}
	}

	static INamedTypeSymbol? FindConfigurationInterface(INamedTypeSymbol type)
	{
		foreach (var candidate in type.AllInterfaces)
		{
			var definition = candidate.OriginalDefinition;

			if (definition.MetadataName == EfTypes.EntityTypeConfigurationMetadataName && IsInEfNamespace(definition))
			{
				return candidate;
			}
		}

		return null;
	}

	void ApplyConfigurationType(INamedTypeSymbol configurationType, Location location)
	{
		if (!_appliedConfigurationTypes.Add(configurationType))
		{
			return;
		}

		var configurationInterface = FindConfigurationInterface(configurationType);

		if (configurationInterface is null)
		{
			return;
		}

		var interfaceMethod = configurationInterface
			.GetMembers("Configure")
			.OfType<IMethodSymbol>()
			.FirstOrDefault(method => method.Parameters.Length == 1);

		if (interfaceMethod is null)
		{
			return;
		}

		if (configurationType.FindImplementationForInterfaceMember(interfaceMethod) is not IMethodSymbol implementation)
		{
			ReportUninterpretable(configurationType.ToDisplayString(), location);
			return;
		}

		var definition = implementation.OriginalDefinition;

		if (!TryFindMethodBody(definition, out var declaration))
		{
			ReportUninterpretable(configurationType.ToDisplayString(), location);
			return;
		}

		var semanticModel = GetSemanticModel(declaration.SyntaxTree, null);
		var typeArguments = BuildConfigurationTypeSubstitution(configurationType, implementation, definition);
		Frame frame = new(
			semanticModel,
			typeArguments,
			new Dictionary<IParameterSymbol, BoundArgument>(SymbolEqualityComparer.Default),
			0
		);

		if (_activeMethods.Contains(implementation))
		{
			ReportUninterpretable(configurationType.ToDisplayString(), location);
			return;
		}

		_activeMethods.Add(implementation);

		try
		{
			ReadMethodBody(declaration, frame);
		}
		finally
		{
			_activeMethods.Remove(implementation);
		}
	}

	Dictionary<ITypeParameterSymbol, ITypeSymbol> BuildConfigurationTypeSubstitution(
		INamedTypeSymbol configurationType,
		IMethodSymbol implementation,
		IMethodSymbol definition
	)
	{
		Dictionary<ITypeParameterSymbol, ITypeSymbol> map = [with(SymbolEqualityComparer.Default)];
		var targetContaining = definition.ContainingType;

		for (var current = configurationType; current is not null; current = current.BaseType)
		{
			if (!SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, targetContaining.OriginalDefinition))
			{
				continue;
			}

			var originalParameters = targetContaining.TypeParameters;
			var concreteArguments = current.TypeArguments;

			for (var index = 0; index < Math.Min(originalParameters.Length, concreteArguments.Length); index++)
			{
				map[originalParameters[index]] = Substitute(concreteArguments[index], EmptyTypeArguments, 0);
			}

			break;
		}

		var implementationContaining = implementation.ContainingType;

		if (implementationContaining is INamedTypeSymbol { IsGenericType: true } generic)
		{
			var originalParameters = generic.OriginalDefinition.TypeParameters;
			var concreteArguments = generic.TypeArguments;

			for (var index = 0; index < Math.Min(originalParameters.Length, concreteArguments.Length); index++)
			{
				var argument = concreteArguments[index];

				if (argument is not ITypeParameterSymbol)
				{
					map[originalParameters[index]] = argument;
				}
			}
		}

		var count = Math.Min(definition.TypeParameters.Length, implementation.TypeArguments.Length);

		for (var index = 0; index < count; index++)
		{
			map[definition.TypeParameters[index]] = implementation.TypeArguments[index];
		}

		return map;
	}

	/// <summary>Substitutes caller type parameters into a type, without using a model.</summary>
	ITypeSymbol Substitute(ITypeSymbol type, Frame frame) => Substitute(type, frame.TypeArguments, 0);

	ITypeSymbol Substitute(
		ITypeSymbol type,
		IReadOnlyDictionary<ITypeParameterSymbol, ITypeSymbol> typeArguments,
		int depth
	)
	{
		if (depth > MaxDepth)
		{
			return type;
		}

		if (type is ITypeParameterSymbol typeParameter)
		{
			return typeArguments.TryGetValue(typeParameter, out var mapped) ? mapped : type;
		}

		if (type is IArrayTypeSymbol array)
		{
			var element = Substitute(array.ElementType, typeArguments, depth + 1);

			return ReferenceEquals(element, array.ElementType)
				? array
				: _compilation.CreateArrayTypeSymbol(element, array.Rank);
		}

		if (type is not INamedTypeSymbol named || !named.IsGenericType || named.TypeArguments.Length == 0)
		{
			return type;
		}

		ITypeSymbol[]? arguments = null;

		for (var index = 0; index < named.TypeArguments.Length; index++)
		{
			var original = named.TypeArguments[index];
			var substituted = Substitute(original, typeArguments, depth + 1);

			if (!ReferenceEquals(substituted, original))
			{
				arguments ??= [.. named.TypeArguments];
				arguments[index] = substituted;
			}
		}

		if (arguments is null)
		{
			return named;
		}

		try
		{
			return named.OriginalDefinition.Construct(arguments);
		}
		catch (ArgumentException)
		{
			return named;
		}
	}

	AssemblyTarget ResolveAssemblyTarget(ExpressionSyntax expression, Frame frame, int depth)
	{
		if (depth > MaxDepth)
		{
			return AssemblyTarget.Unknown;
		}

		expression = UnwrapExpression(expression);

		if (expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.NullKeyword))
		{
			return AssemblyTarget.Unknown;
		}

		if (expression is InvocationExpressionSyntax invocation)
		{
			var method = frame.SemanticModel.GetSymbolInfo(invocation, _cancellationToken).Symbol as IMethodSymbol;

			if (
				method is not null
				&& method.Name == "GetExecutingAssembly"
				&& method.ContainingType?.ToDisplayString() == "System.Reflection.Assembly"
			)
			{
				return AssemblyTarget.CurrentCompilation;
			}
		}

		if (expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "Assembly")
		{
			var typeOf = member.Expression.DescendantNodesAndSelf().OfType<TypeOfExpressionSyntax>().FirstOrDefault();

			if (typeOf is not null)
			{
				var type = frame.SemanticModel.GetTypeInfo(typeOf.Type, _cancellationToken).Type;

				if (type is not null)
				{
					return SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, _compilation.Assembly)
						? AssemblyTarget.CurrentCompilation
						: AssemblyTarget.ReferencedAssembly;
				}
			}
		}

		var symbol = frame.SemanticModel.GetSymbolInfo(expression, _cancellationToken).Symbol;

		if (symbol is IParameterSymbol parameter && TryGetParameterBinding(parameter, frame, out var bound))
		{
			return ResolveAssemblyTarget(bound.Expression, bound.Frame, depth + 1);
		}

		if (
			symbol is ILocalSymbol or IFieldSymbol or IPropertySymbol
			&& TryGetSymbolInitializer(symbol, out var initializer, out var semanticModel)
		)
		{
			var next = frame.WithModel(semanticModel);
			return ResolveAssemblyTarget(initializer, next, depth + 1);
		}

		return AssemblyTarget.Unknown;
	}

	bool IsNullArgument(ExpressionSyntax expression, Frame frame)
	{
		expression = UnwrapExpression(expression);

		if (expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.NullKeyword))
		{
			return true;
		}

		if (
			expression is DefaultExpressionSyntax
			|| (
				expression is LiteralExpressionSyntax defaultLiteral
				&& defaultLiteral.IsKind(SyntaxKind.DefaultLiteralExpression)
			)
		)
		{
			return true;
		}

		if (expression is IdentifierNameSyntax or MemberAccessExpressionSyntax)
		{
			var constant = frame.SemanticModel.GetConstantValue(expression, _cancellationToken);

			return constant.HasValue && constant.Value is null;
		}

		return false;
	}

	bool IsAlwaysTruePredicate(ExpressionSyntax expression, Frame frame)
	{
		expression = UnwrapExpression(expression);

		if (expression is ParenthesizedExpressionSyntax parenthesized)
		{
			return IsAlwaysTruePredicate(parenthesized.Expression, frame);
		}

		if (expression is not LambdaExpressionSyntax lambda)
		{
			return false;
		}

		var body = lambda.Body switch
		{
			ExpressionSyntax bodyExpression => bodyExpression,
			_ => null,
		};

		if (body is null)
		{
			return false;
		}

		var constant = frame.SemanticModel.GetConstantValue(body, _cancellationToken);

		return constant.HasValue && constant.Value is true;
	}

	string? ResolveConfiguredProperty(InvocationExpressionSyntax invocation, Frame frame)
	{
		if (GetReceiverExpression(invocation) is not { } receiver)
		{
			return null;
		}

		return FindPropertyInExpression(receiver, frame, new HashSet<ISymbol>(SymbolEqualityComparer.Default), 0);
	}

	string? FindPropertyInExpression(ExpressionSyntax expression, Frame frame, HashSet<ISymbol> visited, int depth)
	{
		if (depth > MaxDepth)
		{
			return null;
		}

		expression = UnwrapExpression(expression);

		if (expression is InvocationExpressionSyntax invocation)
		{
			if (GetInvokedName(invocation) == EfTypes.Fluent.Property)
			{
				var members = GetLambdaMembers(invocation);

				if (members.Count > 0)
				{
					return members[0];
				}

				return EvaluateString(invocation, 0, frame, out var name) ? name : null;
			}

			if (invocation.Expression is MemberAccessExpressionSyntax member)
			{
				return FindPropertyInExpression(member.Expression, frame, visited, depth + 1);
			}

			return null;
		}

		var symbol = frame.SemanticModel.GetSymbolInfo(expression, _cancellationToken).Symbol;

		if (symbol is IParameterSymbol parameter && TryGetParameterBinding(parameter, frame, out var bound))
		{
			return FindPropertyInExpression(bound.Expression, bound.Frame, visited, depth + 1);
		}

		if (
			symbol is ILocalSymbol or IFieldSymbol or IPropertySymbol
			&& visited.Add(symbol)
			&& TryGetSymbolInitializer(symbol, out var initializer, out var semanticModel)
		)
		{
			var next = frame.WithModel(semanticModel);
			return FindPropertyInExpression(initializer, next, visited, depth + 1);
		}

		return null;
	}

	INamedTypeSymbol? ResolveConfiguredEntity(InvocationExpressionSyntax invocation, Frame frame)
	{
		foreach (var ancestor in WalkReceivers(invocation))
		{
			if (GetInvokedName(ancestor) != EfTypes.Fluent.Entity)
			{
				continue;
			}

			if (ResolveEntityFromEntityCall(ancestor, frame) is { } entity)
			{
				return entity;
			}
		}

		if (GetReceiverExpression(invocation) is not { } receiver)
		{
			return null;
		}

		return ResolveEntityFromExpression(receiver, frame, new HashSet<ISymbol>(SymbolEqualityComparer.Default), 0);
	}

	INamedTypeSymbol? ResolveEntityFromEntityCall(InvocationExpressionSyntax invocation, Frame frame)
	{
		var method = frame.SemanticModel.GetSymbolInfo(invocation, _cancellationToken).Symbol as IMethodSymbol;

		if (method is not null && method.TypeArguments.Length == 1)
		{
			var substituted = Substitute(method.TypeArguments[0], frame);

			if (substituted is INamedTypeSymbol named)
			{
				return named;
			}
		}

		if (
			invocation.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax generic }
			&& generic.TypeArgumentList.Arguments.Count == 1
		)
		{
			var type = frame.SemanticModel.GetTypeInfo(generic.TypeArgumentList.Arguments[0], _cancellationToken).Type;

			return type is null ? null : Substitute(type, frame) as INamedTypeSymbol;
		}

		return null;
	}

	INamedTypeSymbol? ResolveEntityFromExpression(
		ExpressionSyntax expression,
		Frame frame,
		HashSet<ISymbol> visited,
		int depth
	)
	{
		if (depth > MaxDepth)
		{
			return null;
		}

		expression = UnwrapExpression(expression);

		var typeInfo = frame.SemanticModel.GetTypeInfo(expression, _cancellationToken);
		var typeSymbol = typeInfo.Type ?? typeInfo.ConvertedType;

		if (typeSymbol is null)
		{
			return null;
		}

		var type = Substitute(typeSymbol, frame);

		if (EntityFromBuilderType(type) is { } entity)
		{
			return entity;
		}

		if (expression is InvocationExpressionSyntax invocation)
		{
			var name = GetInvokedName(invocation);

			if (name == EfTypes.Fluent.Entity)
			{
				return ResolveEntityFromEntityCall(invocation, frame);
			}

			if (name == EfTypes.Fluent.Property && GetReceiverExpression(invocation) is { } receiver)
			{
				return ResolveEntityFromExpression(receiver, frame, visited, depth + 1);
			}
		}

		var symbol = frame.SemanticModel.GetSymbolInfo(expression, _cancellationToken).Symbol;

		if (symbol is IParameterSymbol parameter && TryGetParameterBinding(parameter, frame, out var bound))
		{
			return ResolveEntityFromExpression(bound.Expression, bound.Frame, visited, depth + 1);
		}

		if (
			symbol is ILocalSymbol or IFieldSymbol or IPropertySymbol
			&& visited.Add(symbol)
			&& TryGetSymbolInitializer(symbol, out var initializer, out var semanticModel)
		)
		{
			var next = frame.WithModel(semanticModel);
			return ResolveEntityFromExpression(initializer, next, visited, depth + 1);
		}

		return null;
	}

	static INamedTypeSymbol? EntityFromBuilderType(ITypeSymbol? type)
	{
		if (
			type is INamedTypeSymbol { IsGenericType: true } generic
			&& generic.OriginalDefinition.Name == EfTypes.EntityTypeBuilder
			&& IsInEfNamespace(generic.OriginalDefinition)
			&& generic.TypeArguments.Length == 1
			&& generic.TypeArguments[0] is INamedTypeSymbol entity
		)
		{
			return entity;
		}

		return null;
	}

	bool TryGetParameterBinding(IParameterSymbol parameter, Frame frame, out BoundArgument bound) =>
		frame.Arguments.TryGetValue(parameter, out bound);

	bool TryGetSymbolInitializer(ISymbol symbol, out ExpressionSyntax initializer, out SemanticModel semanticModel)
	{
		foreach (var reference in symbol.DeclaringSyntaxReferences)
		{
			var syntax = reference.GetSyntax(_cancellationToken);
			ExpressionSyntax? expression = null;

			switch (syntax)
			{
				case VariableDeclaratorSyntax { Initializer.Value: { } value }:
					expression = value;
					break;

				case PropertyDeclarationSyntax property:
					expression = property.Initializer?.Value ?? property.ExpressionBody?.Expression;

					if (expression is null && property.AccessorList is { } accessors)
					{
						var getter = accessors.Accessors.FirstOrDefault(accessor =>
							accessor.IsKind(SyntaxKind.GetAccessorDeclaration)
						);
						expression = getter?.ExpressionBody?.Expression;
					}

					break;

				default:
					break;
			}

			if (expression is not null)
			{
				initializer = expression;
				semanticModel = _compilation.GetSemanticModel(expression.SyntaxTree);
				return true;
			}

			if (
				syntax.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault() is { } method
				&& TryFindAssignedValue(symbol, method, out initializer)
			)
			{
				semanticModel = _compilation.GetSemanticModel(initializer.SyntaxTree);
				return true;
			}
		}

		initializer = null!;
		semanticModel = null!;
		return false;
	}

	bool TryFindAssignedValue(ISymbol symbol, MethodDeclarationSyntax method, out ExpressionSyntax value)
	{
		var model = _compilation.GetSemanticModel(method.SyntaxTree);
		AssignmentExpressionSyntax? latest = null;

		foreach (var assignment in method.DescendantNodes().OfType<AssignmentExpressionSyntax>())
		{
			_cancellationToken.ThrowIfCancellationRequested();

			if (
				SymbolEqualityComparer.Default.Equals(
					model.GetSymbolInfo(assignment.Left, _cancellationToken).Symbol,
					symbol
				)
			)
			{
				latest = assignment;
			}
		}

		if (latest is not null)
		{
			value = latest.Right;
			return true;
		}

		value = null!;
		return false;
	}

	SemanticModel GetSemanticModel(SyntaxTree tree, Frame? current) =>
		current is not null && current.SemanticModel.SyntaxTree == tree
			? current.SemanticModel
			: _compilation.GetSemanticModel(tree);

	bool EvaluateString(InvocationExpressionSyntax invocation, int index, Frame frame, out string value)
	{
		var expression = GetArgument(invocation, index, null);

		if (
			expression is not null
			&& TryEvaluateConstant(expression, frame, 0, out var constant)
			&& constant is string text
		)
		{
			value = text;
			return true;
		}

		value = string.Empty;
		return false;
	}

	bool EvaluateInt(InvocationExpressionSyntax invocation, int index, Frame frame, out int value)
	{
		var expression = GetArgument(invocation, index, null);

		if (
			expression is not null
			&& TryEvaluateConstant(expression, frame, 0, out var constant)
			&& constant is int number
		)
		{
			value = number;
			return true;
		}

		value = 0;
		return false;
	}

	bool EvaluateBool(InvocationExpressionSyntax invocation, int index, Frame frame, out bool value)
	{
		var expression = GetArgument(invocation, index, null);

		if (
			expression is not null
			&& TryEvaluateConstant(expression, frame, 0, out var constant)
			&& constant is bool flag
		)
		{
			value = flag;
			return true;
		}

		value = false;
		return false;
	}

	bool TryEvaluateConstant(ExpressionSyntax expression, Frame frame, int depth, out object? value)
	{
		value = null;

		if (depth > MaxDepth)
		{
			return false;
		}

		expression = UnwrapExpression(expression);
		var constant = frame.SemanticModel.GetConstantValue(expression, _cancellationToken);

		if (constant.HasValue)
		{
			value = constant.Value;
			return true;
		}

		if (expression is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.AddExpression))
		{
			if (
				TryEvaluateConstant(binary.Left, frame, depth + 1, out var left)
				&& TryEvaluateConstant(binary.Right, frame, depth + 1, out var right)
			)
			{
				if (left is string leftText && right is string rightText)
				{
					value = leftText + rightText;
					return true;
				}

				if (left is int leftNumber && right is int rightNumber)
				{
					value = leftNumber + rightNumber;
					return true;
				}
			}
		}

		if (expression is ConditionalExpressionSyntax conditional)
		{
			if (
				TryEvaluateConstant(conditional.Condition, frame, depth + 1, out var condition)
				&& condition is bool test
			)
			{
				return TryEvaluateConstant(
					test ? conditional.WhenTrue : conditional.WhenFalse,
					frame,
					depth + 1,
					out value
				);
			}
		}

		var symbol = frame.SemanticModel.GetSymbolInfo(expression, _cancellationToken).Symbol;

		if (symbol is IParameterSymbol parameter && TryGetParameterBinding(parameter, frame, out var bound))
		{
			return TryEvaluateConstant(bound.Expression, bound.Frame, depth + 1, out value);
		}

		if (
			symbol is ILocalSymbol or IFieldSymbol or IPropertySymbol
			&& TryGetSymbolInitializer(symbol, out var initializer, out var semanticModel)
		)
		{
			var next = frame.WithModel(semanticModel);
			return TryEvaluateConstant(initializer, next, depth + 1, out value);
		}

		return false;
	}

	void ReportUninterpretable(string description, Location? location)
	{
		var key = location is null
			? description
			: $"{description}|{location.SourceTree?.FilePath}|{location.SourceSpan.Start}|{location.SourceSpan.Length}";

		if (_reportedUninterpretable.Add(key))
		{
			Uninterpretable.Add((description, location));
		}
	}

	static ExpressionSyntax? GetArgument(InvocationExpressionSyntax invocation, int index, string? parameterName)
	{
		var arguments = invocation.ArgumentList.Arguments;

		if (parameterName is not null)
		{
			var named = arguments.FirstOrDefault(argument =>
				string.Equals(argument.NameColon?.Name.Identifier.ValueText, parameterName, StringComparison.Ordinal)
			);

			if (named is not null)
			{
				return named.Expression;
			}
		}

		if (index < arguments.Count && arguments[index].NameColon is null)
		{
			return arguments[index].Expression;
		}

		return null;
	}

	static ExpressionSyntax? GetReceiverExpression(InvocationExpressionSyntax invocation) =>
		invocation.Expression switch
		{
			MemberAccessExpressionSyntax member => member.Expression,
			_ => null,
		};

	static ExpressionSyntax UnwrapExpression(ExpressionSyntax expression)
	{
		while (true)
		{
			switch (expression)
			{
				case ParenthesizedExpressionSyntax parenthesized:
					expression = parenthesized.Expression;
					continue;

				case PostfixUnaryExpressionSyntax postfix
					when postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression):
					expression = postfix.Operand;
					continue;

				case CastExpressionSyntax cast:
					expression = cast.Expression;
					continue;

				default:
					return expression;
			}
		}
	}

	/// <summary>Yields the invocation itself and every invocation to its left in the chain.</summary>
	static IEnumerable<InvocationExpressionSyntax> WalkReceivers(InvocationExpressionSyntax invocation)
	{
		var current = (ExpressionSyntax?)invocation;

		while (current is not null)
		{
			if (current is InvocationExpressionSyntax inner)
			{
				yield return inner;
				current = (inner.Expression as MemberAccessExpressionSyntax)?.Expression;

				continue;
			}

			current = (current as MemberAccessExpressionSyntax)?.Expression;
		}
	}

	/// <summary>Determines whether the chain containing this invocation later calls <paramref name="name"/>.</summary>
	static bool IsFollowedBy(InvocationExpressionSyntax invocation, string name)
	{
		var current = invocation.Parent;

		while (current is MemberAccessExpressionSyntax or InvocationExpressionSyntax)
		{
			if (current is InvocationExpressionSyntax outer && GetInvokedName(outer) == name)
			{
				return true;
			}

			current = current.Parent;
		}

		return false;
	}

	static string? GetInvokedName(InvocationExpressionSyntax invocation) =>
		invocation.Expression switch
		{
			MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
			_ => null,
		};

	/// <summary>Extracts <c>e =&gt; e.A</c> and <c>e =&gt; new { e.A, e.B }</c> member names.</summary>
	static List<string> GetLambdaMembers(InvocationExpressionSyntax invocation)
	{
		List<string> members = [];

		if (invocation.ArgumentList.Arguments.Count == 0)
		{
			return members;
		}

		var body = (invocation.ArgumentList.Arguments[0].Expression as LambdaExpressionSyntax)?.Body;

		switch (body)
		{
			case MemberAccessExpressionSyntax single:
				members.Add(single.Name.Identifier.ValueText);
				break;

			case AnonymousObjectCreationExpressionSyntax anonymous:
				foreach (var initialiser in anonymous.Initializers)
				{
					if (initialiser.Expression is MemberAccessExpressionSyntax member)
					{
						members.Add(member.Name.Identifier.ValueText);
					}
				}

				break;

			default:
				break;
		}

		return members;
	}

	enum AssemblyTarget
	{
		Unknown,
		CurrentCompilation,
		ReferencedAssembly,
	}

	sealed record BoundArgument(ExpressionSyntax Expression, Frame Frame);

	sealed class Frame
	{
		public Frame(
			SemanticModel semanticModel,
			Dictionary<ITypeParameterSymbol, ITypeSymbol> typeArguments,
			Dictionary<IParameterSymbol, BoundArgument> arguments,
			int depth
		)
		{
			SemanticModel = semanticModel;
			TypeArguments = typeArguments;
			Arguments = arguments;
			Depth = depth;
		}

		public SemanticModel SemanticModel { get; }

		public Dictionary<ITypeParameterSymbol, ITypeSymbol> TypeArguments { get; }

		public Dictionary<IParameterSymbol, BoundArgument> Arguments { get; }

		public int Depth { get; }

		public static Frame Empty(SemanticModel semanticModel) =>
			new(
				semanticModel,
				new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default),
				new Dictionary<IParameterSymbol, BoundArgument>(SymbolEqualityComparer.Default),
				0
			);

		public Frame WithModel(SemanticModel semanticModel) => new(semanticModel, TypeArguments, Arguments, Depth);
	}
}

/// <summary>Interpreted fluent configuration for a single entity type.</summary>
sealed class EntityConfiguration
{
	public string? TableName { get; set; }

	public string? Schema { get; set; }

	/// <summary>The table comment from <c>Entity&lt;T&gt;().HasComment(…)</c>.</summary>
	public string? Comment { get; set; }

	public HashSet<string> KeyProperties { get; } = [with(StringComparer.Ordinal)];

	public HashSet<string> IgnoredProperties { get; } = [with(StringComparer.Ordinal)];

	public HashSet<string> UniqueProperties { get; } = [with(StringComparer.Ordinal)];

	public Dictionary<string, PropertyConfiguration> Properties { get; } = [with(StringComparer.Ordinal)];

	/// <summary>Gets, creating if needed, the configuration bag for a property.</summary>
	public PropertyConfiguration GetOrAddProperty(string name)
	{
		if (!Properties.TryGetValue(name, out var property))
		{
			property = new PropertyConfiguration();
			Properties[name] = property;
		}

		return property;
	}
}

/// <summary>Interpreted fluent configuration for a single property.</summary>
sealed class PropertyConfiguration
{
	public string? ColumnName { get; set; }

	public string? ColumnType { get; set; }

	public int? MaxLength { get; set; }

	public bool? IsRequired { get; set; }

	public string? Comment { get; set; }
}
