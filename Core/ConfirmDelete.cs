using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Krypt.Core;

public static class ConfirmDelete
{
    public static async Task<bool> AskAsync(string version, string sizeText, bool onlyOne)
    {
        var dialog = new ContentDialog
        {
            Title = $"Delete Roblox {version}?",
            Content = $"This deletes the whole version folder and frees {sizeText}." +
                      (onlyOne
                          ? " It is your only installed version, so Launch will have nothing to start until you install another."
                          : ""),
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };

        if (App.Host?.Content is FrameworkElement root)
        {
            dialog.XamlRoot = root.XamlRoot;
        }

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}
