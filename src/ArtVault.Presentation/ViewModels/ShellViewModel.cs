using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using ArtVault.Application.Abstractions;
using ArtVault.Domain;
using ArtVault.Domain.Entities;
using ArtVault.Presentation.Imaging;
using ArtVault.Presentation.Navigation;
using ArtVault.Presentation.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArtVault.Presentation.ViewModels;

public partial class ShellViewModel : ObservableObject, IDisposable
{
    private const string ReadOnlyTooltip = "Будет доступно на следующем этапе";

    private readonly IProfileManager? _profiles;
    private readonly string[] _allowedProfiles;
    private readonly NavigationHistory _history = new();
    private readonly SearchDebouncer _searchDebouncer = new(TimeSpan.FromMilliseconds(320));
    private readonly ImageLoader _images = new();
    private int _switchGeneration;
    private NavigationFrame _currentFrame = new(ShellViewKind.Home);
    private IShellContentViewModel? _content;
    private IProfileSession? _session;

    public ShellViewModel(
        AppKind appKind,
        CollectionProfile initialProfile = CollectionProfile.Classic,
        IProfileManager? profiles = null)
    {
        AppKind = appKind;
        _profiles = profiles;
        _profile = initialProfile;
        _allowedProfiles = [ProfileIds.Classic, ProfileIds.Mode16, ProfileIds.Mode18];

        Lightbox = new LightboxViewModel(_images);
        ReadOnlyTooltipText = ReadOnlyTooltip;
        RefreshChrome();
    }

    public AppKind AppKind { get; }
    public LightboxViewModel Lightbox { get; }
    public string ReadOnlyTooltipText { get; }
    public bool ShowProfileSwitcher => AppKind == AppKind.ArtVault;
    public bool ShowHiddenToggle => AppKind == AppKind.ArtVault && Profile == CollectionProfile.Classic;

    [ObservableProperty] private CollectionProfile? _profile;
    [ObservableProperty] private string _title = "ARTVAULT";
    [ObservableProperty] private string _logoPrimary = "ART";
    [ObservableProperty] private string _logoSecondary = "VAULT";
    [ObservableProperty] private string _logoMark = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string _profileLabel = "Classic";
    [ObservableProperty] private bool _isClassicSelected = true;
    [ObservableProperty] private bool _isMode16Selected;
    [ObservableProperty] private bool _isMode18Selected;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _canGoBack;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _searchPlaceholder = "Поиск…";
    [ObservableProperty] private bool _showHiddenTaggedArts;
    [ObservableProperty] private object? _currentContent;
    [ObservableProperty] private int _galleryRealizedCount;
    [ObservableProperty] private string _captureSection = "home";
    [ObservableProperty] private bool _isCaptureReady;
    [ObservableProperty] private string _diagnosticsLine = string.Empty;

    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = new();

    public bool IsNavAllActive => IsNavActive(ShellViewKind.AllArts);
    public bool IsNavGamesActive => _currentFrame.View is ShellViewKind.Games or ShellViewKind.Game or ShellViewKind.Character;
    public bool IsNavFoldersActive => _currentFrame.View is ShellViewKind.Folders or ShellViewKind.FolderArts;
    public bool IsNavTagsActive => _currentFrame.View is ShellViewKind.Tags or ShellViewKind.TagArts;
    public bool IsNavFavsActive => _currentFrame.View == ShellViewKind.Favorites;

    partial void OnProfileChanged(CollectionProfile? value) => RefreshChrome();

    partial void OnSearchTextChanged(string value) => _ = DebouncedSearchAsync();

    partial void OnShowHiddenTaggedArtsChanged(bool value)
    {
        if (_session is null) return;
        _session.Settings.ShowHiddenTaggedArts = value;
        _ = SaveSettingsAndReloadAsync();
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_profiles is null)
        {
            StatusText = "Нет ProfileManager.";
            return;
        }

        var id = ProfileIds.From(AppKind.ArtVault, Profile ?? CollectionProfile.Classic);
        await OpenProfileSafeAsync(id, restoreUi: true, ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SelectClassicAsync()
    {
        if (AppKind != AppKind.ArtVault) return;
        Profile = CollectionProfile.Classic;
        await OpenProfileSafeAsync(ProfileIds.Classic, restoreUi: true).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SelectMode18Async()
    {
        if (AppKind != AppKind.ArtVault) return;
        Profile = CollectionProfile.Mode18;
        await OpenProfileSafeAsync(ProfileIds.Mode18, restoreUi: true).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SelectMode16Async()
    {
        if (AppKind != AppKind.ArtVault) return;
        Profile = CollectionProfile.Mode16;
        await OpenProfileSafeAsync(ProfileIds.Mode16, restoreUi: true).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task NavigateHomeAsync() => NavigateAsync(new NavigationFrame(ShellViewKind.Home), pushHistory: true);

    [RelayCommand]
    private Task NavigateAllArtsAsync() => NavigateAsync(new NavigationFrame(ShellViewKind.AllArts), pushHistory: true);

    [RelayCommand]
    private Task NavigateGamesAsync() => NavigateAsync(new NavigationFrame(ShellViewKind.Games), pushHistory: true);

    [RelayCommand]
    private Task NavigateFoldersAsync() => NavigateAsync(new NavigationFrame(ShellViewKind.Folders), pushHistory: true);

    [RelayCommand]
    private Task NavigateTagsAsync() => NavigateAsync(new NavigationFrame(ShellViewKind.Tags), pushHistory: true);

    [RelayCommand]
    private Task NavigateFavoritesAsync() => NavigateAsync(new NavigationFrame(ShellViewKind.Favorites), pushHistory: true);

    [RelayCommand]
    private async Task GoBackAsync()
    {
        if (!_history.TryPop(out var frame))
            return;
        await NavigateAsync(frame, pushHistory: false).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task BreadcrumbNavigateAsync(BreadcrumbItem? item)
    {
        if (item?.NavigateTo is not NavigationFrame frame)
            return Task.CompletedTask;
        return NavigateAsync(frame, pushHistory: true);
    }

    [RelayCommand]
    private void DisabledAdd() { }

    [RelayCommand]
    private void DisabledImport() { }

    [RelayCommand]
    private void DisabledEdit() { }

    [RelayCommand]
    private void DisabledDelete() { }

    public Task OpenGameAsync(string gameId) =>
        NavigateAsync(new NavigationFrame(ShellViewKind.Game, GameId: gameId), pushHistory: true);

    public Task OpenCharacterAsync(long characterId)
    {
        var gameId = _currentFrame.GameId ?? _session?.UiState.GameId;
        return NavigateAsync(new NavigationFrame(ShellViewKind.Character, gameId, characterId), pushHistory: true);
    }

    public Task OpenFolderAsync(long folderId) =>
        NavigateAsync(new NavigationFrame(ShellViewKind.FolderArts, FolderId: folderId), pushHistory: true);

    public Task OpenTagAsync(string tag) =>
        NavigateAsync(new NavigationFrame(ShellViewKind.TagArts, TagFilter: tag), pushHistory: true);

    private async Task OpenProfileSafeAsync(string profileId, bool restoreUi = false, CancellationToken ct = default)
    {
        if (_profiles is null) return;
        if (!_allowedProfiles.Contains(profileId, StringComparer.Ordinal))
            throw new InvalidOperationException($"Profile '{profileId}' is not allowed in this application.");

        var gen = Interlocked.Increment(ref _switchGeneration);
        IsBusy = true;
        StatusText = $"Переключение на {ProfileIds.DisplayName(profileId)}…";
        try
        {
            if (_session is not null)
                PersistUiState();
            if (_profiles.Current is { } prev)
                await prev.SaveUiStateAsync(ct).ConfigureAwait(true);

            Lightbox.CloseCommand.Execute(null);
            _images.ClearCache();
            _history.Clear();

            var session = await _profiles.SwitchAsync(profileId, ct).ConfigureAwait(true);
            if (gen != _switchGeneration) return;

            _session = session;
            Lightbox.BindSession(session);
            ShowHiddenTaggedArts = session.Settings.ShowHiddenTaggedArts;
            ProfileLabel = ProfileIds.DisplayName(profileId);
            StatusText = $"Профиль {ProfileIds.DisplayName(profileId)} открыт.";

            NavigationFrame frame;
            if (restoreUi)
            {
                frame = FrameFromUiState(session.UiState);
                SearchText = session.UiState.Search ?? string.Empty;
            }
            else
            {
                frame = new NavigationFrame(ShellViewKind.Home);
                SearchText = string.Empty;
            }

            await NavigateAsync(frame, pushHistory: false, ct).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = "Ошибка профиля: " + ex.Message;
        }
        finally
        {
            if (gen == _switchGeneration)
                IsBusy = false;
        }
    }

    private async Task NavigateAsync(NavigationFrame frame, bool pushHistory, CancellationToken ct = default)
    {
        if (_session is null) return;

        if (pushHistory && _currentFrame.View != ShellViewKind.Home)
            _history.Push(_currentFrame with { Search = SearchText });

        var clearSearchViews = frame.View is ShellViewKind.Home or ShellViewKind.Games
            or ShellViewKind.Folders or ShellViewKind.Tags or ShellViewKind.Favorites;
        if (clearSearchViews)
        {
            SearchText = string.Empty;
            frame = frame with { Search = string.Empty };
        }

        _currentFrame = frame with { Search = SearchText };
        CaptureSection = frame.View switch
        {
            ShellViewKind.Home => "home",
            ShellViewKind.AllArts => "all",
            ShellViewKind.Games => "games",
            ShellViewKind.Game => "game",
            ShellViewKind.Character => "character",
            ShellViewKind.Folders => "folders",
            ShellViewKind.FolderArts => "folder-arts",
            ShellViewKind.Tags => "tags",
            ShellViewKind.TagArts => "tag-arts",
            ShellViewKind.Favorites => "favorites",
            _ => "home"
        };
        CanGoBack = frame.View != ShellViewKind.Home;
        UpdateSearchPlaceholder();
        UpdateNavActiveFlags();
        BuildBreadcrumbs();
        PersistUiState();
        UpdateCaptureReady();

        _content = CreateContentViewModel(frame);
        CurrentContent = _content;
        await _content.LoadAsync(ct).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(SearchText))
            await _content.ApplySearchAsync(SearchText, ct).ConfigureAwait(true);

        AttachGalleryTelemetry(_content);
        StatusText = string.Empty;
        UpdateCaptureReady();
    }

    private IShellContentViewModel CreateContentViewModel(NavigationFrame frame)
    {
        if (_session is null) throw new InvalidOperationException("No session.");

        var accent = GetAccentBrush();
        void OpenLightbox(ArtTileViewModel tile, IReadOnlyList<Art> arts)
        {
            var idx = arts.ToList().FindIndex(a => a.Id == tile.Art.Id);
            Lightbox.Open(arts, Math.Max(0, idx));
        }

        return frame.View switch
        {
            ShellViewKind.Home => new HomeViewModel(_session, _images, accent,
                OpenGameAsync, NavigateAllArtsAsync, NavigateFavoritesAsync, OpenLightbox),
            ShellViewKind.AllArts => new AllArtsViewModel(_session, _images, OpenLightbox),
            ShellViewKind.Games => new GamesGridViewModel(_session, accent, OpenGameAsync),
            ShellViewKind.Game => new GameDetailViewModel(_session, _images, frame.GameId!, accent,
                OpenCharacterAsync, OpenLightbox),
            ShellViewKind.Character => new CharacterDetailViewModel(_session, _images, frame.CharacterId!.Value, OpenLightbox),
            ShellViewKind.Folders => new FoldersViewModel(_session, OpenFolderAsync),
            ShellViewKind.FolderArts => new FolderArtsViewModel(_session, _images, frame.FolderId!.Value, OpenLightbox),
            ShellViewKind.Tags => new TagsViewModel(_session, accent, OpenTagAsync),
            ShellViewKind.TagArts => new TagArtsViewModel(_session, _images, frame.TagFilter!, OpenLightbox),
            ShellViewKind.Favorites => new FavoritesViewModel(_session, _images, OpenLightbox),
            _ => new HomeViewModel(_session, _images, accent, OpenGameAsync, NavigateAllArtsAsync, NavigateFavoritesAsync, OpenLightbox)
        };
    }

    private Brush GetAccentBrush()
    {
        if (System.Windows.Application.Current?.TryFindResource("AccentBrush") is Brush b)
            return b;
        return Brushes.Gold;
    }

    private async Task DebouncedSearchAsync()
    {
        await _searchDebouncer.DebounceAsync(async ct =>
        {
            if (_content is null) return;
            await System.Windows.Application.Current.Dispatcher.InvokeAsync(async () =>
            {
                _currentFrame = _currentFrame with { Search = SearchText };
                PersistUiState();
                await _content.ApplySearchAsync(SearchText, ct).ConfigureAwait(true);
            });
        }).ConfigureAwait(false);
    }

    private async Task SaveSettingsAndReloadAsync()
    {
        if (_session is null || _content is null) return;
        await _session.SaveSettingsAsync().ConfigureAwait(true);
        await _content.LoadAsync().ConfigureAwait(true);
    }

    private void PersistUiState()
    {
        if (_session is null) return;
        _session.UiState.View = _currentFrame.View switch
        {
            ShellViewKind.Home => "home",
            ShellViewKind.AllArts => "all",
            ShellViewKind.Games => "games",
            ShellViewKind.Game => "game",
            ShellViewKind.Character => "char",
            ShellViewKind.Folders => "cats",
            ShellViewKind.FolderArts => "cat",
            ShellViewKind.Tags => "tags",
            ShellViewKind.TagArts => "tags",
            ShellViewKind.Favorites => "favs",
            _ => "home"
        };
        _session.UiState.GameId = _currentFrame.GameId;
        _session.UiState.CharacterId = _currentFrame.CharacterId;
        _session.UiState.FolderId = _currentFrame.FolderId;
        _session.UiState.TagFilter = _currentFrame.TagFilter;
        _session.UiState.Search = SearchText;
        _session.UiState.Sort = _session.UiState.Sort;
        if (_telemetryGallery is not null)
        {
            _session.UiState.AnchorArtId = _telemetryGallery.LastAnchorArtId;
            _session.UiState.AnchorOffsetY = _telemetryGallery.LastAnchorOffsetY;
            _session.UiState.ScrollOffset = _telemetryGallery.LastAnchorOffsetY;
        }

        _ = _session.SaveUiStateAsync();
    }

    private static NavigationFrame FrameFromUiState(ProfileUiState ui) => ui.View switch
    {
        "all" => new(ShellViewKind.AllArts, Search: ui.Search),
        "games" => new(ShellViewKind.Games, Search: ui.Search),
        "game" => new(ShellViewKind.Game, ui.GameId, Search: ui.Search),
        "char" => new(ShellViewKind.Character, ui.GameId, ui.CharacterId, Search: ui.Search),
        "cats" => new(ShellViewKind.Folders, Search: ui.Search),
        "cat" => new(ShellViewKind.FolderArts, FolderId: ui.FolderId, Search: ui.Search),
        "tags" when !string.IsNullOrWhiteSpace(ui.TagFilter) => new(ShellViewKind.TagArts, TagFilter: ui.TagFilter, Search: ui.Search),
        "tags" => new(ShellViewKind.Tags, Search: ui.Search),
        "favs" => new(ShellViewKind.Favorites, Search: ui.Search),
        _ => new(ShellViewKind.Home)
    };

    private void BuildBreadcrumbs()
    {
        Breadcrumbs.Clear();
        var frame = _currentFrame;
        _ = BuildBreadcrumbsAsync(frame);
    }

    private async Task BuildBreadcrumbsAsync(NavigationFrame frame)
    {
        Breadcrumbs.Clear();
        switch (frame.View)
        {
            case ShellViewKind.Home:
                Breadcrumbs.Add(new BreadcrumbItem { Label = "Главная", IsCurrent = true });
                break;
            case ShellViewKind.AllArts:
                Breadcrumbs.Add(new BreadcrumbItem { Label = "Все арты", IsCurrent = true });
                break;
            case ShellViewKind.Favorites:
                Breadcrumbs.Add(new BreadcrumbItem { Label = "❤ Избранное", IsCurrent = true });
                break;
            case ShellViewKind.Games:
                Breadcrumbs.Add(new BreadcrumbItem { Label = "Игры", IsCurrent = true });
                break;
            case ShellViewKind.Game:
            {
                var name = frame.GameId ?? "?";
                if (_session is not null && frame.GameId is not null)
                {
                    var g = await _session.Games.GetAsync(frame.GameId).ConfigureAwait(true);
                    if (g is not null) name = g.Name;
                }

                Breadcrumbs.Add(new BreadcrumbItem { Label = "Игры", NavigateTo = new(ShellViewKind.Games) });
                Breadcrumbs.Add(new BreadcrumbItem { Label = name, IsCurrent = true });
                break;
            }
            case ShellViewKind.Character:
            {
                var gameLabel = frame.GameId ?? "Игра";
                var charLabel = "Персонаж";
                if (_session is not null)
                {
                    if (frame.GameId is not null)
                    {
                        var g = await _session.Games.GetAsync(frame.GameId).ConfigureAwait(true);
                        if (g is not null) gameLabel = g.Name;
                    }

                    if (frame.CharacterId is long cid)
                    {
                        var c = await _session.Characters.GetAsync(cid).ConfigureAwait(true);
                        if (c is not null) charLabel = c.Name;
                    }
                }

                Breadcrumbs.Add(new BreadcrumbItem { Label = "Игры", NavigateTo = new(ShellViewKind.Games) });
                Breadcrumbs.Add(new BreadcrumbItem
                {
                    Label = gameLabel,
                    NavigateTo = new(ShellViewKind.Game, frame.GameId)
                });
                Breadcrumbs.Add(new BreadcrumbItem { Label = charLabel, IsCurrent = true });
                break;
            }
            case ShellViewKind.Folders:
                Breadcrumbs.Add(new BreadcrumbItem { Label = "Папки", IsCurrent = true });
                break;
            case ShellViewKind.FolderArts:
            {
                var folderLabel = "Папка";
                if (_session is not null && frame.FolderId is long fid)
                {
                    var f = await _session.Folders.GetAsync(fid).ConfigureAwait(true);
                    if (f is not null) folderLabel = f.Name;
                }

                Breadcrumbs.Add(new BreadcrumbItem { Label = "Папки", NavigateTo = new(ShellViewKind.Folders) });
                Breadcrumbs.Add(new BreadcrumbItem { Label = folderLabel, IsCurrent = true });
                break;
            }
            case ShellViewKind.Tags:
                Breadcrumbs.Add(new BreadcrumbItem { Label = "Теги", IsCurrent = true });
                break;
            case ShellViewKind.TagArts:
                Breadcrumbs.Add(new BreadcrumbItem { Label = "Теги", NavigateTo = new(ShellViewKind.Tags) });
                Breadcrumbs.Add(new BreadcrumbItem { Label = frame.TagFilter ?? "?", IsCurrent = true });
                break;
        }
    }

    private void UpdateSearchPlaceholder()
    {
        SearchPlaceholder = _currentFrame.View switch
        {
            ShellViewKind.AllArts => "Поиск артов…",
            ShellViewKind.Game => "Поиск персонажа…",
            ShellViewKind.Character => "Поиск артов…",
            ShellViewKind.Favorites => "Поиск…",
            _ => "Поиск…"
        };
    }

    private void UpdateNavActiveFlags()
    {
        OnPropertyChanged(nameof(IsNavAllActive));
        OnPropertyChanged(nameof(IsNavGamesActive));
        OnPropertyChanged(nameof(IsNavFoldersActive));
        OnPropertyChanged(nameof(IsNavTagsActive));
        OnPropertyChanged(nameof(IsNavFavsActive));
    }

    private bool IsNavActive(ShellViewKind kind) => _currentFrame.View == kind;

    private void RefreshChrome()
    {
        IsClassicSelected = Profile == CollectionProfile.Classic;
        IsMode16Selected = Profile == CollectionProfile.Mode16;
        IsMode18Selected = Profile == CollectionProfile.Mode18;
        if (Profile == CollectionProfile.Mode16)
        {
            Title = "ARTVAULT ◈";
            LogoMark = "◈";
            ProfileLabel = "16+";
        }
        else if (Profile == CollectionProfile.Mode18)
        {
            Title = "ARTVAULT ✦";
            LogoMark = "✦";
            ProfileLabel = "18+";
        }
        else
        {
            Title = "ARTVAULT";
            LogoMark = string.Empty;
            ProfileLabel = "Classic";
        }
    }

    private ArtGalleryViewModel? _telemetryGallery;

    private void AttachGalleryTelemetry(IShellContentViewModel? content)
    {
        if (_telemetryGallery is not null)
        {
            _telemetryGallery.PropertyChanged -= OnGalleryTelemetryChanged;
            _telemetryGallery.ScrollAnchorChanged -= OnGalleryScrollAnchor;
        }

        _telemetryGallery = ResolveGallery(content);
        GalleryRealizedCount = _telemetryGallery?.RealizedContainerCount ?? 0;

        if (_telemetryGallery is not null)
        {
            _telemetryGallery.PropertyChanged += OnGalleryTelemetryChanged;
            _telemetryGallery.ScrollAnchorChanged += OnGalleryScrollAnchor;
            if (_session?.UiState.AnchorArtId is long aid)
                _telemetryGallery.SetPendingAnchor(aid, _session.UiState.AnchorOffsetY);
        }
    }

    private void OnGalleryScrollAnchor(long? id, double offset)
    {
        if (_session is null) return;
        _session.UiState.AnchorArtId = id;
        _session.UiState.AnchorOffsetY = offset;
        UpdateCaptureReady();
    }

    private static ArtGalleryViewModel? ResolveGallery(IShellContentViewModel? content) => content switch
    {
        AllArtsViewModel a => a.Gallery,
        FavoritesViewModel f => f.Gallery,
        CharacterDetailViewModel c => c.Gallery,
        GameDetailViewModel g => g.Gallery,
        FolderArtsViewModel fo => fo.Gallery,
        TagArtsViewModel t => t.Gallery,
        _ => null
    };

    private void OnGalleryTelemetryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ArtGalleryViewModel.RealizedContainerCount) && sender is ArtGalleryViewModel g)
            GalleryRealizedCount = g.RealizedContainerCount;
        if (e.PropertyName is nameof(ArtGalleryViewModel.RealizedContainerCount)
            or nameof(ArtGalleryViewModel.IsInitialLoadComplete)
            or nameof(ArtGalleryViewModel.IsLayoutStable)
            or nameof(ArtGalleryViewModel.IsLoadingMore))
            UpdateCaptureReady();
    }

    public void UpdateGalleryRealizedCount(int count) => GalleryRealizedCount = count;

    public Diagnostics.RuntimeDiagnosticsSnapshot RefreshDiagnostics()
    {
        var snap = Diagnostics.RuntimeDiagnostics.Capture(_images, GalleryRealizedCount, Lightbox.IsOpen);
        DiagnosticsLine = Diagnostics.RuntimeDiagnostics.FormatLine(snap);
        return snap;
    }

    private void UpdateCaptureReady()
    {
        var galleryReady = _telemetryGallery is null ||
                           (_telemetryGallery.IsInitialLoadComplete &&
                            _telemetryGallery.IsLayoutStable &&
                            !_telemetryGallery.IsLoadingMore &&
                            (_telemetryGallery.RealizedContainerCount > 0 || _telemetryGallery.IsEmpty));
        IsCaptureReady = !IsBusy && _session is not null && galleryReady;
        if (IsCaptureReady)
            RefreshDiagnostics();
    }

    public void Dispose()
    {
        if (_telemetryGallery is not null)
            _telemetryGallery.PropertyChanged -= OnGalleryTelemetryChanged;
        Lightbox.CloseCommand.Execute(null);
        _searchDebouncer.Dispose();
        _images.Dispose();
    }
}
