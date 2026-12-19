using System.Reflection;
using ChatCraft.Application.Panel;
using ChatCraft.Service;
using Xunit;

namespace ChatCraft.Domain.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void WebUsesOnlyTheApplicationApi()
    {
        var dependencies = References(typeof(Program).Assembly);
        Assert.Equal(["ChatCraft.Application"], dependencies.Where(name => name.StartsWith("ChatCraft.", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(typeof(Program))]
    [InlineData(typeof(AutomationPanelBff))]
    [InlineData(typeof(DeliveryService))]
    public void PersistenceLibrariesStayOutsidePresentationAndBusinessLogic(Type marker)
    {
        var dependencies = References(marker.Assembly);
        Assert.DoesNotContain(dependencies, name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
            || name.StartsWith("Npgsql", StringComparison.Ordinal) || name == "System.Data.Common");
    }

    private static IEnumerable<string> References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(reference => reference.Name!);
}
