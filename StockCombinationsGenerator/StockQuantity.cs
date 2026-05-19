using System;

namespace YonatanMankovich.StockCombinationsGenerator
{
    /// <summary>
    /// One stock position inside a candidate combination.
    /// </summary>
    public sealed class StockQuantity
    {
        private Stock stock;

        /// <summary>
        /// The stock metadata for this position.
        /// </summary>
        public Stock Stock
        {
            get => stock;
            set => stock = value ?? throw new ArgumentNullException(nameof(Stock));
        }

        /// <summary>
        /// Share count for the current stock.
        /// </summary>
        public uint Quantity { get; set; }

        /// <summary>
        /// Cost contributed by this position.
        /// </summary>
        public decimal Cost => Quantity * Stock.Price;

        public override string ToString() => string.Concat(Quantity.ToString("N0"), " x ", Stock.Symbol);
    }
}
