---
name: ui-conventions
description: Rules for every new or changed TUI view - sortable tables, resizable panes, automatic scrollbars, ComboBox, FormDialog, check in the real app
metadata:
  type: feedback
---

Apply these rules to every new or changed view in `src/LinuxCommanderEx.Tui`, without being asked again:

- Show tabular data with `ListTable<T>`, never a plain `TableView`, so that it can be sorted by clicking a column header.
- Show hierarchical data (devices, subvolumes, folders) as a tree with `TreeTable<T>`, which is based on `ListTable<T>`. Set the items with `SetRoots`, not `SetItems`; `SelectedItem.Item` is the selected item.
- Make views with several panes resizable with `ResizablePanes.Connect`. This is not automatic: each view must call it after setting the layout of its panes.
- Every scrollable list, table or text shows a scrollbar, but only if its content is longer than the visible area: `ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar`. Do not use `VerticalScrollBar.Visible = true`, which shows it permanently. `ListTable<T>`, `ComboBox` and `ReadOnlyTextView` already do this; a plain `ListView` must set it.
- Use `ComboBox` for drop-down lists and `FormDialog` for simple input dialogs.
- Check UI changes in the real app with the `tui-test` skill.

**Why:** The user asked for sortable and resizable views and for scrollbars once and expects all future views to behave the same way.

**How to apply:** Before writing a view, look at a similar existing one, e.g. `BtrfsManagementView.cs` (several tables and panes) or `SnapperManagementView.cs`. If the user asks for a new behavior that should apply to all views, add it here.
