using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices.JavaScript;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Renci.SshNet.Sftp;
using Terminal.Gui;
using Terminal.Gui.App;
using Terminal.Gui.Views;


namespace LinuxCommanderEx.Tui
{
  public static class TuiHelper
  {
    /// <summary>
    /// Value for HotKeySpecifier that shows underscores in a text instead of using them for hot keys
    /// </summary>
    public static readonly Rune NoHotKey = new('\uffff');

    public static Size CalcContentSize(this TableView tableView)
    {
      int heightRequired = tableView.Style.ShowHeaders ? 1 : 0;

      if (tableView.Style.ShowHorizontalHeaderOverline)
        heightRequired++;

      if (tableView.Style.ShowHorizontalHeaderUnderline)
        heightRequired++;

      heightRequired+= tableView.Table?.Rows ?? 0;

      if (tableView.Style.ShowHorizontalBottomLine)
        heightRequired++;

      int widthRequired = 1;

      for (int col = 0; col < (tableView.Table?.Columns ?? 0); col++)
      {
        int colWidth = 0;
        ColumnStyle? colStyle = tableView.Style.GetColumnStyleIfAny(col);

        // Consider header
        if (tableView.Style.ShowHeaders)
        {
          var headerText = tableView.Table?.ColumnNames[col] ?? string.Empty;
          colWidth = Math.Max(colWidth, headerText.Length);
        }

        // Consider data rows
        for (int row = 0; row < (tableView.Table?.Rows ?? 0); row++)
        {
          var cellValue = tableView.Table?[row, col];
          var cellText = GetRepresentation(cellValue, colStyle, tableView.NullSymbol);
          colWidth = Math.Max(colWidth, cellText.Length);
        }
        widthRequired += colWidth + 1; // +1 for column separator
      }

      return new Size(widthRequired, heightRequired);
    }

    private static string GetRepresentation(object? value, ColumnStyle? colStyle, string nullSymbol)
    {
      if (value == null || value == DBNull.Value)
      {
        return nullSymbol;
      }

      return colStyle != null ? colStyle.GetRepresentation(value) : value.ToString() ?? string.Empty;
    }

    public static TResult? RunDialog<TDialog, TResult>(this IApplication app, IServiceProvider serviceProvider, TResult? initialData, string? title = null)
      where TDialog : InitializableDialog<TResult>
      where TResult : class
    {
      using var dialog = serviceProvider.GetRequiredService<TDialog>();
      if (!string.IsNullOrEmpty(title))
        dialog.Title = title;
      if (initialData != null)
        dialog.InitData(initialData);
      app.Run(dialog);
      
      return app.GetResult<TResult>();
    }

    /// <summary>
    /// Formats bytes to human-readable format
    /// </summary>
    public static string FormatBytes(long bytes)
    {
      string[] sizes = { "B", "KB", "MB", "GB", "TB" };
      double len = bytes;
      int order = 0;
      while (len >= 1024 && order < sizes.Length - 1)
      {
        order++;
        len /= 1024;
      }
      return $"{len:0.##} {sizes[order]}";
    }
  }

  public abstract class InitializableDialog<TResult> : Dialog<TResult>
  {
    public abstract void InitData(TResult data);

    /// <summary>
    /// Called for Enter in a text field (the buttons handle the event themselves). Presses the default button,
    /// but leaves it to the button to close the dialog. The base class would always close it,
    /// even if the button has rejected the input.
    /// </summary>
    protected override bool OnAccepting(Terminal.Gui.Input.CommandEventArgs args)
    {
      DefaultAcceptView?.InvokeCommand(Terminal.Gui.Input.Command.Accept);
      return true;
    }
  }
}
