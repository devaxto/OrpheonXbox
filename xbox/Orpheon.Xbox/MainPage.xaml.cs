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

namespace Orpheon.Xbox
{
    public sealed partial class MainPage : Page
    {
        private readonly RadioDirectory directory = new RadioDirectory();
        private readonly SavedStreams savedStreams = new SavedStreams();
        private CancellationTokenSource activeSearch;
        private AudioEntry playingStream;
        private IReadOnlyList<StorageFile> fileQueue = Array.Empty<StorageFile>();
        private IReadOnlyList<AudioEntry> streamQueue = Array.Empty<AudioEntry>();
        private int queueIndex = -1;
        private int QueueCount => fileQueue.Count > 0 ? fileQueue.Count : streamQueue.Count;


        private enum Source { Radio, Catalog, Saved, Playlists }
        private enum ShellTab { Home, Library, Search, NowPlaying }

        private Source CurrentSource => (Source)BrowseSource.SelectedIndex;
        private ShellTab currentTab = ShellTab.Home;
        private MediaPlayer player;
        private bool loaded;

        public MainPage()
        {
            InitializeComponent();
            lyricsTimer.Tick += (sender, args) => UpdateTimedLyrics();
        }

        private async void PageLoaded(object sender, RoutedEventArgs args)
        {
            if (loaded)
                return;

            loaded = true;
            await SelectTabAsync(ShellTab.Home);
            SearchButton.Focus(FocusState.Programmatic);
        }

        private async void HomeTabClicked(object sender, RoutedEventArgs args)
        {
            await SelectTabAsync(ShellTab.Home);
        }

        private async void LibraryTabClicked(object sender, RoutedEventArgs args)
        {
            await SelectTabAsync(ShellTab.Library);
        }

        private async void SearchTabClicked(object sender, RoutedEventArgs args)
        {
            await SelectTabAsync(ShellTab.Search);
        }

        private async void NowPlayingTabClicked(object sender, RoutedEventArgs args)
        {
            await SelectTabAsync(ShellTab.NowPlaying);
        }

        private async void SavedLibraryClicked(object sender, RoutedEventArgs args)
        {
            await SetSourceAsync(Source.Saved);
        }

        private async void PlaylistsLibraryClicked(object sender, RoutedEventArgs args)
        {
            await SetSourceAsync(Source.Playlists);
        }

        private async Task SelectTabAsync(ShellTab tab)
        {
            currentTab = tab;
            Style selected = (Style)Resources["TabButtonSelectedStyle"];
            Style idle = (Style)Resources["TabButtonStyle"];
            HomeTab.Style = tab == ShellTab.Home ? selected : idle;
            LibraryTab.Style = tab == ShellTab.Library ? selected : idle;
            SearchTab.Style = tab == ShellTab.Search ? selected : idle;
            NowPlayingTab.Style = tab == ShellTab.NowPlaying ? selected : idle;

            var nowPlaying = tab == ShellTab.NowPlaying;
            BrowsePanel.Visibility = nowPlaying ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumnSpan(PlayerPanel, nowPlaying ? 2 : 1);
            Grid.SetColumn(PlayerPanel, nowPlaying ? 0 : 1);
            PlayerHeading.Text = nowPlaying ? "Now Playing" : "Now playing";
            PlayerHeading.FontSize = nowPlaying ? 32 : 24;

            if (nowPlaying)
                return;

            switch (tab)
            {
                case ShellTab.Home:
                    BrowseHeading.Text = "Home";
                    await SetSourceAsync(Source.Radio);
                    break;
                case ShellTab.Library:
                    BrowseHeading.Text = "Your Library";
                    await SetSourceAsync(Source.Saved);
                    break;
                case ShellTab.Search:
                    BrowseHeading.Text = "Search";
                    await SetSourceAsync(Source.Catalog);
                    break;
            }
        }

        private async Task SetSourceAsync(Source source)
        {
            if (BrowseSource.SelectedIndex != (int)source)
            {
                BrowseSource.SelectedIndex = (int)source;
                return;
            }

            await ApplySourceAsync();
        }

        private async void SearchClicked(object sender, RoutedEventArgs args)
        {
            await SearchAsync();
        }

        private async void StationQueryKeyDown(object sender, KeyRoutedEventArgs args)
        {
            if (args.Key == VirtualKey.Enter)
            {
                args.Handled = true;
                await SearchAsync();
            }
        }

        private async void BrowseSourceChanged(object sender, SelectionChangedEventArgs args)
        {
            if (!loaded)
                return;

            await ApplySourceAsync();
        }

        private async Task ApplySourceAsync()
        {
            var hasSearch = CurrentSource == Source.Radio || CurrentSource == Source.Catalog;
            var library = CurrentSource == Source.Saved || CurrentSource == Source.Playlists;
            SearchControls.Visibility = hasSearch ? Visibility.Visible : Visibility.Collapsed;
            LibraryControls.Visibility = library ? Visibility.Visible : Visibility.Collapsed;
            PlaylistPicker.Visibility = CurrentSource == Source.Playlists ? Visibility.Visible : Visibility.Collapsed;
            StationQuery.IsEnabled = hasSearch;
            SearchButton.IsEnabled = hasSearch;
            StationQuery.PlaceholderText = CurrentSource == Source.Catalog ? "Track or artist" : "Station name";
            StationQuery.Text = "";
            BrowseResults.ItemsSource = null;
            UpdateLibraryButtons();
            UpdatePlaylistButtons();
            await SearchAsync();
        }

        private void UpdateLibraryButtons()
        {
            Style selected = (Style)Resources["TabButtonSelectedStyle"];
            Style idle = (Style)Resources["TabButtonStyle"];
            SavedLibraryButton.Style = CurrentSource == Source.Saved ? selected : idle;
            PlaylistsLibraryButton.Style = CurrentSource == Source.Playlists ? selected : idle;
        }

        private async Task SearchAsync()
        {
            activeSearch?.Cancel();
            activeSearch = null;
            var source = CurrentSource;
            if (source == Source.Playlists)
            {
                RefreshPlaylistPicker();
                return;
            }

            if (source == Source.Saved)
            {
                var entries = savedStreams.ReadAll();
                ShowResults(entries, "No saved streams.");
                return;
            }

            if (source == Source.Catalog && string.IsNullOrWhiteSpace(StationQuery.Text))
            {
                ShowResults(null, "Search for a track or artist.");
                return;
            }

            using (var request = new CancellationTokenSource())
            {
                activeSearch = request;
                BrowseStatus.Text = "Searching…";
                try
                {
                    var entries = source == Source.Catalog
                        ? await TrackCatalog.SearchAsync(StationQuery.Text, request.Token)
                        : await directory.SearchAsync(StationQuery.Text, request.Token);
                    if (activeSearch == request)
                        ShowResults(entries, "No playable results found.");
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested)
                {
                    // A newer search owns the results.
                }
                catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException)
                {
                    Debug.WriteLine(error);
                    if (activeSearch == request)
                        ShowResults(null, "Search unavailable. Try again.");
                }
                finally
                {
                    if (activeSearch == request)
                        activeSearch = null;
                }
            }
        }

        private void ShowResults(IReadOnlyList<AudioEntry> entries, string emptyMessage)
        {
            BrowseResults.ItemsSource = entries;
            BrowseStatus.Text = entries == null || entries.Count == 0 ? emptyMessage : "";
        }

        private void EntryClicked(object sender, ItemClickEventArgs args)
        {
            if (!(args.ClickedItem is AudioEntry entry))
                return;

            if (CurrentSource == Source.Playlists && PlaylistPicker.SelectedItem is string name)
            {
                var entries = playlists.Read(name);
                for (var index = 0; index < entries.Count; index++)
                {
                    if (entries[index].Stream != entry.Stream)
                        continue;

                    fileQueue = Array.Empty<StorageFile>();
                    streamQueue = entries;
                    PlayQueueAt(index);
                    return;
                }
            }

            PlayStream(entry);
        }

        private async void SaveStreamClicked(object sender, RoutedEventArgs args)
        {
            if (playingStream == null || playingStream.IsPreview)
                return;

            try
            {
                savedStreams.Toggle(playingStream);
                UpdateSaveButton();
                if (CurrentSource == Source.Saved)
                    await SearchAsync();
            }
            catch (Exception error)
            {
                Debug.WriteLine(error);
                PlaybackStatus.Text = "Unable to update saved streams.";
            }
        }

        private void UpdateSaveButton()
        {
            SaveStreamButton.IsEnabled = playingStream != null && !playingStream.IsPreview;
            SaveStreamButton.Content = SaveStreamButton.IsEnabled && savedStreams.Contains(playingStream.Stream)
                ? "Remove saved stream"
                : "Save stream";
        }

        private void PlayStreamClicked(object sender, RoutedEventArgs args)
        {
            if (!RadioDirectory.TryReadStream(StreamInput.Text, out var uri))
            {
                PlaybackStatus.Text = "Enter an HTTP or HTTPS audio URL.";
                return;
            }

            PlayStream(new AudioEntry(uri.Host, "", uri));
        }

        private async void OpenFileClicked(object sender, RoutedEventArgs args)
        {
            var button = (Button)sender;
            button.IsEnabled = false;
            try
            {
                var picker = new FileOpenPicker();
                foreach (var extension in new[] { ".mp3", ".m4a", ".aac", ".flac", ".wav", ".wma" })
                    picker.FileTypeFilter.Add(extension);

                var files = await picker.PickMultipleFilesAsync();
                if (files.Count > 0)
                {
                    fileQueue = files;
                    streamQueue = Array.Empty<AudioEntry>();
                    PlayQueueAt(0);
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
                button.Focus(FocusState.Programmatic);
            }
        }

        private void PreviousTrackClicked(object sender, RoutedEventArgs args)
        {
            PlayQueueAt(queueIndex - 1);
            if (!PreviousTrackButton.IsEnabled && NextTrackButton.IsEnabled)
                NextTrackButton.Focus(FocusState.Programmatic);
        }

        private void NextTrackClicked(object sender, RoutedEventArgs args)
        {
            PlayQueueAt(queueIndex + 1);
            if (!NextTrackButton.IsEnabled && PreviousTrackButton.IsEnabled)
                PreviousTrackButton.Focus(FocusState.Programmatic);
        }

        private void PlayQueueAt(int index)
        {
            if (index < 0 || index >= QueueCount)
                return;

            if (fileQueue.Count == 0)
            {
                var entry = streamQueue[index];
                queueIndex = index;
                Play(MediaSource.CreateFromUri(entry.Stream), entry.Name, entry);
                return;
            }

            var file = fileQueue[index];
            try
            {
                var source = MediaSource.CreateFromStorageFile(file);
                queueIndex = index;
                Play(source, file.DisplayName, file: file);
            }
            catch (Exception error)
            {
                Debug.WriteLine(error);
                PlaybackStatus.Text = "Unable to open the audio file on this device.";
            }
        }

        private void PlayStream(AudioEntry entry)
        {
            fileQueue = Array.Empty<StorageFile>();
            streamQueue = Array.Empty<AudioEntry>();
            queueIndex = -1;
            Play(MediaSource.CreateFromUri(entry.Stream), entry.Name, entry);
        }

        private void Play(MediaSource source, string title, AudioEntry entry = null, StorageFile file = null)
        {
            var item = new MediaPlaybackItem(source);
            var display = item.GetDisplayProperties();
            display.Type = MediaPlaybackType.Music;
            display.MusicProperties.Title = title;
            item.ApplyDisplayProperties(display);

            var previous = player;
            player = new MediaPlayer();
            player.MediaOpened += MediaOpened;
            player.MediaFailed += MediaFailed;
            player.MediaEnded += MediaEnded;
            PlayerElement.SetMediaPlayer(player);
            previous?.Dispose();

            TrackTitle.Text = title;
            playingStream = entry;
            UpdateSaveButton();
            UpdatePlaylistButtons();
            QueueControls.Visibility = QueueCount > 1 ? Visibility.Visible : Visibility.Collapsed;
            PreviousTrackButton.IsEnabled = queueIndex > 0;
            NextTrackButton.IsEnabled = queueIndex >= 0 && queueIndex + 1 < QueueCount;
            QueuePosition.Text = queueIndex < 0 ? "" : $"{queueIndex + 1} / {QueueCount}";
            PlaybackStatus.Text = "Opening audio…";
            ResetLyrics();
            OpenLyricsButton.IsEnabled = entry?.IsPreview != true;
            player.Source = item;
            player.Play();
            if (file != null || entry?.IsPreview == true)
                _ = LoadLyricsAsync(file, entry);
            if (currentTab != ShellTab.NowPlaying)
                _ = SelectTabAsync(ShellTab.NowPlaying);
        }

        private async void MediaEnded(MediaPlayer sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (player == sender && queueIndex >= 0)
                    PlayQueueAt(queueIndex + 1);
            });
        }

        private async void MediaOpened(MediaPlayer sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (player == sender)
                    PlaybackStatus.Text = "";
            });
        }

        private async void MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            Debug.WriteLine(args.ErrorMessage);
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (player == sender)
                    PlaybackStatus.Text = "Playback failed. Try another station, file, or stream.";
            });
        }
    }
}
