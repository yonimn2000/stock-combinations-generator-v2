# Stock Combinations Generator

Stock Combinations Generator is a Blazor WebAssembly app for finding stock share-count combinations that stay close to a cash target or a set of target portfolio weights.

This is my first almost fully AI generated project, built with Codex and based on my older project: [yonimn2000/stock-combinations-generator](https://github.com/yonimn2000/stock-combinations-generator).

## What The App Does

- Lets you enter a trade budget, a stock list, an optional target weight for each stock, a global threshold, and how many results you want to keep.
- Supports two search modes:
  - leftover mode, where the threshold means the maximum cash left unused
  - weight mode, where the threshold means the maximum total deviation from the target weights
- Searches combinations progressively and keeps the best matches found so far.
- Uses a randomized search order so useful results can appear early instead of waiting for a full sequential scan.
- Lets you pause the search and keep the partial results already found.
- Lets you increase the requested result count and continue searching for more matches.

## Pricing Features

- Manual prices:
  - Enable `Use manual prices` and type prices directly into the setup table.
  - Updating a manual price immediately reprices the current results without regenerating combinations.
- Live prices:
  - `Finnhub` is available when you provide an API key.
  - You can get a Finnhub key here: [finnhub.io/register/free](https://finnhub.io/register/free)
- Cached prices:
  - The app stores previously fetched prices in local storage.
  - If you go offline later, cached Finnhub prices can still be used for the same symbols.
- Offline workflow:
  - If you are offline and cached prices exist, the app can keep working with those cached values.
  - If you are offline and no cached prices exist, the app switches you to manual entry so you can keep working.

## UI Features

- Navbar layout with logo instead of a large home-page hero card
- Dark mode toggle in the navbar with saved preference
- Equal weight distribution button with two decimal places and remainder assigned to the last row
- Clear weights button
- Reset-all button with confirmation prompt
- Weight total warning that only appears when the configured total is not exactly `100%`
- Subtle footer build metadata with the current app version and build date
- Updated loading splash with the logo
- Debounced price refresh button to prevent repeated clicks

## PWA And Caching Notes

- The app includes a manifest and service worker for install/offline support.
- Static shell assets such as the manifest and icons are fingerprinted so deployments are less likely to get stuck on stale browser caches.
- Live price caches and setup state are stored in the browser using local storage.

## Project Structure

- `StockCombinationsGenerator.Web`
  - The Blazor WebAssembly frontend, local storage integration, theme handling, and UI workflow
- `StockCombinationsGenerator`
  - The reusable stock-combination engine and online price provider integrations

## Running Locally

```powershell
dotnet run --project .\StockCombinationsGenerator.Web\StockCombinationsGenerator.Web.csproj
```

Then open the local URL shown by `dotnet run`.

## Docker

Build the container image:

```powershell
docker build -t stock-combinations-generator-web -f .\StockCombinationsGenerator.Web\Dockerfile .
```

Run the container:

```powershell
docker run --rm -p 8080:80 stock-combinations-generator-web
```

Then open [http://localhost:8080](http://localhost:8080).

## Notes For Future Maintenance

- The combination engine is now stateful and resumable, so the UI can continue a search instead of starting over every time.
- Price changes intentionally reprice current results without silently regenerating quantities.
- Symbol, weight, threshold, mode, and cash changes invalidate the current search so the next generate action starts from a clean setup.

## Screenshots

![screenshot1](media/screenshotA.png)

![screenshot2](media/screenshotB.png)
