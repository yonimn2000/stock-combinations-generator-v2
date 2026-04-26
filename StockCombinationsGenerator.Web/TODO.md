* Use navbar style for the heading instead of the home page top card. Include logo.
* Add dark mode toggle to navbar. Store state in storage.
* Show current total weight.
* Add button to distribute weights equally. Use up to two decimal spots. If not evenly divisible, add the remainder to the last weight. Similarly, a button to clear weights.
* Update splash screen to include the logo.
* Allow user to input stock prices manually. Use a checkbox in the setup that specifies whether to use user data or API data, if API key is set. Updating price values will refresh calculation prices but will not regenerate results. Once this is done, no need to show stock prices in summary. Just use a disabled input with the current prices in the setup if using API.
* Update README.md with all the features and what you see needed. Please do say that this is my first almost fully AI generated project based on my old project at https://github.com/yonimn2000/stock-combinations-generator
* Instead of Cancel calulation, use Pause. This will display whatever results were calculated so far.
* Now that you understand what the app should do, perform a complete overhaul of the generator to optimize, cleanup code, and to try selecting combinations at random instead of sequentially. This will allow the UI to be updated with whatever results are currently available.
* Allow specifying a single global threshold of how close I want the results to be to my targets which will depend on whether using weights or just the leftover amount. When reaching the requested amount of results, stop the calculation. Allow the user to increase the results amount which will keep calculating.