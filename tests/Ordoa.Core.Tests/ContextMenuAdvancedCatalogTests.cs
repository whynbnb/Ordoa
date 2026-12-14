using Ordoa.Core.Services;

namespace Ordoa.Core.Tests;

public sealed class ContextMenuAdvancedCatalogTests
{
    [Fact]
    public void NormalizeKeepsKnownPromotedItemsInOrder()
    {
        var items = ContextMenuAdvancedCatalog.Normalize(
            ["tools", "unknown", "pasteLink", "tools", ""]);

        Assert.Equal(["tools", "pasteLink"], items);
    }

    [Fact]
    public void KeysAreUniqueAndRoundTripThroughNormalize()
    {
        Assert.Equal(
            ContextMenuAdvancedCatalog.Keys,
            ContextMenuAdvancedCatalog.Normalize(ContextMenuAdvancedCatalog.Keys));
    }
}
