using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using AndroidX.RecyclerView.Widget;
using MusicLib.Core;

// Needed to read/write real file paths (where Syncthing puts the files) on Android 11+.
[assembly: UsesPermission(Android.Manifest.Permission.ManageExternalStorage)]

namespace MusicLib.AndroidApp;

// SingleTop so tapping the playback notification reuses this window instead of stacking a new one.
[Activity(Label = "MusicLib", MainLauncher = true, LaunchMode = global::Android.Content.PM.LaunchMode.SingleTop)]
public class MainActivity : Activity
{
    private const int PickRequest = 1001;
    private const string DefaultHome = "/storage/emulated/0/Music/MusicLib";

    /// <summary>The track currently chosen in the list (what the playback block controls).</summary>
    private sealed record Selection(string FilePath, string Hash, string Title, string Artist, Track? Track);

    // header: search bar + settings gear
    private EditText _search = null!;
    private LinearLayout _searchCard = null!;       // the floating pill around the search box
    private FrameLayout _root = null!;
    private Button _gear = null!;
    private global::Android.Content.Res.ColorStateList? _gearDefaultTextColors;
    private bool _settingsOpen;

    // The two views the gear swaps between: the settings view slides in over the main view from
    // the right. They are only hidden (never removed), so the search text, list position,
    // selection and playback block keep their state while settings are open.
    private const int SlideMs = 220;
    private LinearLayout _mainPanel = null!;        // search + library + playback
    private LinearLayout _settingsPanel = null!;    // technical options
    private static readonly global::Android.Graphics.Color GearRed = global::Android.Graphics.Color.Argb(255, 209, 52, 56);

    // technical block
    private EditText _pathBox = null!;
    private TextView _deviceLabel = null!;
    private TextView _status = null!;
    private DeviceSettings _settings = null!;

    // track navigation block
    private TrackListAdapter _adapter = null!;
    private RecyclerView _list = null!;
    private LinearLayoutManager _layoutManager = null!;
    private List<TrackRow> _allRows = new();         // full library, alphabetical; the adapter shows the filtered view
    private global::Android.OS.IParcelable? _listState;

    // playback block
    private CoverView _cover = null!;
    private TextView _artistView = null!;
    private TextView _titleView = null!;
    private SeekBar _volumeBar = null!;
    private SeekBar _seekBar = null!;
    private Button _playPause = null!;
    private TextView _timeView = null!;

    private Selection? _selected;
    private PlaybackService? _service;
    private PlayerConnection? _connection;
    private bool _bound;
    private bool _userSeeking;
    private long _holdProgressUntil;       // SystemClock.ElapsedRealtime() deadline
    private const int HoldAfterSeekMs = 400;
    private const int ProgressTickMs = 200;
    private float? _pendingSeek;
    private Handler _handler = null!;
    private Java.Lang.Runnable _tick = null!;

    private const string PlayGlyph = "\u25B6";        // ▶
    private const string PauseGlyph = "\u275A\u275A";  // ❚❚

    // Every status message goes through here: the options live in the hidden settings view, so
    // anything that needs the user's attention (an error) opens it.
    private string Status
    {
        set
        {
            _status.Text = value;
            if (value.Contains("rror")) SetSettingsOpen(true);
        }
    }

    // The gear swaps between the main view (search, library, playback) and the settings view,
    // which slides in over it from the right and slides back out to the right. Nothing is rebuilt:
    // the main view is only hidden (once the settings view fully covers it), and playback lives in
    // PlaybackService, so the music keeps playing and everything is exactly as it was when you
    // come back.
    private void SetSettingsOpen(bool open)
    {
        if (_settingsOpen == open) return;
        _settingsOpen = open;

        var width = _root.Width > 0 ? _root.Width : Resources!.DisplayMetrics!.WidthPixels;
        var animate = _root.IsLaidOut;

        if (open)
        {
            _listState = _layoutManager.OnSaveInstanceState();
            _search.ClearFocus();
            (GetSystemService(Context.InputMethodService) as InputMethodManager)?.HideSoftInputFromWindow(_search.WindowToken, 0);

            if (_settingsPanel.Visibility != ViewStates.Visible)
            {
                _settingsPanel.TranslationX = width;   // start fully off-screen to the right
                _settingsPanel.Visibility = ViewStates.Visible;
            }

            if (animate)
            {
                _settingsPanel.Animate()!.TranslationX(0).SetDuration(SlideMs)!
                    .SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator())!
                    .WithEndAction(new Java.Lang.Runnable(() => { if (_settingsOpen) _mainPanel.Visibility = ViewStates.Gone; }));
            }
            else
            {
                _settingsPanel.TranslationX = 0;
                _mainPanel.Visibility = ViewStates.Gone;
            }

            _gear.BackgroundTintList = global::Android.Content.Res.ColorStateList.ValueOf(GearRed);
            _gear.SetTextColor(global::Android.Graphics.Color.White);
        }
        else
        {
            if (_mainPanel.Visibility != ViewStates.Visible)
            {
                _mainPanel.Visibility = ViewStates.Visible;
                if (_listState != null) _layoutManager.OnRestoreInstanceState(_listState);
            }

            if (animate)
            {
                _settingsPanel.Animate()!.TranslationX(width).SetDuration(SlideMs)!
                    .SetInterpolator(new global::Android.Views.Animations.AccelerateInterpolator())!
                    .WithEndAction(new Java.Lang.Runnable(() => { if (!_settingsOpen) _settingsPanel.Visibility = ViewStates.Gone; }));
            }
            else
            {
                _settingsPanel.Visibility = ViewStates.Gone;
            }

            _gear.BackgroundTintList = null;
            if (_gearDefaultTextColors != null) _gear.SetTextColor(_gearDefaultTextColors);
        }
    }

    private string DataDir => FilesDir!.AbsolutePath;
    private string DbPath => System.IO.Path.Combine(DataDir, "library.db3");

    private LibVLCSharp.Shared.MediaPlayer? Player => _service?.Player;

    private static bool HasAccess() => global::Android.OS.Environment.IsExternalStorageManager;

    private int Dp(int value) => (int)(value * Resources!.DisplayMetrics!.Density);

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        _settings = DeviceSettings.Load(System.IO.Path.Combine(DataDir, "settings.json"));

        // Android 13+: the playback notification needs this runtime permission to be visible.
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu &&
            CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != global::Android.Content.PM.Permission.Granted)
            RequestPermissions(new[] { global::Android.Manifest.Permission.PostNotifications }, 2001);

        CoverCache.Init(DataDir);

        // Layers in one frame, on the grey backdrop: the main view (search bar, library, player), the
        // settings view above it (slides in from the right) and the gear above both. Each view carries
        // its own padding so the settings view covers the whole screen while it slides.
        _root = new FrameLayout(this);
        _root.SetBackgroundColor(UiColors.Background);
        Window?.SetBackgroundDrawable(new global::Android.Graphics.Drawables.ColorDrawable(UiColors.Background));
        var topPad = 100;
        var gearSize = Dp(44);

        // ---- floating settings gear (always visible, above both views) ----
        _gear = new Button(this) { Text = "\u2699\uFE0E", TextSize = 18, ContentDescription = "Settings" };
        _gear.Background = FloatingBackground(10);   // the red "settings open" tint (below) is applied on top of this
        _gear.StateListAnimator = null;             // the stock button animator would reset the elevation
        _gear.Elevation = Dp(6);
        _gear.SetPadding(0, 0, 0, 0);
        _gear.SetTextColor(UiColors.TextPrimary);
        _gearDefaultTextColors = _gear.TextColors;

        // ---- main view: floating search bar + library + floating player ----
        _mainPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _mainPanel.SetPadding(Dp(16), topPad, Dp(16), Dp(16));
        _mainPanel.SetClipChildren(false);        // let the floating elements' shadows draw into the padding
        _mainPanel.SetClipToPadding(false);

        _search = new EditText(this) { Hint = "Search", ImeOptions = ImeAction.Search };
        _search.SetSingleLine(true);
        _search.Background = null;                  // the pill around it is the visible shape
        _search.SetTextColor(UiColors.TextPrimary);
        _search.SetHintTextColor(UiColors.TextSecondary);
        _search.SetPadding(Dp(20), 0, Dp(20), 0);

        _searchCard = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _searchCard.Background = FloatingBackground(10);
        _searchCard.Elevation = Dp(6);
        _searchCard.SetGravity(GravityFlags.CenterVertical);
        _searchCard.AddView(_search, new LinearLayout.LayoutParams(0, Dp(44), 1f));

        // the right-hand slot under the gear stays empty: the gear floats above it
        _mainPanel.AddView(_searchCard, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            RightMargin = gearSize + Dp(12),
            BottomMargin = Dp(12),
        });

        // track navigation: plain text on the grey (takes all remaining height)
        _list = new RecyclerView(this);
        _layoutManager = new LinearLayoutManager(this);
        _list.SetLayoutManager(_layoutManager);
        _adapter = new TrackListAdapter();
        _list.SetAdapter(_adapter);
        _mainPanel.AddView(_list, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        // floating 3, bottom: playback
        var playerCard = new LinearLayout(this) { Orientation = Orientation.Vertical };
        playerCard.Background = FloatingBackground(16);
        playerCard.Elevation = Dp(6);
        playerCard.SetPadding(Dp(14), Dp(14), Dp(14), Dp(14));
        playerCard.AddView(BuildPlayerBlock());
        _mainPanel.AddView(playerCard, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(12) });

        _root.AddView(_mainPanel, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // ---- settings view (technical), hidden until the gear is pressed ----
        _pathBox = new EditText(this) { Text = _settings.HomePath ?? DefaultHome };
        _pathBox.SetTextColor(UiColors.TextPrimary);
        _deviceLabel = new TextView(this) { TextSize = 11 };
        _deviceLabel.SetTextColor(UiColors.TextSecondary);

        var buttons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var grant = new Button(this) { Text = "Grant access" };
        var import = new Button(this) { Text = "Import..." };
        var scan = new Button(this) { Text = "Scan" };
        foreach (var b in new[] { grant, import, scan })
            buttons.AddView(b, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        _status = new TextView(this) { Text = "Ready" };
        _status.SetTextColor(UiColors.TextPrimary);

        var settingsTitle = new TextView(this) { Text = "Settings", TextSize = 20, Gravity = GravityFlags.CenterVertical };
        settingsTitle.SetTextColor(UiColors.TextPrimary);

        _settingsPanel = new LinearLayout(this) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
        _settingsPanel.SetPadding(Dp(16), topPad, Dp(16), Dp(16));
        _settingsPanel.SetBackgroundColor(UiColors.Background);   // opaque: covers the main view while sliding
        _settingsPanel.Clickable = true;                          // swallow touches so nothing underneath reacts
        // same height as the gear, so the title lines up with it
        _settingsPanel.AddView(settingsTitle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, gearSize)
        {
            RightMargin = gearSize + Dp(12),
        });
        _settingsPanel.AddView(_pathBox);
        _settingsPanel.AddView(_deviceLabel);
        _settingsPanel.AddView(buttons);
        _settingsPanel.AddView(_status);
        _root.AddView(_settingsPanel, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // gear last = on top of both views
        _root.AddView(_gear, new FrameLayout.LayoutParams(gearSize, gearSize, GravityFlags.Top | GravityFlags.End)
        {
            TopMargin = topPad,
            RightMargin = Dp(16),
        });

        SetContentView(_root);

        _gear.Click += (_, _) => SetSettingsOpen(!_settingsOpen);
        _search.TextChanged += (_, _) => ApplyFilter();
        grant.Click += (_, _) => RequestAccess();
        import.Click += (_, _) => PickFiles();
        scan.Click += async (_, _) => await ScanAsync(scan);
        _adapter.TrackClicked += row => SelectTrack(row);

        _playPause.Click += (_, _) => TogglePlayPause();
        _volumeBar.ProgressChanged += (_, e) =>
        {
            if (e.FromUser && Player is { } p) p.Volume = e.Progress;
        };
        _seekBar.StartTrackingTouch += (_, _) => _userSeeking = true;
        // Show the time under the thumb while dragging.
        _seekBar.ProgressChanged += (_, e) =>
        {
            if (e.FromUser && Player is { Length: > 0 } p)
                _timeView.Text = FormatTimes((long)(e.Progress / 1000.0 * p.Length), p.Length);
        };
        _seekBar.StopTrackingTouch += (_, e) =>
        {
            _holdProgressUntil = SystemClock.ElapsedRealtime() + HoldAfterSeekMs;
            _userSeeking = false;
            OnSeekReleased(e.SeekBar!.Progress / 1000f);
        };

        UpdatePlayerLabels();

        _handler = new Handler(Looper.MainLooper!);
        _tick = new Java.Lang.Runnable(UpdateProgress);
    }

    // Rounded, filled shape: the surface of the floating elements (and the cover placeholder).
    private global::Android.Graphics.Drawables.GradientDrawable RoundedBackground(
        global::Android.Graphics.Color fill, int radiusDp, bool outline)
    {
        var shape = new global::Android.Graphics.Drawables.GradientDrawable();
        shape.SetColor(fill);
        shape.SetCornerRadius(Dp(radiusDp));
        if (outline) shape.SetStroke(Dp(1), UiColors.CardStroke);
        return shape;
    }

    private global::Android.Graphics.Drawables.GradientDrawable FloatingBackground(int radiusDp)
        => RoundedBackground(UiColors.Card, radiusDp, outline: true);

    // Layout follows the playback schema: cover on the left; on the right, name/artist with the
    // volume control above, and play button + seekbar + time below.
    private View BuildPlayerBlock()
    {
        var block = new LinearLayout(this) { Orientation = Orientation.Horizontal };

        // Cover of the selected track: a frame of the video for video tracks, the placeholder icon otherwise.
        _cover = new CoverView(this, 32, Dp(10));
        block.AddView(_cover, new LinearLayout.LayoutParams(Dp(88), Dp(88)));

        var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
        right.SetPadding(Dp(12), 0, 0, 0);

        // top row: artist + track name | volume
        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);

        var names = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _artistView = new TextView(this) { TextSize = 12 };
        _titleView = new TextView(this) { TextSize = 16 };
        _artistView.SetTextColor(UiColors.TextSecondary);
        _titleView.SetTextColor(UiColors.TextPrimary);
        foreach (var t in new[] { _artistView, _titleView })
        {
            t.SetSingleLine(true);
            t.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
            names.AddView(t);
        }
        top.AddView(names, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var volumeIcon = new TextView(this) { Text = "\U0001F50A", TextSize = 16 };
        _volumeBar = new SeekBar(this) { Max = 100, Progress = 100 };
        top.AddView(volumeIcon);
        top.AddView(_volumeBar, new LinearLayout.LayoutParams(Dp(96), ViewGroup.LayoutParams.WrapContent));

        // bottom row: play | seekbar | time
        var bottom = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bottom.SetGravity(GravityFlags.CenterVertical);

        _playPause = new Button(this) { Text = PlayGlyph };
        _seekBar = new SeekBar(this) { Max = 1000 };
        _timeView = new TextView(this) { Text = FormatTimes(0, 0), TextSize = 12 };
        _timeView.SetTextColor(UiColors.TextSecondary);
        bottom.AddView(_playPause, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        bottom.AddView(_seekBar, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        bottom.AddView(_timeView);

        right.AddView(top, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        right.AddView(bottom, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(8) });
        block.AddView(right, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        return block;
    }

    protected override void OnStart()
    {
        base.OnStart();
        _connection = new PlayerConnection(OnServiceChanged);
        _bound = BindService(new Intent(this, typeof(PlaybackService)), _connection, Bind.AutoCreate);
        _handler.RemoveCallbacks(_tick);
        _handler.PostDelayed(_tick, ProgressTickMs);
    }

    protected override void OnStop()
    {
        base.OnStop();
        _handler.RemoveCallbacks(_tick);
        Detach();   // the service (and the music) keeps running without us
    }

    protected override void OnResume()
    {
        base.OnResume();
        Status = HasAccess() ? "All-files access: granted" : "All-files access: NOT granted — tap Grant access";
        _deviceLabel.Text = $"Device: {_settings.DeviceName}  ({_settings.DeviceId[..8]})";
        LoadTracks();
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        _handler.RemoveCallbacks(_tick);
        Detach();
        // Deliberately NOT stopping the player: it belongs to PlaybackService.
    }

    private LibraryHome PrepareHome()
    {
        var path = _pathBox.Text?.Trim();
        if (string.IsNullOrEmpty(path)) path = DefaultHome;
        if (_settings.HomePath != path)
        {
            _settings.HomePath = path;
            _settings.Save();
        }
        var home = new LibraryHome(path);
        home.EnsureCreated();
        return home;
    }

    private void RequestAccess()
    {
        if (HasAccess()) { Status = "Access already granted."; return; }
        var intent = new Intent(Settings.ActionManageAppAllFilesAccessPermission,
            global::Android.Net.Uri.Parse($"package:{PackageName}"));
        StartActivity(intent);
    }

    // ---- track navigation ----

    private void LoadTracks()
    {
        try
        {
            var home = PrepareHome();
            using var db = new LibraryDatabase(DbPath);
            var effective = StateSync.LoadEffective(db, _settings, home);
            var rows = db.GetAllTracks()
                .Select(t => new TrackRow(t, effective.GetValueOrDefault(t.Hash)))
                .OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)   // alphabetical by track name
                .ToList();
            _allRows = rows;
            ApplyFilter();
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
    }

    // The search bar narrows the list by title or artist; the full library stays in _allRows.
    private void ApplyFilter()
    {
        var q = _search.Text?.Trim() ?? "";
        var cmp = StringComparison.CurrentCultureIgnoreCase;
        _adapter.Submit(q.Length == 0
            ? _allRows
            : _allRows.Where(r => r.Title.Contains(q, cmp) || r.Artist.Contains(q, cmp)).ToList());
    }

    // The playback service only knows the file and tags, so look the track up for its cover.
    private Track? FindTrack(string hash)
    {
        if (string.IsNullOrEmpty(hash)) return null;
        var known = _allRows.FirstOrDefault(r => r.Track.Hash == hash)?.Track;
        if (known != null) return known;
        try
        {
            using var db = new LibraryDatabase(DbPath);
            return db.FindByHash(hash);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Tapping a row selects it and starts playing it.
    private void SelectTrack(TrackRow row)
    {
        _selected = new Selection(row.Track.FilePath, row.Track.Hash, row.Title, row.Artist, row.Track);
        _pendingSeek = null;
        _seekBar.Progress = 0;
        _timeView.Text = FormatTimes(0, 0);
        _adapter.SelectedHash = _selected.Hash;
        UpdatePlayerLabels();
        StartPlayback(_selected, restart: true);
    }

    // ---- playback ----

    private void StartPlayback(Selection track, bool restart)
    {
        var intent = new Intent(this, typeof(PlaybackService));
        intent.PutExtra("filePath", track.FilePath);
        intent.PutExtra("hash", track.Hash);
        intent.PutExtra("title", track.Title);
        intent.PutExtra("artist", track.Artist);
        intent.PutExtra(PlaybackService.ExtraRestart, restart);
        StartForegroundService(intent);
    }

    private void UpdatePlayerLabels()
    {
        _titleView.Text = _selected?.Title ?? "Nothing selected";
        _artistView.Text = _selected?.Artist ?? "";
        _cover.Bind(_selected?.Track);
    }

    private void TogglePlayPause()
    {
        if (_selected == null) return;
        var player = Player;
        if (player == null || string.IsNullOrEmpty(_service?.FilePath) ||
            player.State is LibVLCSharp.Shared.VLCState.Ended or LibVLCSharp.Shared.VLCState.Stopped or LibVLCSharp.Shared.VLCState.Error)
            StartPlayback(_selected, restart: true);
        else if (player.IsPlaying) player.Pause();
        else player.Play();
    }

    private void OnSeekReleased(float fraction)
    {
        var player = Player;
        if (player == null || _selected == null) return;
        if (player.State is LibVLCSharp.Shared.VLCState.Ended or LibVLCSharp.Shared.VLCState.Stopped)
        {
            // LibVLC tears the stream down at the end; restart it and apply the seek once it's playing.
            _pendingSeek = fraction;
            StartPlayback(_selected, restart: true);
        }
        else if (player.IsSeekable)
        {
            player.Position = fraction;
        }
    }

    private void OnServiceChanged(PlaybackService? service)
    {
        if (service == null) { _service = null; return; }   // service went away

        _service = service;
        service.Playing += OnServicePlaying;
        service.Paused += OnServicePaused;
        service.Ended += OnServiceEnded;

        // The service outlives this window: if it already has a track (rotation, notification tap,
        // coming back from the background), show it as the selection.
        if (!string.IsNullOrEmpty(service.FilePath) && (_selected == null || _selected.FilePath != service.FilePath))
        {
            _selected = new Selection(service.FilePath, service.Hash, service.Title, service.Artist, FindTrack(service.Hash));
            _adapter.SelectedHash = _selected.Hash;
            UpdatePlayerLabels();
        }

        var volume = service.Player?.Volume ?? -1;
        _volumeBar.Progress = volume < 0 ? 100 : Math.Min(volume, 100);

        // Playback may have started before we finished binding, so sync the UI to the current state.
        if (service.Player?.IsPlaying == true) HandlePlaying();
        else _playPause.Text = PlayGlyph;
    }

    private void Detach()
    {
        if (_service != null)
        {
            _service.Playing -= OnServicePlaying;
            _service.Paused -= OnServicePaused;
            _service.Ended -= OnServiceEnded;
            _service = null;
        }
        if (_bound && _connection != null)
        {
            UnbindService(_connection);
            _bound = false;
        }
    }

    private void OnServicePlaying() => RunOnUiThread(HandlePlaying);
    private void OnServicePaused() => RunOnUiThread(() => _playPause.Text = PlayGlyph);
    private void OnServiceEnded() => RunOnUiThread(() => _playPause.Text = PlayGlyph);

    private void HandlePlaying()
    {
        _playPause.Text = PauseGlyph;
        if (_service is { PlayRegistered: false } service)
        {
            service.PlayRegistered = true;
            RegisterPlay(service.Hash);
        }
        if (_pendingSeek is { } seek && Player is { IsSeekable: true } player)
        {
            player.Position = seek;
            _pendingSeek = null;
        }
    }

    private void UpdateProgress()
    {
        var player = Player;
        // Not while dragging, and not right after a seek (LibVLC reports the old position for a
        // moment, which made the thumb snap back).
        if (!_userSeeking && SystemClock.ElapsedRealtime() >= _holdProgressUntil
            && player != null && player.Length > 0 && !string.IsNullOrEmpty(_service?.FilePath))
        {
            _seekBar.Progress = (int)(player.Position * 1000);
            _timeView.Text = FormatTimes(player.Time, player.Length);
        }
        _handler.PostDelayed(_tick, ProgressTickMs);
    }

    private static string FormatTimes(long elapsedMs, long totalMs) => $"{FormatMs(elapsedMs)} / {FormatMs(totalMs)}";

    private static string FormatMs(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}"
            : $"{t.Minutes}:{t.Seconds:D2}";
    }

    // Plays are still counted and synced (no UI for it right now) so the data isn't lost
    // while the play-count display is switched off. Registered once, when playback first starts.
    private void RegisterPlay(string hash)
    {
        if (string.IsNullOrEmpty(hash)) return;
        try
        {
            var home = PrepareHome();
            using var db = new LibraryDatabase(DbPath);
            db.RegisterPlay(hash);
            StateSync.Export(db, _settings, home);
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
    }

    // ---- import via the system file picker (works with content:// URIs) ----

    private void PickFiles()
    {
        if (!HasAccess()) { Status = "Grant all-files access first."; return; }
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.PutExtra(Intent.ExtraMimeTypes, new[] { "audio/*", "video/*" });
        intent.PutExtra(Intent.ExtraAllowMultiple, true);
        StartActivityForResult(intent, PickRequest);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != PickRequest || resultCode != Result.Ok || data is null) return;

        var uris = new List<global::Android.Net.Uri>();
        if (data.ClipData != null)
            for (var i = 0; i < data.ClipData.ItemCount; i++)
            {
                var uri = data.ClipData.GetItemAt(i)?.Uri;
                if (uri != null) uris.Add(uri);
            }
        else if (data.Data != null) uris.Add(data.Data);

        _ = ImportAsync(uris);
    }

    private async Task ImportAsync(List<global::Android.Net.Uri> uris)
    {
        try
        {
            var home = PrepareHome();
            var settings = _settings;
            var dbPath = DbPath;
            var tempDir = System.IO.Path.Combine(DataDir, "tmp");
            var items = uris.Select(u => (Uri: u, Name: GetDisplayName(u))).ToList();

            Status = $"Importing {items.Count} file(s)...";
            var summary = await Task.Run(() =>
            {
                using var db = new LibraryDatabase(dbPath);
                var importer = new LibraryImporter(db, home, tempDir);
                int copied = 0, duplicates = 0, failed = 0;

                foreach (var (uri, name) in items)
                {
                    try
                    {
                        using var stream = ContentResolver!.OpenInputStream(uri);
                        if (stream == null) { failed++; continue; }
                        if (importer.ImportStream(stream, name).WasDuplicate) duplicates++; else copied++;
                    }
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
            Status = $"Import error: {ex.Message}";
        }
    }

    private string GetDisplayName(global::Android.Net.Uri uri)
    {
        using var cursor = ContentResolver!.Query(uri, new[] { OpenableColumns.DisplayName }, null, null, null);
        if (cursor != null && cursor.MoveToFirst())
        {
            var index = cursor.GetColumnIndex(OpenableColumns.DisplayName);
            if (index >= 0) return cursor.GetString(index) ?? "file";
        }
        return uri.LastPathSegment ?? "file";
    }

    // ---- scan ----

    private async Task ScanAsync(Button button)
    {
        if (!HasAccess()) { Status = "Grant all-files access first."; return; }

        button.Enabled = false;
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
            button.Enabled = true;
        }
    }
}
