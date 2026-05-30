window.stockCombinationsStorage = {
    get: function (key) {
        return window.localStorage.getItem(key);
    },
    set: function (key, value) {
        window.localStorage.setItem(key, value);
    },
    remove: function (key) {
        window.localStorage.removeItem(key);
    }
};

window.stockCombinationsUi = {
    themeKey: "stock-combinations-generator.theme",
    getSystemTheme: function () {
        return window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches
            ? "dark"
            : "light";
    },
    getTheme: function () {
        return window.localStorage.getItem(this.themeKey) || this.getSystemTheme();
    },
    applyTheme: function (theme) {
        document.documentElement.setAttribute("data-bs-theme", theme);
        window.localStorage.setItem(this.themeKey, theme);
        return theme;
    },
    applyStoredTheme: function () {
        return this.applyTheme(this.getTheme());
    },
    toggleTheme: function () {
        return this.applyTheme(this.getTheme() === "dark" ? "light" : "dark");
    },
    isOnline: function () {
        return window.navigator.onLine;
    },
    confirm: function (message) {
        return window.confirm(message);
    },
    focusTicker: function (entryId) {
        var input = document.querySelector('[data-entry-id="' + entryId + '"]');
        if (!input) {
            return;
        }

        input.focus({ preventScroll: true });
        if (typeof input.select === "function") {
            input.select();
        }
    }
};
