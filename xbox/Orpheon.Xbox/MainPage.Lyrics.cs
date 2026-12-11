// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Orpheon.Xbox
{
    public sealed partial class MainPage
    {
        private CancellationTokenSource lyricsRequest;
        private readonly DispatcherTimer lyricsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(125) };
        private LyricTimeline lyricsTimeline;
        private int shownLine = -2;

        private void ResetLyrics()
        {
            lyricsRequest?.Cancel();
            lyricsRequest = null;
            lyricsTimer.Stop();
            lyricsTimeline = null;
            shownLine = -2;
            CurrentLyric.Visibility = Visibility.Collapsed;
            NextLyric.Visibility = Visibility.Collapsed;
            PlainLyrics.Visibility = Visibility.Collapsed;
            ShowLyricsButton.Visibility = Visibility.Collapsed;
            LyricsStatus.Text = "";
        }

        private async Task LoadLyricsAsync(StorageFile file, CatalogItem item, bool isPreview = false)
        {
            using (var request = new CancellationTokenSource())
            {
                lyricsRequest = request;
                LyricsStatus.Text = "Looking up lyrics…";
                try
                {
                    if (file == null && item != null)
                    {
                        var extJson = await ExtensionHost.ResolveLyricsAsync(item, request.Token);
                        if (lyricsRequest != request)
                            return;
                        if (!string.IsNullOrWhiteSpace(extJson) && TryShowExtensionLyrics(extJson, isPreview))
                            return;
                    }

                    var title = item?.Title;
                    var artist = item?.Subtitle;
                    var album = item?.Album;
                    var duration = TimeSpan.FromSeconds(item?.DurationSeconds ?? 0);
                    if (file != null)
                    {
                        var properties = await file.Properties.GetMusicPropertiesAsync();
                        title = properties.Title;
                        artist = properties.Artist;
                        album = properties.Album;
                        duration = properties.Duration;
                    }

                    request.Token.ThrowIfCancellationRequested();
                    var match = await LyricsCatalog.FindAsync(title, artist, album, duration, request.Token);
                    if (lyricsRequest != request)
                        return;

                    if (match != null && !isPreview)
                    {
                        var timeline = LyricTimeline.Parse(ReadJsonText(match, "syncedLyrics"));
                        if (timeline.Count > 0)
                        {
                            ShowTimedLyrics(timeline, "Synchronized · LRCLIB");
                            return;
                        }
                    }

                    var plain = match == null ? "" : ReadJsonText(match, "plainLyrics");
                    if (string.IsNullOrWhiteSpace(plain))
                    {
                        LyricsStatus.Text = isPreview
                            ? "No lyrics for this 30s preview."
                            : "No lyrics found. You can open an LRC file.";
                        return;
                    }

                    LyricsStatus.Text = isPreview ? "Lyrics · preview timing unavailable" : "Lyrics · LRCLIB";
                    PlainLyrics.Text = plain;
                    PlainLyrics.Visibility = Visibility.Visible;
                    ShowLyricsButton.Visibility = Visibility.Visible;
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested) { }
                catch (Exception error)
                {
                    Debug.WriteLine(error);
                    if (lyricsRequest == request)
                        LyricsStatus.Text = "Lyrics unavailable.";
                }
                finally
                {
                    if (lyricsRequest == request)
                        lyricsRequest = null;
                }
            }
        }

        private bool TryShowExtensionLyrics(string json, bool isPreview)
        {
            try
            {
                var o = Windows.Data.Json.JsonObject.Parse(json);
                var provider = o.GetNamedString("provider", "Extension");
                if (o.ContainsKey("lines") && o["lines"].ValueType == Windows.Data.Json.JsonValueType.Array)
                {
                    var arr = o["lines"].GetArray();
                    var rows = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<long, string>>();
                    var plainLines = new System.Collections.Generic.List<string>();
                    foreach (var el in arr)
                    {
                        if (el.ValueType != Windows.Data.Json.JsonValueType.Object)
                            continue;
                        var l = el.GetObject();
                        var text = l.GetNamedString("text", "");
                        plainLines.Add(text);
                        if (l.ContainsKey("time") && l["time"].ValueType == Windows.Data.Json.JsonValueType.Number)
                            rows.Add(new System.Collections.Generic.KeyValuePair<long, string>((long)l["time"].GetNumber(), text));
                    }
                    if (!isPreview && rows.Count > 0)
                    {
                        var timeline = LyricTimeline.FromTimedLines(rows);
                        if (timeline.Count > 0)
                        {
                            ShowTimedLyrics(timeline, "Synchronized · " + provider);
                            return true;
                        }
                    }
                    if (plainLines.Count > 0)
                    {
                        LyricsStatus.Text = "Lyrics · " + provider;
                        PlainLyrics.Text = string.Join("\n", plainLines);
                        PlainLyrics.Visibility = Visibility.Visible;
                        ShowLyricsButton.Visibility = Visibility.Visible;
                        return true;
                    }
                }
                var plain = o.GetNamedString("plain", "");
                if (!string.IsNullOrWhiteSpace(plain))
                {
                    LyricsStatus.Text = "Lyrics · " + provider;
                    PlainLyrics.Text = plain;
                    PlainLyrics.Visibility = Visibility.Visible;
                    ShowLyricsButton.Visibility = Visibility.Visible;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static string ReadJsonText(Windows.Data.Json.JsonObject match, string key) =>
            match.GetNamedString(key, "");

        private async void ShowLyricsClicked(object sender, RoutedEventArgs args)
        {
            var text = new TextBlock { Text = PlainLyrics.Text, TextWrapping = TextWrapping.Wrap, FontSize = 20 };
            var dialog = new ContentDialog
            {
                Title = "Lyrics",
                Content = new ScrollViewer { Content = text, MaxHeight = 380, IsTabStop = true },
                CloseButtonText = "Close"
            };
            await dialog.ShowAsync();
        }

        private async void OpenLyricsClicked(object sender, RoutedEventArgs args)
        {
            var target = player;
            var button = (Button)sender;
            button.IsEnabled = false;
            try
            {
                var picker = new FileOpenPicker();
                picker.FileTypeFilter.Add(".lrc");
                var file = await picker.PickSingleFileAsync();
                if (file == null || player != target)
                    return;
                var properties = await file.GetBasicPropertiesAsync();
                if (properties.Size > 1024 * 1024)
                {
                    if (player == target)
                        LyricsStatus.Text = "Choose an LRC file under 1 MB.";
                    return;
                }
                var timeline = LyricTimeline.Parse(await FileIO.ReadTextAsync(file));
                if (player != target)
                    return;
                if (timeline.Count == 0)
                {
                    LyricsStatus.Text = "No timestamps found in this LRC file.";
                    return;
                }
                ResetLyrics();
                ShowTimedLyrics(timeline, "Synchronized · local LRC");
            }
            catch (Exception error)
            {
                Debug.WriteLine(error);
                if (player == target)
                    LyricsStatus.Text = "Unable to read the LRC file.";
            }
            finally
            {
                if (player == target)
                    button.IsEnabled = true;
            }
        }

        private void ShowTimedLyrics(LyricTimeline timeline, string status)
        {
            lyricsTimeline = timeline;
            LyricsStatus.Text = status;
            CurrentLyric.Visibility = Visibility.Visible;
            NextLyric.Visibility = Visibility.Visible;
            UpdateTimedLyrics();
            lyricsTimer.Start();
        }

        private void UpdateTimedLyrics()
        {
            if (lyricsTimeline == null || player == null)
                return;
            var index = lyricsTimeline.IndexAt(player.PlaybackSession.Position);
            if (index == shownLine)
                return;
            shownLine = index;
            CurrentLyric.Text = lyricsTimeline.At(index);
            NextLyric.Text = lyricsTimeline.At(index + 1);
        }
    }
}
