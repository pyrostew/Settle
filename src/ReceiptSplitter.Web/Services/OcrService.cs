using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace ReceiptSplitter.Web.Services;

/// <summary>Wraps the receiptOcr.js module, which runs Tesseract.js OCR in the browser.</summary>
public sealed class OcrService(IJSRuntime js) : IAsyncDisposable
{
    private static readonly TimeSpan RecognitionTimeout = TimeSpan.FromMinutes(5);
    private IJSObjectReference? module;

    public async Task<string?> CreatePreviewAsync(ElementReference fileInput)
    {
        var m = await GetModuleAsync();
        return await m.InvokeAsync<string?>("createPreview", fileInput);
    }

    public async Task<string> RecognizeAsync(ElementReference fileInput, Func<string, double, Task> onProgress)
    {
        var m = await GetModuleAsync();
        using var callback = DotNetObjectReference.Create(new ProgressCallback(onProgress));
        return await m.InvokeAsync<string>("recognize", RecognitionTimeout, fileInput, callback);
    }

    public async Task CopyTextAsync(string text)
    {
        var m = await GetModuleAsync();
        await m.InvokeVoidAsync("copyText", text);
    }

    public async ValueTask DisposeAsync()
    {
        if (module is not null)
        {
            await module.DisposeAsync();
        }
    }

    private async Task<IJSObjectReference> GetModuleAsync() =>
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/receiptOcr.js");

    public sealed class ProgressCallback(Func<string, double, Task> handler)
    {
        [JSInvokable]
        public Task ReportProgress(string status, double progress) => handler(status, progress);
    }
}
