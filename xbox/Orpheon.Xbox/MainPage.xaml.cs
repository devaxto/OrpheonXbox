// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Orpheon.Xbox
{
    public sealed partial class MainPage : Page
    {
        private sealed class BrowseViewState
        {
            public string Heading { get; set; }
            public string Status { get; set; }
            public IReadOnlyList<CatalogItem> Items { get; set; }
            public CatalogItem ContextItem { get; set; }
        }

        private CancellationTokenSource activeRequest;
        private CancellationTokenSource activePlayback;
        private CatalogItem playingItem;
        private MediaPlayer player;
        private bool loaded;
        private bool isSeeking;
        private ShellTab currentTab = ShellTab.Home;
        private string homeFilter = "tracks";
        private LibrarySection librarySection = LibrarySection.Liked;
        private SearchFilter searchFilter = SearchFilter.All;
        private HomeFeed cachedHome;
        private PassReceive pass;

        private readonly List<CatalogItem> queue = new List<CatalogItem>();
        private int queueIndex = -1;
        private bool shuffleEnabled;
        private RepeatMode repeatMode = RepeatMode.Off;
        private readonly Random rng = new Random();
        private readonly Stack<BrowseViewState> backStack = new Stack<BrowseViewState>();
        private CatalogItem currentContextItem;
        private IReadOnlyList<CatalogItem> currentBrowseItems = Array.Empty<CatalogItem>();

        private readonly DispatcherTimer playbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private readonly Dictionary<string, AudioStreamResult> aheadCache = new Dictionary<string, AudioStreamResult>(StringComparer.OrdinalIgnoreCase);

        public MainPage()
        {
            InitializeComponent();
            lyricsTimer.Tick += (sender, args) => UpdateTimedLyrics();
            playbackTimer.Tick += (sender, args) => UpdatePlaybackProgress();

            ExtensionHost.NowPlayingProvider = () =>
            {
                var item = playingItem;
                if (item == null)
                    return "null";
                var o = new JsonObject();
                o["id"] = JsonValue.CreateStringValue(item.Id);
                o["title"] = JsonValue.CreateStringValue(item.Title);
                o["artist"] = JsonValue.CreateStringValue(item.Subtitle);
                o["album"] = JsonValue.CreateStringValue(item.Album);
                o["durationMs"] = JsonValue.CreateNumberValue((long)Math.Max(0, item.DurationSeconds) * 1000L);
                return o.Stringify();
            };
            ExtensionHost.ControlHandler = (cmd, arg) =>
            {
                _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    switch (cmd)
                    {
                        case "play": player?.Play(); break;
                        case "pause": player?.Pause(); break;
                        case "next": PlayNextInQueue(); break;
                        case "previous": PlayPrevInQueue(); break;
                        case "seek":
                            if (player != null && arg >= 0)
                                player.PlaybackSession.Position = TimeSpan.FromMilliseconds(arg);
                            break;
                    }
                });
            };
            ExtensionHost.NotifyHandler = text =>
            {
                _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    PlaybackStatus.Text = text ?? "";
                });
            };
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            pass?.Dispose();
            pass = null;
            base.OnNavigatedFrom(e);
        }

        private async void PageLoaded(object sender, RoutedEventArgs args)
        {
            if (loaded)
                return;
            loaded = true;
            AccountBadge.Text = Session.SpotifySignedIn
                ? "Spotify · " + Session.DisplayName
                : (Session.YtmSignedIn ? "YouTube Music" : (Session.AccountProvider == Session.ProviderNone ? "No account" : Session.DisplayName));
            await SelectTabAsync(ShellTab.Home);
        }

        private async void HomeTabClicked(object sender, RoutedEventArgs e) => await SelectTabAsync(ShellTab.Home);
        private async void LibraryTabClicked(object sender, RoutedEventArgs e) => await SelectTabAsync(ShellTab.Library);
        private async void SearchTabClicked(object sender, RoutedEventArgs e) => await SelectTabAsync(ShellTab.Search);
        private async void ExtensionsTabClicked(object sender, RoutedEventArgs e) => await SelectTabAsync(ShellTab.Extensions);
        private async void NowPlayingTabClicked(object sender, RoutedEventArgs e) => await SelectTabAsync(ShellTab.NowPlaying);

        private async Task SelectTabAsync(ShellTab tab)
        {
            currentTab = tab;
            backStack.Clear();
            currentContextItem = null;
            UpdateContextBar();

            Style selected = (Style)Resources["TabButtonSelectedStyle"];
            Style idle = (Style)Resources["TabButtonStyle"];
            HomeTab.Style = tab == ShellTab.Home ? selected : idle;
            LibraryTab.Style = tab == ShellTab.Library ? selected : idle;
            SearchTab.Style = tab == ShellTab.Search ? selected : idle;
            ExtensionsTab.Style = tab == ShellTab.Extensions ? selected : idle;
            NowPlayingTab.Style = tab == ShellTab.NowPlaying ? selected : idle;

            var nowPlaying = tab == ShellTab.NowPlaying;
            BrowsePanel.Visibility = nowPlaying ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumnSpan(PlayerPanel, nowPlaying ? 2 : 1);
            Grid.SetColumn(PlayerPanel, nowPlaying ? 0 : 1);
            PlayerHeading.FontSize = nowPlaying ? 30 : 22;
            CoverFrame.Width = nowPlaying ? 180 : 112;
            CoverFrame.Height = nowPlaying ? 180 : 112;
            if (nowPlaying)
                return;

            HomePills.Visibility = tab == ShellTab.Home ? Visibility.Visible : Visibility.Collapsed;
            LibraryPills.Visibility = tab == ShellTab.Library ? Visibility.Visible : Visibility.Collapsed;
            SearchControls.Visibility = tab == ShellTab.Search ? Visibility.Visible : Visibility.Collapsed;
            ExtensionsControls.Visibility = tab == ShellTab.Extensions ? Visibility.Visible : Visibility.Collapsed;

            BrowseResults.Visibility = tab == ShellTab.Extensions ? Visibility.Collapsed : Visibility.Visible;
            PlaylistResults.Visibility = Visibility.Collapsed;
            ExtensionResults.Visibility = tab == ShellTab.Extensions ? Visibility.Visible : Visibility.Collapsed;

            switch (tab)
            {
                case ShellTab.Home:
                    BrowseHeading.Text = "Home";
                    await LoadHomeAsync();
                    break;
                case ShellTab.Library:
                    BrowseHeading.Text = "Your Library";
                    ShowLibrary();
                    break;
                case ShellTab.Search:
                    BrowseHeading.Text = "Search";
                    if (string.IsNullOrWhiteSpace(SearchQuery.Text))
                    {
                        SetBrowseItems(Array.Empty<CatalogItem>());
                        BrowseStatus.Text = "Search songs, albums, artists, and playlists.";
                    }
                    else
                    {
                        await SearchAsync();
                    }
                    break;
                case ShellTab.Extensions:
                    BrowseHeading.Text = "Extensions";
                    ShowExtensions();
                    break;
            }
        }

        private void SetBrowseItems(IReadOnlyList<CatalogItem> items)
        {
            currentBrowseItems = items ?? Array.Empty<CatalogItem>();
            BrowseResults.ItemsSource = currentBrowseItems;
        }

        private void UpdateContextBar()
        {
            BackButton.Visibility = backStack.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var hasTracks = currentBrowseItems.Any(i => i.Kind == "track");
            ContextActions.Visibility = (currentContextItem != null || (currentTab == ShellTab.Library && hasTracks))
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (currentContextItem != null && (currentContextItem.Kind == "album" || currentContextItem.Kind == "artist"))
            {
                SaveContextButton.Visibility = Visibility.Visible;
                var saved = currentContextItem.Kind == "album"
                    ? LibraryStore.IsAlbumSaved(currentContextItem)
                    : LibraryStore.IsArtistFollowed(currentContextItem);
                SaveContextButton.Content = saved ? "✓ Saved" : (currentContextItem.Kind == "artist" ? "+ Follow" : "+ Save");
            }
            else
            {
                SaveContextButton.Visibility = Visibility.Collapsed;
            }
        }

        private async void HomeFilterClicked(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button b) || !(b.Tag is string tag))
                return;
            homeFilter = tag;
            Style sel = (Style)Resources["PillButtonSelectedStyle"];
            Style idle = (Style)Resources["PillButtonStyle"];
            HomeTracksPill.Style = tag == "tracks" ? sel : idle;
            HomeAlbumsPill.Style = tag == "albums" ? sel : idle;
            HomeArtistsPill.Style = tag == "artists" ? sel : idle;
            HomePlaylistsPill.Style = tag == "playlists" ? sel : idle;
            HomeRecentPill.Style = tag == "recent" ? sel : idle;
            await LoadHomeAsync();
        }

        private async Task LoadHomeAsync()
        {
            if (homeFilter == "recent")
            {
                var recent = LibraryStore.GetHistory();
                SetBrowseItems(recent);
                BrowseStatus.Text = recent.Count == 0
                    ? "No recently played tracks yet."
                    : $"{recent.Count} recently played track(s).";
                return;
            }

            if (cachedHome == null)
            {
                BrowseStatus.Text = "Loading catalog…";
                try
                {
                    using (var request = new CancellationTokenSource())
                    {
                        activeRequest?.Cancel();
                        activeRequest = request;
                        cachedHome = await CatalogService.LoadHomeAsync(request.Token);
                    }
                }
                catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException)
                {
                    BrowseStatus.Text = "Catalog unavailable. Check network and try again.";
                    return;
                }
            }

            IReadOnlyList<CatalogItem> items;
            switch (homeFilter)
            {
                case "albums": items = cachedHome.Albums; break;
                case "artists": items = cachedHome.Artists; break;
                case "playlists": items = cachedHome.Playlists; break;
                default: items = cachedHome.Tracks; break;
            }
            SetBrowseItems(items);
            BrowseStatus.Text = ExtensionRegistry.HasAudioSource()
                ? "Audio-source extension active — click any song for full-track playback."
                : "Public catalog. Install an audio-source extension (Extensions tab) for full tracks; 30s previews play without one.";
        }

        private void LibraryFilterClicked(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button b) || !(b.Tag is string tag))
                return;
            switch (tag)
            {
                case "playlists": librarySection = LibrarySection.Playlists; break;
                case "albums": librarySection = LibrarySection.Albums; break;
                case "artists": librarySection = LibrarySection.Artists; break;
                case "history": librarySection = LibrarySection.History; break;
                default: librarySection = LibrarySection.Liked; break;
            }
            Style sel = (Style)Resources["PillButtonSelectedStyle"];
            Style idle = (Style)Resources["PillButtonStyle"];
            LibLikedPill.Style = librarySection == LibrarySection.Liked ? sel : idle;
            LibPlaylistsPill.Style = librarySection == LibrarySection.Playlists ? sel : idle;
            LibAlbumsPill.Style = librarySection == LibrarySection.Albums ? sel : idle;
            LibArtistsPill.Style = librarySection == LibrarySection.Artists ? sel : idle;
            LibHistoryPill.Style = librarySection == LibrarySection.History ? sel : idle;
            ShowLibrary();
        }

        private async void ShowLibrary()
        {
            backStack.Clear();
            currentContextItem = null;
            if (librarySection == LibrarySection.Playlists)
            {
                BrowseResults.Visibility = Visibility.Collapsed;
                PlaylistResults.Visibility = Visibility.Visible;
                var pls = new List<PlaylistInfo>(LibraryStore.GetPlaylists());
                if (Session.SpotifySignedIn)
                {
                    BrowseStatus.Text = "Loading Spotify playlists…";
                    try
                    {
                        var spPls = await SpotifyService.GetPlaylistsAsync(CancellationToken.None);
                        pls.AddRange(spPls);
                    }
                    catch { }
                }
                PlaylistResults.ItemsSource = pls;
                BrowseStatus.Text = pls.Count == 0
                    ? "No playlists yet. Click + New Playlist to create one."
                    : $"{pls.Count} playlist(s). Click a playlist to open it.";
                UpdateContextBar();
                return;
            }

            PlaylistResults.Visibility = Visibility.Collapsed;
            BrowseResults.Visibility = Visibility.Visible;
            var items = new List<CatalogItem>();
            string emptyMsg;
            switch (librarySection)
            {
                case LibrarySection.Albums:
                    items.AddRange(LibraryStore.GetSavedAlbums());
                    if (Session.SpotifySignedIn)
                    {
                        try { items.AddRange(await SpotifyService.GetSavedAlbumsAsync(CancellationToken.None)); } catch { }
                    }
                    emptyMsg = "No saved albums yet. Open an album and click + Save.";
                    break;
                case LibrarySection.Artists:
                    items.AddRange(LibraryStore.GetFollowedArtists());
                    if (Session.SpotifySignedIn)
                    {
                        try { items.AddRange(await SpotifyService.GetFollowedArtistsAsync(CancellationToken.None)); } catch { }
                    }
                    emptyMsg = "No followed artists yet. Open an artist and click + Follow.";
                    break;
                case LibrarySection.History:
                    items.AddRange(LibraryStore.GetHistory());
                    if (Session.SpotifySignedIn)
                    {
                        try { items.AddRange(await SpotifyService.GetRecentlyPlayedAsync(CancellationToken.None)); } catch { }
                    }
                    emptyMsg = "No listening history yet.";
                    break;
                default:
                    items.AddRange(LibraryStore.GetLiked());
                    if (Session.SpotifySignedIn)
                    {
                        BrowseStatus.Text = "Loading Spotify Liked Songs…";
                        try { items.AddRange(await SpotifyService.GetLikedTracksAsync(CancellationToken.None)); } catch { }
                    }
                    emptyMsg = "No liked songs yet. Press ♡ Like on any playing track.";
                    break;
            }
            SetBrowseItems(items);
            BrowseStatus.Text = items.Count == 0 ? emptyMsg : $"{items.Count} item(s).";
            UpdateContextBar();
        }

        private async void CreatePlaylistClicked(object sender, RoutedEventArgs e)
        {
            var input = new TextBox { PlaceholderText = "Playlist name", MaxLength = 60 };
            var dialog = new ContentDialog
            {
                Title = "New Playlist",
                Content = input,
                PrimaryButtonText = "Create",
                CloseButtonText = "Cancel"
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                LibraryStore.CreatePlaylist(input.Text);
                librarySection = LibrarySection.Playlists;
                LibraryFilterClicked(LibPlaylistsPill, new RoutedEventArgs());
            }
        }

        private async void PlaylistClicked(object sender, ItemClickEventArgs e)
        {
            if (!(e.ClickedItem is PlaylistInfo pl))
                return;
            backStack.Push(new BrowseViewState
            {
                Heading = BrowseHeading.Text,
                Status = BrowseStatus.Text,
                Items = currentBrowseItems,
                ContextItem = currentContextItem
            });
            PlaylistResults.Visibility = Visibility.Collapsed;
            BrowseResults.Visibility = Visibility.Visible;
            currentContextItem = null;
            BrowseHeading.Text = pl.Name;
            IReadOnlyList<CatalogItem> tracks = pl.Tracks;
            if (pl.Id != null && pl.Id.StartsWith("spotify:", StringComparison.Ordinal))
            {
                BrowseStatus.Text = "Loading Spotify playlist…";
                try { tracks = await SpotifyService.GetPlaylistTracksAsync(pl.Id, CancellationToken.None); }
                catch { tracks = Array.Empty<CatalogItem>(); }
            }
            SetBrowseItems(tracks);
            BrowseStatus.Text = tracks.Count == 0
                ? "This playlist is empty. Play a song and click + Playlist to add tracks."
                : $"{tracks.Count} track(s).";
            UpdateContextBar();
        }

        private void DeletePlaylistClicked(object sender, RoutedEventArgs e)
        {
            if (sender is Button b && b.Tag is string id)
            {
                LibraryStore.DeletePlaylist(id);
                ShowLibrary();
            }
        }

        private void ShowExtensions()
        {
            var list = ExtensionRegistry.List();
            ExtensionResults.ItemsSource = list;
            BrowseStatus.Text = list.Count == 0
                ? "No extensions installed. Enter a GitHub repo (e.g. owner/repo) above or tap Pass QR to receive from your phone."
                : $"{list.Count} extension(s) installed. Enabled audio-source & lyrics extensions run automatically.";
        }

        private async void InstallExtensionClicked(object sender, RoutedEventArgs e)
        {
            var repo = InstallRepoBox.Text;
            if (string.IsNullOrWhiteSpace(repo))
            {
                BrowseStatus.Text = "Enter a GitHub repository (owner/name) to install.";
                return;
            }
            var btn = (Button)sender;
            btn.IsEnabled = false;
            BrowseStatus.Text = "Downloading extension from GitHub…";
            try
            {
                var res = await ExtensionInstaller.InstallFromGitHubAsync(repo, CancellationToken.None);
                BrowseStatus.Text = res.message;
                if (res.ok)
                {
                    InstallRepoBox.Text = "";
                    ShowExtensions();
                }
            }
            catch (Exception ex)
            {
                BrowseStatus.Text = "Install failed: " + ex.Message;
            }
            finally
            {
                btn.IsEnabled = true;
            }
        }

        private void ToggleExtensionClicked(object sender, RoutedEventArgs e)
        {
            if (sender is Button b && b.Tag is string id)
            {
                var current = ExtensionRegistry.List().FirstOrDefault(x => x.Id == id);
                if (current != null)
                {
                    ExtensionRegistry.SetEnabled(id, !current.Enabled);
                    aheadCache.Clear();
                    ShowExtensions();
                }
            }
        }

        private void RemoveExtensionClicked(object sender, RoutedEventArgs e)
        {
            if (sender is Button b && b.Tag is string id)
            {
                ExtensionRegistry.Remove(id);
                aheadCache.Clear();
                ShowExtensions();
            }
        }

        private async void SearchFilterClicked(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button b) || !(b.Tag is string tag))
                return;
            switch (tag)
            {
                case "track": searchFilter = SearchFilter.Track; break;
                case "album": searchFilter = SearchFilter.Album; break;
                case "artist": searchFilter = SearchFilter.Artist; break;
                case "playlist": searchFilter = SearchFilter.Playlist; break;
                default: searchFilter = SearchFilter.All; break;
            }
            Style sel = (Style)Resources["PillButtonSelectedStyle"];
            Style idle = (Style)Resources["PillButtonStyle"];
            SearchAllPill.Style = tag == "all" ? sel : idle;
            SearchTrackPill.Style = tag == "track" ? sel : idle;
            SearchAlbumPill.Style = tag == "album" ? sel : idle;
            SearchArtistPill.Style = tag == "artist" ? sel : idle;
            SearchPlaylistPill.Style = tag == "playlist" ? sel : idle;
            if (!string.IsNullOrWhiteSpace(SearchQuery.Text))
                await SearchAsync();
        }

        private async void SearchClicked(object sender, RoutedEventArgs e) => await SearchAsync();

        private async void SearchQueryKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                await SearchAsync();
            }
        }

        private async Task SearchAsync()
        {
            activeRequest?.Cancel();
            var q = SearchQuery.Text;
            if (string.IsNullOrWhiteSpace(q))
            {
                BrowseStatus.Text = "Type a song, artist, album or playlist.";
                SetBrowseItems(Array.Empty<CatalogItem>());
                return;
            }
            using (var request = new CancellationTokenSource())
            {
                activeRequest = request;
                BrowseStatus.Text = "Searching…";
                try
                {
                    var items = await CatalogService.SearchAsync(q, searchFilter, request.Token);
                    if (activeRequest == request)
                    {
                        backStack.Clear();
                        currentContextItem = null;
                        SetBrowseItems(items);
                        BrowseStatus.Text = items.Count == 0 ? "No results." : $"{items.Count} result(s).";
                        UpdateContextBar();
                    }
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested) { }
                catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException)
                {
                    if (activeRequest == request)
                        BrowseStatus.Text = "Search unavailable. Try again.";
                }
                finally
                {
                    if (activeRequest == request)
                        activeRequest = null;
                }
            }
        }

        private async void ItemClicked(object sender, ItemClickEventArgs e)
        {
            if (!(e.ClickedItem is CatalogItem item))
                return;

            if (item.Kind == "album" || item.Kind == "artist" || item.Kind == "playlist")
            {
                await OpenContainerAsync(item);
                return;
            }

            var trackList = currentBrowseItems.Where(i => i.Kind == "track").ToList();
            if (trackList.Count == 0)
                trackList.Add(item);
            var idx = trackList.FindIndex(t => t.Id == item.Id && t.Title == item.Title);
            await PlayQueueAsync(trackList, Math.Max(0, idx));
        }

        private async Task OpenContainerAsync(CatalogItem item)
        {
            backStack.Push(new BrowseViewState
            {
                Heading = BrowseHeading.Text,
                Status = BrowseStatus.Text,
                Items = currentBrowseItems,
                ContextItem = currentContextItem
            });
            BrowseStatus.Text = $"Opening {item.Kind}…";
            try
            {
                IReadOnlyList<CatalogItem> children;
                if (item.Kind == "album")
                    children = await CatalogService.AlbumTracksAsync(item, CancellationToken.None);
                else if (item.Kind == "artist")
                    children = await CatalogService.ArtistTopAsync(item.Id, CancellationToken.None);
                else
                    children = await CatalogService.PlaylistTracksAsync(item.Id, CancellationToken.None);

                currentContextItem = item;
                BrowseHeading.Text = item.Title;
                SetBrowseItems(children);
                BrowseStatus.Text = $"{children.Count} item(s).";
                UpdateContextBar();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                if (backStack.Count > 0)
                    backStack.Pop();
                BrowseStatus.Text = $"Could not open {item.Kind}.";
            }
        }

        private void BackClicked(object sender, RoutedEventArgs e)
        {
            if (backStack.Count == 0)
                return;
            var prev = backStack.Pop();
            BrowseHeading.Text = prev.Heading;
            BrowseStatus.Text = prev.Status;
            currentContextItem = prev.ContextItem;
            if (currentTab == ShellTab.Library && librarySection == LibrarySection.Playlists && backStack.Count == 0)
            {
                ShowLibrary();
                return;
            }
            PlaylistResults.Visibility = Visibility.Collapsed;
            BrowseResults.Visibility = Visibility.Visible;
            SetBrowseItems(prev.Items);
            UpdateContextBar();
        }

        private async void PlayAllClicked(object sender, RoutedEventArgs e)
        {
            var tracks = currentBrowseItems.Where(i => i.Kind == "track").ToList();
            if (tracks.Count > 0)
                await PlayQueueAsync(tracks, 0);
        }

        private async void ShuffleAllClicked(object sender, RoutedEventArgs e)
        {
            var tracks = currentBrowseItems.Where(i => i.Kind == "track").ToList();
            if (tracks.Count == 0)
                return;
            shuffleEnabled = true;
            UpdateTransportButtons();
            await PlayQueueAsync(tracks, rng.Next(tracks.Count));
        }

        private void SaveContextClicked(object sender, RoutedEventArgs e)
        {
            if (currentContextItem == null)
                return;
            if (currentContextItem.Kind == "album")
                LibraryStore.ToggleSaveAlbum(currentContextItem);
            else if (currentContextItem.Kind == "artist")
                LibraryStore.ToggleFollowArtist(currentContextItem);
            UpdateContextBar();
        }

        private async Task PlayQueueAsync(IReadOnlyList<CatalogItem> tracks, int startIndex)
        {
            queue.Clear();
            queue.AddRange(tracks);
            queueIndex = Math.Max(0, Math.Min(startIndex, queue.Count - 1));
            RefreshQueueUI();
            if (queue.Count > 0)
                await PlayCatalogAsync(queue[queueIndex]);
        }

        private async Task PlayCatalogAsync(CatalogItem item)
        {
            activePlayback?.Cancel();
            var cts = new CancellationTokenSource();
            activePlayback = cts;

            playingItem = item;
            UpdateNowPlayingHeader(item);
            ResetLyrics();
            OpenLyricsButton.IsEnabled = true;
            PlaybackStatus.Text = "Resolving audio…";
            QualityBadge.Visibility = Visibility.Collapsed;

            try
            {
                AudioStreamResult extStream = null;
                if (aheadCache.TryGetValue(item.Id, out var cached))
                {
                    extStream = cached;
                    aheadCache.Remove(item.Id);
                }
                else if (ExtensionRegistry.HasAudioSource())
                {
                    extStream = await ExtensionHost.ResolveAudioAsync(item, false, cts.Token);
                }

                if (cts.Token.IsCancellationRequested)
                    return;

                if (extStream != null)
                {
                    var mediaSource = await AudioStreamLoader.CreateMediaSourceAsync(extStream, cts.Token);
                    if (cts.Token.IsCancellationRequested)
                        return;
                    if (mediaSource != null)
                    {
                        var label = extStream.QualityLabel;
                        if (!string.IsNullOrWhiteSpace(label))
                        {
                            QualityBadgeText.Text = label;
                            QualityBadge.Visibility = Visibility.Visible;
                        }
                        StartMediaPlayer(mediaSource, item.Title, item, isPreview: false);
                        LibraryStore.RecordPlayed(item);
                        PreloadNextInQueue();
                        return;
                    }
                }

                if (item.HasPreview)
                {
                    QualityBadgeText.Text = "30s Preview";
                    QualityBadge.Visibility = Visibility.Visible;
                    StartMediaPlayer(MediaSource.CreateFromUri(item.Stream), item.Title, item, isPreview: true);
                    LibraryStore.RecordPlayed(item);
                    return;
                }

                PlaybackStatus.Text = ExtensionRegistry.HasAudioSource()
                    ? "No installed extension returned audio for this track."
                    : "No audio source extension installed. Open Extensions to install one or Receive via Pass.";
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                PlaybackStatus.Text = "Playback failed: " + ex.Message;
            }
        }

        private void PreloadNextInQueue()
        {
            if (!ExtensionRegistry.HasAudioSource() || queue.Count <= 1)
                return;
            var nextIdx = GetNextIndex();
            if (nextIdx < 0 || nextIdx >= queue.Count)
                return;
            var nextItem = queue[nextIdx];
            if (string.IsNullOrWhiteSpace(nextItem.Id) || aheadCache.ContainsKey(nextItem.Id))
                return;
            _ = Task.Run(async () =>
            {
                try
                {
                    var stream = await ExtensionHost.ResolveAudioAsync(nextItem, true, CancellationToken.None);
                    if (stream != null)
                        aheadCache[nextItem.Id] = stream;
                }
                catch { }
            });
        }

        private void UpdateNowPlayingHeader(CatalogItem item)
        {
            TrackTitle.Text = item?.Title ?? "Pick a song to play";
            TrackSubtitle.Text = item?.Subtitle ?? "";
            TrackAlbum.Text = item?.Album ?? "";
            TrackCover.Source = !string.IsNullOrWhiteSpace(item?.CoverUrl)
                ? new BitmapImage(new Uri(item.CoverUrl))
                : null;
            var hasItem = item != null;
            LikeButton.IsEnabled = hasItem;
            AddToPlaylistButton.IsEnabled = hasItem;
            AddToQueueButton.IsEnabled = hasItem;
            UpdateLikeButton();
        }

        private void UpdateLikeButton()
        {
            LikeButton.Content = playingItem != null && LibraryStore.IsLiked(playingItem) ? "♥ Liked" : "♡ Like";
        }

        private void StartMediaPlayer(MediaSource source, string title, CatalogItem item = null, StorageFile file = null, bool isPreview = false)
        {
            var media = new MediaPlaybackItem(source);
            var display = media.GetDisplayProperties();
            display.Type = MediaPlaybackType.Music;
            display.MusicProperties.Title = title;
            if (item != null)
                display.MusicProperties.Artist = item.Subtitle;
            media.ApplyDisplayProperties(display);

            var previous = player;
            player = new MediaPlayer();
            player.MediaOpened += MediaOpened;
            player.MediaFailed += MediaFailed;
            player.MediaEnded += MediaEnded;
            PlayerElement.SetMediaPlayer(player);
            previous?.Dispose();

            playingItem = item;
            PlaybackStatus.Text = isPreview
                ? "Playing 30s catalog preview. Install an audio-source extension for full tracks."
                : "Playing full audio.";
            ResetLyrics();
            OpenLyricsButton.IsEnabled = true;
            SeekSlider.IsEnabled = true;
            PlayPauseButton.Content = "⏸";
            player.Source = media;
            player.Play();
            playbackTimer.Start();
            _ = LoadLyricsAsync(file, item, isPreview);
        }

        private async void OpenFileClicked(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            button.IsEnabled = false;
            try
            {
                var picker = new FileOpenPicker();
                foreach (var extension in new[] { ".mp3", ".m4a", ".aac", ".flac", ".wav", ".wma" })
                    picker.FileTypeFilter.Add(extension);
                var file = await picker.PickSingleFileAsync();
                if (file != null)
                {
                    var localItem = new CatalogItem("track", file.Path, file.DisplayName, "Local File");
                    UpdateNowPlayingHeader(localItem);
                    QualityBadgeText.Text = "Local File";
                    QualityBadge.Visibility = Visibility.Visible;
                    StartMediaPlayer(MediaSource.CreateFromStorageFile(file), file.DisplayName, localItem, file, false);
                }
            }
            catch (Exception error)
            {
                Debug.WriteLine(error);
                PlaybackStatus.Text = "Unable to open the audio file on this device.";
            }
            finally
            {
                button.IsEnabled = true;
            }
        }

        private void MediaOpened(MediaPlayer sender, object args)
        {
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (player != sender)
                    return;
                var dur = sender.PlaybackSession.NaturalDuration;
                SeekSlider.Maximum = Math.Max(1, dur.TotalSeconds);
                TotalTimeText.Text = FormatTime(dur);
            });
        }

        private void MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (player != sender)
                    return;
                PlaybackStatus.Text = "Audio failed to play: " + args.ErrorMessage;
                PlayPauseButton.Content = "▶";
            });
        }

        private void MediaEnded(MediaPlayer sender, object args)
        {
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (player != sender)
                    return;
                if (repeatMode == RepeatMode.One && playingItem != null)
                {
                    player.PlaybackSession.Position = TimeSpan.Zero;
                    player.Play();
                    return;
                }
                PlayNextInQueue();
            });
        }

        private void UpdatePlaybackProgress()
        {
            if (player == null || isSeeking)
                return;
            var session = player.PlaybackSession;
            var pos = session.Position;
            var dur = session.NaturalDuration;
            if (dur.TotalSeconds > 0)
            {
                SeekSlider.Maximum = dur.TotalSeconds;
                SeekSlider.Value = Math.Min(dur.TotalSeconds, pos.TotalSeconds);
                ElapsedTimeText.Text = FormatTime(pos);
                TotalTimeText.Text = FormatTime(dur);
            }
            PlayPauseButton.Content = session.PlaybackState == MediaPlaybackState.Playing ? "⏸" : "▶";
        }

        private static string FormatTime(TimeSpan ts) =>
            $"{(int)ts.TotalMinutes}:{ts.Seconds:00}";

        private void SeekSliderReleased(object sender, PointerRoutedEventArgs e)
        {
            if (player != null)
                player.PlaybackSession.Position = TimeSpan.FromSeconds(SeekSlider.Value);
            isSeeking = false;
        }

        private void SeekSliderKeyUp(object sender, KeyRoutedEventArgs e)
        {
            if (player != null && (e.Key == VirtualKey.Left || e.Key == VirtualKey.Right || e.Key == VirtualKey.GamepadDPadLeft || e.Key == VirtualKey.GamepadDPadRight))
                player.PlaybackSession.Position = TimeSpan.FromSeconds(SeekSlider.Value);
        }

        private void PlayPauseClicked(object sender, RoutedEventArgs e)
        {
            if (player == null)
                return;
            if (player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing)
            {
                player.Pause();
                PlayPauseButton.Content = "▶";
            }
            else
            {
                player.Play();
                PlayPauseButton.Content = "⏸";
            }
        }

        private void NextClicked(object sender, RoutedEventArgs e) => PlayNextInQueue();
        private void PrevClicked(object sender, RoutedEventArgs e) => PlayPrevInQueue();

        private int GetNextIndex()
        {
            if (queue.Count == 0)
                return -1;
            if (shuffleEnabled && queue.Count > 1)
                return rng.Next(queue.Count);
            if (queueIndex + 1 < queue.Count)
                return queueIndex + 1;
            return repeatMode == RepeatMode.All ? 0 : -1;
        }

        private void PlayNextInQueue()
        {
            var next = GetNextIndex();
            if (next < 0 || next >= queue.Count)
                return;
            queueIndex = next;
            RefreshQueueUI();
            _ = PlayCatalogAsync(queue[queueIndex]);
        }

        private void PlayPrevInQueue()
        {
            if (player != null && player.PlaybackSession.Position.TotalSeconds > 3)
            {
                player.PlaybackSession.Position = TimeSpan.Zero;
                return;
            }
            if (queue.Count == 0)
                return;
            queueIndex = queueIndex > 0 ? queueIndex - 1 : (repeatMode == RepeatMode.All ? queue.Count - 1 : 0);
            RefreshQueueUI();
            _ = PlayCatalogAsync(queue[queueIndex]);
        }

        private void ShuffleToggleClicked(object sender, RoutedEventArgs e)
        {
            shuffleEnabled = !shuffleEnabled;
            UpdateTransportButtons();
        }

        private void RepeatToggleClicked(object sender, RoutedEventArgs e)
        {
            repeatMode = repeatMode == RepeatMode.Off ? RepeatMode.All : (repeatMode == RepeatMode.All ? RepeatMode.One : RepeatMode.Off);
            UpdateTransportButtons();
        }

        private void UpdateTransportButtons()
        {
            ShuffleButton.Style = (Style)Resources[shuffleEnabled ? "PillButtonSelectedStyle" : "SubtleButtonStyle"];
            RepeatButton.Style = (Style)Resources[repeatMode != RepeatMode.Off ? "PillButtonSelectedStyle" : "SubtleButtonStyle"];
            RepeatButton.Content = repeatMode == RepeatMode.One ? "↻1" : "↻";
        }

        private void RefreshQueueUI()
        {
            QueueHeading.Text = $"Queue ({queue.Count})";
            QueueList.ItemsSource = null;
            QueueList.ItemsSource = queue;
        }

        private void ClearQueueClicked(object sender, RoutedEventArgs e)
        {
            queue.Clear();
            queueIndex = -1;
            RefreshQueueUI();
        }

        private async void QueueItemClicked(object sender, ItemClickEventArgs e)
        {
            if (!(e.ClickedItem is CatalogItem item))
                return;
            var idx = queue.IndexOf(item);
            if (idx >= 0)
            {
                queueIndex = idx;
                await PlayCatalogAsync(item);
            }
        }

        private void LikeCurrentClicked(object sender, RoutedEventArgs e)
        {
            if (playingItem == null)
                return;
            LibraryStore.ToggleLike(playingItem);
            UpdateLikeButton();
            if (currentTab == ShellTab.Library && librarySection == LibrarySection.Liked)
                ShowLibrary();
        }

        private async void AddCurrentToPlaylistClicked(object sender, RoutedEventArgs e)
        {
            if (playingItem == null)
                return;
            var pls = LibraryStore.GetPlaylists();
            if (pls.Count == 0)
            {
                var created = LibraryStore.CreatePlaylist("Favorites");
                LibraryStore.AddToPlaylist(created.Id, playingItem);
                PlaybackStatus.Text = $"Added to new playlist \"{created.Name}\".";
                return;
            }
            var list = new ListView { ItemsSource = pls, DisplayMemberPath = "Name", SelectedIndex = 0, MaxHeight = 260 };
            var dialog = new ContentDialog
            {
                Title = "Add to Playlist",
                Content = list,
                PrimaryButtonText = "Add",
                CloseButtonText = "Cancel"
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && list.SelectedItem is PlaylistInfo selected)
            {
                LibraryStore.AddToPlaylist(selected.Id, playingItem);
                PlaybackStatus.Text = $"Added to \"{selected.Name}\".";
            }
        }

        private void AddCurrentToQueueClicked(object sender, RoutedEventArgs e)
        {
            if (playingItem == null)
                return;
            queue.Add(playingItem);
            RefreshQueueUI();
            PlaybackStatus.Text = $"Added \"{playingItem.Title}\" to queue.";
        }

        private async void ReceivePassClicked(object sender, RoutedEventArgs e)
        {
            pass?.Dispose();
            pass = new PassReceive();
            var qr = new Image { Width = 220, Height = 220 };
            var status = new TextBlock { Text = "Waiting for your phone…", TextWrapping = TextWrapping.Wrap };
            var invite = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = ExtensionsTab.Foreground };
            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(qr);
            panel.Children.Add(status);
            panel.Children.Add(invite);

            var dialog = new ContentDialog
            {
                Title = "Receive from phone (Pass)",
                Content = panel,
                CloseButtonText = "Close"
            };

            pass.Completed += from => _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                status.Text = "Received from " + from + ".";
                aheadCache.Clear();
                ShowExtensions();
            });
            pass.Failed += () => _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                status.Text = "Timed out or no network.";
            });

            try
            {
                await pass.StartAsync(Session.DisplayName);
                qr.Source = QrImage.Create(pass.InviteText);
                invite.Text = pass.InviteText;
            }
            catch (Exception ex)
            {
                status.Text = "Cannot listen on the LAN: " + ex.Message;
            }

            await dialog.ShowAsync();
            pass?.Dispose();
            pass = null;
        }

        private void OpenLoginClicked(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(LoginPage));
        }
    }
}
