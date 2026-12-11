// SPDX-License-Identifier: GPL-3.0-only
using System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Orpheon.Xbox
{
    public sealed partial class LoginPage : Page
    {
        private PassReceive pass;
        private WebLoginServer webLogin;

        public LoginPage()
        {
            InitializeComponent();
        }

        private void LoginPageLoaded(object sender, RoutedEventArgs e)
        {
            SpotifyButton.Focus(FocusState.Programmatic);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            pass?.Dispose();
            pass = null;
            webLogin?.Dispose();
            webLogin = null;
            base.OnNavigatedFrom(e);
        }

        private void ContinueNoneClicked(object sender, RoutedEventArgs e)
        {
            Session.YtmSignedIn = false;
            Session.CompleteOnboarding(Session.ProviderNone);
            Frame.Navigate(typeof(MainPage));
        }

        private async void SpotifyClicked(object sender, RoutedEventArgs e)
        {
            ChoicePanel.Visibility = Visibility.Collapsed;
            PassPanel.Visibility = Visibility.Collapsed;
            YtmPanel.Visibility = Visibility.Collapsed;
            SpotifyPanel.Visibility = Visibility.Visible;
            SpotifyStatus.Text = "Scan the QR on your phone/PC, or use Microsoft Edge on Xbox.";
            SpotifyBackButton.Focus(FocusState.Programmatic);
            if (!string.IsNullOrWhiteSpace(Session.SpotifyClientId))
                SpotifyClientIdBox.Text = Session.SpotifyClientId;

            webLogin?.Dispose();
            webLogin = new WebLoginServer();
            webLogin.Completed += name => _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                SpotifyStatus.Text = "Connected as " + name + ". Opening Orpheon…";
                Frame.Navigate(typeof(MainPage));
            });
            try
            {
                await webLogin.StartAsync();
                SpotifyQrUrl.Text = webLogin.Url;
                SpotifyQr.Source = QrImage.Create(webLogin.Url);
            }
            catch (Exception ex)
            {
                SpotifyQrUrl.Text = "LAN server unavailable: " + ex.Message;
            }
        }

        private async void SpotifyEdgeLoginClicked(object sender, RoutedEventArgs e)
        {
            var clientId = (SpotifyClientIdBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(clientId))
            {
                SpotifyStatus.Text = "Enter your Spotify Client ID first (from developer.spotify.com/dashboard).";
                return;
            }
            try
            {
                webLogin?.Dispose();
                webLogin = new WebLoginServer();
                webLogin.Completed += name => _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    SpotifyStatus.Text = "Signed in as " + name + ". Opening Orpheon…";
                    Frame.Navigate(typeof(MainPage));
                });
                var authUrl = await webLogin.StartOAuthPkceAsync(clientId);
                SpotifyStatus.Text = "Opening Microsoft Edge… complete login there, then return to Orpheon.";
                await Windows.System.Launcher.LaunchUriAsync(new Uri(authUrl));
            }
            catch (Exception ex)
            {
                SpotifyStatus.Text = "Could not start Edge login: " + ex.Message;
            }
        }

        private void SpotifyReloadClicked(object sender, RoutedEventArgs e)
        {
            SpotifyClicked(sender, e);
        }

        private async void SpotifyNavigationCompleted(WebView sender, WebViewNavigationCompletedEventArgs args)
        {
            var url = args.Uri?.AbsoluteUri ?? "";
            if (!url.StartsWith("https://open.spotify.com", StringComparison.OrdinalIgnoreCase))
                return;

            SpotifyStatus.Text = "Reading Spotify session…";
            try
            {
                var tokenJson = await sender.InvokeScriptAsync("eval", new[]
                {
                    "(function(){var x=new XMLHttpRequest();x.open('GET','/get_access_token?reason=transport&productType=web_player',false);x.send(null);return x.responseText;})()"
                });
                if (!string.IsNullOrWhiteSpace(tokenJson) && Windows.Data.Json.JsonObject.TryParse(tokenJson, out var obj))
                {
                    var accessToken = obj.GetNamedString("accessToken", "");
                    var isAnonymous = obj.GetNamedBoolean("isAnonymous", true);
                    if (!string.IsNullOrWhiteSpace(accessToken) && !isAnonymous)
                    {
                        Session.SpotifyToken = accessToken;
                        Session.SpotifySignedIn = true;
                        Session.CompleteOnboarding(Session.ProviderSpotify);
                        var name = await SpotifyService.GetDisplayNameAsync(System.Threading.CancellationToken.None);
                        if (!string.IsNullOrWhiteSpace(name))
                            Session.DisplayName = name;
                        SpotifyStatus.Text = "Signed in to Spotify. Opening Orpheon…";
                        Frame.Navigate(typeof(MainPage));
                        return;
                    }
                }
                SpotifyStatus.Text = "Waiting for Spotify sign-in to complete…";
            }
            catch
            {
                SpotifyStatus.Text = "Could not read Spotify token yet. Try refreshing or signing in again.";
            }
        }

        private void YtmClicked(object sender, RoutedEventArgs e)
        {
            ChoicePanel.Visibility = Visibility.Collapsed;
            PassPanel.Visibility = Visibility.Collapsed;
            SpotifyPanel.Visibility = Visibility.Collapsed;
            YtmPanel.Visibility = Visibility.Visible;
            YtmStatus.Text = "Complete Google sign-in, then wait for music.youtube.com…";
            YtmWeb.Navigate(new Uri(
                "https://accounts.google.com/ServiceLogin?ltmpl=music&service=youtube&passive=true" +
                "&continue=https%3A%2F%2Fwww.youtube.com%2Fsignin%3Faction_handle_signin%3Dtrue%26next%3Dhttps%253A%252F%252Fmusic.youtube.com%252F"));
        }

        private async void YtmNavigationCompleted(WebView sender, WebViewNavigationCompletedEventArgs args)
        {
            var url = args.Uri?.AbsoluteUri ?? "";
            if (url == "https://music.youtube.com" || url.StartsWith("https://music.youtube.com/", StringComparison.Ordinal))
            {
                try
                {
                    var cookies = await sender.InvokeScriptAsync("eval", new[] { "document.cookie" });
                    var signed = cookies != null && (cookies.Contains("SAPISID=") || cookies.Contains("__Secure-3PAPISID="));
                    Session.YtmSignedIn = signed;
                    Session.CompleteOnboarding(Session.ProviderYtm);
                    YtmStatus.Text = signed ? "Signed in. Opening Orpheon…" : "Opened YouTube Music. Opening Orpheon…";
                    Frame.Navigate(typeof(MainPage));
                }
                catch (Exception)
                {
                    Session.YtmSignedIn = false;
                    Session.CompleteOnboarding(Session.ProviderYtm);
                    Frame.Navigate(typeof(MainPage));
                }
            }
        }

        private async void PassClicked(object sender, RoutedEventArgs e)
        {
            ChoicePanel.Visibility = Visibility.Collapsed;
            YtmPanel.Visibility = Visibility.Collapsed;
            PassPanel.Visibility = Visibility.Visible;
            PassStatus.Text = "Starting receiver…";
            pass?.Dispose();
            pass = new PassReceive();
            pass.Completed += from => _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                PassStatus.Text = "Received from " + from + ". Opening Orpheon…";
                Session.CompleteOnboarding(Session.AccountProvider);
                Frame.Navigate(typeof(MainPage));
            });
            pass.Failed += () => _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                PassStatus.Text = "Timed out or no network. Check Wi‑Fi and try again.";
            });
            try
            {
                await pass.StartAsync(Session.DisplayName);
                PassInviteText.Text = pass.InviteText;
                PassQr.Source = QrImage.Create(pass.InviteText);
                PassStatus.Text = "Waiting for the phone…";
            }
            catch (Exception ex)
            {
                PassStatus.Text = "Cannot listen on the LAN: " + ex.Message;
            }
        }

        private void BackToChoiceClicked(object sender, RoutedEventArgs e)
        {
            pass?.Dispose();
            pass = null;
            webLogin?.Dispose();
            webLogin = null;
            SpotifyPanel.Visibility = Visibility.Collapsed;
            YtmPanel.Visibility = Visibility.Collapsed;
            PassPanel.Visibility = Visibility.Collapsed;
            ChoicePanel.Visibility = Visibility.Visible;
            SpotifyButton.Focus(FocusState.Programmatic);
        }
    }
}
