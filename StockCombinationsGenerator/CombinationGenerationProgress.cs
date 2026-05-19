using System;
using System.Collections.Generic;

namespace YonatanMankovich.StockCombinationsGenerator
{
    /// <summary>
    /// Progress snapshot for the randomized combination search.
    /// </summary>
    public sealed class CombinationGenerationProgress
    {
        public CombinationGenerationProgress(
            ulong processedCombinations,
            ulong totalCombinations,
            int resultCount,
            int desiredResultCount,
            decimal? threshold,
            bool usesPortfolioWeights,
            IReadOnlyList<CombinationCandidate> currentResults,
            bool searchCompleted)
        {
            ProcessedCombinations = processedCombinations;
            TotalCombinations = totalCombinations;
            ResultCount = resultCount;
            DesiredResultCount = desiredResultCount;
            Threshold = threshold;
            UsesPortfolioWeights = usesPortfolioWeights;
            CurrentResults = currentResults ?? Array.Empty<CombinationCandidate>();
            SearchCompleted = searchCompleted;
        }

        public ulong ProcessedCombinations { get; }

        public ulong TotalCombinations { get; }

        public int ResultCount { get; }

        public int DesiredResultCount { get; }

        public decimal? Threshold { get; }

        public bool UsesPortfolioWeights { get; }

        public IReadOnlyList<CombinationCandidate> CurrentResults { get; }

        public bool SearchCompleted { get; }

        public double PercentComplete => TotalCombinations == 0
            ? 1d
            : Math.Min(1d, Math.Max(0d, (double)ProcessedCombinations / TotalCombinations));
    }
}
