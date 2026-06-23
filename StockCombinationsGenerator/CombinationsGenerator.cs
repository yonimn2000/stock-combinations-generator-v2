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
        private const int YieldBatchSize = 5000;
        private const int ProgressReportBatchSize = 100000;
        private const int ExactCostSearchYieldBatchSize = 100000;
        private const int MaxExactCostSearchCashCents = 2000000;
        private readonly List<CombinationCandidate> bestCandidates = new List<CombinationCandidate>();
        private readonly Random random = new Random();
        private readonly CombinationCandidateComparer candidateComparer;
        private readonly Stock[] stocks;
        private readonly decimal[] stockPrices;
        private readonly int[] stockPriceCents;
        private readonly decimal[] targetWeights;
        private readonly ulong[] quantityRadices;
        private readonly int stockCount;
        private readonly ulong permutationStep;
        private ulong processedCombinations;
        private ulong nextCombinationId;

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

            stockCount = MaxStockQuantities.Count;
            this.stocks = new Stock[stockCount];
            stockPrices = new decimal[stockCount];
            stockPriceCents = new int[stockCount];
            targetWeights = new decimal[stockCount];
            quantityRadices = new ulong[stockCount];

            for (int index = 0; index < stockCount; index++)
            {
                StockQuantity maxQuantity = MaxStockQuantities[index];
                this.stocks[index] = maxQuantity.Stock;
                stockPrices[index] = maxQuantity.Stock.Price;
                stockPriceCents[index] = MoneyToCents(maxQuantity.Stock.Price);
                targetWeights[index] = maxQuantity.Stock.PortfolioWeight ?? 0m;
                quantityRadices[index] = maxQuantity.Quantity + 1UL;
            }

            NumberOfPossibleCombinations = CalculateNumberOfPossibleCombinations(MaxStockQuantities);
            UsesPortfolioWeights = MaxStockQuantities.All(x => x.Stock.PortfolioWeight.HasValue) && MaxStockQuantities.Count > 1;
            candidateComparer = new CombinationCandidateComparer(UsesPortfolioWeights);
            nextCombinationId = NumberOfPossibleCombinations <= 1UL ? 0UL : NextRandomId(NumberOfPossibleCombinations);
            permutationStep = CreatePermutationStep(NumberOfPossibleCombinations);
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
        public ulong ProcessedCombinations => processedCombinations;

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

            if (CanUseExactCostSearch(threshold, out int minCostCents, out int maxCostCents))
                return await SearchExactCostAsync(
                    desiredResultCount,
                    threshold,
                    minCostCents,
                    maxCostCents,
                    progress,
                    cancellationToken);

            ulong inspectedSinceLastYield = 0;
            ulong inspectedSinceLastReport = 0;
            uint[] quantityBuffer = new uint[stockCount];
            ReportProgress(progress, desiredResultCount, threshold, searchCompleted: false);

            while (processedCombinations < NumberOfPossibleCombinations)
            {
                cancellationToken.ThrowIfCancellationRequested();

                ulong combinationId = GetNextCombinationId();
                decimal totalCost = DecodeCombinationCost(combinationId, quantityBuffer);

                if (IsValidCost(totalCost))
                {
                    decimal leftoverCash = Cash - totalCost;

                    if (MatchesThreshold(leftoverCash, threshold))
                    {
                        decimal weightDeviation = CalculateWeightDeviation(quantityBuffer, totalCost);

                        if (CanImproveBestCandidates(
                            combinationId,
                            quantityBuffer,
                            totalCost,
                            leftoverCash,
                            weightDeviation,
                            desiredResultCount))
                        {
                            CombinationCandidate candidate = CreateCandidate(
                                combinationId,
                                quantityBuffer,
                                totalCost,
                                leftoverCash,
                                weightDeviation);

                            TryAddCandidate(candidate, desiredResultCount);
                        }
                    }
                }

                inspectedSinceLastReport++;
                inspectedSinceLastYield++;

                if (inspectedSinceLastReport >= ProgressReportBatchSize)
                {
                    inspectedSinceLastReport = 0;
                    ReportProgress(progress, desiredResultCount, threshold, searchCompleted: false);
                }

                if (inspectedSinceLastYield >= YieldBatchSize)
                {
                    inspectedSinceLastYield = 0;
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

        private async Task<IReadOnlyList<CombinationCandidate>> SearchExactCostAsync(
            int desiredResultCount,
            decimal? threshold,
            int minCostCents,
            int maxCostCents,
            Action<CombinationGenerationProgress> progress,
            CancellationToken cancellationToken)
        {
            bestCandidates.Clear();
            processedCombinations = 0UL;
            ReportProgress(progress, desiredResultCount, threshold, searchCompleted: false);

            if (minCostCents <= maxCostCents)
            {
                bool[][] reachableCosts = await BuildReachableCostTableAsync(maxCostCents, cancellationToken);
                uint[] quantities = new uint[stockCount];

                int inspectedCostsSinceLastYield = 0;
                for (int costCents = maxCostCents; costCents >= minCostCents && bestCandidates.Count < desiredResultCount; costCents--)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (reachableCosts[0][costCents])
                        CollectExactCostCandidates(
                            reachableCosts,
                            stockIndex: 0,
                            remainingCostCents: costCents,
                            totalCostCents: costCents,
                            quantities: quantities,
                            desiredResultCount: desiredResultCount);

                    inspectedCostsSinceLastYield++;
                    if (inspectedCostsSinceLastYield >= YieldBatchSize)
                    {
                        inspectedCostsSinceLastYield = 0;
                        await Task.Yield();
                    }
                }
            }

            processedCombinations = NumberOfPossibleCombinations;
            ReportProgress(progress, desiredResultCount, threshold, searchCompleted: true);
            return BestCandidates;
        }

        private async Task<bool[][]> BuildReachableCostTableAsync(int maxCostCents, CancellationToken cancellationToken)
        {
            bool[][] reachableCosts = new bool[stockCount + 1][];
            reachableCosts[stockCount] = new bool[maxCostCents + 1];
            reachableCosts[stockCount][0] = true;

            for (int stockIndex = stockCount - 1; stockIndex >= 0; stockIndex--)
            {
                cancellationToken.ThrowIfCancellationRequested();

                bool[] nextReachableCosts = reachableCosts[stockIndex + 1];
                bool[] currentReachableCosts = new bool[maxCostCents + 1];
                int stockPriceCentValue = stockPriceCents[stockIndex];
                int maxUsefulQuantity = GetUsefulMaxQuantity(stockIndex, maxCostCents);
                int visitedAmountsSinceLastYield = 0;

                for (int residue = 0; residue < stockPriceCentValue && residue <= maxCostCents; residue++)
                {
                    int reachableCostsInWindow = 0;
                    int step = 0;

                    for (int amount = residue; amount <= maxCostCents; amount += stockPriceCentValue, step++)
                    {
                        if (nextReachableCosts[amount])
                            reachableCostsInWindow++;

                        int expiredStep = step - maxUsefulQuantity - 1;
                        if (expiredStep >= 0 && nextReachableCosts[residue + expiredStep * stockPriceCentValue])
                            reachableCostsInWindow--;

                        currentReachableCosts[amount] = reachableCostsInWindow > 0;

                        visitedAmountsSinceLastYield++;
                        if (visitedAmountsSinceLastYield >= ExactCostSearchYieldBatchSize)
                        {
                            visitedAmountsSinceLastYield = 0;
                            cancellationToken.ThrowIfCancellationRequested();
                            await Task.Yield();
                        }
                    }
                }

                reachableCosts[stockIndex] = currentReachableCosts;
            }

            return reachableCosts;
        }

        private void CollectExactCostCandidates(
            bool[][] reachableCosts,
            int stockIndex,
            int remainingCostCents,
            int totalCostCents,
            uint[] quantities,
            int desiredResultCount)
        {
            if (bestCandidates.Count >= desiredResultCount)
                return;

            if (stockIndex == stockCount)
            {
                if (remainingCostCents == 0)
                {
                    decimal totalCost = totalCostCents / 100m;
                    decimal leftoverCash = Cash - totalCost;
                    ulong combinationId = EncodeCombinationId(quantities);

                    TryAddCandidate(
                        CreateCandidate(
                            combinationId,
                            quantities,
                            totalCost,
                            leftoverCash,
                            weightDeviation: 0m),
                        desiredResultCount);
                }

                return;
            }

            int stockPriceCentValue = stockPriceCents[stockIndex];
            uint maxQuantity = (uint)GetUsefulMaxQuantity(stockIndex, remainingCostCents);

            for (uint quantity = maxQuantity; ; quantity--)
            {
                int nextRemainingCostCents = remainingCostCents - (int)quantity * stockPriceCentValue;
                if (reachableCosts[stockIndex + 1][nextRemainingCostCents])
                {
                    quantities[stockIndex] = quantity;
                    CollectExactCostCandidates(
                        reachableCosts,
                        stockIndex + 1,
                        nextRemainingCostCents,
                        totalCostCents,
                        quantities,
                        desiredResultCount);
                }

                if (bestCandidates.Count >= desiredResultCount || quantity == 0)
                    break;
            }
        }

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

        private bool IsValidCost(decimal totalCost)
            => totalCost > 0m && totalCost < Cash;

        private bool MatchesThreshold(decimal leftoverCash, decimal? threshold)
            => !threshold.HasValue || leftoverCash <= threshold.Value;

        private bool CanUseExactCostSearch(decimal? threshold, out int minCostCents, out int maxCostCents)
        {
            minCostCents = 1;
            maxCostCents = 0;

            if (UsesPortfolioWeights || !TryGetCentAmount(Cash, out int cashCents) || cashCents > MaxExactCostSearchCashCents)
                return false;

            int thresholdCents = cashCents;
            if (threshold.HasValue && !TryGetCentAmount(threshold.Value, out thresholdCents))
                return false;

            maxCostCents = cashCents - 1;
            minCostCents = Math.Max(1, cashCents - thresholdCents);
            return true;
        }

        private static bool TryGetCentAmount(decimal amount, out int cents)
        {
            cents = 0;
            decimal roundedAmount = Math.Round(amount, 2);
            if (roundedAmount != amount || roundedAmount < 0m || roundedAmount > int.MaxValue / 100m)
                return false;

            cents = MoneyToCents(roundedAmount);
            return true;
        }

        private static int MoneyToCents(decimal amount)
            => (int)(amount * 100m);

        private int GetUsefulMaxQuantity(int stockIndex, int maxCostCents)
        {
            uint maxQuantity = MaxStockQuantities[stockIndex].Quantity;
            int affordableQuantity = maxCostCents / stockPriceCents[stockIndex];
            return maxQuantity > (uint)affordableQuantity
                ? affordableQuantity
                : (int)maxQuantity;
        }

        private ulong EncodeCombinationId(uint[] quantities)
        {
            ulong combinationId = 0UL;
            ulong multiplier = 1UL;

            for (int index = 0; index < stockCount; index++)
            {
                combinationId += quantities[index] * multiplier;

                if (index + 1 < stockCount)
                    multiplier *= quantityRadices[index];
            }

            return combinationId;
        }

        private bool CanImproveBestCandidates(
            ulong combinationId,
            uint[] quantities,
            decimal totalCost,
            decimal leftoverCash,
            decimal weightDeviation,
            int desiredResultCount)
            => bestCandidates.Count < desiredResultCount
                || CompareToExistingCandidate(
                    combinationId,
                    quantities,
                    totalCost,
                    leftoverCash,
                    weightDeviation,
                    bestCandidates[bestCandidates.Count - 1]) < 0;

        private void TryAddCandidate(CombinationCandidate candidate, int desiredResultCount)
        {
            int index = bestCandidates.BinarySearch(candidate, candidateComparer);
            if (index < 0)
                index = ~index;

            bestCandidates.Insert(index, candidate);

            if (bestCandidates.Count > desiredResultCount)
                bestCandidates.RemoveAt(bestCandidates.Count - 1);
        }

        private CombinationCandidate CreateCandidate(
            ulong combinationId,
            uint[] quantities,
            decimal totalCost,
            decimal leftoverCash,
            decimal weightDeviation)
        {
            StockQuantity[] holdings = new StockQuantity[stockCount];

            for (int index = 0; index < stockCount; index++)
            {
                holdings[index] = new StockQuantity
                {
                    Stock = stocks[index],
                    Quantity = quantities[index]
                };
            }

            return new CombinationCandidate(combinationId, holdings, totalCost, leftoverCash, weightDeviation);
        }

        private ulong GetNextCombinationId()
        {
            if (processedCombinations >= NumberOfPossibleCombinations)
                throw new InvalidOperationException("All possible combinations have already been inspected.");

            ulong combinationId = nextCombinationId;
            processedCombinations++;
            nextCombinationId = AddModulo(nextCombinationId, permutationStep, NumberOfPossibleCombinations);
            return combinationId;
        }

        private decimal DecodeCombinationCost(ulong combinationId, uint[] quantities)
        {
            decimal totalCost = 0m;

            for (int index = 0; index < stockCount; index++)
            {
                ulong radix = quantityRadices[index];
                uint quantity = (uint)(combinationId % radix);

                quantities[index] = quantity;
                if (quantity > 0)
                    totalCost += quantity * stockPrices[index];

                if (totalCost >= Cash)
                    return totalCost;

                combinationId /= radix;
            }

            return totalCost;
        }

        private decimal CalculateWeightDeviation(uint[] quantities, decimal totalCost)
        {
            if (!UsesPortfolioWeights)
                return 0m;

            decimal totalDeviation = 0m;
            for (int index = 0; index < stockCount; index++)
            {
                decimal cost = quantities[index] * stockPrices[index];
                decimal actualWeight = Math.Round(cost / totalCost * 100m, 2);
                totalDeviation += Math.Abs(actualWeight - targetWeights[index]);
            }

            return Math.Round(totalDeviation, 2);
        }

        private int CompareToExistingCandidate(
            ulong combinationId,
            uint[] quantities,
            decimal totalCost,
            decimal leftoverCash,
            decimal weightDeviation,
            CombinationCandidate existing)
        {
            int primaryComparison = UsesPortfolioWeights
                ? weightDeviation.CompareTo(existing.WeightDeviation)
                : leftoverCash.CompareTo(existing.LeftoverCash);

            if (primaryComparison != 0)
                return primaryComparison;

            int secondaryComparison = leftoverCash.CompareTo(existing.LeftoverCash);
            if (secondaryComparison != 0)
                return secondaryComparison;

            int costComparison = existing.TotalCost.CompareTo(totalCost);
            if (costComparison != 0)
                return costComparison;

            for (int index = 0; index < stockCount; index++)
            {
                int quantityComparison = existing.Holdings[index].Quantity.CompareTo(quantities[index]);
                if (quantityComparison != 0)
                    return quantityComparison;
            }

            return combinationId.CompareTo(existing.CombinationId);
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

        private ulong CreatePermutationStep(ulong totalCombinations)
        {
            if (totalCombinations <= 2UL)
                return 1UL;

            for (int attempt = 0; attempt < 64; attempt++)
            {
                ulong candidate = NextRandomId(totalCombinations - 1UL) + 1UL;
                if (GreatestCommonDivisor(candidate, totalCombinations) == 1UL)
                    return candidate;
            }

            return 1UL;
        }

        private static ulong AddModulo(ulong value, ulong increment, ulong modulus)
        {
            if (modulus <= 1UL)
                return 0UL;

            ulong rolloverAt = modulus - increment;
            return value >= rolloverAt
                ? value - rolloverAt
                : value + increment;
        }

        private static ulong GreatestCommonDivisor(ulong x, ulong y)
        {
            while (y != 0UL)
            {
                ulong remainder = x % y;
                x = y;
                y = remainder;
            }

            return x;
        }

        private sealed class CombinationCandidateComparer : IComparer<CombinationCandidate>
        {
            private readonly bool usesPortfolioWeights;

            public CombinationCandidateComparer(bool usesPortfolioWeights)
            {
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
