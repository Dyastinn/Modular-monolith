// Three looks: reader (the default), light and dark. The choice is kept in this browser and applied before the page is
// drawn, so the wrong colors never flash. Blazor reads and sets it through window.yasdaTheme.
window.yasdaTheme = {
    get: function () {
        var theme = null;
        try { theme = localStorage.getItem("yasda-theme"); } catch (e) { }
        if (theme === "light" || theme === "dark") return theme;
        return "reader";
    },

    set: function (theme) {
        try { localStorage.setItem("yasda-theme", theme); } catch (e) { }
        window.yasdaTheme.apply(theme);
    },

    apply: function (theme) {
        if (theme === "light" || theme === "dark") {
            document.documentElement.setAttribute("data-theme", theme);
        } else {
            document.documentElement.removeAttribute("data-theme");
        }
    }
};

window.yasdaTheme.apply(window.yasdaTheme.get());
