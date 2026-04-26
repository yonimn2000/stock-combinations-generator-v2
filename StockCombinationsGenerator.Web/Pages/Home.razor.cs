using Microsoft.AspNetCore.Components;
using StockCombinationsGenerator.Web.Models;
using StockCombinationsGenerator.Web.Services;
using System.Text.Json;

namespace StockCombinationsGenerator.Web.Pages;

public partial class Home : ComponentBase
{
    private const string ApiKeyStorageKey = "stock-combinations-generator.api-key";
    private const string TradeSetupStorageKey = "stock-combinations-generator.trade-setup";

    [Inject] private LocalStorageService LocalStorage { get; set; } = default!;
    [Inject] private StockCombinationAppService StockCombinationAppService { get; set; } = default!;

    private readonly List<PortfolioEntry> PortfolioEntries = [new()];
    private CancellationTokenSource? generationCancellationTokenSource;
    private GenerationResultViewModel? result;
    private bool apiKeySaved;
    private bool isRunning;
    private bool showApiKeyModal;
    private string? errorMessage;
    private string? infoMessage;
    private string progressMessage = "Preparing request...";
    private double progressPercent;

    private string ApiKeyInput { get; set; } = string.Empty;
    private decimal Cash { get; set; } = 500m;
    private int MaxResults { get; set; } = 10;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        string? savedSetup = await LocalStorage.GetItemAsync(TradeSetupStorageKey);
        if (!string.IsNullOrWhiteSpace(savedSetup))
        {
            TradeSetupState? tradeSetup = JsonSerializer.Deserialize<TradeSetupState>(savedSetup);
            if (tradeSetup is not null)
            {
                Cash = tradeSetup.Cash > 0 ? tradeSetup.Cash : Cash;
                MaxResults = tradeSetup.MaxResults > 0 ? tradeSetup.MaxResults : MaxResults;
                PortfolioEntries.Clear();

                if (tradeSetup.Stocks.Count > 0)
                {
                    PortfolioEntries.AddRange(tradeSetup.Stocks.Select(stock => new PortfolioEntry
                    {
                        Id = Guid.NewGuid(),
                        Symbol = (stock.Symbol ?? string.Empty).Trim().ToUpperInvariant(),
                        Weight = stock.Weight
                    }));
                }

                if (PortfolioEntries.Count == 0)
                {
                    PortfolioEntries.Add(new PortfolioEntry());
                }
            }
        }

        string? savedKey = await LocalStorage.GetItemAsync(ApiKeyStorageKey);
        if (!string.IsNullOrWhiteSpace(savedKey))
        {
            ApiKeyInput = savedKey;
            apiKeySaved = true;
        }

        await InvokeAsync(StateHasChanged);
    }

    private Task HandleApiKeyChanged(string value)
    {
        ApiKeyInput = value;
        return Task.CompletedTask;
    }

    private async Task HandleCashChanged(decimal value)
    {
        Cash = value;
        await SaveTradeSetupAsync();
    }

    private async Task HandleMaxResultsChanged(int value)
    {
        MaxResults = value;
        await SaveTradeSetupAsync();
    }

    private async Task SaveApiKeyAsync()
    {
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(ApiKeyInput))
        {
            errorMessage = "Enter a Finnhub API key before saving.";
            return;
        }

        ApiKeyInput = ApiKeyInput.Trim();
        await LocalStorage.SetItemAsync(ApiKeyStorageKey, ApiKeyInput);
        apiKeySaved = true;
        infoMessage = null;
        showApiKeyModal = false;
    }

    private async Task DeleteApiKeyAsync()
    {
        await LocalStorage.RemoveItemAsync(ApiKeyStorageKey);
        ApiKeyInput = string.Empty;
        apiKeySaved = false;
        errorMessage = null;
        infoMessage = null;
    }

    private async Task AddPortfolioEntryAsync()
    {
        PortfolioEntries.Add(new PortfolioEntry());
        await SaveTradeSetupAsync();
    }

    private async Task RemovePortfolioEntryAsync(Guid entryId)
    {
        if (PortfolioEntries.Count == 1)
        {
            return;
        }

        PortfolioEntry? entry = PortfolioEntries.FirstOrDefault(x => x.Id == entryId);
        if (entry is not null)
        {
            PortfolioEntries.Remove(entry);
            await SaveTradeSetupAsync();
        }
    }

    private async Task HandlePortfolioChangedAsync()
    {
        foreach (PortfolioEntry entry in PortfolioEntries)
        {
            entry.Symbol = entry.Symbol.Trim().ToUpperInvariant();
        }

        await SaveTradeSetupAsync();
    }

    private void CancelGeneration()
    {
        generationCancellationTokenSource?.Cancel();
        infoMessage = null;
    }

    private async Task GenerateAsync()
    {
        errorMessage = null;
        infoMessage = null;
        result = null;

        GenerationRequest? request = BuildRequest();
        if (request is null)
        {
            return;
        }

        generationCancellationTokenSource?.Cancel();
        generationCancellationTokenSource?.Dispose();
        generationCancellationTokenSource = new CancellationTokenSource();

        isRunning = true;
        progressPercent = 0;
        progressMessage = "Loading current stock prices...";

        try
        {
            result = await StockCombinationAppService.GenerateAsync(
                ApiKeyInput.Trim(),
                request.Cash,
                request.Stocks,
                request.MaxResults,
                progress =>
                {
                    progressPercent = progress.PercentComplete;
                    progressMessage = $"Generating combinations... {progress.ProcessedCombinations:N0} of {progress.TotalCombinations:N0}";
                    _ = InvokeAsync(StateHasChanged);
                },
                generationCancellationTokenSource.Token);

            progressPercent = 1;
            progressMessage = "Finished.";
            infoMessage = null;
        }
        catch (OperationCanceledException)
        {
            infoMessage = null;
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

    private async Task RefreshPricesAsync()
    {
        errorMessage = null;
        infoMessage = null;

        if (result is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(ApiKeyInput))
        {
            errorMessage = "A Finnhub API key is required to refresh live prices.";
            return;
        }

        generationCancellationTokenSource?.Cancel();
        generationCancellationTokenSource?.Dispose();
        generationCancellationTokenSource = new CancellationTokenSource();

        isRunning = true;
        progressPercent = 0;
        progressMessage = "Refreshing live prices...";

        try
        {
            result = await StockCombinationAppService.RefreshPricesAsync(
                ApiKeyInput.Trim(),
                result,
                generationCancellationTokenSource.Token);

            progressPercent = 1;
            progressMessage = "Finished.";
        }
        catch (OperationCanceledException)
        {
            infoMessage = null;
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

    private GenerationRequest? BuildRequest()
    {
        if (string.IsNullOrWhiteSpace(ApiKeyInput))
        {
            errorMessage = "A Finnhub API key is required to fetch live prices.";
            return null;
        }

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

        List<PortfolioEntry> stocks = PortfolioEntries
            .Select(entry => new PortfolioEntry
            {
                Id = entry.Id,
                Symbol = entry.Symbol.Trim().ToUpperInvariant(),
                Weight = entry.Weight
            })
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Symbol))
            .ToList();

        if (stocks.Count == 0)
        {
            errorMessage = "Add at least one stock symbol.";
            return null;
        }

        if (stocks.GroupBy(entry => entry.Symbol).Any(group => group.Count() > 1))
        {
            errorMessage = "Each stock symbol must be unique.";
            return null;
        }

        bool anyWeights = stocks.Any(stock => stock.Weight.HasValue);
        if (stocks.Count == 1)
        {
            stocks[0].Weight = null;
        }
        else if (anyWeights)
        {
            if (stocks.Any(stock => !stock.Weight.HasValue))
            {
                errorMessage = "When using weights, enter a weight for every stock.";
                return null;
            }

            if (stocks.Any(stock => stock.Weight is < 0 or > 100))
            {
                errorMessage = "Weights must be between 0 and 100.";
                return null;
            }

            if (stocks.Sum(stock => stock.Weight ?? 0) != 100)
            {
                errorMessage = "Weights must add up to exactly 100.";
                return null;
            }
        }

        return new GenerationRequest(Cash, MaxResults, stocks);
    }

    private async Task SaveTradeSetupAsync()
    {
        TradeSetupState state = new()
        {
            Cash = Cash,
            MaxResults = MaxResults,
            Stocks = PortfolioEntries
                .Select(entry => new TradeSetupStockState
                {
                    Symbol = entry.Symbol.Trim().ToUpperInvariant(),
                    Weight = entry.Weight
                })
                .ToList()
        };

        await LocalStorage.SetItemAsync(TradeSetupStorageKey, JsonSerializer.Serialize(state));
    }

    private void OpenApiKeyModal() => showApiKeyModal = true;

    private void CloseApiKeyModal() => showApiKeyModal = false;

    private sealed record GenerationRequest(decimal Cash, int MaxResults, IReadOnlyList<PortfolioEntry> Stocks);

    private sealed class TradeSetupState
    {
        public decimal Cash { get; set; }

        public int MaxResults { get; set; }

        public List<TradeSetupStockState> Stocks { get; set; } = new();
    }

    private sealed class TradeSetupStockState
    {
        public string? Symbol { get; set; }

        public int? Weight { get; set; }
    }
}
