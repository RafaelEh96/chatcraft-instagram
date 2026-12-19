using System.Reflection;
using ChatCraft.Application.Panel;
using ChatCraft.Workers;
using ChatCraft.Service;
using Xunit;

namespace ChatCraft.Domain.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void WebUsesOnlyContracts()
    {
        var dependencies = References(typeof(ChatCraft.Web.WebProgram).Assembly);
        Assert.Equal(["ChatCraft.Contracts"], dependencies.Where(name => name.StartsWith("ChatCraft.", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(typeof(WorkerProgram))]
    [InlineData(typeof(ChatCraft.Application.ApiProgram))]
    public void BackendHostsDoNotDependOnEachOtherOrTheFront(Type marker)
    {
        Assert.DoesNotContain(References(marker.Assembly),
            name => name is "ChatCraft.Web" or "ChatCraft.Application" or "ChatCraft.Workers");
    }

    [Theory]
    [InlineData(typeof(WorkerProgram))]
    [InlineData(typeof(ChatCraft.Web.WebProgram))]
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
