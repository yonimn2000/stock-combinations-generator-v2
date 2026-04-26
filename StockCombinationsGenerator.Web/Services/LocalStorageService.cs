using Microsoft.JSInterop;

namespace StockCombinationsGenerator.Web.Services;

public sealed class LocalStorageService(IJSRuntime jsRuntime)
{
    public ValueTask<string?> GetItemAsync(string key)
        => jsRuntime.InvokeAsync<string?>("stockCombinationsStorage.get", key);

    public ValueTask SetItemAsync(string key, string value)
        => jsRuntime.InvokeVoidAsync("stockCombinationsStorage.set", key, value);

    public ValueTask RemoveItemAsync(string key)
        => jsRuntime.InvokeVoidAsync("stockCombinationsStorage.remove", key);
}
