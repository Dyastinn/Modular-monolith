// The editor for an article's body, made with Quill (wwwroot/lib/quill). Blazor draws the field and its buttons once; Quill owns
// what is typed in the box. Blazor is told after every change, so the page always holds the current text.
window.yasdaEditor = {
    create: function (box, toolbar, html, labelId, hintId, required, dotNet) {
        // Quill puts a small picture in every button. Ours carry words (a word works where an icon would need a guess), so we note
        // the words first and put them back after.
        var buttons = toolbar.querySelectorAll("button");
        var words = Array.prototype.map.call(buttons, function (button) { return button.textContent; });

        // Only the formatting the toolbar offers. Nothing with a color, a size, a picture or a font: the page forbids inline style,
        // and the server keeps only this list anyway.
        var quill = new Quill(box, {
            theme: "snow",
            modules: { toolbar: toolbar },
            formats: ["bold", "italic", "link", "header", "list", "blockquote"]
        });

        buttons.forEach(function (button, index) { button.textContent = words[index]; });

        // Headings come in two sizes. A heading pasted from elsewhere (H1, H4 to H6) becomes the nearest of the two.
        var Delta = Quill.import("delta");
        var levels = { H1: 2, H4: 3, H5: 3, H6: 3 };
        Object.keys(levels).forEach(function (tag) {
            quill.clipboard.addMatcher(tag, function (node, delta) {
                return delta.compose(new Delta().retain(delta.length(), { header: levels[tag] }));
            });
        });

        // The box is a contenteditable element, so a screen reader needs to be told what it is and what it is called.
        quill.root.setAttribute("role", "textbox");
        quill.root.setAttribute("aria-multiline", "true");
        quill.root.setAttribute("aria-labelledby", labelId);
        quill.root.setAttribute("aria-describedby", hintId);
        if (required) quill.root.setAttribute("aria-required", "true");

        box.quill = quill;
        window.yasdaEditor.set(box, html);

        quill.on("text-change", function (delta, oldDelta, source) {
            if (source === "user") dotNet.invokeMethodAsync("Changed", quill.getSemanticHTML());
        });
    },

    // Shows this text. Silent: showing text is not an edit, so Blazor is not told.
    set: function (box, html) {
        var quill = box.quill;
        quill.setContents(quill.clipboard.convert({ html: html }), "silent");
    }
};
