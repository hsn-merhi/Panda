# Panda: Implementation Plan

Panda compares two SQL Server databases, **Alpha** and **Beta**, and exports SQL scripts from either one. It is an ASP.NET Core MVC app on .NET 10, run locally by one user.

**Decided**
- Compares stored procedures, table structures and table data. No views, functions or triggers.
- Data tables are expected to be under 100,000 rows.
- History keeps full results, including differing rows.
- No automated tests. You test by hand.

---

## 1. Libraries

Use the latest stable version of each.

| Library | Why |
|---|---|
| `Microsoft.Data.SqlClient` | Connects to SQL Server |
| `Microsoft.SqlServer.SqlManagementObjects` (SMO) | Scripts tables with keys, indexes and constraints |
| `Microsoft.SqlServer.TransactSql.ScriptDom` | Ignores comments and whitespace correctly when comparing procedures |
| `Dapper` | Short, readable queries |
| `Microsoft.Data.Sqlite` | Stores connections and history in one file |
| `DiffPlex` | Builds the side-by-side differences |
| Bootstrap Icons (files in `wwwroot/lib`) | Icons that work offline |

No Bootstrap CSS, no JavaScript framework and no build step. The UI is Razor views, one stylesheet and a few small JavaScript files.

## 2. Folder structure

```
Panda/
├─ Panda.csproj
├─ Program.cs                  services, localhost binding, routes
├─ appsettings.json            row limit, timeouts
├─ Controllers/
│  ├─ HomeController.cs        main screen, loads the last comparison
│  ├─ ConnectionsController.cs save, edit, remove, test
│  ├─ ComparisonsController.cs run, cancel, progress, history, results
│  └─ ExportController.cs      script preview and download
├─ Models/
│  ├─ Connection.cs
│  ├─ Comparison.cs            comparison, item, row difference
│  ├─ Enums.cs                 kinds, statuses, insert modes
│  └─ ViewModels/              one file per screen or dialog
├─ Services/
│  ├─ Database.cs              creates the SQLite file and tables
│  ├─ ConnectionStore.cs
│  ├─ ConnectionStringFactory.cs  dialog input to connection string
│  ├─ ConnectionTester.cs
│  ├─ ComparisonStore.cs
│  ├─ SchemaReader.cs          procedure, table, column and key queries
│  ├─ TableScripter.cs         SMO
│  ├─ NameMatcher.cs            pairs objects by schema and name
│  ├─ ProcedureComparer.cs
│  ├─ TableComparer.cs
│  ├─ DataComparer.cs
│  ├─ SqlLiteral.cs            turns a value into SQL text
│  ├─ ProcedureScript.cs        CREATE OR ALTER from a definition
│  ├─ ScriptExporter.cs         one script for the ticked items
│  ├─ DataScriptWriter.cs      the four insert options
│  ├─ CompareJob.cs            runs one comparison in the background
│  └─ DiffBuilder.cs           DiffPlex
├─ Views/
│  ├─ Shared/_Layout.cshtml
│  ├─ Home/Index.cshtml
│  ├─ Home/_ConnectionPanel.cshtml    used for Alpha and Beta
│  ├─ Home/_ConnectionDialog.cshtml
│  ├─ Home/_HistoryList.cshtml
│  ├─ Home/_TablesDialog.cshtml     which tables to compare data for
│  ├─ Comparisons/_ItemList.cshtml
│  ├─ Comparisons/_Diff.cshtml
│  ├─ Comparisons/_RowDiffs.cshtml
│  └─ Export/_ExportDialog.cshtml
└─ wwwroot/
   ├─ css/site.css
   ├─ js/  api.js, connections.js, compare.js, tables.js, results.js, history.js, confirm.js, export.js
   └─ lib/bootstrap-icons/
```

Services are plain classes, with no interfaces and no layers.

## 3. Storage

Everything lives in `%LOCALAPPDATA%\Panda\`: `panda.db` and a `keys\` folder.

```sql
Connections (Id, Name, EncryptedConnectionString, LastUsedUtc)

Comparisons (Id, RunUtc, AlphaConnectionId, BetaConnectionId,
             AlphaLabel, BetaLabel,        -- "server / database"
             IncludeProcedures, IncludeTables, IncludeData, IgnoreWhitespaceComments,
             State)                        -- Completed, Cancelled, Failed

Items       (Id, ComparisonId, Kind,       -- Procedure, Table, Data
             SchemaName, ObjectName, Status, Note,
             AlphaText, BetaText,          -- script, for Procedure and Table
             IdenticalRows, DifferentRows, AlphaOnlyRows, BetaOnlyRows)

RowDiffs    (Id, ItemId, Status, KeyText, AlphaJson, BetaJson)
```

- Deleting a comparison deletes its items and rows.
- Deleting a connection keeps its history. Those comparisons open, but cannot be run again until you pick a connection.
- Connection strings are encrypted with Data Protection. The keys are saved in `keys\` and protected with `ProtectKeysWithDpapi()`, so only your Windows account can read them.
- **Row values in history are not encrypted.** Delete a comparison to remove them.

## 4. Connections

- Each side has a dropdown of saved connections, plus icons to add, edit, remove and test.
- The dialog has two tabs, **Paste** and **Form**. Both produce a connection string through `SqlConnectionStringBuilder`, so settings the form does not show are kept.
- Form fields: name, server, database, authentication (Windows or SQL login), user, password, encrypt, trust server certificate.
- A saved password is never sent back to the browser. Leaving the field blank keeps it.
- **Test** opens the connection and shows the server version or the error. It also warns if the login lacks `VIEW DEFINITION`, because hidden objects would look missing.
- The app listens on `localhost` only, and every POST is protected against forgery.

## 5. Comparison

### How a run works
1. You pick Alpha, Beta and what to compare (Procedures, Structure, Data), then press compare.
2. `CompareJob` runs in the background. Only one run at a time.
3. The page asks for progress every second: current object and "14 of 120".
4. Cancel stops the run. Finished items are kept and the comparison is marked Cancelled.
5. An error on one object marks that object and the run continues. A lost connection fails the run.

Objects are matched by schema and name, ignoring letter case.

### Statuses
**Identical**, **Only in Alpha**, **Only in Beta**, **Different**, and **Not compared** (always with a reason). The fifth status is for cases where no honest answer exists, such as data in a table with no primary key.

### Stored procedures
- Read all definitions from `sys.sql_modules` with one query per database.
- Line endings are always ignored.
- **Ignore whitespace and comments** (on by default): compare the ScriptDom tokens without whitespace and comments. Letter case still counts. With it off, the text must match.
- If ScriptDom cannot parse a definition, compare the text.
- Encrypted procedures: **Not compared**.

### Table structures
- SMO scripts each table with columns, types, nullability, defaults, identity, computed columns, primary key, foreign keys, indexes and check and unique constraints.
- System-generated constraint names are left out, so they do not cause false differences.
- Status comes from comparing the two scripts, so what you see in the diff is what was compared. A different column order therefore counts as Different.
- SMO objects are prefetched. Without that, scripting many tables is very slow.

### Table data
- All tables present on both sides are compared. You can untick tables before running.
- Rows from both sides are loaded into a dictionary keyed by primary key.
- Every value is turned into SQL text by `SqlLiteral`. The same text is used to compare, to store and to export.
- Text keys follow the column collation: if it ignores case, so does matching.

| Case | Handling |
|---|---|
| No primary key | **Not compared** |
| Primary key columns differ between sides | **Not compared**, showing both keys |
| Column on one side only | Left out of the row comparison and listed in the details. The table diff shows it. |
| Same column, different type | Compared by its SQL text, with a note |
| Computed, `rowversion` | Skipped |
| `sql_variant` | Skipped, with a note |
| Table on one side only | **Only in Alpha** or **Only in Beta**, with a row count |
| More than 200,000 rows on either side | **Not compared**. The limit is in `appsettings.json`. |

- Progress shows the table name and rows read. Cancel cancels the running SQL command.
- Differing rows are shown 200 per page, with changed cells highlighted.

### Results screen
- Tabs: Procedures, Tables, Data.
- Filter by status with coloured icons showing counts, and search by name.
- **Different** procedures and tables open a side-by-side diff, with Alpha left and Beta right.
- **Different** data opens a row grid with Alpha and Beta values.

## 6. History
- Every run is saved. On launch, the latest one loads.
- The history list shows date, Alpha, Beta and counts, with icons to open, run again and delete.
- **Run again** uses the same connections and options and creates a new history entry, so the old result stays.

## 7. Export

Pick Alpha or Beta as the source, tick one or more items, press export, then preview, copy or download a `.sql` file. Export always reads the **live** database, never the saved result.

- **Procedure:** its definition with `SET ANSI_NULLS` and `SET QUOTED_IDENTIFIER`, written as `CREATE OR ALTER`.
- **Table structure:** the SMO script. It creates the table and does not alter an existing one. With several tables, foreign keys come after all the tables.
- **Table data:**

| Option | Per row | Needs primary key |
|---|---|---|
| Insert | `INSERT`, 500 rows per statement | No |
| Insert if not exists | `IF NOT EXISTS (… key …) INSERT` | Yes |
| Insert or update | `UPDATE … WHERE key; IF @@ROWCOUNT = 0 INSERT` | Yes |
| Delete then insert | `DELETE … WHERE key; INSERT` | Yes |

For a table with no primary key, only **Insert** is enabled.

### Script rules

| Subject | Rule |
|---|---|
| Identity | `SET IDENTITY_INSERT ON/OFF` around each table. Identity columns are never updated. |
| Computed, `rowversion`, generated-always | Left out |
| NULL | `NULL` |
| Text | `N'…'` with quotes doubled. Names are `[quoted]`, with `]` doubled. |
| Binary | `0x…` |
| Dates and times | ISO format, keeping the column's precision |
| Numbers, bit, GUID | Culture-independent, full precision. Bit is `1` or `0`. |
| `xml` | As text |
| `geography`, `geometry`, `hierarchyid` | Read and written as binary |
| `sql_variant` | Column left out, with a comment |
| Foreign key order | Parent tables first. Deletes run for all tables first, children before parents. |
| Cycles and self-references | Those foreign keys are turned off, then back on `WITH CHECK` |

- Each data script runs in one transaction. It starts with `SET XACT_ABORT ON; BEGIN TRAN`, and before every batch of 500 rows stops with `SET NOEXEC ON` unless the transaction is open and the previous batch ran to its end.
- A header comment names the source, time and option, and warns that delete then insert can remove child rows through `ON DELETE CASCADE`.
- Columns missing in the other database are listed in the dialog and header, because the script would fail there.
- Panda never runs a script. You do.

## 8. Screens

Base font 13px, grid and code 12px, row height about 22px. The page fills the window and never scrolls. Only the panels marked ↕ scroll. Every button is an icon with a tooltip and `aria-label`.

### Main screen
```
┌──────────────────────────────────────────────────────────────────────┐
│ 🐼 Panda                                                       [🕘]  │
├───────────────────────────────────┬──────────────────────────────────┤
│ Alpha [saved ▾] [+][✎][🗑][⚡]    │ Beta [saved ▾] [+][✎][🗑][⚡]    │
├───────────────────────────────────┴──────────────────────────────────┤
│ ☑ Procedures ☑ Structure ☑ Data ☑ Ignore ws/comments  [▶][■] 14/120  │
├────────────────────────┬─────────────────────────────────────────────┤
│ Procedures│Tables│Data │ dbo.usp_GetOrders · Different      [⤓][⧉]   │
│ [=4][α1][β0][≠3] [🔍 ] │ Alpha                │ Beta                 │
│ ☐ ≠ dbo.usp_GetOrders ↕│ 1 CREATE PROCEDURE … │ 1 CREATE PROCEDURE … │
│ ☐ α dbo.usp_Old        │ 2 …                  │ 2 …                 ↕│
│ ☐ = dbo.usp_Stock      │                      │                      │
└────────────────────────┴─────────────────────────────────────────────┘
```

### Dialogs
```
Connection                      Export
┌ [Paste] [Form] ──────────┐    ┌ Source (Alpha▾)  Mode (Insert▾) ┐
│ Name     [             ] │    │ ┌─────────────────────────────┐ │
│ Server   [             ] │    │ │ SET XACT_ABORT ON;         ↕│ │
│ Database [             ] │    │ │ BEGIN TRAN;                 │ │
│ Auth     [SQL login   ▾] │    │ └─────────────────────────────┘ │
│ User     [             ] │    │              [⧉] [⤓] [✕]        │
│ Password [             ] │    └─────────────────────────────────┘
│ ☑ Encrypt ☐ Trust cert   │
│          [⚡] [💾] [✕]   │    History (side panel) ↕
└──────────────────────────┘    date · α → β · counts  [📂][⟳][🗑]
```

The preview shows the first 500 lines of a long script. Copy and download always use the full script.

## 9. Build steps

After each step the project builds and starts. Check the list by hand, then commit.

### Step 1: Skeleton and layout
Create the project in this folder, packages, `.gitignore`, layout, stylesheet, icons and empty panels.
- The window has no page scrollbar at your usual size and when made smaller.
- Fonts and spacing feel right. Change them now, not later.

### Step 2: Connections
SQLite, encryption, dropdowns, dialog and test.
- Add one connection by pasting and one by form, and test both.
- A wrong password shows a clear error.
- After a restart, both are still there, and editing with a blank password keeps it.

### Step 3: Stored procedures
`CompareJob`, progress, result list, filters, search and side-by-side diff.
- Each status appears correctly.
- A comment-only change is Identical with the ignore option on, and Different with it off.
- Cancel works.

### Step 4: Table structures
SMO scripting and table diff.
- Change a type, a default, an index and a foreign key, and each shows as Different.
- Two identical tables with unnamed constraints show as Identical.
- A large schema finishes in an acceptable time.

### Step 5: Table data
Data comparison, row grid and paging.
- Changed, added and removed rows are counted correctly.
- Check composite keys, NULLs, dates, decimals and Arabic or other non-Latin text.
- Tables with no key or different keys show Not compared with the reason.

### Step 6: History
Save, load on launch, history panel, run again and delete.
- Close and reopen: the last comparison is shown.
- An old comparison opens with details while the server is off.

### Step 7: Export procedures and structures
- Run the scripts on an empty database. They succeed, and comparing again shows Identical.

### Step 8: Export data
The four options, ordering and transaction.
- Run each option on a copy of Beta, then compare again.
- "Insert if not exists" and "Insert or update" can be run twice without errors.
- A script that fails halfway changes nothing.

## 10. Risks, assumptions and open questions

### Risks
- **SMO speed and size:** it is slow on large schemas and adds many files to the app. Step 4 checks this early. The fallback is building table definitions from catalog queries.
- **False differences in tables:** column order, collation or filegroup settings may show as Different. Script options will be adjusted in step 4.
- **Live databases:** rows changed during a run may show as differences.
- **Sensitive data:** history and exported scripts hold real values in plain text.
- **Missing permissions:** objects the login cannot see look like they exist on one side only.

### Assumptions
- SQL Server 2016 SP1 or newer (needed for `CREATE OR ALTER`), or Azure SQL.
- Windows, one user, one comparison at a time.
- No Microsoft Entra sign-in in the form. A pasted connection string can use it.
- Temporal history tables and system objects are skipped.
- Panda exports scripts only. It does not generate `ALTER TABLE` sync scripts.

### Before building
- **A test SQL Server is needed.** No SQL Server service, LocalDB or `sqlcmd` was found on this PC. Use a development server or install SQL Server Express. .NET SDK 10.0.405 is installed.
- **Old plan:** this file replaces the earlier DbCompare plan (Blazor), which remains in git history.

### Open questions
None block the build. Change any assumption above before step 1.
