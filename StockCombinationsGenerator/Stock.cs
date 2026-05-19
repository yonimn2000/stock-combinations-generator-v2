using System;

namespace YonatanMankovich.StockCombinationsGenerator
{
    /// <summary>
    /// Stock metadata used by the generator.
    /// </summary>
    public sealed class Stock
    {
        private string symbol = string.Empty;
        private decimal price;
        private decimal? portfolioWeight;

        /// <summary>
        /// Gets or sets the stock symbol.
        /// </summary>
        public string Symbol
        {
            get => symbol;
            set => symbol = (value ?? string.Empty).Trim().ToUpperInvariant();
        }

        /// <summary>
        /// Gets or sets the price used by the generator.
        /// </summary>
        public decimal Price
        {
            get => price;
            set
            {
                if (value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(Price), "Price must be greater than zero.");

                price = Math.Round(value, 2);
            }
        }

        /// <summary>
        /// Optional target portfolio weight in percent points.
        /// </summary>
        public decimal? PortfolioWeight
        {
            get => portfolioWeight;
            set
            {
                if (value < 0m || value > 100m)
                    throw new ArgumentOutOfRangeException(nameof(PortfolioWeight), "Weight must be between 0 and 100.");

                portfolioWeight = value.HasValue ? Math.Round(value.Value, 2) : (decimal?)null;
            }
        }

        public override string ToString() => string.Concat(Symbol, ": ", Price.ToString("C"));
    }
}
