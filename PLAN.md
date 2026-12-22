# DbCompare: Plan

A local web tool that compares two SQL Server databases (**Alpha** and **Beta**), shows the differences and generates SQL scripts from them.

**Guiding rules**
1. **Simplest thing that works.** One project, clear folders, small files with one job each. No extra layers, no interfaces with a single implementation, no logging, no automated tests.
2. **Don't reinvent the wheel.** Use a library when it replaces real work. Don't add one to save a few lines.
3. If a step seems to need more than this plan describes, stop and ask instead of adding it.

**Status:** not started. Waiting for the Claude Design output (section 2).

---

## 1. Stack

One **.NET 10 Blazor Web App** using interactive server rendering. The page and the database code are both C# in one project, so there is no separate frontend, no API to design and no JavaScript build.

| Package | Version checked | What it saves us from writing |
|---|---|---|
| **Microsoft.SqlServer.DacFx** | 170.6.60 | Structure compare, `CREATE` scripts and the structure sync script. It is Microsoft's own schema compare engine. |
| **BlazorMonaco** | 3.5.0 | The code diff (side by side or inline) and the SQL preview, with line numbers, colours and dark theme. It is the VS Code editor as a component. |
| **Dapper** | 2.1.100 | Turning the few catalog queries into C# objects |

Already included, so no package needed:
- **`SqlConnectionStringBuilder`** converts between a pasted string and the form.
- **ScriptDom** (comes with DacFx) reads SQL code properly, so there is no hand-written SQL parsing.
- **`Microsoft.Data.SqlClient`** comes with DacFx. Don't add it separately, so the versions can't clash.
- **`<Virtualize>`** (Blazor) keeps long lists fast.
- **`<dialog>`** (HTML) handles modals.

**Not used:** a component library such as MudBlazor. The look comes from Claude Design, and overriding another library's look would be extra work.

**Written by hand:** the data compare and the data scripts, because DacFx compares structure only.

### Structure

```
DbCompare/
 ├─ DbCompare.csproj
 ├─ Program.cs                  startup, plus one endpoint to download a script
 ├─ Components/
 │   ├─ App.razor, Routes.razor, _Imports.razor
 │   ├─ Layout/MainLayout.razor header and theme toggle
 │   ├─ Pages/Compare.razor     the main screen, puts the parts together
 │   └─ Parts/
 │       ├─ ConnectionCard      used twice: Alpha and Beta
 │       ├─ CompareOptionsBar   what to compare, Compare / Refresh / Cancel, progress
 │       ├─ TablePicker         modal
 │       ├─ ResultSummary       banner and status counters
 │       ├─ ObjectList          search, filter, tick
 │       ├─ CodeDiff            wraps the Monaco diff editor
 │       ├─ TableDetails        column grid + CodeDiff
 │       ├─ DataDetails         differing rows
 │       └─ ScriptDialog        modal
 ├─ Models/                     options and result records
 ├─ Services/
 │   ├─ Database.cs             connection test, table list, columns and keys
 │   ├─ StructureCompare.cs     calls DacFx
 │   ├─ DataCompare.cs          row walking
 │   ├─ ScriptWriter.cs         all script types
 │   ├─ CompareJob.cs           runs one comparison in the background
 │   └─ ResultStore.cs          saves and loads results
 ├─ wwwroot/
 │   ├─ app.css                 design variables and shared styles
 │   └─ app.js                  a few lines: cookies, theme, copy
 └─ samples/sample.sql          creates two small test databases
```

Styles for a single part go in its own `.razor.css` file. If the design has more than one page, add one file per page in `Pages/`.

## 2. Before starting

- [ ] **Design:** save the Claude Design output in `design/`. Split its HTML into the parts above and its CSS into `app.css` and the `.razor.css` files. Don't restyle it. If something is missing, reuse the closest existing piece.
- [ ] **A test SQL Server:** none was found on this PC on 22 Dec 2026. Use a dev server, or install SQL Server Express or LocalDB (2016 SP1 or newer). It must allow creating the two sample databases.
- [x] **.NET 10 SDK:** installed (10.0.405).

## 3. Decisions that keep it simple

1. **The connection string is the only truth.** The form just edits that string. Each side is kept in a plain cookie (`alphaConn`, `betaConn`).
2. **One comparison at a time,** run by `CompareJob`, a single shared service. The page listens to it for progress, so reloading the page doesn't lose a running comparison.
3. **One way to load a result.** A finished comparison is saved to its file and then loaded from it. Reopening the page does the same.
4. **Scripts always read the live databases,** never the saved result, so they are never stale or cut short. For structure sync, this means running the DacFx compare again.
5. **Data is compared by reading both tables in key order and walking them together in C#.** No hashing and no second query.
6. **One row-walking function, two uses.** The compare keeps the first 1,000 differences for display. The script writer uses the same function to write *all* of them.
7. **When unsure, say so.** Anything the tool can't handle safely shows **Can't compare** with a reason. It never guesses.

## 4. The screen

The design defines the look. This is the behaviour:

1. **Connections:** paste or form view, and **Test**, which shows the server version, the response time, and a warning if the login lacks `VIEW DEFINITION` (some objects would be hidden). **Swap** exchanges the two sides and flips the shown result without comparing again.
2. **Options:** Structure / Data / Both, object types, and all tables or a picked list.
3. **Actions:** **Compare**, **Refresh** (same options as the shown result), **Cancel**. Ctrl+Enter runs Compare.
4. **Progress:** data shows the current table and "14 of 120". Structure shows only the elapsed time, because DacFx doesn't report a percentage.
5. **Results:** "Last compared" banner, clickable counters for the five statuses (Identical, Only in Alpha, Only in Beta, Different, Can't compare), and a searchable list grouped by type. **Export CSV** exports the list.
6. **Details:**
   - Procedure, view or function: code diff.
   - Table: a column grid with mismatches highlighted, then a code diff of the full definition, which covers keys, indexes and constraints.
   - Data: differing rows with changed cells highlighted.
7. **Scripts:** tick items, **Generate script**, preview, then **Copy** or **Download .sql**. The preview stops at 500 lines, and Copy is disabled when it is cut short.
8. **Theme:** light or dark, remembered. Monaco uses its built-in light and dark themes to match.

**Saved results** go in `App_Data/results/` as one JSON file per database pair:
- The file name is a hash of the two `server/database` names, sorted, so a swapped pair finds the same file. The page then flips it if needed.
- Passwords are never saved in it. Row values are, so `App_Data/` goes in `.gitignore`.

**Generated scripts** go in `App_Data/scripts/` under a random ID, and are deleted at the next start.

## 5. Structure compare (DacFx)

- Run `SchemaComparison` with Alpha as source and Beta as target. `Compare(CancellationToken)` gives us Cancel.
- `Differences` gives the items that are Different or only on one side. `GetDiffEntrySourceScript` and `GetDiffEntryTargetScript` give the code to display.
- **Identical** items are the objects in `SourceModel` that aren't in `Differences`.
- Show only tables, views, procedures and functions. Changes to keys, indexes and constraints count as changes to their table.
- **Options to turn on:** ignore comments, whitespace, keyword casing, column order, column collation, permissions and extended properties. Keep `DropObjectsNotInSource` on while comparing, so objects only in Beta are reported.
- **Extra check for code:** DacFx has open issues around comments, and it ignores letter case only for keywords. So when it reports a procedure, view or function as different, compare both sides' ScriptDom tokens, skipping comments and whitespace and ignoring case except inside quotes. If they match, mark it **Identical**.
- If DacFx reports errors, show its message. If one object can't be read (for example, encrypted code), mark it **Can't compare**.
- The column grid uses a Dapper query on `sys.columns`, which the data compare needs too.

## 6. Data compare (our code)

- Needs the table on both sides with the same primary key columns. Otherwise: **Can't compare**, with the reason.
- `SELECT … ORDER BY <key>` on both sides, read as streams, so memory use stays small for any table size.
- Compares only columns that exist on both sides with the same type. `rowversion` and computed columns are skipped. Skipped columns are listed in the details.
- Read values with `GetSqlValue`, which keeps full decimal precision and sorts GUIDs the way SQL Server does.
- Select `xml` columns as `nvarchar(max)`, and `geography`, `geometry` and `hierarchyid` columns as `varbinary(max)`.
- **Text keys** are cast to `nvarchar`, sorted with `COLLATE Latin1_General_BIN2` and compared in C# with `string.CompareOrdinal`, so both sides line up whatever their collations.
- **Safety check:** if a key ever arrives out of order, stop that table and mark it **Can't compare**. This prevents silently wrong results.
- An error on one table marks that table and the run continues. A lost connection stops the run.
- Long values are cut to 500 characters in the saved result. Changed cells are flagged before cutting.
- Data queries use `CommandTimeout = 0`. On cancel, call `command.Cancel()` before closing the reader, or closing waits for the remaining rows.

## 7. Scripts

The user picks the source side (Alpha or Beta) for every script type.

| Type | How it's made |
|---|---|
| **Create table** | The table's script from DacFx |
| **Create or alter** | The code from DacFx, with its first `CREATE` changed to `CREATE OR ALTER` using ScriptDom |
| **Insert data** | Our code: all rows, 1,000 per `INSERT`, with `IDENTITY_INSERT` when needed |
| **Sync structure** | DacFx `GenerateScript` |
| **Sync data** | Our code, using the row-walking function |

In the script window, **Sync** makes one script for ticked structure items and one for ticked data items. If both are ticked, they are two files, to be run in order: `1-structure.sql`, then `2-data.sql`.

### Sync structure
- Run the DacFx compare with the source and target chosen by the user, `Exclude` everything not ticked, then generate.
- Some objects depend on others, so DacFx may refuse to leave one out. List any extra objects at the top of the script.
- Turn on `IncludeTransactionalScripts`, so a failure undoes everything. Turn off the options that script database settings.
- **Include drops & deletes not ticked:** leave out dropped objects and any table that would lose a column, and name them in a comment at the top. Keep `BlockOnPossibleDataLoss` on, so the script stops rather than lose data.
- **Ticked:** include them, and turn `BlockOnPossibleDataLoss` off.
- The script must be run with `sqlcmd` or in SSMS with **SQLCMD Mode** on. Say so next to the Download button.

### Sync data
- Order: deletes, updates, inserts. Deletes are written only with **Include drops & deletes**. Without it, a comment gives the number of rows left in place.
- Foreign keys on the changed tables are switched off during the changes, then switched back on `WITH CHECK`.
- It starts with `SET XACT_ABORT ON` and `BEGIN TRAN`. `GO` lets later batches run after a failure, so every batch is followed by this check:

```sql
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0
BEGIN
    IF @@TRANCOUNT > 0 ROLLBACK;
    SET NOEXEC ON;   -- skip everything that follows
END
GO
```

- It ends with `COMMIT`, `GO`, `SET NOEXEC OFF`.
- **Values:** `N'…'` with quotes doubled, ISO dates, `0x…` for binary, `NULL`, and culture-invariant numbers. Names are written `[quoted]`, with `]` doubled.

## 8. Steps

Do them in order. Each step ends with a working page. Check "Done when" by hand, then commit.

### Step 1: App and connections
- Create the project, packages, `.gitignore`, layout, theme and design styles. Listen on `localhost` only.
- Build `ConnectionCard` (paste, form, Test), the cookies and Swap.
- Write `sample.sql`: databases `CompareAlpha` and `CompareBeta`, with at least one case for every rule in sections 5 and 6.

**Done when:** both sample databases test green, a wrong password shows a clear error, and connections survive a reload.

### Step 2: Structure compare
- **First, a short check of DacFx** on the sample databases, before building any screen:
  - a comment-only change counts as identical after the token check
  - auto-named constraints aren't reported as differences
  - table scripts include keys, indexes and constraints
  - an encrypted procedure doesn't stop the whole comparison

  If one of these fails and has no small fix, stop and report it.
- Then build `StructureCompare`, `CompareJob`, `ResultStore`, the summary, list, code diff and table details.

**Done when:** every structure case in `sample.sql` shows the expected status, Cancel works, and a reload or swap shows the saved result.

### Step 3: Structure scripts
- Build `ScriptDialog` with Create table, Create or alter and Sync structure, plus preview, copy and download.

**Done when:** running the sync script (with drops) on `CompareBeta` and comparing again shows no structure differences, a run without drops removes nothing, and a deliberately broken script changes nothing.

### Step 4: Data compare
- Build the table picker, `DataCompare` and the data details.

**Done when:** every data case shows the expected counts, a table with over 1,000 differences shows the capped note with the true total, and Cancel stops a large table within a few seconds.

### Step 5: Data scripts
- Build Insert data and Sync data, using the function from step 4.

**Done when:** syncing data (with deletes) and comparing again shows no data differences, including the table with over 1,000.

### Step 6: Finish
- Add Export CSV, Ctrl+Enter, and any empty or error states still missing from the design.
- Try it on a real pair of databases, comparing only.

**Done when:** the real comparison finishes and a few differences checked by hand are correct.

## 9. Limits

- **SQL Server 2016 SP1 or newer** (needed for `CREATE OR ALTER`).
- **Localhost only.** Passwords sit unencrypted in cookies, and other web apps on `localhost` can receive them too.
- **Read-only.** The tool never runs the scripts it generates, and never calls DacFx's `PublishChanges…` methods. Review scripts before running them.
- **Structure compare reads the whole schema,** even when few items are ticked, so large databases may take a while.
- **Data compare reads every row** of the chosen tables over the network. For very large tables, pick only those you need. If that proves too slow in real use, add a hash check then, not before.
- **Live databases:** rows changed during a comparison may show as differences.
- **Not shown or synced on their own:** triggers, permissions, users, sequences, synonyms and user-defined types.
- **Triggers on the target still fire** when a data sync script changes rows.
- **Not included:** history, saved profiles and ignore-rule settings.

---

## Appendix A: Follow-up for Claude Design

If you already gave Claude Design the earlier prompt, paste this as a follow-up message. For a fresh start, paste Appendix B first, then this.

```markdown
Some updates to the DbCompare design:
1. The "one HTML page, one CSS file, vanilla JavaScript" rule no longer applies. The app will be built with Blazor from small reusable components. Please deliver clean HTML and CSS organised per component, with shared CSS variables for colors, spacing and fonts. No React or other framework code. Separate pages are fine where they make things clearer.
2. The code diff and the SQL preview will use Monaco Editor (the VS Code editor) with its built-in light and dark themes. Design the frame around it (title, side by side / inline toggle, copy buttons), not the editor itself.
3. Table structure details: keep the column grid. Replace the Primary key, Indexes and Foreign keys sections with one "Full definition" code diff.
4. Table data details: add a line "Not compared: RowVer, Total". The cap note becomes "Showing first 1,000 of 18,322 differing rows".
5. Progress: also show a version without a percentage, "Comparing structure · 0:24".
6. Connection card: an amber warning state, "Connected, but this login can't see all definitions".
7. Object list: a small "Export CSV" button near the search box.
8. Script modal: show an "Alpha / Beta" source selector for Create table, Insert data and Create or alter. Sync keeps its direction control.
9. Script modal: when Sync covers both structure and data, show two tabs, "1 Structure" and "2 Data", each with its own preview and download. The Structure tab has a note: "Run with SQLCMD Mode on".
10. Script modal: a note for long scripts, "Preview shows the first 500 lines. Download for the full script.", with Copy disabled.
```

## Appendix B: Prompt for Claude Design

Paste the prompt below into Claude Design to get the UI design. Its HTML and CSS are then split into the Blazor components (section 2).

````markdown
Design the user interface for **DbCompare**, a web tool that compares two SQL Server databases and generates SQL scripts from the differences.

## Users and feel
Developers and DBAs, often working with large production databases. The interface should feel **professional, modern and calm**, in the spirit of a developer tool (think VS Code, Linear, Azure Data Studio). It should be information-dense but uncluttered, use monospace fonts for code and connection strings, and have clear visual hierarchy. Desktop-first: design for 1440px wide and make sure it still works at 1280px. Provide both a **light** and a **dark** theme.

## Hard constraints
- It will be built as a **Blazor app made of small reusable components**. Deliver clean, working HTML and CSS organised per component, with CSS variables for colors, spacing and fonts so the themes switch with one attribute. No React or other framework code.
- Keep the main compare flow on **one main screen**, with modals or drawers for secondary tasks. A separate page is fine where it makes things clearer.
- Do not add features beyond those listed below (no login, no history page, no settings page).

## Terminology
The two databases are always called **Alpha** (left) and **Beta** (right). Every compared item has one of these statuses. Each needs a distinct color **plus an icon and a label**, so color is never the only signal, and the colors must work in both themes:
- **Identical**
- **Only in Alpha**
- **Only in Beta**
- **Different**
- **Can't compare** (for example, a table with no primary key or an encrypted procedure)

## Page layout, top to bottom

### 1. Header
App name and logo mark, a theme toggle, and a small "Last compared 2 hours ago" indicator once a result is loaded.

### 2. Connections
Two cards side by side, **Alpha** and **Beta**, with a **Swap ⇄** button between them.
Each card has:
- A toggle between **Paste connection string** (one monospace textarea) and **Fill form** (Server, Port, Database, Authentication [SQL login / Windows], User, Password with show/hide, Trust server certificate checkbox, Timeout).
- A **Test connection** button with four states: idle, testing (spinner), success (green check, server version such as "SQL Server 2022 · 38 ms"), failed (red with a short error message such as "Login failed for user 'sa'").
- Once connected, a compact summary line such as "prod-sql01 / OrdersDb".

### 3. Compare options
- What to compare: **Structure**, **Data**, **Both** (segmented control).
- Structure object types: Tables, Views, Stored procedures, Functions (checkbox chips).
- Data scope: **All tables** or **Select tables…**, which opens a modal with a searchable checklist of tables showing row counts, plus "select all" and "select none".

### 4. Action bar
**Compare** (primary), **Refresh** (re-run the current comparison), **Cancel** (only visible while running).
While running, show a progress bar with the current step and object ("Comparing data · dbo.OrderLines · 14 of 120 tables") and elapsed time.

### 5. Results
- A banner showing when the result was produced and for which pair ("Saved result · 22 Dec 2026 14:05 · prod-sql01/OrdersDb ↔ stage-sql01/OrdersDb").
- **Summary counters**: one card per status with its count. Clicking a card filters the list. Include a small per-type breakdown (Tables, Views, Procedures, Functions, Data).
- A **two-pane area**:
  - **Left – object list**: search box, status filter, items grouped by type (Tables, Views, Stored procedures, Functions, Table data). Each row has a checkbox (for script selection), status icon, `schema.name`, and a small detail ("3 columns differ", "1,204 rows differ"). Must handle hundreds of items comfortably.
  - **Right – details** for the selected item, with three variants:
    1. **Stored procedure / view / function**: side-by-side code diff (Alpha left, Beta right), line numbers, added/removed/changed lines highlighted, toggle "side by side / inline", and a Copy button on each side.
    2. **Table structure**: a grid with one row per column (Name, Type, Nullable, Default, Identity) showing Alpha and Beta values side by side, mismatching cells highlighted; plus collapsible sections for Primary key, Indexes and Foreign keys.
    3. **Table data**: counts at the top (Identical, Only in Alpha, Only in Beta, Different rows), tabs for each kind, and a grid of rows. For "Different" rows show the Alpha and Beta values with **changed cells highlighted**. Include a note when results are capped ("Showing first 5,000 of 18,322 differing rows").

### 6. Script generation
A sticky bar at the bottom appears when items are checked: "4 items selected · Generate script".
It opens a large modal with:
- Script type: **Create table**, **Insert data**, **Create or alter** (procedures/views/functions), **Sync** (make one side match the other).
- For Sync: direction "Make Beta match Alpha" / "Make Alpha match Beta", and a clearly marked **Include drops & deletes** checkbox styled as a warning.
- A large monospace preview of the SQL with syntax highlighting, and destructive statements visibly flagged.
- **Copy** and **Download .sql** buttons.

## States to show
- First visit: empty state with a short "Connect two databases to start" message.
- Connections filled but not yet compared.
- Comparison running.
- Results loaded from a saved run.
- Results with everything identical (a pleasant "No differences" state).
- Connection error and comparison error (inline, with the error message).
- Toast messages ("Script copied", "Result saved", "Comparison cancelled").

## Sample data to use
Use realistic SQL Server names: `dbo.Orders`, `dbo.OrderLines`, `dbo.Customers`, `sales.Invoices`, `dbo.usp_GetOrders`, `dbo.usp_UpdateStock`, `dbo.vw_ActiveCustomers`, `dbo.fn_CalcTax`; servers `prod-sql01` and `stage-sql01`; a database `OrdersDb`.

## Deliverables
1. The full page in its main state (results loaded, a stored procedure diff selected), in light and dark themes.
2. The table-structure and table-data detail variants.
3. The connection card in all four test states, and both paste/form modes.
4. The running state, the empty first-visit state and the "no differences" state.
5. The table picker modal and the script generation modal.
6. A short style guide: color tokens (including the five status colors for both themes), typography, spacing, buttons, inputs, badges and icons used.
````
