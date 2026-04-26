using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace YonatanMankovich.StockCombinationsGenerator
{
    /// <summary> Represents an API stock price getter for getting the prices of one or more stocks. </summary>
    public class StockPricesGetter
    {
        private IReadOnlyDictionary<string, decimal> Prices { get; set; }
        private string ApiKey { get; }
        private HttpClient HttpClient { get; }

        /// <summary> Creates the stock prices getter from the given symbol(s). </summary>
        /// <param name="apiKey">The <see href="https://finnhub.io"/> API Key.</param>
        /// <param name="symbols">The stock ticker symbol(s)</param>
        public StockPricesGetter(string apiKey, params string[] symbols)
            : this(apiKey, null, symbols)
        {
        }

        /// <summary> Creates the stock prices getter from the given symbol(s) and shared <see cref="HttpClient"/>. </summary>
        public StockPricesGetter(string apiKey, HttpClient httpClient, params string[] symbols)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
                throw new ArgumentException("API key is required.", nameof(apiKey));

            if (symbols == null || symbols.Length == 0)
                throw new ArgumentException("At least one symbol is required.", nameof(symbols));

            ApiKey = apiKey.Trim();
            HttpClient = httpClient ?? new HttpClient();
            Prices = symbols
                .Select(symbol => symbol.ToUpperInvariant())
                .Distinct()
                .ToDictionary(symbol => symbol, _ => -1m);
        }

        /// <summary> Updates the prices of all the stocks using the online public API. </summary>
        public void UpdatePrices() => UpdatePricesAsync(CancellationToken.None).GetAwaiter().GetResult();

        /// <summary> Updates the prices of all the stocks using the online public API asynchronously. </summary>
        public async Task UpdatePricesAsync(CancellationToken cancellationToken = default)
        {
            Prices = await GetStockPricesAsync(Prices.Keys, cancellationToken).ConfigureAwait(false);
        }

        /// <summary> Gets the price of the specified stock ticker symbol. </summary>
        public decimal this[string symbol]
        {
            get
            {
                string normalizedSymbol = symbol.ToUpperInvariant();
                if (!Prices.ContainsKey(normalizedSymbol))
                    throw new StockSymbolNotFoundException(symbol);

                return Prices[normalizedSymbol];
            }
        }

        private async Task<IReadOnlyDictionary<string, decimal>> GetStockPricesAsync(IEnumerable<string> stockSymbols, CancellationToken cancellationToken)
        {
            KeyValuePair<string, decimal>[] prices = await Task.WhenAll(
                stockSymbols.Select(stockSymbol => GetStockPriceAsync(stockSymbol, cancellationToken)))
                .ConfigureAwait(false);

            return prices.ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
        }

        private async Task<KeyValuePair<string, decimal>> GetStockPriceAsync(string stockSymbol, CancellationToken cancellationToken)
        {
            string apiUrl = $"https://finnhub.io/api/v1/quote?symbol={stockSymbol}&token={ApiKey}";
            using (HttpResponseMessage response = await HttpClient.GetAsync(apiUrl, cancellationToken).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException($"Error for {stockSymbol}: {response.StatusCode} - {response.ReasonPhrase}");

                string payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                decimal price = ExtractValueForCurrentPrice(payload);

                if (price <= 0)
                    throw new StockSymbolNotFoundException(stockSymbol);

                return new KeyValuePair<string, decimal>(stockSymbol, price);
            }
        }

        private static decimal ExtractValueForCurrentPrice(string jsonString)
        {
            Match match = Regex.Match(jsonString, @"""c""\s*:\s*([\d.]+)");
            if (!match.Success)
                throw new InvalidOperationException("Key 'c' was not found in the Finnhub response.");

            decimal value;
            if (!decimal.TryParse(match.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out value))
                throw new InvalidOperationException("The Finnhub response did not contain a valid current price.");

            return value;
        }
    }
}
