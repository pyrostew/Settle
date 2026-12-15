using System.Text.Json;
using Microsoft.JSInterop;
using ReceiptSplitter.Core;

namespace ReceiptSplitter.Web.Services;

/// <summary>Holds the bill being split and persists it to the browser's localStorage.</summary>
public sealed class BillStore(IJSRuntime js)
{
    private const string StorageKey = "receipt-splitter.bill.v1";

    public Bill Bill { get; private set; } = new();

    public bool IsLoaded { get; private set; }

    public event Action? Changed;

    public async Task LoadAsync()
    {
        if (IsLoaded)
        {
            return;
        }

        try
        {
            var json = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            if (!string.IsNullOrWhiteSpace(json))
            {
                Bill = JsonSerializer.Deserialize(json, BillJsonContext.Default.Bill) ?? new Bill();
            }
        }
        catch (JsonException)
        {
            // Saved data from an incompatible version; start afresh.
            Bill = new Bill();
        }

        IsLoaded = true;
        Changed?.Invoke();
    }

    public async Task SaveAsync()
    {
        Changed?.Invoke();
        var json = JsonSerializer.Serialize(Bill, BillJsonContext.Default.Bill);
        await js.InvokeVoidAsync("localStorage.setItem", StorageKey, json);
    }

    public async Task ResetAsync()
    {
        Bill = new Bill { CurrencySymbol = Bill.CurrencySymbol };
        await SaveAsync();
    }

    public string Format(decimal amount) => Money.Format(amount, Bill.CurrencySymbol);
}
