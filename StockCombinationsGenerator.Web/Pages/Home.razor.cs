using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using StockCombinationsGenerator.Web.Models;
using StockCombinationsGenerator.Web.Services;
using YonatanMankovich.StockCombinationsGenerator;

namespace StockCombinationsGenerator.Web.Pages;

public partial class Home : ComponentBase, IAsyncDisposable
{
    private const string AppStateStorageKey = "stock-combinations-generator.app-state";
    private const string PriceCacheStorageKey = "stock-combinations-generator.price-cache";
    private static readonly TimeSpan GenerationUiUpdateInterval = TimeSpan.FromMilliseconds(500);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Inject] private IJSRuntime JsRuntime { get; set; } = default!;
    [Inject] private LocalStorageService LocalStorage { get; set; } = default!;
    [Inject] private StockCombinationAppService StockCombinationAppService { get; set; } = default!;

    private readonly List<PortfolioEntry> PortfolioEntries = [new()];
    private CancellationTokenSource? generationCancellationTokenSource;
    private CombinationsGenerator? currentGenerator;
    private CombinationGenerationProgress? lastGenerationProgress;
    private GenerationResultViewModel? result;
    private string? lastGenerationSignature;
    private Guid? pendingTickerFocusEntryId;
    private string? errorMessage;
    private string? infoMessage;
    private string progressMessage = "Preparing request...";
    private double progressPercent;
    private bool isRunning;
    private bool isBrowserOnline = true;
    private bool useCachedPricesForCurrentResult;
    private DateTimeOffset? lastRefreshRequestAt;
    private DateTimeOffset lastGenerationUiUpdateAt = DateTimeOffset.MinValue;

    private string ApiKeyInput { get; set; } = string.Empty;
    private decimal Cash { get; set; } = 500m;
    private int MaxResults { get; set; } = 10;
    private decimal? Threshold { get; set; } = 25m;
    private bool UseManualPrices { get; set; }

    private bool UsesWeights => GetActiveEntries().Count > 1 && GetActiveEntries().All(entry => entry.Weight.HasValue);
    private decimal TotalWeight => GetActiveEntries().Sum(entry => entry.Weight ?? 0m);
    private bool ShowWeightWarning => GetActiveEntries().Any(entry => entry.Weight.HasValue) && TotalWeight != 100m;
    private bool CanRefreshPrices => lastRefreshRequestAt is null || DateTimeOffset.UtcNow - lastRefreshRequestAt.Value >= TimeSpan.FromSeconds(2);
    private string ThresholdLabel => "Max Leftover Cash";
    private string ThresholdInput => Threshold?.ToString("0.##", CultureInfo.InvariantCulture) ?? string.Empty;
    private string GenerateButtonText => result switch
    {
        null => "Generate",
        { SearchCompleted: true } => "Regenerate",
        _ => "Find More Results"
    };
    private string CurrentPriceSourceLabel => UseManualPrices
        ? "Manual prices"
        : useCachedPricesForCurrentResult
            ? "Cached Finnhub prices"
            : "Finnhub live prices";

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            if (pendingTickerFocusEntryId is Guid entryId)
            {
                pendingTickerFocusEntryId = null;
                await JsRuntime.InvokeVoidAsync("stockCombinationsUi.focusTicker", entryId.ToString());
            }

            return;
        }

        await LoadPersistedStateAsync();
        await UpdateOnlineStatusAsync();
        await InvokeAsync(StateHasChanged);
    }

    private async Task LoadPersistedStateAsync()
    {
        string? savedState = await LocalStorage.GetItemAsync(AppStateStorageKey);
        if (!string.IsNullOrWhiteSpace(savedState))
        {
            AppStateSnapshot? state = JsonSerializer.Deserialize<AppStateSnapshot>(savedState, JsonOptions);
            if (state is not null)
            {
                Cash = state.Cash > 0 ? state.Cash : Cash;
                MaxResults = state.MaxResults > 0 ? state.MaxResults : MaxResults;
                Threshold = state.Threshold;
                UseManualPrices = state.UseManualPrices;
                ApiKeyInput = state.ApiKey ?? string.Empty;

                PortfolioEntries.Clear();
                if (state.Stocks.Count > 0)
                {
                    PortfolioEntries.AddRange(state.Stocks.Select(stock => new PortfolioEntry
                    {
                        Id = Guid.NewGuid(),
                        Symbol = (stock.Symbol ?? string.Empty).Trim().ToUpperInvariant(),
                        Weight = stock.Weight,
                        Price = stock.Price
                    }));
                }
            }
        }

        if (PortfolioEntries.Count == 0)
            PortfolioEntries.Add(new PortfolioEntry());
    }

    private async Task SaveStateAsync()
    {
        AppStateSnapshot snapshot = new()
        {
            Cash = Cash,
            MaxResults = MaxResults,
            Threshold = Threshold,
            UseManualPrices = UseManualPrices,
            ApiKey = ApiKeyInput.Trim(),
            Stocks = PortfolioEntries
                .Select(entry => new StockState
                {
                    Symbol = entry.Symbol.Trim().ToUpperInvariant(),
                    Weight = entry.Weight,
                    Price = entry.Price
                })
                .ToList()
        };

        await LocalStorage.SetItemAsync(AppStateStorageKey, JsonSerializer.Serialize(snapshot, JsonOptions));
    }

    private async Task HandleCashChanged(ChangeEventArgs args)
    {
        if (decimal.TryParse(args.Value?.ToString(), out decimal value))
        {
            Cash = value;
            InvalidateSearchResults();
            await SaveStateAsync();
        }
    }

    private async Task HandleMaxResultsChanged(ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), out int value))
            return;

        MaxResults = Math.Clamp(value, 1, 250);

        if (result is not null && currentGenerator is not null && lastGenerationProgress is not null)
        {
            result = RebuildResultForCurrentMaxResults(result.PriceSourceLabel, result.PricesFromCache);
        }

        await SaveStateAsync();
    }

    private async Task HandleThresholdChanged(ChangeEventArgs args)
    {
        string? rawValue = args.Value?.ToString();
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            Threshold = null;
            InvalidateSearchResults();
            await SaveStateAsync();
        }
        else if (decimal.TryParse(rawValue, out decimal value))
        {
            Threshold = Math.Max(0m, value);
            InvalidateSearchResults();
            await SaveStateAsync();
        }
    }

    private async Task HandleUseManualPricesChanged(ChangeEventArgs args)
    {
        UseManualPrices = args.Value switch
        {
            bool boolValue => boolValue,
            string stringValue when bool.TryParse(stringValue, out bool parsedValue) => parsedValue,
            _ => false
        };
        useCachedPricesForCurrentResult = false;
        InvalidateSearchResults();
        await SaveStateAsync();

        if (!UseManualPrices)
            await RefreshSetupPricesAsync();
    }

    private async Task HandleApiKeyChanged(ChangeEventArgs args)
    {
        ApiKeyInput = args.Value?.ToString() ?? string.Empty;
        useCachedPricesForCurrentResult = false;
        await SaveStateAsync();
    }

    private async Task AddPortfolioEntryAsync()
    {
        PortfolioEntry entry = new();
        PortfolioEntries.Add(entry);
        pendingTickerFocusEntryId = entry.Id;
        InvalidateSearchResults();
        await SaveStateAsync();
    }

    private async Task RemovePortfolioEntryAsync(Guid entryId)
    {
        if (PortfolioEntries.Count == 1)
            return;

        PortfolioEntry? entry = PortfolioEntries.FirstOrDefault(item => item.Id == entryId);
        if (entry is null)
            return;

        PortfolioEntries.Remove(entry);
        InvalidateSearchResults();
        await SaveStateAsync();
    }

    private async Task HandlePortfolioEntryChanged(PortfolioEntry entry)
    {
        InvalidateSearchResults();
        await SaveStateAsync();
    }

    private async Task HandlePortfolioPriceChanged(PortfolioEntry entry)
    {
        TryRepriceExistingResults();
        await SaveStateAsync();
    }

    private async Task DistributeWeightsEquallyAsync()
    {
        List<PortfolioEntry> activeEntries = GetActiveEntries();
        if (activeEntries.Count == 0)
            return;

        decimal evenWeight = Math.Floor(10000m / activeEntries.Count) / 100m;
        decimal assignedWeight = evenWeight * (activeEntries.Count - 1);
        decimal lastWeight = Math.Round(100m - assignedWeight, 2);

        for (int index = 0; index < activeEntries.Count; index++)
            activeEntries[index].Weight = index == activeEntries.Count - 1 ? lastWeight : evenWeight;

        InvalidateSearchResults();
        TryRepriceExistingResults();
        await SaveStateAsync();
    }

    private async Task ClearWeightsAsync()
    {
        foreach (PortfolioEntry entry in PortfolioEntries)
            entry.Weight = null;

        InvalidateSearchResults();
        TryRepriceExistingResults();
        await SaveStateAsync();
    }

    private async Task ResetAllAsync()
    {
        bool confirmed = await JsRuntime.InvokeAsync<bool>("stockCombinationsUi.confirm", "Reset all fields and clear the current results?");
        if (!confirmed)
            return;

        generationCancellationTokenSource?.Cancel();
        generationCancellationTokenSource?.Dispose();
        generationCancellationTokenSource = null;

        PortfolioEntries.Clear();
        PortfolioEntries.Add(new PortfolioEntry());

        ApiKeyInput = string.Empty;
        Cash = 500m;
        MaxResults = 10;
        Threshold = null;
        UseManualPrices = false;
        infoMessage = null;
        errorMessage = null;
        progressMessage = "Preparing request...";
        progressPercent = 0;
        useCachedPricesForCurrentResult = false;

        InvalidateSearchResults();
        await SaveStateAsync();
    }

    private void PauseGeneration()
    {
        generationCancellationTokenSource?.Cancel();
        infoMessage = "Calculation paused. Current results are shown below.";
    }

    private async Task GenerateAsync()
    {
        errorMessage = null;
        infoMessage = null;
        isRunning = true;
        progressPercent = 0;
        progressMessage = "Loading stock prices...";
        GenerationRequest? request = null;
        await InvokeAsync(StateHasChanged);

        try
        {
            request = await BuildGenerationRequestAsync();
            if (request is null)
                return;

            string currentSignature = CreateGenerationSignature(request);
            bool canResumeExistingSearch = currentGenerator is not null && lastGenerationSignature == currentSignature;

            if (!canResumeExistingSearch)
            {
                currentGenerator = StockCombinationAppService.CreateGenerator(request.Cash, request.Stocks);
                lastGenerationProgress = null;
                lastGenerationSignature = currentSignature;
                result = null;
            }

            generationCancellationTokenSource?.Cancel();
            generationCancellationTokenSource?.Dispose();
            generationCancellationTokenSource = new CancellationTokenSource();

            progressPercent = 0;
            progressMessage = "Searching random stock combinations...";
            lastGenerationUiUpdateAt = DateTimeOffset.MinValue;

            await currentGenerator!.SearchAsync(
                request.MaxResults,
                request.Threshold,
                progress =>
                {
                    lastGenerationProgress = progress;

                    if (!ShouldUpdateGenerationUi(progress))
                        return;

                    ApplyGenerationProgress(progress, request);
                },
                generationCancellationTokenSource.Token);

        }
        catch (OperationCanceledException)
        {
            if (currentGenerator is not null && request is not null)
                ApplyGenerationProgress(CreateCurrentGenerationProgress(currentGenerator, request, searchCompleted: false), request);

            if (result is null)
                infoMessage = "Calculation paused before any results were found.";
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
        }
        finally
        {
            isRunning = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private bool ShouldUpdateGenerationUi(CombinationGenerationProgress progress)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (progress.SearchCompleted || result is null || now - lastGenerationUiUpdateAt >= GenerationUiUpdateInterval)
        {
            lastGenerationUiUpdateAt = now;
            return true;
        }

        return false;
    }

    private void ApplyGenerationProgress(CombinationGenerationProgress progress, GenerationRequest request)
    {
        lastGenerationProgress = progress;
        progressPercent = progress.PercentComplete;
        progressMessage = BuildProgressMessage(progress);
        result = StockCombinationAppService.BuildResult(
            currentGenerator!,
            progress,
            request.PriceSourceLabel,
            request.PricesFromCache);

        _ = InvokeAsync(StateHasChanged);
    }

    private CombinationGenerationProgress CreateCurrentGenerationProgress(
        CombinationsGenerator generator,
        GenerationRequest request,
        bool searchCompleted)
        => new(
            processedCombinations: generator.ProcessedCombinations,
            totalCombinations: generator.NumberOfPossibleCombinations,
            resultCount: Math.Min(request.MaxResults, generator.BestCandidates.Count),
            desiredResultCount: request.MaxResults,
            threshold: request.Threshold,
            usesPortfolioWeights: generator.UsesPortfolioWeights,
            currentResults: generator.BestCandidates.Take(request.MaxResults).ToArray(),
            searchCompleted: searchCompleted);

    private async Task RefreshSetupPricesAsync()
    {
        if (!CanRefreshPrices)
            return;

        lastRefreshRequestAt = DateTimeOffset.UtcNow;
        errorMessage = null;
        infoMessage = null;

        if (UseManualPrices)
        {
            return;
        }

        await UpdateOnlineStatusAsync();
        isRunning = true;
        progressPercent = 0;
        progressMessage = "Refreshing stock prices...";
        await InvokeAsync(StateHasChanged);

        List<PortfolioEntry> activeEntries = GetActiveEntries();
        if (activeEntries.Count == 0)
        {
            isRunning = false;
            return;
        }

        try
        {
            PriceResolutionResult resolvedPrices = await ResolvePricesAsync(activeEntries, allowCachedFallback: true);
            ApplyResolvedPrices(activeEntries, resolvedPrices.Prices);
            useCachedPricesForCurrentResult = resolvedPrices.UsedCache;
            infoMessage = resolvedPrices.ShowMessage ? resolvedPrices.Message : null;
            TryRepriceExistingResults();
            await SaveStateAsync();
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
        }
        finally
        {
            isRunning = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task<GenerationRequest?> BuildGenerationRequestAsync()
    {
        await UpdateOnlineStatusAsync();

        if (Cash <= 0)
        {
            errorMessage = "Cash must be greater than zero.";
            return null;
        }

        if (MaxResults <= 0 || MaxResults > 250)
        {
            errorMessage = "Results to keep must be between 1 and 250.";
            return null;
        }

        if (Threshold < 0)
        {
            errorMessage = "Threshold cannot be negative.";
            return null;
        }

        List<PortfolioEntry> activeEntries = GetActiveEntries();
        if (activeEntries.Count == 0)
        {
            errorMessage = "Add at least one stock symbol.";
            return null;
        }

        if (activeEntries.GroupBy(entry => entry.Symbol).Any(group => group.Count() > 1))
        {
            errorMessage = "Each stock symbol must be unique.";
            return null;
        }

        bool anyWeights = activeEntries.Any(entry => entry.Weight.HasValue);
        if (activeEntries.Count == 1)
        {
            activeEntries[0].Weight = null;
        }
        else if (anyWeights)
        {
            if (activeEntries.Any(entry => !entry.Weight.HasValue))
            {
                errorMessage = "When using weights, enter a weight for every stock.";
                return null;
            }

            if (activeEntries.Sum(entry => entry.Weight ?? 0m) != 100m)
            {
                errorMessage = "Weights must add up to exactly 100%.";
                return null;
            }
        }

        PriceResolutionResult priceResolution = await ResolvePricesAsync(activeEntries, allowCachedFallback: true);
        ApplyResolvedPrices(activeEntries, priceResolution.Prices);
        useCachedPricesForCurrentResult = priceResolution.UsedCache;
        infoMessage = priceResolution.ShowMessage ? priceResolution.Message : null;
        await SaveStateAsync();

        if (activeEntries.Any(entry => !entry.Price.HasValue || entry.Price <= 0))
        {
            errorMessage = "Each stock needs a valid price before generating results.";
            return null;
        }

        return new GenerationRequest(
            Cash,
            MaxResults,
            Threshold,
            activeEntries
                .Select(entry => new PortfolioEntry
                {
                    Id = entry.Id,
                    Symbol = entry.Symbol,
                    Weight = entry.Weight,
                    Price = entry.Price
                })
                .ToList(),
            CurrentPriceSourceLabel,
            useCachedPricesForCurrentResult);
    }

    private async Task<PriceResolutionResult> ResolvePricesAsync(List<PortfolioEntry> activeEntries, bool allowCachedFallback)
    {
        if (UseManualPrices)
        {
            if (activeEntries.Any(entry => !entry.Price.HasValue || entry.Price <= 0m))
                throw new InvalidOperationException("Manual mode requires a valid price for every stock.");

            return new PriceResolutionResult(
                activeEntries.ToDictionary(entry => entry.Symbol, entry => entry.Price!.Value),
                UsedCache: false,
                Message: string.Empty,
                ShowMessage: false);
        }

        if (string.IsNullOrWhiteSpace(ApiKeyInput))
            throw new InvalidOperationException("Enter a Finnhub API key or enable manual prices.");

        StockPriceApi effectiveApi = StockPriceApi.Finnhub;
        string[] symbols = activeEntries.Select(entry => entry.Symbol).ToArray();

        if (isBrowserOnline)
        {
            try
            {
                IReadOnlyDictionary<string, decimal> livePrices = await StockCombinationAppService.GetOnlinePricesAsync(
                    symbols,
                    effectiveApi,
                    ApiKeyInput.Trim());

                await SaveCachedPricesAsync(effectiveApi, livePrices);
                return new PriceResolutionResult(livePrices, UsedCache: false, Message: string.Empty, ShowMessage: false);
            }
            catch (Exception ex) when (allowCachedFallback)
            {
                IReadOnlyDictionary<string, decimal>? cachedPrices = await TryGetCachedPricesAsync(effectiveApi, symbols);
                if (cachedPrices is not null)
                    return new PriceResolutionResult(cachedPrices, UsedCache: true, Message: "Using cached Finnhub prices.", ShowMessage: true);

                throw new InvalidOperationException(BuildPriceLoadingErrorMessage(effectiveApi, ex), ex);
            }
        }

        IReadOnlyDictionary<string, decimal>? offlineCachedPrices = await TryGetCachedPricesAsync(effectiveApi, symbols);
        if (offlineCachedPrices is not null)
            return new PriceResolutionResult(offlineCachedPrices, UsedCache: true, Message: "You are offline, so cached Finnhub prices were used.", ShowMessage: true);

        UseManualPrices = true;
        await SaveStateAsync();
        throw new InvalidOperationException("You are offline and there are no cached prices for this stock list. Enter prices manually to continue.");
    }

    private void ApplyResolvedPrices(IEnumerable<PortfolioEntry> entries, IReadOnlyDictionary<string, decimal> prices)
    {
        foreach (PortfolioEntry entry in entries)
        {
            if (prices.TryGetValue(entry.Symbol, out decimal price))
                entry.Price = price;
        }
    }

    private void TryRepriceExistingResults()
    {
        if (result is null)
            return;

        List<PortfolioEntry> activeEntries = GetActiveEntries();
        if (activeEntries.Count == 0)
            return;

        bool matchingSymbols = result.StockSymbols.OrderBy(symbol => symbol).SequenceEqual(activeEntries.Select(entry => entry.Symbol).OrderBy(symbol => symbol));
        bool allPricesAvailable = activeEntries.All(entry => entry.Price.HasValue && entry.Price > 0m);

        if (!matchingSymbols || !allPricesAvailable)
            return;

        result = StockCombinationAppService.RepriceResult(result, activeEntries);
    }

    private async Task SaveCachedPricesAsync(StockPriceApi api, IReadOnlyDictionary<string, decimal> prices)
    {
        PriceCacheSnapshot cacheSnapshot = await LoadPriceCacheAsync();
        foreach (KeyValuePair<string, decimal> price in prices)
        {
            string cacheKey = BuildPriceCacheKey(api, price.Key);
            cacheSnapshot.Prices[cacheKey] = new CachedPrice
            {
                Price = price.Value,
                UpdatedAt = DateTimeOffset.UtcNow
            };
        }

        await LocalStorage.SetItemAsync(PriceCacheStorageKey, JsonSerializer.Serialize(cacheSnapshot, JsonOptions));
    }

    private async Task<IReadOnlyDictionary<string, decimal>?> TryGetCachedPricesAsync(StockPriceApi api, IEnumerable<string> symbols)
    {
        PriceCacheSnapshot cacheSnapshot = await LoadPriceCacheAsync();
        Dictionary<string, decimal> cachedPrices = new(StringComparer.OrdinalIgnoreCase);

        foreach (string symbol in symbols)
        {
            string cacheKey = BuildPriceCacheKey(api, symbol);
            if (!cacheSnapshot.Prices.TryGetValue(cacheKey, out CachedPrice? cachedPrice))
                return null;

            cachedPrices[symbol] = cachedPrice.Price;
        }

        return cachedPrices;
    }

    private async Task<PriceCacheSnapshot> LoadPriceCacheAsync()
    {
        string? payload = await LocalStorage.GetItemAsync(PriceCacheStorageKey);
        return string.IsNullOrWhiteSpace(payload)
            ? new PriceCacheSnapshot()
            : JsonSerializer.Deserialize<PriceCacheSnapshot>(payload, JsonOptions) ?? new PriceCacheSnapshot();
    }

    private async Task UpdateOnlineStatusAsync()
    {
        isBrowserOnline = await JsRuntime.InvokeAsync<bool>("stockCombinationsUi.isOnline");
    }

    private void InvalidateSearchResults()
    {
        currentGenerator = null;
        lastGenerationProgress = null;
        lastGenerationSignature = null;
        result = null;
        useCachedPricesForCurrentResult = false;
    }

    private GenerationResultViewModel RebuildResultForCurrentMaxResults(string priceSourceLabel, bool pricesFromCache)
    {
        if (currentGenerator is null || lastGenerationProgress is null)
            throw new InvalidOperationException("Cannot rebuild results without generator state.");

        CombinationGenerationProgress progress = new(
            processedCombinations: lastGenerationProgress.ProcessedCombinations,
            totalCombinations: lastGenerationProgress.TotalCombinations,
            resultCount: Math.Min(MaxResults, currentGenerator.BestCandidates.Count),
            desiredResultCount: MaxResults,
            threshold: lastGenerationProgress.Threshold,
            usesPortfolioWeights: lastGenerationProgress.UsesPortfolioWeights,
            currentResults: currentGenerator.BestCandidates.Take(MaxResults).ToArray(),
            searchCompleted: lastGenerationProgress.SearchCompleted);

        return StockCombinationAppService.BuildResult(
            currentGenerator,
            progress,
            priceSourceLabel,
            pricesFromCache);
    }

    private string BuildProgressMessage(CombinationGenerationProgress progress)
    {
        string progressTarget = progress.Threshold.HasValue
            ? string.Format(CultureInfo.InvariantCulture, "max leftover ${0:0.00}", progress.Threshold.Value)
            : "no leftover limit";

        return string.Format(
            CultureInfo.InvariantCulture,
            "Checked {0:N0} of {1:N0} combinations and found {2} of {3} requested results ({4}).",
            progress.ProcessedCombinations,
            progress.TotalCombinations,
            progress.ResultCount,
            progress.DesiredResultCount,
            progressTarget);
    }

    private List<PortfolioEntry> GetActiveEntries()
        => PortfolioEntries
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Symbol))
            .Select(entry =>
            {
                entry.Symbol = entry.Symbol.Trim().ToUpperInvariant();
                return entry;
            })
            .ToList();

    private static string GetApiLabel(StockPriceApi api) => "Finnhub";

    private static string BuildPriceLoadingErrorMessage(StockPriceApi api, Exception exception)
    {
        string message = exception.Message ?? string.Empty;
        bool looksLikeBrowserFetchFailure =
            message.Contains("Failed to fetch", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("NetworkError", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("TypeError", StringComparison.OrdinalIgnoreCase);

        if (looksLikeBrowserFetchFailure)
        {
            return "Finnhub could not be reached from the browser. Check the API key, network tab, or use manual prices/cached prices.";
        }

        return $"Unable to load prices from {GetApiLabel(api)}. {message}";
    }

    private static string BuildPriceCacheKey(StockPriceApi api, string symbol)
        => string.Concat(api.ToString(), ":", symbol.Trim().ToUpperInvariant());

    private string CreateGenerationSignature(GenerationRequest request)
    {
        object signature = new
        {
            request.Cash,
            request.Threshold,
            UsesManualPrices = UseManualPrices,
            Api = StockPriceApi.Finnhub,
            Stocks = request.Stocks
                .Select(stock => new
                {
                    stock.Symbol,
                    stock.Weight,
                    stock.Price
                })
                .ToArray()
        };

        return JsonSerializer.Serialize(signature, JsonOptions);
    }

    public async ValueTask DisposeAsync()
    {
        if (generationCancellationTokenSource is not null)
        {
            generationCancellationTokenSource.Cancel();
            generationCancellationTokenSource.Dispose();
        }

        await Task.CompletedTask;
    }

    private sealed record GenerationRequest(
        decimal Cash,
        int MaxResults,
        decimal? Threshold,
        IReadOnlyList<PortfolioEntry> Stocks,
        string PriceSourceLabel,
        bool PricesFromCache);

    private sealed class AppStateSnapshot
    {
        public decimal Cash { get; set; }

        public int MaxResults { get; set; }

        public decimal? Threshold { get; set; }

        public bool UseManualPrices { get; set; }

        public string? ApiKey { get; set; }

        public List<StockState> Stocks { get; set; } = [];
    }

    private sealed class StockState
    {
        public string? Symbol { get; set; }

        public decimal? Weight { get; set; }

        public decimal? Price { get; set; }
    }

    private sealed class PriceCacheSnapshot
    {
        public Dictionary<string, CachedPrice> Prices { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class CachedPrice
    {
        public decimal Price { get; set; }

        public DateTimeOffset UpdatedAt { get; set; }
    }

    private sealed record PriceResolutionResult(
        IReadOnlyDictionary<string, decimal> Prices,
        bool UsedCache,
        string Message,
        bool ShowMessage);
}
