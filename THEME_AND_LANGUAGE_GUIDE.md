# Theme and language guide

## Theme behavior

`MyForm.Helpers.Theme` owns the reusable Light and Dark palettes. Use `Theme.Label`, `Theme.Input`, `Theme.Button`, `Theme.Card`, `Theme.Field`, and `Theme.Stack` when adding controls. Avoid hardcoding a separate color set in each UserControl.

`Theme.Apply(root)` recursively styles existing controls and subscribes to controls added later. `DataGridView` controls receive the shared header, row height, alternating colors, selection, padding, RTL alignment, and scroll-bar styling. Call `Theme.AddGridEmptyState(grid)` after adding the grid columns to show a localized empty state.

The active mode is `Theme.Mode`. Change it with `Theme.SetMode(...)`, then call `Theme.Apply(MainForm)` so the current page and shell refresh. `MainForm.ApplyPreferences(...)` is the preferred application-level entry point because it also synchronizes Settings and persists the choice.

## Adding translations

Add the same key to both resource files:

- `MyForm/Resources/Strings.resx`: English source value.
- `MyForm/Resources/Strings.ar.resx`: Arabic translation.

Use the exact English key as the lookup key. Keep database IDs, enum values, product/user content, and persisted values unchanged. For labels, buttons, and placeholders, use the Theme helpers so the original text is tracked when the language changes. For dialogs, use `Localization.Translate(...)` or the `AppScreen.Notice`, `Error`, and `Confirm` helpers.

For formatted messages, use `Localization.Format("Order {0}: {1}", orderNumber, items)` or `Localization.SetFormattedText(control, template, arguments...)`; add matching format strings to both resources. This lets language and numeric/date formatting change without translating user data.

For a ComboBox whose items are display-only UI choices, call `Localization.RegisterLocalizedItems(combo, "Pending", "Completed")`. Do not register product names, email addresses, or other database/user content as translatable choices.

`Localization.SetLanguage("en" or "ar")` also selects the matching format culture. Arabic switches controls and forms to RTL; English switches them to LTR. The language selector is independent from `ThemeMode`.

## User preferences

`UserPreferences` reads and writes `preferences.json` in `SqliteDatabase.DataDirectory`, beside the configured application database. The file stores only the theme enum and language code. Saving uses a temporary file and replacement; no database schema change is involved. Invalid or unreadable preferences fall back to English-Light defaults.

## Verification

Run the existing application tests with:

```powershell
dotnet run --project MyForm\MyForm.csproj -- --self-test
```

The suite verifies preference persistence in a temporary path and checks all four combinations. It also confirms language switching preserves typed field values. Then build Debug and Release and run the mail proxy self-tests. Interactive checks for actual glyph shaping, clipping, DPI, and navigation are listed in `UI_TEST_REPORT.md`.

## Isolated demo accounts

`Open-TechHub-Demo.cmd` launches the Release app with `TestData/TechHub-Demo/techhub.db`; it does not point at the normal local database. The checked-in demo database has synthetic products and generated admin/customer accounts. The generated passwords are provided separately in the task conversation and are not saved in source or docs.

The one-time bootstrap command accepts only a new `TechHub-Demo/techhub.db` path and refuses to overwrite an existing file:

```powershell
dotnet MyForm\bin\Phase3Release\net8.0-windows\MyForm.dll --create-demo-accounts C:\path\to\TechHub-Demo\techhub.db
```

It generates and prints two random passwords once, persists only password hashes, then verifies login and roles. Keep the demo database separate from a production database.
