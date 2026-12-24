using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Rememory.Contracts;
using Rememory.Helper;
using Rememory.Helper.WindowBackdrop;
using Rememory.Hooks;
using Rememory.Models;
using Rememory.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.System;

namespace Rememory.Views.Clipboard
{
    public sealed partial class ClipboardRootPage : Page
    {
        public readonly ClipboardRootPageViewModel ViewModel = new();
        public Border WindowCaptionArea => WindowCaptionBorder;

        /// <summary>
        /// Contains all selected clips ordered by selection time.
        /// </summary>
        public List<ClipModel> OrderedSelectedClips { get; private set; } = [];

        private readonly IThemeService _themeService = App.Current.ThemeService;
        private readonly ClipboardWindow _window = App.Current.ClipboardWindow;

        public ClipboardRootPage()
        {
            InitializeComponent();
            _window.Showing += Window_Showing;
            _window.Hiding += Window_Hiding;
            _window.AppWindow.Closing += Window_Closing;

            RequestedTheme = _themeService.Theme;
            TriggerThemeBackgroundColor();
            _themeService.ThemeChanged += ThemeService_ThemeChanged;
            _themeService.WindowBackdropChanged += ThemeService_WindowBackdropChanged;

            ViewModel.SettingsContext.PropertyChanged += SettingsContext_PropertyChanged;
        }

        private readonly Stack<string> _undoStack = new();
        private readonly Stack<string> _redoStack = new();
        private bool _isSearchTextSelected = false;

        private void Window_Showing(object sender, EventArgs e)
        {
            _undoStack.Clear();
            _redoStack.Clear();
            _isSearchTextSelected = ViewModel.SettingsContext.IsSearchFocusOnStartEnabled;

            ClipsListViewControl.SelectFirstItem();

            if (ViewModel.SettingsContext.IsSearchFocusOnStartEnabled)
            {
                SearchBox.Focus(FocusState.Keyboard);
            }
            else
            {
                ClipsListViewControl.SetClipFocusedByIndex(0);
            }

            ClipsListViewControl.ScrollUpTheList();
            ViewModel.OnWindowShowing();
        }

        private void Window_Hiding(object sender, EventArgs e)
        {
            ClipsListViewControl.SetClipFocusedByIndex(0);
            ViewModel.OnWindowHiding();
        }

        private void Window_Closing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            _window.Showing -= Window_Showing;
            _window.Hiding -= Window_Hiding;
            _window.AppWindow.Closing -= Window_Closing;
            _themeService.ThemeChanged -= ThemeService_ThemeChanged;
            _themeService.WindowBackdropChanged -= ThemeService_WindowBackdropChanged;
            ViewModel.SettingsContext.PropertyChanged -= SettingsContext_PropertyChanged;
        }

        private void ThemeService_ThemeChanged(IThemeService sender, ElementTheme theme)
        {
            RequestedTheme = theme;
            TriggerThemeBackgroundColor();
        }

        private void ThemeService_WindowBackdropChanged(IThemeService sender, WindowBackdropType e) => TriggerThemeBackgroundColor();

        private void TriggerThemeBackgroundColor()
        {
            SolidColorBrush newBackgroundBrush = new();
            if (_themeService.WindowBackdrop == WindowBackdropType.None)
            {
                newBackgroundBrush.Color = _themeService.Theme switch
                {
                    ElementTheme.Light => Colors.White,
                    ElementTheme.Dark => Colors.Black,
                    _ => NativeHelper.ShouldSystemUseDarkMode() ? Colors.Black : Colors.White,
                };
            }
            Background = newBackgroundBrush;
        }

        private void SettingsContext_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs a)
        {
            switch (a.PropertyName)
            {
                case nameof(ViewModel.SettingsContext.IsSearchFocusOnStartEnabled):
                    // Swap tab indexes between SearchBox and ListView
                    (ClipsListViewControl.TabIndex, SearchBox.TabIndex) = (SearchBox.TabIndex, ClipsListViewControl.TabIndex);
                    break;
            }
        }

        // Do not use preview key down event to avoid window hiding if key pressed on flyout
        private void RootPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            switch (e.Key)
            {
                // ESC
                case VirtualKey.Escape:
                    _window.HideWindow();
                    return;

                default:
                    // Search text input (when typing printable characters or Backspace/Delete)
                    if (ViewModel.IsSearchEnabled && !IsSearchBoxFocused())
                    {
                        string charText = KeyboardHelper.GetCharFromKey((int)e.Key);
                        if (e.Key == VirtualKey.Back || e.Key == VirtualKey.Delete || (!string.IsNullOrEmpty(charText) && !char.IsControl(charText[0])))
                            SearchBox.Focus(FocusState.Programmatic);
                    }

                    return;
            }
        }

        #region Apps filter

        private void FilterTreeView_Loaded(object sender, RoutedEventArgs e)
        {
            // Works only for two layers tree view
            // It adds selected items from second (child) layer
            foreach (var app in ViewModel.RootAppNode.Children.Where(app => app.IsSelected))
            {
                FilterTreeView.SelectedItems.Add(app);
            }
        }

        private void FilterTreeView_Unloaded(object sender, RoutedEventArgs e)
        {
            FilterTreeView.SelectedItems.Clear();
        }

        private void FilterTreeView_SelectionChanged(TreeView sender, TreeViewSelectionChangedEventArgs args)
        {
            // IsSelected property binding doesn't working for now
            // We should do it manually
            foreach (var item in args.AddedItems.Cast<AppTreeViewNode>())
            {
                item.IsSelected = true;
            }

            foreach (var item in args.RemovedItems.Cast<AppTreeViewNode>())
            {
                item.IsSelected = false;
            }

            ViewModel.OnFilterTreeViewSelectionChanged();
        }

        #endregion

        private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            switch (e.Key)
            {
                case VirtualKey.Down:
                    ClipsListViewControl.SetClipFocusedByIndex(0);
                    e.Handled = true;
                    break;
                case VirtualKey.Escape:
                    if (!string.IsNullOrEmpty(ViewModel.SearchString))
                        UpdateSearchString(string.Empty);
                    else
                        _window.HideWindow();
                    e.Handled = true;
                    break;
            }
        }

        private void NavigationTabList_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Right && e.OriginalSource is NavigationViewItem)
            {
                ClipsListViewControl.SetClipFocusedByIndex(0);
            }
        }

        private void EraseButton_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.SettingsContext.SkipWarningMessageOnMainWindowClipsErase)
            {
                if (ViewModel.EraseClipsOnSelectedTabCommand.CanExecute(null))
                {
                    ViewModel.EraseClipsOnSelectedTabCommand.Execute(null);
                }
            }
            else
            {
                EraseButtonFlyout.ShowAt(sender as FrameworkElement);
            }
        }

        private void EraseFlyoutButton_Click(object sender, RoutedEventArgs e)
        {
            EraseButtonFlyout.Hide();

            if (ViewModel.EraseClipsOnSelectedTabCommand.CanExecute(null))
            {
                ViewModel.EraseClipsOnSelectedTabCommand.Execute(null);
            }
        }

        private void ClipsListView_RequestSearchBoxFocus(object sender, EventArgs e)
        {
            SearchBox.Focus(FocusState.Programmatic);
        }

        private void ClipsListView_RequestNavigationTabViewFocus(object sender, EventArgs e)
        {
            var selectedItemContainer = NavigationTabView.ContainerFromMenuItem(NavigationTabView.SelectedItem) as UIElement;
            selectedItemContainer?.Focus(FocusState.Programmatic);
        }

        private bool IsSearchBoxFocused()
        {
            var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
            while (focused != null)
            {
                if (focused == SearchBox)
                    return true;
                focused = VisualTreeHelper.GetParent(focused);
            }
            return false;
        }

        private void UpdateSearchString(string newString)
        {
            if (ViewModel.SearchString != newString)
            {
                _undoStack.Push(ViewModel.SearchString);
                _redoStack.Clear();
                ViewModel.SearchString = newString;
            }
            _isSearchTextSelected = false;

            if (string.IsNullOrEmpty(newString))
            {
                ClipsListViewControl.SelectFirstItem();
                ClipsListViewControl.ScrollUpTheList();
            }
        }

        public void HandleLowLevelKeyboardInput(GlobalKeyboardHookEventArgs args)
        {
            // Use native WinUI window handle to check if the foreground window is the ClipboardWindow
            if (NativeHelper.GetForegroundWindow() == _window.Handle)
                return;

            if (args.KeyboardState != GlobalKeyboardHook.KeyboardState.KeyDown && args.KeyboardState != GlobalKeyboardHook.KeyboardState.SysKeyDown)
                return;

            VirtualKey key = (VirtualKey)args.KeyboardData.VirtualCode;

            if (KeyboardHelper.ModifierKeys.Contains(key))
                return;

            bool isCtrlPressed = (NativeHelper.GetAsyncKeyState((int)VirtualKey.Control) & 0x8000) != 0;
            bool isShiftPressed = (NativeHelper.GetAsyncKeyState((int)VirtualKey.Shift) & 0x8000) != 0;
            bool isAltPressed = (NativeHelper.GetAsyncKeyState((int)VirtualKey.Menu) & 0x8000) != 0;
            bool isWinPressed = (NativeHelper.GetAsyncKeyState((int)VirtualKey.LeftWindows) & 0x8000) != 0 || (NativeHelper.GetAsyncKeyState((int)VirtualKey.RightWindows) & 0x8000) != 0;

            // Allow Windows Language / IME layout switch shortcuts (Win+Space, IME keys) and OS system shortcuts (Win+D, Win+L, Win+Shift+S, Alt+F4) to pass through to OS
            if (IsLanguageOrImeKey(key, isWinPressed) || (isWinPressed && (key == VirtualKey.D || key == VirtualKey.L || key == VirtualKey.S)) || (isAltPressed && key == VirtualKey.F4))
                return;

            // Escape -> Clear search text if present, otherwise hide window
            if (key == VirtualKey.Escape)
            {
                if (!string.IsNullOrEmpty(ViewModel.SearchString))
                    UpdateSearchString(string.Empty);
                else
                    _window.HideWindow();
                args.Handled = true;
                return;
            }

            // Alt+Tab / Win+Tab -> Hide window and pass through to OS for Task View / Task Switcher
            if (key == VirtualKey.Tab && (isAltPressed || isWinPressed))
            {
                _window.HideWindow();
                return;
            }

            // Ctrl+T / Alt+T -> Toggle Window Pinned state
            if ((isCtrlPressed || isAltPressed) && key == VirtualKey.T)
            {
                if (ViewModel.ToggleWindowPinnedCommand.CanExecute(null)) ViewModel.ToggleWindowPinnedCommand.Execute(null);
                args.Handled = true;
                return;
            }

            // Ctrl+M / Alt+P -> Toggle Clipboard Monitoring Enabled / Paused state
            if ((isCtrlPressed || isAltPressed) && (key == VirtualKey.M || key == VirtualKey.P))
            {
                if (ViewModel.ToggleClipboardMonitoringEnabledCommand.CanExecute(null)) ViewModel.ToggleClipboardMonitoringEnabledCommand.Execute(null);
                args.Handled = true;
                return;
            }

            // Alt+C -> Toggle Match Case search option
            if (isAltPressed && key == VirtualKey.C)
            {
                ViewModel.SettingsContext.IsMatchCaseEnabled = !ViewModel.SettingsContext.IsMatchCaseEnabled;
                args.Handled = true;
                return;
            }

            // Alt+W -> Toggle Match Whole Word search option
            if (isAltPressed && key == VirtualKey.W)
            {
                ViewModel.SettingsContext.IsMatchWholeWordEnabled = !ViewModel.SettingsContext.IsMatchWholeWordEnabled;
                args.Handled = true;
                return;
            }

            // Alt+X -> Toggle Use Regular Expression search option
            if (isAltPressed && key == VirtualKey.X)
            {
                ViewModel.SettingsContext.IsUseRegexEnabled = !ViewModel.SettingsContext.IsUseRegexEnabled;
                args.Handled = true;
                return;
            }

            // Ctrl+F -> Focus Search Box
            if (isCtrlPressed && key == VirtualKey.F && ViewModel.IsSearchEnabled)
            {
                SearchBox.Focus(FocusState.Keyboard);
                SelectAllSearchBoxText();
                args.Handled = true;
                return;
            }

            // Ctrl+A -> Select All search text
            if (isCtrlPressed && key == VirtualKey.A && ViewModel.IsSearchEnabled)
            {
                _isSearchTextSelected = true;
                SearchBox.Focus(FocusState.Programmatic);
                SelectAllSearchBoxText();
                args.Handled = true;
                return;
            }

            // Ctrl+Z -> Undo search text changes
            if (isCtrlPressed && key == VirtualKey.Z && ViewModel.IsSearchEnabled)
            {
                if (_undoStack.Count > 0)
                {
                    _redoStack.Push(ViewModel.SearchString);
                    ViewModel.SearchString = _undoStack.Pop();
                    _isSearchTextSelected = false;
                    SearchBox.Focus(FocusState.Programmatic);
                    SelectAllSearchBoxText();
                }
                args.Handled = true;
                return;
            }

            // Ctrl+Y -> Redo search text changes
            if (isCtrlPressed && key == VirtualKey.Y && ViewModel.IsSearchEnabled)
            {
                if (_redoStack.Count > 0)
                {
                    _undoStack.Push(ViewModel.SearchString);
                    ViewModel.SearchString = _redoStack.Pop();
                    _isSearchTextSelected = false;
                    SearchBox.Focus(FocusState.Programmatic);
                    SelectAllSearchBoxText();
                }
                args.Handled = true;
                return;
            }

            // Ctrl+Tab / Ctrl+Shift+Tab -> Next / Previous Navigation Tab
            if (isCtrlPressed && key == VirtualKey.Tab)
            {
                SelectNextOrPreviousTab(!isShiftPressed);
                args.Handled = true;
                return;
            }

            // Ctrl+1 through Ctrl+9 -> Select Navigation Tab by index (1-based)
            if (isCtrlPressed && key >= VirtualKey.Number1 && key <= VirtualKey.Number9)
            {
                int tabIndex = (int)key - (int)VirtualKey.Number1;
                SelectTabByIndex(tabIndex);
                args.Handled = true;
                return;
            }

            // Left/Right Arrow tab navigation if ClipsListView didn't handle it
            if (key == VirtualKey.Left && !isCtrlPressed && !isAltPressed)
            {
                if (ClipsListViewControl.HandleLowLevelKeyboardInput(key, isCtrlPressed, isShiftPressed, isAltPressed))
                {
                    args.Handled = true;
                    return;
                }

                SelectNextOrPreviousTab(false);
                args.Handled = true;
                return;
            }

            if (key == VirtualKey.Right && !isCtrlPressed && !isAltPressed)
            {
                if (ClipsListViewControl.HandleLowLevelKeyboardInput(key, isCtrlPressed, isShiftPressed, isAltPressed))
                {
                    args.Handled = true;
                    return;
                }

                SelectNextOrPreviousTab(true);
                args.Handled = true;
                return;
            }

            // Delegate to ClipsListView
            if (ClipsListViewControl.HandleLowLevelKeyboardInput(key, isCtrlPressed, isShiftPressed, isAltPressed))
            {
                args.Handled = true;
                return;
            }

            // Search text input (when typing printable characters or Backspace/Delete)
            if (ViewModel.IsSearchEnabled)
            {
                if (key == VirtualKey.Back || key == VirtualKey.Delete)
                {
                    if (_isSearchTextSelected)
                        UpdateSearchString(string.Empty);
                    else if (key == VirtualKey.Back && !string.IsNullOrEmpty(ViewModel.SearchString))
                        UpdateSearchString(ViewModel.SearchString[..^1]);
                    SearchBox.Focus(FocusState.Programmatic);
                    args.Handled = true;
                    return;
                }

                string charText = KeyboardHelper.GetCharFromKey((int)key);
                if (!string.IsNullOrEmpty(charText) && !char.IsControl(charText[0]))
                {
                    if (_isSearchTextSelected)
                        UpdateSearchString(charText);
                    else
                        UpdateSearchString(ViewModel.SearchString + charText);
                    SearchBox.Focus(FocusState.Programmatic);
                    args.Handled = true;
                    return;
                }
            }

            // Always consume non-modifier key presses when ClipboardWindow is visible to prevent key leaks to background apps
            args.Handled = true;
        }

        private static bool IsLanguageOrImeKey(VirtualKey key, bool isWinPressed)
        {
            if (isWinPressed && key == VirtualKey.Space)
            {
                return true;
            }

            return key switch
            {
                VirtualKey.Kana or VirtualKey.Hangul or VirtualKey.Junja or
                VirtualKey.Final or VirtualKey.Hanja or VirtualKey.Kanji or
                VirtualKey.ImeOn or VirtualKey.ImeOff or VirtualKey.ModeChange => true,
                _ => false
            };
        }

        private void SelectNextOrPreviousTab(bool next)
        {
            var tabs = ViewModel.NavigationTabItems;
            if (tabs == null || tabs.Count == 0) return;

            int currentIndex = ViewModel.SelectedTab != null ? tabs.IndexOf(ViewModel.SelectedTab) : 0;
            if (currentIndex < 0) currentIndex = 0;

            int newIndex = next ? (currentIndex + 1) % tabs.Count : (currentIndex - 1 + tabs.Count) % tabs.Count;
            ViewModel.SelectedTab = tabs[newIndex];
            ClipsListViewControl.SelectFirstItem();
            ClipsListViewControl.ScrollUpTheList();
        }

        private void SelectTabByIndex(int index)
        {
            var tabs = ViewModel.NavigationTabItems;
            if (tabs != null && index >= 0 && index < tabs.Count)
            {
                ViewModel.SelectedTab = tabs[index];
                ClipsListViewControl.SelectFirstItem();
                ClipsListViewControl.ScrollUpTheList();
            }
        }
    }
}
