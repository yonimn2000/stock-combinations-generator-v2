using StockCombinationsGenerator.Web.Models;
using YonatanMankovich.StockCombinationsGenerator;

namespace StockCombinationsGenerator.Web.Services;

public sealed class StockCombinationAppService(HttpClient httpClient)
{
    public async Task<GenerationResultViewModel> GenerateAsync(
        string apiKey,
        decimal cash,
        IReadOnlyList<PortfolioEntry> portfolioEntries,
        int maxResults,
        Action<CombinationGenerationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string[] symbols = portfolioEntries.Select(x => x.Symbol).ToArray();
        uint[]? weights = portfolioEntries.All(x => x.Weight.HasValue)
            ? portfolioEntries.Select(x => (uint)x.Weight!.Value).ToArray()
            : null;

        CombinationsGenerator generator = await CombinationsGenerator.CreateAsync(
            apiKey,
            cash,
            symbols,
            weights,
            httpClient,
            cancellationToken);

        IReadOnlyList<StockQuantity[]> bestCombinations = await generator.GenerateBestCombinationsAsync(
            maxResults,
            progress,
            cancellationToken);

        return new GenerationResultViewModel
        {
            UpdatedAt = DateTimeOffset.Now,
            Cash = cash,
            NumberOfPossibleCombinations = generator.NumberOfPossibleCombinations,
            StockSymbols = generator.Stocks.Select(x => x.Symbol).ToArray(),
            Quotes = generator.Stocks
                .Select(stock => new QuoteViewModel
                {
                    Symbol = stock.Symbol,
                    Price = stock.Price,
                    Weight = stock.PortfolioWeight
                })
                .ToArray(),
            Combinations = bestCombinations
                .Select(combination => new CombinationViewModel
                {
                    Holdings = combination
                        .Select(holding => new HoldingViewModel
                        {
                            Symbol = holding.Stock.Symbol,
                            Quantity = holding.Quantity,
                            Cost = holding.Cost,
                            AllocationPercent = cash == 0 ? 0 : holding.Cost / cash
                        })
                        .ToArray(),
                    TotalCost = CombinationsGenerator.GetCombinationCost(combination),
                    LeftoverCash = cash - CombinationsGenerator.GetCombinationCost(combination)
                })
                .ToArray()
        };
    }

    public async Task<GenerationResultViewModel> RefreshPricesAsync(
        string apiKey,
        GenerationResultViewModel existingResult,
        CancellationToken cancellationToken = default)
    {
        StockPricesGetter pricesGetter = new StockPricesGetter(apiKey, httpClient, existingResult.StockSymbols.ToArray());
        await pricesGetter.UpdatePricesAsync(cancellationToken);

        Dictionary<string, QuoteViewModel> updatedQuotesBySymbol = existingResult.Quotes
            .Select(quote => new QuoteViewModel
            {
                Symbol = quote.Symbol,
                Price = pricesGetter[quote.Symbol],
                Weight = quote.Weight
            })
            .ToDictionary(quote => quote.Symbol, quote => quote);

        CombinationViewModel[] updatedCombinations = existingResult.Combinations
            .Select(combination =>
            {
                HoldingViewModel[] updatedHoldings = combination.Holdings
                    .Select(holding =>
                    {
                        decimal updatedPrice = updatedQuotesBySymbol[holding.Symbol].Price;
                        decimal updatedCost = updatedPrice * holding.Quantity;

                        return new HoldingViewModel
                        {
                            Symbol = holding.Symbol,
                            Quantity = holding.Quantity,
                            Cost = updatedCost,
                            AllocationPercent = existingResult.Cash == 0 ? 0 : updatedCost / existingResult.Cash
                        };
                    })
                    .ToArray();

                decimal totalCost = updatedHoldings.Sum(holding => holding.Cost);

                return new CombinationViewModel
                {
                    Holdings = updatedHoldings,
                    TotalCost = totalCost,
                    LeftoverCash = existingResult.Cash - totalCost
                };
            })
            .ToArray();

        return new GenerationResultViewModel
        {
            UpdatedAt = DateTimeOffset.Now,
            Cash = existingResult.Cash,
            NumberOfPossibleCombinations = existingResult.NumberOfPossibleCombinations,
            StockSymbols = existingResult.StockSymbols.ToArray(),
            Quotes = existingResult.StockSymbols.Select(symbol => updatedQuotesBySymbol[symbol]).ToArray(),
            Combinations = updatedCombinations
        };
    }
}
