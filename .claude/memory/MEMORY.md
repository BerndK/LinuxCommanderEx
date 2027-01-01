# Project memory index

- [UI conventions](ui-conventions.md) — read before adding or changing any view: `ListTable<T>` (sortable), `ResizablePanes.Connect` (resizable), scrollbar if content is longer (`HasVerticalScrollBar`), `ComboBox`, `FormDialog`, check with `tui-test`
- [Shell script conventions](shell-script-conventions.md) — read before adding or changing any service that runs commands: `ShellHelper.Quote`, `--`, `AccountName.IsValid`, secrets only through `ScriptOptions.Input`
- Unit tests shall use FluentAssertions instead of Assert
