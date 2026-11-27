using Deskbar.Core;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class WidgetCatalogTests
{
    [Fact]
    public void EnabledWidgetsFollowSavedOrderAndSkipUnavailableIds()
    {
        var widgets = WidgetCatalog.GetEnabledInOrder(["media", "missing", "clock", "cpu"]);

        Assert.Equal(["media", "clock", "cpu"], widgets.Select(widget => widget.Id));
    }

    [Fact]
    public void NoEnabledWidgetsProducesNoTiles()
    {
        Assert.Empty(WidgetCatalog.GetEnabledInOrder([]));
    }
}
