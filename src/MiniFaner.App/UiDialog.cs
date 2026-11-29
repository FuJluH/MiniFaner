using System.Windows;
using MiniFaner.App.Localization;

namespace MiniFaner.App;

public static class UiDialog
{
    static Application? _host;

    public static bool Confirm(Window? owner, string text, string title, bool defaultYes = false, UiDialogIcon icon = UiDialogIcon.Question)
    {
        UiDialogWindow dialog = Create(title, text, icon);
        dialog.AddButton(UiStrings.DialogYes, defaultYes, defaultYes, true, false);
        dialog.AddButton(UiStrings.DialogNo, !defaultYes, !defaultYes, false, true);
        return Show(dialog, owner) == true;
    }

    public static bool Confirm(string text, string title, bool defaultYes = false, UiDialogIcon icon = UiDialogIcon.Question)
    {
        return Confirm(null, text, title, defaultYes, icon);
    }

    public static void Inform(Window? owner, string text, string title)
    {
        Show(Single(title, text, UiDialogIcon.Info), owner);
    }

    public static void Inform(string text, string title)
    {
        Inform(null, text, title);
    }

    public static void Warning(Window? owner, string text, string title)
    {
        Show(Single(title, text, UiDialogIcon.Warning), owner);
    }

    public static void Warning(string text, string title)
    {
        Warning(null, text, title);
    }

    public static void Error(Window? owner, string text, string title)
    {
        Show(Single(title, text, UiDialogIcon.Error), owner);
    }

    public static void Error(string text, string title)
    {
        Error(null, text, title);
    }

    static UiDialogWindow Single(string title, string text, UiDialogIcon icon)
    {
        UiDialogWindow dialog = Create(title, text, icon);
        dialog.AddButton(UiStrings.DialogOk, true, true, null, true);
        return dialog;
    }

    static UiDialogWindow Create(string title, string text, UiDialogIcon icon)
    {
        EnsureApplication();
        UiDialogWindow dialog = new();
        dialog.Configure(title, text, icon);
        return dialog;
    }

    static bool? Show(UiDialogWindow dialog, Window? owner)
    {
        Window? parent = Resolve(owner);
        if (parent == null)
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        else
        {
            dialog.Owner = parent;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        dialog.ShowDialog();
        return dialog.Response;
    }

    static Window? Resolve(Window? owner)
    {
        if (owner != null && owner.IsVisible)
        {
            return owner;
        }

        if (Application.Current is App app && app.Window != null && app.Window.IsVisible)
        {
            return app.Window;
        }

        Window? main = Application.Current?.MainWindow;
        if (main != null && main.IsVisible)
        {
            return main;
        }

        return null;
    }

    static void EnsureApplication()
    {
        if (Application.Current == null)
        {
            _host ??= new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }
    }
}
