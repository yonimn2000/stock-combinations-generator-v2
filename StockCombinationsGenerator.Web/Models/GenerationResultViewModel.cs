namespace StockCombinationsGenerator.Web.Models;

public sealed class GenerationResultViewModel
{
    public DateTimeOffset UpdatedAt { get; set; }

    public decimal Cash { get; set; }

    public ulong NumberOfPossibleCombinations { get; set; }

    public IReadOnlyList<QuoteViewModel> Quotes { get; set; } = Array.Empty<QuoteViewModel>();

    public IReadOnlyList<string> StockSymbols { get; set; } = Array.Empty<string>();

    public IReadOnlyList<CombinationViewModel> Combinations { get; set; } = Array.Empty<CombinationViewModel>();

    public decimal BestCombinationCost => Combinations.FirstOrDefault()?.TotalCost ?? 0;

    public decimal BestLeftoverCash => Combinations.FirstOrDefault()?.LeftoverCash ?? Cash;
}

public sealed class QuoteViewModel
{
    public string Symbol { get; set; } = string.Empty;

    public decimal Price { get; set; }

    public uint? Weight { get; set; }
}

public sealed class CombinationViewModel
{
    public IReadOnlyList<HoldingViewModel> Holdings { get; set; } = Array.Empty<HoldingViewModel>();

    public decimal TotalCost { get; set; }

    public decimal LeftoverCash { get; set; }
}

public sealed class HoldingViewModel
{
    public string Symbol { get; set; } = string.Empty;

    public uint Quantity { get; set; }

    public decimal Cost { get; set; }

    public decimal AllocationPercent { get; set; }
}
