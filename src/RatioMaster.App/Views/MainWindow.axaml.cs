namespace RatioMaster.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Linq;

    using Avalonia;
    using Avalonia.Collections;
    using Avalonia.Controls;
    using Avalonia.Input;
    using Avalonia.Media;
    using Avalonia.Platform.Storage;
    using Avalonia.Threading;
    using RatioMaster.App.Converters;
    using RatioMaster.App.Services;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.Views.Controls;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Settings;

    public partial class MainWindow : Window
    {
        /// <summary>The details pane can never be dragged below this, so its tab strip stays usable.</summary>
        private const double DetailsPaneMinHeight = 140;

        /// <summary>The torrent list keeps at least this much room whatever the pane height.</summary>
        private const double ListMinHeight = 120;

        /// <summary>The column widths the view declares, before any saved layout is applied.</summary>
        private readonly Dictionary<DataGridColumn, DataGridLength> defaultColumnWidths = [];

        /// <summary>The widths of the columns that were only widened for the texts of this language.</summary>
        private readonly Dictionary<DataGridColumn, double> fittedColumnWidths = [];

        /// <summary>Runs until the window has been where it is for a moment.</summary>
        private readonly DispatcherTimer settleTimer = new() { Interval = TimeSpan.FromSeconds(3) };

        private MainWindowViewModel? viewModel;
        private double detailsPaneHeight = 300;

        /// <summary>What the buttons of the toolbar need with their texts.</summary>
        private double toolbarButtonsWidth;

        /// <summary>What the window goes back to when it is neither minimized nor maximized.</summary>
        private PixelPoint? normalPosition;
        private Size? normalSize;
        private bool placementChangeQueued;

        /// <summary>The same before the last moments. On macOS a window has the size of the full screen a while before it says so.</summary>
        private PixelPoint? settledPosition;
        private Size? settledSize;

        /// <summary>What a minimized window goes back to: normal or maximized.</summary>
        private WindowState shownState = WindowState.Normal;

        /// <summary>Set until a window that started minimized comes up, which the system does without maximizing it.</summary>
        private bool maximizeWhenShown;

        /// <summary>Set while the window is in the tray because it was minimized.</summary>
        private bool minimizedToTray;

        public MainWindow()
        {
            this.InitializeComponent();
            foreach (var column in this.TorrentGrid.Columns)
            {
                this.defaultColumnWidths[column] = column.Width;
                column.PropertyChanged += this.OnColumnPropertyChanged;
            }

            if (Localization.IsRightToLeft)
            {
                this.FlowDirection = FlowDirection.RightToLeft;
                this.Classes.Add("rtl");
            }

            DragDrop.SetAllowDrop(this, true);
            this.AddHandler(DragDrop.DragOverEvent, OnDragOver);
            this.AddHandler(DragDrop.DropEvent, this.OnDrop);

            this.TorrentGrid.SelectionChanged += this.OnGridSelectionChanged;
            this.TorrentGrid.Sorting += this.OnGridSorting;
            this.DetailsSplitter.DragCompleted += this.OnDetailsSplitterDragCompleted;
            this.ContentGrid.SizeChanged += (_, _) => this.ApplyDetailsPaneHeight();
            this.Toolbar.SizeChanged += (_, _) => this.FitToolbar();
            this.FilterBox.SizeChanged += (_, _) => this.FitToolbar();
            this.SearchBox.KeyDown += this.OnSearchBoxKeyDown;
            this.DataContextChanged += this.OnDataContextChanged;
            this.PropertyChanged += this.OnWindowPropertyChanged;
            this.PositionChanged += (_, _) => this.OnPlacementChanged();
            this.settleTimer.Tick += (_, _) => this.SettlePlacement();

            this.Opened += (_, _) => this.FitColumns();
            this.BuildColumnsMenu();
        }

        /// <summary>Gets a value indicating whether the window is leaving the full screen to be hidden after it.</summary>
        public bool IsHiding { get; private set; }

        private MainWindowViewModel? ViewModel => this.viewModel;

        /// <summary>
        /// Gets a value indicating whether the window can go to the tray. An open dialog would go with it and not come back,
        /// and what opened it would wait for its answer until the program is started again.
        /// </summary>
        private bool CanGoToTray => this.OwnedWindows.Count == 0;

        /// <summary>Gets the dialog that is open, the last one when it has opened another.</summary>
        private Window? TopDialog
        {
            get
            {
                Window? top = null;
                while ((top ?? this).OwnedWindows.LastOrDefault(window => window.IsVisible) is { } dialog)
                {
                    top = dialog;
                }

                return top;
            }
        }

        private RowDefinition ListRow => this.ContentGrid.RowDefinitions[0];

        private RowDefinition DetailsRow => this.ContentGrid.RowDefinitions[2];

        private ColumnDefinition SearchColumn => this.ToolbarGrid.ColumnDefinitions[3];

        private DataGridColumn NameColumn => this.TorrentGrid.Columns[0];

        /// <summary>Brings the window back from the tray or the taskbar, and the dialog that is open to the front.</summary>
        public void RestoreFromTray()
        {
            this.IsHiding = false;
            this.Show();
            if (this.WindowState == WindowState.Minimized)
            {
                this.WindowState = this.shownState;
            }

            // The window takes no input while a dialog is open, and on macOS it would cover that.
            if (this.TopDialog is { } dialog)
            {
                dialog.Activate();
                return;
            }

            this.Activate();
            this.Focus();
        }

        /// <summary>Lets the window start as a button on the taskbar.</summary>
        public void StartMinimized()
        {
            this.maximizeWhenShown = this.shownState == WindowState.Maximized;
            this.WindowState = WindowState.Minimized;
        }

        /// <summary>Hides the window. On macOS it leaves the full screen first, or a black one would stay in its place.</summary>
        public override void Hide()
        {
            this.IsHiding = this.WindowState == WindowState.FullScreen && MacFullScreen.Leave(this);
            if (!this.IsHiding)
            {
                base.Hide();
            }
        }

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            this.SavePlacement();

            // The end of the session of the user is not the user closing the window: hiding it in the tray instead would keep
            // the computer from shutting down (issue #58). See App.OnShutdownRequested.
            var isEnding = e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown;
            if (!e.IsProgrammatic && !isEnding && this.ViewModel is { } viewModel)
            {
                // Close to tray keeps the torrents announcing; quitting happens through File > Exit or the tray menu.
                // Otherwise closing the window quits as File > Exit does, which stops the torrents and then closes it:
                // the app only ends when told to (so that the window can hide in the tray), and a window that just
                // closed would leave it running with no window, still announcing.
                e.Cancel = true;
                this.HideOrExit(viewModel);
                return;
            }

            base.OnClosing(e);
        }

        // ---- Keyboard -----------------------------------------------------------

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
            {
                this.SearchBox.Focus();
                this.SearchBox.SelectAll();
                e.Handled = true;
                return;
            }

            // The keys that edit text come here only when no text box took them.
            if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None && !e.Handled && e.Source is not TextBox
                && this.ViewModel?.RemoveSelectedCommand is { } remove && remove.CanExecute(null))
            {
                remove.Execute(null);
                e.Handled = true;
                return;
            }

            // Every Mac program has these two, from a menu in the menu bar that this one does without.
            if (OperatingSystem.IsMacOS() && e.KeyModifiers == KeyModifiers.Meta && !e.Handled && this.ViewModel is { } viewModel)
            {
                switch (e.Key)
                {
                    case Key.W:
                        this.SavePlacement();
                        this.HideOrExit(viewModel);
                        e.Handled = true;
                        return;
                    case Key.M when this.WindowState != WindowState.FullScreen:
                        this.WindowState = WindowState.Minimized;
                        e.Handled = true;
                        return;
                }
            }

            base.OnKeyDown(e);
        }

        // ---- Columns ------------------------------------------------------------

        /// <summary>
        /// Gets the name the saved column layout uses: the column's Tag, which is its English header, so a layout
        /// saved in one language still applies in another.
        /// </summary>
        private static string ColumnName(DataGridColumn column) => column.Tag as string ?? column.Header?.ToString() ?? string.Empty;

        /// <summary>Gets a point on the title bar of a window at <paramref name="position"/>.</summary>
        private static PixelPoint TitleBarOf(PixelPoint position) => new(position.X + 80, position.Y + 30);

        // ---- Drag and drop ------------------------------------------------------

        private static void OnDragOver(object? sender, DragEventArgs e)
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        /// <summary>What closing the window does.</summary>
        private void HideOrExit(MainWindowViewModel viewModel)
        {
            if (!viewModel.Settings.CloseToTray)
            {
                viewModel.ExitCommand.Execute(null);
            }
            else if (this.CanGoToTray)
            {
                this.Hide();
            }
        }

        // ---- View model wiring ----------------------------------------------

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (this.viewModel is not null)
            {
                this.viewModel.PropertyChanged -= this.OnViewModelPropertyChanged;
            }

            this.viewModel = this.DataContext as MainWindowViewModel;
            if (this.viewModel is null)
            {
                return;
            }

            this.viewModel.PropertyChanged += this.OnViewModelPropertyChanged;

            var settings = this.viewModel.Settings;
            this.RestorePlacement(settings.Window);
            this.detailsPaneHeight = Math.Max(DetailsPaneMinHeight, settings.DetailsPaneHeight);
            this.ApplyDetailsPaneHeight();
            this.ApplyColumnLayout(settings.Columns);
            if (settings.SortBy is { } path && this.TorrentGrid.Columns.Any(column => column.SortMemberPath == path))
            {
                var direction = settings.SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;
                this.viewModel.TorrentsView.SortDescriptions.Add(DataGridSortDescription.FromPath(path, direction));
            }
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainWindowViewModel.IsDetailsPaneVisible))
            {
                this.ApplyDetailsPaneHeight();
            }
        }

        private void OnGridSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (this.ViewModel is { } viewModel)
            {
                viewModel.SetSelection(this.TorrentGrid.SelectedItems?.OfType<TorrentItemViewModel>() ?? []);
            }
        }

        /// <summary>
        /// A click on a header sorts by it, the next one the other way round, and the third brings back the order the
        /// torrents were added in.
        /// </summary>
        private void OnGridSorting(object? sender, DataGridColumnEventArgs e)
        {
            if (this.ViewModel?.TorrentsView.SortDescriptions is { Count: 1 } sorts
                && sorts[0].Direction == ListSortDirection.Descending
                && sorts[0].PropertyPath == e.Column.SortMemberPath)
            {
                sorts.Clear();
                e.Handled = true;
            }

            // The arrow in the header takes its room from the text.
            this.FitColumns();
        }

        // ---- Toolbar ----------------------------------------------------------

        /// <summary>
        /// Shows the buttons without their texts where there is no room for all of the toolbar. The tooltips still say what
        /// each of them does, and screen readers know their names.
        /// </summary>
        private void FitToolbar()
        {
            const string iconsOnly = "icons-only";
            if (!this.Toolbar.Classes.Contains(iconsOnly))
            {
                this.toolbarButtonsWidth = this.ToolbarButtons.DesiredSize.Width;
            }

            var needed = this.toolbarButtonsWidth + this.FilterBox.DesiredSize.Width + this.SearchColumn.MaxWidth + this.ToolbarEnd.DesiredSize.Width;
            this.Toolbar.Classes.Set(iconsOnly, needed > this.ToolbarGrid.Bounds.Width);
        }

        // ---- Details pane -----------------------------------------------------

        /// <summary>
        /// Sizes the details row: the remembered height when the pane is shown (clamped so the list keeps
        /// its minimum), zero when it is hidden. The row is pixel-sized, so the splitter and the content agree.
        /// </summary>
        private void ApplyDetailsPaneHeight()
        {
            var row = this.DetailsRow;
            if (this.ViewModel is { IsDetailsPaneVisible: false })
            {
                row.MinHeight = 0;
                row.Height = new GridLength(0, GridUnitType.Pixel);
                return;
            }

            // On a very low screen both get less than their minimum, so that the buttons at the bottom of the pane are in reach.
            var room = this.ContentGrid.Bounds.Height - this.DetailsSplitter.Bounds.Height;
            var share = room > 0 ? Math.Min(1, room / (ListMinHeight + DetailsPaneMinHeight)) : 1;
            var height = room > 0 ? Math.Min(this.detailsPaneHeight, room - (ListMinHeight * share)) : this.detailsPaneHeight;
            this.ListRow.MinHeight = ListMinHeight * share;
            row.MinHeight = DetailsPaneMinHeight * share;
            row.Height = new GridLength(Math.Max(height, row.MinHeight), GridUnitType.Pixel);
        }

        private void OnDetailsSplitterDragCompleted(object? sender, VectorEventArgs e)
        {
            this.detailsPaneHeight = this.DetailsRow.ActualHeight;
            if (this.ViewModel is { } viewModel)
            {
                viewModel.ApplySettings(viewModel.Settings with { DetailsPaneHeight = this.detailsPaneHeight });
            }
        }

        // ---- Window placement -------------------------------------------------

        private void RestorePlacement(WindowPlacement placement)
        {
            PixelPoint? position = null;
            if (placement is { X: { } x, Y: { } y } && this.IsOnScreen(new PixelPoint((int)x, (int)y)))
            {
                position = new PixelPoint((int)x, (int)y);
                this.WindowStartupLocation = WindowStartupLocation.Manual;
                this.Position = position.Value;
            }
            else
            {
                this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            // First, as the size that was saved can be below the usual minimum on a small screen.
            var largest = ScreenFit.LargestSize(this, position is { } p ? TitleBarOf(p) : null) ?? Size.Infinity;
            this.MinWidth = Math.Min(this.MinWidth, largest.Width);
            this.MinHeight = Math.Min(this.MinHeight, largest.Height);
            this.Width = Math.Min(placement.Width >= this.MinWidth ? placement.Width : this.Width, largest.Width);
            this.Height = Math.Min(placement.Height >= this.MinHeight ? placement.Height : this.Height, largest.Height);

            // Until the window is moved or resized, what is saved is what was restored.
            this.normalPosition = position;
            this.normalSize = new Size(this.Width, this.Height);
            this.SettlePlacement();
            if (placement.IsMaximized)
            {
                this.shownState = WindowState.Maximized;
                this.WindowState = WindowState.Maximized;
            }
        }

        private bool IsOnScreen(PixelPoint point)
        {
            try
            {
                // The title bar must land on a monitor, otherwise the window would come back off-screen.
                return this.Screens.All.Any(screen => screen.WorkingArea.Contains(TitleBarOf(point)));
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Remembers where the window is while it is neither minimized nor maximized. The system moves and resizes a window
        /// it maximizes before it says that it did, so this looks once all of that has arrived.
        /// </summary>
        private void OnPlacementChanged()
        {
            if (this.placementChangeQueued)
            {
                return;
            }

            this.placementChangeQueued = true;
            Dispatcher.UIThread.Post(
                () =>
                {
                    this.placementChangeQueued = false;
                    if (this.WindowState == WindowState.Normal && this.IsVisible)
                    {
                        this.normalPosition = this.Position;
                        this.normalSize = this.ClientSize;
                        this.settleTimer.Stop();
                        this.settleTimer.Start();
                    }
                },
                DispatcherPriority.Background);
        }

        private void SettlePlacement()
        {
            this.settleTimer.Stop();
            this.settledPosition = this.normalPosition;
            this.settledSize = this.normalSize;
        }

        private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == ClientSizeProperty)
            {
                this.OnPlacementChanged();
            }
            else if (e.Property == WindowStateProperty)
            {
                if (this.WindowState != WindowState.Minimized)
                {
                    if (this.maximizeWhenShown && this.WindowState == WindowState.Normal)
                    {
                        Dispatcher.UIThread.Post(() => this.WindowState = WindowState.Maximized);
                    }

                    this.maximizeWhenShown = false;
                    this.shownState = this.WindowState;
                    if (this.WindowState == WindowState.FullScreen)
                    {
                        this.settleTimer.Stop();
                        this.normalPosition = this.settledPosition;
                        this.normalSize = this.settledSize;
                    }

                    this.OnPlacementChanged();

                    // macOS leaves a picture of the window in the Dock. A click on that brings back the window without what is
                    // in it, as for the program it is still in the tray.
                    if (this.minimizedToTray && !this.IsVisible)
                    {
                        this.Show();
                    }

                    this.minimizedToTray = false;
                    if (this.IsHiding)
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (this.IsHiding)
                            {
                                this.Hide();
                            }
                        });
                    }
                }
                else if (this.CanGoToTray && this.ViewModel is { Settings.MinimizeToTray: true })
                {
                    this.minimizedToTray = this.IsVisible;
                    this.Hide();
                }
            }
        }

        private void SavePlacement()
        {
            if (this.ViewModel is not { } viewModel)
            {
                return;
            }

            var sort = viewModel.TorrentsView.SortDescriptions.FirstOrDefault();
            var size = this.normalSize ?? this.ClientSize;
            var placement = new WindowPlacement
            {
                X = this.normalPosition?.X,
                Y = this.normalPosition?.Y,
                Width = size.Width,
                Height = size.Height,
                IsMaximized = this.shownState == WindowState.Maximized,
            };

            viewModel.ApplySettings(viewModel.Settings with
            {
                Window = placement,
                DetailsPaneHeight = this.detailsPaneHeight,
                Columns = this.CaptureColumnLayout(),
                SortBy = sort?.PropertyPath,
                SortDescending = sort?.Direction == ListSortDirection.Descending,
            });
        }

        /// <summary>Fills View > Columns with a check item per column; the Name column cannot be hidden.</summary>
        private void BuildColumnsMenu()
        {
            foreach (var column in this.TorrentGrid.Columns)
            {
                var item = new MenuItem
                {
                    Header = column.Header,
                    ToggleType = MenuItemToggleType.CheckBox,
                    IsEnabled = column != this.NameColumn,
                    StaysOpenOnClick = true,
                };
                item[!MenuItem.IsCheckedProperty] = column[!!DataGridColumn.IsVisibleProperty];
                this.ColumnsMenu.Items.Add(item);
            }
        }

        private void OnColumnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == DataGridColumn.IsVisibleProperty)
            {
                this.FitColumns();
            }
        }

        /// <summary>
        /// Translated texts can be longer than the English defaults allow for; widths the user set are kept. The header of a
        /// column that was hidden can be measured after the next layout only.
        /// </summary>
        private void FitColumns() => Dispatcher.UIThread.Post(
            () =>
            {
                foreach (var column in DataGridHeaders.Fit(this.TorrentGrid, this.HasDefaultWidth, this.WidthOfValues))
                {
                    this.fittedColumnWidths[column] = column.Width.Value;
                }
            },
            DispatcherPriority.Loaded);

        /// <summary>
        /// Gets a value indicating whether nobody has set the width of a column. Goes by the one it wants, and not by the one it
        /// has where the window is too narrow for all of them.
        /// </summary>
        private bool HasDefaultWidth(DataGridColumn column) =>
            column.Width.Value.Equals(this.defaultColumnWidths[column].Value)
                || (this.fittedColumnWidths.TryGetValue(column, out var fitted) && column.Width.Value.Equals(fitted));

        /// <summary>
        /// Gets the width of the longest a column usually shows: the names of the states, a client like most of them, and
        /// numbers with their units.
        /// </summary>
        private double WidthOfValues(DataGridColumn column)
        {
            string[] values = ColumnName(column) switch
            {
                "Status" => [.. Enum.GetValues<TorrentSessionState>().Select(DisplayNames.Of)],
                "Client" => ["qBittorrent 5.2.4"],
                "Uploaded" or "Downloaded" => [Formatting.Bytes(1000L * 1024 * 1024)],
                "Up speed" or "Down speed" => [Formatting.Speed((1000 * 1024) + 512)],
                "Ratio" => [Formatting.Ratio(1000)],
                _ => [],
            };
            if (values.Length == 0)
            {
                return 0;
            }

            // As in the styles of the list: the size of the text, and the space beside it. A state has an icon before it. The
            // rest is for what is lost where a pixel of the screen is not one of the window, as each part begins on a whole one.
            var padding = new Thickness(ColumnName(column) == "Status" ? 25 : 8, 0, 8 + 2, 0);
            var text = new TextBlock { FontFamily = this.TorrentGrid.FontFamily, FontSize = 13, Padding = padding };
            return values.Max(value =>
            {
                text.Text = value;
                text.Measure(Size.Infinity);
                return text.DesiredSize.Width;
            });
        }

        private void ApplyColumnLayout(IReadOnlyList<ColumnLayout> layouts)
        {
            if (layouts.Count == 0)
            {
                return;
            }

            var columns = this.TorrentGrid.Columns;
            var byName = new Dictionary<string, ColumnLayout>(StringComparer.Ordinal);
            foreach (var layout in layouts)
            {
                byName.TryAdd(layout.Name, layout);
            }

            foreach (var column in columns)
            {
                if (!byName.TryGetValue(ColumnName(column), out var layout))
                {
                    continue;
                }

                column.IsVisible = layout.IsVisible || column == this.NameColumn;
                if (layout.Width >= 40 && !column.Width.IsStar)
                {
                    column.Width = new DataGridLength(layout.Width);
                }
            }

            // Reorder only when the saved layout covers exactly the current columns.
            var names = columns.Select(ColumnName).ToHashSet(StringComparer.Ordinal);
            var ordered = layouts.Where(l => names.Contains(l.Name)).Select(l => l.Name).Distinct().OrderBy(n => byName[n].DisplayIndex).ToList();
            if (ordered.Count != columns.Count)
            {
                return;
            }

            for (var index = 0; index < ordered.Count; index++)
            {
                var column = columns.First(c => ColumnName(c) == ordered[index]);
                column.DisplayIndex = index;
            }
        }

        private List<ColumnLayout> CaptureColumnLayout() =>
            this.TorrentGrid.Columns.Select(column => new ColumnLayout
            {
                Name = ColumnName(column),
                IsVisible = column.IsVisible,
                Width = this.WidthToSave(column),
                DisplayIndex = column.DisplayIndex,
            }).ToList();

        /// <summary>
        /// Gets the width to remember. For a column that was only widened for its texts that is the default one: the next
        /// start can be in another language, where they need another width.
        /// </summary>
        private double WidthToSave(DataGridColumn column)
        {
            if (column.Width.IsStar)
            {
                return 0;
            }

            if (this.fittedColumnWidths.TryGetValue(column, out var fitted) && column.Width.Value.Equals(fitted))
            {
                return this.defaultColumnWidths[column].Value;
            }

            return column.Width.IsAbsolute ? column.Width.Value : column.ActualWidth;
        }

        private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                this.SearchBox.Clear();
                this.TorrentGrid.Focus();
                e.Handled = true;
            }
        }

        private async void OnDrop(object? sender, DragEventArgs e)
        {
            e.Handled = true;
            if (this.ViewModel is not { } viewModel)
            {
                return;
            }

            var files = e.DataTransfer.TryGetFiles();
            if (files is null)
            {
                return;
            }

            var paths = new List<string>();
            foreach (var file in files)
            {
                if (file.TryGetLocalPath() is { Length: > 0 } path)
                {
                    paths.Add(path);
                }
            }

            if (paths.Count > 0)
            {
                await viewModel.OpenFilesAsync(paths);
            }
        }
    }
}
