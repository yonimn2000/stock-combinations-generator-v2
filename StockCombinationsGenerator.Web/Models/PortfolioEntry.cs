namespace StockCombinationsGenerator.Web.Models;

/// <summary>
/// One editable row in the trade setup table.
/// </summary>
public sealed class PortfolioEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Symbol { get; set; } = string.Empty;

    public decimal? Weight { get; set; }

    public decimal? Price { get; set; }
}
