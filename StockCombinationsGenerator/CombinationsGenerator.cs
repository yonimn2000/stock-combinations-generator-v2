using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace YonatanMankovich.StockCombinationsGenerator
{
    /// <summary> Represents a stock quantity combinations generator. </summary>
    public class CombinationsGenerator
    {
        /// <summary> Gets the number of possible stock quantity combinations. </summary>
        public ulong NumberOfPossibleCombinations { get; private set; }

        /// <summary> Returns true if there are any stock quantity combinations. </summary>
        public bool HasCombinations => Combinations.Count > 0;

        /// <summary> Gets the <see cref="Stock"/> objects that were added to the generator. </summary>
        public IEnumerable<Stock> Stocks => MaxStockQuantities.Select(s => s.Stock);

        /// <summary> Gets the max quantities of stock that one can buy with the available amount of cash. </summary>
        public StockQuantity[] MaxStockQuantities { get; private set; }

        /// <summary> Gets the available amount of cash. </summary>
        public decimal Cash { get; private set; }

        private List<StockQuantity[]> Combinations { get; set; } = new List<StockQuantity[]>();
        private decimal BottomCashLimit { get; set; }
        private StockPricesGetter StockPricesGetter { get; set; }

        /// <summary> Creates the stock quantity combinations generator. </summary>
        /// <param name="apiKey">The <see href="https://finnhub.io"/> API Key.</param>
        /// <param name="cash"> The amount of cash available for trade. </param>
        /// <param name="stockSymbols"> A list of stock ticker symbols. </param>
        /// <param name="stockPortfolioWeights">
        /// An optional list of stock portfolio weights, where each weight is between 0 and 100.
        /// All weights must add up to 100.
        /// </param>
        public CombinationsGenerator(string apiKey, decimal cash, string[] stockSymbols, uint[] stockPortfolioWeights = null)
        {
            StockPricesGetter = new StockPricesGetter(apiKey, stockSymbols);
            Initialize(cash, CreateMaxStockQuantities(StockPricesGetter, cash, stockSymbols, stockPortfolioWeights, updatePrices: true));
        }

        /// <summary> Creates the stock quantity combinations generator from pre-loaded stock prices. </summary>
        public CombinationsGenerator(decimal cash, IEnumerable<Stock> stocks)
        {
            if (stocks == null)
                throw new ArgumentNullException(nameof(stocks));

            Initialize(cash, CreateMaxStockQuantities(cash, stocks.ToArray()));
        }

        /// <summary> Creates the generator asynchronously using a shared <see cref="HttpClient"/> when provided. </summary>
        public static async Task<CombinationsGenerator> CreateAsync(
            string apiKey,
            decimal cash,
            string[] stockSymbols,
            uint[] stockPortfolioWeights = null,
            HttpClient httpClient = null,
            CancellationToken cancellationToken = default)
        {
            StockPricesGetter stockPricesGetter = httpClient == null
                ? new StockPricesGetter(apiKey, stockSymbols)
                : new StockPricesGetter(apiKey, httpClient, stockSymbols);

            StockQuantity[] maxStockQuantities = await CreateMaxStockQuantitiesAsync(
                stockPricesGetter,
                cash,
                stockSymbols,
                stockPortfolioWeights,
                cancellationToken).ConfigureAwait(false);

            CombinationsGenerator generator = new CombinationsGenerator(cash, maxStockQuantities.Select(q => q.Stock));
            generator.StockPricesGetter = stockPricesGetter;
            return generator;
        }

        private void Initialize(decimal cash, StockQuantity[] maxStockQuantities)
        {
            if (cash <= 0)
                throw new ArgumentOutOfRangeException(nameof(cash), "Cash must be greater than zero.");

            if (maxStockQuantities == null || maxStockQuantities.Length == 0)
                throw new ArgumentException("At least one stock is required.", nameof(maxStockQuantities));

            MaxStockQuantities = maxStockQuantities;
            Cash = cash;
            NumberOfPossibleCombinations = GetCalculatedNumberOfPossibleCombinations();
            BottomCashLimit = GetBottomCashLimit();
        }

        private static StockQuantity[] CreateMaxStockQuantities(
            StockPricesGetter stockPricesGetter,
            decimal cash,
            string[] stockSymbols,
            uint[] stockPortfolioWeights,
            bool updatePrices)
        {
            ValidateInputs(cash, stockSymbols, stockPortfolioWeights);

            if (updatePrices)
                stockPricesGetter.UpdatePrices();

            return CreateStockQuantities(cash, stockSymbols, stockPortfolioWeights, symbol => stockPricesGetter[symbol]);
        }

        private static async Task<StockQuantity[]> CreateMaxStockQuantitiesAsync(
            StockPricesGetter stockPricesGetter,
            decimal cash,
            string[] stockSymbols,
            uint[] stockPortfolioWeights,
            CancellationToken cancellationToken)
        {
            ValidateInputs(cash, stockSymbols, stockPortfolioWeights);
            await stockPricesGetter.UpdatePricesAsync(cancellationToken).ConfigureAwait(false);
            return CreateStockQuantities(cash, stockSymbols, stockPortfolioWeights, symbol => stockPricesGetter[symbol]);
        }

        private static StockQuantity[] CreateMaxStockQuantities(decimal cash, IEnumerable<Stock> stocks)
            => stocks.Select(stock => new StockQuantity
            {
                Stock = stock,
                Quantity = (uint)Math.Floor(cash / stock.Price)
            }).ToArray();

        private static StockQuantity[] CreateStockQuantities(
            decimal cash,
            string[] stockSymbols,
            uint[] stockPortfolioWeights,
            Func<string, decimal> getPrice)
        {
            StockQuantity[] maxStockQuantities = new StockQuantity[stockSymbols.Length];

            for (int i = 0; i < stockSymbols.Length; i++)
            {
                string symbol = stockSymbols[i];
                decimal stockPrice = getPrice(symbol);

                maxStockQuantities[i] = new StockQuantity
                {
                    Stock = new Stock
                    {
                        Symbol = symbol,
                        Price = stockPrice,
                        PortfolioWeight = stockPortfolioWeights == null ? (uint?)null : stockPortfolioWeights[i]
                    },
                    Quantity = (uint)Math.Floor(cash / stockPrice)
                };
            }

            return maxStockQuantities;
        }

        private static void ValidateInputs(decimal cash, string[] stockSymbols, uint[] stockPortfolioWeights)
        {
            if (cash <= 0)
                throw new ArgumentOutOfRangeException(nameof(cash), "Cash must be greater than zero.");

            if (stockSymbols == null || stockSymbols.Length == 0)
                throw new ArgumentException("At least one stock symbol is required.", nameof(stockSymbols));

            if (stockPortfolioWeights == null)
                return;

            if (stockSymbols.Length != stockPortfolioWeights.Length)
                throw new ArgumentException($"The number of symbols ({stockSymbols.Length}) does not match the number of weights ({stockPortfolioWeights.Length}).");

            long weightsSum = stockPortfolioWeights.Sum(w => w);
            if (weightsSum != 100)
                throw new ArgumentOutOfRangeException(nameof(stockPortfolioWeights), "Weights must add up to 100. Given : " + weightsSum);
        }

        private ulong GetCalculatedNumberOfPossibleCombinations()
        {
            ulong total = 1;
            foreach (StockQuantity stockQuantity in MaxStockQuantities)
            {
                ulong factor = stockQuantity.Quantity + 1UL;
                if (factor == 0 || total > ulong.MaxValue / factor)
                    return ulong.MaxValue;

                total *= factor;
            }

            return total;
        }

        // Having a high lower bound helps keep memory usage low.
        // If there are more than 100K combinations, get a multiplier of 0.9, 0.99, 0.999, ... based on how large the number is.
        private decimal GetBottomCashLimit()
            => Cash * (decimal)(NumberOfPossibleCombinations <= 1E5 ? 0.5 : (1 - 1E4 / NumberOfPossibleCombinations));

        /// <summary> Generates all stock quantity combinations and stores the best ones. </summary>
        public void GenerateCombinations()
        {
            EnsureSearchSpaceFitsInLong();

            ConcurrentBag<StockQuantity[]> generatedCombinations = new ConcurrentBag<StockQuantity[]>();
            Parallel.For(0, (long)NumberOfPossibleCombinations, id =>
            {
                if (IsCostInRange(GetCombinationCostById((ulong)id)))
                    generatedCombinations.Add(GetCombinationById((ulong)id));
            });

            Combinations = generatedCombinations.ToList();
        }

        /// <summary> Generates only the best combinations and reports progress as it scans the search space. </summary>
        public async Task<IReadOnlyList<StockQuantity[]>> GenerateBestCombinationsAsync(
            int top,
            Action<CombinationGenerationProgress> progress = null,
            CancellationToken cancellationToken = default)
        {
            if (top <= 0)
                throw new ArgumentOutOfRangeException(nameof(top), "Top must be greater than zero.");

            if (NumberOfPossibleCombinations == ulong.MaxValue)
                throw new InvalidOperationException("The number of possible combinations is too large to enumerate safely.");

            List<StockQuantity[]> bestCombinations = new List<StockQuantity[]>();
            const ulong ProgressBatchSize = 2500;

            for (ulong id = 0; id < NumberOfPossibleCombinations; id++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (IsCostInRange(GetCombinationCostById(id)))
                    TryAddBestCombination(bestCombinations, GetCombinationById(id), top);

                if ((id + 1) % ProgressBatchSize == 0 || id + 1 == NumberOfPossibleCombinations)
                {
                    progress?.Invoke(new CombinationGenerationProgress(id + 1, NumberOfPossibleCombinations));
                    await Task.Yield();
                }
            }

            return bestCombinations;
        }

        private void EnsureSearchSpaceFitsInLong()
        {
            if (NumberOfPossibleCombinations == ulong.MaxValue || NumberOfPossibleCombinations > long.MaxValue)
                throw new InvalidOperationException("The number of possible combinations is too large to enumerate safely.");
        }

        private bool IsCostInRange(decimal cost) => cost <= Cash && cost > BottomCashLimit;

        private decimal GetCombinationCostById(ulong id)
        {
            decimal cost = 0;
            for (int i = 0; i < MaxStockQuantities.Length; i++)
            {
                StockQuantity maxStockQuantity = MaxStockQuantities[i];
                cost += maxStockQuantity.Stock.Price * (uint)(id % (maxStockQuantity.Quantity + 1));
                id /= maxStockQuantity.Quantity + 1;
            }

            return cost;
        }

        private StockQuantity[] GetCombinationById(ulong id)
        {
            StockQuantity[] stockQuantities = new StockQuantity[MaxStockQuantities.Length];
            for (int i = 0; i < MaxStockQuantities.Length; i++)
            {
                StockQuantity maxStockQuantity = MaxStockQuantities[i];
                stockQuantities[i] = new StockQuantity
                {
                    Stock = maxStockQuantity.Stock,
                    Quantity = (uint)(id % (maxStockQuantity.Quantity + 1))
                };

                id /= maxStockQuantity.Quantity + 1;
            }

            return stockQuantities;
        }

        private void TryAddBestCombination(List<StockQuantity[]> bestCombinations, StockQuantity[] combination, int top)
        {
            CombinationComparer comparer = new CombinationComparer(Cash);

            if (bestCombinations.Count == top && comparer.Compare(combination, bestCombinations[bestCombinations.Count - 1]) >= 0)
                return;

            int index = bestCombinations.BinarySearch(combination, comparer);
            if (index < 0)
                index = ~index;

            bestCombinations.Insert(index, combination);

            if (bestCombinations.Count > top)
                bestCombinations.RemoveAt(bestCombinations.Count - 1);
        }

        /// <summary> Updates the prices of all the stocks using the online public API. </summary>
        public void UpdateStockPrices()
        {
            if (StockPricesGetter == null)
                throw new InvalidOperationException("This generator was created from pre-loaded prices and cannot refresh them.");

            StockPricesGetter.UpdatePrices();
            foreach (Stock stock in Stocks)
                stock.Price = StockPricesGetter[stock.Symbol];
        }

        /// <summary> Updates the prices of all the stocks using the online public API asynchronously. </summary>
        public async Task UpdateStockPricesAsync(CancellationToken cancellationToken = default)
        {
            if (StockPricesGetter == null)
                throw new InvalidOperationException("This generator was created from pre-loaded prices and cannot refresh them.");

            await StockPricesGetter.UpdatePricesAsync(cancellationToken).ConfigureAwait(false);
            foreach (Stock stock in Stocks)
                stock.Price = StockPricesGetter[stock.Symbol];
        }

        /// <summary> Gets the best stock quantity combinations. </summary>
        /// <param name="top">Specifies how many combinations to return.</param>
        public IEnumerable<StockQuantity[]> GetBestCombinations(int top)
            => Combinations
                .Where(c => c != null)
                .OrderBy(c => GetWeightDeviation(c))
                .ThenByDescending(GetCombinationCost)
                .Take(top);

        private decimal GetWeightDeviation(IEnumerable<StockQuantity> combination)
            => GetWeightDeviation(Cash, combination);

        private static decimal GetWeightDeviation(decimal cash, IEnumerable<StockQuantity> combination)
            => combination.Sum(q => q.Stock.PortfolioWeight.HasValue
                    ? Math.Round(Math.Abs((100 * q.Quantity * q.Stock.Price / cash) - q.Stock.PortfolioWeight.Value))
                    : 0);

        /// <summary> Gets the cost of all the stocks and quantities in the given combination. </summary>
        /// <param name="combination">The given combination. </param>
        public static decimal GetCombinationCost(IEnumerable<StockQuantity> combination) => combination.Sum(s => s.Cost);

        private sealed class CombinationComparer : IComparer<StockQuantity[]>
        {
            private readonly decimal cash;

            public CombinationComparer(decimal cash)
            {
                this.cash = cash;
            }

            public int Compare(StockQuantity[] x, StockQuantity[] y)
            {
                if (ReferenceEquals(x, y))
                    return 0;

                if (x == null)
                    return 1;

                if (y == null)
                    return -1;

                int weightComparison = GetWeightDeviation(cash, x).CompareTo(GetWeightDeviation(cash, y));
                if (weightComparison != 0)
                    return weightComparison;

                int costComparison = GetCombinationCost(y).CompareTo(GetCombinationCost(x));
                if (costComparison != 0)
                    return costComparison;

                for (int i = 0; i < x.Length; i++)
                {
                    int quantityComparison = y[i].Quantity.CompareTo(x[i].Quantity);
                    if (quantityComparison != 0)
                        return quantityComparison;
                }

                return 0;
            }
        }
    }
}
