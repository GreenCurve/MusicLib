using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using MusicLib.Core;

namespace MusicLib.MacApp;

public sealed record TrackRow(Track Track, EffectiveState? State)
{
    public string Title => string.IsNullOrEmpty(State?.Title) ? Track.Title : State!.Title!;
    public string Artist => string.IsNullOrEmpty(State?.Artist) ? Track.Artist : State!.Artist!;
}

/// <summary>
/// Main macOS window mirroring MusicLib.WinApp/LibraryPage.xaml and MusicLib.AndroidApp/MainActivity.cs:
/// grey backdrop, floating search card + gear button, plain-text track list with teal selection,
/// floating player card, and slide-in settings panel.
/// </summary>
public sealed class MainWindowController : NSWindowController
{
    private const string PlayGlyph = "\u25B6";
    private const string PauseGlyph = "\u275A\u275A";
    private const double GearSize = 44;
    private const double Margin = 16;
    private const double Gap = 12;
    private const double SlideSeconds = 0.22;

    // Shares the same local data folder as MusicLib.Console on macOS (~/.local/share/MusicLib).
    private readonly string _dataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusicLib");
    private readonly string _defaultHome = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "MusicLib");

    private string DbPath => Path.Combine(_dataDir, "library.db3");

    private DeviceSettings _settings = null!;
    private readonly AudioPlayer _player = new();
    private List<TrackRow> _allRows = new();
    private List<TrackRow> _filteredRows = new();
    private string? _selectedHash;
    private bool _settingsOpen;
    private bool _userSeeking;
    private NSTimer? _progressTimer;

    // Views
    private readonly NSView _rootView = new() { WantsLayer = true };
    private readonly NSView _searchCard = MakeFloatingCard(10);
    private readonly NSSearchField _searchField = new();
    private readonly NSButton _gearButton = new();

    private readonly NSScrollView _listScroll = new();
    private readonly NSTableView _tableView = new();

    private readonly NSView _playerCard = MakeFloatingCard(16);
    private readonly NSImageView _coverView = new();
    private readonly NSTextField _coverPlaceholder = MakeLabel("\u266A", 30, UiColors.TextSecondary);
    private readonly NSTextField _artistLabel = MakeLabel("", 12, UiColors.TextSecondary);
    private readonly NSTextField _titleLabel = MakeLabel("Nothing selected", 16, UiColors.TextPrimary);
    private readonly NSSlider _volumeSlider = new();
    private readonly NSButton _playPauseButton = new();
    private readonly NSSlider _seekSlider = new();
    private readonly NSTextField _timeLabel = MakeLabel("0:00 / 0:00", 12, UiColors.TextSecondary);

    // Settings slide-in overlay
    private readonly NSView _settingsPanel = new() { WantsLayer = true, Hidden = true };
    private readonly NSTextField _pathBox = new();
    private readonly NSTextField _deviceLabel = MakeLabel("", 11, UiColors.TextSecondary);
    private readonly NSButton _importButton = new();
    private readonly NSButton _scanButton = new();
    private readonly NSTextField _statusLabel = MakeLabel("Ready", 12, UiColors.TextPrimary);

    public MainWindowController()
        : base(CreateWindow())
    {
        _settings = DeviceSettings.Load(Path.Combine(_dataDir, "settings.json"));
        _pathBox.StringValue = _settings.HomePath ?? _defaultHome;
        _deviceLabel.StringValue = $"Device: {_settings.DeviceName}  ({_settings.DeviceId[..8]})";

        BuildUi();
        HookEvents();

        _player.PlayStarted += RegisterPlay;
        _player.StateChanged += () => InvokeOnMainThread(UpdatePlayPauseGlyph);

        _progressTimer = NSTimer.CreateRepeatingScheduledTimer(0.15, _ => UpdateProgress());
        LoadTracks();
    }

    private static NSWindow CreateWindow()
    {
        var window = new NSWindow(
            new CGRect(0, 0, 820, 620),
            NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable,
            NSBackingStore.Buffered,
            false)
        {
            Title = "MusicLib",
            MinSize = new CGSize(560, 420)
        };
        window.Center();
        return window;
    }

    private void BuildUi()
    {
        var window = Window!;
        _rootView.Layer!.BackgroundColor = UiColors.Background.CGColor;
        window.ContentView = _rootView;

        // ---- Search card (top left, ~40% width) ----
        _searchField.PlaceholderString = "Search";
        _searchField.Bezeled = false;
        _searchField.DrawsBackground = false;
        _searchField.FocusRingType = NSFocusRingType.None;
        _searchField.TranslatesAutoresizingMaskIntoConstraints = false;
        _searchCard.AddSubview(_searchField);
        _rootView.AddSubview(_searchCard);

        // ---- Track list (plain text on grey backdrop) ----
        var column = new NSTableColumn("track") { ResizingMask = NSTableColumnResizing.Autoresizing };
        _tableView.AddColumn(column);
        _tableView.HeaderView = null;
        _tableView.BackgroundColor = NSColor.Clear;
        _tableView.SelectionHighlightStyle = NSTableViewSelectionHighlightStyle.None;
        _tableView.RowHeight = 56;
        _tableView.IntercellSpacing = new CGSize(0, 2);
        _tableView.DataSource = new TrackTableDataSource(() => _filteredRows);
        _tableView.Delegate = new TrackTableDelegate(
            () => _filteredRows,
            () => _selectedHash,
            row => SelectTrack(row));

        _listScroll.DocumentView = _tableView;
        _listScroll.DrawsBackground = false;
        _listScroll.HasVerticalScroller = true;
        _listScroll.TranslatesAutoresizingMaskIntoConstraints = false;
        _rootView.AddSubview(_listScroll);

        // ---- Floating player card (bottom) ----
        var coverContainer = new NSView { WantsLayer = true, TranslatesAutoresizingMaskIntoConstraints = false };
        coverContainer.Layer!.CornerRadius = 10;
        coverContainer.Layer.MasksToBounds = true;
        coverContainer.Layer.BackgroundColor = UiColors.CoverPlaceholderBg.CGColor;

        _coverPlaceholder.Alignment = NSTextAlignment.Center;
        _coverPlaceholder.TranslatesAutoresizingMaskIntoConstraints = false;
        coverContainer.AddSubview(_coverPlaceholder);

        _coverView.ImageScaling = NSImageScale.ProportionallyUpOrDown;
        _coverView.TranslatesAutoresizingMaskIntoConstraints = false;
        coverContainer.AddSubview(_coverView);

        _artistLabel.LineBreakMode = NSLineBreakMode.TruncatingTail;
        _titleLabel.LineBreakMode = NSLineBreakMode.TruncatingTail;

        var volumeIcon = MakeLabel("\U0001F50A", 14, UiColors.TextSecondary);
        _volumeSlider.MinValue = 0;
        _volumeSlider.MaxValue = 100;
        _volumeSlider.DoubleValue = 100;
        _volumeSlider.TranslatesAutoresizingMaskIntoConstraints = false;

        _playPauseButton.Title = PlayGlyph;
        _playPauseButton.BezelStyle = NSBezelStyle.Rounded;
        _playPauseButton.TranslatesAutoresizingMaskIntoConstraints = false;

        _seekSlider.MinValue = 0;
        _seekSlider.MaxValue = 1000;
        _seekSlider.DoubleValue = 0;
        _seekSlider.Continuous = true;
        _seekSlider.TranslatesAutoresizingMaskIntoConstraints = false;

        _timeLabel.TranslatesAutoresizingMaskIntoConstraints = false;

        var namesStack = new NSStackView(new NSView[] { _artistLabel, _titleLabel })
        {
            Orientation = NSUserInterfaceLayoutOrientation.Vertical,
            Alignment = NSLayoutAttribute.Leading,
            Spacing = 1,
            TranslatesAutoresizingMaskIntoConstraints = false
        };

        var topRow = new NSStackView(new NSView[] { namesStack, volumeIcon, _volumeSlider })
        {
            Orientation = NSUserInterfaceLayoutOrientation.Horizontal,
            Alignment = NSLayoutAttribute.CenterY,
            Spacing = 8,
            TranslatesAutoresizingMaskIntoConstraints = false
        };

        var bottomRow = new NSStackView(new NSView[] { _playPauseButton, _seekSlider, _timeLabel })
        {
            Orientation = NSUserInterfaceLayoutOrientation.Horizontal,
            Alignment = NSLayoutAttribute.CenterY,
            Spacing = 10,
            TranslatesAutoresizingMaskIntoConstraints = false
        };

        var rightStack = new NSStackView(new NSView[] { topRow, bottomRow })
        {
            Orientation = NSUserInterfaceLayoutOrientation.Vertical,
            Alignment = NSLayoutAttribute.Leading,
            Spacing = 10,
            TranslatesAutoresizingMaskIntoConstraints = false
        };

        _playerCard.AddSubview(coverContainer);
        _playerCard.AddSubview(rightStack);
        _rootView.AddSubview(_playerCard);

        // ---- Settings slide-in panel ----
        _settingsPanel.Layer!.BackgroundColor = UiColors.Background.CGColor;
        _settingsPanel.TranslatesAutoresizingMaskIntoConstraints = false;

        var settingsTitle = MakeLabel("Settings", 20, UiColors.TextPrimary);
        var pathLabel = MakeLabel("Library home (Syncthing folder)", 12, UiColors.TextSecondary);

        _pathBox.Bezeled = true;
        _pathBox.Editable = true;
        _pathBox.TranslatesAutoresizingMaskIntoConstraints = false;

        _importButton.Title = "Import...";
        _importButton.BezelStyle = NSBezelStyle.Rounded;
        _scanButton.Title = "Scan";
        _scanButton.BezelStyle = NSBezelStyle.Rounded;

        var buttonsRow = new NSStackView(new NSView[] { _importButton, _scanButton, _deviceLabel })
        {
            Orientation = NSUserInterfaceLayoutOrientation.Horizontal,
            Alignment = NSLayoutAttribute.CenterY,
            Spacing = 10,
            TranslatesAutoresizingMaskIntoConstraints = false
        };

        var settingsStack = new NSStackView(new NSView[] { settingsTitle, pathLabel, _pathBox, buttonsRow, _statusLabel })
        {
            Orientation = NSUserInterfaceLayoutOrientation.Vertical,
            Alignment = NSLayoutAttribute.Leading,
            Spacing = 10,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        _settingsPanel.AddSubview(settingsStack);
        _rootView.AddSubview(_settingsPanel);

        // ---- Floating gear button (always on top) ----
        _gearButton.Title = "\u2699";
        _gearButton.Bordered = false;
        _gearButton.WantsLayer = true;
        _gearButton.Layer!.CornerRadius = 10;
        _gearButton.Layer.BorderWidth = 1;
        _gearButton.Font = NSFont.SystemFontOfSize(18);
        _gearButton.TranslatesAutoresizingMaskIntoConstraints = false;
        ApplyGearStyle(open: false);
        _rootView.AddSubview(_gearButton);

        // ---- Constraints ----
        NSLayoutConstraint.ActivateConstraints(new[]
        {
            // Search card
            _searchCard.TopAnchor.ConstraintEqualTo(_rootView.TopAnchor, (nfloat)Margin),
            _searchCard.LeadingAnchor.ConstraintEqualTo(_rootView.LeadingAnchor, (nfloat)Margin),
            _searchCard.HeightAnchor.ConstraintEqualTo((nfloat)GearSize),
            _searchCard.WidthAnchor.ConstraintEqualTo(_rootView.WidthAnchor, 0.4f),

            _searchField.LeadingAnchor.ConstraintEqualTo(_searchCard.LeadingAnchor, 14),
            _searchField.TrailingAnchor.ConstraintEqualTo(_searchCard.TrailingAnchor, -12),
            _searchField.CenterYAnchor.ConstraintEqualTo(_searchCard.CenterYAnchor),

            // Gear button
            _gearButton.TopAnchor.ConstraintEqualTo(_rootView.TopAnchor, (nfloat)Margin),
            _gearButton.TrailingAnchor.ConstraintEqualTo(_rootView.TrailingAnchor, -(nfloat)Margin),
            _gearButton.WidthAnchor.ConstraintEqualTo((nfloat)GearSize),
            _gearButton.HeightAnchor.ConstraintEqualTo((nfloat)GearSize),

            // Track list
            _listScroll.TopAnchor.ConstraintEqualTo(_searchCard.BottomAnchor, (nfloat)Gap),
            _listScroll.LeadingAnchor.ConstraintEqualTo(_rootView.LeadingAnchor, (nfloat)Margin),
            _listScroll.TrailingAnchor.ConstraintEqualTo(_rootView.TrailingAnchor, -(nfloat)Margin),
            _listScroll.BottomAnchor.ConstraintEqualTo(_playerCard.TopAnchor, -(nfloat)Gap),

            // Player card
            _playerCard.LeadingAnchor.ConstraintEqualTo(_rootView.LeadingAnchor, (nfloat)Margin),
            _playerCard.TrailingAnchor.ConstraintEqualTo(_rootView.TrailingAnchor, -(nfloat)Margin),
            _playerCard.BottomAnchor.ConstraintEqualTo(_rootView.BottomAnchor, -(nfloat)Margin),

            coverContainer.LeadingAnchor.ConstraintEqualTo(_playerCard.LeadingAnchor, 14),
            coverContainer.TopAnchor.ConstraintEqualTo(_playerCard.TopAnchor, 14),
            coverContainer.BottomAnchor.ConstraintEqualTo(_playerCard.BottomAnchor, -14),
            coverContainer.WidthAnchor.ConstraintEqualTo(88),
            coverContainer.HeightAnchor.ConstraintEqualTo(88),

            _coverPlaceholder.CenterXAnchor.ConstraintEqualTo(coverContainer.CenterXAnchor),
            _coverPlaceholder.CenterYAnchor.ConstraintEqualTo(coverContainer.CenterYAnchor),
            _coverView.LeadingAnchor.ConstraintEqualTo(coverContainer.LeadingAnchor),
            _coverView.TrailingAnchor.ConstraintEqualTo(coverContainer.TrailingAnchor),
            _coverView.TopAnchor.ConstraintEqualTo(coverContainer.TopAnchor),
            _coverView.BottomAnchor.ConstraintEqualTo(coverContainer.BottomAnchor),

            rightStack.LeadingAnchor.ConstraintEqualTo(coverContainer.TrailingAnchor, 14),
            rightStack.TrailingAnchor.ConstraintEqualTo(_playerCard.TrailingAnchor, -14),
            rightStack.CenterYAnchor.ConstraintEqualTo(coverContainer.CenterYAnchor),
            topRow.WidthAnchor.ConstraintEqualTo(rightStack.WidthAnchor),
            bottomRow.WidthAnchor.ConstraintEqualTo(rightStack.WidthAnchor),
            _volumeSlider.WidthAnchor.ConstraintEqualTo(120),
            _playPauseButton.WidthAnchor.ConstraintEqualTo(42),
            _seekSlider.WidthAnchor.ConstraintGreaterThanOrEqualTo(120),

            // Settings overlay
            _settingsPanel.TopAnchor.ConstraintEqualTo(_rootView.TopAnchor),
            _settingsPanel.BottomAnchor.ConstraintEqualTo(_rootView.BottomAnchor),
            _settingsPanel.LeadingAnchor.ConstraintEqualTo(_rootView.LeadingAnchor),
            _settingsPanel.TrailingAnchor.ConstraintEqualTo(_rootView.TrailingAnchor),

            settingsStack.TopAnchor.ConstraintEqualTo(_settingsPanel.TopAnchor, (nfloat)Margin),
            settingsStack.LeadingAnchor.ConstraintEqualTo(_settingsPanel.LeadingAnchor, (nfloat)Margin),
            settingsStack.TrailingAnchor.ConstraintEqualTo(_settingsPanel.TrailingAnchor, -(nfloat)(Margin + GearSize + Gap)),
            _pathBox.WidthAnchor.ConstraintEqualTo(settingsStack.WidthAnchor),
            settingsTitle.HeightAnchor.ConstraintEqualTo((nfloat)GearSize),
        });
    }

    private void HookEvents()
    {
        _searchField.Changed += (_, _) => ApplyFilter();
        _gearButton.Activated += (_, _) => SetSettingsOpen(!_settingsOpen);
        _importButton.Activated += async (_, _) => await ImportFilesAsync();
        _scanButton.Activated += async (_, _) => await ScanAsync();
        _playPauseButton.Activated += (_, _) => _player.TogglePlayPause();
        _volumeSlider.Activated += (_, _) => _player.Volume = _volumeSlider.DoubleValue;
        _seekSlider.Activated += (_, _) =>
        {
            var evt = NSApplication.SharedApplication.CurrentEvent;
            _userSeeking = evt?.Type is NSEventType.LeftMouseDown or NSEventType.LeftMouseDragged;
            var fraction = _seekSlider.DoubleValue / 1000.0;
            _timeLabel.StringValue = FormatTimes((long)(fraction * _player.DurationMs), _player.DurationMs);
            if (!_userSeeking) _player.Seek(fraction);
        };
    }

    private string Status
    {
        set
        {
            _statusLabel.StringValue = value;
            if (value.Contains("rror", StringComparison.Ordinal)) SetSettingsOpen(true);
        }
    }

    private void ApplyGearStyle(bool open)
    {
        _gearButton.Layer!.BackgroundColor = (open ? UiColors.GearRed : UiColors.Card).CGColor;
        _gearButton.Layer.BorderColor = (open ? UiColors.GearRed : UiColors.CardStroke).CGColor;
        var tint = open ? NSColor.White : UiColors.TextPrimary;
        _gearButton.AttributedTitle = new NSAttributedString(
            "\u2699",
            new NSStringAttributes { ForegroundColor = tint, Font = NSFont.SystemFontOfSize(18) });
    }

    private void SetSettingsOpen(bool open)
    {
        if (_settingsOpen == open) return;
        _settingsOpen = open;
        ApplyGearStyle(open);

        var width = _rootView.Bounds.Width > 0 ? _rootView.Bounds.Width : 820;
        var startX = open ? width : 0;
        var endX = open ? 0 : width;

        _settingsPanel.Hidden = false;
        _settingsPanel.Layer!.RemoveAllAnimations();
        _settingsPanel.Layer.Transform = CATransform3D.MakeTranslation((nfloat)startX, 0, 0);

        NSAnimationContext.RunAnimation(ctx =>
        {
            ctx.Duration = SlideSeconds;
            ctx.TimingFunction = CAMediaTimingFunction.FromName(
                open ? CAMediaTimingFunction.EaseOut : CAMediaTimingFunction.EaseIn);
            _settingsPanel.Layer.Transform = CATransform3D.MakeTranslation((nfloat)endX, 0, 0);
        }, () =>
        {
            if (!_settingsOpen) _settingsPanel.Hidden = true;
        });
    }

    private LibraryHome PrepareHome()
    {
        var path = _pathBox.StringValue.Trim();
        if (string.IsNullOrEmpty(path)) path = _defaultHome;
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
            _allRows = db.GetAllTracks()
                .Select(t => new TrackRow(t, effective.GetValueOrDefault(t.Hash)))
                .OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
    }

    private void ApplyFilter()
    {
        var q = _searchField.StringValue.Trim();
        _filteredRows = q.Length == 0
            ? _allRows
            : _allRows
                .Where(r => r.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                            || r.Artist.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                .ToList();
        _tableView.ReloadData();
    }

    private void SelectTrack(TrackRow row)
    {
        _selectedHash = row.Track.Hash;
        _tableView.ReloadData();

        _artistLabel.StringValue = row.Artist;
        _titleLabel.StringValue = row.Title;
        _seekSlider.DoubleValue = 0;
        _timeLabel.StringValue = FormatTimes(0, row.Track.DurationSeconds * 1000L);
        SetCover(null);
        _ = LoadPlayerCoverAsync(row.Track);

        _player.Volume = _volumeSlider.DoubleValue;
        _player.Play(row.Track);
    }

    private async Task LoadPlayerCoverAsync(Track track)
    {
        var path = await CoverCache.GetAsync(track);
        InvokeOnMainThread(() =>
        {
            if (_selectedHash == track.Hash && path != null) SetCover(new NSImage(path));
        });
    }

    private void SetCover(NSImage? image)
    {
        _coverView.Image = image;
        _coverPlaceholder.Hidden = image != null;
    }

    private void UpdatePlayPauseGlyph()
    {
        _playPauseButton.Title = _player.IsPlaying ? PauseGlyph : PlayGlyph;
    }

    private void UpdateProgress()
    {
        if (_userSeeking || !_player.HasTrack) return;
        var duration = _player.DurationMs;
        if (duration <= 0) return;
        var current = _player.CurrentTimeMs;
        _seekSlider.DoubleValue = Math.Clamp(current / (double)duration * 1000.0, 0, 1000);
        _timeLabel.StringValue = FormatTimes(current, duration);
    }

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
            InvokeOnMainThread(() => Status = $"Error: {ex.Message}");
        }
    }

    private async Task ImportFilesAsync()
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.CanChooseFiles = true;
        panel.CanChooseDirectories = false;
        panel.AllowsMultipleSelection = true;
        panel.AllowedFileTypes = new[]
        {
            "mp3", "flac", "m4a", "ogg", "opus", "wav", "aac", "wma",
            "mp4", "mkv", "webm", "mov", "avi"
        };

        if (panel.RunModal() != 1 || panel.Urls.Length == 0) return;

        var paths = panel.Urls.Select(u => u.Path).Where(p => !string.IsNullOrEmpty(p)).Select(p => p!).ToList();
        var home = PrepareHome();
        var settings = _settings;
        var dbPath = DbPath;
        var tempDir = Path.Combine(_dataDir, "tmp");

        Status = $"Importing {paths.Count} file(s)...";
        _importButton.Enabled = false;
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
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
        finally
        {
            _importButton.Enabled = true;
        }
    }

    private async Task ScanAsync()
    {
        _scanButton.Enabled = false;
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
            _scanButton.Enabled = true;
        }
    }

    public void Shutdown()
    {
        _progressTimer?.Invalidate();
        _progressTimer?.Dispose();
        _progressTimer = null;
        _player.Dispose();
    }

    private static string FormatTimes(long elapsedMs, long totalMs) =>
        $"{FormatMs(elapsedMs)} / {FormatMs(totalMs)}";

    private static string FormatMs(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}"
            : $"{t.Minutes}:{t.Seconds:D2}";
    }

    private static NSView MakeFloatingCard(double radius)
    {
        var view = new NSView
        {
            WantsLayer = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        view.Layer!.BackgroundColor = UiColors.Card.CGColor;
        view.Layer.CornerRadius = (nfloat)radius;
        view.Layer.BorderWidth = 1;
        view.Layer.BorderColor = UiColors.CardStroke.CGColor;
        view.Layer.ShadowColor = NSColor.Black.CGColor;
        view.Layer.ShadowOpacity = 0.12f;
        view.Layer.ShadowRadius = 10;
        view.Layer.ShadowOffset = new CGSize(0, -3);
        return view;
    }

    private static NSTextField MakeLabel(string text, double size, NSColor color) =>
        new()
        {
            StringValue = text,
            Editable = false,
            Bezeled = false,
            DrawsBackground = false,
            Selectable = false,
            Font = NSFont.SystemFontOfSize((nfloat)size),
            TextColor = color,
            TranslatesAutoresizingMaskIntoConstraints = false
        };

    private sealed class TrackTableDataSource(Func<List<TrackRow>> getRows) : NSTableViewDataSource
    {
        public override nint GetRowCount(NSTableView tableView) => getRows().Count;
    }

    private sealed class TrackTableDelegate(
        Func<List<TrackRow>> getRows,
        Func<string?> getSelectedHash,
        Action<TrackRow> onSelect) : NSTableViewDelegate
    {
        private const string RowId = "MusicLibTrackRow";

        public override NSView GetViewForItem(NSTableView tableView, NSTableColumn tableColumn, nint row)
        {
            var rows = getRows();
            var item = rows[(int)row];
            var selected = item.Track.Hash == getSelectedHash();

            var view = tableView.MakeView(RowId, this) as TrackRowView ?? new TrackRowView { Identifier = RowId };
            view.Bind(item, selected);
            return view;
        }

        public override void SelectionDidChange(NSNotification notification)
        {
            if (notification.Object is not NSTableView table) return;
            var index = (int)table.SelectedRow;
            var rows = getRows();
            if (index >= 0 && index < rows.Count) onSelect(rows[index]);
        }
    }

    private sealed class TrackRowView : NSTableCellView
    {
        private readonly NSImageView _cover = new();
        private readonly NSTextField _placeholder = MakeLabel("\u266A", 18, UiColors.TextSecondary);
        private readonly NSTextField _title = MakeLabel("", 14, UiColors.TextPrimary);
        private readonly NSTextField _artist = MakeLabel("", 11, UiColors.TextSecondary);
        private string _boundHash = "";

        public TrackRowView()
        {
            var box = new NSView { WantsLayer = true, TranslatesAutoresizingMaskIntoConstraints = false };
            box.Layer!.CornerRadius = 6;
            box.Layer.MasksToBounds = true;
            box.Layer.BackgroundColor = UiColors.CoverPlaceholderBg.CGColor;

            _cover.ImageScaling = NSImageScale.ProportionallyUpOrDown;
            _cover.TranslatesAutoresizingMaskIntoConstraints = false;
            box.AddSubview(_placeholder);
            box.AddSubview(_cover);

            _title.LineBreakMode = NSLineBreakMode.TruncatingTail;
            _artist.LineBreakMode = NSLineBreakMode.TruncatingTail;

            var textStack = new NSStackView(new NSView[] { _title, _artist })
            {
                Orientation = NSUserInterfaceLayoutOrientation.Vertical,
                Alignment = NSLayoutAttribute.Leading,
                Spacing = 1,
                TranslatesAutoresizingMaskIntoConstraints = false
            };

            AddSubview(box);
            AddSubview(textStack);

            NSLayoutConstraint.ActivateConstraints(new[]
            {
                box.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, 8),
                box.CenterYAnchor.ConstraintEqualTo(CenterYAnchor),
                box.WidthAnchor.ConstraintEqualTo(44),
                box.HeightAnchor.ConstraintEqualTo(44),

                _placeholder.CenterXAnchor.ConstraintEqualTo(box.CenterXAnchor),
                _placeholder.CenterYAnchor.ConstraintEqualTo(box.CenterYAnchor),
                _cover.LeadingAnchor.ConstraintEqualTo(box.LeadingAnchor),
                _cover.TrailingAnchor.ConstraintEqualTo(box.TrailingAnchor),
                _cover.TopAnchor.ConstraintEqualTo(box.TopAnchor),
                _cover.BottomAnchor.ConstraintEqualTo(box.BottomAnchor),

                textStack.LeadingAnchor.ConstraintEqualTo(box.TrailingAnchor, 12),
                textStack.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, -8),
                textStack.CenterYAnchor.ConstraintEqualTo(CenterYAnchor),
            });
        }

        public void Bind(TrackRow row, bool selected)
        {
            _boundHash = row.Track.Hash;
            _title.StringValue = row.Title;
            _artist.StringValue = row.Artist;
            _title.TextColor = selected ? UiColors.Accent : UiColors.TextPrimary;
            _artist.TextColor = selected ? UiColors.Accent : UiColors.TextSecondary;

            _cover.Image = null;
            _placeholder.Hidden = false;
            if (row.Track.IsVideo)
            {
                var hash = row.Track.Hash;
                _ = Task.Run(async () =>
                {
                    var path = await CoverCache.GetAsync(row.Track);
                    if (path == null) return;
                    NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
                    {
                        if (_boundHash == hash)
                        {
                            _cover.Image = new NSImage(path);
                            _placeholder.Hidden = true;
                        }
                    });
                });
            }
        }
    }
}
