# Stock Combinations Generator v2

Stock Combinations Generator is a Blazor WebAssembly app for finding stock share-count combinations that stay close to a cash target or a set of target portfolio weights.

**Try it [here](https://stocks.yman.dev)!**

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
  - `Finnhub` is available when you provide an API key. The key stays on your machine and is only sent to Finnhub.
  - You can get a Finnhub key here: [finnhub.io/register/free](https://finnhub.io/register/free)
- Cached prices:
  - The app stores previously fetched prices in local storage.
  - If you go offline later, cached Finnhub prices can still be used for the same symbols.
- Offline workflow:
  - If you are offline and cached prices exist, the app can keep working with those cached values.
  - If you are offline and no cached prices exist, the app switches you to manual entry so you can keep working.

## Project Structure

- `StockCombinationsGenerator.Web`
  - The Blazor WebAssembly frontend, local storage integration, theme handling, and UI workflow
- `StockCombinationsGenerator`
  - The reusable stock-combination engine and online price provider integrations

## Screenshots

### Leftover Mode

![screenshot1](media/screenshotA.png)

![screenshot2](media/screenshotB.png)

### Weight Mode

![screenshot1](media/screenshotA-weighted.png)

![screenshot2](media/screenshotB-weighted.png)
