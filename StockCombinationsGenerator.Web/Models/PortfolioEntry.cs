namespace StockCombinationsGenerator.Web.Models;

public sealed class PortfolioEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Symbol { get; set; } = string.Empty;

    public int? Weight { get; set; }
}
