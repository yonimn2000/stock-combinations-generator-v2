using StockCombinationsGenerator.Web.Models;
using YonatanMankovich.StockCombinationsGenerator;

namespace StockCombinationsGenerator.Web.Services;

/// <summary>
/// Maps the reusable generator library to UI-friendly models.
/// </summary>
public sealed class StockCombinationAppService(HttpClient httpClient)
{
    private readonly StockPricesGetter stockPricesGetter = new(httpClient);

    public Task<IReadOnlyDictionary<string, decimal>> GetOnlinePricesAsync(
        IReadOnlyList<string> symbols,
        StockPriceApi api,
        string? apiKey,
        CancellationToken cancellationToken = default)
        => stockPricesGetter.GetPricesAsync(symbols, api, apiKey, cancellationToken);

    public CombinationsGenerator CreateGenerator(decimal cash, IReadOnlyList<PortfolioEntry> portfolioEntries)
    {
        Stock[] stocks = portfolioEntries
            .Select(entry => new Stock
            {
                Symbol = entry.Symbol,
                Price = entry.Price ?? throw new InvalidOperationException($"Missing price for {entry.Symbol}."),
                PortfolioWeight = entry.Weight
            })
            .ToArray();

        return new CombinationsGenerator(cash, stocks);
    }

    public GenerationResultViewModel BuildResult(
        CombinationsGenerator generator,
        CombinationGenerationProgress progress,
        string priceSourceLabel,
        bool pricesFromCache)
    {
        return new GenerationResultViewModel
        {
            UpdatedAt = DateTimeOffset.Now,
            Cash = generator.Cash,
            NumberOfPossibleCombinations = generator.NumberOfPossibleCombinations,
            ProcessedCombinations = progress.ProcessedCombinations,
            DesiredResultCount = progress.DesiredResultCount,
            SearchCompleted = progress.SearchCompleted,
            UsesPortfolioWeights = progress.UsesPortfolioWeights,
            Threshold = progress.Threshold,
            PriceSourceLabel = priceSourceLabel,
            PricesFromCache = pricesFromCache,
            StockSymbols = generator.MaxStockQuantities.Select(position => position.Stock.Symbol).ToArray(),
            Quotes = generator.MaxStockQuantities
                .Select(position => new QuoteViewModel
                {
                    Symbol = position.Stock.Symbol,
                    Price = position.Stock.Price,
                    Weight = position.Stock.PortfolioWeight
                })
                .ToArray(),
            Combinations = progress.CurrentResults
                .Select(candidate => new CombinationViewModel
                {
                    Holdings = candidate.Holdings
                        .Select(holding => new HoldingViewModel
                        {
                            Symbol = holding.Stock.Symbol,
                            Quantity = holding.Quantity,
                            Price = holding.Stock.Price,
                            Cost = holding.Cost,
                            AllocationPercent = candidate.TotalCost == 0m ? 0m : holding.Cost / candidate.TotalCost
                        })
                        .ToArray(),
                    TotalCost = candidate.TotalCost,
                    LeftoverCash = candidate.LeftoverCash,
                    WeightDeviation = candidate.WeightDeviation
                })
                .ToArray()
        };
    }

    /// <summary>
    /// Reprices the already found quantities without re-running the search.
    /// </summary>
    public GenerationResultViewModel RepriceResult(GenerationResultViewModel existingResult, IReadOnlyList<PortfolioEntry> portfolioEntries)
    {
        Dictionary<string, PortfolioEntry> entriesBySymbol = portfolioEntries
            .ToDictionary(entry => entry.Symbol.Trim().ToUpperInvariant(), entry => entry);

        QuoteViewModel[] updatedQuotes = existingResult.StockSymbols
            .Select(symbol =>
            {
                PortfolioEntry entry = entriesBySymbol[symbol];

                return new QuoteViewModel
                {
                    Symbol = symbol,
                    Price = entry.Price ?? 0m,
                    Weight = entry.Weight
                };
            })
            .ToArray();

        Dictionary<string, QuoteViewModel> quotesBySymbol = updatedQuotes.ToDictionary(quote => quote.Symbol, quote => quote);

        CombinationViewModel[] updatedCombinations = existingResult.Combinations
            .Select(combination =>
            {
                HoldingViewModel[] updatedHoldings = combination.Holdings
                    .Select(holding =>
                    {
                        QuoteViewModel quote = quotesBySymbol[holding.Symbol];
                        decimal updatedCost = quote.Price * holding.Quantity;

                        return new HoldingViewModel
                        {
                            Symbol = holding.Symbol,
                            Quantity = holding.Quantity,
                            Price = quote.Price,
                            Cost = updatedCost
                        };
                    })
                    .ToArray();

                decimal totalCost = updatedHoldings.Sum(holding => holding.Cost);
                foreach (HoldingViewModel holding in updatedHoldings)
                    holding.AllocationPercent = totalCost == 0m ? 0m : holding.Cost / totalCost;

                decimal weightDeviation = 0m;

                if (updatedQuotes.All(quote => quote.Weight.HasValue) && updatedQuotes.Length > 1)
                {
                    foreach (HoldingViewModel holding in updatedHoldings)
                    {
                        QuoteViewModel quote = quotesBySymbol[holding.Symbol];
                        decimal actualWeight = totalCost == 0m ? 0m : Math.Round(holding.Cost / totalCost * 100m, 2);
                        weightDeviation += Math.Abs(actualWeight - quote.Weight.GetValueOrDefault());
                    }
                }

                return new CombinationViewModel
                {
                    Holdings = updatedHoldings,
                    TotalCost = totalCost,
                    LeftoverCash = existingResult.Cash - totalCost,
                    WeightDeviation = Math.Round(weightDeviation, 2)
                };
            })
            .OrderBy(combination => existingResult.UsesPortfolioWeights ? combination.WeightDeviation : combination.LeftoverCash)
            .ThenBy(combination => combination.LeftoverCash)
            .ThenByDescending(combination => combination.TotalCost)
            .ToArray();

        return new GenerationResultViewModel
        {
            UpdatedAt = DateTimeOffset.Now,
            Cash = existingResult.Cash,
            NumberOfPossibleCombinations = existingResult.NumberOfPossibleCombinations,
            ProcessedCombinations = existingResult.ProcessedCombinations,
            DesiredResultCount = existingResult.DesiredResultCount,
            SearchCompleted = existingResult.SearchCompleted,
            UsesPortfolioWeights = existingResult.UsesPortfolioWeights,
            Threshold = existingResult.Threshold,
            PriceSourceLabel = existingResult.PriceSourceLabel,
            PricesFromCache = existingResult.PricesFromCache,
            StockSymbols = existingResult.StockSymbols.ToArray(),
            Quotes = updatedQuotes,
            Combinations = updatedCombinations
        };
    }
}
