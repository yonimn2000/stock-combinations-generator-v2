# Stock Combinations Generator

A simple tool to get the best combinations of stocks such that the least amount of change is left from the trade.

The tool gets the current stock prices using a public API, generates all possible combinations, and lists the best ones.

## Web App

The repository now includes a Blazor WebAssembly single-page app in `StockCombinationsGenerator.Web`.

### Run locally

```powershell
dotnet run --project .\StockCombinationsGenerator.Web\StockCombinationsGenerator.Web.csproj
```

### Docker

Build the container image:

```powershell
docker build -t stock-combinations-generator-web -f .\StockCombinationsGenerator.Web\Dockerfile .
```

Run the container:

```powershell
docker run --rm -p 8080:80 stock-combinations-generator-web
```

Then open `http://localhost:8080`.

## Screenshots

![screenshot1](media/screenshotA.png)

![screenshot2](media/screenshotB.png)
