// The editor for an article's body, made with Quill (wwwroot/lib/quill). Blazor draws the field and its buttons once; Quill owns
// what is typed in the box. Blazor is told after every change, so the page always holds the current text.
//
// This is a module that RichTextField imports, so a page without an editor never downloads it, or Quill. Quill's stylesheet and
// script are fetched the first time an editor is made, and only once.
let quillLoaded;

function loadQuill() {
    if (quillLoaded) return quillLoaded;

    quillLoaded = new Promise(function (done, failed) {
        const style = document.createElement("link");
        style.rel = "stylesheet";
        style.href = "lib/quill/quill.snow.css";
        document.head.prepend(style);   // first, so that app.css, which adjusts Quill's look, wins where both set the same thing

        const script = document.createElement("script");
        script.src = "lib/quill/quill.js";
        script.onload = done;
        script.onerror = function () { failed(new Error("Quill did not load.")); };
        document.head.appendChild(script);
    });
    return quillLoaded;
}

export async function create(box, toolbar, html, labelId, hintId, required, dotNet) {
    await loadQuill();

    // Quill puts a small picture in every button. Ours carry words (a word works where an icon would need a guess), so we note
    // the words first and put them back after.
    const buttons = toolbar.querySelectorAll("button");
    const words = Array.prototype.map.call(buttons, function (button) { return button.textContent; });

    // Only the formatting the toolbar offers. Nothing with a color, a size, a picture or a font: the page forbids inline style,
    // and the server keeps only this list anyway.
    const quill = new Quill(box, {
        theme: "snow",
        modules: { toolbar: toolbar },
        formats: ["bold", "italic", "link", "header", "list", "blockquote"]
    });

    buttons.forEach(function (button, index) { button.textContent = words[index]; });

    // Headings come in two sizes. A heading pasted from elsewhere (H1, H4 to H6) becomes the nearest of the two.
    const Delta = Quill.import("delta");
    const levels = { H1: 2, H4: 3, H5: 3, H6: 3 };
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
    set(box, html);

    quill.on("text-change", function (delta, oldDelta, source) {
        if (source === "user") dotNet.invokeMethodAsync("Changed", quill.getSemanticHTML());
    });
}

// Shows this text. Silent: showing text is not an edit, so Blazor is not told.
export function set(box, html) {
    const quill = box.quill;
    quill.setContents(quill.clipboard.convert({ html: html }), "silent");
}
