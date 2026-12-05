// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Orpheon.Xbox
{
    public sealed partial class MainPage
    {
        private readonly Playlists playlists = new Playlists();

        private void RefreshPlaylistPicker(string select = null)
        {
            var previous = select ?? PlaylistPicker.SelectedItem as string;
            PlaylistPicker.ItemsSource = playlists.Names();
            PlaylistPicker.SelectedItem = previous;
            if (PlaylistPicker.SelectedIndex < 0 && PlaylistPicker.Items.Count > 0)
                PlaylistPicker.SelectedIndex = 0;
            ShowPlaylist();
        }

        private void PlaylistChanged(object sender, SelectionChangedEventArgs args)
        {
            if (loaded && CurrentSource == Source.Playlists)
                ShowPlaylist();
        }

        private void ShowPlaylist()
        {
            var name = PlaylistPicker.SelectedItem as string;
            var entries = name == null ? null : playlists.Read(name);
            ShowResults(entries, name == null
                ? "Play a stream and choose Add to playlist to create a playlist."
                : "This playlist is empty.");
            UpdatePlaylistButtons();
        }

        private void UpdatePlaylistButtons()
        {
            AddToPlaylistButton.IsEnabled = playingStream != null && !playingStream.IsPreview;
            var selected = PlaylistPicker.SelectedItem as string;
            RemoveFromPlaylistButton.Visibility = CurrentSource == Source.Playlists ? Visibility.Visible : Visibility.Collapsed;
            RemoveFromPlaylistButton.IsEnabled = selected != null && AddToPlaylistButton.IsEnabled
                && playlists.Contains(selected, playingStream.Stream);
        }

        private async void AddToPlaylistClicked(object sender, RoutedEventArgs args)
        {
            var entry = playingStream;
            if (entry == null || entry.IsPreview)
                return;

            var picker = new ComboBox
            {
                Header = "Existing playlist",
                ItemsSource = playlists.Names(),
                SelectedIndex = PlaylistPicker.SelectedIndex,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var input = new TextBox { Header = "New playlist name", MaxLength = 64 };
            var content = new StackPanel { Spacing = 12 };
            content.Children.Add(picker);
            content.Children.Add(input);
            var dialog = new ContentDialog
            {
                Title = "Add to playlist",
                Content = content,
                PrimaryButtonText = "Add",
                CloseButtonText = "Cancel",
                IsPrimaryButtonEnabled = picker.SelectedItem != null
            };
            Action refresh = () => dialog.IsPrimaryButtonEnabled =
                picker.SelectedItem != null || !string.IsNullOrWhiteSpace(input.Text);
            picker.SelectionChanged += (value, change) => refresh();
            input.TextChanged += (value, change) => refresh();
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                return;

            var name = string.IsNullOrWhiteSpace(input.Text) ? (string)picker.SelectedItem : input.Text.Trim();
            try
            {
                playlists.Add(name, entry);
                if (CurrentSource == Source.Playlists)
                    RefreshPlaylistPicker(name);
                PlaybackStatus.Text = $"Added to {name}.";
            }
            catch (Exception error)
            {
                Debug.WriteLine(error);
                PlaybackStatus.Text = "Unable to update the playlist.";
            }
        }

        private void RemoveFromPlaylistClicked(object sender, RoutedEventArgs args)
        {
            if (PlaylistPicker.SelectedItem is string name && playingStream != null)
            {
                try
                {
                    playlists.Remove(name, playingStream.Stream);
                    ShowPlaylist();
                    PlaybackStatus.Text = $"Removed from {name}.";
                }
                catch (Exception error)
                {
                    Debug.WriteLine(error);
                    PlaybackStatus.Text = "Unable to update the playlist.";
                }
            }
        }
    }
}
