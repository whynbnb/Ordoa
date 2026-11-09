using Ordoa.Core.Services;

namespace Ordoa.Core.Tests;

public sealed class SidebarSectionCatalogTests
{
    [Fact]
    public void NormalizeOrderKeepsRequestedOrderAndAppendsMissingSections()
    {
        var order = SidebarSectionCatalog.NormalizeOrder(
            ["system", "unknown", "places", "system"]);

        Assert.Equal(SidebarSectionCatalog.Keys.Count, order.Count);
        Assert.Equal("system", order[0]);
        Assert.Equal("places", order[1]);
        Assert.Contains("bookmarks", order);
        Assert.Contains("volumes", order);
        Assert.Contains("network", order);
        Assert.Contains("recent", order);
    }

    [Fact]
    public void NormalizeOrderFillsDefaultsWhenEmpty()
    {
        Assert.Equal(SidebarSectionCatalog.DefaultOrder,
            SidebarSectionCatalog.NormalizeOrder([]));
    }
}
