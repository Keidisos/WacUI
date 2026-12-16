using System.Windows;
using System.Windows.Controls;
using WacUI.Themes;

namespace WacUI.Views;

/// <summary>Context menus of the Dock and the Launchpad: glass, the item's name as a title, then the actions.</summary>
internal static class ShellMenus
{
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
}
