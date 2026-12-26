using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Aspire.Hosting.AspireC4.EntityFrameworkCore.Analyzers;

/// <summary>Compiles small metadata-only helper libraries for analyzer tests.</summary>
static class TestMetadata
{
	public static MetadataReference CompileLibrary(
		string assemblyName,
		string source,
		CancellationToken cancellationToken
	)
	{
		var compilation = CSharpCompilation.Create(
			assemblyName,
			[CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken)],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
		);
		using MemoryStream stream = new();
		var emit = compilation.Emit(stream, cancellationToken: cancellationToken);

		if (!emit.Success)
		{
			throw new InvalidOperationException(
				"Test metadata compilation failed: "
					+ string.Join("; ", emit.Diagnostics.Select(diagnostic => diagnostic.ToString()))
			);
		}

		return MetadataReference.CreateFromImage(stream.ToArray());
	}
}
