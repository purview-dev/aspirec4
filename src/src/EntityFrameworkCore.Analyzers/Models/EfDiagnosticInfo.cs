using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Aspire.Hosting.AspireC4.EntityFrameworkCore.Analyzers.Models;

/// <summary>
/// A value-equatable stand-in for a <see cref="Diagnostic"/>, so diagnostics can travel through the
/// incremental pipeline without defeating its caching.
/// </summary>
sealed record EfDiagnosticInfo(
	string Id,
	string Argument,
	string? FilePath,
	int Start,
	int Length,
	int StartLine,
	int StartCharacter,
	int EndLine,
	int EndCharacter
) : IEquatable<EfDiagnosticInfo>
{
	/// <summary>Captures a descriptor and location as an equatable record.</summary>
	public static EfDiagnosticInfo Create(DiagnosticDescriptor descriptor, string argument, Location? location)
	{
		var span = default(TextSpan);
		var lineSpan = default(FileLinePositionSpan);
		string? filePath = null;

		if (location is not null && location.Kind != LocationKind.None)
		{
			span = location.SourceSpan;
			filePath = location.SourceTree?.FilePath ?? location.GetLineSpan().Path;

			if (location.IsInSource || location.Kind == LocationKind.ExternalFile)
			{
				lineSpan = location.GetLineSpan();
			}
		}

		return new EfDiagnosticInfo(
			descriptor.Id,
			argument,
			filePath,
			span.Start,
			span.Length,
			lineSpan.StartLinePosition.Line,
			lineSpan.StartLinePosition.Character,
			lineSpan.EndLinePosition.Line,
			lineSpan.EndLinePosition.Character
		);
	}

	/// <summary>Rehydrates a real <see cref="Diagnostic"/> for reporting.</summary>
	public Diagnostic ToDiagnostic(DiagnosticDescriptor descriptor)
	{
		if (string.IsNullOrEmpty(FilePath))
		{
			return Diagnostic.Create(descriptor, Location.None, Argument);
		}

		TextSpan span = new(Start, Length);
		LinePositionSpan lineSpan = new(
			new LinePosition(StartLine, StartCharacter),
			new LinePosition(EndLine, EndCharacter)
		);

		return Diagnostic.Create(descriptor, Location.Create(FilePath!, span, lineSpan), Argument);
	}
}
