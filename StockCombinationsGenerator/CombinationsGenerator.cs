using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace YonatanMankovich.StockCombinationsGenerator
{
    /// <summary>
    /// Randomized, resumable stock combination search engine.
    /// </summary>
    public sealed class CombinationsGenerator
    {
        private const int ProgressReportBatchSize = 500;
        private readonly List<CombinationCandidate> bestCandidates = new List<CombinationCandidate>();
        private readonly HashSet<ulong> inspectedCombinationIds = new HashSet<ulong>();
        private readonly Random random = new Random();
        private readonly CombinationCandidateComparer candidateComparer;
        private ulong sequentialFallbackCursor;

        /// <summary>
        /// Creates a generator from already known stock prices.
        /// </summary>
        public CombinationsGenerator(decimal cash, IEnumerable<Stock> stocks)
        {
            if (stocks == null)
                throw new ArgumentNullException(nameof(stocks));

            Stock[] normalizedStocks = stocks.ToArray();
            if (normalizedStocks.Length == 0)
                throw new ArgumentException("At least one stock is required.", nameof(stocks));

            if (cash <= 0)
                throw new ArgumentOutOfRangeException(nameof(cash), "Cash must be greater than zero.");

            Cash = cash;
            MaxStockQuantities = normalizedStocks
                .Select(stock => new StockQuantity
                {
                    Stock = stock,
                    Quantity = (uint)Math.Floor(cash / stock.Price)
                })
                .ToArray();

            NumberOfPossibleCombinations = CalculateNumberOfPossibleCombinations(MaxStockQuantities);
            UsesPortfolioWeights = MaxStockQuantities.All(x => x.Stock.PortfolioWeight.HasValue) && MaxStockQuantities.Count > 1;
            candidateComparer = new CombinationCandidateComparer(Cash, UsesPortfolioWeights);
        }

        /// <summary>
        /// Gets the amount of cash the user wants to invest.
        /// </summary>
        public decimal Cash { get; }

        /// <summary>
        /// Gets the search-space size.
        /// </summary>
        public ulong NumberOfPossibleCombinations { get; }

        /// <summary>
        /// Gets whether the current search is judged against target portfolio weights.
        /// </summary>
        public bool UsesPortfolioWeights { get; }

        /// <summary>
        /// Gets the maximum buyable quantity for each stock.
        /// </summary>
        public IReadOnlyList<StockQuantity> MaxStockQuantities { get; }

        /// <summary>
        /// Gets the current best results found so far.
        /// </summary>
        public IReadOnlyList<CombinationCandidate> BestCandidates => bestCandidates.AsReadOnly();

        /// <summary>
        /// Gets how many unique combinations have already been inspected.
        /// </summary>
        public ulong ProcessedCombinations => (ulong)inspectedCombinationIds.Count;

        /// <summary>
        /// Continues the randomized search until the space is exhausted or the caller pauses it,
        /// while continuously keeping only the best threshold-matching results found so far.
        /// </summary>
        public async Task<IReadOnlyList<CombinationCandidate>> SearchAsync(
            int desiredResultCount,
            decimal? threshold,
            Action<CombinationGenerationProgress> progress = null,
            CancellationToken cancellationToken = default)
        {
            if (desiredResultCount <= 0)
                throw new ArgumentOutOfRangeException(nameof(desiredResultCount), "Result count must be greater than zero.");

            if (threshold < 0)
                throw new ArgumentOutOfRangeException(nameof(threshold), "Threshold cannot be negative.");

            while (bestCandidates.Count > desiredResultCount)
                bestCandidates.RemoveAt(bestCandidates.Count - 1);

            ulong inspectedSinceLastReport = 0;
            ReportProgress(progress, desiredResultCount, threshold, searchCompleted: false);

            while ((ulong)inspectedCombinationIds.Count < NumberOfPossibleCombinations)
            {
                cancellationToken.ThrowIfCancellationRequested();

                ulong combinationId = GetNextUniqueCombinationId();
                CombinationCandidate candidate = EvaluateCombination(combinationId);

                if (IsValidCandidate(candidate) && MatchesThreshold(candidate, threshold))
                    TryAddCandidate(candidate, desiredResultCount);

                inspectedSinceLastReport++;

                if (inspectedSinceLastReport >= ProgressReportBatchSize)
                {
                    inspectedSinceLastReport = 0;
                    ReportProgress(progress, desiredResultCount, threshold, searchCompleted: false);
                    await Task.Yield();
                }
            }

            ReportProgress(progress, desiredResultCount, threshold, searchCompleted: true);
            return BestCandidates;
        }

        /// <summary>
        /// Gets the full cost of the combination.
        /// </summary>
        public static decimal GetCombinationCost(IEnumerable<StockQuantity> combination)
            => combination?.Sum(position => position.Cost) ?? 0m;

        private void ReportProgress(
            Action<CombinationGenerationProgress> progress,
            int desiredResultCount,
            decimal? threshold,
            bool searchCompleted)
        {
            progress?.Invoke(new CombinationGenerationProgress(
                processedCombinations: ProcessedCombinations,
                totalCombinations: NumberOfPossibleCombinations,
                resultCount: bestCandidates.Count,
                desiredResultCount: desiredResultCount,
                threshold: threshold,
                usesPortfolioWeights: UsesPortfolioWeights,
                currentResults: bestCandidates.ToArray(),
                searchCompleted: searchCompleted));
        }

        private bool IsValidCandidate(CombinationCandidate candidate)
            => candidate != null
                && candidate.TotalCost <= Cash
                && candidate.TotalCost > 0m
                && candidate.LeftoverCash > 0m;

        private bool MatchesThreshold(CombinationCandidate candidate, decimal? threshold)
            => !threshold.HasValue || candidate.LeftoverCash <= threshold.Value;

        private void TryAddCandidate(CombinationCandidate candidate, int desiredResultCount)
        {
            int index = bestCandidates.BinarySearch(candidate, candidateComparer);
            if (index < 0)
                index = ~index;

            bestCandidates.Insert(index, candidate);

            if (bestCandidates.Count > desiredResultCount)
                bestCandidates.RemoveAt(bestCandidates.Count - 1);
        }

        private CombinationCandidate EvaluateCombination(ulong combinationId)
        {
            StockQuantity[] holdings = DecodeCombination(combinationId);
            decimal totalCost = GetCombinationCost(holdings);
            decimal leftoverCash = Cash - totalCost;
            decimal weightDeviation = CalculateWeightDeviation(holdings, totalCost);

            return new CombinationCandidate(combinationId, holdings, totalCost, leftoverCash, weightDeviation);
        }

        private ulong GetNextUniqueCombinationId()
        {
            if ((ulong)inspectedCombinationIds.Count >= NumberOfPossibleCombinations)
                throw new InvalidOperationException("All possible combinations have already been inspected.");

            for (int attempt = 0; attempt < 32; attempt++)
            {
                ulong randomId = NextRandomId(NumberOfPossibleCombinations);
                if (inspectedCombinationIds.Add(randomId))
                    return randomId;
            }

            while (sequentialFallbackCursor < NumberOfPossibleCombinations)
            {
                ulong fallbackId = sequentialFallbackCursor++;
                if (inspectedCombinationIds.Add(fallbackId))
                    return fallbackId;
            }

            throw new InvalidOperationException("Unable to find an uninspected combination id.");
        }

        private StockQuantity[] DecodeCombination(ulong combinationId)
        {
            StockQuantity[] decodedCombination = new StockQuantity[MaxStockQuantities.Count];

            for (int index = 0; index < MaxStockQuantities.Count; index++)
            {
                StockQuantity maxQuantity = MaxStockQuantities[index];
                uint quantity = (uint)(combinationId % (maxQuantity.Quantity + 1UL));

                decodedCombination[index] = new StockQuantity
                {
                    Stock = maxQuantity.Stock,
                    Quantity = quantity
                };

                combinationId /= maxQuantity.Quantity + 1UL;
            }

            return decodedCombination;
        }

        private decimal CalculateWeightDeviation(IEnumerable<StockQuantity> combination, decimal totalCost)
        {
            if (!UsesPortfolioWeights)
                return 0m;

            decimal totalDeviation = 0m;
            foreach (StockQuantity position in combination)
            {
                decimal actualWeight = totalCost == 0m ? 0m : Math.Round(position.Cost / totalCost * 100m, 2);
                decimal targetWeight = position.Stock.PortfolioWeight ?? 0m;
                totalDeviation += Math.Abs(actualWeight - targetWeight);
            }

            return Math.Round(totalDeviation, 2);
        }

        private static ulong CalculateNumberOfPossibleCombinations(IEnumerable<StockQuantity> maxStockQuantities)
        {
            ulong total = 1;
            foreach (StockQuantity stockQuantity in maxStockQuantities)
            {
                ulong factor = stockQuantity.Quantity + 1UL;
                if (factor == 0 || total > ulong.MaxValue / factor)
                    return ulong.MaxValue;

                total *= factor;
            }

            return total;
        }

        private ulong NextRandomId(ulong maxExclusive)
        {
            if (maxExclusive <= int.MaxValue)
                return (ulong)random.Next((int)maxExclusive);

            byte[] buffer = new byte[8];

            while (true)
            {
                random.NextBytes(buffer);
                ulong candidate = BitConverter.ToUInt64(buffer, 0);
                ulong limit = ulong.MaxValue - (ulong.MaxValue % maxExclusive);

                if (candidate < limit)
                    return candidate % maxExclusive;
            }
        }

        private sealed class CombinationCandidateComparer : IComparer<CombinationCandidate>
        {
            private readonly decimal cash;
            private readonly bool usesPortfolioWeights;

            public CombinationCandidateComparer(decimal cash, bool usesPortfolioWeights)
            {
                this.cash = cash;
                this.usesPortfolioWeights = usesPortfolioWeights;
            }

            public int Compare(CombinationCandidate x, CombinationCandidate y)
            {
                if (ReferenceEquals(x, y))
                    return 0;

                if (x == null)
                    return 1;

                if (y == null)
                    return -1;

                int primaryComparison = usesPortfolioWeights
                    ? x.WeightDeviation.CompareTo(y.WeightDeviation)
                    : x.LeftoverCash.CompareTo(y.LeftoverCash);

                if (primaryComparison != 0)
                    return primaryComparison;

                int secondaryComparison = x.LeftoverCash.CompareTo(y.LeftoverCash);
                if (secondaryComparison != 0)
                    return secondaryComparison;

                int costComparison = y.TotalCost.CompareTo(x.TotalCost);
                if (costComparison != 0)
                    return costComparison;

                for (int index = 0; index < x.Holdings.Count; index++)
                {
                    int quantityComparison = y.Holdings[index].Quantity.CompareTo(x.Holdings[index].Quantity);
                    if (quantityComparison != 0)
                        return quantityComparison;
                }

                return x.CombinationId.CompareTo(y.CombinationId);
            }
        }
    }

    /// <summary>
    /// Represents one evaluated stock combination.
    /// </summary>
    public sealed class CombinationCandidate
    {
        public CombinationCandidate(
            ulong combinationId,
            IReadOnlyList<StockQuantity> holdings,
            decimal totalCost,
            decimal leftoverCash,
            decimal weightDeviation)
        {
            CombinationId = combinationId;
            Holdings = holdings ?? throw new ArgumentNullException(nameof(holdings));
            TotalCost = totalCost;
            LeftoverCash = leftoverCash;
            WeightDeviation = weightDeviation;
        }

        public ulong CombinationId { get; }

        public IReadOnlyList<StockQuantity> Holdings { get; }

        public decimal TotalCost { get; }

        public decimal LeftoverCash { get; }

        public decimal WeightDeviation { get; }
    }
}
