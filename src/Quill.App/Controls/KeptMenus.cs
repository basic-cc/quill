using Microsoft.UI.Xaml.Controls;

namespace Quill.App.Controls;

/// <summary>
/// Menus that are built each time they open, and kept until Quill closes. WinUI (Windows App SDK 1.8) can free parts of
/// such a menu twice when it lets go of it, which corrupts memory and closes Quill. Mashing keys on a block's grip hit
/// that about once in 20 bursts. Using one menu again and again isn't a way out: that crashed WinUI even more often.
/// A menu takes a few tens of KB, so keeping them costs little. Don't let its click handlers hold on to anything big.
/// </summary>
public static class KeptMenus
{
    private static readonly List<MenuFlyout> Menus = [];

    public static MenuFlyout New()
    {
        var menu = new MenuFlyout();
        Menus.Add(menu);
        return menu;
    }
}
