---
paths:
  - "**/*.razor"
  - "**/*.css"
  - "course-validation/business/src/Yasda.Web/**"
  - "course-validation/business/tests/Yasda.Web.UiTests/**"
---

# Screen rules (plain Blazor + DESIGN.md)

Read this and [DESIGN.md](../../DESIGN.md) before writing or changing any `.razor` or `.css` file, in the
reference build **or inside a lesson**. DESIGN.md says how a page looks; this file says how it's built.
Decided 2026-11-19 (user): **no component library**. MudBlazor was removed with the ERP.

## The look

- **Plain HTML, styled by one file:** `Yasda.Web/wwwroot/css/app.css`. Its `:root` tokens are DESIGN.md §2, and
  nothing else defines a color, font, gap, radius or shadow. No inline `style=` (the CSP has no
  `'unsafe-inline'`), no CSS framework, no icon font. Colors come from the three themes (reader, light, dark) in `app.css`, chosen with the Theme select on Settings; a new color is a token in all three.
- **If HTML has an element for it, use that element:** `<h1>`, `<nav>`, `<table>`, `<hr>`, `<label>`, `<button>`,
  `<a>`. A `<div>` only to group fields or actions (`.field`, `.actions`, `.search`, `.table-box`).
- **Every page reads correctly with CSS switched off**: order the markup the way it should read.
- Emphasis is `<strong>`. A status is a word, bold when it needs attention, never a colored badge.
- **Packages:** none for the UI. Microsoft's own Blazor packages only. QuickGrid is allowed (user, 2026-11-19)
  but not used: lists are plain tables with link-based sort and paging (below).

## Layout

- `MainLayout` draws DESIGN.md §3's shell: a side column on the left (32px logo and name, then the `Main` nav, ending with
  Change password and Sign out) and `<main>` with the page beside it; one column on a narrow screen.
- Navigation is one list of `NavItem`s, a link per line (`NavMenu`): a link, or bold text with `aria-current="page"` for the page
  you're on. Everything a person can set up is one entry, **Settings** (for everyone: the theme; for team leads and admins: the rest), whose page lists each setting with its current value; a new setting gets a line there, not a menu link. No app bar, drawer, collapsing menu, tabs, hamburger or tooltip.
- Every page starts with `PageHeader`: the trail (a page under a list), the `<h1>` (with its count on a List page), then a description (a Detail
  page's facts line, a Form page's one sentence on what happens after submit), then the page's actions.
- Shared pieces: `TableBox` (the named, scrollable region round every table), `TimeAgo` (relative times in
  `<time>`), `PriorityText` (DESIGN.md §5.2; `Critical` is the one in color).
- Keep the code plain: a beginner reads it. Sequential `await`s, `if`/`else`, plain null checks; parallel calls
  only when they really matter.
  What is allowed and banned is listed once, in CLAUDE.md §5 "Write plain, boring code" (user, 2026-11-20).
- A detail page's trail goes back to its list as it was left: `ListMemory.Last("users")`; the list calls
  `Memory.Remember(...)` when it loads.

## Forms

- `EditForm` + Blazor's own inputs (`InputText`, `InputSelect`, `InputCheckbox`), each in a `.field` with its
  `<label for>` **above** it. A hint is a `.hint` span linked by `aria-describedby`. A checkbox and its label sit side
  by side in a `.check`.
- Passwords use `PasswordField` (a Show/Hide button whose accessible name names the field).
- Submit buttons are `type="submit"` and `disabled="@Api.Busy"` while a change is on its way.
- A form with unsaved changes asks before it's left: `NavigationLock` + `UnsavedChanges.ConfirmLeave` (the
  browser's own confirm box).

## Lists

- A list is a `<table>` inside `TableBox` (it scrolls sideways on a phone; the page never does), with `<th
  scope="col">`, the subject or name cell as the link. Empty: a sentence saying what to do next ("No users match.
  Clear filters or add a new user."), not an empty table.
- Filters: native fields, "Apply" (a pure search says "Search") and a "Clear" link; active filters are summed up
  as text above the table ("Showing: Open, High. Clear filters").
- **The list's state lives in the address**: search, filters, `sort`, `desc`, `page`, read with
  `[SupplyParameterFromQuery]` and loaded in `OnParametersSetAsync`. A search is a form whose submit navigates to
  the new address with `page` cleared.
- **Sorting is on the server**: each sortable column is a `SortHeader` (a link that sets `?sort=`, then
  `&desc=true`). The API checks the name with `ValidSort` against an allow-list of the columns' JSON names; the
  SQL function orders with one `CASE` per column and direction, never text built into SQL. A log or a document's
  lines have no sort headers.
- Paging is the `Pager` component: Previous · Page n of m · Next, as links. A list shows it **above and below** the table (`Place="above"` for the first), each named for screen readers.
- A list of words (tags) is `TagField`: each word a removable item, one box to add the next (Enter, a comma or Add tag), the words already in use offered in a `<datalist>`. Never one text box of comma-separated words.
- A required field needs only the `required` attribute: the stylesheet draws the red `*` from it. Never write the star in a label, and never write "(optional)".

## Messages and confirmations

Decided 2026-11-29 (user, replacing "no modal dialogs"): changes ask first and report back in popups, like SweetAlert, built with the
browser's own `<dialog>` and no library.

- **Every button that changes data asks first**: `await Dialogs.Confirm(title, consequence, yesLabel)` at the top of the handler,
  `if (!...) return;`. The title names the record and the action ("Disable Nina Lopez?"), the second line says what follows, the main
  button is a verb ("Disable", never "Yes") and has the focus, so Enter answers; Escape or Cancel says no. A form that is already a
  question with a reason field (send an article back, cancel a ticket) needs no second popup. Not asked: sign in and out, and what
  changes nothing in the database (adding a tag to the list before the article is saved).
- **Every change reports back** in a popup (`DialogHost`, fed by `Notices`) with one of three headings: **Success**, **Warning** (it did
  not happen, or only partly, and the person can fix it: "Priority is already High", a 403 or 429) or **Error** (with its code, linked
  to the page that explains it). The OK button has the focus, so Enter closes it. A message survives the navigation a save makes by
  itself and is dropped when the person follows a link.
- No inline "Are you sure?" blocks and no "Not yet" buttons: the popup replaces them. Editing a record is its own page.

## Browser tests

- Find things by **role and name** and check with Playwright's `Expect`. A question is a `dialog`, a result an `alertdialog`; `Confirm(page)` presses Enter on the question, and the next action closes a result. Never CSS classes, `WaitForTimeout`,
  `NetworkIdle`, or read-once checks.
- Each person gets their own browser context. A failed test keeps a trace.
- If a control can't be found by role, fix its accessibility (a `<label>`, `aria-label`), don't reach for CSS.
- Run the app for browser tests with `RateLimiting__AuthRequestsPerMinute` raised (every test signs in).
