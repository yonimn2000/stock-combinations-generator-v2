namespace StockCombinationsGenerator.Web.Models;

public sealed class GenerationResultViewModel
{
    public DateTimeOffset UpdatedAt { get; set; }

    public decimal Cash { get; set; }

    public ulong NumberOfPossibleCombinations { get; set; }

    public ulong ProcessedCombinations { get; set; }

    public int DesiredResultCount { get; set; }

    public bool SearchCompleted { get; set; }

    public bool UsesPortfolioWeights { get; set; }

    public decimal? Threshold { get; set; }

    public string PriceSourceLabel { get; set; } = string.Empty;

    public bool PricesFromCache { get; set; }

    public IReadOnlyList<QuoteViewModel> Quotes { get; set; } = Array.Empty<QuoteViewModel>();

    public IReadOnlyList<string> StockSymbols { get; set; } = Array.Empty<string>();

    public IReadOnlyList<CombinationViewModel> Combinations { get; set; } = Array.Empty<CombinationViewModel>();

    public decimal BestCombinationCost => Combinations.FirstOrDefault()?.TotalCost ?? 0m;

    public decimal BestLeftoverCash => Combinations.FirstOrDefault()?.LeftoverCash ?? Cash;

    public decimal? BestWeightDeviation => Combinations.FirstOrDefault()?.WeightDeviation;
}

public sealed class QuoteViewModel
{
    public string Symbol { get; set; } = string.Empty;

    public decimal Price { get; set; }

    public decimal? Weight { get; set; }
}

public sealed class CombinationViewModel
{
    public IReadOnlyList<HoldingViewModel> Holdings { get; set; } = Array.Empty<HoldingViewModel>();

    public decimal TotalCost { get; set; }

    public decimal LeftoverCash { get; set; }

    public decimal WeightDeviation { get; set; }
}

public sealed class HoldingViewModel
{
    public string Symbol { get; set; } = string.Empty;

    public uint Quantity { get; set; }

    public decimal Price { get; set; }

    public decimal Cost { get; set; }

    public decimal AllocationPercent { get; set; }
}
