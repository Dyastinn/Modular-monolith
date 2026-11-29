// Shows or hides a <dialog> element. showModal makes the rest of the page unusable and keeps Tab inside the popup; the browser
// closes it on Escape, and tells the page with a "cancel" event.
window.yasdaDialog = {
    show: function (popup, shouldBeOpen) {
        if (shouldBeOpen && !popup.open) popup.showModal();
        if (!shouldBeOpen && popup.open) popup.close();
    }
};
