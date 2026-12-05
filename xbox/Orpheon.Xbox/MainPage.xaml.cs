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

        private enum Source { Radio, Catalog, Saved }

        private Source CurrentSource => (Source)BrowseSource.SelectedIndex;
        private MediaPlayer player;
        private bool loaded;

        public MainPage()
        {
            InitializeComponent();
        }

        private async void PageLoaded(object sender, RoutedEventArgs args)
        {
            if (loaded)
                return;

            loaded = true;
            SearchButton.Focus(FocusState.Programmatic);
            await SearchAsync();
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

            var hasSearch = CurrentSource != Source.Saved;
            StationQuery.IsEnabled = hasSearch;
            SearchButton.IsEnabled = hasSearch;
            StationQuery.PlaceholderText = CurrentSource == Source.Catalog ? "Track or artist" : "Station name";
            StationQuery.Text = "";
            BrowseResults.ItemsSource = null;
            await SearchAsync();
        }

        private async Task SearchAsync()
        {
            activeSearch?.Cancel();
            activeSearch = null;
            var source = CurrentSource;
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
            if (args.ClickedItem is AudioEntry entry)
                Play(MediaSource.CreateFromUri(entry.Stream), entry.Name, entry);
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

            Play(MediaSource.CreateFromUri(uri), uri.Host, new AudioEntry(uri.Host, "", uri));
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

                var file = await picker.PickSingleFileAsync();
                if (file != null)
                    Play(MediaSource.CreateFromStorageFile(file), file.DisplayName);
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

        private void Play(MediaSource source, string title, AudioEntry entry = null)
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
            PlayerElement.SetMediaPlayer(player);
            previous?.Dispose();

            TrackTitle.Text = title;
            playingStream = entry;
            UpdateSaveButton();
            PlaybackStatus.Text = "Opening audio…";
            player.Source = item;
            player.Play();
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
