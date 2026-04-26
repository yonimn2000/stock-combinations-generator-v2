using System;

namespace YonatanMankovich.StockCombinationsGenerator
{
    public sealed class CombinationGenerationProgress
    {
        public CombinationGenerationProgress(ulong processedCombinations, ulong totalCombinations)
        {
            ProcessedCombinations = processedCombinations;
            TotalCombinations = totalCombinations;
        }

        public ulong ProcessedCombinations { get; }

        public ulong TotalCombinations { get; }

        public double PercentComplete => TotalCombinations == 0
            ? 1
            : Math.Min(1, Math.Max(0, (double)ProcessedCombinations / TotalCombinations));
    }
}
