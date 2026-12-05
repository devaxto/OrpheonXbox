// SPDX-License-Identifier: GPL-3.0-only
using System;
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
        private CancellationTokenSource activeSearch;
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

        private async Task SearchAsync()
        {
            activeSearch?.Cancel();
            using (var request = new CancellationTokenSource())
            {
                activeSearch = request;
                RadioStatus.Text = "Searching the radio directory…";
                try
                {
                    var stations = await directory.SearchAsync(StationQuery.Text, request.Token);
                    if (activeSearch != request)
                        return;

                    StationList.ItemsSource = stations;
                    RadioStatus.Text = stations.Count == 0 ? "No stations found." : "";
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested)
                {
                    // A newer search owns the results.
                }
                catch (HttpRequestException error)
                {
                    Debug.WriteLine(error);
                    if (activeSearch == request)
                        RadioStatus.Text = "Radio directory unavailable. Try searching again.";
                }
                finally
                {
                    if (activeSearch == request)
                        activeSearch = null;
                }
            }
        }

        private void StationClicked(object sender, ItemClickEventArgs args)
        {
            if (args.ClickedItem is RadioStation station)
                Play(MediaSource.CreateFromUri(station.Stream), station.Name);
        }

        private void PlayStreamClicked(object sender, RoutedEventArgs args)
        {
            if (!RadioDirectory.TryReadStream(StreamInput.Text, out var uri))
            {
                PlaybackStatus.Text = "Enter an HTTP or HTTPS audio URL.";
                return;
            }

            Play(MediaSource.CreateFromUri(uri), uri.Host);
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

        private void Play(MediaSource source, string title)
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
