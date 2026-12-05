// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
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
using Windows.UI.Xaml.Navigation;

namespace Orpheon.Xbox
{
    public sealed partial class MainPage : Page
    {
        private CancellationTokenSource activeSearch;
        private CatalogItem playingItem;
        private MediaPlayer player;
        private bool loaded;
        private ShellTab currentTab = ShellTab.Home;
        private ShellTab fromTab = ShellTab.Home;
        private PassReceive pass;

        public MainPage()
        {
            InitializeComponent();
            lyricsTimer.Tick += (sender, args) => UpdateTimedLyrics();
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
            await SelectTabAsync(ShellTab.Home);
        }

        private async void HomeTabClicked(object sender, RoutedEventArgs e) => await SelectTabAsync(ShellTab.Home);
        private async void LibraryTabClicked(object sender, RoutedEventArgs e) => await SelectTabAsync(ShellTab.Library);
        private async void SearchTabClicked(object sender, RoutedEventArgs e) => await SelectTabAsync(ShellTab.Search);
        private async void ExtensionsTabClicked(object sender, RoutedEventArgs e) => await SelectTabAsync(ShellTab.Extensions);
        private async void NowPlayingTabClicked(object sender, RoutedEventArgs e) => await SelectTabAsync(ShellTab.NowPlaying);

        private async Task SelectTabAsync(ShellTab tab)
        {
            if (tab == ShellTab.NowPlaying && currentTab != ShellTab.NowPlaying)
                fromTab = currentTab;
            currentTab = tab;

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
            PlayerHeading.Text = nowPlaying ? "Now Playing" : "Now playing";
            PlayerHeading.FontSize = nowPlaying ? 32 : 24;
            if (nowPlaying)
                return;

            SearchControls.Visibility = tab == ShellTab.Search ? Visibility.Visible : Visibility.Collapsed;
            ExtensionsControls.Visibility = tab == ShellTab.Extensions ? Visibility.Visible : Visibility.Collapsed;
            BrowseResults.Visibility = tab == ShellTab.Extensions ? Visibility.Collapsed : Visibility.Visible;
            ExtensionResults.Visibility = tab == ShellTab.Extensions ? Visibility.Visible : Visibility.Collapsed;

            switch (tab)
            {
                case ShellTab.Home:
                    BrowseHeading.Text = "Home";
                    await LoadHomeAsync();
                    break;
                case ShellTab.Library:
                    BrowseHeading.Text = "Your Library";
                    await LoadLibraryAsync();
                    break;
                case ShellTab.Search:
                    BrowseHeading.Text = "Search";
                    BrowseResults.ItemsSource = null;
                    BrowseStatus.Text = "Search the public catalog (same metadata sources as Android TV).";
                    break;
                case ShellTab.Extensions:
                    BrowseHeading.Text = "Extensions";
                    ShowExtensions();
                    break;
            }
        }

        private async Task LoadHomeAsync()
        {
            BrowseStatus.Text = "Loading charts…";
            try
            {
                using (var request = new CancellationTokenSource())
                {
                    activeSearch?.Cancel();
                    activeSearch = request;
                    var items = await CatalogService.ChartAsync(request.Token);
                    if (activeSearch == request)
                    {
                        BrowseResults.ItemsSource = items;
                        BrowseStatus.Text = items.Count == 0
                            ? "No chart results."
                            : "Featured tracks from the public catalog. Full audio needs an audio-source extension (Pass from phone).";
                    }
                }
            }
            catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException)
            {
                BrowseStatus.Text = "Catalog unavailable. Try again.";
            }
        }

        private Task LoadLibraryAsync()
        {
            var liked = new List<CatalogItem>();
            // Library on TV is liked + extension/pass content; until Pass fills local library, show guidance.
            BrowseResults.ItemsSource = liked;
            var extensions = ExtensionRegistry.List();
            BrowseStatus.Text = extensions.Count == 0
                ? "Your Library fills from Liked Songs and from setup received via Pass. Open Extensions to receive from your phone."
                : "Extensions installed: " + extensions.Count + ". Liked Songs sync still needs the phone library Pass payload.";
            return Task.CompletedTask;
        }

        private void ShowExtensions()
        {
            var list = ExtensionRegistry.List();
            ExtensionResults.ItemsSource = list;
            BrowseStatus.Text = list.Count == 0
                ? "No extensions yet. On Android TV, audio comes from extensions. Tap Receive from phone and scan the QR in Orpheon on your phone."
                : list.Count + " extension(s). Audio-source scripts play once the Xbox host finishes loading them; Pass already stores the packages.";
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
            activeSearch?.Cancel();
            var q = SearchQuery.Text;
            if (string.IsNullOrWhiteSpace(q))
            {
                BrowseStatus.Text = "Type a song, artist or album.";
                BrowseResults.ItemsSource = null;
                return;
            }
            using (var request = new CancellationTokenSource())
            {
                activeSearch = request;
                BrowseStatus.Text = "Searching…";
                try
                {
                    var items = await CatalogService.SearchAsync(q, request.Token);
                    if (activeSearch == request)
                    {
                        BrowseResults.ItemsSource = items;
                        BrowseStatus.Text = items.Count == 0 ? "No results." : "";
                    }
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested) { }
                catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException)
                {
                    if (activeSearch == request)
                        BrowseStatus.Text = "Search unavailable. Try again.";
                }
                finally
                {
                    if (activeSearch == request)
                        activeSearch = null;
                }
            }
        }

        private async void ItemClicked(object sender, ItemClickEventArgs e)
        {
            if (!(e.ClickedItem is CatalogItem item))
                return;

            if (item.Kind == "album")
            {
                BrowseStatus.Text = "Opening album…";
                try
                {
                    var tracks = await CatalogService.AlbumTracksAsync(item.Id, CancellationToken.None);
                    BrowseHeading.Text = item.Title;
                    BrowseResults.ItemsSource = tracks;
                    BrowseStatus.Text = tracks.Count + " tracks";
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                    BrowseStatus.Text = "Could not open album.";
                }
                return;
            }

            if (item.Kind == "artist")
            {
                BrowseStatus.Text = "Opening artist…";
                try
                {
                    var tracks = await CatalogService.ArtistTopAsync(item.Id, CancellationToken.None);
                    BrowseHeading.Text = item.Title;
                    BrowseResults.ItemsSource = tracks;
                    BrowseStatus.Text = "Top tracks";
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                    BrowseStatus.Text = "Could not open artist.";
                }
                return;
            }

            PlayCatalog(item);
        }

        private void PlayCatalog(CatalogItem item)
        {
            if (!item.HasPreview && !ExtensionRegistry.HasAudioSource())
            {
                PlaybackStatus.Text = "No audio source. On Android TV this song needs an audio-source extension — receive setup from your phone (Extensions tab).";
                TrackTitle.Text = item.Title;
                TrackSubtitle.Text = item.Subtitle;
                _ = SelectTabAsync(ShellTab.NowPlaying);
                return;
            }

            if (!item.HasPreview)
            {
                PlaybackStatus.Text = "Extension packages are on the console; the Xbox JS audio host is not playing this track yet. Catalog preview unavailable.";
                TrackTitle.Text = item.Title;
                TrackSubtitle.Text = item.Subtitle;
                _ = SelectTabAsync(ShellTab.NowPlaying);
                return;
            }

            Play(MediaSource.CreateFromUri(item.Stream), item.Title, item);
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
                    Play(MediaSource.CreateFromStorageFile(file), file.DisplayName, file: file);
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

        private void Play(MediaSource source, string title, CatalogItem item = null, StorageFile file = null)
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
            PlayerElement.SetMediaPlayer(player);
            previous?.Dispose();

            playingItem = item;
            TrackTitle.Text = title;
            TrackSubtitle.Text = item?.Subtitle ?? "";
            PlaybackStatus.Text = item != null
                ? "Playing catalog preview (30s). Full tracks use audio-source extensions, same as Android TV."
                : "Opening audio…";
            ResetLyrics();
            OpenLyricsButton.IsEnabled = true;
            player.Source = media;
            player.Play();
            _ = LoadLyricsAsync(file, item);
            if (currentTab != ShellTab.NowPlaying)
                _ = SelectTabAsync(ShellTab.NowPlaying);
        }

        private async void MediaOpened(MediaPlayer sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (player == sender && playingItem == null)
                    PlaybackStatus.Text = "";
            });
        }

        private async void MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            Debug.WriteLine(args.ErrorMessage);
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (player == sender)
                    PlaybackStatus.Text = "Playback failed.";
            });
        }

        private async void ReceivePassClicked(object sender, RoutedEventArgs e)
        {
            pass?.Dispose();
            pass = new PassReceive();
            BrowseStatus.Text = "Starting Pass receiver…";
            var dialog = new ContentDialog
            {
                Title = "Receive from phone",
                PrimaryButtonText = "Close",
            };
            var status = new TextBlock { Text = "Starting…", TextWrapping = TextWrapping.Wrap };
            var image = new Image { Width = 280, Height = 280, Stretch = Windows.UI.Xaml.Media.Stretch.Uniform };
            var stack = new StackPanel { Spacing = 12 };
            stack.Children.Add(image);
            stack.Children.Add(status);
            dialog.Content = stack;
            pass.Completed += from => _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                status.Text = "Received from " + from;
                ShowExtensions();
                dialog.Hide();
            });
            pass.Failed += () => _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                status.Text = "Timed out. Same Wi‑Fi required.";
            });
            try
            {
                await pass.StartAsync(Session.DisplayName);
                image.Source = QrImage.Create(pass.InviteText);
                status.Text = "Scan with Orpheon on your phone (Send to another device).";
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
            }
            await dialog.ShowAsync();
            pass?.Dispose();
            pass = null;
            ShowExtensions();
        }

        private void OpenLoginClicked(object sender, RoutedEventArgs e)
        {
            Session.Onboarded = false;
            Frame.Navigate(typeof(LoginPage));
        }
    }
}
