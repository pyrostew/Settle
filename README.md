# Settle

*Split the bill, fairly.*

Settle is a Blazor WebAssembly app for splitting restaurant bills. Take a photo of the receipt, check the items it finds, tap who had what, and it works out what everyone owes, including service charges, tips, tax and discounts. It's built to be hosted on **Azure Static Web Apps**.

## Features

- **Scan receipts in the browser.** OCR runs on the device with [Tesseract.js](https://github.com/naptha/tesseract.js), so the photo never leaves the phone and there's no backend. The image is converted to greyscale and contrast-stretched first, which helps with faded thermal paper.
- **Receipt parsing.** Finds item lines (including quantities like `2 Pint Lager` or `Ribeye x2`), the subtotal and total, plus service, tip, tax and discount lines. It works out which extras were added on top of the item prices. For example, "VAT included" lines are ignored, while US sales tax is kept when it's needed to reach the total.
- **Editable items and extras.** You can fix anything OCR got wrong, add items by hand, and split a multi-quantity line (for example "3 Lager") into separate items that can go to different people.
- **Flexible splitting.** Each item can go to one or more people, and shared items are split equally. Extras can be fixed amounts or percentages, and they're shared either in proportion to what each person ordered or equally.
- **Exact totals.** Pennies are allocated with the largest-remainder method, so everyone's shares always add up to the bill total exactly.
- **Who owes whom.** Pick who paid and the app shows what everyone owes them. You can copy a text summary to paste into a group chat.
- **Saved automatically.** The bill is kept in `localStorage`, so a page refresh doesn't lose your work.
- **Checks against the receipt.** If the items don't add up to the receipt total, you get a warning.

## Project layout

```
ReceiptSplitter/
├── .github/workflows/azure-static-web-apps.yml   CI: test, publish, deploy to Azure SWA
├── global.json                                   .NET 10 SDK (rolls forward to latest feature band)
├── ReceiptSplitter.slnx
├── src/
│   ├── ReceiptSplitter.Core/     Domain logic (no UI): models, ReceiptParser, BillCalculator, Money
│   └── ReceiptSplitter.Web/      Blazor WASM standalone app
│       ├── Components/           ScanStep, ItemsStep, SplitStep, SummaryStep
│       ├── Pages/Home.razor      Step navigation
│       ├── Services/             BillStore (localStorage), OcrService (JS interop)
│       └── wwwroot/
│           ├── js/receiptOcr.js            Tesseract.js loader, image preprocessing, OCR
│           └── staticwebapp.config.json    SWA routing fallback, headers, MIME types
└── tests/ReceiptSplitter.Tests/  xUnit tests for parser, calculator and rounding
```

## Run locally

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet run --project src/ReceiptSplitter.Web
dotnet test
```

On a phone, the **Take photo** button opens the rear camera directly. **Choose image** opens the photo library instead.

## Deploy to Azure Static Web Apps

The workflow in [.github/workflows/azure-static-web-apps.yml](.github/workflows/azure-static-web-apps.yml) runs the tests, publishes the app with `dotnet publish`, and uploads `artifacts/publish/wwwroot` to Azure on every push to `main`. The app is built with `dotnet publish` rather than by the SWA build service, which keeps the .NET version under our control. Pull requests get their own staging environments, which are removed when the PR is closed.

The deployment token is read from the repository secret `AZURE_STATIC_WEB_APPS_API_TOKEN_PROUD_BAY_03CD8FD03`. Azure created this secret when the Static Web App was linked to this repository.

If you link the repository to a new Static Web App:

1. Azure commits its own workflow file (`azure-static-web-apps-<name>.yml`) and creates a matching secret. Delete that workflow file, because its default build settings can't build this repository.
2. In our workflow, change the secret name to the one Azure created. Both the `Deploy` step and the `close_pull_request` job use it.

If you create the Static Web App without linking it (deployment source *Other*), copy the deployment token yourself. You can get it from the portal (*Manage deployment token*) or with `az staticwebapp secrets list --name <app> --query "properties.apiKey" -o tsv`. Add it as a repository secret, then update the secret name in the workflow to match.

To deploy by hand without GitHub, publish first and then upload the output with the [SWA CLI](https://aka.ms/swa/cli-local-development):

```powershell
dotnet publish src/ReceiptSplitter.Web -c Release -o artifacts/publish
swa deploy artifacts/publish/wwwroot --deployment-token <token> --env production
```

## Notes and limitations

- **OCR needs a network connection the first time it runs.** The Tesseract engine and the English language data (a few MB in total) are downloaded from jsDelivr and then cached by the browser. The main script is pinned to a specific version and checked with Subresource Integrity.
- **OCR quality depends on the photo.** Flat, well-lit, straight-on shots work best. You can edit the recognised text before the items are read from it, and you can always edit the items afterwards.
- **The parser looks for English keywords** (total, service, VAT/tax, discount and so on). It accepts both `12.50` and `12,50` as prices, as well as £, $ and €.
- **Possible upgrade:** for better accuracy on hard-to-read receipts, add an Azure Functions API (Static Web Apps managed functions) that calls the Azure AI Document Intelligence prebuilt receipt model, and use the existing parser as the offline fallback.
