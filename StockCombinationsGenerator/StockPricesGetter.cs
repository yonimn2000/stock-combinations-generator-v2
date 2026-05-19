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
    /// <summary>
    /// Supported online quote providers.
    /// </summary>
    public enum StockPriceApi
    {
        Finnhub = 1
    }

    /// <summary>
    /// Fetches stock prices from the selected online provider.
    /// </summary>
    public sealed class StockPricesGetter
    {
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
        private readonly HttpClient httpClient;

        public StockPricesGetter(HttpClient httpClient = null)
        {
            this.httpClient = httpClient ?? new HttpClient();
        }

        public async Task<IReadOnlyDictionary<string, decimal>> GetPricesAsync(
            IEnumerable<string> stockSymbols,
            StockPriceApi api,
            string apiKey = null,
            CancellationToken cancellationToken = default)
        {
            if (stockSymbols == null)
                throw new ArgumentNullException(nameof(stockSymbols));

            string[] normalizedSymbols = stockSymbols
                .Select(symbol => (symbol ?? string.Empty).Trim().ToUpperInvariant())
                .Where(symbol => symbol.Length > 0)
                .Distinct()
                .ToArray();

            if (normalizedSymbols.Length == 0)
                throw new ArgumentException("At least one symbol is required.", nameof(stockSymbols));

            KeyValuePair<string, decimal>[] results = await Task.WhenAll(
                normalizedSymbols.Select(symbol => GetPriceAsync(symbol, api, apiKey, cancellationToken)))
                .ConfigureAwait(false);

            return results.ToDictionary(pair => pair.Key, pair => pair.Value);
        }

        private Task<KeyValuePair<string, decimal>> GetPriceAsync(
            string stockSymbol,
            StockPriceApi api,
            string apiKey,
            CancellationToken cancellationToken)
        {
            switch (api)
            {
                case StockPriceApi.Finnhub:
                    return GetFinnhubPriceAsync(stockSymbol, apiKey, cancellationToken);
                default:
                    throw new InvalidOperationException("Unsupported stock price API.");
            }
        }

        private async Task<KeyValuePair<string, decimal>> GetFinnhubPriceAsync(
            string stockSymbol,
            string apiKey,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
                throw new InvalidOperationException("Finnhub requires an API key.");

            string apiUrl = string.Format(
                CultureInfo.InvariantCulture,
                "https://finnhub.io/api/v1/quote?symbol={0}&token={1}",
                Uri.EscapeDataString(stockSymbol),
                Uri.EscapeDataString(apiKey.Trim()));

            using (CancellationTokenSource timeoutTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutTokenSource.CancelAfter(RequestTimeout);

                try
                {
                    using (HttpResponseMessage response = await httpClient.GetAsync(apiUrl, timeoutTokenSource.Token).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                            throw new InvalidOperationException(string.Format(
                                CultureInfo.InvariantCulture,
                                "Finnhub error for {0}: {1} - {2}",
                                stockSymbol,
                                response.StatusCode,
                                response.ReasonPhrase));

                        string payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        Match match = Regex.Match(payload, @"""c""\s*:\s*([-]?\d+(\.\d+)?)");
                        if (!match.Success ||
                            !decimal.TryParse(match.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal currentPrice) ||
                            currentPrice <= 0m)
                        {
                            throw new StockSymbolNotFoundException(stockSymbol);
                        }

                        return new KeyValuePair<string, decimal>(stockSymbol, Math.Round(currentPrice, 2));
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new InvalidOperationException("Finnhub request timed out.");
                }
            }
        }

    }
}
