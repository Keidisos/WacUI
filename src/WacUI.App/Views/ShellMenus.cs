using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using WacUI.Themes;

namespace WacUI.Views;

/// <summary>Context menus of the Dock and the Launchpad: glass, the item's name as a title, then the actions.</summary>
internal static class ShellMenus
{
    /// <summary>Room left of the text for a check mark, in menus that have some.</summary>
    private const double CheckColumn = 18;

    public static ContextMenu Create(string title)
    {
        var menu = new ContextMenu();
        Glass.Attach(menu);
        menu.Items.Add(new MenuItem { Header = title, IsEnabled = false, FontWeight = FontWeights.SemiBold });
        menu.Items.Add(new Separator());
        return menu;
    }

    public static MenuItem Entry(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>An action in a menu with check marks: its text lines up with the options'.</summary>
    public static MenuItem IndentedEntry(string header, Action action)
    {
        var item = new MenuItem { Header = new TextBlock { Text = header, Margin = new Thickness(CheckColumn, 0, 0, 0) } };
        AutomationProperties.SetName(item, header);
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>The title of a group of options (greyed, smaller), as in macOS menus.</summary>
    public static MenuItem Section(string text) => new()
    {
        Header = new TextBlock { Text = text, FontSize = 11.5, Margin = new Thickness(CheckColumn, 0, 0, 0) },
        IsEnabled = false,
    };

    /// <summary>An option of a group: a check mark shows the current one.</summary>
    public static MenuItem Check(string header, bool isChecked, Action action)
    {
        var mark = new TextBlock
        {
            Text = isChecked ? "" : string.Empty,
            Width = CheckColumn,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
        };
        mark.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        var item = new MenuItem
        {
            Header = new StackPanel { Orientation = Orientation.Horizontal, Children = { mark, new TextBlock { Text = header } } },
            IsCheckable = false,
        };
        AutomationProperties.SetName(item, isChecked ? $"{header} (choisi)" : header);
        item.Click += (_, _) => action();
        return item;
    }
}
