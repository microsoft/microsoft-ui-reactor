using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// <c>Grid(columns, rows, ...)</c> builds a new definition on every render. A re-render with the same
/// tracks keeps the Grid's row and column definitions (the same native objects, not cleared and re-added);
/// a changed track rebuilds them.
/// </summary>
internal sealed class GridDefinitionRebuildFixture(Harness h) : SelfTestFixtureBase(h)
{
    public override async Task RunAsync()
    {
        var host = H.CreateHost();
        host.Mount(ctx =>
        {
            var (text, setText) = ctx.UseState(0);
            var (wide, setWide) = ctx.UseState(false);
            return VStack(
                Button("gd-text+", () => setText(text + 1)),
                Button("gd-wide+", () => setWide(true)),
                Grid(
                    new[] { GridSize.Px(wide ? 90 : 60), GridSize.Px(60) },
                    new[] { GridSize.Px(20) },
                    TextBlock($"gd-cell:{text}").Grid(row: 0, column: 0)));
        });
        await Harness.Render();

        Grid? Panel() => H.FindText("gd-cell:0") is { } t0
            ? Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(t0) as Grid
            : H.FindText("gd-cell:1") is { } t1 ? Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(t1) as Grid : null;

        var grid = Panel();
        H.Check("GridDefinition_Mounted", grid is { ColumnDefinitions.Count: 2, RowDefinitions.Count: 1 });
        if (grid is null) return;
        var firstColumn = grid.ColumnDefinitions[0];
        var firstRow = grid.RowDefinitions[0];

        H.ClickButton("gd-text+");
        await Harness.Render();
        H.Check("GridDefinition_ChildUpdated", H.FindText("gd-cell:1") is not null);
        H.Check("GridDefinition_EqualTracksKeepDefinitions",
            ReferenceEquals(grid.ColumnDefinitions[0], firstColumn) && ReferenceEquals(grid.RowDefinitions[0], firstRow),
            $"columns={grid.ColumnDefinitions.Count} rows={grid.RowDefinitions.Count}");

        H.ClickButton("gd-wide+");
        await Harness.Render();
        H.Check("GridDefinition_ChangedTrackRebuilds",
            grid.ColumnDefinitions.Count == 2 && global::System.Math.Abs(grid.ColumnDefinitions[0].Width.Value - 90d) < 0.001,
            $"width={grid.ColumnDefinitions[0].Width.Value}");
    }
}
