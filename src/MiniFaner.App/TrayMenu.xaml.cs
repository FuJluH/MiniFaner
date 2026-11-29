using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace MiniFaner.App;

public partial class TrayMenu : Window
{
    public sealed class Node
    {
        Node()
        {
        }

        public string Text { get; private init; } = string.Empty;

        public bool IsSeparator { get; private init; }

        public bool IsEnabled { get; private init; } = true;

        public bool IsChecked { get; private init; }

        public Action? Action { get; private init; }

        public IReadOnlyList<Node>? Children { get; private init; }

        public static Node Separator()
        {
            return new Node { IsSeparator = true };
        }

        public static Node Item(string text, Action action)
        {
            return new Node { Text = text, Action = action };
        }

        public static Node Choice(string text, bool isChecked, Action action)
        {
            return new Node { Text = text, IsChecked = isChecked, Action = action };
        }

        public static Node Choice(string text, bool isChecked, bool isEnabled, Action action)
        {
            return new Node { Text = text, IsChecked = isChecked, IsEnabled = isEnabled, Action = action };
        }

        public static Node Disabled(string text)
        {
            return new Node { Text = text, IsEnabled = false };
        }

        public static Node Submenu(string text, IReadOnlyList<Node> children)
        {
            bool marked = false;
            foreach (Node child in children)
            {
                marked |= child.IsChecked;
            }

            return new Node { Text = text, Children = children, IsChecked = marked };
        }
    }

    IntPtr _handle;
    IntPtr _previousForeground;
    long _shownAt;
    bool _hiding;

    public TrayMenu()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        Deactivated += OnDeactivated;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public void ShowAtCursor(IReadOnlyList<Node> nodes)
    {
        if (IsVisible)
        {
            Dismiss(false);
        }

        Build(nodes);
        _previousForeground = NativeUi.GetForegroundWindow();
        Left = -32000;
        Top = -32000;
        Show();
        UpdateLayout();
        Activate();
        NativeUi.PlaceAtCursor(_handle);
        _shownAt = Environment.TickCount64;
        MenuHost.Focus();
    }

    void Build(IReadOnlyList<Node> nodes)
    {
        Style leaf = (Style)FindResource("TrayMenuLeafStyle");
        Style header = (Style)FindResource("TrayMenuHeaderStyle");
        MenuHost.Items.Clear();

        foreach (Node node in nodes)
        {
            if (node.IsSeparator)
            {
                MenuHost.Items.Add(new Separator { Style = (Style)FindResource("TrayMenuSeparatorStyle") });
                continue;
            }

            MenuHost.Items.Add(CreateItem(node, leaf, header));
        }
    }

    MenuItem CreateItem(Node node, Style leaf, Style header)
    {
        MenuItem item = new()
        {
            Header = node.Text,
            Tag = node,
            IsEnabled = node.IsEnabled,
            IsChecked = node.IsChecked,
            Cursor = node.IsEnabled ? Cursors.Hand : Cursors.Arrow,
            Style = node.Children is { Count: > 0 } ? header : leaf,
        };

        if (node.Children is { Count: > 0 } children)
        {
            foreach (Node child in children)
            {
                item.Items.Add(CreateItem(child, leaf, header));
            }
        }
        else if (node.Action != null)
        {
            Action action = node.Action;
            item.Click += (sender, args) => Execute(action);
        }

        return item;
    }

    void Execute(Action action)
    {
        Dismiss(true);
        Dispatcher.InvokeAsync(action);
    }

    void Dismiss(bool restore)
    {
        if (!IsVisible)
        {
            return;
        }

        bool ownsForeground = NativeUi.IsForeground(_handle);
        _hiding = true;
        Hide();
        _hiding = false;

        if (restore && ownsForeground)
        {
            NativeUi.RestoreForeground(_handle, _previousForeground);
        }
    }

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;
    }

    void OnDeactivated(object? sender, EventArgs e)
    {
        if (_hiding)
        {
            return;
        }

        if (Environment.TickCount64 - _shownAt < 200)
        {
            return;
        }

        Dismiss(false);
    }

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        e.Handled = true;
        Dismiss(true);
    }
}
