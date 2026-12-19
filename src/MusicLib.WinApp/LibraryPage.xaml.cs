using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using WinRT.Interop;
using MusicLib.Core;

namespace MusicLib.WinApp;

public sealed partial class LibraryPage : Page
{
    private const string DefaultHome = @"Documents\Music\MusicLib"; // relative to the user profile

    private readonly string _dataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusicLib");
    private DeviceSettings _settings = null!;
    private readonly ObservableCollection<TrackItem> _items = new();
    private List<TrackItem> _allItems = new();       // full library, alphabetical; _items is the filtered view
    private double _savedScrollOffset;
    private string? _selectedHash;

    private string DbPath => Path.Combine(_dataDir, "library.db3");

    public LibraryPage()
    {
        InitializeComponent();
        Loaded += OnPageLoaded;   // the shadow receiver can only be attached once the page is in the visual tree
        TrackList.ItemsSource = _items;
        ScrollBarDragGuard.Attach(TrackList);
        Player.PlayStarted += RegisterPlay;

        // Reuses the SAME local data folder as the console app, so this shares its
        // device id, index and settings rather than starting a brand-new "device".
        _settings = DeviceSettings.Load(Path.Combine(_dataDir, "settings.json"));
        PathBox.Text = _settings.HomePath
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DefaultHome);
        DeviceLabel.Text = $"Device: {_settings.DeviceName}  ({_settings.DeviceId[..8]})";
    }

    // The floating elements cast their shadow onto the grey backdrop. Doing this in the constructor throws
    // ("The parameter is incorrect") because RootGrid is not in the visual tree yet. It is purely cosmetic,
    // so a failure here must never take the page down: the cards just keep their thin outline.
    private bool _shadowAttached;

    private void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        if (_shadowAttached) return;
        _shadowAttached = true;
        try
        {
            if (Resources["FloatShadow"] is ThemeShadow shadow) shadow.Receivers.Add(RootGrid);
        }
        catch (Exception)
        {
            // no shadow, everything else works
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        LoadTracks();
    }

    private LibraryHome PrepareHome()
    {
        var path = PathBox.Text?.Trim();
        if (string.IsNullOrEmpty(path))
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DefaultHome);
        if (_settings.HomePath != path)
        {
            _settings.HomePath = path;
            _settings.Save();
        }
        var home = new LibraryHome(path);
        home.EnsureCreated();
        return home;
    }

    private void LoadTracks()
    {
        try
        {
            var home = PrepareHome();
            using var db = new LibraryDatabase(DbPath);
            var effective = StateSync.LoadEffective(db, _settings, home);
            var items = db.GetAllTracks()
                .Select(t => new TrackItem { Track = t, State = effective.GetValueOrDefault(t.Hash) })
                .OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)   // alphabetical by track name
                .ToList();
            _allItems = items;
            ApplyFilter();
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
    }

    // The gear swaps between two views of this same page: the main view (search, library, playback)
    // and the settings view, which slides in over it from the right and slides back out to the
    // right. Nothing is navigated away from or unloaded -- the main view is only collapsed once the
    // settings view fully covers it -- so the search text, list selection and the running player
    // all stay as they were, and music keeps playing while settings are open.
    private void OnToolsToggled(object sender, RoutedEventArgs e)
    {
        var settingsOpen = ToolsToggle.IsChecked == true;
        if (settingsOpen) _savedScrollOffset = LibraryScrollViewer()?.VerticalOffset ?? 0;
        AnimateSettings(settingsOpen);
    }

    private const int SlideMs = 220;
    private Storyboard? _slide;

    private void SetMainVisible(bool visible)
    {
        var v = visible ? Visibility.Visible : Visibility.Collapsed;
        SearchCard.Visibility = v;
        TrackList.Visibility = v;
        PlayerCard.Visibility = v;
    }

    private void AnimateSettings(bool open)
    {
        // Pressing the gear again mid-slide reverses from wherever the panel currently is.
        var current = SettingsSlide.X;
        _slide?.Stop();
        _slide = null;

        var width = ActualWidth;
        var animate = IsLoaded && width > 0;

        if (open)
        {
            if (ToolsPanel.Visibility != Visibility.Visible)
            {
                current = width;                      // start fully off-screen to the right
                ToolsPanel.Visibility = Visibility.Visible;
            }
            SetMainVisible(true);                     // stays visible underneath while sliding
        }
        else if (TrackList.Visibility != Visibility.Visible)
        {
            SetMainVisible(true);
            RestoreScroll();
        }

        var target = open ? 0 : width;

        void Finish()
        {
            SettingsSlide.X = target;
            if (open) SetMainVisible(false);          // fully covered now
            else ToolsPanel.Visibility = Visibility.Collapsed;
        }

        if (!animate)
        {
            Finish();
            return;
        }

        SettingsSlide.X = current;
        var animation = new DoubleAnimation
        {
            From = current,
            To = target,
            Duration = TimeSpan.FromMilliseconds(SlideMs),
            EasingFunction = new CubicEase { EasingMode = open ? EasingMode.EaseOut : EasingMode.EaseIn },
        };
        Storyboard.SetTarget(animation, SettingsSlide);
        Storyboard.SetTargetProperty(animation, "X");

        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Completed += (_, _) =>
        {
            if (_slide != storyboard) return;   // superseded by a newer toggle
            storyboard.Stop();
            _slide = null;
            Finish();
        };
        _slide = storyboard;
        storyboard.Begin();
    }

    // A collapsed ListView can come back at offset 0 on some systems, so the scroll position is
    // saved on the way out and re-applied once the list has been laid out again.
    private void RestoreScroll()
    {
        void Apply(object? s, object a)
        {
            TrackList.LayoutUpdated -= Apply;
            LibraryScrollViewer()?.ChangeView(null, _savedScrollOffset, null, disableAnimation: true);
        }
        TrackList.LayoutUpdated += Apply;
    }

    private ScrollViewer? LibraryScrollViewer() => FindDescendant<ScrollViewer>(TrackList);

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } nested) return nested;
        }
        return null;
    }

    // ---- search ----

    // Covers are loaded lazily, only for rows that are actually realized; they are cached on disk.
    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue) return;
        if (args.Item is TrackItem item) _ = item.EnsureCoverAsync();
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        var q = SearchBox.Text?.Trim() ?? "";
        var cmp = StringComparison.CurrentCultureIgnoreCase;
        var shown = q.Length == 0
            ? _allItems
            : _allItems.Where(i => i.Title.Contains(q, cmp) || i.Artist.Contains(q, cmp)).ToList();

        _items.Clear();
        foreach (var item in shown) _items.Add(item);
        // The list was rebuilt, so re-apply the highlight on the track that is playing.
        TrackList.SelectedItem = _items.FirstOrDefault(i => i.Track.Hash == _selectedHash);
    }

    // Every status message goes through here: the tools panel is hidden by default, so anything
    // that needs the user's attention (an error) opens it.
    private string Status
    {
        set
        {
            StatusText.Text = value;
            if (value.Contains("rror")) ToolsToggle.IsChecked = true;   // fires OnToolsToggled
        }
    }

    // Clicking a row selects it and starts playing it in the playback block below.
    private void OnTrackItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not TrackItem item) return;
        _selectedHash = item.Track.Hash;
        Player.Play(item);
    }

    // Plays are still counted and synced (no UI for it right now) so the data isn't lost
    // while the play-count display is switched off.
    private void RegisterPlay(Track track)
    {
        try
        {
            var home = PrepareHome();
            using var db = new LibraryDatabase(DbPath);
            db.RegisterPlay(track.Hash);
            StateSync.Export(db, _settings, home);
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
    }

    // ---- import ----

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { ViewMode = PickerViewMode.List };
        // Unpackaged apps have no implicit owner window, so the picker needs the HWND explicitly.
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));
        foreach (var ext in new[] { ".mp3", ".flac", ".m4a", ".ogg", ".opus", ".wav", ".aac", ".wma",
                                     ".mp4", ".mkv", ".webm", ".mov", ".avi" })
            picker.FileTypeFilter.Add(ext);

        var files = await picker.PickMultipleFilesAsync();
        if (files.Count == 0) return;

        var home = PrepareHome();
        var settings = _settings;
        var dbPath = DbPath;
        var tempDir = Path.Combine(_dataDir, "tmp");
        var paths = files.Select(f => f.Path).ToList();

        Status = $"Importing {paths.Count} file(s)...";
        ImportButton.IsEnabled = false;
        try
        {
            var summary = await Task.Run(() =>
            {
                using var db = new LibraryDatabase(dbPath);
                var importer = new LibraryImporter(db, home, tempDir);
                int copied = 0, duplicates = 0, failed = 0;
                foreach (var path in paths)
                {
                    try { if (importer.ImportFile(path).WasDuplicate) duplicates++; else copied++; }
                    catch (Exception) { failed++; }
                }
                var scan = new LibraryScanner().Scan(db, new[] { home.MediaDir });
                StateSync.Export(db, settings, home);
                return $"Imported {copied}, already had {duplicates}, failed {failed}. {scan}";
            });
            Status = summary;
            LoadTracks();
        }
        finally
        {
            ImportButton.IsEnabled = true;
        }
    }

    // ---- scan ----

    private async void OnScanClick(object sender, RoutedEventArgs e)
    {
        ScanButton.IsEnabled = false;
        Status = "Scanning...";
        try
        {
            var home = PrepareHome();
            var settings = _settings;
            var dbPath = DbPath;
            var result = await Task.Run(() =>
            {
                using var db = new LibraryDatabase(dbPath);
                var r = new LibraryScanner().Scan(db, new[] { home.MediaDir });
                StateSync.Export(db, settings, home);
                return r;
            });
            Status = $"Done: {result}";
            LoadTracks();
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
        finally
        {
            ScanButton.IsEnabled = true;
        }
    }
}
