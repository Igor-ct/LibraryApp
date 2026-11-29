using Core.Domain;
using Xunit;

namespace Core.Tests;

public sealed class ArchitectureTests
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "Microsoft.EntityFrameworkCore",
        "Microsoft.AspNetCore",
        "Scalar.AspNetCore",
        "Infrastructure"
    ];

    [Fact]
    public void Core_DoesNotReference_InfrastructureOrWebAssemblies()
    {
        var referenced = typeof(BookCopy).Assembly
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        var violations = referenced
            .Where(name => ForbiddenPrefixes.Any(prefix =>
                name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        Assert.Empty(violations);
    }
}
